"""Promote independently reviewed static locations. Trusted controller, no system actions."""
import re
from pathlib import Path, PurePosixPath

from . import lumen_merge
from .study_material import require, sha
from .study_research import encode, load, replay, text
from .study_votes import votes


def relative(value, endings):
    require(text(value, 220) and value.lower().endswith(endings))
    parts = value.split('/')
    require(len(parts) >= 2)
    for part in parts:
        require(re.fullmatch('[a-zA-Z0-9_. -]+', part) and part.strip(' .') == part)
        require(not re.fullmatch(r'CON|AUX|PRN|NUL|(?:COM|LPT)[0-9]', part.split('.')[0].rstrip().upper()))


def stamp(digest):
    require(type(digest) is str and re.fullmatch('[a-f0-9]{64}', digest))


def fact_key(fact):
    plain = dict(fact)
    pin = plain.pop('Pin', None)
    if 'Pin' in fact:
        require(type(pin) is dict and set(pin) == {'Entry', 'Image', 'Resource', 'ResourceHash'})
        require(plain.get('Topic') == 'Settings' and plain.get('Source') == 'Layout' and plain.get('SourceReference'))
        version = plain.get('Version')
        require(type(version) is str and re.fullmatch(r'[0-9]{1,5}(?:\.[0-9]{1,5}){3}', version))
        require(0 < max(map(int, version.split('.'))) <= 65535)
        relative(pin['Entry'], '.exe')
        stamp(pin['Image'])
        if pin['Resource'] is None:
            require(pin['ResourceHash'] is None)
        else:
            relative(pin['Resource'], ('.ja', '.jar', '.zip'))
            require(pin['Resource'].startswith(pin['Entry'].split('/')[0] + '/'))
            stamp(pin['ResourceHash'])
    return lumen_merge._key(plain)


def prepare(data, raw, anchor, name, entry, receipts, titles):
    """Called after checking out-of-band reviewer identities, tasks and binary ownership."""
    require(text(name, 80))
    relative(entry, '.exe')
    p = replay(data, raw, anchor)
    original = load(raw)
    excluded = {r['pid'] for group in original['trace'] for r in group}
    candidates = [a['index'] for a in p['answers'] if a['state'] == 'candidate']
    indices = list(dict.fromkeys(candidates))
    approved = votes(anchor, indices, receipts, excluded)
    require(approved and type(titles) is dict and all(type(i) is int for i in titles) and set(titles) == set(approved))
    records = []
    for i in approved:
        require(text(titles[i], 64))
        row = p['rows'][i]
        answers = [a for a in p['answers'] if a['index'] == i]
        require(len({a['location'] for a in answers}) == 1)
        where = answers[0]['location']
        resource = resource_hash = None
        if row['kind'] == 'fluent':
            file, sep, _ = row['source'].partition('!')
            require(sep and file and not file.startswith('/'))
            resource = str(PurePosixPath(entry).parent / file)
            resource_hash = row['digest']
            ref = PurePosixPath(row['page']).name + ' · ' + row['key']
        else:
            require(row['kind'] == 'dialog')
            ref = row['source'] + ' · ' + row['page'] + ' · ' + row['label']
        fact = dict(Name=name, Version=p['version'], Topic='Settings', Source='Layout',
                    Finding=f'{titles[i]}：{where}', Limit='当前是否显示、能否使用、实际取值与效果。路径按该版资源译述。',
                    SourceReference=ref,
                    Pin=dict(Entry=entry, Image=p['image'], Resource=resource, ResourceHash=resource_hash))
        fact_key(fact)
        records.append(dict(index=i, evidence=row, fact=fact))
    return dict(schema=1, bundle=anchor, reviews=[sha(r[2]) for r in receipts],
                action_authorized=False, records=records)


def approval_digest(prepared, base_sha):
    stamp(base_sha)
    return sha(encode(dict(prepared=prepared, base=base_sha)))


def publish(prepared, approval, base: bytes, base_sha: str, out: Path):
    """Controller re-prepares from the original inputs before comparing approval."""
    require(approval_digest(prepared, base_sha) == approval and sha(base) == base_sha)
    require(type(prepared) is list and prepared)
    facts = load(base)
    require(type(facts) is list)
    for pack in prepared:
        require(set(pack) == {'schema', 'action_authorized', 'records', 'bundle', 'reviews'} and
                type(pack['schema']) is int and pack['schema'] == 1 and pack['action_authorized'] is False and pack['records'])
        stamp(pack['bundle'])
        require(type(pack['reviews']) is list and len(pack['reviews']) == 2 and pack['reviews'][0] != pack['reviews'][1])
        for digest in pack['reviews']:
            stamp(digest)
        for record in pack['records']:
            require(set(record) == {'index', 'evidence', 'fact'} and type(record['index']) is int and
                    record['index'] >= 0 and record['evidence'] and 'Pin' in record['fact'])
            facts.append(record['fact'])
    unique, groups, references = {}, {}, {}
    for fact in facts:
        key = fact_key(fact)
        require(unique.setdefault(key, fact) == fact)
        name, version, topic, *_ = key
        pin = fact.get('Pin')
        require(groups.setdefault((name, version, topic), pin) == pin)
        if pin:
            ref = (pin['Image'], version, fact['SourceReference'])
            require(references.setdefault(ref, fact) == fact)
    raw = encode(list(unique.values()))
    require(len(unique) <= 256 and len(raw) <= 262144)
    with out.open('xb') as f:
        f.write(raw)
    require(out.read_bytes() == raw)
    return sha(raw)
