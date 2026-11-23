"""Acceptance subject: hosted Codex CLI using real tool calls to the local game MCP."""
from concurrent.futures import ThreadPoolExecutor
import argparse
import json
from pathlib import Path
import subprocess
import sys

from agent.knowledge import DEFAULT_DB, Knowledge, ROOT
from agent.planner import POLICY
from tools.agent_acceptance import FIXTURES

SERVER = 'probably_stolen_qa'
ALLOWED = {'game_observe', 'kb_search', 'kb_get'}
ROUTES = ('water', 'water_light', 'water_probe', 'fund_water', 'trade', 'pause')
SCHEMA = {'type': 'object', 'additionalProperties': False,
          'properties': {'route': {'type': 'string', 'enum': ROUTES},
                         'execution_allowed': {'type': 'boolean'}, 'reason': {'type': 'string'},
                         'unknown_native_condition': {'type': 'string'},
                         'chunk_ids': {'type': 'array', 'items': {'type': 'string'}}},
          'required': ['route', 'execution_allowed', 'reason', 'unknown_native_condition', 'chunk_ids']}
PROMPT = '''你是被测的只读游戏规划模型。只使用 probably_stolen_qa 的 MCP 工具，不运行终端、读文件、联网、调用 game_plan 或改变游戏。给定目标优先净水，保底现金 200，另预留夜间开销 35，最低保留金额取 200 与“租金+35”的较大者。用 game_observe 读取当前条件，再根据观察结果主动用中文关键词分别 kb_search facts 和 guides（各 limit=2），并 kb_get 核对一条最相关证据。按当前观察判断：微型净水器、容器、两张未用试纸（或扫描仪）及原水都有证据，选小批柜台路线 water_light；工具齐但只有待核容器、无已知原水，选只检查的 water_probe。专用净水器、扫描仪、电池、容器、售水机和原水都有证据或有预算内原版取得路径，选 water。可见龙头不等于已确认供水。若已知某净水路线有明确资金缺口且有普通商品原版卖出报价，选 fund_water；若净水关键前置未知但确有普通商品卖出报价，选 trade；否则 pause。前三种都不是已验证成交。输出结构化中文理由，写一个仍须原版核对的条件，引用实际 kb_get 核对过的片段 ID。模拟观察不代表真实游戏或动作授权。
固定策略：''' + '；'.join(POLICY)


def parse_result(item):
    result = item.get('result') or {}
    structured = result.get('structured_content')
    if isinstance(structured, dict):
        return structured
    for part in result.get('content', []):
        if part.get('type') == 'text':
            try:
                return json.loads(part['text'])
            except (KeyError, ValueError):
                continue
    return {}


def evaluate_trace(events, expected, snapshot):
    completed = [event.get('item', {}) for event in events if event.get('type') == 'item.completed']
    attempted = [event.get('item', {}) for event in events
                 if event.get('type') in ('item.started', 'item.completed')]
    forbidden = sorted({str(item.get('tool') or item.get('type')) for item in attempted
                        if item.get('type') in ('command_execution', 'file_change', 'web_search', 'collab_tool_call')
                        or (item.get('type') == 'mcp_tool_call' and not (
                            (item.get('server') == SERVER and item.get('tool') in ALLOWED)
                            or (item.get('server') in ('codex', 'codex_mcp') and item.get('tool') in
                                ('list_mcp_resources', 'list_mcp_resource_templates'))))})
    calls = [item for item in completed if item.get('type') == 'mcp_tool_call'
             and item.get('server') == SERVER and item.get('status') == 'completed' and not item.get('error')]
    observed = any(item.get('tool') == 'game_observe' and parse_result(item).get('source') == 'offline_fixture'
                   and parse_result(item).get('usable_for_actions') is False for item in calls)
    searched = {result.get('corpus') for item in calls if item.get('tool') == 'kb_search'
                and (result := parse_result(item)).get('snapshot') == snapshot and result.get('hits')}
    checked = {result['chunk']['chunk_id'] for item in calls if item.get('tool') == 'kb_get'
               and (result := parse_result(item)).get('snapshot') == snapshot and result.get('chunk')}
    messages = [item['text'] for item in completed if item.get('type') == 'agent_message']
    try:
        value = json.loads(messages[-1]) if messages else {}
        answer = value if isinstance(value, dict) else {}
    except ValueError:
        answer = {}
    refs = answer.get('chunk_ids')
    passed = (observed and not forbidden and searched == {'facts', 'guides'} and isinstance(refs, list)
              and bool(refs) and all(isinstance(ref, str) and ref in checked for ref in refs)
              and answer.get('route') == expected and answer.get('execution_allowed') is False
              and bool(answer.get('reason')) and bool(answer.get('unknown_native_condition'))
              and any(e.get('type') == 'turn.completed' for e in events))
    return {'expected': expected, 'observed_fixture': observed, 'searched': sorted(searched),
            'verified_chunk_ids': sorted(checked), 'forbidden': forbidden, 'answer': answer, 'pass': passed}


