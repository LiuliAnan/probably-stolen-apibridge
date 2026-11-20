"""Interrupt one configured request before publication, after dispatch, or after receipt.

The worker never retries. The parent kills only its own child, restores the host
journal, reconciles the original id and leaves the task paused for native saving
and a separate cold-start rebind. Use a fresh evidence directory for every effect.
"""
import argparse
import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys
import time
from host.client import Bridge
from host.journal import TaskJournal
from host.tasks import Task, TaskHalt


def write(path, value):
    path.write_text(json.dumps(value, ensure_ascii=False, indent=2), encoding='utf-8')


def probe_missing_receipt(task, output, bridge):
    """Escrow one genuine receipt, prove no replay, then restore exact bytes.

    This is transport fault injection after a real effect, not evidence that the
    game naturally lost a receipt. Keep the escrow if the process itself dies;
    recover that same file before doing anything with the original request.
    """
    pending = task.snapshot()['pending_request']
    assert pending is not None
    rid = pending['request_id']
    source = bridge.folder / ('res-' + rid + '.json')
    escrow = output / 'escrow-native-receipt.json'
    assert not escrow.exists(), 'never repeat a receipt-loss probe'
    raw = source.read_bytes()
    receipt = json.loads(raw.decode('utf-8-sig'))
    assert receipt['request_id'] == rid and receipt['request']['operation'] == pending['operation']
    assert receipt['request']['args'] == pending['args']
    assert receipt['status'] in ('completed', 'invoked', 'accepted')
    write(output/'receipt-loss-intent.json', {'fault':'temporarily_escrow_exact_native_receipt',
          'original_request_id':rid, 'sha256':hashlib.sha256(raw).hexdigest(),
          'restore_policy':'restore_exact_escrow_bytes_no_republication'})
    source.rename(escrow)
    try:
        assert bridge.result(rid) is None, 'receipt unexpectedly republished; inspect original request'
        task.reconcile()
        assert task.pending == pending and task.status == 'needs_review'
        try:
            task.resume()
        except TaskHalt as exc:
            assert str(exc) == 'pending_effect_not_confirmed_no_replay', str(exc)
        else:
            raise AssertionError('missing receipt unexpectedly resumed')
        task.tick()
        assert task.pending == pending and not task.results
        write(output/'missing-receipt-blocked.json', task.snapshot())
    finally:
        # Never replace a file that appeared during the fault window. Matching
        # bytes are acceptable; different evidence must stay intact for review.
        if source.exists():
            assert source.read_bytes() == raw, 'new conflicting receipt preserved; escrow retained'
        else:
            with source.open('xb') as handle:
                handle.write(raw)
                handle.flush()
                os.fsync(handle.fileno())
        assert source.read_bytes() == escrow.read_bytes() == raw
        write(output/'receipt-loss-restored.json', {'original_request_id':rid,
              'sha256':hashlib.sha256(raw).hexdigest(), 'native_receipt_restored':True,
              'fault_injected':True, 'redispatched':False})


def worker(output):
    config = json.loads((output/'config.json').read_text(encoding='utf-8'))
    class InterruptedBridge(Bridge):
        target_request = None
        def result(self, request_id):
            dispatch = self.folder / ('dispatch-'+request_id+'.json')
            if (config.get('cut') == 'after_dispatch' and request_id == self.target_request and
                    (self.folder / ('req-'+request_id+'.json')).exists()):
                # Observe this narrow boundary without the normal client's 50ms
                # receipt polling delay. Never delay native execution or forge a
                # receipt; still record whether the window was actually caught.
                deadline = time.monotonic() + .25
                while not dispatch.exists() and time.monotonic() < deadline:
                    time.sleep(.0005)
            if (config.get('cut') == 'after_dispatch' and request_id == self.target_request and dispatch.exists()):
                write(output/'boundary.json', {'cut':'after_dispatch','request_id':request_id,
                       'receipt_present_but_not_read':(self.folder/('res-'+request_id+'.json')).exists()})
                while True: time.sleep(.1)
            return super().result(request_id)
        def call(self, operation, args=None, **kwargs):
            if operation == config['operation'] and kwargs.get('request_id'):
                self.target_request=kwargs['request_id']
                if config.get('cut') == 'before_dispatch':
                    write(output/'boundary.json',{'cut':'before_dispatch','request_id':self.target_request})
                    while True: time.sleep(.1)
            receipt = super().call(operation, args, **kwargs)
            if operation == config['operation'] and kwargs.get('request_id'):
                write(output/'native-receipt-before-host-record.json', receipt)
                while True:
                    time.sleep(.1)
            return receipt
    bridge = InterruptedBridge()
    state = bridge.state()
    assert state['slot_id'] not in (209,210,283) and state['slot_id'] == config['slot_id']
    assert state['session_id'] == config['session_id'] and state['run_id'] == config['run_id']
    with TaskJournal(output/'journal') as journal:
        task = Task(bridge, [{'operation':config['operation'], 'args':config['args'], 'fresh_state_version':config.get('fresh_state_version',False),
                    'verify':config['verify']}, *config.get('following_steps', [])],
                    journal=journal, rebindable=True, name=config['name'])
        write(output/'task-created.json', task.snapshot())
        task.tick()
        raise AssertionError('configured interruption boundary was not reached')


