"""Print the local knowledge catalog without exposing cached article bodies."""
import argparse
import json
from pathlib import Path

from .knowledge import DEFAULT_DB, Knowledge


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--db', type=Path, default=DEFAULT_DB)
    args = parser.parse_args()
    print(json.dumps(Knowledge(args.db).catalog(), ensure_ascii=False, indent=2))


if __name__ == '__main__':
    main()
