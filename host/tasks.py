"""Observable tasks with optional durable host recovery. Unknown outcomes never replay.

Conditions use dotted paths in {state, result}; item guards select exact instance ids.
Host recovery requires explicit resume. Opt-in stable rebinding can refresh IDs
after loading the same native save; historical effects are verified, never replayed.
"""
from __future__ import annotations

from copy import deepcopy
import threading
import time
import uuid
from .journal import TaskJournal
from .client import Bridge
from . import rebinding


class TaskHalt(RuntimeError):
    pass


def lookup(value, path):
    for part in path.split('.'):
        if isinstance(value, list):
            value = next((r for r in value if isinstance(r, dict) and r.get('item_id') == part), None)
        elif isinstance(value, dict):
            value = value.get(part)
        else:
            return None
    return value


def matches(context, conditions):
    for c in conditions:
        value = lookup(context, c['path'])
        if 'eq' in c and value != c['eq']:
            return False
        if 'ne' in c and value == c['ne']:
            return False
        if 'in' in c and value not in c['in']:
            return False
        if 'exists' in c and (value is not None) != c['exists']:
            return False
    return True


class Task:
    @staticmethod
    def _validate_steps(steps):
        if not isinstance(steps, list) or not 0 < len(steps) <= 128:
            raise ValueError('steps must contain 1..128 steps')
        for step in steps:
            if 'fresh_state_version' in step and type(step['fresh_state_version']) is not bool:
                raise ValueError('fresh_state_version_requires_boolean')
            if step.get('kind', 'call') not in ('call', 'wait', 'customer.next', 'customer.leave', 'trade.close'):
                raise ValueError('unsupported_step_kind')
            if step.get('kind', 'call') == 'call':
                op = step.get('operation', '')
                if not op.startswith(('items.', 'storage.', 'trade.', 'shop.', 'showcase.', 'inspection.', 'water.', 'business.', 'documents.', 'knowledge.', 'network.', 'afterhours.', 'tools.', 'labels.', 'liquid.', 'machines.', 'chemistry.', 'power.', 'hoppers.', 'vending.', 'marketplace.', 'action.')):
                    raise ValueError('task_operation_outside_player_scope')
                if not step.get('verify'):
                    raise ValueError('call_requires_observable_verify_conditions')
            if step.get('kind') == 'wait' and not step.get('until'):
                raise ValueError('wait_requires_conditions')
            if not 1 <= step.get('timeout', 120) <= 3600:
                raise ValueError('step_timeout_1_to_3600_wall_seconds')
            for group in ('guard', 'until', 'verify'):
                for c in step.get(group, []):
                    if not isinstance(c.get('path'), str) or not any(k in c for k in ('eq', 'ne', 'in', 'exists')):
                        raise ValueError('invalid_condition')

    def __init__(self, bridge, steps, name='APIbridge task', journal=None, rebindable=False):
        self._validate_steps(steps)
        self.bridge = bridge
        self.journal = journal
        self.steps = deepcopy(steps)
        self.id = uuid.uuid4().hex
        self.name = name
        state = bridge.state()
        self.binding = {k: state.get(k) for k in ('session_id', 'run_id', 'slot_id')}
        if not state.get('ready') or not state.get('state', {}).get('ready') or state.get('load_dialog', {}).get('open'):
            raise ValueError('player_projection_not_ready')
        self.scope = state['state'].get('identity_scope')
        self.stop_epoch = state.get('stop_epoch', 0)
        self.status = 'running'
        self.reason = 'starting'
        self.index = 0
        self.results = []
        self.pending = None
        self.result = None
        self.phase = None
        self.customer = None
        self.deadline = time.monotonic() + self.steps[0].get('timeout', 120)
        self.stop_requested = threading.Event()
        self.lock = threading.RLock()
        self.last_state = None
        self.recovery = None
        if rebindable:
            self.recovery = {'stable_anchor': rebinding.capture(bridge, self.binding, self.scope)}
        self._checkpoint()

    def _record(self):
        return deepcopy({'schema_version': 1, 'task_id': self.id, 'name': self.name,
            'steps': self.steps, 'binding': self.binding, 'scope': self.scope,
            'stop_epoch': self.stop_epoch, 'status': self.status, 'reason': self.reason,
            'index': self.index, 'results': self.results, 'pending': self.pending,
            'result': self.result, 'phase': self.phase, 'customer': self.customer,
            'recovery': self.recovery})

    def _checkpoint(self):
        if self.journal is not None:
            try:
                self.journal.save(self._record())
            except Exception as exc:
                self.stop_requested.set()
                self.status, self.reason = 'needs_review', 'task_journal_write_failed_no_dispatch: ' + str(exc)
                raise TaskHalt(self.reason) from exc

    @classmethod
    def restore(cls, bridge, record, journal):
        # Restore without querying the game or creating a fresh task identity.
        if set(record) != {'schema_version', 'task_id', 'name', 'steps', 'binding', 'scope',
                          'stop_epoch', 'status', 'reason', 'index', 'results', 'pending',
                          'result', 'phase', 'customer', 'recovery'}:
            raise ValueError('unknown_or_missing_task_record_fields_preserve_original')
        if type(record.get('schema_version')) is not int or record['schema_version'] != 1:
            raise ValueError('unsupported_task_record_schema_preserve_original')
        Bridge._validate_id(record['task_id'])
        cls._validate_steps(record['steps'])
        index = record['index']
        if type(index) is not int or not 0 <= index <= len(record['steps']):
            raise ValueError('invalid_task_record_index')
        if record['status'] not in ('running', 'paused', 'needs_review', 'completed', 'cancelled'):
            raise ValueError('invalid_task_record_status')
        if (index == len(record['steps'])) != (record['status'] == 'completed'):
            raise ValueError('invalid_task_record_completion')
        if record['phase'] not in (None, 'verify', 'called', 'greeted', 'dismissed', 'closing', 'rejected'):
            raise ValueError('invalid_task_record_phase')
        if not isinstance(record['binding'], dict) or set(record['binding']) != {'session_id', 'run_id', 'slot_id'}:
            raise ValueError('invalid_task_record_binding')
        if (not isinstance(record['results'], list) or not isinstance(record['scope'], str) or
            not record['scope'] or type(record['stop_epoch']) is not int or record['stop_epoch'] < 0):
            raise ValueError('invalid_task_record_metadata')
        pending = record['pending']
        if pending is not None:
            Bridge._validate_id(pending['request_id'])
            if not isinstance(pending['operation'], str) or not isinstance(pending['args'], dict):
                raise ValueError('invalid_task_pending_request')
        obj = cls.__new__(cls)
        obj.bridge, obj.journal = bridge, journal
        for attr, key in (('id', 'task_id'), ('name', 'name'), ('steps', 'steps'), ('binding', 'binding'),
                          ('scope', 'scope'), ('stop_epoch', 'stop_epoch'), ('status', 'status'),
                          ('reason', 'reason'), ('index', 'index'), ('results', 'results'),
                          ('pending', 'pending'), ('result', 'result'), ('phase', 'phase'), ('customer', 'customer')):
            setattr(obj, attr, deepcopy(record[key]))
        obj.deadline = time.monotonic()  # A monotonic timestamp is never restored from another process.
        obj.stop_requested = threading.Event()
        obj.stop_requested.set()
        obj.lock = threading.RLock()
        obj.last_state = None
        obj.recovery = {**deepcopy(record['recovery'] or {}), 'previous_status': obj.status, 'previous_reason': obj.reason,
                        'policy': 'original_projection_explicit_resume_no_republication'}
        if obj.status not in ('completed', 'cancelled'):
            obj.status = 'needs_review' if obj.pending else 'paused'
            obj.reason = 'host_restarted_pending_request_reconcile_only' if obj.pending else 'host_restarted_explicit_resume_required'
        return obj

    def snapshot(self):
        with self.lock:
            return self._snapshot()

    def _snapshot(self):
        return deepcopy({'task_id': self.id, 'name': self.name, 'status': self.status,
            'reason': self.reason, 'step_index': self.index, 'total_steps': len(self.steps),
            'step_name': self.steps[self.index].get('name', self.steps[self.index].get('kind', 'call')) if self.index < len(self.steps) else None,
            'completed_steps': [{'step_index': i, 'name': self.steps[i].get('name', self.steps[i].get('kind', 'call'))} for i in range(self.index)],
            'receipts': self.results, 'pending_request': self.pending,
            'remaining_wall_seconds': max(0, self.deadline - time.monotonic()),
            'binding': self.binding, 'identity_scope': self.scope, 'recovery': self.recovery,
            'persistence': 'durable_host_journal_original_projection_only' if self.journal else 'host_process_session_only'})

    def pause(self, reason='user_stopped_task', stop_game=True):
        # The in-flight request may finish; the event prevents every dependent dispatch.
        self.stop_requested.set()
        try:
            if stop_game:
                return self.bridge.call('bridge.stop')
        finally:
            with self.lock:
                if self.status not in ('completed', 'cancelled'):
                    self.status, self.reason = 'paused', reason
                self._checkpoint()

    def _bind(self, state):
        if state.get('load_dialog', {}).get('open'):
            self.pause('native_load_confirmation_pending', stop_game=False)
            return False
        if any(state.get(k) != v for k, v in self.binding.items()) or state.get('state', {}).get('identity_scope') != self.scope:
            self.status, self.reason = 'needs_review', 'session_save_or_projection_changed_old_ids_invalid'
            return False
        if state.get('stopped') or state.get('stop_epoch', 0) != self.stop_epoch:
            self.pause('game_stop_observed_explicit_task_resume_required', stop_game=False)
            return False
        if state.get('native_dev_mode') or not state.get('ready') or not state.get('state', {}).get('ready'):
            self.pause('player_projection_unavailable', stop_game=False)
            return False
        return True

    def resume(self):
        with self.lock:
            state = self.bridge.state()
            if state.get('load_dialog', {}).get('open'):
                raise TaskHalt('native_load_confirmation_pending')
            if state.get('stopped'):
                raise TaskHalt('resume_game_with_F10_or_bridge.resume_first')
            if any(state.get(k) != v for k, v in self.binding.items()) or state.get('state', {}).get('identity_scope') != self.scope:
                raise TaskHalt('session_save_or_projection_changed')
            if state.get('native_dev_mode') or not state.get('ready') or not state.get('state', {}).get('ready'):
                raise TaskHalt('player_projection_unavailable')
            if self.status not in ('paused', 'needs_review'):
                raise TaskHalt('task_is_not_paused')
            if self.phase == 'rejected':
                raise TaskHalt('rejected_step_requires_cancel_and_new_plan')
            if self.pending:
                if not self._reconcile():
                    raise TaskHalt('pending_effect_not_confirmed_no_replay')
            if self.status == 'completed':
                return self.snapshot()
            # Reobserve, and keep exact customer/item guards from the original plan.
            observed = self.bridge.call('state.query', {'resource': 'all', 'limit': 2048})
            if observed.get('status') != 'completed':
                raise TaskHalt('fresh_observation_failed')
            context = {'state': observed['data']['data'], 'result': self.result}
            if self.phase != 'verify' and not matches(context, self.steps[self.index].get('guard', [])):
                raise TaskHalt('player_intervention_guard_changed_replan_required')
            fresh = self.bridge.state()
            if any(fresh.get(k) != v for k, v in self.binding.items()) or fresh.get('state', {}).get('identity_scope') != self.scope:
                raise TaskHalt('session_save_or_projection_changed')
            if fresh.get('stopped') or fresh.get('native_dev_mode') or not fresh.get('ready') or not fresh.get('state', {}).get('ready') or fresh.get('load_dialog', {}).get('open') or fresh.get('stop_epoch', 0) != state.get('stop_epoch', 0):
                raise TaskHalt('player_projection_changed_during_resume')
            self.stop_epoch = state.get('stop_epoch', 0)
            self.stop_requested.clear()
            self.status, self.reason = 'running', 'resumed_after_fresh_observation'
            self.deadline = time.monotonic() + self.steps[self.index].get('timeout', 120)
            self._checkpoint()
            return self.snapshot()

    def _reconcile(self):
        receipt = self.bridge.result(self.pending['request_id'])
        if receipt is None:
            return False
        status = self.status
        result = self._receipt(receipt)
        if status in ('cancelled', 'completed'):
            self.status = status
        self._checkpoint()
        return result

    def reconcile(self):
        """Read the original receipt, even while offline. Never resume or submit."""
        with self.lock:
            if self.status == 'running':
                raise TaskHalt('stop_task_before_reconciliation')
            status = self.status
            if self.pending:
                self._reconcile()
            if status in ('cancelled', 'completed'):
                self.status = status
            self._checkpoint()
            return self.snapshot()

    def rebind(self):
        """Rebuild only proven item references; remain paused for separate resume."""
        with self.lock:
            if self.status not in ('paused', 'needs_review') or self.phase == 'rejected':
                raise TaskHalt('stop_task_before_rebinding_or_replan_rejected_step')
            if self.pending:
                raise TaskHalt('reconcile_original_request_before_rebinding')
            state = self.bridge.state()
            if (not state.get('ready') or not state.get('state', {}).get('ready') or
                    state.get('stopped') or state.get('native_dev_mode') or state.get('load_dialog', {}).get('open')):
                raise TaskHalt('player_projection_unavailable_for_rebinding')
            identities = self.bridge.call('items.identities', {})
            memory = self.bridge.call('persistence.inspect', {})
            if identities.get('status') != 'completed' or memory.get('status') != 'completed':
                raise TaskHalt('stable_rebinding_observation_failed')
            try:
                steps, mapping = rebinding.prepare(self, state, identities['data'], memory['data'])
            except ValueError as exc:
                raise TaskHalt(str(exc)) from exc
            observed = self.bridge.call('state.query', {'resource': 'all', 'limit': 2048})
            if observed.get('status') != 'completed':
                raise TaskHalt('fresh_observation_failed')
            if self.phase != 'verify' and not matches({'state': observed['data']['data'], 'result': self.result}, steps[self.index].get('guard', [])):
                raise TaskHalt('player_intervention_guard_changed_replan_required')
            fresh = self.bridge.state()
            keys = ('session_id', 'run_id', 'slot_id', 'stop_epoch', 'stopped', 'native_dev_mode', 'ready')
            if (any(fresh.get(k) != state.get(k) for k in keys) or
                    fresh.get('state', {}).get('identity_scope') != identities['data']['scope'] or
                    not fresh.get('state', {}).get('ready') or fresh.get('load_dialog', {}).get('open')):
                raise TaskHalt('player_projection_changed_during_rebinding')
            history = self.recovery.setdefault('rebind_history', [])
            sources = self.recovery.setdefault('receipt_sessions', {})
            for receipt in self.results:
                sources.setdefault(receipt['request_id'], self.binding['session_id'])
            history.append({'previous_binding': deepcopy(self.binding), 'previous_scope': self.scope,
                            'item_mapping': mapping, 'loaded_revision': memory['data']['loaded_revision']})
            self.steps = steps
            self.binding = {k: state.get(k) for k in ('session_id', 'run_id', 'slot_id')}
            self.scope = identities['data']['scope']
            self.stop_epoch = state.get('stop_epoch', 0)
            # Keep already verified receipts bound to their source sessions for
            # future save-proof checks, rather than rewriting historical evidence.
            self.recovery['stable_anchor'] = {'lineage': memory['data']['lineage'], 'items': {
                r['item_id']: {'persistent_id': r['persistent_id'], 'count': r['count']}
                for r in identities['data']['entries'] if r.get('persistent_id') and r.get('unique_in_observed_inventory')}}
            self.status, self.reason = 'paused', 'stable_items_rebound_explicit_resume_required'
            self.stop_requested.set()
            self._checkpoint()
            return self.snapshot()

    def _dispatch(self, operation, args):
        if self.stop_requested.is_set():
            return False
        # This id is exposed before publication, so callers can reconcile a late receipt.
        self.pending = {'request_id': uuid.uuid4().hex, 'operation': operation, 'args': deepcopy(args)}
        self._checkpoint()  # Mandatory write-ahead boundary: a failure forbids publication.
        if self.stop_requested.is_set():
            return False
        try:
            receipt = self.bridge.call(operation, args, request_id=self.pending['request_id'])
        except Exception as exc:
            self.status, self.reason = 'needs_review', 'dispatch_unconfirmed_no_replay: ' + str(exc)
            return False
        result = self._receipt(receipt)
        self._checkpoint()
        return result

    def _receipt(self, receipt):
        status = receipt.get('status')
        if self.journal is not None:
            request = receipt.get('request', {})
            if (receipt.get('request_id') != self.pending['request_id'] or
                receipt.get('session_id') != self.binding['session_id'] or
                request.get('request_id') != self.pending['request_id'] or
                request.get('session_id') != self.binding['session_id'] or
                request.get('operation') != self.pending['operation'] or
                request.get('args', {}) != self.pending['args']):
                self.status, self.reason = 'needs_review', 'pending_receipt_identity_conflict_no_replay'
                return False
        if status not in ('completed', 'invoked', 'accepted'):
            self.status, self.reason = 'needs_review', str(status) + ': ' + str(receipt.get('data'))
            if status == 'rejected':
                self.results.append({'step_index': self.index, **deepcopy(self.pending),
                                     'status': status, 'data': receipt.get('data')})
                self.pending, self.phase = None, 'rejected'
            return False
        self.result = receipt.get('data')
        if self.steps[self.index].get('kind', 'call') == 'call':
            self.phase = 'verify'
        elif self.pending['operation'] == 'shop.control':
            self.phase = {'call': 'called', 'greet': 'greeted', 'dismiss': 'dismissed', 'close_trade': 'closing'}.get(self.pending['args'].get('action'), self.phase)
        self.results.append({'step_index': self.index, 'request_id': self.pending['request_id'],
            'operation': self.pending['operation'], 'args': deepcopy(self.pending['args']),
            'status': status, 'data': self.result})
        self.pending = None
        return True

    def _complete(self):
        self.index += 1
        self.phase = self.customer = self.result = None
        if self.index == len(self.steps):
            self.status, self.reason = 'completed', 'all_observable_conditions_verified'
        else:
            self.reason = 'step_completed'
            self.deadline = time.monotonic() + self.steps[self.index].get('timeout', 120)

    def tick(self):
        with self.lock:
            if self.status != 'running' or self.stop_requested.is_set():
                return self.snapshot()
            try:
                heartbeat = self.bridge.state()
                if not self._bind(heartbeat):
                    return self.snapshot()
                response = self.bridge.call('state.query', {'resource': 'all', 'limit': 2048})
                if response.get('status') != 'completed':
                    raise TaskHalt('observation_failed')
                state = response['data']['data']
                self.last_state = state
                if not self._bind(self.bridge.state()) or self.stop_requested.is_set():
                    return self.snapshot()
                step = self.steps[self.index]
                context = {'state': state, 'result': self.result}
                if self.phase != 'verify' and not matches(context, step.get('guard', [])):
                    self.pause('player_intervention_guard_changed_replan_required', stop_game=False)
                elif time.monotonic() > self.deadline:
                    self.pause('wall_timeout_observe_before_resume', stop_game=False)
                else:
                    kind = step.get('kind', 'call')
                    if kind == 'wait':
                        if matches(context, step['until']):
                            self._complete()
                        else:
                            self.reason = step.get('wait_reason', 'waiting_observable_conditions')
                    elif kind == 'call':
                        if self.phase == 'verify':
                            if matches(context, step['verify']):
                                self._complete()
                            else:
                                self.reason = 'waiting_effect_verification_no_redispatch'
                        elif not matches(context, step.get('until', [])):
                            self.reason = step.get('wait_reason', 'waiting_native_readiness')
                        else:
                            args = deepcopy(step.get('args', {}))
                            if step.get('fresh_state_version'):
                                args['expected_state_version'] = response['data']['state_version']
                            if self._dispatch(step['operation'], args):
                                self.phase = 'verify'
                    else:
                        self._shop(kind, step, state, response['data']['state_version'])
            except Exception as exc:
                self.pause('observation_or_task_error: ' + str(exc), stop_game=False)
            finally:
                self._checkpoint()
            return self.snapshot()

    def _shop(self, kind, step, state, version):
        t = state['trade']; ready = t['readiness']
        self.reason = ready['wait_reason']
        if kind == 'trade.close':
            if not ready['negotiation_open'] and ready['can_arrange']:
                self._complete()
            elif ready['can_close_trade'] and ready['negotiation_open'] and self.phase != 'closing':
                self._dispatch('shop.control', {'action': 'close_trade', 'customer_id': t['customer_id']})
            return
        if kind == 'customer.leave':
            expected = step.get('customer_id')
            if expected is None:
                raise TaskHalt('leave_requires_exact_customer_id')
            if t['customer_id'] != expected:
                # The next client may already be arriving. Wait for the bell/inventory transition.
                if not ready['bell_locked'] and not ready['interaction_blocked']:
                    self._complete()
            elif t['dialogue_active'] or ready.get('dialogue_flow_pending'):
                self._advance(state, version)
            elif t['can_dismiss'] and ready['can_close_trade']:
                if self.phase != 'dismissed' and self._dispatch('shop.control', {'action': 'dismiss', 'customer_id': expected}):
                    self.phase = 'dismissed'
            else:
                self._advance(state, version)
            return
        if t['customer_id'] is None:
            if not t['queue_count'] and not ready['bell_locked']:
                self.result = {'no_customer': True}
                self._complete()
            elif t['can_call'] and not ready['interaction_blocked'] and self.phase != 'called':
                if self._dispatch('shop.control', {'action': 'call'}):
                    self.phase = 'called'
            return
        # Native automatic arrival wins over waiting for can_call.
        if not t['arrived'] or ready['bell_locked'] or ready['interaction_blocked']:
            return
        if self.customer is not None and self.customer != t['customer_id']:
            self.pause('customer_changed_during_greeting_replan_required', stop_game=False)
            return
        self.customer = t['customer_id']
        if t['dialogue_active'] or ready.get('dialogue_flow_pending'):
            self._advance(state, version)
        elif t['intent'] not in ('BUY', 'SELL', 'SELLNBUY', 'WHOLESALE') or ready['negotiation_open']:
            if t['intent'] in ('SELL', 'WHOLESALE') and not any(not g['owned'] for g in t.get('goods', [])):
                self.reason = 'waiting_native_seller_goods_and_quote'
            else:
                self._complete()
        elif ready['can_greet'] and self.phase != 'greeted':
            if self._dispatch('shop.control', {'action': 'greet', 'customer_id': t['customer_id']}):
                self.phase = 'greeted'

    def _advance(self, state, version):
        actions = [a for a in state['actions'] if a['id'].startswith('advance:')]
        if len(actions) == 1:
            self.reason = 'advancing_native_dialogue_no_story_choices'
            # stale_state is a known pre-dispatch rejection; pause and explicitly reconcile.
            self._dispatch('action.execute', {'action_id': actions[0]['id'], 'expected_state_version': version})