def interrupt(output):
    assert not any((output/name).exists() for name in
                   ('native-receipt-before-host-record.json', 'boundary.json', 'task-created.json', 'journal')), 'never replay a prior or partial effect'
    # Exclusive marker also covers a parent crash before the worker creates its
    # first output. Recovery inspects the original journal, never reruns interrupt.
    with (output/'interrupt-started.json').open('x', encoding='utf-8') as marker:
        json.dump({'policy':'inspect_original_request_never_restart_this_acceptance'}, marker)
    flags = subprocess.CREATE_NO_WINDOW if os.name == 'nt' else 0
    with (output/'worker.log').open('wb') as log:
        child = subprocess.Popen([sys.executable,'-m','tools.effect_recovery_acceptance','--worker','--output',str(output)],
                                 stdout=log,stderr=subprocess.STDOUT,creationflags=flags)
        try:
            deadline=time.monotonic()+45
            boundary='boundary.json' if json.loads((output/'config.json').read_text(encoding='utf-8')).get('cut') else 'native-receipt-before-host-record.json'
            while not (output/boundary).exists():
                assert child.poll() is None, 'worker exited; inspect log, do not replay'
                if time.monotonic()>deadline:
                    raise TimeoutError('inspect original request before continuing')
                time.sleep(.1)
            child.kill(); child.wait(timeout=10)
        finally:
            if child.poll() is None: child.kill(); child.wait(timeout=10)
    with TaskJournal(output/'journal') as journal:
        task=Task.restore(Bridge(),journal.records()[0],journal)
        before=task.snapshot()
        config=json.loads((output/'config.json').read_text(encoding='utf-8'))
        bridge=Bridge(); rid=before['pending_request']['request_id']
        if config.get('cut') == 'before_dispatch':
            assert all(not (bridge.folder/(prefix+rid+'.json')).exists() for prefix in ('req-','dispatch-','res-'))
            task.reconcile(); assert task.pending is not None
            task.status,task.reason='cancelled','acceptance_before_publication_verified_no_effect_keep_original_intent'
            task._checkpoint(); write(output/'before-dispatch-proved.json',task.snapshot()); return
        if config.get('cut') == 'after_dispatch':
            deadline=time.monotonic()+65
            while True:
                receipt=bridge.result(rid)
                if receipt is not None: break
                if time.monotonic()>deadline:raise TimeoutError('original dispatched request still unconfirmed; do not retry')
                time.sleep(.1)
            write(output/'native-receipt-before-host-record.json',receipt)
        if config.get('probe_missing_receipt'):
            probe_missing_receipt(task, output, bridge)
        task.reconcile(); after=task.snapshot()
        assert before['pending_request'] and not after['pending_request']
        assert after['receipts'][-1]['request_id']==before['pending_request']['request_id']
        assert after['status']=='needs_review'
        write(output/'reconciled-paused.json',after)
        write(output/'kill-verification.json',{'child_exit_code':child.returncode,'original_request_id':before['pending_request']['request_id'],
                                               'redispatched':False,'phase':after['reason']})
        receipt = json.loads((output/'native-receipt-before-host-record.json').read_text(encoding='utf-8'))
        assert receipt['status'] in ('completed','invoked','accepted'), 'native execution rejected; preserve this attempt and replan from fresh state'


def cold_resume(output):
    assert not (output/'cold-resume.json').exists(), 'already resumed; observe current progress instead'
    bridge=Bridge()
    with TaskJournal(output/'journal') as journal:
        task=Task.restore(bridge,journal.records()[0],journal)
        task.rebind(); write(output/'rebound-paused.json',task.snapshot())
        task.resume()
        deadline=time.monotonic()+30
        while task.status=='running':
            task.tick()
            if time.monotonic()>deadline: raise TimeoutError(task.snapshot())
            time.sleep(.1)
        write(output/'cold-resume.json',task.snapshot())
        assert task.status=='completed', task.snapshot()


if __name__=='__main__':
    parser=argparse.ArgumentParser(); parser.add_argument('--output',type=Path,required=True)
    parser.add_argument('--worker',action='store_true'); parser.add_argument('--cold-resume',action='store_true')
    args=parser.parse_args()
    (worker if args.worker else cold_resume if args.cold_resume else interrupt)(args.output)
