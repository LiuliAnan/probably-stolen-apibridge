"""Bounded, local retrieval; SQLite is opened read-only by the running agent."""
from __future__ import annotations

from contextlib import closing
from hashlib import sha256
import json
from pathlib import Path
import re
import sqlite3
import unicodedata

ROOT = Path(__file__).resolve().parent.parent
DEFAULT_DB = ROOT / '.local' / 'agent' / 'knowledge.sqlite3'
CORPORA = ('facts', 'guides')
SCHEMA = 1

ALIASES = (
    ('净水', '净化', '濾水', '淨水', '水质'), ('售水', '卖水', '售水机', '自动售水机'),
    ('原水', '水龙头', '接水', '自来水', '铁锈水'), ('电池', '能量电池', '供电', '电源'),
    ('展示柜', '上架', '展示櫃', '招牌', '揽客'), ('派系', '阵营', '声望'),
    ('开局', '新游戏', '专精', '水商', '学徒'), ('筹资', '赚钱', '卖货', '售卖', '资金'),
    ('报价', '议价', '还价', '成交', '普通交易'), ('滤水器', '滤芯', '水罐', '过滤'),
    ('特性', '天赋', '初始特性'), ('模块', '模组', '改装'), ('房租', '租金', '欠租'),
    ('扫描仪', '检测', '试纸', '测试纸'), ('储物', '库存', '仓库', '储藏'),
)


TOPICS = {
    'core:start': ('新游戏', '特性', 'beginner-guide', 'apprentice'),
    'core:factions': ('派系', '人脉'),
    'core:inventory': ('物品', '库存'),
    'core:machines': ('机器', '能量电池', 'energy-cells-and-charging'),
    'economy:water': ('净水器', '自动售水机', '水质扫描仪', '水质', '水路', '水资源交易', 'water-purification', 'wild-starter-kits'),
    'economy:trade': ('展示柜', '交易规则', 'display-case-and-customers', 'customer-requests'),
    'economy:rent': ('房租', 'ending-and-buyout', 'theft-insurance-and-alarms'),
}
PAGE_TOPICS = {page: topic for topic, pages in TOPICS.items() for page in pages}


def topic_for(site: str, page: str) -> str:
    if site not in ('biligame', 'probablystolenguide', 'native_manual'):
        return 'unclassified'
    return PAGE_TOPICS.get(page, 'unclassified')


def norm(value: str) -> str:
    return ' '.join(unicodedata.normalize('NFKC', value).casefold().split())


