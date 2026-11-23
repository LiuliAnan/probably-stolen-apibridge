"""Read only the bridge's normal visible projection; no bridge requests are submitted."""
from __future__ import annotations

from hashlib import sha256
import re
from threading import Lock
from typing import Any

from host.client import Bridge

from .knowledge import norm

WATER_VESSELS = ('瓶装水（大）', '瓶装水（标准）', '瓶装水（小）', '桶装水', '水瓶', '水罐',
                 '一瓶铁锈水', '一瓶沟渠水', '铁锈水', '沟渠水', 'rusty water', 'ditch water',
                 'water bottle', 'water jug', 'water bucket')
WATER_NAMES = frozenset(map(norm, WATER_VESSELS))
SUPPLY = {'GUTTERFLOW_TAP', 'RUSTWATER_TAP'}
WATER_KIT = 'WATER_TRADER'
CAPACITY = re.compile(r'(?m)^\s*\[[= ]+\]\s*(\d{1,8}(?:\.\d{1,4})?)\s*ml\s*/\s*(\d{1,8}(?:\.\d{1,4})?)\s*ml\s*$', re.I)
WARES = {
    'purifier': ('净水器', 'water purifier'),
    'scanner': ('水质扫描仪', 'water quality scanner', 'aquascan'),
    'power': ('能量电池', '能量电池(2型)', '自充电能量电池', 'energy cell'),
    'container': (*WATER_VESSELS, '25毫升量筒', '50毫升量筒', '100毫升量筒', 'graduated cylinder'),
    'outlet': ('自动售水机', '售水机', 'water vending machine'),
    'strip': ('水质检测试纸', 'water testing strip', 'water quality test strip'),
    'micro': ('海德拉科技微型净水器', 'hydra tech micro purifier', 'micro water purifier'),
    'tap': ('水龙头', 'faucet'),
}
# Do not assume unnamed stock/tools/needed supplies are safe to sell.
TRADE_STOCK = ('一卷厕纸', '一支牙膏', '代糖果汁', '泥炭合成肉', '“泥炭”合成肉', 'toilet paper', 'toothpaste')
TRADE_NAMES = frozenset(map(norm, TRADE_STOCK))


def lookup(label: str) -> str | None:
    return next((role for role, names in WARES.items() if norm(label) in {norm(s) for s in names}), None)


def nonnegative(value: Any) -> int | None:
    return value if type(value) is int and value >= 0 else None


def mapping(value: Any) -> dict:
    return value if isinstance(value, dict) else {}


def rows(value: Any) -> list[dict]:
    return [row for row in value if isinstance(row, dict)] if isinstance(value, list) else []


def text(value: Any, size=120) -> str:
    return value[:size] if isinstance(value, str) else ''


def unavailable(reason: str, **kwargs) -> dict:
    return {'available': False, 'reason': reason, 'source': 'native_read_only_projection', **kwargs}


def observed_fluid(inspection: dict) -> bool | None:
    """Only classify a current native capacity line, never label or purity."""
    if inspection.get('valid') is not True or inspection.get('source') != 'native_ordinary_item_tooltip':
        return None
    matches = CAPACITY.findall(re.sub(r'<[^>]*>', '', text(inspection.get('text'), 2400)))
    if len(matches) != 1:
        return None
    volume, capacity = map(float, matches[0])
    return volume > 0 if capacity > 0 and volume <= capacity else None


def verified_ordinary_receipt(trade: dict, current_day: int | None) -> dict | None:
    """Only report an actual same-run receipt, not UI quotes or inferred turnover."""
    if current_day is None:
        return None
    for tx in reversed(rows(trade.get('transactions'))):
        goods = tx.get('goods')
        day = nonnegative(tx.get('day'))
        price, before, after = (nonnegative(tx.get(k)) for k in ('price', 'cash_before', 'cash_after'))
        if (tx.get('mode') != 'sell' or tx.get('status') != 'completed' or tx.get('verified') is not True
                or tx.get('native_callback') != 'OnSellAllClick_single_staged_item'
                or day is None or day > current_day or not price or before is None or after != before + price
                or not isinstance(goods, list) or len(goods) != 1):
            continue
        good = mapping(goods[0]); label = text(good.get('label'))
        if nonnegative(good.get('count')) == 1 and norm(label) in TRADE_NAMES:
            return {'label': label, 'amount': price, 'day': day, 'source': 'verified_same_run_sale_receipt'}
    return None


