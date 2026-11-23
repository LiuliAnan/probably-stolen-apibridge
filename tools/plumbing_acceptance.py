"""Live faucet/drain regression. Run once per fresh output on an isolated named test save."""
from __future__ import annotations

import argparse
from decimal import Decimal
import json
from pathlib import Path
import re
import uuid

from host.client import Bridge


def volume(text):
    plain = re.sub(r'<[^>]+>', '', text)
    match = re.search(r'(\d+(?:[.,]\d+)?)\s*ml\s*/\s*(\d+(?:[.,]\d+)?)\s*ml', plain, re.I)
    assert match, plain
    return tuple(Decimal(value.replace(',', '.')) for value in match.groups())


class Acceptance:
    def __init__(self, bridge, output, slot, name, item, save_request_id):
        self.bridge, self.output, self.item = bridge, output, item
        state = bridge.state()
        assert name.startswith('APIbridge-test-') and state.get('slot_id') == slot
        assert state['ready'] and not state['native_dev_mode'] and not state['stopped']
        self.binding = {k: state[k] for k in ('session_id', 'run_id', 'slot_id', 'mod_version')}
        output.mkdir(parents=True, exist_ok=False)
        self.record('binding', self.binding | {'name': name, 'item_id': item})
        proof = bridge.result(save_request_id)
        assert proof and proof['status'] == 'completed' and proof['operation'] in ('saves.duplicate', 'saves.new_test')
        data = proof['data']
        assert data['verified'] and data['slot_id'] == slot and data['name'] == name
        self.record('save-proof', proof)
        operations = self.call('capabilities', 'capabilities.list')['data']['operations']
        assert {'water.fill', 'water.drain'} <= set(operations)

    def record(self, name, data):
        (self.output / f'{name}.json').write_text(json.dumps(data, ensure_ascii=False, indent=2), encoding='utf-8')

    def state(self):
        s = self.bridge.state()
        assert all(s.get(k) == v for k, v in self.binding.items())
        assert s['ready'] and not s['native_dev_mode'] and not s['stopped'] and not s['load_dialog']['open']
        return s

    def item_row(self, state):
        return next(row for row in state['state']['inventory']['items'] if row['item_id'] == self.item)

    def args(self):
        self.state()
        receipt = self.bridge.call('state.query', {'resource': 'items', 'limit': 2048})
        assert receipt['status'] == 'completed'
        state = receipt['data']
        assert state['available'] and state['session_id'] == self.binding['session_id']
        row = next(row for row in state['data'] if row['item_id'] == self.item)
        return {'item_id': self.item, 'item_token': row['observation']['token'],
                'expected_state_version': state['state_version']}

    def call(self, name, operation, args=None, error=None, request_id=None):
        self.state()
        request_id = request_id or uuid.uuid4().hex
        self.record(f'{name}-intent', {'operation': operation, 'args': args or {}, 'request_id': request_id})
        receipt = self.bridge.call(operation, args, request_id=request_id)
        self.record(f'{name}-receipt', receipt)
        if error:
            assert receipt['status'] == 'rejected' and receipt['data']['error'] == error, receipt
        else:
            assert receipt['status'] == 'completed', receipt
        return receipt

    def measure(self, name):
        text = self.call(name, 'items.detail', {'item_id': self.item})['data']['text']
        return volume(text)

    def run(self, capacity, *, locked=False):
        initial = self.state()
        parent = self.item_row(initial)['container_id']
        assert self.measure('before') == (0, capacity)
        if locked:
            self.call('locked', 'water.fill', self.args(), error='native_faucet_not_exposed')
            assert self.measure('after-locked') == (0, capacity)
        else:
            self.call('stale-state', 'water.fill', self.args() | {'expected_state_version': -1}, error='stale_state')
            self.call('stale-item', 'water.fill', self.args() | {'item_token': 'stale'}, error='stale_item_token')
            missing = self.args()
            del missing['item_token']
            self.call('missing-token', 'water.drain', missing, error='item_token_required')
            self.call('arbitrary-amount', 'water.fill', self.args() | {'amount_ml': 1},
                      error='plumbing_only_accepts_item_id_item_token_expected_state_version')
            self.call('empty-drain', 'water.drain', self.args(), error='native_liquid_container_empty')
            assert self.measure('after-rejections') == (0, capacity)
            fill_args = self.args()
            fill = self.call('fill', 'water.fill', fill_args)
            self.verify_effect(fill, 'faucet', 0, capacity)
            assert self.measure('after-fill') == (capacity, capacity)
            self.call('full-fill', 'water.fill', self.args(), error='native_liquid_container_full')
            assert self.measure('after-full-rejection') == (capacity, capacity)
            drain = self.call('drain', 'water.drain', self.args())
            self.verify_effect(drain, 'drain', capacity, 0)
            assert self.measure('after-drain') == (0, capacity)
            # Ask the host for exactly the same durable request after emptying: a second fill would be observable.
            assert self.call('same-id', 'water.fill', fill_args, request_id=fill['request_id']) == fill
            assert self.measure('after-same-id') == (0, capacity)
        final = self.state()
        assert final['state']['cash'] == initial['state']['cash'] and final['state']['day_text'] == initial['state']['day_text']
        assert self.item_row(final)['container_id'] == parent and self.item_row(final)['count'] == 1
        self.record('verified', {'locked': locked, 'capacity_ml': str(capacity), 'same_container_cash_and_day': True})

    def verify_effect(self, receipt, fixture, before, after):
        data = receipt['data']
        assert data['verified'] and data['item_id'] == self.item and data['fixture'] == fixture, data
        assert (data['before_ml'], data['after_ml'], data['transferred_ml']) == (before, after, abs(after - before)), data


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--slot', type=int, required=True)
    parser.add_argument('--name', required=True)
    parser.add_argument('--save-request-id', required=True, help='completed saves.duplicate or saves.new_test request ID')
    parser.add_argument('--item-id', required=True, help='currently visible empty graduated container')
    parser.add_argument('--capacity-ml', type=Decimal, default=Decimal(25))
    parser.add_argument('--output', type=Path, required=True, help='new evidence directory; never reuse it after a failure')
    parser.add_argument('--expect-locked', action='store_true')
    args = parser.parse_args()
    assert args.capacity_ml > 0
    run = Acceptance(Bridge(), args.output, args.slot, args.name, args.item_id, args.save_request_id)
    run.run(args.capacity_ml, locked=args.expect_locked)
    print('Verified:', args.output)


if __name__ == '__main__':
    main()
