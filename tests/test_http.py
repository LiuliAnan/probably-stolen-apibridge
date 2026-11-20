import http.client
import json
import threading
import tempfile
import time
import unittest
from unittest.mock import Mock
from http.server import ThreadingHTTPServer
from host import server
from host.tasks import TaskManager
from test_tasks import FakeBridge


class HttpTests(unittest.TestCase):
    def setUp(self):
        self.original = server.bridge
        self.original_tasks = server.tasks
        server.bridge = Mock()
        server.tasks = TaskManager(server.bridge)
        server.bridge.call.return_value = {'status': 'completed'}
        self.http = ThreadingHTTPServer(('127.0.0.1', 0), server.Handler)
        self.thread = threading.Thread(target=self.http.serve_forever, daemon=True)
        self.thread.start()

    def tearDown(self):
        self.http.shutdown()
        self.http.server_close()
        self.thread.join()
        server.bridge = self.original
        server.tasks.close()
        server.tasks = self.original_tasks

    def request(self, method, path, payload=None, extra=None):
        connection = http.client.HTTPConnection('127.0.0.1', self.http.server_port, timeout=2)
        headers = {'Host': '127.0.0.1:18766', 'Content-Type': 'application/json'}
        headers.update(extra or {})
        connection.request(method, path, body=json.dumps(payload) if payload else None, headers=headers)
        response = connection.getresponse()
        result = response.status, json.loads(response.read())
        connection.close()
        return result

    def test_local_call_and_health(self):
        self.assertEqual(self.request('GET', '/health')[0], 200)
        self.assertEqual(self.request('POST', '/call', {'operation': 'saves.list'}), (200, {'status': 'completed'}))
        server.bridge.call.assert_called_once()

    def test_foreign_host_and_browser_origin_cannot_dispatch(self):
        for headers in [{'Origin': 'https://example.org'}, {'Host': 'example.org'}]:
            self.assertEqual(self.request('POST', '/call', {'operation': 'saves.load'}, headers)[0], 403)
        server.bridge.call.assert_not_called()

    def test_task_progress_stop_and_explicit_resume(self):
        b=FakeBridge();server.bridge=b;server.tasks=TaskManager(b)
        code, task=self.request('POST','/tasks',{'steps':[{'kind':'wait','until':[{'path':'state.cash','eq':-1}]}]})
        self.assertEqual(code,200)
        path='/tasks/'+task['task_id']
        self.assertEqual(self.request('GET',path)[1]['status'],'running')
        self.assertEqual(self.request('POST','/call',{'operation':'items.move'})[0],409)
        self.assertEqual(self.request('POST',path,{'action':'stop'})[1]['status'],'paused')
        self.assertTrue(b.stopped)
        self.assertEqual(self.request('POST',path,{'action':'resume'})[0],400)
        b.stopped=False
        self.assertEqual(self.request('POST',path,{'action':'resume'})[1]['status'],'running')
        self.assertEqual(self.request('POST',path,{'action':'cancel'})[1]['status'],'cancelled')

    def test_durable_task_listing_and_explicit_resume_after_host_restart(self):
        from test_recovery import DurableBridge
        b = DurableBridge(); server.bridge = b
        with tempfile.TemporaryDirectory() as directory:
            server.tasks = TaskManager(b, journal_dir=directory)
            code, created = self.request('POST', '/tasks', {'name': '恢复任务', 'steps': [
                {'operation': 'items.move', 'verify': [{'path': 'state.cash', 'eq': 99}]}]})
            self.assertEqual(code, 200)
            deadline = time.monotonic() + 3
            while not server.tasks.tasks[created['task_id']].results:
                self.assertLess(time.monotonic(), deadline)
                time.sleep(.01)
            server.tasks.close()
            server.tasks = TaskManager(b, journal_dir=directory)
            rows = self.request('GET', '/tasks')[1]
            self.assertEqual(len(rows), 1)
            self.assertEqual(rows[0]['task_id'], created['task_id'])
            self.assertEqual(rows[0]['status'], 'paused')
            self.assertEqual(server.tasks.workers, {})
            b.data['cash'] = 99
            path = '/tasks/' + created['task_id']
            self.assertEqual(self.request('POST', path, {'action': 'resume'})[0], 200)
            deadline = time.monotonic() + 3
            while server.tasks.tasks[created['task_id']].status != 'completed':
                self.assertLess(time.monotonic(), deadline)
                time.sleep(.01)
            self.assertEqual(len(b.calls), 1)
            server.tasks.close()


if __name__ == '__main__':
    unittest.main()
