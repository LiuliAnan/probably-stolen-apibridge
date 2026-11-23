"""Read-only Apprentice strategy: ordinary revenue first, then one fully budgeted water batch."""
from __future__ import annotations

from .knowledge import Knowledge, norm
from .observe import TRADE_NAMES, mapping, nonnegative, rows
from .planner import POLICY, POLICY_VERSION

STRATEGY = 'apprentice_mixed_v1'
REFERENCES = {
    'ordinary_sales': ('apprentice', '第一轮买卖怎么做？', '交易规则', '成交'),
    'water_kit': ('wild-starter-kits', '水资源交易', '水资源交易', '获取与解锁'),
    'raw_water': ('wild-starter-kits', '领到净水套装后，第一批水从哪里来？', '水资源交易', '原水与设备来源'),
    'testing': ('water-purification', '水质检测试纸：先查这一罐的水质', '水质扫描仪', '概览'),
    'treatment': ('water-purification', '海德拉科技微型净水器', '水质', '提升水质'),
    'reserve': ('ending-and-buyout', '按下一次收租安排现金', '房租', '预期租金'),
    'night': ('theft-insurance-and-alarms', '确认睡觉前，先安排当夜保险', '房租', '欠租'),
}
MILESTONES = (
    '用现有食品／日用品引来买家。只评估未保留的单件；成交后核对钱包与标的，再把普通货实收记入账。',
    '拿到普通货实收后，用同档的原版报价算原水、容器、净水工具和两次检测的成本；单独留租金／按揭、保险夜费和普通货周转金。套装不送原水。',
    '只验证一批：核对当批容量、工具耐久及前后两次水质；只展示合格的真实待售水。有原版买家和单件实报才评估出售；到账再记收入。继续经营普通货。',
)


def refs(kb: Knowledge) -> dict:
    guides = {(r['page'], r['section']): r for r in kb.rows_for_import('guides', 'probablystolenguide')}
    facts = sorted(kb.rows_for_import('facts', 'biligame') + kb.rows_for_import('facts', 'native_manual'),
                   key=lambda r: r['chunk_id'])
    result = {}
    for key, (page, section, fact_page, fact_section) in REFERENCES.items():
        selected = (guides.get((page, section)),
                    next((r for r in facts if (r['page'], r['section']) == (fact_page, fact_section)), None))
        result[key] = {r['corpus']: {f: r[f] for f in ('chunk_id', 'corpus', 'page', 'section', 'source_url')}
                       for r in selected if r}
    return result