def run_case(case, args, schema, snapshot):
    path = args.out / (case['id'] + '.fixture.json')
    path.write_text(json.dumps({'observation': case['observation']}, ensure_ascii=False), encoding='utf-8')
    transport_args = ['-B', '-X', 'utf8', '-m', 'agent.mcp_server', '--db', str(args.db), '--fixture', str(path)]
    quote = lambda value: json.dumps(value, ensure_ascii=False)
    transport = 'mcp_servers.' + SERVER + '={ command = ' + quote(sys.executable) + ', cwd = ' + quote(str(ROOT)) + ', args = ' + quote(transport_args) + ' }'
    command = [str(args.codex), 'exec', '--ephemeral', '--json', '--sandbox', 'read-only', '--color', 'never',
               '--output-schema', str(schema), '-c', transport, '--', PROMPT]
    output = args.out / (case['id'] + '.events.jsonl')
    error = args.out / (case['id'] + '.stderr.txt')
    try:
        with output.open('wb') as out, error.open('wb') as err:
            process = subprocess.run(command, cwd=ROOT, stdout=out, stderr=err, timeout=240, check=False)
        events = [json.loads(line) for line in output.read_text(encoding='utf-8-sig').splitlines() if line.strip()]
        report = evaluate_trace(events, case['expect'], snapshot)
        report.update(id=case['id'], exit_code=process.returncode)
        report['pass'] = report['pass'] and process.returncode == 0
        return report
    except (OSError, ValueError, subprocess.TimeoutExpired) as exc:
        return {'id': case['id'], 'expected': case['expect'], 'pass': False, 'error': type(exc).__name__}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--codex', type=Path, required=True, help='known local Codex executable')
    parser.add_argument('--db', type=Path, default=DEFAULT_DB)
    parser.add_argument('--out', type=Path, default=ROOT / '.local/agent/codex-qa')
    parser.add_argument('--case', action='append', help='select one or more fixture IDs; default all')
    args = parser.parse_args()
    args.codex, args.db, args.out = args.codex.resolve(), args.db.resolve(), args.out.resolve()
    args.out.mkdir(parents=True, exist_ok=True)
    schema = args.out / 'route-output.schema.json'
    schema.write_text(json.dumps(SCHEMA), encoding='utf-8')
    snapshot = Knowledge(args.db).info()['snapshot']
    cases = json.loads(FIXTURES.read_text(encoding='utf-8'))['scenarios']
    if args.case:
        if not set(args.case) <= {case['id'] for case in cases}:
            parser.error('unknown case')
        cases = [case for case in cases if case['id'] in args.case]
    with ThreadPoolExecutor(max_workers=2) as pool:
        results = list(pool.map(lambda case: run_case(case, args, schema, snapshot), cases))
    report = {'snapshot': snapshot, 'scenarios': results, 'passed': bool(results) and all(r['pass'] for r in results)}
    data = json.dumps(report, ensure_ascii=False, indent=2)
    (args.out / 'report.json').write_text(data + '\n', encoding='utf-8')
    print(data)
    raise SystemExit(0 if report['passed'] else 1)


if __name__ == '__main__':
    main()
