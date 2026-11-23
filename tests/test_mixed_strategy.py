from __future__ import annotations

import asyncio
from copy import deepcopy
from hashlib import sha256
from importlib.util import find_spec
import json
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
import unittest

from agent.knowledge import Knowledge, write_database
from agent.mixed_mirror import SELECTED, build
from agent.mixed_strategy import REFERENCES, plan_mixed
from agent.observe import project
from test_game_agent import chunk, snapshot


class MixedStrategyTests(unittest.TestCase):
    def setUp(self):
        tmp = TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.base, self.candidate = self.root / 'old.sqlite3', self.root / 'candidate.sqlite3'
        facts = [dict(chunk('biligame', section, '配套事实：' + section, page=page), corpus='facts')
                 for page, section in sorted({ref[2:] for ref in REFERENCES.values()})]
        write_database(self.base, facts + [chunk(site='probablystolenguide')])
        self.mirror = self.root / 'mirror'
        self.manifest = self.mirror / 'manifest.json'
        pages = []
        for slug, headings in SELECTED.items():
            slug = 'zh-hans/' + slug
            path = f'markdown/{slug}.md'
            content = '\n\n'.join(f'## {h}\n\n办法：{h}，只认原版证据。' for h in headings)
            target = self.mirror / path
            target.parent.mkdir(parents=True, exist_ok=True)
            target.write_bytes(content.encode())
            pages.append({'slug': slug, 'markdown': path, 'url': 'https://probablystolenguide.com/' + slug,
                          'markdownBytes': len(content.encode()), 'title': headings[0], 'section': 'guide'})
        self.data = {'generatedAt': 'synthetic', 'pages': pages, 'counts': {'pages': len(pages)}}
        self.manifest.write_text(json.dumps(self.data), encoding='utf-8')
        self.base_hash = sha256(self.base.read_bytes()).hexdigest()
        self.report = build(self.mirror, self.base, self.candidate)
        self.kb = Knowledge(self.candidate)

    def plan(self, observed, **overrides):
        result = plan_mixed(self.kb, observed, **{'min_cash': 200, 'overnight_reserve': 11,
                                                'working_capital_reserve': 20, **overrides})
        self.assertFalse(result['execution_allowed'])
        return result

    @staticmethod
    def observation():
        return {'available': True, 'source': 'offline_fixture', 'scenario': 'apprentice', 'day': 3, 'cash': 560,
                'rent_reserve': 200, 'sellable_stock_candidates': ['一支牙膏', '水罐'], 'single_unit_counter': True,
                'quotes': [{'kind': 'sell', 'label': '一支牙膏', 'amount': 32, 'count': 1}],
                'last_verified_ordinary_sale': {'label': '一支牙膏', 'source': 'verified_same_run_sale_receipt',
                                                'amount': 32, 'day': 3}}

    @staticmethod
    def buy(role, amount, network=False):
        return {'kind': 'buy', 'role': role, 'amount': amount, 'count': 1,
                **({'payment': 'native_favor_first'} if network else {})}

    def test_import_provenance_exact_sections_and_no_overwrite(self):
        self.assertEqual(self.report['reviewed_sections'], sum(map(len, SELECTED.values())))
        self.assertEqual(self.report['mirror_pages'], len(SELECTED))
        self.assertEqual(self.base_hash, sha256(self.base.read_bytes()).hexdigest())
        self.assertEqual(Knowledge(self.base).rows_for_import('facts', 'biligame'),
                         self.kb.rows_for_import('facts', 'biligame'))
        for subsection in ('第一轮买卖怎么做？', '领到净水套装后，第一批水从哪里来？', '按下一次收租安排现金'):
            with self.subTest(subsection=subsection):
                match = self.kb.search(subsection, 'guides')[0]
                self.assertEqual(match['section'], subsection)
                saved = self.kb.get(match['chunk_id'])
                self.assertEqual(sha256(saved['text'].encode()).hexdigest(), saved['content_hash'])
        with self.assertRaisesRegex(ValueError, 'new_candidate'):
            build(self.mirror, self.base, self.base)

    def test_import_refuses_wrong_origin_or_duplicate_section(self):
        invalid = deepcopy(self.data)
        invalid['pages'][0]['url'] = 'https://example.org/' + invalid['pages'][0]['slug']
        self.manifest.write_text(json.dumps(invalid), encoding='utf-8')
        with self.assertRaisesRegex(ValueError, 'manifest_row'):
            build(self.mirror, self.base, self.root / 'wrong.sqlite3')
        changed = deepcopy(self.data)
        row = changed['pages'][0]
        md = self.mirror / row['markdown']
        md.write_bytes(md.read_bytes() + b'\n\n' + md.read_bytes())
        row['markdownBytes'] = md.stat().st_size
        self.manifest.write_text(json.dumps(changed), encoding='utf-8')
        with self.assertRaisesRegex(ValueError, 'duplicate_mirror_section'):
            build(self.mirror, self.base, self.root / 'dup.sqlite3')

    def test_only_ordinary_actual_sale_unlocks_budget_gate(self):
        obs = {**self.observation(), 'owned_roles': ['micro', 'raw', 'scanner'], 'last_verified_ordinary_sale': None}
        plan = self.plan(obs)
        self.assertEqual(plan['route_card']['route'], 'raise_capital')
        self.assertIsNone(plan['ordinary_sales']['last_verified_receipt'])
        self.assertEqual(plan['ordinary_sales']['current_single_unit_quotes'][0]['amount'], 32)
        plan = self.plan(obs, protected=['一支牙膏'])
        self.assertEqual(plan['route_card']['route'], 'verify_ordinary_market')
        self.assertFalse(plan['ordinary_sales']['current_single_unit_quotes'])
        obs['last_verified_ordinary_sale'] = {**self.observation()['last_verified_ordinary_sale'], 'label': '水罐'}
        self.assertEqual(self.plan(obs)['route_card']['route'], 'raise_capital')

    def test_kit_and_visible_tap_never_invent_raw_or_recommend_repeat_kit(self):
        obs = {**self.observation(), 'visible_tap_hint': True, 'water_kit_unlocked': False, 'observed_network_favor': 8,
               'quotes': [self.buy('water_kit', 300, True)]}
        plan = self.plan(obs)
        self.assertEqual(plan['route_card']['route'], 'verify_startup')
        self.assertIn('raw_water_unverified', plan['missing'])
        self.assertIsNone(plan['budget']['startup']['estimated_cash_total'])
        self.assertEqual(plan['budget']['startup']['known_cash_subtotal'], 292)
        plan = self.plan({**obs, 'water_kit_unlocked': True, 'owned_roles': ['micro', 'container'], 'owned_unused_strips': 3})
        self.assertEqual(plan['budget']['startup']['cost_items'], [])
        self.assertEqual(plan['route_card']['route'], 'verify_startup')

    def test_favor_counts_once_and_floor_includes_working_capital(self):
        obs = {**self.observation(), 'visible_tap_hint': True, 'water_kit_unlocked': False, 'observed_network_favor': 8,
               'quotes': [self.buy('water_kit', 300, True), self.buy('tap_supply', 250, True)]}
        plan = self.plan(obs)
        self.assertEqual(plan['route_card']['route'], 'funding_gap')
        self.assertEqual(plan['budget']['startup']['estimated_cash_total'], 542)
        self.assertEqual(plan['budget']['funding_gap'], 213)
        plan = self.plan({**obs, 'cash': 773})
        self.assertEqual(plan['route_card']['route'], 'prepare_water')
        self.assertEqual(plan['route_card']['phase'], 'prepare_only')
        self.assertFalse(plan['route_card']['water_sale_verified'])
        self.assertEqual(self.plan({**obs, 'cash': 773}, working_capital_reserve=None)['route_card']['route'], 'verify_startup')

    def test_after_kit_raw_quote_and_consumables(self):
        obs = {**self.observation(), 'cash': 268, 'water_kit_unlocked': True, 'owned_roles': ['container', 'micro'],
               'owned_unused_strips': 2, 'quotes': [self.buy('raw', 60)]}
        plan = self.plan(obs)
        self.assertEqual(plan['route_card']['route'], 'funding_gap')
        self.assertEqual(plan['budget']['funding_gap'], 23)
        plan = self.plan({**obs, 'cash': 291})
        self.assertEqual(plan['budget']['startup']['raw_water_path'], 'counter_nonempty_vessel')
        self.assertEqual(plan['route_card']['route'], 'prepare_water')
        self.assertIn('two_tests_unverified', self.plan({**obs, 'owned_unused_strips': 1})['missing'])
        self.assertIn('raw_water_unverified', self.plan({**obs, 'single_unit_counter': False})['missing'])
        self.assertEqual(self.plan({**obs, 'scenario': 'water_trader'})['route_card']['route'], 'pause')
        floor_not_met = self.plan({**obs, 'cash': 50, 'owned_roles': ['container', 'micro', 'raw']})
        self.assertEqual(floor_not_met['budget']['startup']['estimated_cash_total'], 0)
        self.assertEqual(floor_not_met['route_card']['route'], 'funding_gap')

    def test_projection_only_passes_verified_single_sale_and_visible_kit_quote(self):
        state = snapshot()
        s = state['state']
        s['persistence']['domains']['run'].update(start_scenario_id='apprentice', day_counter=3)
        s['network'] = {'available': True, 'cash': 550, 'favor': 8, 'quote_id': 'do-not-expose-network',
                        'upgrades': [{'upgrade_id': 'WATER_TRADER', 'title': '水资源交易', 'cost': 300,
                                      'ready': True, 'unlocked': False, 'prerequisites_met': True}]}
        tx = {'mode': 'sell', 'status': 'completed', 'native_callback': 'OnSellAllClick_single_staged_item',
              'verified': True, 'day': 3, 'price': 32, 'cash_before': 528, 'cash_after': 560,
              'goods': [{'label': '“泥炭”合成肉', 'count': 1, 'item_id': 'do-not-expose-sale'}]}
        s['trade']['transactions'] = [tx]
        obs = project(state)
        self.assertEqual(obs['last_verified_ordinary_sale']['amount'], 32)
        self.assertEqual(obs['quotes'][-1]['role'], 'water_kit')
        self.assertNotIn('do-not-expose', json.dumps(obs))
        s['network']['upgrades'][0]['prerequisites_met'] = False
        self.assertFalse(any(q.get('role') == 'water_kit' for q in project(state)['quotes']))
        for changed in ({'cash_after': 559}, {'verified': False}, {'day': 4}, {'mode': 'buy'},
                        {'goods': [tx['goods'][0], 'incomplete']}):
            s['trade']['transactions'] = [{**tx, **changed}]
            self.assertIsNone(project(state)['last_verified_ordinary_sale'])

    @unittest.skipUnless(find_spec('mcp'), 'optional Agent dependency')
    def test_real_stdio_fixture_and_knowledge_only(self):
        from mcp import ClientSession, StdioServerParameters
        from mcp.client.stdio import stdio_client
        fixture = self.root / 'observed.json'
        fixture.write_text(json.dumps({'observation': {**self.observation(), 'source': 'native_read_only_projection',
            'owned_roles': ['micro', 'raw', 'scanner']}}), encoding='utf-8')

        async def exercise(mode, source, route):
            args = ['-B', '-X', 'utf8', '-m', 'agent.mcp_server', '--db', str(self.candidate), *mode]
            async with stdio_client(StdioServerParameters(command=sys.executable, args=args)) as endpoints:
                async with ClientSession(*endpoints) as session:
                    await session.initialize()
                    tools = (await session.list_tools()).tools
                    self.assertEqual({t.name for t in tools}, {'game_observe', 'kb_search', 'kb_get', 'game_plan'})
                    self.assertTrue(all(t.annotations.readOnlyHint for t in tools))
                    self.assertTrue((await session.call_tool('game_execute_step', {})).isError)
                    observed = (await session.call_tool('game_observe', {})).structuredContent
                    self.assertEqual(observed['source'], source)
                    for corpus, query in [('facts', '原水与设备来源'), ('guides', '领到净水套装后，第一批水从哪里来？')]:
                        hits = (await session.call_tool('kb_search', {'corpus': corpus, 'query': query})).structuredContent
                        checked = (await session.call_tool('kb_get', {'chunk_id': hits['hits'][0]['chunk_id']})).structuredContent
                        self.assertEqual(checked['chunk']['section'], query)
                    planned = (await session.call_tool('game_plan', {'goal': 'mixed', 'min_cash': 200,
                        'overnight_reserve': 11, 'working_capital_reserve': 20})).structuredContent
                    self.assertEqual(planned['route_card']['route'], route)
                    self.assertFalse(planned['execution_allowed'])
                    self.assertEqual(planned['observation']['source'], source)
                    self.assertTrue(planned['evidence']['raw_water']['guides']['chunk_id'])
                    if source == 'knowledge_only':
                        self.assertIsNone(planned['budget']['cash'])
        asyncio.run(exercise(['--fixture', str(fixture)], 'offline_fixture', 'prepare_water'))
        asyncio.run(exercise(['--knowledge-only'], 'knowledge_only', 'pause'))
