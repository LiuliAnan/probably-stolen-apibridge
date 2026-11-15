"""Local client. Requests are never automatically replayed after a timeout."""
from __future__ import annotations

import argparse
import json
import os
from pathlib import Path
import re
import time
import uuid


def default_folder() -> Path:
    return Path(os.environ['USERPROFILE']) / 'AppData/LocalLow/Questing Goose Studio/Probably Stolen/ModData/apibridge'


class Bridge:
    def __init__(self, folder=None):
        # Use the physical directory for exclusive temporary files and hard links
        # when the game's data path is redirected through a directory junction.
        self.folder = (Path(folder) if folder else default_folder()).resolve()

    @staticmethod
    def read(path):
        # The game writes with its official helper; tolerate an in-progress write.
        try:
            return json.loads(path.read_text(encoding='utf-8-sig'))
        except (OSError, ValueError):
            return None

    def state(self, max_age=5):
        data = self.read(self.folder / 'state.json')
        # Native file-helper publication is not atomic. Retry only the read, before submitting anything.
        for _ in range(5):
            if data is not None:
                break
            time.sleep(.02)
            data = self.read(self.folder / 'state.json')
        if not data or not data.get('online'):
            raise RuntimeError('APIbridge is not running in the game')
        if time.time() * 1000 - data.get('observed_at_ms', 0) > max_age * 1000:
            raise RuntimeError('Game heartbeat is stale; no command submitted')
        return data

    def result(self, request_id):
        self._validate_id(request_id)
        return self.read(self.folder / f'res-{request_id}.json')

    @staticmethod
    def _validate_id(request_id):
        if not re.fullmatch('[a-f0-9]{32}', request_id):
            raise ValueError('request_id must be 32 lowercase hexadecimal characters')

    @staticmethod
    def _same(request, operation, args):
        return request.get('operation') == operation and request.get('args', {}) == args

    def call(self, operation, args=None, timeout=65, request_id=None):
        args = {} if args is None else args
        if not isinstance(args, dict):
            raise ValueError('args must be an object')
        request_id = request_id or uuid.uuid4().hex
        self._validate_id(request_id)
        existing = self.result(request_id)
        if existing is not None:
            if not self._same(existing.get('request', {}), operation, args):
                raise RuntimeError('request_id_conflict')
            return existing
        request_path = self.folder / f'req-{request_id}.json'
        dispatch = self.read(self.folder / f'dispatch-{request_id}.json')
        previous = self.read(request_path) or (dispatch or {}).get('request')
        if previous:
            if not self._same(previous, operation, args):
                raise RuntimeError('request_id_conflict')
            # Existing request/dispatch: wait for its receipt; do not resubmit.
        else:
            state = self.state()
            request = {
                'request_id': request_id, 'session_id': state['session_id'],
                'operation': operation, 'args': args,
                'expires_at_ms': int((time.time() + min(timeout, 90)) * 1000),
            }
            encoded = json.dumps(request, ensure_ascii=False).encode('utf-8')
            if len(encoded) > 32768:
                raise ValueError('request is too large')
            tmp = self.folder / f'.{request_id}.{uuid.uuid4().hex}.tmp'
            with tmp.open('xb') as handle:
                handle.write(encoded)
                handle.flush()
                os.fsync(handle.fileno())
            try:
                # Atomic publication without replacing another submitter's intent.
                os.link(tmp, request_path)
            except FileExistsError:
                competing = self.read(request_path)
                if not competing or not self._same(competing, operation, args):
                    raise RuntimeError('request_id_conflict')
            finally:
                tmp.unlink(missing_ok=True)
        # Optional fast-path hint: atomically publish without overwriting another client.
        # A missed hint is recovered by the game's periodic legacy request scan.
        hint_tmp = self.folder / f'.inbox.{uuid.uuid4().hex}.tmp'
        try:
            hint_tmp.write_text(json.dumps({'request_file': request_path.name}), encoding='utf-8')
            try:
                os.link(hint_tmp, self.folder / 'inbox.json')
            except FileExistsError:
                pass
        except OSError:
            # Original request is already published. Hint failure must not interrupt
            # receipt reconciliation or turn into an apparent pre-dispatch failure.
            pass
        finally:
            hint_tmp.unlink(missing_ok=True)
        deadline = time.monotonic() + timeout
        while time.monotonic() < deadline:
            result = self.result(request_id)
            if result is not None:
                if not self._same(result.get('request', {}), operation, args):
                    raise RuntimeError('request_id_conflict')
                return result
            time.sleep(.05)
        raise TimeoutError(f'Outcome unknown for {request_id}; inspect the same request_id. No replay was sent.')


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('operation', nargs='?', default='state')
    parser.add_argument('arguments', nargs='?', default='{}')
    parser.add_argument('--folder')
    parser.add_argument('--timeout', type=float, default=65)
    parser.add_argument('--request-id')
    options = parser.parse_args()
    bridge = Bridge(options.folder)
    if options.operation == 'state':
        value = bridge.state()
    elif options.operation == 'result':
        value = bridge.result(options.arguments)
    else:
        value = bridge.call(options.operation, json.loads(options.arguments), options.timeout, options.request_id)
    print(json.dumps(value, ensure_ascii=False, indent=2))


if __name__ == '__main__':
    main()
