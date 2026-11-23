"""Guarded native sale with separate manual and route-test authorization; not MCP."""
from __future__ import annotations

import argparse
from hmac import compare_digest
import json
import re
import sys
import time
import uuid

from host.client import Bridge
from host.journal import TaskJournal

from .knowledge import ROOT, norm
from .observe import TRADE_STOCK, mapping, project

OPERATION = 'trade.sell.approved'
JOURNAL = ROOT / '.local/agent/approved-sale'
TTL_MS = 60_000
TEST_PREFIX = 'APIbridge-test-water-route-'
TEST_AUTH = 'unattended_water_route_validation'
MAX_INT = 2**31 - 1
STOCK = frozenset(label.casefold() for label in TRADE_STOCK)
STATUSES = {'prepared', 'cancelled', 'pending', 'rejected', 'verified'}


class SaleRefused(ValueError):
    pass


def require(condition, reason):
    if not condition:
        raise SaleRefused(reason)


def number(value):
    return type(value) is int and 0 <= value <= MAX_INT


def text(value):
    return isinstance(value, str) and bool(value.strip()) and len(value) <= 256


def show(record):
    guard = record['args']['guard']
    return {'approval_id': record['task_id'], 'status': record['status'], 'reason': record['reason'],
            'authorization': record.get('authorization', 'local_human'),
            'test_name': guard['test_name'], 'slot': guard['slot_id'], 'day': guard['day'],
            'customer_id': record['args']['customer_id'], 'customer_name': record['customer_name'],
            'item_id': record['args']['item_id'], 'label': guard['label'], 'count': guard['count'],
            'quoted_sale_price': record['args']['expected_price'], 'cash_before': guard['cash'],
            'minimum_cash_floor': guard['min_cash'], 'rent_reserve': guard['rent'],
            'operator_night_reserve': guard['night_reserve'],
            'effective_floor': max(guard['min_cash'], guard['rent'] + guard['night_reserve']),
            'expires_at_ms': guard['expires_at_ms'],
            'request_id': record['task_id'] if record['status'] in ('pending', 'verified', 'rejected') else None,
            'cash_after': mapping(mapping(record.get('receipt')).get('data')).get('cash_after') if record['status'] == 'verified' else None}


