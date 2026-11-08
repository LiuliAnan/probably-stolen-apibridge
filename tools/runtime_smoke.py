"""Run from project root: python -m tools.runtime_smoke --test-slot 211.

Requires the game at its main menu with APIbridge enabled. It changes only the
named APIbridge-test save. Original speed settings are restored in finally.
"""
import argparse
import json
from pathlib import Path
import time
from host.client import Bridge


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--test-slot', type=int, required=True)
    parser.add_argument('--output', default='.local/smoke-' + time.strftime('%Y%m%d-%H%M%S'))
    options = parser.parse_args()
    output = Path(options.output)
    output.mkdir(parents=True, exist_ok=False)
    bridge = Bridge()

    def call(label, operation, args=None):
        receipt = bridge.call(operation, args)
        (output / (label + '.json')).write_text(json.dumps(receipt, ensure_ascii=False, indent=2), encoding='utf-8')
        print(label, receipt['status'], flush=True)
        return receipt

    call('capabilities', 'capabilities.list')
    slots = call('saves', 'saves.list')['data']['slots']
    test = next(row for row in slots if row['slot_id'] == options.test_slot)
    if not (test.get('custom_name') or '').startswith('APIbridge-test'):
        raise RuntimeError('Select a named APIbridge-test copy, never an original save')
    assert call('save-open', 'saves.open')['data']['open']
    assert not call('save-close', 'saves.close')['data']['open']
    assert call('invalid-slot', 'saves.load', {'slot_id': -999})['status'] == 'rejected'
    scan = call('scan', 'developer.console.execute', {'command': 'mod-scan', 'arguments': ['apibridge']})
    assert 'manifest covers everything detected' in scan['data']['value']
    loaded = call('load', 'saves.load', {'slot_id': options.test_slot})
    assert loaded['status'] == 'completed' and loaded['data']['actual_slot'] == options.test_slot
    call('f8-help', 'developer.console.execute', {'command': 'help'})
    catalog = call('f9-catalog', 'developer.f9.catalog')
    assert any(row['name'] == 'Open Debug Spawner' for row in catalog['data']['entries'])
    money = call('f9-money', 'developer.f9.execute', {'name': 'Add 500 Credit'})
    assert money['status'] == 'completed' and money['data']['cash_after'] - money['data']['cash_before'] == 500
    assert bridge.call(money['operation'], money['request']['args'], request_id=money['request_id']) == money
    assert call('duplicate-check', 'state.query', {'resource': 'finance'})['data']['data']['cash'] == money['data']['cash_after']

    call('close1', 'developer.close_windows')
    before = call('items-before', 'state.query', {'resource': 'items'})['data']['data']
    call('spawner-open', 'developer.f9.execute', {'name': 'Open Debug Spawner'})
    ui = call('spawner-ui', 'developer.ui')['data']
    window = next(w for w in ui['windows'] if w['window_id'] == 'debug_item_spawner')
    field = next(c for c in window['controls'] if c['kind'] == 'input')
    call('filter', 'developer.ui.action', {'window_id': window['window_id'], 'control_id': field['id'], 'value': 'bottled_water'})
    ui = call('filtered-ui', 'developer.ui')['data']
    window = next(w for w in ui['windows'] if w['window_id'] == 'debug_item_spawner')
    cell = next(c for c in window['controls'] if c['kind'] == 'pointer_click' and c['text'] == 'bottled_water')
    projection = call('developer-exclusion', 'state.query', {'resource': 'all'})['data']['data']
    rendered = json.dumps(projection, ensure_ascii=False)
    assert 'bottled_water' not in rendered and 'Add 500 Credit' not in rendered
    call('spawn', 'developer.ui.action', {'window_id': window['window_id'], 'control_id': cell['id']})
    call('close2', 'developer.close_windows')
    after = call('items-after', 'state.query', {'resource': 'items'})['data']['data']
    new = [i for i in after if i['item_id'] not in {x['item_id'] for x in before}]
    assert new, 'Native spawner produced no new exposed item'
    call('spawned-detail', 'items.detail', {'item_id': new[0]['item_id'], 'item_token': new[0]['observation']['token']})
    assert call('stale-item', 'items.detail', {'item_id': new[0]['item_id'], 'item_token': 'stale'})['status'] == 'rejected'

    call('devmode-on', 'developer.f9.execute', {'name': 'Toggle Dev Mode'})
    try:
        assert not call('hidden-truth-blocked', 'state.query', {'resource': 'all'})['data']['available']
        assert call('hidden-detail-blocked', 'items.detail', {'item_id': new[0]['item_id']})['status'] == 'rejected'
    finally:
        call('devmode-off', 'developer.f9.execute', {'name': 'Toggle Dev Mode'})
    call('close3', 'developer.close_windows')
    for resource in ['finance', 'run', 'shop', 'items', 'containers', 'windows', 'texts', 'actions']:
        assert call('query-' + resource, 'state.query', {'resource': resource})['data']['available']
    assert call('stale-action', 'action.execute', {'action_id': 'bad', 'expected_state_version': -1})['status'] == 'rejected'

    original = call('speed-original', 'speed.get')['data']
    try:
        call('speed1', 'speed.set', {'global': 1})
        assert .85 < call('measure1', 'speed.measure', {'seconds': 2})['data']['measured_multiplier'] < 1.15
        call('speed4', 'speed.set', {'global': 4, 'dialogue': 8, 'queue': 4, 'arrive': 4, 'leave': 4, 'instant_text': True})
        assert 3.7 < call('measure4', 'speed.measure', {'seconds': 3})['data']['measured_multiplier'] < 4.3
        assert call('speed-invalid', 'speed.set', {'global': 11})['status'] == 'rejected'
    finally:
        restored = call('speed-restored', 'speed.restore')['data']
        for key in ['Enabled', 'SpeedMultiplier', 'QueueDelayMultiplier', 'ClientAnimEnabled', 'ClientArriveSpeed', 'ClientLeaveSpeed', 'GlobalSpeedEnabled', 'GlobalSpeedMultiplier', 'InstantText']:
            assert restored[key] == original[key], key
    call('restored-measure', 'speed.measure', {'seconds': 2})
    (output / 'PASS.txt').write_text('All assertions passed. Actual game on a named test copy.\n', encoding='utf-8')
    print(output, flush=True)


if __name__ == '__main__':
    main()
