"""S5b host crash/recovery against a running, named test save.

Only a native machines.inspect request is interrupted. This tests the transport
and journal with a real game receipt without repeating purchases or production.
Never starts/quits the game, advances a day, moves inventory or edits a save.
"""
from __future__ import annotations

import argparse
import http.client
import json
import os
from pathlib import Path
import socket
import subprocess
import sys
import time

from host.client import Bridge
from host.journal import TaskJournal
from host.tasks import Task


def write(path, value):
    path.write_text(json.dumps(value, ensure_ascii=False, indent=2), encoding='utf-8')


def worker(output):
    config = json.loads((output / 'config.json').read_text(encoding='utf-8'))

    class InterruptedClient(Bridge):
        def call(self, operation, args=None, **kwargs):
            result = super().call(operation, args, **kwargs)
            if operation == 'machines.inspect':
                write(output / 'native-receipt-before-host-record.json', result)
                # A test-only client disconnect boundary. The real game receipt
                # is already durable, while the task still records pending intent.
                while True:
                    time.sleep(.1)
            return result

    bridge = InterruptedClient()
    state = bridge.state()
    assert all(state.get(k) == v for k, v in config['binding'].items())
    with TaskJournal(output / 'journal') as journal:
        task = Task(bridge, [
            {'name': '原生机器只读查询', 'operation': 'machines.inspect',
             'args': {'item_id': config['item_id']},
             'verify': [{'path': 'result.item_id', 'eq': config['item_id']}]},
            {'name': '保持等待以检查恢复位置', 'kind': 'wait',
             'until': [{'path': 'state.__s5b_acceptance_gate__', 'exists': True}]}],
             name='S5b actual receipt recovery', journal=journal)
        write(output / 'task-created.json', task.snapshot())
        task.tick()


def request_http(method, path, data=None):
    connection = http.client.HTTPConnection('127.0.0.1', 18766, timeout=10)
    try:
        connection.request(method, path, json.dumps(data, ensure_ascii=False).encode('utf-8') if data else None,
                           {'Host': '127.0.0.1:18766', 'Content-Type': 'application/json'})
        response = connection.getresponse()
        value = json.loads(response.read())
        if response.status != 200:
            raise RuntimeError((response.status, value))
        return value
    finally:
        connection.close()


def wait_for(predicate, process, timeout=35):
    deadline = time.monotonic() + timeout
    while True:
        result = predicate()
        if result:
            return result
        if process.poll() is not None:
            raise RuntimeError('acceptance subprocess exited; inspect output logs')
        if time.monotonic() > deadline:
            raise TimeoutError('acceptance boundary not reached; inspect original request, never replay')
        time.sleep(.05)


