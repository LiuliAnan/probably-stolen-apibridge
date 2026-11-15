from copy import deepcopy
import unittest
from host.tasks import Task, TaskHalt


class FakeBridge:
    def __init__(self):
        self.data = {'ready': True, 'identity_scope': 'scope', 'cash': 100, 'actions': [],
            'trade': {'customer_id': None, 'queue_count': 1, 'can_call': False,
                'arrived': False, 'dialogue_active': False, 'intent': None,
                'can_dismiss': False, 'readiness': {'bell_locked': False,
                    'interaction_blocked': False, 'wait_reason': 'customer_arriving',
                    'negotiation_open': False, 'can_greet': False, 'can_arrange': True, 'can_close_trade': True}}}
        self.stopped = False
        self.epoch = 0
        self.calls = []
        self.receipts = {}
        self.timeout = False

    def state(self):
        return {'session_id': 'session', 'run_id': 'run', 'slot_id': 245, 'ready': True,
            'state': deepcopy(self.data), 'stopped': self.stopped, 'stop_epoch': self.epoch}

    def result(self, request_id):
        return self.receipts.get(request_id)

    def call(self, operation, args=None, request_id=None):
        if operation == 'state.query':
            return {'status': 'completed', 'data': {'data': deepcopy(self.data), 'state_version': 1}}
        self.calls.append((operation, args, request_id))
        if operation == 'bridge.stop':
            self.stopped = True
            self.epoch += 1
        if self.timeout:
            raise TimeoutError('late effect')
        result = {'status': 'completed', 'data': {'verified': True}}
        self.receipts[request_id] = result
        return result


