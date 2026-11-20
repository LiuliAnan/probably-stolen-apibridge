from copy import deepcopy
import tempfile
import unittest
from host.journal import TaskJournal
from host.tasks import Task, TaskHalt
from test_tasks import FakeBridge


OLD = 'instance:oldscope:1'
NEW = 'instance:newscope:9'


class RebindBridge(FakeBridge):
    def __init__(self):
        super().__init__()
        self.session = 'session'
        self.data['identity_scope'] = 'oldscope'
        self.lineage = 'lineage'
        self.loaded = []
        self.rows = [{'item_id': OLD, 'persistent_id': 'saved-item:run:88', 'count': 1,
                      'unique_in_observed_inventory': True}]

    def state(self):
        return {**super().state(), 'session_id': self.session}

    def call(self, operation, args=None, request_id=None):
        if operation == 'items.identities':
            return {'status': 'completed', 'data': {'scope': self.data['identity_scope'],
                    'slot_id': 245, 'run_id': 'run', 'entries': deepcopy(self.rows)}}
        if operation == 'persistence.inspect':
            return {'status': 'completed', 'data': {'available': True, 'lineage': self.lineage,
                    'loaded_revision': 7, 'loaded_receipts': deepcopy(self.loaded)}}
        result = super().call(operation, args, request_id)
        if request_id:
            result.update(request_id=request_id, session_id=self.session,
                          request={'request_id': request_id, 'session_id': self.session,
                                   'operation': operation, 'args': args or {}})
        return result

    def restart(self):
        self.session = 'new-session'
        self.data['identity_scope'] = 'newscope'
        self.rows[0]['item_id'] = NEW


