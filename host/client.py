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
        self._next_observer = 0.0
        self._observer_session = None

    @staticmethod
    def read(path):
        # The game writes with its official helper; tolerate an in-progress write.
        try:
            return json.loads(path.read_text(encoding='utf-8-sig'))
        except (OSError, ValueError):
            return None

    def heartbeat(self, max_age=5):
        """Read the existing heartbeat without renewing the full observation lease."""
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
        if data.get('bridge_enabled') is False:
            raise RuntimeError('APIbridge is disabled in mod configuration')
        return data

    def state(self, max_age=5):
        data = self.heartbeat(max_age)
        if data.get('observation_mode') == 'on_demand' and not data.get('stopped'):
            self._observe(data['session_id'])
            # Wake an idle projection before a Task can consume its cached conditions.
            deadline = time.monotonic() + 3
            while data.get('ready') and not data.get('projection_live'):
                if time.monotonic() >= deadline:
                    raise RuntimeError('Game observation did not wake; no command submitted')
                time.sleep(.05)
                refreshed = self.read(self.folder / 'state.json')
                if refreshed is None:
                    continue
                if not refreshed.get('online') or refreshed.get('session_id') != data['session_id']:
                    raise RuntimeError('Game session changed while observing; no command submitted')
                data = refreshed
        return data

    def _observe(self, session):
        if self._observer_session == session and time.monotonic() < self._next_observer:
            return
        tmp = self.folder / f'.observer.{uuid.uuid4().hex}.tmp'
        try:
            tmp.write_text(json.dumps({'session_id': session, 'expires_at_ms': int(time.time()*1000)+3000}), encoding='utf-8')
            for attempt in range(5):
                try:
                    os.replace(tmp, self.folder / 'observer.json')
                    self._next_observer = time.monotonic() + 1
                    self._observer_session = session
                    return
                except PermissionError:
                    # Windows readers can briefly deny replacement. Another client's
                    # valid lease already keeps this exact game session awake.
                    current = self.read(self.folder / 'observer.json') or {}
                    if current.get('session_id') == session and current.get('expires_at_ms', 0) >= time.time()*1000 + 1000:
                        self._next_observer = time.monotonic() + .5
                        self._observer_session = session
                        return
                    time.sleep(.02)
            raise RuntimeError('Game observer lease is busy; no command submitted')
        finally:
            tmp.unlink(missing_ok=True)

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

    def query_light(self, resource, timeout=65, request_id=None):
        """Read finance/run/shop without acquiring an action-capable snapshot."""
        if resource not in ('finance', 'run', 'shop'):
            raise ValueError('light query supports only finance, run and shop')
        return self.call('state.query', {'resource': resource, 'capture': 'light'}, timeout=timeout, request_id=request_id)

    def call(self, operation, args=None, timeout=65, request_id=None, *, expected_session=None):
        args = {} if args is None else args
        if not isinstance(args, dict):
            raise ValueError('args must be an object')
        request_id = request_id or uuid.uuid4().hex
        self._validate_id(request_id)
        light = operation == 'state.query' and args.get('capture') == 'light'
        existing = self.result(request_id)
        if existing is not None:
            if not self._same(existing.get('request', {}), operation, args):
                raise RuntimeError('request_id_conflict')
            if expected_session is not None and existing.get('session_id') != expected_session:
                raise RuntimeError('request_session_mismatch')
            return existing
        request_path = self.folder / f'req-{request_id}.json'
        dispatch = self.read(self.folder / f'dispatch-{request_id}.json')
        previous = self.read(request_path) or (dispatch or {}).get('request')
        if previous:
            if not self._same(previous, operation, args):
                raise RuntimeError('request_id_conflict')
            if expected_session is not None and previous.get('session_id') != expected_session:
                raise RuntimeError('request_session_mismatch')
            # Existing request/dispatch: wait for its receipt; do not resubmit.
        else:
            passive = light or operation in ('performance.inspect', 'performance.reset')
            state = self.heartbeat() if passive else self.state()
            if light and state.get('light_state_query') is not True:
                raise RuntimeError('Game does not support light state.query; use a regular query explicitly')
            if expected_session is not None and state.get('session_id') != expected_session:
                raise RuntimeError('request_session_mismatch')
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
                if (not competing or not self._same(competing, operation, args)
                        or (expected_session is not None and competing.get('session_id') != expected_session)):
                    raise RuntimeError('request_id_conflict')
            finally:
                tmp.unlink(missing_ok=True)
        self._hint(request_path)
        next_hint = time.monotonic() + .5
        wait_started = time.monotonic()
        deadline = wait_started + timeout
        # A light query has little game work. Check its receipt more promptly
        # in the first 250 ms only; do not accelerate hints or the game poll.
        fast_until = wait_started + .25 if light else wait_started
        while time.monotonic() < deadline:
            result = self.result(request_id)
            if result is not None:
                if not self._same(result.get('request', {}), operation, args):
                    raise RuntimeError('request_id_conflict')
                if expected_session is not None and result.get('session_id') != expected_session:
                    raise RuntimeError('request_session_mismatch')
                return result
            if time.monotonic() >= next_hint:
                # Re-advertise the same durable intent; never create a second dispatch.
                self._hint(request_path)
                next_hint = time.monotonic() + .5
            time.sleep(.012 if time.monotonic() < fast_until else .05)
        raise TimeoutError(f'Outcome unknown for {request_id}; inspect the same request_id. No replay was sent.')

    def _hint(self, request_path):
        # Atomic, non-overwriting mailbox. Retry handles concurrent/lost hints without
        # asking Unity's thread to enumerate all historical receipts and dispatches.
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
