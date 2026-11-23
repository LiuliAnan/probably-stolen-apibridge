"""Validate public BWIKI API or approved local exports; offline rebuild never fetches URLs."""
from __future__ import annotations

import argparse
from datetime import datetime, timezone
from functools import cache
import json
from pathlib import Path
import re
import sqlite3
import time
from urllib.error import HTTPError
from urllib.parse import unquote, urlencode
from urllib.robotparser import RobotFileParser

from . import ingest
from .knowledge import DEFAULT_DB, Knowledge, topic_for

ORIGIN = 'https://wiki.biligame.com'
API = ingest.WIKI + 'api.php'


def json_object(raw: bytes) -> dict:
    try:
        obj = json.loads(raw.decode('utf-8-sig'))
    except (ValueError, RecursionError) as exc:
        raise ValueError('invalid_mediawiki_json') from exc
    if not isinstance(obj, dict) or any(key in obj for key in ('error', 'errors')):
        raise ValueError('mediawiki_api_error_or_unexpected_payload')
    return obj


def field(obj: dict, key: str) -> dict:
    value = obj.get(key)
    if not isinstance(value, dict):
        raise ValueError('missing_mediawiki_' + key)
    return value


def site_license(raw: bytes) -> str | None:
    query = field(json_object(raw), 'query')
    general = field(query, 'general')
    if (general.get('server') not in (ORIGIN, '//wiki.biligame.com')
            or general.get('scriptpath') != '/probablystolen'):
        raise ValueError('bwiki_siteinfo_origin_mismatch')
    url = field(query, 'rightsinfo').get('url')
    if url == '':
        return None  # Some wikis publish license notices only in the article footer.
    if not isinstance(url, str) or not ingest.is_license_url(url):
        raise ValueError('expected_bwiki_license_notice_not_found')
    return ingest.WIKI_LICENSE


def unpack_parse(page: ingest.Page, raw: bytes, license_text: str) -> list[dict]:
    from bs4 import BeautifulSoup

    parsed = field(json_object(raw), 'parse')
    if parsed.get('title') != page.page:
        raise ValueError('bwiki_export_page_mismatch')
    revision = parsed.get('revid')
    if type(revision) is not int or revision < 1:
        raise ValueError('bwiki_export_revision_missing')
    text = parsed.get('text')
    if isinstance(text, dict):  # formatversion=1
        text = text.get('*')
    if not isinstance(text, str) or not isinstance(parsed.get('sections'), list):
        raise ValueError('missing_mediawiki_text_or_sections')
    content = BeautifulSoup(text, 'html.parser').select_one('.mw-parser-output')
    if content is None:
        raise ValueError('page_content_selector_not_found')
    return ingest.chunk_sections(page, content, page.page, raw, now(), str(revision), license_text)


def now() -> str:
    return datetime.now(timezone.utc).isoformat()


def read_export(path: Path) -> bytes:
    if not path.is_file():
        raise ValueError('missing_bwiki_export_file: ' + path.name)
    with path.open('rb') as file:
        data = file.read(ingest.MAX_BYTES + 1)
    if len(data) > ingest.MAX_BYTES:
        raise ValueError('source_page_too_large')
    return data


def local_page(page: ingest.Page, directory: Path, license_from_siteinfo) -> list[dict]:
    html_path = directory / (page.page + '.html')
    json_path = directory / (page.page + '.json')
    if html_path.exists() and json_path.exists():
        raise ValueError('ambiguous_bwiki_export_html_and_json')
    if json_path.exists():
        return unpack_parse(page, read_export(json_path), license_from_siteinfo())
    return html_export(page, read_export(html_path))


def html_export(page: ingest.Page, raw: bytes) -> list[dict]:
    from bs4 import BeautifulSoup

    html = raw.decode('utf-8-sig')
    soup = BeautifulSoup(html, 'html.parser')
    link = soup.select_one('link[rel=canonical][href]')
    identity = re.search(r'"wgPageName"\s*:\s*("(?:[^"\\]|\\.)*")', html)
    if ((link is None and identity is None)
            or (link is not None and unquote(link['href']) != unquote(page.url))
            or (identity is not None and json.loads(identity.group(1)) != page.page)):
        raise ValueError('bwiki_export_page_mismatch')
    items = ingest.extract(page, raw, now())
    if not items[0]['revision']:
        raise ValueError('bwiki_export_revision_missing')
    return items


def api_url(**params) -> str:
    return API + '?' + urlencode({**params, 'format': 'json', 'formatversion': 2})


def public_api_page(page: ingest.Page, archive: Path | None = None) -> list[dict]:
    robot = RobotFileParser(ORIGIN + '/robots.txt')
    robot.parse(ingest.fetch(robot.url, 'text/plain').decode('utf-8-sig').splitlines())
    siteinfo = api_url(action='query', meta='siteinfo', siprop='general|rightsinfo')
    parse = api_url(action='parse', page=page.page, prop='text|sections|revid')
    if not all(robot.can_fetch(ingest.USER_AGENT, url) for url in (page.url, siteinfo, parse)):
        raise ValueError('robots_policy_unavailable_or_disallows_page')
    delay = max(0.75, robot.crawl_delay(ingest.USER_AGENT) or 0)
    rate = robot.request_rate(ingest.USER_AGENT)
    if rate and rate.requests > 0:
        delay = max(delay, rate.seconds / rate.requests)
    time.sleep(delay)
    info = ingest.fetch(siteinfo, 'application/json')
    license_text = site_license(info)
    license_html = None
    if license_text is None:
        time.sleep(delay)
        license_html = ingest.fetch(page.url, 'text/html')
        license_text = html_export(page, license_html)[0]['license']
    time.sleep(delay)
    page_raw = ingest.fetch(parse, 'application/json')
    items = unpack_parse(page, page_raw, license_text)
    if archive is not None:
        ingest.archive_raw(archive / 'siteinfo.json', info)
        if license_html is not None:
            ingest.archive_raw(archive / (page.page + '.license.html'), license_html)
        ingest.archive_raw(archive / (page.page + '.json'), page_raw)
    return items


