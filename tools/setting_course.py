"""One host-reviewed, local settings study. No launcher, network or model-selected paths."""
import argparse
import json
from pathlib import Path
import re
import secrets
import stat
import sys

if __package__:
    from . import setting_discovery as sd, setting_strings as strings
else:
    sys.path.insert(0, str(Path(__file__).resolve().parent))
    import setting_discovery as sd
    import setting_strings as strings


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


def material(root):
    declaration = read(root / 'study.json')
    m = load(declaration)
    fields(m, 'name version image topic wish sources')
    check(len(sd.label(m['name'])) <= 80 and len(sd.label(m['version'])) <= 64)
    sd.stamp(m['image'])
    sd.label(m['wish'])
    check(m['topic'] in ('Settings', 'Startup', 'Background'))
    check(type(m['sources']) is list and 1 <= len(m['sources']) <= 16)
    choices = []
    hashes = [sd.sha(declaration)]
    for n, spec in enumerate(m['sources']):
        def take(suffix):
            raw = read(root / f'{n}.{suffix}', 2097152)
            hashes.append(sd.sha(raw))
            return raw
        if spec['kind'] == 'layout':
            fields(spec, 'kind page')
            page = sd.label(spec['page'])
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


def prepare(root, nonce):
    check(type(nonce) is str and re.fullmatch('[a-f0-9]{32}', nonce))
    manifest, rows, stamp = material(root)
    order = sorted(range(len(rows)), key=lambda i: sd.sha(sd.encode([nonce, stamp, i])))
    rows = [rows[i] for i in order]
    challenge = sd.sha(sd.encode([stamp, nonce, order]))[:24]
    prompt = dict(wish=manifest['wish'], challenge=challenge,
                  choices=[dict(index=i, label=r['label'], page=r['page']) for i, r in enumerate(rows)])
    return dict(nonce=nonce, stamp=stamp, question=prompt), manifest, rows


def receipt(raw, question):
    r = load(raw)
    check(type(r) is dict and r['provider'] == 'openai' and r['model'] == 'gpt-6.3-astra' and
          r['thinking'] in ('low', 'medium') and r['stop'] == 'stop' and r['ok'] is True and
          type(r['rc']) is int and type(r['tools']) is int and r['rc'] == r['tools'] == 0 and
          type(r['role']) is str and re.fullmatch('[a-z][a-z0-9-]{0,39}', r['role']) and
          type(r['pid']) is int and r['pid'] > 0 and type(r['reply']) is str and len(r['reply']) <= 160)
    answer = load(r['reply'])
    fields(answer, 'challenge pick')
    pick = answer['pick']
    check(answer['challenge'] == question['challenge'] and (pick == 'stop' or
          type(pick) is int and 0 <= pick < len(question['choices'])))
    return r['role'], r['pid'], pick


def assess(root, frozen, receipts):
    check(len(receipts) == 2)
    data = load(frozen)
    expected, m, rows = prepare(root, data['nonce'])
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
    finding = ('在「' + selected['page'] + '」的布局里看到「' + name + '」。'
               if selected['page'] else '存在「' + name + '」这条界面文案，不代表有可用的开关。')
    fact = dict(Name=m['name'], Version=m['version'], Topic=m['topic'], Source=selected['source'],
                Finding=finding, Limit='当前界面是否提供、实际取值和作用范围。')
    return dict(packet, state='candidate', fact=fact)


def run(root, mode, approval=None):
    if mode == 'freeze':
        current, _, _ = prepare(root, secrets.token_hex(16))
        target, value = 'frozen.json', current
    else:
        frozen = read(root / 'frozen.json', 262144)
        receipts = [read(root / name) for name in ('a.json', 'b.json')]
        packet = assess(root, frozen, receipts)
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
    args = parser.parse_args()
    print(run(args.folder, args.mode, args.approved))
