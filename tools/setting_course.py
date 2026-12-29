"""One host-reviewed, local settings study. No launcher, network or model-selected paths."""
import argparse
import json
from pathlib import Path
import re
import secrets
import stat
import sys

if __package__:
    from . import setting_discovery as sd, setting_strings as strings, setting_sources, setting_terms
else:
    sys.path.insert(0, str(Path(__file__).resolve().parent))
    import setting_discovery as sd
    import setting_strings as strings
    import setting_sources
    import setting_terms


def check(ok):
    if not ok:
        raise ValueError('invalid study or changed evidence')


def fields(obj, keys):
    check(type(obj) is dict and set(obj) == set(keys.split()))


def load(raw):
    return json.loads(raw, object_pairs_hook=sd.unique)


def read(path, limit=65536):
    # All paths come from the trusted controller in a private, stationary local staging area.
    info = path.lstat()
    check(stat.S_ISREG(info.st_mode) and info.st_nlink == 1 and 0 < info.st_size <= limit)
    check(not getattr(info, 'st_file_attributes', 0) & 1024)
    with path.open('rb') as f:
        data = f.read(limit+1)
    check(len(data) == info.st_size)
    return data


def material(root, resources=None, *, declaration=None):
    if declaration is None:
        declaration = read(root / 'study.json')
    else:
        check(resources is not None)
    m = load(declaration)
    keys = 'name version image topic wish'
    fields(m, keys + (' sources' if resources is None else ''))
    check(len(sd.label(m['name'])) <= 80 and len(sd.label(m['version'])) <= 64)
    sd.stamp(m['image'])
    sd.label(m['wish'])
    check(m['topic'] in ('Settings', 'Startup', 'Background'))
    choices = []
    hashes = [sd.sha(declaration)]
    if resources is not None:
        check(resources.is_absolute() and '..' not in resources.parts and resources.resolve() != root.resolve())
        for parent in resources.parents:
            check(not parent.is_symlink() and not getattr(parent.lstat(), 'st_file_attributes', 0) & 1024)
        sources = setting_sources.scan(resources)
        queries = setting_terms.terms(m['wish'])
        m['sources'] = [dict(kind=k, page=None) if k == 'layout' else dict(kind=k, terms=queries)
                        for k, _ in sources]
        hashes.append(sd.sha(sd.encode([[p.name for p in paths] for _, paths in sources])))
    check(type(m['sources']) is list and 1 <= len(m['sources']) <= 16)
    for n, spec in enumerate(m['sources']):
        def take(suffix):
            path = root / f'{n}.{suffix}' if resources is None else sources[n][1][int(suffix == 'second')]
            raw = read(path, 2097152)
            hashes.append(sd.sha(raw))
            return raw
        if spec['kind'] == 'layout':
            fields(spec, 'kind page')
            page = sd.label(spec['page']) if resources is None else None
            choices.extend(dict(label=text, page=page, source='Layout', role=role)
                           for role, text in sd.resource(take('xml')))
        else:
            fields(spec, 'kind terms')
            check(spec['kind'] == 'dictionary')
            info = strings.leads(take('first'), take('second'), spec['terms'], limit=128)
            check(not info['truncated'])
            choices.extend(dict(label=sd.label(row['label']), page=None, source='Dictionary', role='phrase')
                           for row in info['leads'])
        check(len(choices) <= 256)
    return m, choices, sd.sha(sd.encode([m, hashes, choices]))


def prepare(root, nonce, resources=None, *, declaration=None):
    check(type(nonce) is str and re.fullmatch('[a-f0-9]{32}', nonce))
    manifest, rows, stamp = material(root, resources, declaration=declaration)
    if resources is not None:
        check(material(root, resources, declaration=declaration)[2] == stamp)
    order = sorted(range(len(rows)), key=lambda i: sd.sha(sd.encode([nonce, stamp, i])))
    rows = [rows[i] for i in order]
    challenge = sd.sha(sd.encode([stamp, nonce, order]))[:24]
    prompt = dict(wish=manifest['wish'], challenge=challenge,
                  choices=[dict(index=i, label=r['label'], page=r['page']) for i, r in enumerate(rows)])
    return dict(nonce=nonce, stamp=stamp, question=prompt), manifest, rows


