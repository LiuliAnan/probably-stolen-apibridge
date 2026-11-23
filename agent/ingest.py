"""Explicit, low-rate import of reviewed public pages. Not reachable from MCP."""
from __future__ import annotations

import argparse
from dataclasses import dataclass
from datetime import datetime, timezone
from hashlib import sha256
from http.client import RemoteDisconnected
import json
import os
from pathlib import Path
import re
import tempfile
import time
from urllib.error import HTTPError, URLError
from urllib.parse import quote, unquote, urlsplit
from urllib.request import Request, build_opener, HTTPRedirectHandler
from urllib.robotparser import RobotFileParser

from .knowledge import DEFAULT_DB, write_database

USER_AGENT = 'APIbridgeKnowledge/0.1 (local read-only research)'
MAX_BYTES = 2_500_000
WIKI = 'https://wiki.biligame.com/probablystolen/'
WIKI_LICENSE = 'CC BY-NC-SA 4.0 (site notice)'
GUIDES = 'https://probablystolenguide.com/zh-hans/guides/'


@dataclass(frozen=True)
class Page:
    corpus: str
    page: str
    sections: tuple[str, ...]

    @property
    def url(self) -> str:
        return WIKI + quote(self.page) if self.corpus == 'facts' else GUIDES + self.page + '/'


# Reviewed headings only: skip walkthrough spoilers, hidden formulas/answers and unrelated linked articles.
PAGES = tuple(Page('facts', name, sections) for name, sections in (
    ('派系', ('派系', '声望等级', '声望获取', '声望扣除')),
    ('物品', ('概述', '食物与水', '工具', '机器')),
    ('机器', ('概述', '能源', '水商')),
    ('净水器', ('@intro', '使用', '模组', '耗电', '获取途径')),
    ('自动售水机', ('@intro', '使用', '核心与升级', '获取', '标签与错标')),
    ('水质扫描仪', ('@intro', '获取途径')),
    ('水质', ('六档水质', '水质与买卖', '提升水质')),
    ('水资源交易', ('完整操作流程', '获取与解锁', '原水与设备来源', '容器与分装')),
    ('新游戏', ('通用起始物品', '学徒', '水商', '特性', '难度')),
    ('特性', ('选择规则', '互斥关系速查')),
    ('展示柜', ('商品吸引买家', '霓虹灯牌吸引卖家', '时机与限制')),
    ('交易规则', ('报价', '柜台摆放', '成交')),
    ('房租', ('速览', '预期租金', '欠租')),
)) + tuple(Page('guides', name, sections) for name, sections in (
    ('water-purification', ('取得原水，接通店内水龙头', '六档水质速查', '水质检测试纸：先查这一罐的水质',
        '水质扫描仪：再看里面有什么', '滤水器 + 水罐：倒水时过滤', '按批处理铁锈水', '专用净水器',
        '没选水商开局，怎么加卖水生意？', '水商路线还能和哪些生意搭配？')),
    ('beginner-guide', ('开店第一天，先做什么？', '议价：在利润与派系声望之间取舍', '展示柜怎么帮你找买家？',
        '一批货值不值得买？', '库存太乱，怎么整理？', '毕业后选一条经营路线')),
    ('display-case-and-customers', ('开门前，先安排今天的生意', '商品招买家，招牌找卖家',
        '常见卡点怎么排查？', '顾客需求面板：限制条件、种类多样与预算')),
    ('energy-cells-and-charging', ('电池和充电设备从哪里获得？', '机器装了原料，为什么还不工作？',
        '充能器', '过了一夜仍没变化，检查什么？')),
))


