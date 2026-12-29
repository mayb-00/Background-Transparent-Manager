"""Local multi-question settings research. Never runs models or changes application settings."""
import argparse
import hashlib
import stat
from copy import deepcopy
from pathlib import Path
import secrets
import sys

if not __package__:
    sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from tools import setting_course as c, setting_inbox, setting_questions, setting_locator


def save(path, value):
    raw = c.sd.encode(value)
    c.check(len(raw) <= 4 << 20)
    with path.open('xb') as stream:
        stream.write(raw)
    c.check(c.read(path, 4 << 20) == raw)
    return c.sd.sha(raw)


def tasks(prefix, name, frozen):
    # A slash can be a label separator or a path. Never forward ambiguous rows.
    safe = deepcopy(frozen)
    hidden = []
    for snap in safe:
        omitted = []
        for row in snap['question']['choices']:
            if '/' in row['label'] or '\\' in row['label']:
                omitted.append(row['index'])
                row['label'] = '已隐藏，不可选择'
        c.check(len(omitted) < len(snap['question']['choices']))
        hidden.append(omitted)
    return setting_questions.jobs(prefix, name, safe), hidden


def from_entry(root, entry, spec):
    # Controller-approved stationary local installation. Never load the executable.
    c.check(entry.suffix.lower() == '.exe' and entry.is_absolute() and '..' not in entry.parts)
    c.check(entry.parent != entry.parent.parent and not root.resolve().is_relative_to(entry.parent.resolve()))
    resources = setting_locator.locate(entry.parent, spec['version'])
    info = c.setting_sources._metadata(entry)
    c.check(stat.S_ISREG(info.st_mode) and 0 < info.st_size <= 512 << 20)
    with entry.open('rb') as stream:
        digest = hashlib.file_digest(stream, 'sha256').hexdigest()
    c.check(digest == spec['image'])
    return resources


def run(root, resources, phase, inbox=None, approved=None, *, entry=None):
    c.check((resources is None) != (entry is None))
    raw = c.read(root / 'batch.json')
    spec = c.load(raw)
    c.fields(spec, 'name version image prefix questions')
    if entry is not None:
        resources = from_entry(root, entry, spec)
    c.check(resources.is_absolute() and not root.resolve().is_relative_to(resources.resolve()))
    questions = spec['questions']
    c.check(type(questions) is list and 1 <= len(questions) <= 8)
    declarations = []
    for q in questions:
        c.fields(q, 'wish topic')
        declarations.append(c.sd.encode(dict(name=spec['name'], version=spec['version'], image=spec['image'], **q)))
    c.check(len(set(declarations)) == len(declarations))
    prefix = spec['prefix']
    stamp = c.sd.sha(raw)
    if entry is not None:
        stamp = c.sd.sha(c.sd.encode([stamp, str(entry), str(resources)]))
    if phase == 'freeze':
        frozen = [c.prepare(root, secrets.token_hex(16), resources, declaration=d)[0] for d in declarations]
        work, hidden = tasks(prefix, spec['name'], frozen)
        save(root / 'frozen.json', dict(batch=stamp, frozen=frozen))
        return save(root / 'tasks.json', work)
    c.check(phase in ('review', 'export') and inbox is not None)
    data = c.load(c.read(root / 'frozen.json', 4 << 20))
    c.fields(data, 'batch frozen')
    frozen = data['frozen']
    c.check(data['batch'] == stamp and len(frozen) == len(declarations))
    work, hidden = tasks(prefix, spec['name'], frozen)
    task_bytes = c.sd.encode(work)
    c.check(task_bytes == c.read(root / 'tasks.json', 4 << 20))
    pairs = setting_inbox.collect(inbox, prefix, frozen)
    packets = []
    for d, snap, pair, excluded in zip(declarations, frozen, pairs, hidden, strict=True):
        packet = c.assess(root, c.sd.encode(snap), pair, resources, declaration=d)
        picks = [c.receipt(answer, snap['question'])[2] for answer in pair]
        if any(pick in excluded for pick in picks):
            packet.update(state='unresolved', fact=None)
        packets.append(dict(packet, picks=picks, omitted=excluded))
    review = dict(batch=stamp, tasks=c.sd.sha(task_bytes), items=packets)
    if phase == 'review':
        return save(root / 'review.json', review)
    original = c.read(root / 'review.json', 4 << 20)
    c.check(original == c.sd.encode(review) and approved == c.sd.sha(original))
    facts = []
    for packet in packets:
        fact = packet['fact']
        if fact and fact not in facts:
            c.check(all(len(fact[k].encode('utf-16-le')) <= 2 * n for k, n in
                        [('Name', 80), ('Version', 64), ('Finding', 280), ('Limit', 180)]))
            facts.append(fact)
    c.check(facts)
    return save(root / 'facts.json', facts)


if __name__ == '__main__':
    p = argparse.ArgumentParser(allow_abbrev=False, description=__doc__)
    p.add_argument('folder', type=Path)
    p.add_argument('phase', choices=['freeze', 'review', 'export'])
    source = p.add_mutually_exclusive_group(required=True)
    source.add_argument('--resources', type=Path)
    source.add_argument('--entry', type=Path, help='Approved local program in a stationary installation')
    p.add_argument('--inbox', type=Path)
    p.add_argument('--approved')
    a = p.parse_args()
    print(run(a.folder, a.resources, a.phase, a.inbox, a.approved, entry=a.entry))
