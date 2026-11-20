"""S5 admission and recovery boundaries that must never authorize a new effect."""
from copy import deepcopy
from contextlib import closing
import tempfile
import unittest
from unittest.mock import patch

from host.journal import TaskJournal
from host.tasks import Task, TaskHalt, TaskManager
from test_recovery import DurableBridge, STEPS, receipt
from test_rebinding import RebindBridge, OLD


class S5BoundaryTests(unittest.TestCase):
    def test_top_level_not_ready_blocks_stale_player_projection(self):
        bridge = DurableBridge()
        task = Task(bridge, STEPS)
        state = bridge.state()
        state['ready'] = False  # Deliberately retain the previous ready projection.
        with patch.object(bridge, 'state', return_value=state):
            self.assertEqual(task.tick()['status'], 'paused')
            with self.assertRaisesRegex(TaskHalt, 'projection_unavailable'):
                task.resume()
        self.assertEqual(bridge.calls, [])

    def test_native_dialog_stops_task_and_cancellation_does_not_resume_it(self):
        bridge = DurableBridge()
        task = Task(bridge, STEPS)
        state = bridge.state()
        state['load_dialog'] = {'open': True, 'text': 'native warning'}
        with patch.object(bridge, 'state', return_value=state):
            self.assertEqual(task.tick()['reason'], 'native_load_confirmation_pending')
            with self.assertRaisesRegex(TaskHalt, 'native_load_confirmation_pending'):
                task.resume()
            with self.assertRaisesRegex(ValueError, 'projection_not_ready'):
                Task(bridge, STEPS)
        self.assertEqual(task.tick()['status'], 'paused')
        self.assertEqual(bridge.calls, [])
        task.resume()
        task.tick(); task.tick()
        self.assertEqual(task.status, 'completed')
        self.assertEqual(len(bridge.calls), 1)

    def test_warning_appearing_during_resume_keeps_task_paused(self):
        bridge = DurableBridge()
        task = Task(bridge, STEPS)
        task.pause(stop_game=False)
        before = bridge.state()
        after = {**before, 'load_dialog': {'open': True}}
        with patch.object(bridge, 'state', side_effect=[before, after]):
            with self.assertRaisesRegex(TaskHalt, 'changed_during_resume'):
                task.resume()
        self.assertEqual(task.status, 'paused')
        self.assertTrue(task.stop_requested.is_set())
        self.assertEqual(bridge.calls, [])

    def test_native_dialog_forbids_rebinding_without_observing_new_ids(self):
        bridge = RebindBridge()
        task = Task(bridge, [{'operation': 'items.toggle', 'args': {'item_id': OLD},
                             'verify': [{'path': 'state.cash', 'eq': 100}]}], rebindable=True)
        task.pause(stop_game=False)
        bridge.restart()
        state = {**bridge.state(), 'load_dialog': {'open': True}}
        with patch.object(bridge, 'state', return_value=state), patch.object(bridge, 'call') as invoke:
            with self.assertRaisesRegex(TaskHalt, 'unavailable_for_rebinding'):
                task.rebind()
            invoke.assert_not_called()

    def test_different_run_same_slot_and_lineage_cannot_rebind(self):
        bridge = RebindBridge()
        task = Task(bridge, [{'operation': 'shop.ledger',
                             'verify': [{'path': 'state.ready', 'eq': True}]}], rebindable=True)
        task.pause(stop_game=False)
        state = {**bridge.state(), 'run_id': 'different-run'}
        with patch.object(bridge, 'state', return_value=state):
            with self.assertRaisesRegex(TaskHalt, 'save_or_lineage_mismatch'):
                task.rebind()
            with self.assertRaisesRegex(TaskHalt, 'projection_changed'):
                task.resume()
        self.assertEqual(bridge.calls, [])

    def test_unknown_receipt_survives_repeated_host_restarts_and_cancel(self):
        with tempfile.TemporaryDirectory() as folder:
            bridge = DurableBridge()
            bridge.timeout = True
            journal = TaskJournal(folder)
            task = Task(bridge, STEPS, journal=journal)
            task.tick()
            pending = deepcopy(task.pending)
            native = receipt(pending, 'outcome_unknown')
            native['data'] = {'reason': 'previous_dispatch_without_receipt_no_replay'}
            bridge.receipts[pending['request_id']] = native
            journal.close()
            for _ in range(2):
                with closing(TaskManager(bridge, journal_dir=folder)) as manager:
                    restored = manager.tasks[task.id]
                    restored.reconcile()
                    self.assertEqual(restored.status, 'needs_review')
                    self.assertEqual(restored.pending, pending)
                    with self.assertRaisesRegex(TaskHalt, 'pending_effect_not_confirmed_no_replay'):
                        restored.resume()
                    restored.tick()
                    self.assertEqual(restored.index, 0)
                    self.assertEqual(restored.results, [])
            with closing(TaskManager(bridge, journal_dir=folder)) as manager:
                cancelled = manager.control(task.id, 'cancel')
                self.assertEqual(cancelled['status'], 'cancelled')
                self.assertEqual(cancelled['pending_request'], pending)
                manager.tasks[task.id].reconcile()
                self.assertEqual(manager.tasks[task.id].status, 'cancelled')
            self.assertEqual(sum(op == 'items.move' for op, _, _ in bridge.calls), 1)
            self.assertEqual(sum(op == 'bridge.stop' for op, _, _ in bridge.calls), 1)


if __name__ == '__main__':
    unittest.main()
