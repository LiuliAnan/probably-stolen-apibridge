"""No network: use synthetic MediaWiki HTML/JSON and a temporary database."""
from hashlib import sha256
from importlib.util import find_spec
from io import BytesIO
import json
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch
from urllib.error import HTTPError

from agent import bwiki, ingest
from agent.knowledge import Knowledge

FACT = ingest.Page('facts', '派系', ('声望等级',))
GUIDE = ingest.Page('guides', 'beginner-guide', ('入门',))
LICENSE = 'https://creativecommons.org/licenses/by-nc-sa/4.0/deed.zh-hans'


def encode(obj):
    return json.dumps(obj, ensure_ascii=False).encode()


def content(body=None):
    if body is None:
        body = '<h2 id="等级">声望等级</h2><table><tr><th>级别</th><th>声望</th></tr>' \
               '<tr><td>友好</td><td>示例</td></tr></table><h2>其他</h2><p>不应索引</p>'
    return '<div class="mw-parser-output">' + body + '</div>'


def html(body=None, rev=12, canonical=FACT.url):
    return (f'<title>派系</title><link rel="canonical" href="{canonical}">'
            f'<script>{{"wgPageName":"派系","wgRevisionId":{rev}}}</script>'
            f'<a href="{LICENSE}">license</a><div id="mw-content-text">{content(body)}</div>').encode()


def siteinfo(license_url=LICENSE, origin=bwiki.ORIGIN):
    return encode({'query': {'general': {'server': origin, 'scriptpath': '/probablystolen'},
                             'rightsinfo': {'url': license_url}}})


def payload(**overrides):
    return encode({'parse': {'text': content(), 'sections': [{'anchor': '等级'}], 'revid': 12,
                             'title': FACT.page, **overrides}})


