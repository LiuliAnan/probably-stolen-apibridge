"""Explicit S4b follow-up helpers; nightly phases are never replayed automatically."""
from tools.manufacturing_acceptance import ManufacturingRun


class HopperFollowupRun(ManufacturingRun):
    def snapshot(self, name):
        data = super().snapshot(name)
        data['hoppers'] = {
            alias: self.call('hoppers.inspect', {'item_id': item})
            for alias, item in self.progress()['samples'].items()
            if alias.startswith(('flow_intake', 'flow_outlet'))
        }
        self.write(name + '.json', data)
        return data

    def open_owner(self, alias, right):
        if alias in self.progress()['machines']:
            self.open_machine(alias)
            self.place_window(self.sample(alias), right)
        else:
            self.open_box(alias, right)

    def link_pair(self, intake, outlet, source_owner, destination_owner):
        self.clear_work_windows()
        self.open_owner(source_owner, True)
        if outlet is not None:
            self.open_owner(destination_owner, False)
        return self.call('hoppers.link', {
            'item_id': self.sample(intake),
            'outlet_item_id': self.sample(outlet) if outlet is not None else None,
        })

    def check_transfer(self, before, after, aliases, destination):
        """Check exact instances and native unit counts, in addition to placement."""
        old = {i['item_id']: i for i in before['items']}
        new = {i['item_id']: i for i in after['items']}
        labels = {old[self.sample(alias)]['label'] for alias in aliases}
        for label in labels:
            previous = {item: row['count'] for item, row in old.items() if row['label'] == label}
            current = {item: row['count'] for item, row in new.items() if row['label'] == label}
            assert previous == current, (label, 'product_instances_or_quantities_changed')
        verified = []
        for alias in aliases:
            item = self.sample(alias)
            assert item in old and item in new, (alias, 'missing_instance')
            assert old[item]['count'] == new[item]['count'], (alias, 'quantity_changed')
            assert new[item]['container_id'] == destination, (alias, new[item]['container_id'])
            verified.append({'alias': alias, 'item_id': item, 'count': new[item]['count'],
                             'from': old[item]['container_id'], 'to': destination})
        return verified