class RebindingTests(unittest.TestCase):
    def setUp(self):
        self.bridge = RebindBridge()
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.journal = TaskJournal(self.tmp.name)
        self.addCleanup(self.journal.close)

    def task(self, **kwargs):
        steps = [{'operation': 'items.toggle', 'args': {'item_id': OLD},
                  'verify': [{'path': 'state.cash', 'eq': 100}]}]
        return Task(self.bridge, steps, journal=self.journal, rebindable=True, **kwargs)

    def test_explicit_rebind_remains_paused_and_never_dispatches(self):
        task = self.task(); task.pause(stop_game=False)
        self.bridge.restart()
        with self.assertRaisesRegex(TaskHalt, 'projection_changed'):
            task.resume()
        rebound = task.rebind()
        self.assertEqual(rebound['status'], 'paused')
        self.assertEqual(task.steps[0]['args']['item_id'], NEW)
        self.assertEqual(self.bridge.calls, [])
        task.resume(); task.tick()
        self.assertEqual(self.bridge.calls[0][1]['item_id'], NEW)

    def test_rollback_receipt_is_not_proof_in_loaded_save(self):
        task = self.task(); task.tick(); task.pause(stop_game=False)
        self.bridge.restart()
        with self.assertRaisesRegex(TaskHalt, 'effect_not_proven'):
            task.rebind()
        self.assertEqual(task.binding['session_id'], 'session')
        self.assertEqual(len(self.bridge.calls), 1)

    def test_saved_effect_can_verify_without_redispatch(self):
        task = self.task(); task.tick(); task.pause(stop_game=False)
        receipt = task.results[0]
        self.bridge.loaded = [{'request_id': receipt['request_id'], 'session_id': 'session',
                               'operation': 'items.toggle', 'status': 'completed'}]
        self.bridge.restart(); task.rebind(); task.resume()
        self.assertEqual(task.tick()['status'], 'completed')
        self.assertEqual(len(self.bridge.calls), 1)

    def test_unknown_and_ambiguous_and_changed_batch_refused(self):
        for rows in ([], [dict(item_id=NEW, persistent_id='saved-item:run:88', count=2,
                              unique_in_observed_inventory=True)],
                     [dict(item_id=NEW, persistent_id='saved-item:run:88', count=1,
                           unique_in_observed_inventory=False)]):
            with self.subTest(rows=rows):
                self.bridge = RebindBridge(); task = self.task(); task.pause(stop_game=False)
                self.bridge.restart(); self.bridge.rows = rows
                with self.assertRaisesRegex(TaskHalt, 'unmapped_old'):
                    task.rebind()

    def test_wrong_lineage_refused(self):
        task = self.task(); task.pause(stop_game=False); self.bridge.restart(); self.bridge.lineage = 'other'
        with self.assertRaisesRegex(TaskHalt, 'lineage_mismatch'):
            task.rebind()

    def test_copied_slot_never_inherits_source_task_even_with_same_item_ids(self):
        task = self.task(); task.pause(stop_game=False)
        original = self.bridge.state
        self.bridge.state = lambda: {**original(), 'slot_id': 246}
        with self.assertRaisesRegex(TaskHalt, 'lineage_mismatch'):
            task.rebind()
        self.assertEqual(task.binding['slot_id'], 245)
        self.assertEqual(self.bridge.calls, [])

    def test_fork_is_explicit_operator_action_outside_task_scope(self):
        with self.assertRaisesRegex(ValueError, 'outside_player_scope'):
            Task(self.bridge, [{'operation': 'persistence.fork', 'args': {'confirm': True},
                               'verify': [{'path': 'state.ready', 'eq': True}]}])
        self.assertEqual(self.bridge.calls, [])

    def test_fresh_tokens_are_required(self):
        task = self.task(); task.steps[0]['args']['item_token'] = OLD + '@1'
        task.pause(stop_game=False); self.bridge.restart()
        with self.assertRaisesRegex(TaskHalt, 'fresh_action_context'):
            task.rebind()

    def test_rebind_anchor_survives_journal_restore(self):
        task = self.task(); task.pause(stop_game=False)
        restored = Task.restore(self.bridge, self.journal.records()[0], self.journal)
        self.bridge.restart(); restored.rebind()
        self.assertEqual(restored.steps[0]['args']['item_id'], NEW)

    def test_pending_must_reconcile_original_id_first(self):
        task = self.task(); task.pending = {'request_id': 'a'*32, 'operation': 'items.toggle', 'args': {'item_id': OLD}}
        task.pause(stop_game=False); self.bridge.restart()
        with self.assertRaisesRegex(TaskHalt, 'reconcile_original_request'):
            task.rebind()

    def test_native_control_uses_version_from_same_task_observation(self):
        task = self.task(); task.steps[0]['fresh_state_version'] = True
        task.steps[0]['args']['expected_state_version'] = -99
        task.tick()
        self.assertEqual(self.bridge.calls[0][1]['expected_state_version'], 1)
        self.assertEqual(task.results[0]['args']['expected_state_version'], 1)

    def test_invoked_marker_requires_fresh_native_postcondition(self):
        task = self.task(); task.tick(); task.pause(stop_game=False)
        task.results[0]['status'] = 'invoked'
        receipt = task.results[0]
        self.bridge.loaded = [{'request_id': receipt['request_id'], 'session_id': 'session',
                               'operation': 'items.toggle', 'status': 'invoked'}]
        self.bridge.restart(); self.bridge.data['cash'] = 99
        task.rebind(); task.resume(); task.tick()
        self.assertEqual(task.status, 'running')
        self.assertEqual(len(self.bridge.calls), 1)

    def test_historical_result_alone_cannot_resume_after_game_reload(self):
        task = self.task(); task.tick(); task.pause(stop_game=False)
        task.steps[0]['verify'] = [{'path': 'result.verified', 'eq': True}]
        receipt = task.results[0]
        self.bridge.loaded = [{'request_id': receipt['request_id'], 'session_id': 'session',
                               'operation': 'items.toggle', 'status': 'completed'}]
        self.bridge.restart()
        with self.assertRaisesRegex(TaskHalt, 'requires_fresh_state_condition'):
            task.rebind()
