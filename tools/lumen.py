"""Offline research ledger. No capture, network, model or desktop authority."""
import hashlib
import json
import os
from pathlib import Path
import re
import secrets
import time

TOOLS = set('app.identify app.launch process.snapshot process.compare process.relationship window.list window.inspect ui.find ui.children ui.capture ui.hover ui.invoke tray.find tray.menu setting.read app.request_exit residual.inspect knowledge.propose research.stop catalog.check'.split())
SOURCES = {'real_experiment', 'retrospective', 'synthetic', 'counterfactual'}
RESULTS = {'verified', 'declined', 'failed', 'unknown', 'timeout', 'observed', 'pending'}
SCOPES = {'read', 'navigate', 'native', 'confirmed', 'none'}


def digest(data):
    return hashlib.sha256(data).hexdigest()


def token(value):
    if not isinstance(value, str) or not re.fullmatch('[a-z][a-z0-9_.-]{0,55}', value):
        raise ValueError('use public semantic labels, not raw text')
    return value


def pack(row):
    return json.dumps(row, sort_keys=True, ensure_ascii=True, separators=(',', ':')).encode()


def validate(row):
    if set(row) != set('schema episode group version source evidence step recorded_ns tool target observed options basis scope result next count asset previous'.split()):
        raise ValueError('fields')
    if row['schema'] != 'lumen-event-1' or row['source'] not in SOURCES or row['scope'] not in SCOPES or row['result'] not in RESULTS:
        raise ValueError('protocol')
    for k in ('episode', 'group', 'evidence', 'target', 'observed', 'basis'):
        token(row[k])
    if not re.fullmatch(r'[0-9]+(?:\.[0-9]+){0,5}|unknown', row['version']):
        raise ValueError('version')
    # Descriptive only. Even a historical 'confirmed' label is not a reusable grant.
    allowed = {'native': {'app.request_exit'}, 'navigate': {'app.launch', 'ui.hover', 'ui.invoke', 'tray.menu'},
               'confirmed': {'residual.inspect'}, 'read': TOOLS - {'app.launch', 'ui.invoke', 'app.request_exit'}, 'none': TOOLS}
    if row['tool'] not in allowed[row['scope']] or (row['asset'] and row['tool'] != 'ui.capture'):
        raise ValueError('scope')
    if not isinstance(row['options'], list) or not set(row['options']) <= TOOLS or row['tool'] not in row['options'] or row['next'] not in TOOLS:
        raise ValueError('tool')
    for k in ['asset', 'previous']:
        if row[k] is not None and not re.fullmatch('[a-f0-9]{64}', row[k]):
            raise ValueError('unrecognized hash')
    for k in ['step', 'recorded_ns', 'count']:
        if k == 'count' and row[k] is None:
            continue
        if type(row[k]) is not int or not 0 <= row[k] <= (512 if k == 'count' else 2**63 - 1):
            raise ValueError('range')


def read(file):
    rows, previous = [], None
    with file.open('rb') as stream:
        for number, line in enumerate(stream, 1):
            row = json.loads(line)
            validate(row)
            if line != pack(row) + b'\n' or previous != row['previous'] or row['step'] != number:
                raise ValueError('sequence')
            if rows and any(rows[0][k] != row[k] for k in ('episode', 'source', 'version', 'group')):
                raise ValueError('episode identity')
            rows.append(row)
            previous = digest(line)
    if not rows:
        raise ValueError('empty')
    return rows


class Episode:
    def __init__(self, root, episode, group, version, source):
        self.file = Path(root) / 'episodes' / (token(episode) + '.jsonl')
        self.file.parent.mkdir(parents=True, exist_ok=True)
        self.meta = dict(schema='lumen-event-1', episode=episode, group=token(group), version=version, source=source)

    def add(self, tool, target, observed, basis, result, next_tool, evidence, scope='read', count=None, asset=None, options=None):
        lock = self.file.with_suffix('.lock')
        lock.touch(exist_ok=False)
        try:
            rows = read(self.file) if self.file.exists() else []
            if rows and any(rows[0][k] != v for k, v in self.meta.items()):
                raise ValueError('different episode')
            row = dict(self.meta, step=len(rows)+1, recorded_ns=time.time_ns(), tool=tool, target=target,
                       observed=observed, basis=basis, result=result, next=next_tool, evidence=evidence,
                       options=[tool] if options is None else options, scope=scope, count=count, asset=asset,
                       previous=digest(pack(rows[-1])+b'\n') if rows else None)
            validate(row)
            with self.file.open('ab') as stream:
                stream.write(pack(row)+b'\n')
                stream.flush()
                os.fsync(stream.fileno())
        finally:
            lock.unlink()


