"""Resolve two raw text replies after the controller verifies member identities."""
import json

from .setting_discovery import label, unique
from .setting_pool import _key
from .setting_questions import _check, _fields, _hex, _text


def _items(raw, challenge, label_keys):
    _check(type(raw) is str)
    try:
        reply = json.loads(raw, object_pairs_hook=unique)
    except RecursionError as exc:
        raise ValueError('excessive JSON nesting') from exc
    _fields(reply, 'challenge items')
    _check(reply['challenge'] == challenge)
    items = reply['items']
    _check(type(items) is list and len(items) <= 2)
    seen = set()
    for item in items:
        _fields(item, 'index topic wish')
        index = item['index']
        _check(type(index) is int and 0 <= index < len(label_keys) and index not in seen)
        seen.add(index)
        _check(item['topic'] in ('Settings', 'Startup'))
        key = _key(label(_text(item['wish'])))
        _check(key not in label_keys and not any(mark in key for mark in ('■', '◆', '已隐藏')))
        yield item, key


def resolve(labels: list[str], challenge: str, replies: list[str]) -> dict:
    """Keep first proposals in submission order; report conflicting indices sorted."""
    _check(type(labels) is list and all(type(label) is str for label in labels))
    _hex(challenge, 24)
    _check(type(replies) is list and len(replies) == 2)
    label_keys = [_key(text) for text in labels]
    first = {}
    wishes = {}
    conflicts = set()
    total = duplicates = 0
    for raw in replies:
        for item, key in _items(raw, challenge, label_keys):
            total += 1
            index = item['index']
            if index not in first:
                first[index] = item
            elif first[index]['topic'] == item['topic']:
                duplicates += 1
            else:
                conflicts.add(index)

            # Even a redundant or disputed proposal can implicate another index.
            previous = wishes.setdefault(key, index)
            if previous != index:
                conflicts.update((previous, index))

    return dict(total=total, duplicates=duplicates, conflicts=sorted(conflicts),
                accepted=[item for index, item in first.items() if index not in conflicts])