class NoRedirect(HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None


def _fetch_once(url: str, expected: str) -> bytes:
    # Reject redirects before fetching their destination (source allowlist and robots policy must still hold).
    req = Request(url, headers={'User-Agent': USER_AGENT, 'Accept': expected})
    with build_opener(NoRedirect()).open(req, timeout=12) as response:
        if response.status != 200 or response.headers.get_content_type() != expected:
            raise ValueError('unexpected_response_type_or_status')
        data = response.read(MAX_BYTES + 1)
        if len(data) > MAX_BYTES:
            raise ValueError('source_page_too_large')
        return data


def fetch(url: str, expected: str) -> bytes:
    try:
        return _fetch_once(url, expected)
    except (RemoteDisconnected, TimeoutError, URLError) as exc:
        if isinstance(exc, HTTPError) and exc.code not in (502, 503, 504):
            raise
        if isinstance(exc, URLError) and not isinstance(exc, HTTPError) and not isinstance(exc.reason, TimeoutError):
            raise
        if isinstance(exc, HTTPError):
            exc.close()
        time.sleep(1.5)
        return _fetch_once(url, expected)


def clean(text: str) -> str:
    return ' '.join(text.split())


def extract(page: Page, raw: bytes, fetched_at: str) -> list[dict]:
    from bs4 import BeautifulSoup

    html = raw.decode('utf-8-sig')
    soup = BeautifulSoup(html, 'html.parser')
    wiki = page.corpus == 'facts'
    content = soup.select_one('#mw-content-text .mw-parser-output' if wiki else 'main article')
    if content is None or soup.title is None:
        raise ValueError('page_content_selector_not_found')
    title = page.page if wiki else clean(content.h1.get_text(' ', strip=True) if content.h1 else soup.title.get_text())
    revision = re.search(r'"wgRevisionId"\s*:\s*([1-9]\d*)', html) if wiki else None
    license_text = WIKI_LICENSE if wiki and any(is_license_url(node['href']) for node in
                                              soup.select('a[href], link[rel=license][href]')) else None
    return chunk_sections(page, content, title, raw, fetched_at, revision.group(1) if revision else None, license_text)


def is_license_url(url: str) -> bool:
    parsed = urlsplit(url)
    return (parsed.scheme in ('http', 'https', '') and parsed.netloc == 'creativecommons.org'
            and bool(re.fullmatch(r'/licenses/by-nc-sa/4\.0(?:/deed\.[A-Za-z0-9-]+)?/?', parsed.path)))


def chunk_sections(page: Page, content, title: str, raw: bytes, fetched_at: str,
                   revision: str | None, license_text: str | None) -> list[dict]:
    wiki = page.corpus == 'facts'
    if wiki and not license_text:
        raise ValueError('expected_bwiki_license_notice_not_found')
    for node in content.select('script,style,noscript,iframe,form,.toc,.mw-editsection,.ps-navbox-auto,.todo-notice,'
                               'nav,footer,.reference,.reflist,.thumb,figcaption,[aria-hidden=true],.mw-cite-backlink'):
        if node.parent is not None:
            node.decompose()
    site = 'biligame' if wiki else 'probablystolenguide'
    page_hash = sha256(raw).hexdigest()
    current = '@intro'
    anchor = ''
    sections: list[tuple[str, str, list[str]]] = [(current, anchor, [])]
    accepted_tags = ('h2', 'h3', 'h4', 'h5', 'p', 'li', 'tr', 'dt', 'dd')
    for node in content.find_all(accepted_tags):
        if node.name.startswith('h'):
            current = clean(node.get_text(' ', strip=True))
            mw = node.select_one('.mw-headline[id]')
            anchor = (mw.get('id') if mw else node.get('id')) or node.parent.get('id') or ''
            sections.append((current, anchor, []))
        elif current in page.sections and node.find_parent(['p', 'li', 'tr', 'dt', 'dd']) is None:
            if wiki and node.name == 'tr':
                cells = [clean(cell.get_text(' ', strip=True)) for cell in node.find_all(['th', 'td'], recursive=False)]
                text = ' | '.join(cells) if any(cells) else ''
            else:
                text = clean(node.get_text(' ', strip=True))
            if text:
                sections[-1][2].append(text)
    chunks = []
    for section, anchor, paragraphs in sections:
        if section not in page.sections or not paragraphs:
            continue
        heading = '概览' if section == '@intro' else section
        body = '\n'.join(paragraphs)
        parts = split_rows(body) if wiki else (body[i:i + 1200].strip() for i in range(0, min(4800, len(body)), 1200))
        for part, text in enumerate(parts):
            if not text:
                continue
            chunk_id = sha256(f'{site}:{page.page}:{heading}:{anchor}:{part}'.encode()).hexdigest()[:24]
            chunks.append({'chunk_id': chunk_id, 'corpus': page.corpus, 'site': site, 'page': page.page,
                'title': title, 'section': heading, 'source_url': page.url + ('#' + quote(unquote(anchor), safe='-_.') if anchor else ''),
                'fetched_at': fetched_at, 'content_hash': sha256(text.encode()).hexdigest(), 'page_hash': page_hash,
                'revision': revision, 'game_version': None, 'license': license_text, 'text': text})
    if not chunks:
        raise ValueError('no_reviewed_sections_found')
    return chunks


def split_rows(body: str):
    start = 0
    while start < len(body):
        end = min(start + 1200, len(body))
        if end < len(body):
            boundary = body.rfind('\n', start, end)
            if boundary > start:
                end = boundary + 1
        yield body[start:end].strip()
        start = end


def archive_raw(path: Path, raw: bytes) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    file = tempfile.NamedTemporaryFile(dir=path.parent, delete=False)
    staging = Path(file.name)
    try:
        with file:
            file.write(raw)
        os.replace(staging, path)
    finally:
        staging.unlink(missing_ok=True)


def ingest(path: Path, pause: float = 0.75, *, bootstrap: bool = False,
           archive: Path | None = None, archive_only: bool = False, guides_only: bool = False) -> dict:
    chunks = []
    results = []
    robots = {}
    blocked_origins = set()
    for page in PAGES:
        if guides_only and page.corpus != 'guides':
            continue
        parsed = urlsplit(page.url)
        origin = parsed.scheme + '://' + parsed.netloc
        try:
            if origin in blocked_origins:
                raise ValueError('skipped_after_origin_access_denial')
            if origin not in robots:
                robots[origin] = None  # No repeated requests for an unavailable robots policy.
                robot = RobotFileParser(origin + '/robots.txt')
                robot.parse(fetch(robot.url, 'text/plain').decode('utf-8').splitlines())
                robots[origin] = robot
            robot = robots[origin]
            if robot is None or not robot.can_fetch(USER_AGENT, page.url):
                raise ValueError('robots_policy_unavailable_or_disallows_page')
            rate = robot.request_rate(USER_AGENT)
            rate_delay = rate.seconds / rate.requests if rate and rate.requests > 0 else 0
            time.sleep(max(pause, robot.crawl_delay(USER_AGENT) or 0, rate_delay))
            raw = fetch(page.url, 'text/html')
            items = extract(page, raw, datetime.now(timezone.utc).isoformat())
            if archive is not None:
                archive_raw(archive / ('bwiki' if page.corpus == 'facts' else 'guides') / (page.page + '.html'), raw)
            chunks.extend(items)
            indexed = {c['section'] for c in items}
            results.append({'url': page.url, 'page': page.page, 'corpus': page.corpus, 'imported': len(items),
                'sections_without_text': sorted(set(page.sections) - indexed - ({'@intro'} if '概览' in indexed else set()))})
        except (OSError, ValueError) as exc:
            if isinstance(exc, HTTPError):
                if exc.code in (401, 403, 429, 567):
                    blocked_origins.add(origin)
                exc.close()
            results.append({'url': page.url, 'page': page.page, 'corpus': page.corpus,
                'error': f'{type(exc).__name__}: {exc}'})
    failed = [row for row in results if 'error' in row]
    report = {'pages': results, 'published': False, 'chunks': len(chunks), 'bootstrap': bootstrap,
              'source_complete': not failed, 'native_fallback_chunks': 0}
    if archive_only:
        report['scope'] = 'guides' if guides_only else 'all'
        report['archived_pages'] = sum('error' not in row for row in results)
        return report
    if failed:
        # Explicit one-time bootstrap, never silently replace an existing snapshot with a partial refresh.
        if not bootstrap or path.exists() or any(r['corpus'] == 'guides' for r in failed):
            return report
        from .seeds import native_chunks
        seeds = native_chunks()
        chunks += seeds
        report.update(chunks=len(chunks), native_fallback_chunks=len(seeds))
    return publish(path, chunks, report)


def publish(path: Path, chunks: list[dict], report: dict) -> dict:
    report['chunks'] = len(chunks)
    report['by_site'] = {site: sum(c['site'] == site for c in chunks) for site in sorted({c['site'] for c in chunks})}
    path.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.NamedTemporaryFile(dir=path.parent, suffix='.sqlite3', delete=False) as handle:
        staging = Path(handle.name)
    try:
        report['snapshot'] = write_database(staging, chunks)
        os.replace(staging, path)
        report['published'] = True
    finally:
        staging.unlink(missing_ok=True)
    return report


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--db', type=Path, default=DEFAULT_DB)
    parser.add_argument('--bootstrap', action='store_true', help='explicit new-file-only partial BWIKI plus native seed if access fails; guides required')
    parser.add_argument('--archive', type=Path, help='retain validated raw public HTML in separate local source folders')
    parser.add_argument('--archive-only', action='store_true', help='archive validated pages without writing the index')
    parser.add_argument('--guides-only', action='store_true', help='only visit the guide site in archive-only mode')
    args = parser.parse_args()
    if args.guides_only and not args.archive_only:
        parser.error('--guides-only requires --archive-only')
    if args.archive_only and (args.archive is None or args.bootstrap):
        parser.error('--archive-only requires --archive and cannot be combined with --bootstrap')
    report = ingest(args.db.resolve(), bootstrap=args.bootstrap, archive=args.archive, archive_only=args.archive_only, guides_only=args.guides_only)
    print(json.dumps(report, ensure_ascii=False, indent=2))
    if not report['published'] and not (args.archive_only and report['source_complete']):
        raise SystemExit(1)


if __name__ == '__main__':
    main()