def project(state: dict, *, expected_slot: int | None = None) -> dict:
    """Pure conversion for the live adapter and offline test evidence. Never forwards tokens/handles."""
    slot = nonnegative(state.get('slot_id'))
    if expected_slot is not None and slot != expected_slot:
        return unavailable('slot_mismatch')
    if state.get('stopped') is True:
        return unavailable('bridge_stopped')
    if state.get('native_dev_mode') is True or mapping(state.get('load_dialog')).get('open') is True:
        return unavailable('native_dev_or_pending_load')
    if state.get('ready') is not True or state.get('projection_live') is not True:
        return unavailable('game_not_ready_or_projection_idle')
    now = nonnegative(state.get('observed_at_ms'))
    observed = nonnegative(state.get('projection_observed_at_ms'))
    if now is None or observed is None or not 0 <= now - observed <= 3000:
        return unavailable('stale_projection')
    memory = mapping(state.get('run_memory'))
    if memory.get('error') or memory.get('available') is False:
        return unavailable('run_memory_unavailable')
    projection = mapping(state.get('state'))
    if projection.get('ready') is not True:
        return unavailable('no_normal_player_projection')
    domains = mapping(mapping(projection.get('persistence')).get('domains'))
    finance = mapping(domains.get('finance'))
    run = mapping(domains.get('run'))
    trade = mapping(projection.get('trade'))
    inventory = mapping(projection.get('inventory'))
    cash = nonnegative(finance.get('cash'))
    session = text(state.get('session_id'))
    run_id = text(state.get('run_id'))
    if cash is None or slot is None or not session or not run_id or run.get('slot_id') != slot:
        return unavailable('inconsistent_finance_or_save_identity')
    readiness = mapping(trade.get('readiness'))
    trade_available = (readiness.get('negotiation_open') is True and readiness.get('interaction_blocked') is False
                       and readiness.get('dialogue_flow_pending') is False and readiness.get('counter_goods_complete') is True
                       and mapping(trade.get('primary')).get('available') is True)
    trade_goods = rows(trade.get('goods'))
    owned_on_counter = {g['item_id'] for g in trade_goods if g.get('owned') is True and isinstance(g.get('item_id'), str)}
    stock_container = mapping(trade.get('containers')).get('stock')
    roles = set()
    stock = set()
    inspection = mapping(projection.get('last_inspection'))
    visible = {i['item_id']: i for i in rows(projection.get('items')) if isinstance(i.get('item_id'), str)}
    seen_strips = set()
    untested_vessel = False
    taps = False
    count = 0
    for item in rows(inventory.get('stored_items')):
        owned = (item.get('source') == 'live_owned_native_storage_graph' or item.get('item_id') in owned_on_counter
                 or (bool(stock_container) and item.get('container_id') == stock_container))
        label = text(item.get('label'))
        role = lookup(label) if label else None
        if role == 'tap' and owned and item.get('action_exposed') is True:
            taps = True  # Only a visible hint. Actual unlock/target is rechecked in a later execution milestone.
        if not owned or not nonnegative(item.get('count')):
            continue
        count += 1
        if role and role != 'tap':
            roles.add(role)
        item_id = item.get('item_id')
        if role == 'strip' and isinstance(item_id, str):
            seen_strips.add(item_id)
        if role == 'container' and norm(label) in WATER_NAMES:
            inspected_vessel = (isinstance(item_id, str) and item_id == inspection.get('item_id')
                                and bool(inspection.get('item_token')) and inspection['item_token'] ==
                                mapping(visible.get(item_id, {}).get('observation')).get('token'))
            filled = observed_fluid(inspection) if inspected_vessel else None
            if filled is True:
                roles.add('raw')  # Nonempty sample; contents and quality still need an actual test.
            elif filled is None:
                untested_vessel = True
        if norm(label) in TRADE_NAMES:
            stock.add(label)
    quotes = []
    single_unit_counter = False
    if trade_available:
        back_count = sum(g.get('side') == 'back' for g in trade_goods)
        single_unit_counter = back_count == 1 and all(
            nonnegative(g.get('count')) == 1 for g in trade_goods if g.get('side') == 'back')
        for good in trade_goods:
            if (good.get('side') != 'back' or good.get('source') != 'native_counter_negotiation_UI'
                    or good.get('refusal') or not nonnegative(good.get('offer')) or not nonnegative(good.get('count'))):
                continue
            label = text(good.get('label'))
            if trade.get('intent') in ('BUY', 'SELLNBUY') and good.get('owned') is True and norm(label) in TRADE_NAMES:
                quotes.append({'kind': 'sell', 'label': label, 'amount': good['offer'], 'count': good['count']})
            elif (trade.get('intent') in ('BUY', 'SELLNBUY') and good.get('owned') is True
                  and norm(label) in WATER_NAMES and back_count == good['count'] == 1):
                quotes.append({'kind': 'water_sale', 'label': label, 'amount': good['offer'], 'count': good['count']})
            elif trade.get('intent') in ('SELL', 'SELLNBUY') and good.get('owned') is False:
                role = lookup(label)
                if norm(label) in WATER_NAMES:
                    # An offer for a bottle alone is not evidence of raw water.
                    inspection_matches = (inspection.get('item_id') == good.get('item_id') and bool(good.get('item_token'))
                                          and inspection.get('item_token') == good['item_token'])
                    if inspection_matches and observed_fluid(inspection) is True:
                        role = 'raw'
                if role in ('purifier', 'scanner', 'power', 'container', 'micro', 'strip', 'raw'):
                    quotes.append({'kind': 'buy', 'role': role, 'label': label, 'amount': good['offer'], 'count': good['count']})
    network = mapping(projection.get('network'))
    observed_upgrades = rows(network.get('upgrades')) if network.get('available') is True else []
    kit = next((u for u in observed_upgrades if u.get('upgrade_id') == WATER_KIT), {})
    kit_state = kit.get('unlocked') if network.get('cash') == cash else None
    day = nonnegative(run.get('day_counter'))
    tap_supply = taps and any(u.get('upgrade_id') in SUPPLY and u.get('unlocked') is True for u in observed_upgrades)
    favor = nonnegative(network.get('favor'))
    if favor is not None and network.get('cash') == cash:
        for u in observed_upgrades:
            upgrade = u.get('upgrade_id')
            cost = nonnegative(u.get('cost'))
            if (upgrade in SUPPLY | {'VENDING_FOUNTAIN', WATER_KIT} and cost is not None and u.get('unlocked') is False
                    and u.get('ready') is True and u.get('prerequisites_met') is True):
                role = ('outlet' if upgrade == 'VENDING_FOUNTAIN' else 'water_kit' if upgrade == WATER_KIT else 'tap_supply')
                quotes.append({'kind': 'buy', 'role': role,
                               'label': text(u.get('title')), 'amount': cost, 'count': 1, 'payment': 'native_favor_first'})
    rent = nonnegative(finance.get('mortgage_weekly_payment' if finance.get('mortgage_active') is True else 'rent_amount_native'))
    if finance.get('property_paid') is True and finance.get('mortgage_active') is not True:
        rent = 0
    return {'available': True, 'source': 'native_read_only_projection', 'usable_for_actions': False,
        'slot': slot, 'day': day, 'scenario': text(run.get('start_scenario_id')),
        'game_version': text(state.get('game_version')), 'bridge_version': text(state.get('mod_version')),
        'binding_id': sha256(f"{slot}:{run_id}:{memory['lineage']}".encode()).hexdigest()[:24] if memory.get('lineage') else None,
        'observation_id': sha256(f"{session}:{run_id}:{observed}".encode()).hexdigest()[:16],
        'state_version': nonnegative(state.get('state_version')), 'cash': cash, 'rent_reserve': rent,
        'known_owned_instances': count, 'owned_roles': sorted(roles), 'visible_tap_hint': taps,
        'verified_tap_supply': tap_supply, 'unverified_water_vessel': untested_vessel,
        'owned_unused_strips': len(seen_strips), 'observed_network_favor': favor if network.get('cash') == cash else None,
        'sellable_stock_candidates': sorted(stock), 'quotes': quotes[:32],
        'single_unit_counter': single_unit_counter,
        'water_kit_unlocked': kit_state if type(kit_state) is bool else None,
        'last_verified_ordinary_sale': verified_ordinary_receipt(trade, day)}


