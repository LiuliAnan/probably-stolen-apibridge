"""Optional loopback HTTP facade over the local file transport."""
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
import threading
from .client import Bridge
from .tasks import TaskManager

bridge = Bridge()
writer = threading.Lock()
tasks = TaskManager(bridge)


class Handler(BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def reply(self, code, value):
        body = json.dumps(value, ensure_ascii=False).encode('utf-8')
        self.send_response(code)
        self.send_header('Content-Type', 'application/json; charset=utf-8')
        self.send_header('Content-Length', str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def trusted(self):
        return not self.headers.get('Origin') and self.headers.get('Host') in ('127.0.0.1:18766', 'localhost:18766')

    def do_GET(self):
        if not self.trusted():
            return self.reply(403, {'error': 'local_backend_only'})
        try:
            if self.path == '/health':
                return self.reply(200, {'host': 'APIbridge', 'model_calls': 0})
            if self.path == '/state':
                return self.reply(200, bridge.state())
            if self.path.startswith('/result/'):
                return self.reply(200, bridge.result(self.path.removeprefix('/result/')))
            if self.path.startswith('/tasks/'):
                return self.reply(200, tasks.tasks[self.path.removeprefix('/tasks/')].snapshot())
            self.reply(404, {'error': 'not_found'})
        except Exception as exc:
            self.reply(503, {'error': str(exc)})

    def do_POST(self):
        if not self.trusted() or not (self.path == '/call' or self.path == '/tasks' or self.path.startswith('/tasks/')):
            return self.reply(403, {'error': 'local_backend_only'})
        if self.headers.get('Content-Type', '').split(';')[0] != 'application/json':
            return self.reply(415, {'error': 'json_required'})
        try:
            size = int(self.headers.get('Content-Length', '0'))
            if not 0 < size <= 32768:
                return self.reply(413, {'error': 'invalid_body_size'})
            data = json.loads(self.rfile.read(size))
            if self.path == '/tasks':
                return self.reply(200, tasks.create(data['steps'], data.get('name', 'APIbridge task')))
            if self.path.startswith('/tasks/'):
                return self.reply(200, tasks.control(self.path.removeprefix('/tasks/'), data['action']))
            with writer:
                if any(t.status == 'running' for t in tasks.tasks.values()) and data['operation'] not in ('state.query', 'capabilities.list', 'bridge.stop', 'bridge.resume'):
                    return self.reply(409, {'error': 'task_active_stop_before_external_dispatch'})
                result = bridge.call(data['operation'], data.get('args', {}), request_id=data.get('request_id'))
            self.reply(200, result)
        except TimeoutError as exc:
            self.reply(504, {'error': str(exc), 'status': 'outcome_unknown'})
        except Exception as exc:
            self.reply(400, {'error': str(exc)})


if __name__ == '__main__':
    print('APIbridge local host: 127.0.0.1:18766; no model configured')
    ThreadingHTTPServer(('127.0.0.1', 18766), Handler).serve_forever()
