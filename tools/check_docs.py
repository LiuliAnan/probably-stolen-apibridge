"""Check repository-relative Markdown links without accessing the network."""
from pathlib import Path
import re
from urllib.parse import unquote, urlsplit

ROOT = Path(__file__).resolve().parent.parent
LINK = re.compile(r"(?:\[[^\]\n]*\]\(\s*|^\s{0,3}\[[^\]\n]+\]:\s*)(<[^>\n]+>|[^\s)]+)")
LOCAL_DIRS = {".local", "build", "dist", "game-transport", "ModData", "artifacts"}
FENCE = re.compile(r"^\s{0,3}(`{3,}|~{3,})")


def relative_links(doc):
    fence = None
    for number, line in enumerate(doc.read_text(encoding="utf-8-sig").splitlines(), start=1):
        mark = FENCE.match(line)
        if mark:
            run = mark[1]
            if fence is None:
                fence = run
            elif run[0] == fence[0] and len(run) >= len(fence) and not line[mark.end():].strip():
                fence = None
            continue
        if fence:
            continue
        for match in LINK.finditer(line):
            url = urlsplit(match[1].strip("<>"))
            if not url.scheme and not url.netloc and url.path:
                yield number, unquote(url.path)


def find_target(parent, href):
    """Check exact casing even on Windows so GitHub can resolve the same path."""
    if href.startswith("/") or "\\" in href:
        return False
    for part in href.split("/"):
        if part in ("", "."):
            continue
        if part == "..":
            if parent == ROOT:
                return False
            parent = parent.parent
        else:
            if parent == ROOT and part in LOCAL_DIRS:
                return False
            if not parent.is_dir() or part not in {entry.name for entry in parent.iterdir()}:
                return False
            parent = parent / part
        if not parent.resolve().is_relative_to(ROOT):
            return False
    return parent.exists()


def main():
    docs = sorted((*ROOT.glob("*.md"), *(ROOT / "docs").rglob("*.md")))
    count = 0
    failures = []
    for doc in docs:
        for number, href in relative_links(doc):
            count += 1
            if not find_target(doc.parent, href):
                failures.append(f"{doc.relative_to(ROOT)}:{number}: unresolved relative link: {href}")
    for error in failures:
        print(error)
    print(f"Checked {count} relative links in {len(docs)} Markdown files.")
    return int(bool(failures))


if __name__ == "__main__":
    raise SystemExit(main())
