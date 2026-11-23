"""Replay frozen questions and synthetic snapshots through the real stdio MCP protocol."""
from __future__ import annotations

import argparse
import asyncio
import json
from pathlib import Path
import tempfile
from types import SimpleNamespace

from agent.controller import run
from agent.knowledge import DEFAULT_DB, ROOT, Knowledge

FIXTURES = ROOT / 'tests/fixtures/agent/cases.json'


async def evaluate(db: Path) -> dict:
    cases = json.loads(FIXTURES.read_text(encoding='utf-8'))
    kb = Knowledge(db)
    report = {'index': kb.info(), 'retrieval': [], 'dry_runs': []}
    for corpus, query, expected in cases['queries']:
        hits = [hit['page'] + '#' + hit['section'] for hit in kb.search(query, corpus)]
        passed = bool(set(hits) & set(expected)) if expected else not hits
        report['retrieval'].append({'corpus': corpus, 'query': query, 'pass': passed, 'answerable': bool(expected), 'hits': hits})
    with tempfile.TemporaryDirectory() as directory:
        for case in cases['scenarios']:
            path = Path(directory) / (case['id'] + '.json')
            path.write_text(json.dumps(case, ensure_ascii=False), encoding='utf-8')
            for i in range(3):
                args = SimpleNamespace(db=db, fixture=path, slot=None, goal='water', min_cash=200,
                    overnight_reserve=35, protect=[], card=None, ollama_model=None)
                plan = await run(args)
                report['dry_runs'].append({'id': case['id'], 'round': i+1, 'expected': case['expect'],
                   'actual': plan['route_card']['route'], 'pass': plan['route_card']['route'] == case['expect'] and
                    not plan['execution_allowed'] and plan['observation']['source'] == 'offline_fixture'})
    answerable = [row for row in report['retrieval'] if row['answerable']]
    report['answerable_recall_at_5'] = sum(row['pass'] for row in answerable) / len(answerable)
    report['passed'] = (len(answerable) >= 15 and report['answerable_recall_at_5'] >= .90
                        and all(row['pass'] for row in report['retrieval'] if not row['answerable'])
                        and all(row['pass'] for row in report['dry_runs']))
    return report


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--db', type=Path, default=DEFAULT_DB)
    args = parser.parse_args()
    report = asyncio.run(evaluate(args.db))
    print(json.dumps(report, ensure_ascii=False, indent=2))
    raise SystemExit(0 if report['passed'] else 1)


if __name__ == '__main__':
    main()