class TaskTests(unittest.TestCase):
    def test_auto_arrival_does_not_wait_for_can_call(self):
        b = FakeBridge(); task = Task(b, [{'kind': 'customer.next'}])
        task.tick()
        self.assertEqual(b.calls, [])
        t = b.data['trade']
        t.update(customer_id='customer:1', arrived=True, intent='SELL', goods=[{'owned':False}])
        t['readiness'].update(negotiation_open=True)
        self.assertEqual(task.tick()['status'], 'completed')
        self.assertEqual(b.calls, [])

    def test_dialogue_flag_cleared_but_native_end_effect_still_pending(self):
        b=FakeBridge();t=b.data['trade']
        t.update(customer_id='customer:1',arrived=True,intent='SELL',goods=[])
        t['readiness'].update(negotiation_open=True,dialogue_flow_pending=True)
        task=Task(b,[{'kind':'customer.next'}])
        self.assertEqual(task.tick()['status'],'running')
        t['readiness']['dialogue_flow_pending']=False
        self.assertEqual(task.tick()['status'],'running')
        t['goods']=[{'owned':False}]
        self.assertEqual(task.tick()['status'],'completed')

    def test_call_and_dismiss_are_not_redispatched_while_transitioning(self):
        b = FakeBridge(); b.data['trade']['can_call'] = True
        task = Task(b, [{'kind': 'customer.next'}]); task.tick(); task.tick()
        self.assertEqual(len(b.calls), 1)
        t = b.data['trade']; t.update(customer_id='customer:1', arrived=True, can_dismiss=True)
        task = Task(b, [{'kind': 'customer.leave', 'customer_id': 'customer:1'}])
        task.tick(); task.tick()
        self.assertEqual(len(b.calls), 2)
        t['customer_id'] = 'customer:2'; t['readiness']['bell_locked'] = True
        self.assertEqual(task.tick()['status'], 'running')
        t['readiness']['bell_locked'] = False
        self.assertEqual(task.tick()['status'], 'completed')

    def test_complete_counter_wait_follows_closing_covering_tablet(self):
        b=FakeBridge();t=b.data['trade']
        t['readiness'].update(negotiation_open=True,counter_goods_complete=False)
        task=Task(b,[{'kind':'trade.close'}, {'kind':'wait','until':[
            {'path':'state.trade.readiness.counter_goods_complete','eq':True}]}])
        task.tick();task.tick()
        self.assertEqual(len(b.calls),1)
        t['readiness']['negotiation_open']=False
        task.tick();task.tick()
        self.assertEqual(task.status,'running')
        t['readiness']['counter_goods_complete']=True
        self.assertEqual(task.tick()['status'],'completed')
        self.assertEqual(len(b.calls),1)

    def test_stop_then_game_resume_never_resumes_task(self):
        b = FakeBridge(); task = Task(b, [{'kind': 'customer.next'}])
        b.stopped = True; b.epoch += 1
        self.assertEqual(task.tick()['status'], 'paused')
        b.stopped = False
        self.assertEqual(task.tick()['status'], 'paused')
        task.resume()
        self.assertEqual(task.status, 'running')
        # Even if F11+F10 happen between polls, epoch records the interruption.
        b.epoch += 1
        self.assertEqual(task.tick()['status'], 'paused')

    def test_timeout_reconciles_same_receipt_without_repeating_effect(self):
        b = FakeBridge(); b.timeout = True
        task = Task(b, [{'operation': 'items.move', 'args': {},
            'verify': [{'path': 'result.verified', 'eq': True}]}])
        self.assertEqual(task.tick()['status'], 'needs_review')
        pending = task.pending['request_id']
        with self.assertRaises(TaskHalt): task.resume()
        b.timeout = False
        b.receipts[pending] = {'status': 'completed', 'data': {'verified': True}}
        task.resume(); task.tick()
        self.assertEqual(task.status, 'completed')
        self.assertEqual(len(b.calls), 1)

    def test_manual_item_movement_guard_stops_next_action(self):
        b = FakeBridge(); b.data['items'] = [{'item_id': 'instance:1', 'container_id': 'stock'}]
        task = Task(b, [{'operation': 'items.move', 'args': {},
            'guard': [{'path': 'state.items.instance:1.container_id', 'eq': 'stock'}],
            'verify': [{'path': 'result.verified', 'eq': True}]}])
        b.data['items'][0]['container_id'] = 'box'
        self.assertEqual(task.tick()['status'], 'paused')
        with self.assertRaises(TaskHalt): task.resume()
        self.assertEqual(b.calls, [])

    def test_unverified_callback_never_replays_and_unknown_never_advances(self):
        b = FakeBridge()
        task = Task(b, [{'operation': 'shop.control', 'args': {'action': 'open'},
            'verify': [{'path': 'state.trade.store_state', 'eq': 1}]}])
        task.tick(); task.tick(); task.tick()
        self.assertEqual(len(b.calls), 1)
        self.assertEqual(task.status, 'running')
        task.deadline = 0
        self.assertEqual(task.tick()['status'], 'paused')
        b.data['trade']['store_state'] = 1
        task.resume(); task.tick()
        self.assertEqual(task.status, 'completed')

    def test_projection_reset_cannot_reuse_instance_ids(self):
        b = FakeBridge(); task = Task(b, [{'kind': 'customer.next'}])
        b.data['identity_scope'] = 'new'
        self.assertEqual(task.tick()['status'], 'needs_review')
        with self.assertRaises(TaskHalt): task.resume()

    def test_afterhours_random_search_timeout_never_rolls_again(self):
        b = FakeBridge(); b.timeout = True
        task = Task(b, [{'operation': 'afterhours.scavenge', 'args': {'expected_attempts': 5},
            'verify': [{'path': 'result.verified', 'eq': True}]}])
        self.assertEqual(task.tick()['status'], 'needs_review')
        request_id = task.pending['request_id']
        with self.assertRaises(TaskHalt): task.resume()
        b.timeout = False
        b.receipts[request_id] = {'status': 'completed', 'data': {'verified': True, 'attempts_after': 4}}
        task.resume(); task.tick()
        self.assertEqual(task.status, 'completed')
        self.assertEqual(b.calls, [('afterhours.scavenge', {'expected_attempts': 5}, request_id)])

    def test_afterhours_visit_exhausted_guard_prevents_second_trip(self):
        b = FakeBridge(); b.data['afterhours'] = {'visits_left_tonight': 0}
        task = Task(b, [{'operation': 'afterhours.travel', 'args': {'location_id': 'commissary'},
            'guard': [{'path': 'state.afterhours.visits_left_tonight', 'eq': 1}],
            'verify': [{'path': 'result.verified', 'eq': True}]}])
        self.assertEqual(task.tick()['status'], 'paused')
        self.assertEqual(b.calls, [])

    def test_network_payment_timeout_uses_original_request_only(self):
        b = FakeBridge(); b.timeout = True
        task = Task(b, [{'operation': 'network.purchase',
            'args': {'upgrade_id': 'BREWER', 'quote_id': 'single-use'},
            'verify': [{'path': 'result.verified', 'eq': True}]}])
        self.assertEqual(task.tick()['status'], 'needs_review')
        original_id = task.pending['request_id']
        with self.assertRaises(TaskHalt): task.resume()
        b.timeout = False
        b.receipts[original_id] = {'status': 'completed', 'data': {'verified': True}}
        task.resume(); task.tick(); task.tick()
        self.assertEqual(task.status, 'completed')
        self.assertEqual(b.calls, [('network.purchase', {'upgrade_id': 'BREWER', 'quote_id': 'single-use'}, original_id)])

    def test_network_quote_intervention_pauses_before_payment(self):
        b = FakeBridge(); b.data['network'] = {'quote_id': 'original'}
        task = Task(b, [{'operation': 'network.purchase', 'args': {'quote_id': 'original'},
            'guard': [{'path': 'state.network.quote_id', 'eq': 'original'}],
            'verify': [{'path': 'result.verified', 'eq': True}]}])
        b.data['network']['quote_id'] = None
        self.assertEqual(task.tick()['status'], 'paused')
        self.assertEqual(b.calls, [])
        with self.assertRaises(TaskHalt): task.resume()

    def test_tool_consumption_and_unpack_timeout_never_repeat(self):
        for operation in ('items.use', 'liquid.transfer', 'items.confirm', 'machines.control', 'trade.order_deliver'):
            with self.subTest(operation=operation):
                b = FakeBridge(); b.timeout = True
                task = Task(b, [{'operation': operation, 'args': {'target_item_id': 'exact-sample'},
                    'verify': [{'path': 'result.verified', 'eq': True}]}])
                self.assertEqual(task.tick()['status'], 'needs_review')
                request_id = task.pending['request_id']
                with self.assertRaises(TaskHalt): task.resume()
                b.timeout = False
                b.receipts[request_id] = {'status': 'completed', 'data': {'verified': True}}
                task.resume(); task.tick(); task.tick()
                self.assertEqual(task.status, 'completed')
                self.assertEqual(len(b.calls), 1)

    def test_diagnostic_routes_remain_in_player_task_scope(self):
        b = FakeBridge()
        for operation in ('tools.read', 'tools.match_label', 'labels.set', 'liquid.transfer', 'machines.inspect', 'machines.controls', 'machines.control', 'chemistry.recipes', 'chemistry.select_recipe', 'trade.order_deliver', 'power.inspect', 'hoppers.inspect', 'hoppers.configure', 'vending.open', 'vending.collect'):
            task = Task(b, [{'operation': operation, 'verify': [{'path': 'result.verified', 'eq': True}]}])
            task.tick()
            self.assertEqual(task.tick()['status'], 'completed')
        with self.assertRaises(ValueError):
            Task(b, [{'operation': 'developer.tools.prepare', 'verify': [{'path': 'result.verified', 'eq': True}]}])
        with self.assertRaises(ValueError):
            Task(b, [{'operation': 'developer.automation.prepare', 'verify': [{'path': 'result.verified', 'eq': True}]}])


if __name__ == '__main__':
    unittest.main()
