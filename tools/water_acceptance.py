"""Native water workflow helpers. Each request and receipt is retained; unknown outcomes stop."""
import argparse
import json
from pathlib import Path
import time
import re
from host.client import Bridge


class ReceiptError(RuntimeError):
    def __init__(self, receipt):
        super().__init__(json.dumps(receipt, ensure_ascii=False))
        self.receipt = receipt


class WaterRun:
    def __init__(self, output='.local/water-workflow-20261107/runtime'):
        self.output = Path(output)
        self.output.mkdir(parents=True, exist_ok=True)
        self.bridge = Bridge()

    def call(self, operation, args=None):
        receipt = self.bridge.call(operation, args)
        name = f'{time.time_ns()}-{operation}.json'
        (self.output / name).write_text(json.dumps(receipt, ensure_ascii=False, indent=2), encoding='utf-8')
        if receipt['status'] in ('rejected', 'outcome_unknown'):
            raise ReceiptError(receipt)
        return receipt['data']

    def query(self, resource='all'):
        return self.call('state.query', {'resource': resource, 'limit': 2048})['data']

    def new_test(self):
        return self.call('saves.new_test', {'name': 'APIbridge-test-water-skip-20261107'})

    def item(self, text):
        rows = [r for r in self.query('items') if text in r['label'] or text == r['item_id']]
        if len(rows) != 1:
            raise RuntimeError(f'Expected one item for {text}: {rows}')
        return rows[0]

    def action(self, kind, item_id=None):
        def select(data):
            rows = [r for r in data['actions'] if r['id'].split(':')[0] == kind and (not item_id or r.get('item_id') == item_id)]
            if len(rows) != 1:
                raise RuntimeError(f'Expected one action {kind}: {rows}')
            return {'action_id': rows[0]['id']}
        return self.current_action(select)

    def current_action(self, select):
        for attempt in range(3):
            state = self.call('state.query', {'resource': 'all', 'limit': 2048})
            args = select(state['data'])
            args['expected_state_version'] = state['state_version']
            try:
                return self.call('action.execute', args)
            except ReceiptError as error:
                # REV12 adapter rejects stale_state before touching native state. Re-observe only
                # this known pre-execution failure; unknown outcomes and other failures stop.
                receipt = error.receipt
                if attempt == 2 or receipt['status'] != 'rejected' or receipt['data'].get('error') != 'stale_state':
                    raise
                time.sleep(.25)

    def spawn(self, identifier):
        before = {r['item_id'] for r in self.query('items')}
        self.call('developer.f9.execute', {'name': 'Open Debug Spawner'})
        window = next(w for w in self.call('developer.ui')['windows'] if w['window_id'] == 'debug_item_spawner')
        field = next(c for c in window['controls'] if c['kind'] == 'input')
        self.call('developer.ui.action', {'window_id': window['window_id'], 'control_id': field['id'], 'value': identifier})
        window = next(w for w in self.call('developer.ui')['windows'] if w['window_id'] == 'debug_item_spawner')
        options = [c for c in window['controls'] if c['kind'] == 'pointer_click' and c['text'] == identifier]
        if len(options) != 1:
            print(json.dumps(window, ensure_ascii=False, indent=2))
            raise RuntimeError('No exact spawner entry')
        self.call('developer.ui.action', {'window_id': window['window_id'], 'control_id': options[0]['id']})
        self.call('developer.close_windows')
        rows = [r for r in self.query('items') if r['item_id'] not in before]
        return rows

    def labelled_button(self, label):
        def select(data):
            rows = [a for a in data['actions'] if a['id'].startswith('button:') and a['label'] == label]
            if len(rows) != 1:
                raise RuntimeError(f'Expected one visible button {label}: {rows}')
            return {'action_id': rows[0]['id']}
        return self.current_action(select)

    def close_item_window(self, item_id):
        def select(data):
            window = next(w for w in data['windows']['entries'] if item_id in w.get('owner_item_ids', []))
            return {'action_id': next(a for a in window['actions'] if a.startswith('window_close:'))}
        return self.current_action(select)

    def separate_machine_window(self, item_id):
        # Reopening preserves its last position. Do not dispatch a zero-distance
        # drag, which the native action correctly cannot verify as movement.
        windows = self.query('windows')
        window = next(w for w in windows['entries'] if item_id in w.get('owner_item_ids', []))
        target_y = min(windows['screen_height'] * .55, windows['screen_height'] - window['bounds']['height'] - 10)
        if abs(target_y - window['bounds']['y']) < .5:
            return {'status': 'already_positioned', 'invoked': False}
        def select(data):
            windows = data['windows']
            window = next(w for w in windows['entries'] if item_id in w.get('owner_item_ids', []))
            action = next(a for a in window['actions'] if a.startswith('window_move:'))
            bounds = window['bounds']
            target_y = min(windows['screen_height'] * .55, windows['screen_height'] - bounds['height'] - 10)
            return {'action_id': action, 'value': json.dumps({'dx': 0, 'dy': target_y - bounds['y']})}
        return self.current_action(select)

    def machine_pair_transfer(self, machine, jug, battery, stock):
        second = self.spawn('water_purifier')
        assert len(second) == 1
        second_id = second[0]['item_id']
        self.action('item_open', machine)
        self.separate_machine_window(machine)
        first_slots = {s['role']: s['container_id'] for s in self.call('machines.inspect', {'item_id': machine})['containers']}
        self.action('item_open', second_id)
        second_slots = {s['role']: s['container_id'] for s in self.call('machines.inspect', {'item_id': second_id})['containers']}
        self.move(jug, first_slots['water_container'])
        water_move = self.move(jug, second_slots['water_container'])
        battery_move = self.move(battery, second_slots['power'])
        self.move(jug, stock)
        self.move(battery, first_slots['power'])
        self.close_item_window(second_id)
        self.close_item_window(machine)
        return {'second_machine': second_id, 'water_container_move': water_move, 'battery_move': battery_move}

    def use(self, source, target):
        a, b = self.item(source), self.item(target)
        return self.call('items.use', {'item_id': a['item_id'], 'item_token': a['observation']['token'],
            'target_item_id': b['item_id'], 'target_item_token': b['observation']['token']})

    def move(self, item_id, container_id, pose=None):
        row = self.item(item_id)
        args = {'item_id': row['item_id'], 'item_token': row['observation']['token'], 'container_id': container_id}
        if pose is not None:
            args['pose'] = pose
        result = self.call('items.move', args)
        assert result['verified']
        return result

    def scan(self, scanner, target):
        result = self.use(scanner, target)['measurement']
        assert result['available'] and result['item_id'] == target
        return result

    def negative(self, operation, args):
        receipt = self.bridge.call(operation, args)
        (self.output / f'{time.time_ns()}-negative-{operation}.json').write_text(json.dumps(receipt, ensure_ascii=False, indent=2), encoding='utf-8')
        assert receipt['status'] == 'rejected', receipt

    def until(self, predicate, timeout=20):
        deadline = time.monotonic() + timeout
        while time.monotonic() < deadline:
            result = predicate()
            if result:
                return result
            time.sleep(.25)
        raise RuntimeError('Condition timed out; no mutation replayed')

    @staticmethod
    def purity(measurement):
        return float(re.search(r'(\d+(?:\.\d+)?)%', measurement['tested']).group(1))

    @staticmethod
    def amount(measurement, component):
        row = next((r for r in measurement['components'] if r['name'] == component), None)
        if row is None:
            return 0.
        value, unit = row['amount_display'].split()
        return float(value) / 1000 if unit == 'uL' else float(value)

    def full_run(self):
        created = self.new_test()
        assert created['skip_intro'] and created['verified']
        self.until(lambda: len(self.query('items')) >= 8)
        scan = self.call('developer.console.execute', {'command': 'mod-scan', 'arguments': ['apibridge']})
        assert 'manifest covers everything detected' in scan['value']
        keys = {}
        for identifier, label in [('aquascan', '水质扫描仪'), ('water_pitcher', '水罐'), ('water_filter', '滤水器'),
                                  ('uv_filter', '紫外线灯'), ('water_purifier', '净水器'),
                                  ('large_bottled_water', '水瓶（大号）'), ('energy_credit', '能量电池'), ('water_tablet', '净水药片')]:
            self.spawn(identifier)
            keys[identifier] = self.item(label)['item_id']
        scanner, bottle, jug, machine = [keys[k] for k in ['aquascan', 'large_bottled_water', 'water_pitcher', 'water_purifier']]
        stock = self.item(scanner)['container_id']
        assert not self.call('water.inspect', {'item_id': bottle})['available']
        self.call('developer.water.prepare', {'item_id': bottle})
        assert not self.call('water.inspect', {'item_id': bottle})['available']
        self.negative('items.use', {'item_id': keys['water_filter'], 'target_item_id': bottle})
        self.negative('items.move', {'item_id': scanner, 'container_id': stock, 'pose': {'x': -100, 'y': -100}})
        self.negative('items.move', {'item_id': scanner, 'item_token': 'stale', 'container_id': stock})
        self.negative('items.move', {'item_id': scanner, 'container_id': stock, 'container_token': 'stale', 'pose': {'x': 10, 'y': 7}})
        self.move(scanner, stock, {'x': 10, 'y': 7, 'orientation': 1, 'flipped': True})
        assert self.item(scanner)['shape']['orientation'] == 1 and self.item(scanner)['shape']['flipped']
        stages = {'raw': self.scan(scanner, bottle)}
        assert self.purity(stages['raw']) == 90.0
        self.call('water.close')
        # A second same-name bottle remains unknown after the first one's scan.
        old = {r['item_id'] for r in self.query('items')}
        self.spawn('large_bottled_water')
        other = next(r['item_id'] for r in self.query('items') if r['item_id'] not in old)
        assert not self.call('water.inspect', {'item_id': other})['available']
        self.action('item_open', jug)
        state = self.query()
        window = next(v for v in state['windows']['entries'] if jug in v.get('owner_item_ids', []))
        filter_slot = next(c['container_id'] for c in state['inventory']['containers'] if c['window_id'] == window['id'])
        self.move(keys['water_filter'], filter_slot)
        filter_before = self.call('items.detail', {'item_id': keys['water_filter']})['text']
        self.use(bottle, jug)
        stages['filtered'] = self.scan(scanner, jug)
        self.call('water.close')
        filter_after = self.call('items.detail', {'item_id': keys['water_filter']})['text']
        assert '400/400' in filter_before and '336/400' in filter_after
        assert self.purity(stages['filtered']) > self.purity(stages['raw'])
        self.close_item_window(jug)
        self.use(keys['uv_filter'], jug)
        stages['uv'] = self.scan(scanner, jug)
        assert self.amount(stages['uv'], '微生物') == 0
        self.call('water.close')
        original_speed = self.call('speed.get')
        try:
            self.call('speed.set', {'global': 4, 'instant_text': True})
            self.use(keys['water_tablet'], jug)
            stages['tablet'] = self.scan(scanner, jug)
            for _ in range(3):
                time.sleep(.5)
                stages['tablet'] = self.call('water.inspect', {'item_id': jug})
            self.call('water.close')
            assert self.amount(stages['tablet'], '化学污染物') < self.amount(stages['uv'], '化学污染物')
            self.action('item_open', machine)
            machine_before = self.call('machines.inspect', {'item_id': machine})
            slots = {s['role']: s['container_id'] for s in machine_before['containers']}
            self.move(keys['energy_credit'], slots['power'])
            self.move(jug, slots['water_container'])
            battery_before = self.call('items.detail', {'item_id': keys['energy_credit']})['text']
            day_before = self.query('run')['day_counter']
            self.action('shutter')
            self.until(lambda: self.query()['store_state'] == 1)
            # Skip-intro start permits ordinary closing without the mandatory mentor customer.
            self.until(lambda: any(a['id'].startswith('shutter:') for a in self.query('actions')))
            self.action('shutter')
            self.until(lambda: any('确定要关店打烊吗？' in t['text'] for t in self.query('texts')))
            self.labelled_button('是')
            self.until(lambda: any(a['id'].startswith('bedroll:') for a in self.query('actions')), 25)
            self.action('bedroll')
            self.until(lambda: any(a['label'] == '结束营业' for a in self.query('actions')))
            self.labelled_button('结束营业')
            self.until(lambda: self.query('run')['day_counter'] > day_before, 30)
            self.until(lambda: any(a['label'] == '夜间报告' for a in self.query('actions')))
            self.labelled_button('关闭窗口（原版按钮）')
            self.until(lambda: any(i['item_id'] == machine for i in self.query('items')), 20)
            # Open the native windows again if the nightly UI closed them.
            state = self.query()
            machine_views = [v for v in state['windows']['entries'] if machine in v.get('owner_item_ids', [])]
            if not machine_views:
                self.action('item_open', machine)
            machine_after = self.call('machines.inspect', {'item_id': machine})
            battery_after = self.call('items.detail', {'item_id': keys['energy_credit']})['text']
            assert '(100/100kJ)' in battery_before and '(96/100kJ)' in battery_after
            self.move(jug, stock)
            self.close_item_window(machine)
            stages['purified'] = self.scan(scanner, jug)
            self.call('water.close')
            self.use(jug, bottle)
            stages['bottled'] = self.scan(scanner, bottle)
            assert self.purity(stages['bottled']) >= 99.00
            assert self.purity(stages['bottled']) == self.purity(stages['purified'])
            assert stages['bottled']['components'] == stages['purified']['components']
            self.call('water.close')
            pair = self.machine_pair_transfer(machine, jug, keys['energy_credit'], stock)
            report = {'created': created, 'items': keys, 'stages': stages, 'filter_before': filter_before,
                      'filter_after': filter_after, 'machine_before': machine_before, 'machine_after': machine_after,
                      'battery_before': battery_before, 'battery_after': battery_after,
                      'day_before': day_before, 'day_after': self.query('run')['day_counter'], 'machine_pair': pair}
            assert report['day_after'] == day_before + 1
        finally:
            restored = self.call('speed.restore')
            for key in ['Enabled', 'SpeedMultiplier', 'QueueDelayMultiplier', 'ClientAnimEnabled', 'ClientArriveSpeed',
                        'ClientLeaveSpeed', 'GlobalSpeedEnabled', 'GlobalSpeedMultiplier', 'InstantText']:
                assert restored[key] == original_speed[key], key
            assert restored['actual_time_scale'] == original_speed['actual_time_scale']
        report['speed_before'] = original_speed
        report['speed_restored'] = restored
        (self.output / 'summary.json').write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding='utf-8')
        (self.output / 'PASS.txt').write_text('Full native water workflow and speed restoration passed.\n', encoding='utf-8')
        print({k: self.purity(v) for k, v in stages.items()}, flush=True)