def course_episode(root, episode, group, version, course, anchor):
    """Trusted offline import. Anchor is an independently frozen digest of the complete export."""
    import tempfile
    if (digest(pack(course)) != anchor or course['schema'] != 'research-candidate-1' or
            course['action_authorized'] is not False or course['review_required'] is not True or
            course['graph']['authority'] != 'observation-only'):
        raise ValueError('unreviewed')
    result, steps = course['decision'], course['steps']
    if (result['state'] != 'candidate' or result['action_authorized'] is not False or
            not 2 <= len(steps) <= 126 or len(result['steps']) != len(steps) + 2 or
            result['digest'] != steps[-1]['digest'] or len({s['digest'] for s in steps}) != len(steps) or
            any(s['event'] != 'sample' or s['count'] != 0 for s in steps[-2:])):
        raise ValueError('sequence')
    dest = Episode(root, episode, group, version, 'retrospective').file
    with tempfile.TemporaryDirectory(dir=dest.parent) as tmp:
        draft = Episode(tmp, episode, group, version, 'retrospective')
        for index, step in enumerate(steps, 2):
            prior, current = result['steps'][index-1:index+1]
            if (step['tool'] != prior['tool'] or any(step[k] != current[k] for k in ('state', 'reason', 'count')) or
                    not re.fullmatch('[0-9a-f]{64}', step['digest'])):
                raise ValueError('step')
            draft.add(step['tool'], step['event'], step['state'], step['reason'], 'observed', current['tool'],
                      'ref-' + step['digest'][:48], scope='none', count=step['count'])
        read(draft.file)
        os.link(draft.file, dest)  # Same volume, publish without replacing a previous episode.
    return dict(anchor=anchor, episode_digest=digest(dest.read_bytes()), steps=len(steps),
                training='hold', review_required=True, action_authorized=False)


def store_image(root, image, subject, masks, *, reviewed, contains_private, source, rights, origin):
    """Caller supplies only an inspected crop in memory. Never store an unredacted original."""
    from PIL import Image, ImageDraw
    masks = tuple(tuple(box) for box in masks)
    if any(len(box) != 4 or any(type(value) is not int for value in box) for box in masks):
        raise ValueError('mask coordinates')
    if reviewed is not True or type(contains_private) is not bool or (contains_private and not masks):
        raise ValueError('review and solid masks required')
    if source not in ('host', 'web', 'synthetic') or rights not in ('reference', 'cleared'):
        raise ValueError('provenance')
    token(subject)
    token(origin)
    if image.width * image.height > 16000000:
        raise ValueError('size')
    clean = Image.new('RGB', image.size)
    clean.paste(image.convert('RGB'))
    for x, y, r, d in masks:
        if not 0 <= x < r <= image.width or not 0 <= y < d <= image.height:
            raise ValueError('invalid crop')
        ImageDraw.Draw(clean).rectangle((x,y,r-1,d-1), fill='black')
    import io
    buffer = io.BytesIO()
    clean.save(buffer, format='PNG')
    data = buffer.getvalue()
    key = digest(data)
    dest = Path(root)/'visual'/key
    dest.mkdir(parents=True, exist_ok=True)
    file = dest/'crop.png'
    if not file.exists():
        with file.open('xb') as stream:
            stream.write(data)
    if digest(file.read_bytes()) != key:
        raise ValueError('image changed')
    record = dict(sha256=key, size=clean.size, mask_count=len(masks), source=source, rights=rights,
                  subject=subject, origin=origin, training='hold')
    with (dest/(secrets.token_hex(8)+'.json')).open('xb') as out:
        out.write(pack(record))
    return key


