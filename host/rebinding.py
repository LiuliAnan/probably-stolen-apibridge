"""Explicit projection rebinding. Stable native identities never authorize replay."""
from copy import deepcopy


READ_ONLY = frozenset(('machines.inspect', 'machines.catalog', 'power.inspect',
                      'items.identities', 'knowledge.read', 'shop.ledger',
                      'storage.layout', 'storage.accepts', 'business.inspect', 'marketplace.inspect'))


def capture(bridge, binding, scope):
    identity = bridge.call('items.identities', {})
    memory = bridge.call('persistence.inspect', {})
    if identity.get('status') != 'completed' or memory.get('status') != 'completed':
        raise ValueError('stable_identity_observation_failed')
    rows, saved = identity['data'], memory['data']
    if (rows['scope'] != scope or rows['slot_id'] != binding['slot_id'] or
            rows['run_id'] != binding['run_id'] or not saved.get('available') or not saved.get('lineage')):
        raise ValueError('stable_identity_save_binding_mismatch')
    return {'lineage': saved['lineage'], 'items': {
        r['item_id']: {'persistent_id': r['persistent_id'], 'count': r['count']}
        for r in rows['entries'] if r.get('persistent_id') and r.get('unique_in_observed_inventory')}}


def prepare(task, state, identities, memory):
    anchor = (task.recovery or {}).get('stable_anchor')
    if not anchor:
        raise ValueError('task_has_no_prior_stable_identity_anchor')
    if (state.get('slot_id') != task.binding['slot_id'] or state.get('run_id') != task.binding['run_id'] or
            not memory.get('available') or memory.get('lineage') != anchor['lineage'] or
            identities.get('slot_id') != state.get('slot_id') or identities.get('run_id') != state.get('run_id') or
            identities.get('scope') != state.get('state', {}).get('identity_scope')):
        raise ValueError('rebind_save_or_lineage_mismatch')
    loaded = memory.get('loaded_receipts', [])
    for receipt in task.results:
        if receipt['status'] not in ('completed', 'invoked', 'accepted'):
            raise ValueError('rebind_requires_successful_dispatch_receipts')
        if receipt['operation'] not in READ_ONLY and not any(
                r.get('request_id') == receipt['request_id'] and r.get('session_id') ==
                (task.recovery or {}).get('receipt_sessions', {}).get(receipt['request_id'], task.binding['session_id']) and
                r.get('operation') == receipt['operation'] and r.get('status') == receipt['status'] for r in loaded):
            raise ValueError('effect_not_proven_in_loaded_save_no_replay')
    current = {}
    for row in identities['entries']:
        key = row.get('persistent_id')
        if key:
            current.setdefault(key, []).append(row)
    mapping = {}
    for old, source in anchor['items'].items():
        rows = current.get(source['persistent_id'], [])
        if len(rows) == 1 and rows[0].get('unique_in_observed_inventory') and rows[0]['count'] == source['count']:
            mapping[old] = rows[0]['item_id']

    def replace(value):
        if isinstance(value, dict):
            return {replace(k): replace(v) for k, v in value.items()}
        if isinstance(value, list):
            return [replace(v) for v in value]
        if not isinstance(value, str):
            return value
        if value in mapping:
            return mapping[value]
        # Conditions may address an exact item as a dotted path component.
        parts = value.split('.')
        for index, part in enumerate(parts):
            if part in mapping:
                parts[index] = mapping[part]
        replaced = '.'.join(parts)
        if task.scope in replaced:
            raise ValueError('unmapped_old_projection_reference_or_token')
        return replaced

    steps = deepcopy(task.steps)
    for index in range(task.index, len(steps)):
        step = steps[index]
        if index == task.index and task.phase == 'verify':
            # This invocation is never dispatched again. Keep its historical args
            # and result tests; only fresh state references need new identities.
            step['verify'] = [replace(c) if c['path'].startswith('state.') else c for c in step.get('verify', [])]
            continue
        if step.get('kind', 'call') not in ('call', 'wait'):
            raise ValueError('customer_phase_requires_new_plan')
        if step.get('operation', '').startswith(('trade.', 'action.', 'afterhours.', 'network.', 'marketplace.')):
            raise ValueError('ephemeral_business_context_requires_new_plan')
        if any(k.endswith('token') or k in ('control_id', 'container_id', 'quote_id', 'window_id', 'customer_id')
               for k in step.get('args', {})):
            raise ValueError('fresh_action_context_requires_new_plan')
        steps[index] = replace(step)
    if task.phase == 'verify' and not any(c['path'].startswith('state.') for c in steps[task.index].get('verify', [])):
        raise ValueError('rebind_verification_requires_fresh_state_condition')
    return steps, mapping