def snapshot(bridge, *, slot, name, min_cash, night_reserve, protect, expires_at_ms):
    # Only use state.json and its observer lease; no read command submitted to the game.
    state = bridge.state()
    require(state.get('approved_sale_v1') is True, 'native_guard_unavailable_do_not_use_legacy_trade_sell')
    require(state.get('online') is True and state.get('bridge_enabled') is True and state.get('stopped') is False
            and state.get('native_dev_mode') is False and state.get('load_menu_open') is False,
            'bridge_stopped_offline_or_wrong_mode')
    require(state.get('approved_sale_test_name') == name, 'named_test_save_mismatch')
    player = project(state, expected_slot=slot)
    require(player.get('available') is True, player.get('reason', 'full_projection_unavailable'))
    view = mapping(state.get('state'))
    memory = mapping(state.get('run_memory'))
    require(memory.get('available') is True and not memory.get('error') and number(state.get('state_version')),
            'valid_full_observation_and_run_memory_required')
    trade = mapping(view.get('trade'))
    ready = mapping(trade.get('readiness'))
    require(trade.get('arrived') is True and trade.get('dialogue_active') is False
            and trade.get('intent') in ('BUY', 'SELLNBUY') and ready.get('negotiation_open') is True
            and ready.get('interaction_blocked') is False and ready.get('dialogue_flow_pending') is False
            and ready.get('counter_goods_complete') is True and mapping(trade.get('primary')).get('available') is True,
            'native_negotiation_not_ready')
    goods = trade.get('goods')
    require(isinstance(goods, list) and all(isinstance(row, dict) and row.get('side') in ('back', 'front') for row in goods),
            'native_counter_projection_incomplete')
    back = [row for row in goods if row.get('side') == 'back']
    require(len(back) == 1, 'exactly_one_item_on_back_counter_required')
    good = back[0]
    label, price = good.get('label'), good.get('offer')
    require(good.get('source') == 'native_counter_negotiation_UI' and good.get('owned') is True
            and not good.get('refusal') and type(good.get('count')) is int and good['count'] == 1
            and text(label) and label.casefold() in STOCK and norm(label) not in protect,
            'only_one_unprotected_ordinary_owned_unit_allowed')
    cash, rent = player.get('cash'), player.get('rent_reserve')
    require(all(number(x) for x in (cash, rent, price, min_cash, night_reserve)) and price > 0
            and trade.get('cash') == cash and cash >= max(min_cash, rent + night_reserve) and cash + price <= MAX_INT,
            'cash_or_native_quote_invalid_or_below_floor')
    guard = {'slot_id': slot, 'test_name': name, 'run_id': state.get('run_id'), 'lineage': memory.get('lineage'),
             'identity_scope': view.get('identity_scope'), 'stop_epoch': state.get('stop_epoch'),
             'day': player.get('day'), 'cash': cash, 'rent': rent, 'count': 1, 'label': label,
             'min_cash': min_cash, 'night_reserve': night_reserve, 'expires_at_ms': expires_at_ms}
    require(all(text(guard[key]) for key in ('run_id', 'lineage', 'identity_scope'))
            and number(guard['stop_epoch']) and number(guard['day']) and text(state.get('session_id'))
            and text(trade.get('customer_id')) and text(good.get('item_id')) and text(good.get('item_token')),
            'missing_native_binding_or_item_token')
    return state['session_id'], {'customer_id': trade['customer_id'], 'item_id': good['item_id'],
        'item_token': good['item_token'], 'expected_price': price, 'guard': guard}, trade.get('customer_name')


