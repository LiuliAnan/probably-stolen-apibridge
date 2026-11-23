"""Build a separate candidate SQLite from a supplied offline mirror, without networking."""
from __future__ import annotations

import argparse
from hashlib import sha256
import json
import os
from pathlib import Path
import re
from tempfile import TemporaryDirectory
from urllib.parse import urlsplit

from .knowledge import DEFAULT_DB, Knowledge, write_database

SELECTED = {
    'wiki/apprentice': ('起始食品：先用现成库存开张', '牙膏与厕纸：日用品库存', '第一轮买卖怎么做？'),
    'wiki/wild-starter-kits': ('水资源交易', '领到净水套装后，第一批水从哪里来？'),
    'guides/customer-requests': ('先读面板，再摆货', '预算与拒收排查'),
    'guides/ending-and-buyout': ('按下一次收租安排现金',),
    'guides/theft-insurance-and-alarms': ('确认睡觉前，先安排当夜保险',),
    'guides/water-purification': ('海德拉科技微型净水器', '水质检测试纸：先查这一罐的水质'),
}
# Keep these exact source locators stable for the mixed route card.
IMAGE = re.compile(r'!\[[^\]\n]*\]\([^\n)]*\)')
LINK = re.compile(r'\[([^\]\n]*)\]\([^\n)]*\)')


def sections(md):
    body = re.sub(r'\A---\s*\n.*?\n---\s*\n', '', md.replace('\r\n','\n'), count=1, flags=re.S)
    lines = body.splitlines(); heads = []
    for i, line in enumerate(lines):
        header = re.match(r'^#{1,6}\s+(.+?)\s*$',line)
        under = i+1 < len(lines) and line.strip() and re.fullmatch(r'[-=]{3,}', lines[i+1].strip())
        if header or under:
            name = (header[1] if header else line).strip()
            heads.append((i, i+1 if header else i+2, name))
    for index, (_, start,title) in enumerate(heads):
        end = heads[index+1][0] if index+1 < len(heads) else len(lines)
        text = LINK.sub(r'\1',IMAGE.sub('', '\n'.join(lines[start:end])))
        text = re.sub(r'\n{3,}','\n\n',text).strip()
        yield title,text


def build(root, base, output):
    root, base, output = (Path(x).resolve() for x in (root,base,output))
    if output.exists() or output == base or output.is_relative_to(root):
        raise ValueError('use_a_new_candidate_path_outside_mirror')
    manifest = json.loads((root/'manifest.json').read_text(encoding='utf-8-sig'))
    catalog = []; chunks=[]; seen = set(); selection = set()
    stamp = manifest['generatedAt']
    for row in manifest['pages']:
        slug = row['slug']; rel = row['markdown']; path=(root/rel).resolve(); url=urlsplit(row['url'])
        if (slug in seen or not path.is_relative_to(root/'markdown') or path.suffix != '.md' or
            url.scheme != 'https' or url.netloc != 'probablystolenguide.com' or url.query or url.fragment
            or not slug.startswith('zh-hans/') or url.path.strip('/') != slug.removesuffix('/index')):
            raise ValueError('invalid_mirror_manifest_row')
        seen.add(slug)
        raw=path.read_bytes()
        if len(raw) != row['markdownBytes'] or not 0 < len(raw) <= 500000:
            raise ValueError(f'mirror_file_size_changed:{slug}')
        ph = sha256(raw).hexdigest()
        catalog.append({'slug':slug,'title':row['title'],'section':row['section'],'file':rel,'page_hash':ph, 'source_url':row['url']})
        key=slug.removeprefix('zh-hans/')
        if key not in SELECTED:
            continue
        for heading,text in sections(raw.decode('utf-8-sig')):
            if heading not in SELECTED[key] or not text:
                continue
            locator = (key, heading)
            if locator in selection:
                raise ValueError(f'duplicate_mirror_section:{slug}:{heading}')
            selection.add(locator)
            text = text[:6000]
            page=key.rsplit('/',1)[-1]; content=sha256(text.encode()).hexdigest()
            identity=sha256(f'offline_mirror:{slug}:{heading}:{content}'.encode()).hexdigest()[:24]
            chunks.append(dict(chunk_id=identity,corpus='guides',site='probablystolenguide',page=page,title=row['title'],
                               section=heading,source_url=row['url'],fetched_at=stamp,page_hash=ph,content_hash=content,
                               revision=row.get('modified') or None,game_version=None,license=None,text=text))
    expected = {(key, heading) for key, headings in SELECTED.items() for heading in headings}
    if expected != selection or len(catalog) != manifest['counts']['pages']:
        raise ValueError(f'incomplete_mirror_selection:{sorted(expected-selection)}')
    old=Knowledge(base)
    original=[r for corpus,site in (('facts','biligame'),('facts','native_manual'),('guides','probablystolenguide'))
              for r in old.rows_for_import(corpus,site)]
    keys={(r['site'],r['page'],r['section']) for r in chunks}
    chunks=[r for r in original if (r['site'],r['page'],r['section']) not in keys]+chunks
    output.parent.mkdir(parents=True,exist_ok=True)
    catalog_path=output.with_suffix('.catalog.json')
    if catalog_path.exists():
        raise FileExistsError(catalog_path)
    with TemporaryDirectory(dir=output.parent) as td:
        candidate=Path(td)/'candidate.sqlite3'; index=Path(td)/'catalog.json'
        snap=write_database(candidate,chunks)
        info=Knowledge(candidate).info()
        index.write_text(json.dumps({'snapshot':snap,'mirror_generated_at':stamp,'pages':catalog},ensure_ascii=False,indent=2),encoding='utf-8')
        # Never replace the configured database or an existing caller artifact.
        os.link(candidate,output)
        os.link(index,catalog_path)
    return {**info,'mirror_pages':len(catalog),'reviewed_pages':len(SELECTED),'reviewed_sections':len(selection),'candidate':str(output),'catalog':str(catalog_path)}


def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('--mirror',type=Path,required=True)
    p.add_argument('--base',type=Path,default=DEFAULT_DB)
    p.add_argument('--output',type=Path,required=True)
    a=p.parse_args(); print(json.dumps(build(a.mirror,a.base,a.output),ensure_ascii=False,indent=2))


if __name__=='__main__':
    main()