def startup(observation: dict, quotes: list[dict]) -> dict:
    """Price alternatives without spending a single favor more than once."""
    roles = observation.get('owned_roles')
    owned = {r for r in roles if isinstance(r, str)} if isinstance(roles, list) else set()
    visible_tap = observation.get('visible_tap_hint') is True
    kit_owned = observation.get('water_kit_unlocked')
    favor = nonnegative(observation.get('observed_network_favor'))

    def quote(role, network=False):
        if network and favor is None:
            return None
        if not network and observation.get('single_unit_counter') is not True:
            return None
        return min((q for q in quotes if q.get('kind') == 'buy' and q.get('role') == role and q['count'] == 1
                    and (q.get('payment') == 'native_favor_first' if network else q.get('payment') is None)),
                   key=lambda q: q['amount'], default=None)

    raw, supply = quote('raw'), quote('tap_supply', True) if visible_tap else None
    if 'raw' in owned:
        sources = [('owned_nonempty_vessel', None)]
    else:
        sources = []
        if visible_tap and observation.get('verified_tap_supply') is True:
            sources.append(('visible_unlocked_tap', None))
        if raw is not None:
            sources.append(('counter_nonempty_vessel', raw))
        if supply is not None:
            sources.append(('current_tap_unlock_quote', supply))
        sources = sources or [('unknown', None)]
    kit = quote('water_kit', True) if kit_owned is False else None
    strips = nonnegative(observation.get('owned_unused_strips')) or 0
    options = []
    for source, source_quote in sources:
        for kit_quote in ([None, kit] if kit is not None else [None]):
            charges = [q for q in (kit_quote, source_quote) if q is not None]
            missing = []
            if source == 'unknown':
                missing.append('raw_water_unverified')
            requirements = []
            if kit_quote is None:
                if 'micro' not in owned:
                    requirements.append(('micro', quote('micro')))
                if 'container' not in owned and source not in ('owned_nonempty_vessel', 'counter_nonempty_vessel'):
                    requirements.append(('container', quote('container')))
                if 'scanner' not in owned and strips < 2:
                    detector = quote('scanner')
                    strip = quote('strip') if strips == 1 else None
                    if strip and (detector is None or strip['amount'] <= detector['amount']):
                        detector = strip
                    requirements.append(('two_tests', detector))
            for requirement, part_quote in requirements:
                if part_quote is None:
                    missing.append(f'{requirement}_unverified')
                else:
                    charges.append(part_quote)
            total = sum(q['amount'] for q in charges)
            favor_used = min(favor or 0, sum(q['amount'] for q in charges if q.get('payment') == 'native_favor_first'))
            options.append({'raw_water_path': source, 'kit_path': 'quoted_set' if kit_quote is not None else 'separate_or_owned',
                'missing': missing, 'known_panel_total': total, 'known_cash_subtotal': total - favor_used,
                'estimated_favor_used': favor_used, 'estimated_cash_total': None if missing else total - favor_used,
                'kit_contents_require_live_verification': kit_quote is not None,
                'cost_items': [{**{k: q.get(k) for k in ('role', 'amount', 'payment')},
                                'label': str(q.get('label') or '')[:120]} for q in charges]})
    return min(options, key=lambda p: (bool(p['missing']), len(p['missing']), p['known_cash_subtotal']))


