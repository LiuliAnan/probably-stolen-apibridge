"""Session-bound, observable tasks. One dispatch per tick; unknown outcomes never replay.

Conditions use dotted paths in {state, result}; item guards select exact instance ids.
Persistence across host/game restart is deliberately left to S5b.
"""
from __future__ import annotations

from copy import deepcopy
import threading
import time
import uuid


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
    def __init__(self, bridge, steps, name='APIbridge task'):
        if not isinstance(steps, list) or not 0 < len(steps) <= 128:
            raise ValueError('steps must contain 1..128 steps')
        self.bridge = bridge
        self.steps = deepcopy(steps)
        for step in self.steps:
            if step.get('kind', 'call') not in ('call', 'wait', 'customer.next', 'customer.leave', 'trade.close'):
                raise ValueError('unsupported_step_kind')
            if step.get('kind', 'call') == 'call':
                op = step.get('operation', '')
                if not op.startswith(('items.', 'storage.', 'trade.', 'shop.', 'showcase.', 'inspection.', 'water.', 'business.', 'knowledge.', 'network.', 'afterhours.', 'tools.', 'labels.', 'liquid.', 'machines.', 'chemistry.', 'power.', 'hoppers.', 'vending.', 'action.')):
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
        self.id = uuid.uuid4().hex
        self.name = name
        state = bridge.state()
        self.binding = {k: state.get(k) for k in ('session_id', 'run_id', 'slot_id')}
        if not state.get('ready') or not state.get('state', {}).get('ready'):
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

    def snapshot(self):
        return deepcopy({'task_id': self.id, 'name': self.name, 'status': self.status,
            'reason': self.reason, 'step_index': self.index, 'total_steps': len(self.steps),
            'step_name': self.steps[self.index].get('name', self.steps[self.index].get('kind', 'call')) if self.index < len(self.steps) else None,
            'completed_steps': [{'step_index': i, 'name': self.steps[i].get('name', self.steps[i].get('kind', 'call'))} for i in range(self.index)],
            'receipts': self.results, 'pending_request': self.pending,
            'remaining_wall_seconds': max(0, self.deadline - time.monotonic()),
            'binding': self.binding, 'persistence': 'host_process_session_only'})

    def pause(self, reason='user_stopped_task', stop_game=True):
        # The in-flight request may finish; the event prevents every dependent dispatch.
        self.stop_requested.set()
        self.status, self.reason = 'paused', reason
        if stop_game:
            return self.bridge.call('bridge.stop')

    def _bind(self, state):
        if any(state.get(k) != v for k, v in self.binding.items()) or state.get('state', {}).get('identity_scope') != self.scope:
            self.status, self.reason = 'needs_review', 'session_save_or_projection_changed_old_ids_invalid'
            return False
        if state.get('stopped') or state.get('stop_epoch', 0) != self.stop_epoch:
            self.pause('game_stop_observed_explicit_task_resume_required', stop_game=False)
            return False
        if state.get('native_dev_mode') or not state.get('state', {}).get('ready'):
            self.pause('player_projection_unavailable', stop_game=False)
            return False
        return True

    def resume(self):
        with self.lock:
            state = self.bridge.state()
            if state.get('stopped'):
                raise TaskHalt('resume_game_with_F10_or_bridge.resume_first')
            if any(state.get(k) != v for k, v in self.binding.items()) or state.get('state', {}).get('identity_scope') != self.scope:
                raise TaskHalt('session_save_or_projection_changed')
            if self.status not in ('paused', 'needs_review'):
                raise TaskHalt('task_is_not_paused')
            if self.pending:
                receipt = self.bridge.result(self.pending['request_id'])
                if receipt is None or receipt.get('status') in ('outcome_unknown', 'rejected'):
                    raise TaskHalt('pending_effect_not_confirmed_no_replay')
                self._receipt(receipt)
            if self.status == 'completed':
                return self.snapshot()
            # Reobserve, and keep exact customer/item guards from the original plan.
            observed = self.bridge.call('state.query', {'resource': 'all', 'limit': 2048})
            if observed.get('status') != 'completed':
                raise TaskHalt('fresh_observation_failed')
            context = {'state': observed['data']['data'], 'result': self.result}
            if self.phase != 'verify' and not matches(context, self.steps[self.index].get('guard', [])):
                raise TaskHalt('player_intervention_guard_changed_replan_required')
            self.stop_epoch = state.get('stop_epoch', 0)
            self.stop_requested.clear()
            self.status, self.reason = 'running', 'resumed_after_fresh_observation'
            self.deadline = time.monotonic() + self.steps[self.index].get('timeout', 120)
            return self.snapshot()

    def _dispatch(self, operation, args):
        if self.stop_requested.is_set():
            return False
        # This id is exposed before publication, so callers can reconcile a late receipt.
        self.pending = {'request_id': uuid.uuid4().hex, 'operation': operation, 'args': deepcopy(args)}
        try:
            receipt = self.bridge.call(operation, args, request_id=self.pending['request_id'])
        except Exception as exc:
            self.status, self.reason = 'needs_review', 'dispatch_unconfirmed_no_replay: ' + str(exc)
            return False
        return self._receipt(receipt)

    def _receipt(self, receipt):
        status = receipt.get('status')
        if status in ('rejected', 'outcome_unknown'):
            self.status, self.reason = 'needs_review', status + ': ' + str(receipt.get('data'))
            return False
        self.result = receipt.get('data')
        if self.steps[self.index].get('kind', 'call') == 'call':
            self.phase = 'verify'
        elif self.pending['operation'] == 'shop.control':
            self.phase = {'call': 'called', 'greet': 'greeted', 'dismiss': 'dismissed', 'close_trade': 'closing'}.get(self.pending['args'].get('action'), self.phase)
        self.results.append({'step_index': self.index, 'request_id': self.pending['request_id'],
            'operation': self.pending['operation'], 'status': status, 'data': self.result})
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
                        elif self._dispatch(step['operation'], step.get('args', {})):
                            self.phase = 'verify'
                    else:
                        self._shop(kind, step, state, response['data']['state_version'])
            except Exception as exc:
                self.pause('observation_or_task_error: ' + str(exc), stop_game=False)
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
    def __init__(self, bridge):
        self.bridge = bridge
        self.tasks = {}
        self.lock = threading.Lock()

    def create(self, steps, name='APIbridge task'):
        with self.lock:
            if any(t.status in ('running', 'paused', 'needs_review') for t in self.tasks.values()):
                raise TaskHalt('finish_or_cancel_existing_task_first')
            task = Task(self.bridge, steps, name)
            self.tasks[task.id] = task
            threading.Thread(target=self._run, args=(task,), daemon=True).start()
            return task.snapshot()

    def _run(self, task):
        while task.status != 'completed' and task.status != 'cancelled':
            task.tick()
            time.sleep(.25)

    def control(self, task_id, action):
        task = self.tasks[task_id]
        if action == 'stop':
            task.pause()
        elif action == 'resume':
            task.resume()
        elif action == 'cancel':
            task.pause()
            task.status, task.reason = 'cancelled', 'cancelled_keep_receipts_and_reconcile_inflight'
        else:
            raise ValueError('action_stop_resume_cancel')
        return task.snapshot()
