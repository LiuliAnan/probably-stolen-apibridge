"""Approval and fault-injection tests; all data and transport are synthetic."""
from copy import deepcopy
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest

from agent.approved_sale import ApprovedSales, OPERATION, SaleRefused, TEST_AUTH, TTL_MS
from host.client import Bridge
from host.journal import TaskJournal

NAME = 'APIbridge-test-approval-fixture'
PREPARE = {'slot': 312, 'name': NAME, 'min_cash': 200, 'night_reserve': 35}


def native_state():
    good = {'item_id': 'sale-object', 'item_token': 'private-token', 'source': 'native_counter_negotiation_UI',
            'label': '一支牙膏', 'side': 'back', 'owned': True, 'count': 1, 'offer': 30, 'refusal': None}
    finance = {'cash': 550, 'rent_amount_native': 200}
    trade = {'cash': 550, 'intent': 'BUY', 'arrived': True, 'dialogue_active': False,
             'customer_id': 'customer:100', 'customer_name': 'fixture', 'primary': {'available': True}, 'goods': [good],
             'readiness': {'negotiation_open': True, 'interaction_blocked': False,
                           'dialogue_flow_pending': False, 'counter_goods_complete': True}}
    return {'approved_sale_v1': True, 'approved_sale_test_name': NAME, 'online': True, 'bridge_enabled': True,
            'stopped': False, 'native_dev_mode': False, 'load_menu_open': False, 'ready': True,
            'session_id': 'test-session', 'slot_id': 312, 'run_id': 'test-run', 'stop_epoch': 1,
            'observed_at_ms': 10000, 'projection_observed_at_ms': 9999, 'projection_live': True, 'state_version': 4,
            'run_memory': {'available': True, 'lineage': 'test-lineage'},
            'state': {'ready': True, 'identity_scope': 'test-scope', 'trade': trade, 'inventory': {},
                      'persistence': {'domains': {'finance': finance, 'run': {'slot_id': 312, 'day_counter': 1}}}}}


class FakeBridge:
    def __init__(self, trace, journal=None):
        self.projection, self.trace, self.journal = native_state(), trace, journal
        self.error = None
        self.responses = {}
        self.before_reply = None

    def state(self):
        return deepcopy(self.projection)

    def call(self, operation, args, *, timeout, request_id, expected_session):
        if self.journal is not None:
            assert next(r for r in self.journal.records() if r['task_id'] == request_id)['status'] == 'pending'
        assert timeout == 8 and expected_session == self.projection['session_id']
        self.trace.append(('call', request_id, operation))
        request = {'session_id': expected_session, 'operation': operation, 'request_id': request_id, 'args': deepcopy(args)}
        self.responses[request_id] = {**{key: request[key] for key in ('session_id', 'operation', 'request_id')},
            'request': request, 'status': 'completed', 'data': {'status': 'completed', 'mode': 'sell', 'verified': True,
                'price': 30, 'cash_before': 550, 'cash_after': 580, 'day': 1, 'customer_id': 'customer:100',
                'goods': [{'item_id': 'sale-object', 'label': '一支牙膏', 'count': 1}],
                'native_callback': 'OnSellAllClick_single_staged_item'}}
        if self.before_reply:
            self.before_reply(self.responses[request_id])
        if self.error:
            raise self.error
        return deepcopy(self.responses[request_id])

    def result(self, request_id):
        self.trace.append(('result', request_id))
        return deepcopy(self.responses.get(request_id))