def plan_mixed(kb: Knowledge, observation: dict, *, min_cash: int = 0,
               overnight_reserve: int | None = None, working_capital_reserve: int | None = None,
               protected: list[str] | None = None) -> dict:
    if (nonnegative(min_cash) is None or (overnight_reserve is not None and nonnegative(overnight_reserve) is None)
            or (working_capital_reserve is not None and not nonnegative(working_capital_reserve))):
        raise ValueError('invalid_mixed_reserve')
    protected = [] if protected is None else protected
    if not isinstance(protected, list) or len(protected) > 24 or any(
            not isinstance(s, str) or not 1 <= len(s.strip()) <= 96 for s in protected):
        raise ValueError('invalid_protected_labels')
    banned = {norm(s) for s in protected}
    evidence, index = refs(kb), kb.info()
    available = observation.get('available') is True
    scenario = observation.get('scenario') if available else None
    cash, rent = (nonnegative(observation.get(k)) if available else None for k in ('cash', 'rent_reserve'))
    floor = (max(min_cash, rent + overnight_reserve + working_capital_reserve)
             if None not in (rent, overnight_reserve, working_capital_reserve) else None)
    spendable = max(0, cash - floor) if None not in (cash, floor) else None
    quotes = [q for q in rows(observation.get('quotes')) if available and nonnegative(q.get('amount')) is not None
              and nonnegative(q.get('count')) is not None]

    def safe_stock(label):
        return isinstance(label, str) and norm(label) in TRADE_NAMES and norm(label) not in banned

    stock = observation.get('sellable_stock_candidates')
    stock = sorted({label for label in stock if safe_stock(label)}) if available and isinstance(stock, list) else []
    sales = [{k: q[k] for k in ('label', 'amount')} for q in quotes if q.get('kind') == 'sell' and q['count'] == 1
             and q['amount'] > 0 and safe_stock(q.get('label')) and observation.get('single_unit_counter') is True]
    receipt = mapping(observation.get('last_verified_ordinary_sale')) if available else {}
    sale_verified = (receipt.get('source') == 'verified_same_run_sale_receipt'
                     and isinstance(receipt.get('label'), str) and norm(receipt['label']) in TRADE_NAMES
                     and bool(nonnegative(receipt.get('amount'))) and nonnegative(receipt.get('day')) is not None
                     and nonnegative(observation.get('day')) is not None and receipt['day'] <= observation['day'])
    estimate = startup(observation, quotes) if available and scenario == 'apprentice' else None
    total = estimate['estimated_cash_total'] if estimate else None
    gap = max(0, floor + total - cash) if None not in (floor, total, cash) else None
    missing = []
    if any(set(r) != {'guides', 'facts'} for r in evidence.values()):
        missing.append('mixed_reference_snapshot_incomplete')
    if not available:
        missing.append('observation_unavailable')
    elif scenario != 'apprentice':
        missing.append('apprentice_scenario_unverified')
    if available and None in (cash, floor):
        missing.append('cash_or_reserves_unknown')
    if available and not sale_verified:
        missing.append('ordinary_sale_receipt_required')
    if estimate:
        missing.extend(estimate['missing'])
    if not available:
        stage, reason = 'pause', '没有当前游戏观察；仅返回策略和资料，不推断钱包或库存。'
    elif scenario != 'apprentice':
        stage, reason = 'pause', '当前没有学徒开局证据；其他开局不能当作这条路线的验收。'
    elif 'mixed_reference_snapshot_incomplete' in missing:
        stage, reason = 'pause', '当前 MCP 快照缺少混合路线依据；请用已验收的候选库，暂不推进。'
    elif not sale_verified:
        stage, reason = (('raise_capital', '先用普通库存筹资。现报价只供评估，尚未证明有钱到账。') if stock or sales
                         else ('verify_ordinary_market', '未看到可售普通库存、报价或实收记录；先核对原版库存和顾客。'))
    elif None in (spendable, total):
        stage, reason = 'verify_startup', '已有普通货实收，但真正的原水、完整购置报价或预留未核清；不先买套装。'
    elif gap:
        stage, reason = 'funding_gap', f'按当前成本及预留仍差 {gap} 信用点；继续普通货周转，不动预留。'
    else:
        stage, reason = 'prepare_water', '首批预算在预留内；只可规划备料和试验，购置前重核报价、套装实物、容器和耐久。'
    sources = {r['chunk_id']: r for entries in evidence.values() for r in entries.values()}
    return {'goal': 'mixed', 'strategy': STRATEGY, 'mode': 'read_only_draft', 'execution_allowed': False,
            'policy_version': POLICY_VERSION, 'policy': list(POLICY), 'knowledge_snapshot': index['snapshot'],
            'observation': {k: observation.get(k) for k in ('source', 'reason', 'observation_id', 'binding_id', 'slot', 'day', 'scenario')},
            'budget': {'cash': cash, 'rent_or_mortgage_reserve': rent, 'overnight_reserve': overnight_reserve,
                       'working_capital_reserve': working_capital_reserve, 'minimum_cash_floor': min_cash,
                       'effective_cash_floor': floor, 'spendable_before_quotes': spendable,
                       'startup': estimate, 'funding_gap': gap},
            'ordinary_sales': {'stock_candidates': stock, 'current_single_unit_quotes': sales,
                               'last_verified_receipt': {k: receipt[k] for k in ('label', 'amount', 'day', 'source')} if sale_verified else None},
            'evidence': evidence, 'protected': protected, 'missing': missing,
            'route_card': {'route': stage, 'reasons': [reason], 'milestones': list(MILESTONES),
                           'phase': 'prepare_only' if stage == 'prepare_water' else 'observe_only',
                           'sources': list(sources.values()), 'water_sale_verified': False,
                           'restart_policy': '读新鲜同档观察再重算；不从旧报价或未确认回执自动继续。'}}