class ReadOnlyGame:
    def __init__(self, bridge: Bridge | None = None, expected_slot: int | None = None):
        self.bridge = bridge if bridge is not None else Bridge()
        self.expected_slot = expected_slot
        self._bound = None
        self._binding_lock = Lock()

    def observe(self) -> dict:
        try:
            first = self.bridge.heartbeat()
            if self.expected_slot is not None and first.get('slot_id') != self.expected_slot:
                return unavailable('slot_mismatch')
            if (first.get('stopped') or first.get('native_dev_mode') or not first.get('ready')
                    or mapping(first.get('load_dialog')).get('open')):
                return project(first, expected_slot=self.expected_slot)
            state = self.bridge.state()  # only observer lease, never Bridge.call
            if (state.get('session_id'), state.get('run_id'), state.get('slot_id'), state.get('stop_epoch')) != (
                first.get('session_id'), first.get('run_id'), first.get('slot_id'), first.get('stop_epoch')):
                return unavailable('save_or_session_changed_while_observing')
            observation = project(state, expected_slot=self.expected_slot)
            if observation['available']:
                binding = (state['session_id'], state['run_id'], state['slot_id'], state.get('stop_epoch'),
                           observation['binding_id'])
                with self._binding_lock:
                    if self._bound is not None and self._bound != binding:
                        return unavailable('bound_game_changed_restart_observer')
                    self._bound = binding
            return observation
        except (OSError, RuntimeError):
            return unavailable('bridge_offline_or_observation_failed')