class Knowledge:
    def __init__(self, path: Path = DEFAULT_DB):
        self.path = Path(path).resolve()
        self._snapshot = None

    def _connect(self):
        conn = sqlite3.connect(self.path.as_uri() + '?mode=ro', uri=True, timeout=3)
        conn.row_factory = sqlite3.Row
        try:
            conn.execute('BEGIN')
            if conn.execute('PRAGMA user_version').fetchone()[0] != SCHEMA:
                raise ValueError('unsupported_knowledge_schema')
            snapshot = conn.execute("SELECT value FROM metadata WHERE key = 'snapshot'").fetchone()
            if not snapshot:
                raise ValueError('missing_knowledge_snapshot')
            if self._snapshot is None:
                self._snapshot = snapshot[0]
            elif self._snapshot != snapshot[0]:
                raise ValueError('knowledge_snapshot_replaced_restart_mcp')
        except (ValueError, sqlite3.Error):
            conn.close()
            raise
        return conn

    def info(self) -> dict:
        with closing(self._connect()) as conn:
            return {**dict(conn.execute('SELECT key, value FROM metadata')),
                    'source_counts': dict(conn.execute('SELECT site, COUNT(*) FROM chunks GROUP BY site')),
                    'source_pages': dict(conn.execute('SELECT site, COUNT(DISTINCT page) FROM chunks GROUP BY site'))}

    def rows_for_import(self, corpus: str, site: str) -> list[dict]:
        with closing(self._connect()) as conn:
            rows = [dict(row) for row in conn.execute('SELECT * FROM chunks WHERE corpus = ? AND site = ?', (corpus, site))]
        for row in rows:
            row.pop('searchable')
        return rows

    def catalog(self) -> dict:
        with closing(self._connect()) as conn:
            snapshot = self._snapshot
            groups = {}
            for row in conn.execute('SELECT corpus, site, page, section, revision, source_url, '
                                   'COUNT(*) AS chunks FROM chunks GROUP BY corpus, site, page, section, revision, source_url '
                                   'ORDER BY corpus, site, page, section, revision, source_url'):
                groups.setdefault(topic_for(row['site'], row['page']), []).append(dict(row))
            return {'snapshot': snapshot, 'topics': dict(sorted(groups.items()))}

    def get(self, chunk_id: str) -> dict | None:
        if not re.fullmatch(r'[0-9a-f]{24}', chunk_id):
            raise ValueError('invalid_chunk_id')
        with closing(self._connect()) as conn:
            result = conn.execute('SELECT * FROM chunks WHERE chunk_id = ?', (chunk_id,)).fetchone()
        return {**dict(result), 'topic': topic_for(result['site'], result['page'])} if result is not None else None

    def search(self, query: str, corpus: str, limit: int = 5) -> list[dict]:
        if corpus not in CORPORA or not 1 <= limit <= 10 or not 1 <= len(query.strip()) <= 160:
            raise ValueError('invalid_search_parameters')
        query = norm(query)
        exact = dict.fromkeys(re.findall(r'[a-z0-9]+|[\u3400-\u9fff]+', query))
        all_aliases = sorted({a for group in ALIASES for a in group}, key=lambda a: (-len(a), a))
        found = [a for a in all_aliases if a in query]
        weights = {t: 2 for t in exact if len(t) >= 2}
        for a in found:
            weights[a] = max(weights.get(a, 0), 3)
        for group in ALIASES:
            if set(group) & set(found):
                for term in group:
                    weights.setdefault(term, 1)
        weighted = sorted(weights, key=lambda t: (-weights[t], -len(t), t))[:28]
        if not weighted:
            return []
        long = [t for t in weighted if len(t) >= 3]
        short = [t for t in weighted if len(t) < 3]
        with closing(self._connect()) as conn:
            ids = set()
            if long:
                fts = ' OR '.join('"' + t.replace('"', '""') + '"' for t in long)
                ids.update(row[0] for row in conn.execute(
                    'SELECT c.chunk_id FROM chunks_fts JOIN chunks c ON c.rowid=chunks_fts.rowid '
                    'WHERE chunks_fts MATCH ? AND c.corpus = ? ORDER BY rank LIMIT 100', (fts, corpus)))
            if short:
                # FTS5 trigram cannot MATCH two Han characters; bounded literal fallback.
                clause = ' OR '.join('instr(searchable, ?) > 0' for _ in short)
                ids.update(row[0] for row in conn.execute(
                    'SELECT chunk_id FROM chunks WHERE corpus = ? AND (' + clause + ') ORDER BY chunk_id LIMIT 300',
                    (corpus, *short)))
            if not ids:
                return []
            rows = [dict(r) for r in conn.execute(
                'SELECT * FROM chunks WHERE chunk_id IN (' + ','.join('?' for _ in ids) + ')', tuple(sorted(ids)))]
        for row in rows:
            header = norm(row['section']); title = norm(row['title']); body = norm(row['text'])
            row['score'] = sum(weights[t] * (9 * (t in header) + 5 * (t in title) + 2 * (t in body)) for t in weighted)
            if query in header or query == title:
                row['score'] += 25
            if norm(row['section']) in exact:
                row['score'] += 22
            row['topic'] = topic_for(row['site'], row['page'])
            row['excerpt'] = row.pop('text')[:260]
            row.pop('searchable')
        return sorted(rows, key=lambda r: (-r['score'], r['chunk_id']))[:limit]


def write_database(path: Path, chunks: list[dict]) -> str:
    if not chunks or set(c['corpus'] for c in chunks) != set(CORPORA):
        raise ValueError('both_corpora_required')
    identities = sorted((c['chunk_id'], c['content_hash'], c['page_hash'], c['revision'] or '',
                         c['source_url'], c['license'] or '') for c in chunks)
    snapshot = sha256(json.dumps(identities, ensure_ascii=False, separators=(',', ':')).encode()).hexdigest()
    with closing(sqlite3.connect(path)) as conn, conn:
        conn.executescript('''
            CREATE TABLE metadata (key TEXT PRIMARY KEY, value TEXT NOT NULL);
            CREATE TABLE chunks (chunk_id TEXT NOT NULL UNIQUE, corpus TEXT NOT NULL, site TEXT NOT NULL,
              page TEXT NOT NULL, title TEXT NOT NULL, section TEXT NOT NULL, source_url TEXT NOT NULL,
              fetched_at TEXT NOT NULL, content_hash TEXT NOT NULL, page_hash TEXT NOT NULL,
              revision TEXT, game_version TEXT, license TEXT, text TEXT NOT NULL, searchable TEXT NOT NULL);
            CREATE INDEX corpus_index ON chunks(corpus);
            CREATE VIRTUAL TABLE chunks_fts USING fts5(searchable, content='chunks', content_rowid='rowid', tokenize='trigram');
        ''')
        conn.executemany('''INSERT INTO chunks VALUES (:chunk_id,:corpus,:site,:page,:title,:section,:source_url,
            :fetched_at,:content_hash,:page_hash,:revision,:game_version,:license,:text,:searchable)''',
            ({**c, 'searchable': norm(c['title'] + ' ' + c['section'] + ' ' + c['text'])} for c in chunks))
        conn.execute("INSERT INTO chunks_fts(chunks_fts) VALUES ('rebuild')")
        conn.executemany('INSERT INTO metadata VALUES (?, ?)', [('snapshot', snapshot), ('chunks', str(len(chunks)))])
        conn.execute(f'PRAGMA user_version = {SCHEMA}')
    return snapshot
