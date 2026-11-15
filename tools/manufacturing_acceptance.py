"""Explicit REV13 S4c-f integration helpers. Never replay a partial phase or an unknown receipt.

Each call records its original request and receipt. Use a fresh output directory for a new run;
reconcile progress and receipts before resuming. Development samples are separate from production.
"""
import argparse
import json
import re
import time
from tools.automation_acceptance import AutomationRun
from tools.water_acceptance import ReceiptError


class ManufacturingRun(AutomationRun):
    def put(self, alias, machine, role):
        # Open the destination before the source: an open source machine can
        # cover the destination's icon in their shared machine bay.
        self.clear_work_windows()
        slots = self.open_machine(machine)
        item = self.sample(alias)
        if self.stored(item)['container_id'] != slots[role]:
            self.expose(item)
            containers = {c['container_id']: c for c in self.query('stored_containers')}
            owners = containers[self.stored(item)['container_id']]['owner_item_ids']
            if owners and owners[0] != self.sample('machine_box'):
                self.close_box('machine_box')
            self.move(item, slots[role])
        self.clear_work_windows()

    def open_machine(self, alias):
        slots = super().open_machine(alias)
        if alias != 'machine_box' and 'machine_box' in self.progress()['samples']:
            self.close_box('machine_box')
        return slots

    def rebind(self, before):
        # Consumed source aliases are historical evidence, not objects in a new session.
        s = self.progress()
        present = {i['item_id'] for i in before['items']}
        for alias, item in list(s['samples'].items()):
            if item not in present:
                s.setdefault('retired_samples', {})[alias] = s['samples'].pop(alias)
        self.write('progress.json', s)
        super().rebind(before)

    def sample_add(self, alias, identifier):
        s = self.progress()
        if alias in s['samples']:
            return s['samples'][alias]
        item = self.spawn_one(identifier)
        s['samples'][alias] = item
        self.write('progress.json', s)
        row = self.stored(item)
        if row['container_id'] != s['stock']:
            raise RuntimeError('Sample overflowed the main inventory; reconcile and store this exact instance before generating anything else')
        print('sample', alias, item, flush=True)
        return item

    def detail(self, alias):
        item = self.sample(alias)
        self.expose(item)
        return self.call('items.detail', {'item_id': item})

    def clear_work_windows(self):
        # Close only currently observed item windows, using their native close actions.
        for _ in range(40):
            d = self.query()
            owned = [w for w in d['windows']['entries'] if w.get('owner_item_ids')]
            if not owned:
                return
            windows = [w for w in owned if any(a.startswith('window_close:') for a in w['actions'])]
            if not windows:
                raise RuntimeError('No item window currently exposes a reachable native close action')
            owner = windows[0]['owner_item_ids'][0]
            self.close_item_window(owner)
        raise RuntimeError('Item windows did not close')

    def control(self, alias, text=None, kind='button', value=None, control_id=None):
        self.open_machine(alias)
        mid = self.sample(alias)
        for attempt in range(3):
            controls = self.call('machines.controls', {'item_id': mid})['controls']
            rows = [c for c in controls if c['kind'] == kind and c['available']
                    and (text is None or text in c.get('text', ''))
                    and (control_id is None or c['control_id'] == control_id)]
            assert len(rows) == 1, rows or controls
            args = {'item_id': mid, 'control_id': rows[0]['control_id']}
            if value is not None:
                args['value'] = value
            state = self.call('state.query', {'resource': 'all', 'limit': 2048})
            args['expected_state_version'] = state['state_version']
            try:
                return self.call('machines.control', args)
            except ReceiptError as e:
                if attempt == 2 or e.receipt['status'] != 'rejected' or e.receipt['data'].get('error') != 'stale_state':
                    raise
        raise RuntimeError('Control remained stale')

    def use_alias(self, source, target):
        self.clear_work_windows()
        self.expose(self.sample(source))
        containers = {c['container_id']: c for c in self.query('stored_containers')}
        parent = containers[self.stored(self.sample(source))['container_id']]
        if parent['owner_item_ids']:
            self.place_window(parent['owner_item_ids'][0], True)
        self.expose(self.sample(target))
        return self.use_ids(self.sample(source), self.sample(target), once=True)

    def finish_checked(self, alias, recipe_id, product_alias):
        """Host-side preflight using an owned exemplar of this exact visible recipe.

        This is not an atomic game transaction or a prediction for other products.
        In particular, a native button receipt still requires actual product verification.
        """
        self.clear_work_windows()
        self.control(alias, text='配置')
        mid = self.sample(alias)
        recipes = self.call('chemistry.recipes', {'item_id': mid})['recipes']
        recipe = next(r for r in recipes if r['recipe_id'] == recipe_id and r['available'])
        exemplar = self.stored(self.sample(product_alias))
        if exemplar['label'] != recipe['name'] or exemplar['count'] != 1:
            raise ValueError('An owned single-product exemplar matching the visible recipe is required')
        self.call('chemistry.select_recipe', {'item_id': mid, 'recipe_id': recipe_id})
        output = self.slots(alias)['output']
        check = self.call('storage.accepts', {'item_id': exemplar['item_id'], 'container_id': output})
        result = {'recipe_id': recipe_id, 'exemplar_item_id': exemplar['item_id'],
                  'output_container_id': output, 'output_check': check,
                  'business_completion_verified': False}
        if not check['placement_available']:
            result.update(status='blocked', reason='no_output_space_for_recipe_exemplar',
                          native_output_button_invoked=False, production_performed=False)
            return result
        result.update(status='invoked', native_output_button_invoked=True,
                      receipt=self.control(alias, text='输出'))
        return result

    def snapshot(self, name):
        s = self.progress()
        data = {'items': self.query('stored_items'), 'containers': self.query('stored_containers'),
                'run': self.query('run'), 'finance': self.query('finance'), 'machines': {}}
        present = {i['item_id'] for i in data['items']}
        for alias in s.get('machines', []):
            if alias in s['samples'] and self.sample(alias) in present:
                data['machines'][alias] = self.machine(alias)
        self.write(name + '.json', data)
        return data

    def initialise(self, slot_id):
        assert not (self.output / 'progress.json').exists()
        assert self.bridge.state()['slot_id'] == slot_id
        self.write('progress.json', {'slot_id': slot_id, 'samples': {}, 'machines': [], 'phase': 'preparing'})
        s = self.progress()
        s['stock'] = self.item('放大镜')['container_id']
        s['back'] = self.inspect()['containers']['back']
        self.write('progress.json', s)
        self.call('developer.network.prepare', {'cash': 30000})
        self.call('shop.ledger.start')

    def register_machine(self, alias, identifier):
        mid = self.sample_add(alias, identifier)
        s = self.progress()
        if alias not in s['machines']:
            s['machines'].append(alias)
            self.write('progress.json', s)
        return mid

    def overnight(self, name, power=True, converter=None):
        # Same normal close/insurance/sleep path as ProductionRun, with this run's device list.
        if (self.output / (name + '-dispatch-intent.json')).exists():
            raise RuntimeError('Night already started; reconcile its original receipts and current day before continuing')
        s = self.progress()
        self.clear_work_windows()
        day = self.query('run')['day_counter']
        self.write(name + '-dispatch-intent.json', {'day_before': day, 'phase': s['phase']})
        if self.query()['store_state'] == 2:
            self.call('shop.control', {'action': 'open'})
            self.until(lambda: self.query()['store_state'] == 1, 45)
        for _ in range(20):
            # Story visitors may open this native panel before leaving. It blocks
            # the bell even after customer_id clears; close it before calling again.
            if self.call('network.inspect')['available']:
                self.call('network.close')
            visitor = self.inspect()
            if visitor['can_close']:
                break
            if visitor['customer_id'] is None:
                if visitor['can_call']:
                    self.call('shop.control', {'action': 'call'})
                visitor = self.until(lambda: (lambda t: t if t['can_close'] or t['customer_id'] is not None else None)(self.inspect()), 60)
            if visitor['can_close']:
                break
            visitor = self.until(lambda: (lambda t: t if t['can_close'] or t['can_dismiss'] or t['customer_id'] is None else None)(self.inspect()), 60)
            if visitor['can_close']:
                break
            if visitor['customer_id'] is not None and visitor['can_dismiss']:
                self.leave(visitor['customer_id'])
        else:
            raise RuntimeError('Required visitor prevents normal close; inspect current dialogue')
        if self.call('network.inspect')['available']:
            self.call('network.close')
        current = self.inspect()
        if current['readiness']['negotiation_open']:
            self.call('shop.control', {'action': 'close_trade', 'customer_id': current['customer_id']})
        for good in self.inspect()['goods']:
            if good['owned'] and good['side'] == 'front':
                self.move(good['item_id'], s['stock'])
        self.until(lambda: any(a['id'].startswith('shutter:') for a in self.query('actions')), 45)
        self.until(lambda: (lambda v: v['can_close'] and not v['readiness']['bell_locked']
                           and not v['dialogue_active'])(self.inspect()), 60)
        self.call('shop.control', {'action': 'close'})
        end = self.until(lambda: (lambda d: d if d['store_state'] == 0 or any('确定要关店打烊吗？' in t['text'] for t in d['texts']) else None)(self.query()), 40)
        if end['store_state'] != 0:
            self.labelled_button('是')
        self.until(lambda: any(a['id'].startswith('bedroll:') for a in self.query('actions')), 45)
        self.action('bedroll')
        self.until(lambda: any(a['label'] == '结束营业' for a in self.query('actions')), 40)
        wanted = {'INSURANCE_SERVICE': True, 'POWER_SERVICE': power}
        if converter is not None:
            wanted['CURRENT_CONVERTER_SERVICE'] = converter
        for service, value in wanted.items():
            row = next(r for r in self.call('business.inspect')['night_services']['rows'] if r['service_id'] == service)
            if row['selected'] != value:
                assert row['can_toggle'], row
                self.current_action(lambda d: {'action_id': row['toggle_action_id']})
        services = self.call('business.inspect')['night_services']
        self.write(name + '-services.json', services)
        insurance = next(r for r in services['rows'] if r['service_id'] == 'INSURANCE_SERVICE')
        assert insurance['selected'], insurance
        cost = sum(int(re.search(r'\d+', row['displayed_texts'][-1]).group()) for row in services['rows'] if row['selected'])
        assert cost <= self.query('finance')['cash'], services
        self.labelled_button('结束营业')
        self.until(lambda: self.query('run')['day_counter'] == day + 1, 60)
        self.until(lambda: any(a['label'] == '夜间报告' for a in self.query('actions')), 60)
        self.write(name + '-night-report.json', self.call('shop.report'))
        self.labelled_button('关闭窗口（原版按钮）')
        self.call('developer.test.checkpoint')
        result = self.snapshot(name)
        s = self.progress()
        s['last_completed_night'] = name
        s['phase'] = 'after-' + name + '-day' + str(day + 1)
        self.write('progress.json', s)
        print('normal night', name, 'day', day + 1, flush=True)
        return result


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('phase', choices=['init', 'snapshot', 'night'])
    parser.add_argument('--output', required=True)
    parser.add_argument('--slot', type=int)
    parser.add_argument('--name', default='snapshot')
    args = parser.parse_args()
    run = ManufacturingRun(args.output)
    if args.phase == 'init': run.initialise(args.slot)
    elif args.phase == 'snapshot': run.snapshot(args.name)
    elif args.phase == 'night': run.overnight(args.name)


if __name__ == '__main__':
    main()