def audit(root):
    root = Path(root)
    result = []
    assets = set()
    for file in sorted((root/'episodes').glob('*.jsonl')):
        rows = read(file)
        if file.stem != rows[0]['episode']:
            raise ValueError('episode name')
        for r in rows:
            if r['asset']:
                assets.add(r['asset'])
                path = root/'visual'/r['asset']
                if digest((path/'crop.png').read_bytes()) != r['asset'] or not any(path.glob('*.json')):
                    raise ValueError('missing asset')
                from PIL import Image
                with Image.open(path/'crop.png') as image:
                    size = list(image.size)
                    if image.format != 'PNG' or image.info or image.mode != 'RGB':
                        raise ValueError('unclean image')
                    image.verify()
                linked = False
                for meta in path.glob('*.json'):
                    data = meta.read_bytes()
                    m = json.loads(data)
                    if (set(m) != set('sha256 size mask_count source rights subject origin training'.split()) or
                            pack(m) != data or m['sha256'] != r['asset'] or m['size'] != size or
                            m['training'] != 'hold' or m['source'] not in ('host', 'web', 'synthetic') or
                            m['rights'] not in ('reference', 'cleared') or type(m['mask_count']) != int or m['mask_count'] < 0):
                        raise ValueError('untrusted metadata')
                    token(m['subject'])
                    linked |= token(m['origin']) == r['episode']
                if not linked:
                    raise ValueError('unlinked')
        result.append(dict(episode=rows[0]['episode'], split_group=rows[0]['group'], source=rows[0]['source'],
                           steps=len(rows), digest=digest(file.read_bytes()), training='hold'))
    if assets != {p.name for p in (root/'visual').glob('*')}:
        raise ValueError('unreferenced image')
    return result


def manifest(root):
    root = Path(root)
    return pack(dict(episodes=audit(root), files={p.relative_to(root).as_posix(): digest(p.read_bytes())
                for p in root.rglob('*') if p.is_file() and '.git' not in p.relative_to(root).parts}))


def _overlap(rows):
    """Compare three linkage assumptions; never assign a training/evaluation split."""
    from collections import Counter, defaultdict
    sizes = Counter()
    assets, anchors, labels = (defaultdict(set) for _ in range(3))
    for row in rows:
        group = row['group']
        sizes[group] += 1
        if row['asset']:
            assets[row['asset']].add(group)
        key = row['evidence']
        if re.fullmatch(r'ref-[0-9a-f]{48}', key):
            anchors[key].add(group)
        else:
            labels[key].add(group)
    parent = {g: g for g in sizes}
    weight = dict(sizes)

    def find(g):
        while parent[g] != g:
            parent[g] = parent[parent[g]]
            g = parent[g]
        return g

    def merge(index):
        for groups in index.values():
            members = iter(groups)
            a = find(next(members))
            for g in members:
                b = find(g)
                if a != b:
                    if weight[a] < weight[b]:
                        a, b = b, a
                    parent[b] = a
                    weight[a] += weight.pop(b)
        return dict(shared_keys=sum(len(v) > 1 for v in index.values()), components=len(weight),
                    event_counts=sorted(weight.values(), reverse=True))

    return dict(groups=len(sizes), events=sum(sizes.values()), by_image=merge(assets),
                plus_ref=merge(anchors), plus_labels=merge(labels), training='hold',
                split_authorized=False, independence_verified=False)


def isolation_report(root):
    root = Path(root)
    files = root / 'episodes'
    if not files.is_dir() or any(files.glob('*.lock')):
        raise ValueError('busy or missing')
    before = audit(root)
    if not before:
        raise ValueError('empty')
    rows = []
    for item in before:
        batch = read(files / (item['episode'] + '.jsonl'))
        if digest(b''.join(pack(row) + b'\n' for row in batch)) != item['digest']:
            raise ValueError('changed')
        rows.extend(batch)
    result = _overlap(rows)
    if before != audit(root) or any(files.glob('*.lock')):
        raise ValueError('changed')
    return dict(result, state='checked', episodes=len(before))


if __name__ == '__main__':
    import sys
    if len(sys.argv) == 3 and sys.argv[1] == '--isolation':
        try:
            print(json.dumps(isolation_report(sys.argv[2])))
        except Exception:
            print(json.dumps(dict(state='unavailable', training='hold', split_authorized=False, independence_verified=False)))
            sys.exit(1)
    elif len(sys.argv) == 2 and not sys.argv[1].startswith('-'):
        print(json.dumps(audit(sys.argv[1])))
    else:
        sys.exit(2)