class TaskManager:
    def __init__(self, bridge, journal_dir=None):
        self.bridge = bridge
        self.tasks = {}
        self.lock = threading.RLock()
        self.dispatch_lock = threading.RLock()
        self.closed = threading.Event()
        self.workers = {}
        self.journal = TaskJournal(journal_dir) if journal_dir is not None else None
        self.close_complete = False
        try:
            if self.journal:
                for record in self.journal.records():
                    task = Task.restore(bridge, record, self.journal)
                    self.tasks[task.id] = task
                # Validate every record first. A bad record must not rewrite good ones.
                for task in self.tasks.values():
                    task._checkpoint()
        except BaseException:
            if self.journal:
                self.journal.close()
            raise

    def blocked(self):
        return any(t.status == 'running' or (t.pending is not None and t.status != 'cancelled') for t in self.tasks.values())

    def snapshots(self):
        with self.lock:
            return [t.snapshot() for t in self.tasks.values()]

    def _start(self, task):
        worker = self.workers.get(task.id)
        if worker is None or not worker.is_alive():
            worker = threading.Thread(target=self._run, args=(task,), daemon=True)
            self.workers[task.id] = worker
            worker.start()

    def create(self, steps, name='APIbridge task', rebindable=False):
        with self.dispatch_lock, self.lock:
            if self.closed.is_set():
                raise TaskHalt('task_manager_closed')
            if any(t.status in ('running', 'paused', 'needs_review') for t in self.tasks.values()):
                raise TaskHalt('finish_or_cancel_existing_task_first')
            task = Task(self.bridge, steps, name, journal=self.journal, rebindable=rebindable)
            self.tasks[task.id] = task
            self._start(task)
            return task.snapshot()

    def _run(self, task):
        while task.status not in ('completed', 'cancelled') and not self.closed.is_set():
            try:
                with self.dispatch_lock:
                    if not self.closed.is_set():
                        task.tick()
            except Exception as exc:
                # A failed durable commit must not leave a background worker dispatching.
                task.stop_requested.set()
                task.status, task.reason = 'needs_review', 'task_worker_stopped: ' + str(exc)
                return
            self.closed.wait(.25)

    def control(self, task_id, action):
        task = self.tasks[task_id]
        if action in ('stop', 'cancel') and task.status in ('completed', 'cancelled'):
            return task.snapshot()
        if action == 'stop':
            task.pause()
        elif action == 'resume':
            with self.dispatch_lock, self.lock:
                if self.closed.is_set():
                    raise TaskHalt('task_manager_closed')
                if any(t.id != task.id and (t.status == 'running' or (t.pending is not None and t.status != 'cancelled')) for t in self.tasks.values()):
                    raise TaskHalt('another_task_has_unresolved_dispatch')
                task.resume()
                self._start(task)
        elif action == 'reconcile':
            task.reconcile()
        elif action == 'rebind':
            with self.dispatch_lock:
                if self.closed.is_set():
                    raise TaskHalt('task_manager_closed')
                task.rebind()
        elif action == 'cancel':
            # Cancellation is a local decision and remains possible while the game
            # is offline. Failure to stop the game must remain visible in the audit.
            stop_error = None
            try:
                task.pause()
            except Exception as exc:
                stop_error = str(exc)
            with task.lock:
                task.status, task.reason = 'cancelled', 'cancelled_keep_receipts_and_reconcile_inflight'
                if stop_error:
                    task.reason += '; game_stop_unconfirmed: ' + stop_error
                task._checkpoint()
        else:
            raise ValueError('action_stop_resume_cancel_reconcile_rebind')
        return task.snapshot()

    def close(self):
        if self.close_complete:
            return
        self.closed.set()
        for task in self.tasks.values():
            task.stop_requested.set()
        for worker in self.workers.values():
            worker.join()
        for task in self.tasks.values():
            if task.status == 'running':
                task.status, task.reason = 'paused', 'host_closed_explicit_resume_required'
            task._checkpoint()
        if self.journal:
            self.journal.close()
        self.close_complete = True