class ApprovedSaleTests(unittest.TestCase):
    def setUp(self):
        tmp = TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.path = Path(tmp.name)
        self.ms, self.trace = 1_000_000, []
        self.journal = TaskJournal(self.path)
        self.addCleanup(self.journal.close)
        self.fake = FakeBridge(self.trace, self.journal)
        self.sale = ApprovedSales(self.fake, self.journal, clock=lambda: self.ms)

    def prepare(self, **overrides):
        return self.sale.prepare(**(PREPARE | overrides))

    def apply(self, approval_id):
        return self.sale.apply(approval_id, 'SELL ' + approval_id)

    @property
    def trade(self):
        return self.fake.projection['state']['trade']

    @property
    def good(self):
        return self.trade['goods'][0]

    def test_exact_manual_approval_no_tokens_in_preview_and_no_second_dispatch(self):
        preview = self.prepare()
        key = preview['approval_id']
        self.assertEqual(preview['effective_floor'], 235)
        self.assertNotIn('private-token', str(preview))
        self.assertIsNone(preview['request_id'])
        self.assertEqual(self.trace, [])
        with self.assertRaisesRegex(SaleRefused, 'exact_local'):
            self.sale.apply(key, 'yes')
        self.assertEqual(self.trace, [])
        result = self.apply(key)
        self.assertEqual((result['status'], result['cash_after']), ('verified', 580))
        self.assertEqual(self.apply(key), result)
        self.assertEqual(self.sale.reconcile(key), result)
        self.assertEqual(self.trace, [('call', key, OPERATION)])
        self.assertTrue(self.journal.records()[0]['receipt']['data']['verified'])

    def route_scope(self):
        self.fake.projection['approved_sale_test_name'] = 'APIbridge-test-water-route-fixture'
        return {'slot': 312, 'name': self.fake.projection['approved_sale_test_name'], 'session': 'test-session',
                'run_id': 'test-run', 'lineage': 'test-lineage', 'stop_epoch': 1, 'day': 1,
                'customer_id': 'customer:100', 'item_id': 'sale-object', 'expected_price': 30,
                'min_cash': 200, 'night_reserve': 11}

    def test_unattended_route_uses_same_guard_and_cannot_repeat(self):
        route = self.route_scope()
        r = self.sale.run_acceptance(**route)
        self.assertEqual((r['authorization'], r['status'], r['cash_after']), (TEST_AUTH, 'verified', 580))
        self.assertEqual(self.trace, [('call', r['request_id'], OPERATION)])
        with self.assertRaisesRegex(SaleRefused, 'already_consumed'):
            self.sale.run_acceptance(**route)
        self.assertEqual(len(self.trace), 1)

    def test_unattended_route_refuses_unbound_or_changed_target(self):
        route = self.route_scope()
        for wrong in ({'name': NAME}, {'slot': 209}, {'slot': 314}, {'day': 4}, {'day': 2}, {'session': 'old'},
                      {'stop_epoch': 0}, {'lineage': 'other'}, {'run_id': 'other'}, {'customer_id': 'other'},
                      {'item_id': 'other'}, {'expected_price': 31}, {'min_cash': 551}):
            with self.subTest(wrong=wrong), self.assertRaises(SaleRefused):
                self.sale.run_acceptance(**(route | wrong))
        self.assertEqual(self.trace, [])
        self.assertEqual(self.journal.records(), [])

    def test_unattended_lost_receipt_only_reconciles_original(self):
        route = self.route_scope()
        self.fake.error = TimeoutError()
        r = self.sale.run_acceptance(**route)
        self.assertEqual(r['status'], 'pending')
        rid = r['request_id']
        with self.assertRaisesRegex(SaleRefused, 'unresolved_sale'):
            self.sale.run_acceptance(**route)
        self.assertEqual(self.sale.reconcile(rid)['status'], 'verified')
        self.assertEqual(self.trace, [('call', rid, OPERATION), ('result', rid)])

    def test_interrupted_prepared_route_cannot_be_manually_consumed_or_restarted(self):
        route = self.route_scope()
        from unittest.mock import patch
        with patch.object(self.sale, '_dispatch', side_effect=KeyboardInterrupt), self.assertRaises(KeyboardInterrupt):
            self.sale.run_acceptance(**route)
        r, = self.journal.records()
        self.assertEqual(r['status'], 'prepared')
        with self.assertRaisesRegex(SaleRefused, 'cannot_manually_resume'):
            self.apply(r['task_id'])
        with self.assertRaisesRegex(SaleRefused, 'already_consumed'):
            self.sale.run_acceptance(**route)
        self.assertEqual(self.trace, [])

    def test_without_native_guard_or_on_original_save_cannot_prepare(self):
        self.fake.projection.pop('approved_sale_v1')
        with self.assertRaisesRegex(SaleRefused, 'native_guard_unavailable'):
            self.prepare()
        with self.assertRaisesRegex(SaleRefused, 'explicit_named_test'):
            self.prepare(slot=209)
        self.assertEqual(self.trace, [])

    def test_expired_or_stale_projection_cannot_dispatch(self):
        key = self.prepare()['approval_id']
        self.ms += TTL_MS
        self.assertEqual(self.apply(key)['reason'], 'approval_expired')
        self.fake.projection['projection_observed_at_ms'] = 1
        with self.assertRaisesRegex(SaleRefused, 'stale_projection'):
            self.prepare()
        self.assertEqual(self.trace, [])

    def test_quote_customer_wallet_and_item_changes_are_rejected(self):
        for target, key, value in ((self.good, 'offer', 31), (self.trade, 'customer_id', 'new'),
                                   (self.trade, 'cash', 300), (self.good, 'count', 2),
                                   (self.good, 'item_token', 'new-token'), (self.good, 'item_id', 'other')):
            with self.subTest(field=key):
                old = target[key]
                approval_id = self.prepare()['approval_id']
                target[key] = value
                self.assertEqual(self.apply(approval_id)['status'], 'cancelled')
                target[key] = old
        self.assertEqual(self.trace, [])

    def test_session_run_slot_f10_and_lineage_changes_are_rejected(self):
        for target, key, value in ((self.fake.projection, 'session_id', 'new-session'),
                                   (self.fake.projection, 'run_id', 'new-run'),
                                   (self.fake.projection, 'slot_id', 313),
                                   (self.fake.projection, 'stopped', True),
                                   (self.fake.projection, 'stop_epoch', 2),
                                   (self.fake.projection['run_memory'], 'lineage', 'new-lineage'),
                                   (self.fake.projection, 'approved_sale_test_name', 'original')):
            with self.subTest(field=key):
                old = target[key]
                approval_id = self.prepare()['approval_id']
                target[key] = value
                self.assertEqual(self.apply(approval_id)['status'], 'cancelled')
                target[key] = old
        self.assertEqual(self.trace, [])

    def test_budget_protect_and_counter_guards(self):
        with self.assertRaisesRegex(SaleRefused, 'below_floor'):
            self.prepare(night_reserve=351)
        with self.assertRaisesRegex(SaleRefused, 'unprotected'):
            self.prepare(protect=['一支牙膏'])
        self.trade['goods'].append(dict(self.good, item_id='extra'))
        with self.assertRaisesRegex(SaleRefused, 'exactly_one'):
            self.prepare()
        self.trade['goods'].pop()
        self.good['label'] = '净水器'
        with self.assertRaisesRegex(SaleRefused, 'unprotected'):
            self.prepare()
        self.assertEqual(self.trace, [])

    def test_lost_response_reconciles_only_original_id_and_blocks_new_approval(self):
        key = self.prepare()['approval_id']
        second = self.prepare()['approval_id']
        self.fake.error = TimeoutError()
        self.assertEqual(self.apply(key)['status'], 'pending')
        receipt = self.fake.responses.pop(key)
        with self.assertRaisesRegex(SaleRefused, key):
            self.prepare()
        with self.assertRaisesRegex(SaleRefused, key):
            self.apply(second)
        self.assertEqual(self.sale.reconcile(key)['status'], 'pending')
        self.fake.responses[key] = receipt
        self.assertEqual(self.sale.reconcile(key)['status'], 'verified')
        self.assertEqual(self.trace, [('call', key, OPERATION), ('result', key), ('result', key)])

    def test_crash_after_durable_intent_and_before_response_does_not_auto_resume(self):
        key = self.prepare()['approval_id']
        self.fake.error = KeyboardInterrupt()
        with self.assertRaises(KeyboardInterrupt):
            self.apply(key)
        self.assertEqual(self.trace, [('call', key, OPERATION)])
        self.journal.close()
        with TaskJournal(self.path) as journal:
            self.fake.responses.clear()
            restored = ApprovedSales(self.fake, journal)
            self.assertEqual(restored.status(key)['status'], 'pending')
            self.assertEqual(restored.apply(key, 'SELL ' + key)['status'], 'pending')
            self.assertEqual(restored.reconcile(key)['status'], 'pending')
        self.assertEqual(self.trace, [('call', key, OPERATION), ('result', key)])

    def test_malformed_or_unverified_receipt_remains_pending(self):
        key = self.prepare()['approval_id']
        self.fake.before_reply = lambda receipt: receipt['request'].update(session_id='different')
        self.assertEqual(self.apply(key)['reason'], 'receipt_identity_conflict_no_replay')
        receipt = self.fake.responses[key]
        receipt['request']['session_id'] = self.fake.projection['session_id']
        receipt['data']['cash_after'] -= 1
        self.assertEqual(self.sale.reconcile(key)['status'], 'pending')
        receipt['data']['cash_after'] += 1
        receipt['status'] = 'outcome_unknown'
        self.assertEqual(self.sale.reconcile(key)['status'], 'pending')
        self.assertEqual(self.trace, [('call', key, OPERATION), ('result', key), ('result', key)])

    def test_native_pre_effect_rejection_consumes_approval(self):
        self.fake.before_reply = lambda receipt: receipt.update(status='rejected', data={'reason': 'price_changed'})
        key = self.prepare()['approval_id']
        self.assertEqual(self.apply(key)['status'], 'rejected')
        self.assertEqual(self.apply(key)['status'], 'rejected')
        self.assertEqual(len(self.trace), 1)

    def test_bridge_post_validation_session_race_never_publishes_request(self):
        class ReloadedBridge(Bridge):
            def state(self):
                return {'session_id': 'reloaded'}

        wire = ReloadedBridge(self.path)
        with self.assertRaisesRegex(RuntimeError, 'request_session_mismatch'):
            wire.call(OPERATION, {}, request_id='1' * 32, expected_session='prior')
        self.assertFalse(list(self.path.glob('req-*')))
        self.assertFalse(list(self.path.glob('inbox.json')))


if __name__ == '__main__':
    unittest.main()
