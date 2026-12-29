"""Local multi-question settings research. Never runs models or changes application settings."""
import argparse
import hashlib
import os
import re
import stat
from copy import deepcopy
from pathlib import Path
import secrets
import sys

if not __package__:
    sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from tools import setting_course as c, setting_inbox, setting_questions, setting_locator, setting_version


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


def separate(root, source):
    # Compare the actual directories, not just Windows path spellings.
    if os.name == 'nt':
        for path in (root.absolute(), source):
            c.check(re.fullmatch('[A-Za-z]:', path.drive))
    job = root.resolve(strict=True)
    c.check(not any(parent.samefile(source) for parent in (job, *job.parents)))


def entry_digest(root, entry):
    # Controller-approved stationary local installation. Never load the executable.
    c.check(entry.suffix.lower() == '.exe' and entry.is_absolute() and '..' not in entry.parts)
    c.check(entry.parent != entry.parent.parent)
    separate(root, entry.parent)
    for parent in reversed(entry.parents):
        c.check(stat.S_ISDIR(c.setting_sources._metadata(parent).st_mode))
    info = c.setting_sources._metadata(entry)
    c.check(stat.S_ISREG(info.st_mode) and 0 < info.st_size <= 512 << 20)
    with entry.open('rb') as stream:
        return hashlib.file_digest(stream, 'sha256').hexdigest()


def identify(root, entry):
    image = entry_digest(root, entry)
    version = setting_version.file_version(entry)
    identity = dict(version=version, image=image, entryVersion=version)
    # A bootstrap executable can have a different version from the packaged UI.
    # Never infer the active release from sorting names or timestamps.
    with os.scandir(entry.parent) as children:
        for n, child in enumerate(children, 1):
            c.check(n <= 8192)
            if not re.fullmatch(r'[0-9]+(?:\.[0-9]+){3}', child.name):
                continue
            folder = entry.parent / child.name
            mode = c.setting_sources._metadata(folder).st_mode
            if stat.S_ISREG(mode):
                continue
            c.check(stat.S_ISDIR(mode))
            peer = folder / entry.name
            try:
                peer.lstat()
            except FileNotFoundError:
                continue
            c.check('subjectImage' not in identity)
            digest = entry_digest(root, peer)
            c.check(setting_version.file_version(peer) == child.name and entry_digest(root, peer) == digest)
            identity.update(version=child.name, subjectImage=digest)
    return identity


def from_entry(root, entry, spec):
    c.check(entry_digest(root, entry) == spec['image'])
    return setting_locator.locate(entry.parent, spec['version'])


def approval(raw: bytes, selected: list[int] | None) -> str:
    digest = c.sd.sha(raw)
    if selected is None:
        return digest
    review = c.load(raw)
    c.fields(review, 'batch tasks items')
    items = review['items']
    c.check(type(items) is list and 1 <= len(items) <= 8)
    c.check(type(selected) is list and 0 < len(selected) <= len(items))
    c.check(all(type(i) is int and 0 <= i < len(items) for i in selected))
    c.check(selected == sorted(set(selected)))
    c.check(all(type(items[i]) is dict and items[i].get('state') == 'candidate' and
                type(items[i].get('fact')) is dict and items[i]['fact'] for i in selected))
    return c.sd.sha(c.sd.encode(dict(review=digest, selected=selected)))


def run(root, resources, phase, inbox=None, approved=None, *, entry=None, selected=None):
    c.check((resources is None) != (entry is None))
    if selected is not None:
        c.check(phase == 'export' and type(selected) is list)
        selected = selected.copy()
    raw = c.read(root / 'batch.json')
    spec = c.load(raw)
    detected = {}
    if entry is not None and type(spec) is dict and set(spec) == {'name', 'prefix', 'questions'}:
        identity = identify(root, entry)
        detected = dict(identity=identity)
        spec.update(version=identity['version'], image=identity['image'])
    c.fields(spec, 'name version image prefix questions')
    if entry is not None:
        resources = from_entry(root, entry, spec)
        if 'subjectImage' in detected.get('identity', {}):
            c.check(resources.is_relative_to(entry.parent / spec['version']))
    c.check(resources.is_absolute())
    separate(root, resources)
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
        binding = [stamp, str(entry), str(resources)]
        if detected:
            binding.append(detected['identity'])
        stamp = c.sd.sha(c.sd.encode(binding))
    if phase == 'freeze':
        frozen = [c.prepare(root, secrets.token_hex(16), resources, declaration=d)[0] for d in declarations]
        work, hidden = tasks(prefix, spec['name'], frozen)
        save(root / 'frozen.json', dict(batch=stamp, frozen=frozen, **detected))
        return save(root / 'tasks.json', work)
    c.check(phase in ('review', 'export') and inbox is not None)
    data = c.load(c.read(root / 'frozen.json', 4 << 20))
    c.fields(data, 'batch frozen identity' if detected else 'batch frozen')
    if detected:
        c.check(data['identity'] == detected['identity'])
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
    c.check(original == c.sd.encode(review))
    c.check(approved == approval(original, selected))
    if selected is not None:
        packets = [packets[i] for i in selected]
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
    p.add_argument('--select', nargs='+', type=int, help='Increasing zero-based review item indices for export')
    a = p.parse_args()
    if a.select is not None and a.phase != 'export':
        p.error('--select requires export')
    print(run(a.folder, a.resources, a.phase, a.inbox, a.approved, entry=a.entry, selected=a.select))