def run(output, slot, item, saves_receipt, load_receipt, recover_only=False):
    bridge = Bridge()
    state = bridge.state()
    assert state['ready'] and state['state']['ready'] and state['slot_id'] == slot
    # saves.list is menu-only. Use receipts captured before loading this exact
    # slot in this exact game session rather than pretending it is callable here.
    preview = json.loads(saves_receipt.read_text(encoding='utf-8'))
    loaded = json.loads(load_receipt.read_text(encoding='utf-8'))
    assert preview['status'] == loaded['status'] == 'completed'
    assert preview['session_id'] == loaded['session_id'] == state['session_id']
    assert preview['operation'] == 'saves.list' and loaded['operation'] == 'saves.load'
    assert loaded['data']['actual_slot'] == slot and loaded['data']['run_id'] == state['run_id']
    slots = preview['data']['slots']
    row = next(r for r in slots if r['slot_id'] == slot)
    assert row.get('custom_name', '').startswith('APIbridge-test') and slot not in (209, 210)
    speed = bridge.call('speed.get')['data']
    assert speed['InstantText'] is False
    assert all(speed[k] == 1 for k in ('SpeedMultiplier', 'QueueDelayMultiplier', 'ClientArriveSpeed', 'ClientLeaveSpeed', 'GlobalSpeedMultiplier'))
    goods = bridge.call('state.query', {'resource': 'stored_items', 'limit': 2048})['data']['data']
    assert any(g['item_id'] == item for g in goods), 'owned_current_instance_required'
    try:
        existing = socket.create_connection(('127.0.0.1', 18766), timeout=.5)
    except OSError:
        pass
    else:
        existing.close()
        raise RuntimeError('port_18766_already_in_use_leave_existing_host_untouched')
    config = {'binding': {k: state[k] for k in ('session_id', 'run_id', 'slot_id')}, 'item_id': item}
    if recover_only:
        assert json.loads((output / 'config.json').read_text(encoding='utf-8')) == config
        assert (output / 'native-receipt-before-host-record.json').exists()
        assert not (output / 'verification.json').exists(), 'already verified; do not repeat'
    else:
        output.mkdir(exist_ok=False)
        write(output / 'config.json', config)
        write(output / 'menu-save-proof.json', {'preview': preview, 'load': loaded})
        write(output / 'initial-speed.json', speed)
    flags = subprocess.CREATE_NO_WINDOW if os.name == 'nt' else 0
    root = Path(__file__).resolve().parents[1]
    processes = []
    try:
        if not recover_only:
            with (output / 'worker.log').open('wb') as log:
                child = subprocess.Popen([sys.executable, '-m', 'tools.host_recovery_acceptance', '--worker',
                                         '--output', str(output)], cwd=root, stdout=log, stderr=subprocess.STDOUT, creationflags=flags)
                processes.append(child)
                wait_for(lambda: bridge.read(output / 'native-receipt-before-host-record.json'), child)
                child.kill(); child.wait(timeout=5)
        with TaskJournal(output / 'journal') as journal:
            before = journal.records()[0]
        assert before['pending'] is not None and not before['results']
        original = before['pending']['request_id']
        native = bridge.result(original)
        assert native['status'] == 'completed' and native['request']['args'] == {'item_id': item}
        write(output / 'journal-after-kill.json', before)
        with (output / 'server.log').open('wb') as log:
            server = subprocess.Popen([sys.executable, '-m', 'host.server', '--task-store', str(output / 'journal')],
                                      cwd=root, stdout=log, stderr=subprocess.STDOUT, creationflags=flags)
            processes.append(server)
            def health():
                try:
                    return request_http('GET', '/health')
                except OSError:
                    return None
            wait_for(health, server)
            rows = request_http('GET', '/tasks')
            assert len(rows) == 1 and rows[0]['task_id'] == before['task_id']
            assert rows[0]['status'] == 'needs_review' and rows[0]['pending_request']['request_id'] == original
            write(output / 'http-restored.json', rows)
            path = '/tasks/' + before['task_id']
            reconciled = request_http('POST', path, {'action': 'reconcile'})
            assert reconciled['pending_request'] is None and reconciled['status'] == 'needs_review'
            assert reconciled['receipts'][0]['request_id'] == original
            write(output / 'http-reconciled.json', reconciled)
            request_http('POST', path, {'action': 'resume'})
            after = wait_for(lambda: (lambda r: r if r['step_index'] == 1 else None)(request_http('GET', path)), server)
            assert len(after['receipts']) == 1 and after['receipts'][0]['request_id'] == original
            write(output / 'http-resumed.json', after)
            write(output / 'http-cancelled.json', request_http('POST', path, {'action': 'cancel'}))
            server.terminate(); server.wait(timeout=5)
        # Cancellation stops the bridge; restore processing explicitly and keep
        # every speed field at the previously verified one-times setting.
        write(output / 'bridge-resume.json', bridge.call('bridge.resume'))
        write(output / 'final-speed.json', bridge.call('speed.get'))
        with TaskJournal(output / 'journal') as journal:
            final = journal.records()[0]
        assert final['status'] == 'cancelled' and final['pending'] is None
        result = {'verified': True, 'slot_id': slot, 'original_request_id': original,
                  'original_task_id': before['task_id'], 'actual_native_receipt_reconciled': True,
                  'host_killed_after_game_receipt_before_task_receipt_commit': True,
                  'http_explicit_resume_verified_first_step': True, 'game_mutation_operation_replayed': False,
                  'scope': 'one_read_only_machine_query_actual_transport_not_payment_or_production_recovery'}
        write(output / 'verification.json', result)
        print(json.dumps(result, ensure_ascii=False))
    finally:
        for process in processes:
            if process.poll() is None:
                process.terminate(); process.wait(timeout=5)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--output', type=Path, required=True)
    parser.add_argument('--test-slot', type=int)
    parser.add_argument('--item-id')
    parser.add_argument('--saves-receipt', type=Path)
    parser.add_argument('--load-receipt', type=Path)
    parser.add_argument('--recover-only', action='store_true', help='continue a recorded pending native receipt; never start another worker')
    parser.add_argument('--worker', action='store_true', help=argparse.SUPPRESS)
    args = parser.parse_args()
    if args.worker:
        worker(args.output)
    else:
        if args.test_slot is None or not args.item_id or not args.saves_receipt or not args.load_receipt:
            parser.error('--test-slot, --item-id, --saves-receipt and --load-receipt are required')
        run(args.output, args.test_slot, args.item_id, args.saves_receipt, args.load_receipt, args.recover_only)


if __name__ == '__main__':
    main()
