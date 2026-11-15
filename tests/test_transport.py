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


if __name__ == '__main__':
    unittest.main()
