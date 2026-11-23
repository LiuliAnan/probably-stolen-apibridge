"""Run one scoped unattended game sale, never available via the MCP server."""
import argparse
import json
import sys

from agent.approved_sale import ApprovedSales, JOURNAL
from host.client import Bridge
from host.journal import TaskJournal


def main():
    cli = argparse.ArgumentParser(description=__doc__)
    for field in ('name', 'session', 'run-id', 'lineage', 'customer-id', 'item-id'):
        cli.add_argument('--' + field, required=True)
    for field in ('slot', 'stop-epoch', 'day', 'expected-price', 'min-cash', 'night-reserve'):
        cli.add_argument('--' + field, required=True, type=int)
    cli.add_argument('--protect', action='append', default=[])
    args = cli.parse_args()
    try:
        with TaskJournal(JOURNAL) as journal:
            result = ApprovedSales(Bridge(), journal).run_acceptance(**vars(args))
    except (OSError, ValueError, RuntimeError) as exc:
        result = {'status': 'refused', 'reason': str(exc)}
    print(json.dumps(result, ensure_ascii=False, indent=2), flush=True)
    return 0 if result['status'] == 'verified' else 2


if __name__ == '__main__':
    sys.exit(main())