def main():
    p = argparse.ArgumentParser()
    p.add_argument('command')
    p.add_argument('values', nargs='*')
    o = p.parse_args()
    w = WaterRun('.local/water-acceptance-' + time.strftime('%Y%m%d-%H%M%S')) if o.command == 'run' else WaterRun()
    if o.command == 'init':
        w.call('developer.console.execute', {'command': 'mod-scan', 'arguments': ['apibridge']})
        slot = w.call('saves.duplicate', {'slot_id': 210, 'name': 'APIbridge-test-water-20261107'})
        print(slot)
    elif o.command == 'new':
        print(w.new_test())
    elif o.command == 'run':
        w.full_run()
    elif o.command == 'spawn':
        for name in o.values:
            print(name, json.dumps(w.spawn(name), ensure_ascii=False))
    elif o.command == 'query':
        print(json.dumps(w.query(o.values[0] if o.values else 'all'), ensure_ascii=False, indent=2))
    elif o.command == 'call':
        print(json.dumps(w.call(o.values[0], json.loads(o.values[1]) if len(o.values) > 1 else {}), ensure_ascii=False, indent=2))
    elif o.command == 'detail':
        for name in o.values:
            print(json.dumps(w.call('items.detail', {'item_id': w.item(name)['item_id']}), ensure_ascii=False, indent=2))
    elif o.command == 'open':
        print(w.action('item_open', w.item(o.values[0])['item_id']))
    elif o.command == 'use':
        print(json.dumps(w.use(*o.values), ensure_ascii=False, indent=2))


if __name__ == '__main__':
    main()
