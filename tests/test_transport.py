import json
from pathlib import Path
import tempfile
import time
import unittest
from unittest.mock import patch
from concurrent.futures import ThreadPoolExecutor
import os
import threading
from host.client import Bridge


class TransportTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.folder = Path(self.tmp.name)
        self.bridge = Bridge(self.folder)
        self.request_id = 'a' * 32
        self.write('state.json', {'online': True, 'session_id': 'test', 'observed_at_ms': time.time() * 1000})

    def write(self, name, data):
        (self.folder / name).write_text(json.dumps(data), encoding='utf-8')

    def test_timeout_then_same_id_never_resubmits(self):
        with self.assertRaises(TimeoutError):
            self.bridge.call('developer.f9.execute', {'name': 'Add 500 Credit'}, timeout=.01, request_id=self.request_id)
        path = self.folder / f'req-{self.request_id}.json'
        original = path.read_bytes()
        req = json.loads(original)
        self.write(f'dispatch-{self.request_id}.json', {'request': req})
        path.unlink()
        with self.assertRaises(TimeoutError):
            self.bridge.call(req['operation'], req['args'], timeout=.01, request_id=self.request_id)
        self.assertFalse(path.exists())
        self.write(f'res-{self.request_id}.json', {'request': req, 'status': 'completed'})
        self.assertEqual(self.bridge.call(req['operation'], req['args'], request_id=self.request_id)['status'], 'completed')

    def test_id_conflict_is_rejected_for_request_dispatch_and_result(self):
        req = {'operation': 'one', 'args': {'x': 1}}
        for prefix in ['req', 'dispatch', 'res']:
            with self.subTest(prefix=prefix):
                path = self.folder / f'{prefix}-{self.request_id}.json'
                self.write(path.name, req if prefix == 'req' else {'request': req})
                with self.assertRaisesRegex(RuntimeError, 'request_id_conflict'):
                    self.bridge.call('two', request_id=self.request_id)
                path.unlink()

    def test_stale_heartbeat_cannot_submit(self):
        self.write('state.json', {'online': True, 'observed_at_ms': 0})
        with self.assertRaisesRegex(RuntimeError, 'stale'):
            self.bridge.call('saves.load', {'slot_id': 209})
        self.assertFalse(list(self.folder.glob('req-*')))

    def test_invalid_ids_cannot_escape_folder(self):
        for value in ['../state', 'A' * 32, 'a' * 31]:
            with self.assertRaises(ValueError):
                self.bridge.result(value)

    def test_partial_result_is_not_receipt(self):
        (self.folder / f'res-{self.request_id}.json').write_text('{', encoding='utf-8')
        self.assertIsNone(self.bridge.result(self.request_id))

    def test_heartbeat_partial_write_retries_read_without_submitting(self):
        (self.folder / 'state.json').write_text('{', encoding='utf-8')
        def finish_publication(_):
            self.assertFalse(list(self.folder.glob('req-*')))
            self.write('state.json', {'online': True, 'session_id': 'same-session', 'observed_at_ms': time.time()*1000})
        with patch('host.client.time.sleep', side_effect=finish_publication):
            self.assertEqual(self.bridge.state()['session_id'], 'same-session')
        self.assertFalse(list(self.folder.glob('req-*')))

    def test_competing_submitters_cannot_replace_request(self):
        publish = os.link
        rendezvous = threading.Barrier(2)

        def link(source, destination):
            if Path(destination).name.startswith('req-'):
                rendezvous.wait(timeout=3)
            publish(source, destination)

        def submit(operation):
            try:
                self.bridge.call(operation, timeout=.1, request_id=self.request_id)
            except Exception as error:
                return operation, error

        with patch('host.client.os.link', side_effect=link), ThreadPoolExecutor(2) as workers:
            pending = [workers.submit(submit, name) for name in ['first', 'second']]
            results = [future.result(timeout=5) for future in pending]
        winner = next(name for name, error in results if isinstance(error, TimeoutError))
        loser = next(error for name, error in results if name != winner)
        self.assertEqual(str(loser), 'request_id_conflict')
        request = json.loads((self.folder / f'req-{self.request_id}.json').read_text(encoding='utf-8'))
        self.assertEqual(request['operation'], winner)
        self.assertFalse(list(self.folder.glob('*.tmp')))

    def test_hint_collision_preserves_both_original_requests(self):
        for rid in ('a' * 32, 'b' * 32):
            with self.assertRaises(TimeoutError):
                self.bridge.call('state.query', {'resource': rid}, timeout=.01, request_id=rid)
        hint = self.bridge.read(self.folder / 'inbox.json')
        self.assertEqual(hint['request_file'], 'req-' + 'a' * 32 + '.json')
        self.assertEqual(len(list(self.folder.glob('req-*.json'))), 2)
        self.assertFalse(list(self.folder.glob('*.tmp')))

    def test_hint_failure_still_reconciles_published_request(self):
        publish = os.link
        def link(source, destination):
            if Path(destination).name == 'inbox.json':
                request = self.bridge.read(self.folder / ('req-' + self.request_id + '.json'))
                self.write('res-' + self.request_id + '.json', {'request': request, 'status': 'completed'})
                raise OSError('optional hint unavailable')
            return publish(source, destination)
        with patch('host.client.os.link', side_effect=link):
            self.assertEqual(self.bridge.call('state.query', request_id=self.request_id)['status'], 'completed')
        self.assertFalse(list(self.folder.glob('*.tmp')))

    def test_lost_hint_is_republished_with_original_request_bytes(self):
        first = []
        def consume_hint(_):
            hint = self.bridge.read(self.folder / 'inbox.json')
            if not hint:
                return
            request = (self.folder / hint['request_file']).read_bytes()
            (self.folder / 'inbox.json').unlink()
            if not first:
                first.append(request)  # Lost before dispatch.
            else:
                self.assertEqual(request, first[0])
                self.write('res-' + self.request_id + '.json', {'request': json.loads(request), 'status': 'completed'})
        with patch('host.client.time.sleep', side_effect=consume_hint):
            self.assertEqual(self.bridge.call('state.query', timeout=2, request_id=self.request_id)['status'], 'completed')
        self.assertEqual(len(list(self.folder.glob('req-*'))), 1)

    def test_observer_wakes_before_cached_task_conditions_are_returned(self):
        heartbeat = {'online': True, 'session_id': 'test', 'ready': True,
                     'observed_at_ms': time.time()*1000, 'observation_mode': 'on_demand',
                     'projection_live': False, 'state': {'cash': 10}}
        self.write('state.json', heartbeat)
        def wake(_):
            lease = self.bridge.read(self.folder / 'observer.json')
            self.assertEqual(lease['session_id'], 'test')
            self.assertGreater(lease['expires_at_ms'], time.time()*1000)
            self.assertFalse(list(self.folder.glob('req-*')))
            self.write('state.json', dict(heartbeat, projection_live=True, state={'cash': 20}))
        with patch('host.client.time.sleep', side_effect=wake):
            self.assertEqual(self.bridge.state()['state']['cash'], 20)

    def test_session_change_during_wake_does_not_submit(self):
        self.write('state.json', {'online': True, 'session_id': 'test', 'ready': True,
                                 'observed_at_ms': time.time()*1000, 'observation_mode': 'on_demand', 'projection_live': False})
        def change(_):
            self.write('state.json', {'online': True, 'session_id': 'different'})
        with patch('host.client.time.sleep', side_effect=change):
            with self.assertRaisesRegex(RuntimeError, 'session changed'):
                self.bridge.call('action.execute')
        self.assertFalse(list(self.folder.glob('req-*')))

    def test_disabled_bridge_cannot_submit_or_start_observer(self):
        self.write('state.json', {'online': True, 'session_id': 'test', 'bridge_enabled': False,
                                 'observed_at_ms': time.time()*1000, 'observation_mode': 'on_demand'})
        with self.assertRaisesRegex(RuntimeError, 'disabled'):
            self.bridge.call('state.query')
        self.assertFalse(list(self.folder.glob('req-*')))
        self.assertFalse((self.folder / 'observer.json').exists())

    def light_state(self, **overrides):
        state = {'online': True, 'session_id': 'test', 'ready': True, 'observed_at_ms': time.time() * 1000,
                 'observation_mode': 'on_demand', 'projection_live': False, 'light_state_query': True}
        self.write('state.json', state | overrides)

    def test_passive_heartbeat_neither_wakes_nor_writes_observer(self):
        self.light_state()
        self.assertFalse(self.bridge.heartbeat()['projection_live'])
        self.assertFalse((self.folder / 'observer.json').exists())

    def test_light_query_and_diagnostics_submit_from_idle_without_lease(self):
        self.light_state()
        for op, args, fn in [('state.query', {'resource': 'finance', 'capture': 'light'}, self.bridge.query_light),
                             ('performance.inspect', {}, self.bridge.call), ('performance.reset', {}, self.bridge.call)]:
            with self.subTest(op=op):
                with self.assertRaises(TimeoutError):
                    fn('finance' if op == 'state.query' else op, timeout=.01, request_id=self.request_id)
                req = self.folder / f'req-{self.request_id}.json'
                self.assertEqual(json.loads(req.read_text(encoding='utf-8'))['args'], args)
                self.assertFalse((self.folder / 'observer.json').exists())
                req.unlink()

    def test_explicit_light_query_declines_unsupported_game_before_submission(self):
        self.light_state(light_state_query=False)
        with self.assertRaisesRegex(RuntimeError, 'does not support light'):
            self.bridge.query_light('finance', request_id=self.request_id)
        self.assertFalse(list(self.folder.glob('req-*')))
        self.assertFalse((self.folder / 'observer.json').exists())

    def test_light_helper_rejects_non_whitelisted_resource(self):
        with self.assertRaisesRegex(ValueError, 'only finance'):
            self.bridge.query_light('actions', request_id=self.request_id)
        self.assertFalse(list(self.folder.glob('req-*')))

    def test_light_retry_with_expired_or_offline_heartbeat_can_read_original_receipt(self):
        self.light_state()
        with self.assertRaises(TimeoutError):
            self.bridge.query_light('shop', timeout=.01, request_id=self.request_id)
        req = self.folder / f'req-{self.request_id}.json'
        old_intent = json.loads(req.read_text(encoding='utf-8'))
        self.write(f'dispatch-{self.request_id}.json', {'request': old_intent})
        req.unlink()
        self.write('state.json', {'online': False})
        self.write(f'res-{self.request_id}.json', {'request': old_intent, 'status': 'completed'})
        self.assertEqual(self.bridge.query_light('shop', request_id=self.request_id)['status'], 'completed')
        self.assertFalse(req.exists())
        self.assertFalse((self.folder / 'observer.json').exists())

    def test_only_explicit_light_queries_use_the_short_initial_receipt_wait(self):
        self.light_state(projection_live=True)
        for args, expected_sleep in [({'resource': 'finance', 'capture': 'light'}, .012),
                                     ({'resource': 'finance'}, .05)]:
            with self.subTest(args=args):
                path = self.folder / f'res-{self.request_id}.json'

                def publish_receipt(seconds):
                    self.assertEqual(seconds, expected_sleep)
                    req = self.bridge.read(self.folder / f'req-{self.request_id}.json')
                    self.write(path.name, {'request': req, 'status': 'completed'})

                with patch('host.client.time.sleep', side_effect=publish_receipt):
                    self.assertEqual(self.bridge.call('state.query', args, request_id=self.request_id)['status'], 'completed')
                path.unlink()
                (self.folder / f'req-{self.request_id}.json').unlink()

    def test_light_query_respects_disabled_or_stale_bridge(self):
        for override, error in [({'bridge_enabled': False}, 'disabled'), ({'observed_at_ms': 0}, 'stale')]:
            self.light_state(**override)
            with self.assertRaisesRegex(RuntimeError, error):
                self.bridge.query_light('run', request_id=self.request_id)
            self.assertFalse(list(self.folder.glob('req-*')))
        self.assertFalse((self.folder / 'observer.json').exists())

    def test_observer_sharing_violation_accepts_existing_same_session_lease(self):
        self.write('observer.json', {'session_id': 'test', 'expires_at_ms': time.time()*1000 + 2500})
        with patch('host.client.os.replace', side_effect=PermissionError('Windows reader')):
            self.bridge._observe('test')
        self.assertFalse(list(self.folder.glob('*.tmp')))

    def test_observer_renews_immediately_for_new_game_session(self):
        self.bridge._observe('old')
        self.bridge._observe('new')
        self.assertEqual(self.bridge.read(self.folder / 'observer.json')['session_id'], 'new')

    def test_observer_sharing_violation_with_other_session_cannot_submit(self):
        self.write('state.json', {'online': True, 'session_id': 'test', 'ready': True,
                                 'observed_at_ms': time.time()*1000, 'observation_mode': 'on_demand', 'projection_live': False})
        self.write('observer.json', {'session_id': 'old', 'expires_at_ms': time.time()*1000 + 2500})
        with patch('host.client.os.replace', side_effect=PermissionError('Windows reader')):
            with self.assertRaisesRegex(RuntimeError, 'lease is busy'):
                self.bridge.call('action.execute')
        self.assertFalse(list(self.folder.glob('req-*')))
        self.assertFalse(list(self.folder.glob('*.tmp')))


if __name__ == '__main__':
    unittest.main()