def validate(path: Path, directory: Path | None, probe: str | None, archive: Path | None = None,
             guides_dir: Path | None = None) -> dict:
    if directory is None and not probe:
        raise ValueError('api_requires_single_page_probe')

    @cache
    def declared_license():
        return site_license(read_export(directory / 'siteinfo.json'))

    mode = ('api_probe' if directory is None else 'offline_probe' if probe else 'offline_import')
    report = {'mode': mode, 'pages': [], 'published': False, 'source_complete': False, 'chunks': 0}
    chunks = []
    for page in ingest.PAGES:
        if page.corpus != 'facts' or (probe is not None and page.page != probe):
            continue
        row = {'page': page.page, 'url': page.url, 'topic': topic_for('biligame', page.page)}
        try:
            def license_from_siteinfo():
                return declared_license() or html_export(page, read_export(directory / (page.page + '.license.html')))[0]['license']

            items = (local_page(page, directory, license_from_siteinfo) if directory is not None
                     else public_api_page(page, archive))
            indexed = {item['section'] for item in items}
            expected = {'概览' if section == '@intro' else section for section in page.sections}
            row.update(chunks=len(items), indexed_sections=sorted(indexed), sections_without_text=sorted(expected - indexed),
                       revision=items[0]['revision'], page_hash=items[0]['page_hash'], license=items[0]['license'])
            chunks.extend(items)
        except (OSError, ValueError) as exc:
            if isinstance(exc, HTTPError):
                row['http_status'] = exc.code
                exc.close()
            row['error'] = f'{type(exc).__name__}: {exc}'
        report['pages'].append(row)
    report.update(chunks=len(chunks), bwiki_validated=bool(report['pages']) and all('error' not in row for row in report['pages']))
    if probe or not report['bwiki_validated']:
        return report
    if any(row['sections_without_text'] for row in report['pages']):
        report['error'] = 'incomplete_bwiki_section_coverage'
        return report
    guide_pages = [page for page in ingest.PAGES if page.corpus == 'guides']
    if guides_dir is None:
        try:
            guides = Knowledge(path).rows_for_import('guides', 'probablystolenguide')
            if {row['page'] for row in guides} != {page.page for page in guide_pages}:
                raise ValueError('existing_guide_pages_do_not_match_allowlist')
        except (OSError, ValueError, sqlite3.Error) as exc:
            report['error'] = f'existing_guide_snapshot_required: {exc}'
            return report
    else:
        guides = []
        for page in guide_pages:
            row = {'page': page.page, 'url': page.url, 'topic': topic_for('probablystolenguide', page.page)}
            try:
                items = ingest.extract(page, read_export(guides_dir / (page.page + '.html')), now())
                indexed = {item['section'] for item in items}
                row.update(chunks=len(items), indexed_sections=sorted(indexed),
                           sections_without_text=sorted(set(page.sections) - indexed), page_hash=items[0]['page_hash'])
                guides.extend(items)
            except (OSError, ValueError) as exc:
                row['error'] = f'{type(exc).__name__}: {exc}'
            report['pages'].append(row)
        if any('error' in row or row['sections_without_text'] for row in report['pages']):
            report['error'] = 'invalid_or_incomplete_guide_exports'
            return report
    report.update(source_complete=True, guide_input='database' if guides_dir is None else 'archive', guide_chunks=len(guides))
    return ingest.publish(path, chunks + guides, report)


def main():
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument('--db', type=Path, default=DEFAULT_DB)
    cli.add_argument('--offline', type=Path, help='directory of reviewed BWIKI HTML/MediaWiki JSON files')
    cli.add_argument('--probe', choices=[p.page for p in ingest.PAGES if p.corpus == 'facts'], help='one page, no DB writes')
    cli.add_argument('--guides', type=Path, help='rebuild guide sections from local HTML instead of reusing existing index')
    cli.add_argument('--archive', type=Path, help='keep successful public API probe JSON here for offline reuse')
    args = cli.parse_args()
    if (args.offline is None and not args.probe) or (args.offline is not None and args.archive is not None):
        cli.error('use --probe for an API probe (optional --archive), or --offline (optional --probe)')
    if args.guides is not None and (args.offline is None or args.probe):
        cli.error('--guides requires a full --offline rebuild without --probe')
    report = validate(args.db.resolve(), args.offline, args.probe, args.archive, args.guides)
    print(json.dumps(report, ensure_ascii=False, indent=2))
    if not report['published'] and not (args.probe and report['bwiki_validated']):
        raise SystemExit(1)


if __name__ == '__main__':
    main()
