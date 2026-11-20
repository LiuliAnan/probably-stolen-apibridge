from copy import deepcopy
from contextlib import closing
import json
import os
from pathlib import Path
import sqlite3
import subprocess
import sys
import tempfile
import time
import unittest
from unittest.mock import patch

from host.client import Bridge
from host.journal import TaskJournal
from host.tasks import Task, TaskHalt, TaskManager
from test_tasks import FakeBridge


STEPS = [{'operation': 'items.move', 'args': {'item_id': 'exact-test-instance'},
          'verify': [{'path': 'result.verified', 'eq': True}]}]


def receipt(pending, status='completed'):
    return {'request_id': pending['request_id'], 'session_id': 'session', 'status': status,
            'request': {**deepcopy(pending), 'session_id': 'session'}, 'data': {'verified': True}}


class DurableBridge(FakeBridge):
    def call(self, operation, args=None, request_id=None):
        result = super().call(operation, args, request_id)
        if operation != 'state.query' and request_id:
            result = receipt({'request_id': request_id, 'operation': operation, 'args': args or {}})
            self.receipts[request_id] = result
        return result


class RecoveryTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.folder = Path(self.tmp.name)
        self.bridge = DurableBridge()

    def task(self, steps=None):
        journal = TaskJournal(self.folder / 'journal')
        self.addCleanup(journal.close)
        task = Task(self.bridge, steps or STEPS, journal=journal)
        return task, journal

    def restore(self, task, journal):
        journal.close()
        manager = TaskManager(self.bridge, journal_dir=self.folder / 'journal')
        self.addCleanup(manager.close)
        return manager.tasks[task.id], manager

    def test_intent_is_committed_before_external_call(self):
        task, journal = self.task()
        invoke = self.bridge.call

        def inspect(operation, args=None, request_id=None):
            if operation == 'items.move':
                db = sqlite3.connect(journal.directory / 'tasks.sqlite3')
                try:
                    record = json.loads(db.execute('SELECT record FROM tasks').fetchone()[0])
                finally:
                    db.close()
                self.assertEqual(record['pending']['request_id'], request_id)
                self.assertEqual(record['index'], 0)
            return invoke(operation, args, request_id)

        self.bridge.call = inspect
        task.tick()
        self.assertEqual(task.tick()['status'], 'completed')
        self.assertEqual(journal.records()[0]['results'][0]['args'], STEPS[0]['args'])

    def test_write_failure_forbids_publication(self):
        task, journal = self.task()
        with patch.object(journal, 'save', side_effect=OSError('disk full')):
            with self.assertRaises(TaskHalt):
                task.tick()
        self.assertEqual(self.bridge.calls, [])
        self.assertEqual(task.status, 'needs_review')

    def test_recovered_task_does_not_query_or_start_worker_until_explicit_resume(self):
        task, journal = self.task()
        loaded, manager = self.restore(task, journal)
        self.assertEqual(loaded.status, 'paused')
        self.assertEqual(manager.workers, {})
        with patch.object(self.bridge, 'state', side_effect=RuntimeError('offline')):
            self.assertEqual(manager.snapshots()[0]['task_id'], task.id)
        self.assertEqual(self.bridge.calls, [])
        loaded.resume()
        loaded.tick(); loaded.tick()
        self.assertEqual(loaded.status, 'completed')
        self.assertEqual(len(self.bridge.calls), 1)

    def test_completed_history_restores_without_any_dispatch(self):
        task, journal = self.task()
        task.tick(); task.tick()
        loaded, _ = self.restore(task, journal)
        self.assertEqual(loaded.status, 'completed')
        self.assertEqual(len(loaded.results), 1)
        with self.assertRaises(TaskHalt):
            loaded.resume()
        self.assertEqual(len(self.bridge.calls), 1)

    def test_cancelling_completed_task_keeps_valid_terminal_history(self):
        task, journal = self.task()
        task.tick(); task.tick()
        loaded, manager = self.restore(task, journal)
        result = manager.control(loaded.id, 'cancel')
        self.assertEqual(result['status'], 'completed')
        self.assertEqual(len(self.bridge.calls), 1)
        manager.close()
        with TaskJournal(self.folder / 'journal') as reopened:
            self.assertEqual(reopened.records()[0]['status'], 'completed')

    def test_success_receipt_survives_failure_to_checkpoint_it(self):
        task, journal = self.task()
        save = journal.save

        def fail_after_receipt(record):
            if record['results']:
                raise OSError('crash after game receipt')
            save(record)

        with patch.object(journal, 'save', side_effect=fail_after_receipt):
            with self.assertRaises(TaskHalt):
                task.tick()
        loaded, _ = self.restore(task, journal)
        self.assertIsNotNone(loaded.pending)
        loaded.resume(); loaded.tick()
        self.assertEqual(loaded.status, 'completed')
        self.assertEqual(len(self.bridge.calls), 1)

    def test_unknown_partial_and_conflicting_receipts_never_allow_replay(self):
        for kind in ('absent', 'outcome_unknown', 'processing', 'conflict', 'wrong_session'):
            with self.subTest(kind=kind), tempfile.TemporaryDirectory() as directory:
                bridge = DurableBridge(); bridge.timeout = True
                with TaskJournal(directory) as journal:
                    task = Task(bridge, STEPS, journal=journal)
                    task.tick()
                    pending = deepcopy(task.pending)
                    if kind != 'absent':
                        result = receipt(pending, kind if kind in ('outcome_unknown', 'processing') else 'completed')
                        if kind == 'conflict': result['request']['args'] = {'different': True}
                        if kind == 'wrong_session': result['session_id'] = 'other'
                        bridge.receipts[pending['request_id']] = result
                    with self.assertRaises(TaskHalt): task.resume()
                    task.tick()
                    self.assertEqual(len(bridge.calls), 1)
                    self.assertEqual(task.pending, pending)

    def test_invoked_requires_postcondition_and_does_not_redispatch(self):
        task, journal = self.task([{'operation': 'items.move',
            'verify': [{'path': 'state.cash', 'eq': 99}]}])
        invoke = self.bridge.call
        def invoked(operation, args=None, **kwargs):
            result = invoke(operation, args, **kwargs)
            if operation != 'state.query': result['status'] = 'invoked'
            return result
        with patch.object(self.bridge, 'call', side_effect=invoked):
            task.tick()
        loaded, _ = self.restore(task, journal)
        loaded.resume(); loaded.tick(); loaded.tick()
        self.assertEqual(loaded.status, 'running')
        self.assertEqual(len(self.bridge.calls), 1)
        self.bridge.data['cash'] = 99
        loaded.tick()
        self.assertEqual(loaded.status, 'completed')

    def test_rejected_request_can_be_cancelled_but_not_resubmitted_by_resume(self):
        task, journal = self.task()
        self.bridge.timeout = True
        task.tick()
        self.bridge.receipts[task.pending['request_id']] = receipt(task.pending, 'rejected')
        with self.assertRaises(TaskHalt): task.resume()
        self.assertIsNone(task.pending)
        with self.assertRaisesRegex(TaskHalt, 'new_plan'): task.resume()
        loaded, _ = self.restore(task, journal)
        with self.assertRaisesRegex(TaskHalt, 'new_plan'): loaded.resume()
        self.assertEqual(len(self.bridge.calls), 1)

    def test_changed_game_projection_save_or_session_refuses_resume(self):
        task, journal = self.task()
        loaded, _ = self.restore(task, journal)
        original = self.bridge.state
        for field, value in [('session_id', 'restarted'), ('slot_id', 209), ('run_id', 'other')]:
            def changed(field=field, value=value):
                state = original(); state[field] = value; return state
            with patch.object(self.bridge, 'state', side_effect=changed):
                with self.assertRaisesRegex(TaskHalt, 'projection_changed'): loaded.resume()
        self.bridge.data['identity_scope'] = 'new'
        with self.assertRaises(TaskHalt): loaded.resume()
        self.assertEqual(self.bridge.calls, [])

    def test_resume_rechecks_ready_dev_mode_and_guard(self):
        task, journal = self.task([{**STEPS[0], 'guard': [{'path': 'state.cash', 'eq': 100}]}])
        loaded, _ = self.restore(task, journal)
        state = self.bridge.state()
        with patch.object(self.bridge, 'state', return_value={**state, 'native_dev_mode': True}):
            with self.assertRaisesRegex(TaskHalt, 'unavailable'): loaded.resume()
        self.bridge.data['cash'] = 90
        with self.assertRaisesRegex(TaskHalt, 'guard_changed'): loaded.resume()
        self.assertEqual(self.bridge.calls, [])

    def test_resume_rechecks_stop_epoch_after_fresh_observation(self):
        task, journal = self.task()
        loaded, _ = self.restore(task, journal)
        invoke = self.bridge.call
        def interrupt(operation, args=None, **kwargs):
            result = invoke(operation, args, **kwargs)
            self.bridge.epoch += 1
            return result
        with patch.object(self.bridge, 'call', side_effect=interrupt):
            with self.assertRaisesRegex(TaskHalt, 'during_resume'): loaded.resume()
        self.assertEqual(self.bridge.calls, [])

    def test_reconciliation_works_offline_and_never_starts_task(self):
        task, journal = self.task()
        self.bridge.timeout = True; task.tick()
        loaded, manager = self.restore(task, journal)
        self.bridge.receipts[loaded.pending['request_id']] = receipt(loaded.pending)
        with patch.object(self.bridge, 'state', side_effect=RuntimeError('game offline')):
            result = manager.control(task.id, 'reconcile')
        self.assertIsNone(result['pending_request'])
        self.assertEqual(result['status'], 'needs_review')
        self.assertEqual(manager.workers, {})
        self.assertEqual(len(self.bridge.calls), 1)

    def test_cancel_offline_preserves_pending_history_across_restart(self):
        task, journal = self.task()
        self.bridge.timeout = True; task.tick()
        pending = deepcopy(task.pending)
        loaded, manager = self.restore(task, journal)
        result = manager.control(task.id, 'cancel')
        self.assertEqual(result['status'], 'cancelled')
        self.assertEqual(result['pending_request'], pending)
        manager.close()
        with TaskJournal(self.folder / 'journal') as reopened:
            self.assertEqual(reopened.records()[0]['pending'], pending)
            self.assertEqual(reopened.records()[0]['status'], 'cancelled')

    def test_reconciling_cancelled_rejection_never_checkpoints_an_active_task(self):
        task, journal = self.task()
        self.bridge.timeout = True; task.tick()
        task.status = 'cancelled'
        self.bridge.receipts[task.pending['request_id']] = receipt(task.pending, 'rejected')
        save = journal.save
        statuses = []
        def inspect(record):
            statuses.append(record['status']); save(record)
        with patch.object(journal, 'save', side_effect=inspect):
            task.reconcile()
        self.assertEqual(task.status, 'cancelled')
        self.assertEqual(set(statuses), {'cancelled'})
        self.assertIsNone(task.pending)

    def test_second_owner_is_refused_and_close_releases_lease(self):
        task, journal = self.task()
        with self.assertRaisesRegex(RuntimeError, 'already_owned'):
            TaskJournal(journal.directory)
        journal.close()
        with TaskJournal(journal.directory) as reopened:
            self.assertEqual(reopened.records()[0]['task_id'], task.id)

    def test_unknown_schema_or_damaged_task_is_preserved(self):
        for corrupt in ('schema', 'json', 'index', 'status', 'unknown_field'):
            with self.subTest(corrupt=corrupt), tempfile.TemporaryDirectory() as directory:
                with TaskJournal(directory) as journal:
                    task = Task(self.bridge, STEPS, journal=journal)
                database = Path(directory) / 'tasks.sqlite3'
                with closing(sqlite3.connect(database)) as db, db:
                    if corrupt == 'schema':
                        db.execute('PRAGMA user_version=99')
                    else:
                        record = task._record()
                        if corrupt == 'unknown_field':
                            record['future_field'] = 'preserve me'
                        else:
                            record['index' if corrupt == 'index' else 'status'] = -5 if corrupt == 'index' else 'future-status'
                        db.execute('UPDATE tasks SET record=?', ('{' if corrupt == 'json' else json.dumps(record),))
                original = database.read_bytes()
                with self.assertRaises(ValueError):
                    TaskManager(self.bridge, journal_dir=directory)
                self.assertEqual(database.read_bytes(), original)

    def test_process_kill_at_five_boundaries_never_replays_effect(self):
        for stage in ('before_publish', 'after_publish', 'after_effect', 'after_receipt', 'after_step'):
            with self.subTest(stage=stage), tempfile.TemporaryDirectory() as directory:
                folder = Path(directory)
                state = self.bridge.state()
                state.update(online=True, observed_at_ms=time.time() * 1000)
                (folder / 'state.json').write_text(json.dumps(state), encoding='utf-8')
                worker = subprocess.Popen([sys.executable, str(Path(__file__).with_name('recovery_worker.py')), directory, stage],
                    stdout=subprocess.PIPE, stderr=subprocess.PIPE,
                    creationflags=subprocess.CREATE_NO_WINDOW if os.name == 'nt' else 0)
                def wait_for(predicate):
                    deadline = time.monotonic() + 8
                    while not predicate():
                        if worker.poll() is not None:
                            self.fail(worker.communicate()[1].decode())
                        if time.monotonic() > deadline:
                            self.fail('crash boundary not reached: ' + stage)
                        time.sleep(.02)
                try:
                    if stage != 'before_publish':
                        wait_for(lambda: bool(list(folder.glob('req-*.json'))))
                        request_path = next(folder.glob('req-*.json'))
                        request = json.loads(request_path.read_text(encoding='utf-8'))
                        if stage != 'after_publish':
                            (folder / ('dispatch-' + request['request_id'] + '.json')).write_text(json.dumps({'request': request}), encoding='utf-8')
                            request_path.unlink()
                            (folder / 'effect.json').write_text(json.dumps({'count': 1}), encoding='utf-8')
                            (folder / ('res-' + request['request_id'] + '.json')).write_text(json.dumps(receipt(request)), encoding='utf-8')
                    if stage != 'after_publish':
                        wait_for(lambda: (folder / 'boundary.json').exists())
                finally:
                    worker.kill()
                    worker.communicate(timeout=5)
                bridge = DurableBridge()
                bridge.result = Bridge(folder).result
                manager = TaskManager(bridge, journal_dir=folder / 'journal')
                try:
                    loaded = next(iter(manager.tasks.values()))
                    self.assertIn(loaded.status, ('paused', 'needs_review'))
                    self.assertEqual(manager.workers, {})
                    if stage in ('before_publish', 'after_publish'):
                        with self.assertRaises(TaskHalt): loaded.resume()
                        self.assertIsNotNone(loaded.pending)
                    else:
                        loaded.resume(); loaded.tick()
                        self.assertEqual(loaded.index, 1)
                        self.assertEqual(json.loads((folder / 'effect.json').read_text())['count'], 1)
                    self.assertEqual(bridge.calls, [])
                    self.assertEqual(len(list(folder.glob('req-*.json'))), int(stage == 'after_publish'))
                finally:
                    manager.close()


if __name__ == '__main__':
    unittest.main()