class ApprovedSales:
    # Caller must hold TaskJournal's OS lease for the entire operation.
    def __init__(self, bridge, journal, clock=lambda: time.time_ns() // 1_000_000):
        self.bridge, self.journal, self.clock = bridge, journal, clock

    def _records(self):
        records = self.journal.records()
        for rec in records:
            require(rec.get('operation') == OPERATION and rec.get('status') in STATUSES and rec.get('version') == 1
                    and re.fullmatch(r'[a-f0-9]{32}', rec['task_id']) and isinstance(rec.get('args'), dict)
                    and isinstance(rec['args'].get('guard'), dict), 'invalid_approved_sale_record_preserve_journal')
        return records

    @staticmethod
    def _find(records, approval_id):
        require(any(rec['task_id'] == approval_id for rec in records), 'unknown_approval_id')
        return next(rec for rec in records if rec['task_id'] == approval_id)

    @staticmethod
    def _no_pending(records):
        pending = next((rec for rec in records if rec['status'] == 'pending'), None)
        require(pending is None, 'unresolved_sale_reconcile_same_request:' + (pending['task_id'] if pending else ''))

    def _candidate(self, *, slot, name, min_cash, night_reserve, protect):
        require(number(slot) and slot not in (209, 210) and text(name) and name.startswith('APIbridge-test')
                and number(min_cash) and number(night_reserve), 'explicit_named_test_save_and_budget_required')
        require(len(protect) <= 24 and all(text(label) for label in protect), 'invalid_protected_labels')
        protect = sorted({norm(label) for label in protect})
        session, args, customer = snapshot(self.bridge, slot=slot, name=name, min_cash=min_cash,
            night_reserve=night_reserve, protect=protect, expires_at_ms=self.clock() + TTL_MS)
        return {'version': 1, 'task_id': uuid.uuid4().hex, 'operation': OPERATION, 'session_id': session,
                'args': args, 'protect': protect, 'customer_name': customer if text(customer) else None,
                'status': 'prepared', 'reason': 'awaiting_local_human_approval_no_game_action'}

    def prepare(self, *, slot, name, min_cash, night_reserve, protect=()):
        self._no_pending(self._records())
        record = self._candidate(slot=slot, name=name, min_cash=min_cash, night_reserve=night_reserve, protect=protect)
        self.journal.save(record)
        return show(record)

    def run_acceptance(self, *, slot, name, session, run_id, lineage, stop_epoch, day, customer_id, item_id,
                       expected_price, min_cash, night_reserve, protect=()):
        """Single unattended dispatch for a bounded, explicitly bound water-route test."""
        require(text(name) and name.startswith(TEST_PREFIX) and len(TEST_PREFIX) < len(name) <= 48
                and all(text(x) for x in (session, run_id, lineage, customer_id, item_id))
                and number(stop_epoch) and number(day) and 1 <= day <= 3
                and number(expected_price) and expected_price > 0, 'invalid_water_route_test_scope')
        records = self._records()
        self._no_pending(records)
        require(not any(r.get('authorization') == TEST_AUTH and
                        (r['args']['guard'].get('slot_id') == slot or
                         (r['args']['guard'].get('run_id'), r['args']['guard'].get('lineage')) == (run_id, lineage))
                        for r in records), 'water_route_test_sale_already_consumed_inspect_original')
        record = self._candidate(slot=slot, name=name, min_cash=min_cash, night_reserve=night_reserve, protect=protect)
        args = record['args']
        g = args['guard']
        require((record['session_id'], g['run_id'], g['lineage'], g['stop_epoch'], g['day'],
                 args['customer_id'], args['item_id'], args['expected_price']) ==
                (session, run_id, lineage, stop_epoch, day, customer_id, item_id, expected_price),
                'water_route_test_selection_or_binding_changed')
        record.update(authorization=TEST_AUTH, reason='scoped_test_only_no_game_action_yet')
        self.journal.save(record)
        return self._dispatch(record)

    def status(self, approval_id):
        return show(self._find(self._records(), approval_id))

    def apply(self, approval_id, approval_phrase):
        records = self._records()
        record = self._find(records, approval_id)
        if record['status'] != 'prepared':
            return show(record)  # A consumed approval cannot dispatch again, even after restart.
        self._no_pending(records)
        require(record.get('authorization', 'local_human') == 'local_human', 'cannot_manually_resume_test_authorization')
        require(isinstance(approval_phrase, str) and compare_digest(approval_phrase.encode(), ('SELL ' + approval_id).encode()),
                'exact_local_human_approval_required')
        return self._dispatch(record)

    def _dispatch(self, record):
        approval_id = record['task_id']
        args = record['args']
        guard = args['guard']
        try:
            require(self.clock() < guard['expires_at_ms'], 'approval_expired')
            session, current, _ = snapshot(self.bridge, slot=guard['slot_id'], name=guard['test_name'], min_cash=guard['min_cash'],
                night_reserve=guard['night_reserve'], protect=record['protect'], expires_at_ms=guard['expires_at_ms'])
            require(session == record['session_id'] and current == args, 'native_sale_context_changed_prepare_again')
            require(self.clock() < guard['expires_at_ms'], 'approval_expired')
        except (OSError, ValueError, RuntimeError) as exc:
            record.update(status='cancelled', reason=str(exc))
            self.journal.save(record)
            return show(record)
        # Commit and consume BEFORE entering Bridge.call. If the process dies here or
        # during transport, the next process may only read this request's receipt.
        record.update(status='pending', reason='dispatch_unconfirmed_reconcile_same_request_no_replay')
        self.journal.save(record)
        try:
            receipt = self.bridge.call(OPERATION, args, timeout=8, request_id=approval_id,
                                       expected_session=record['session_id'])
        except (OSError, RuntimeError, ValueError):
            return show(record)
        return self._record_receipt(record, receipt)

    def reconcile(self, approval_id):
        record = self._find(self._records(), approval_id)
        if record['status'] == 'pending':
            return self._record_receipt(record, self.bridge.result(approval_id))
        return show(record)

    def _record_receipt(self, record, receipt):
        if receipt is None:
            return show(record)
        receipt = mapping(receipt)
        claimed = mapping(receipt.get('request'))
        identity = (record['task_id'], record['session_id'], OPERATION)
        if (tuple(receipt.get(k) for k in ('request_id', 'session_id', 'operation')) != identity
                or tuple(claimed.get(k) for k in ('request_id', 'session_id', 'operation')) != identity
                or claimed.get('args') != record['args']):
            record['reason'] = 'receipt_identity_conflict_no_replay'
        else:
            record['receipt'] = receipt
            if receipt.get('status') == 'rejected':
                record.update(status='rejected', reason='native_rejected_before_effect')
            elif self._verified_effect(record, receipt):
                record.update(status='verified', reason='native_confirmed_current_session_wallet_and_ownership_not_disk_save')
            else:
                record['reason'] = 'native_effect_not_verified_reconcile_same_request_no_replay'
        self.journal.save(record)
        return show(record)

    @staticmethod
    def _verified_effect(record, receipt):
        data = mapping(receipt.get('data'))
        args, guard = record['args'], record['args']['guard']
        goods = data.get('goods')
        return (receipt.get('status') == data.get('status') == 'completed' and data.get('verified') is True
                and data.get('mode') == 'sell' and data.get('native_callback') == 'OnSellAllClick_single_staged_item'
                and data.get('customer_id') == args['customer_id'] and data.get('day') == guard['day']
                and all(number(data.get(k)) for k in ('day', 'price', 'cash_before', 'cash_after'))
                and data['price'] == args['expected_price'] and data['cash_before'] == guard['cash']
                and data['cash_after'] == guard['cash'] + args['expected_price']
                and isinstance(goods, list) and goods == [{'item_id': args['item_id'], 'label': guard['label'], 'count': 1}]
                and type(goods[0].get('count')) is int)


def main():
    cli = argparse.ArgumentParser(description=__doc__)
    modes = cli.add_subparsers(dest='mode', required=True)
    prepare = modes.add_parser('prepare')
    prepare.add_argument('--slot', required=True, type=int)
    prepare.add_argument('--name', required=True)
    prepare.add_argument('--min-cash', required=True, type=int)
    prepare.add_argument('--night-reserve', required=True, type=int)
    prepare.add_argument('--protect', action='append', default=[])
    for mode in ('apply', 'status', 'reconcile'):
        modes.add_parser(mode).add_argument('approval_id')
    args = cli.parse_args()
    try:
        with TaskJournal(JOURNAL) as journal:
            sale = ApprovedSales(Bridge(), journal)
            if args.mode == 'prepare':
                result = sale.prepare(slot=args.slot, name=args.name, min_cash=args.min_cash,
                                      night_reserve=args.night_reserve, protect=args.protect)
            elif args.mode == 'apply':
                preview = sale.status(args.approval_id)
                if preview['status'] != 'prepared':
                    result = preview
                else:
                    require(sys.stdin.isatty(), 'interactive_local_operator_required')
                    print(json.dumps(preview, indent=2, ensure_ascii=False))
                    result = sale.apply(args.approval_id, input(f'Type SELL {args.approval_id} to approve exactly this sale: '))
            else:
                result = getattr(sale, args.mode)(args.approval_id)
            print(json.dumps(result, ensure_ascii=False, indent=2))
            if result['status'] not in ('prepared', 'verified'):
                raise SystemExit(2)
    except (OSError, ValueError, RuntimeError, EOFError) as exc:
        print(json.dumps({'status': 'refused', 'reason': str(exc),
                          'hint': 'if apply was attempted use status/reconcile; never retry a dispatch'}, ensure_ascii=False), file=sys.stderr)
        raise SystemExit(2)


if __name__ == '__main__':
    main()
