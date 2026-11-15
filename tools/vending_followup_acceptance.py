"""Explicit S4b vending follow-up; sales only advance through normal sleep."""
from tools.hopper_followup_acceptance import HopperFollowupRun


class VendingFollowupRun(HopperFollowupRun):
    vending_aliases = ('vending_machine', 'vending_fountain')

    def snapshot(self, name):
        data = super().snapshot(name)
        data['vending'] = {
            alias: self.call('vending.inspect', {'item_id': self.sample(alias)})
            for alias in self.vending_aliases
            if alias in self.progress()['samples']
        }
        self.write(name + '.json', data)
        return data

    def register_installed(self, alias):
        s = self.progress()
        if alias in s['samples']:
            return s['samples'][alias]
        old = {i['item_id'] for i in self.query('stored_items')}
        self.call('developer.automation.prepare', {'kind': alias})
        rows = [i for i in self.query('stored_items') if i['item_id'] not in old
                and i['label'] == {'vending_machine': '自动售货机',
                                  'vending_fountain': '自动售水机'}[alias]]
        assert len(rows) == 1, rows
        s = self.progress()
        s['samples'][alias] = rows[0]['item_id']
        s['machines'].append(alias)
        self.write('progress.json', s)
        return rows[0]['item_id']

    def register_core(self, machine, alias):
        rows = self.members(machine, 'core')
        assert len(rows) == 1, rows
        s = self.progress()
        s['samples'][alias] = rows[0]
        self.write('progress.json', s)
        return rows[0]

    def scan_owned(self, alias, name):
        self.use_alias('scanner', alias)
        result = self.call('water.inspect', {'item_id': self.sample(alias)})
        assert result['available'] and result['item_id'] == self.sample(alias)
        self.write(name + '.json', result)
        self.call('water.close')
        self.clear_work_windows()
        return result

    @staticmethod
    def goods_transition(before, after, machine='vending_machine'):
        """Exact merchandise disappearance is evidence, never an inferred sale price."""
        old = {i['item_id']: i for i in before['items']}
        new = {i['item_id']: i for i in after['items']}
        source = next(c['container_id'] for c in before['machines'][machine]['containers']
                      if c['role'] == 'inventory')
        destination = next(c['container_id'] for c in after['machines'][machine]['containers']
                           if c['role'] == 'inventory')
        merchandise = {i: x for i, x in old.items() if x['container_id'] == source}
        remaining = {i: x for i, x in new.items() if x['container_id'] == destination}
        assert set(remaining) <= set(merchandise), 'unexpected_merchandise_instance'
        sold, retained = [], []
        for item, row in merchandise.items():
            if item in new:
                assert new[item]['container_id'] == destination, 'merchandise_moved_not_sold'
                assert row['count'] == new[item]['count'], 'merchandise_quantity_changed'
                retained.append(item)
            else:
                sold.append(item)
        for label in {x['label'] for x in merchandise.values()}:
            previous = {i: x['count'] for i, x in old.items() if x['label'] == label and i not in sold}
            current = {i: x['count'] for i, x in new.items() if x['label'] == label}
            assert previous == current, 'same_named_instance_or_quantity_changed'
        return {'sold_item_ids': sold, 'retained_item_ids': retained,
                'sold_units': sum(old[i]['count'] for i in sold),
                'retained_units': sum(new[i]['count'] for i in retained),
                'machine_cash_delta': after['vending'][machine]['cash_stored'] - before['vending'][machine]['cash_stored'],
                'retained_reason': 'unknown_native_sale_selection' if retained else None}