def envelope(raw, limit):
    r = load(raw)
    check(type(r) is dict and r['provider'] == 'openai' and r['model'] == 'gpt-6.3-astra' and
          r['thinking'] in ('low', 'medium') and r['stop'] == 'stop' and r['ok'] is True and
          type(r['rc']) is int and type(r['tools']) is int and r['rc'] == r['tools'] == 0 and
          type(r['role']) is str and re.fullmatch('[a-z][a-z0-9-]{0,39}', r['role']) and
          type(r['pid']) is int and r['pid'] > 0 and type(r['reply']) is str and len(r['reply']) <= limit)
    return r


def receipt(raw, question):
    r = envelope(raw, 160)
    answer = load(r['reply'])
    fields(answer, 'challenge pick')
    pick = answer['pick']
    check(answer['challenge'] == question['challenge'] and (pick == 'stop' or
          type(pick) is int and 0 <= pick < len(question['choices'])))
    return r['role'], r['pid'], pick


def assess(root, frozen, receipts, resources=None, *, declaration=None):
    check(len(receipts) == 2)
    data = load(frozen)
    expected, m, rows = prepare(root, data['nonce'], resources, declaration=declaration)
    check(sd.encode(expected) == frozen)
    a, b = [receipt(raw, expected['question']) for raw in receipts]
    check(a[0] != b[0] and a[1] != b[1])
    packet = dict(study=sd.sha(frozen),
                  receipts=[sd.sha(raw) for raw in receipts], binding=expected['stamp'],
                  action_authorized=False, training='hold', review_required=True, state='unresolved', fact=None)
    if a[2] == 'stop' or a[2] != b[2]:
        return packet
    selected = rows[a[2]]
    name = selected['label']
    if sum(row['label'] == name for row in rows) != 1:
        return packet
    if selected['source'] == 'Layout':
        where = '「' + selected['page'] + '」的' if selected['page'] else '应用的'
        finding = '在' + where + '布局里看到「' + name + '」。'
    else:
        finding = '存在「' + name + '」这条界面文案，不代表有可用的开关。'
    fact = dict(Name=m['name'], Version=m['version'], Topic=m['topic'], Source=selected['source'],
                Finding=finding, Limit='当前界面是否提供、实际取值和作用范围。')
    return dict(packet, state='candidate', fact=fact)


def run(root, mode, approval=None, resources=None):
    if resources is not None:
        check(not root.resolve().is_relative_to(resources.resolve()))
    if mode == 'freeze':
        current, _, _ = prepare(root, secrets.token_hex(16), resources)
        target, value = 'frozen.json', current
    else:
        frozen = read(root / 'frozen.json', 262144)
        receipts = [read(root / name) for name in ('a.json', 'b.json')]
        packet = assess(root, frozen, receipts, resources)
        if mode == 'review':
            target, value = 'candidate.json', packet
        else:
            check(mode == 'export' and packet['state'] == 'candidate')
            original = read(root / 'candidate.json')
            check(original == sd.encode(packet) and sd.sha(original) == approval)
            target, value = 'facts.json', [packet['fact']]
    raw = sd.encode(value)
    with (root / target).open('xb') as f:
        f.write(raw)
    check(read(root / target, 262144) == raw)
    return sd.sha(raw)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(allow_abbrev=False, description=__doc__)
    parser.add_argument('folder', type=Path)
    parser.add_argument('mode', choices=('freeze', 'review', 'export'))
    parser.add_argument('--approved')
    parser.add_argument('--resources', type=Path, help='Approved static UI directory, not an application or user data root')
    args = parser.parse_args()
    print(run(args.folder, args.mode, args.approved, args.resources))
