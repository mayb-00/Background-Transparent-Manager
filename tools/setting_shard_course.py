"""Freeze one local RESW study. Only the jobs may leave the controller."""
from pathlib import Path
import re

from . import setting_course as course, setting_inbox, setting_questions, setting_resw, setting_shards
from .setting_discovery import encode, label, sha


def _prepare(raw, name, version, wish, prefix, nonce, mode=None):
    course.check(mode is None or mode == 'module-v1')
    course.check(type(nonce) is str and re.fullmatch('[0-9a-f]{32}', nonce))
    course.check(len(label(name)) <= 80 and len(label(version)) <= 64)
    label(wish)
    label(prefix)
    labels = setting_resw.labels(raw) if mode is None else setting_resw.contextual(raw)
    shards = setting_shards.split(labels)
    metadata = dict(name=name, version=version, wish=wish, prefix=prefix, nonce=nonce, digest=sha(raw))
    if mode is not None:
        metadata['mode'] = mode
    stamp = sha(encode([metadata, shards]))
    snapshots = []
    orders = []
    for number, shard in enumerate(shards):
        # Map displayed indices back to local, unshuffled positions for resolve().
        order = sorted(range(len(shard)), key=lambda i: sha(encode([stamp, number, i])))
        orders.append(order)
        choices = [dict(index=i, label=shard[j], page=None) for i, j in enumerate(order)]
        challenge = sha(encode([stamp, number, order, choices]))[:24]
        question = dict(challenge=challenge, wish=wish, choices=choices)
        snapshots.append(dict(nonce=nonce, stamp=stamp, question=question))

    jobs = setting_questions.jobs(prefix, name, snapshots)
    # Check the actual anonymous projection across shard boundaries too. A pick
    # must never turn a redacted row into a claim about unseen original text.
    seen = set()
    hidden = []
    for job, snapshot in zip(jobs[::2], snapshots, strict=True):
        shown = course.load(job['task'].split('\n', 1)[1])['choices']
        omitted = []
        for row, original in zip(shown, snapshot['question']['choices'], strict=True):
            text = row['label']
            course.check(text not in seen)
            seen.add(text)
            if text != original['label'] or text == '已隐藏，不可选择':
                omitted.append(row['index'])
        hidden.append(omitted)
    frozen = dict(metadata, jobs=jobs, orders=orders, hidden=hidden)
    return frozen, labels, snapshots


def freeze(raw: bytes, name: str, version: str, wish: str, prefix: str, nonce: str) -> dict:
    return _prepare(raw, name, version, wish, prefix, nonce)[0]


def freeze_modules(raw: bytes, name: str, version: str, wish: str, prefix: str, nonce: str) -> dict:
    return _prepare(raw, name, version, wish, prefix, nonce, 'module-v1')[0]


def review(raw: bytes, frozen: dict, receipts: Path) -> dict:
    course.check(type(frozen) is dict)
    extra = ' mode' if 'mode' in frozen else ''
    course.fields(frozen, 'name version wish prefix nonce digest jobs orders hidden' + extra)
    expected, labels, snapshots = _prepare(raw, frozen['name'], frozen['version'], frozen['wish'],
                                           frozen['prefix'], frozen['nonce'], frozen.get('mode'))
    # Equality rejects tuples; canonical bytes also distinguish bool/int/float.
    course.check(expected == frozen and encode(expected) == encode(frozen))
    pairs = setting_inbox.collect(receipts, expected['prefix'], snapshots)
    replies = []
    hashes = []
    for pair, snapshot, order, hidden in zip(pairs, snapshots, expected['orders'], expected['hidden'], strict=True):
        local = []
        for data in pair:
            receipt = course.load(data)
            course.check('failure' not in receipt and not receipt.get('calls'))
            hashes.append(sha(data))
            pick = course.receipt(data, snapshot['question'])[2]
            course.check(pick not in hidden)
            local.append(None if pick == 'stop' else order[pick])
        replies.append(local)
    state, index = setting_shards.resolve(labels, replies)
    return dict(state=state, index=index, label=None if index is None else labels[index],
                receipts_sha256=sha(encode(hashes)), action_authorized=False)