@unittest.skipUnless(find_spec('bs4'), 'optional Agent dependency')
class BwikiImportTests(unittest.TestCase):
    def setUp(self):
        temp = TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.directory = Path(temp.name)
        self.db = self.directory / 'index.sqlite3'
        self.guides = self.directory / 'guides'
        self.guides.mkdir()
        (self.guides / 'beginner-guide.html').write_text('<title>攻略</title><main><article>'
            '<h2>入门</h2><p>示例攻略</p></article></main>', encoding='utf-8')
        pages = patch.object(ingest, 'PAGES', (FACT, GUIDE))
        pages.start()
        self.addCleanup(pages.stop)

    def test_offline_rebuild_preserves_table_revision_and_topics(self):
        (self.directory / '派系.html').write_bytes(html())
        with patch.object(ingest, 'fetch', side_effect=AssertionError('offline must never call network')):
            checked = bwiki.validate(self.db, self.directory, None, guides_dir=self.guides)
        self.assertTrue(checked['source_complete'])
        self.assertTrue(checked['published'])
        kb = Knowledge(self.db)
        self.assertEqual(kb.info()['source_counts'], {'biligame': 1, 'probablystolenguide': 1})
        self.assertEqual(set(kb.catalog()['topics']), {'core:factions', 'core:start'})
        hit = kb.search('声望', 'facts')[0]
        self.assertEqual(hit['topic'], 'core:factions')
        row = kb.get(hit['chunk_id'])
        self.assertIn('友好 | 示例', row['text'])
        self.assertNotIn('不应索引', row['text'])
        self.assertEqual(row['revision'], '12')
        self.assertTrue(row['source_url'].endswith('#%E7%AD%89%E7%BA%A7'))
        self.assertEqual(row['page_hash'], sha256(html()).hexdigest())

    def test_incomplete_section_does_not_replace(self):
        def rebuild():
            return bwiki.validate(self.db, self.directory, None, guides_dir=self.guides)

        path = self.directory / '派系.html'
        path.write_bytes(html())
        self.assertTrue(rebuild()['published'])
        before = self.db.read_bytes()
        with patch.object(ingest, 'PAGES', (ingest.Page('facts', FACT.page, ('声望等级', '遗漏章节')), GUIDE)):
            self.assertEqual(rebuild()['error'], 'incomplete_bwiki_section_coverage')
        self.assertEqual(self.db.read_bytes(), before)
        (self.guides / 'beginner-guide.html').unlink()
        self.assertEqual(rebuild()['error'], 'invalid_or_incomplete_guide_exports')
        self.assertEqual(self.db.read_bytes(), before)
        self.assertTrue(bwiki.validate(self.db, self.directory, None)['published'])

    def test_local_json_requires_license_and_rejects_wrong_title(self):
        data = self.directory / '派系.json'
        info = self.directory / 'siteinfo.json'
        data.write_bytes(payload(title='物品'))
        info.write_bytes(siteinfo())
        result = bwiki.validate(self.db, self.directory, FACT.page)
        self.assertIn('bwiki_export_page_mismatch', result['pages'][0]['error'])
        data.write_bytes(payload())
        info.write_bytes(siteinfo(origin='https://other.example'))
        self.assertFalse(bwiki.validate(self.db, self.directory, FACT.page)['bwiki_validated'])
        info.write_bytes(siteinfo(license_url=''))
        self.assertFalse(bwiki.validate(self.db, self.directory, FACT.page)['bwiki_validated'])
        (self.directory / '派系.license.html').write_bytes(html())
        self.assertTrue(bwiki.validate(self.db, self.directory, FACT.page)['bwiki_validated'])
        self.assertFalse(self.db.exists())

    def test_api_checks_policy_before_any_content_request(self):
        for denied in (HTTPError(bwiki.ORIGIN, 567, 'stop', None, BytesIO()),
                       b'User-agent: *\nDisallow: /probablystolen/api.php'):
            with patch.object(ingest, 'fetch', side_effect=[denied]) as fetch:
                result = bwiki.validate(self.db, None, FACT.page, self.directory)
            self.assertFalse(result['bwiki_validated'])
            fetch.assert_called_once_with(bwiki.ORIGIN + '/robots.txt', 'text/plain')
            self.assertFalse((self.directory / '派系.json').exists())

    def test_api_probe_archives_replayable_valid_payload_without_publishing(self):
        responses = [b'User-agent: *\nAllow: /', siteinfo(license_url=''), html(), payload()]
        with patch.object(ingest, 'fetch', side_effect=responses) as fetch, patch.object(bwiki.time, 'sleep'):
            checked = bwiki.validate(self.db, None, FACT.page, self.directory)
        self.assertEqual(fetch.call_count, 4)
        self.assertIn('prop=text%7Csections%7Crevid', fetch.call_args.args[0])
        replay = bwiki.validate(self.db, self.directory, FACT.page)
        self.assertTrue(checked['bwiki_validated'] and replay['bwiki_validated'])
        self.assertEqual(checked['pages'], replay['pages'])
        self.assertFalse(self.db.exists())

    def test_long_section_preserves_tail_table_row(self):
        rows = ''.join(f'<tr><td>{i:03}</td><td>{"x" * 30}</td></tr>' for i in range(200))
        page = html('<h2>声望等级</h2><table>' + rows + '<tr><td>末行</td><td>保留</td></tr></table>')
        chunks = bwiki.html_export(FACT, page)
        self.assertTrue(all(len(row['text']) <= 1200 for row in chunks))
        self.assertIn('末行 | 保留', chunks[-1]['text'])

    def test_revision_alone_affects_index_version(self):
        file = self.directory / '派系.html'
        file.write_bytes(html())
        first = bwiki.validate(self.db, self.directory, None, guides_dir=self.guides)
        file.write_bytes(html(rev=13))
        second = bwiki.validate(self.db, self.directory, None, guides_dir=self.guides)
        self.assertNotEqual(first['snapshot'], second['snapshot'])


if __name__ == '__main__':
    unittest.main()
