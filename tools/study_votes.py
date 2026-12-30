"""Validate two Swarm votes. Identity and actual tool use require separate checks."""
import json
import re


def _require(condition):
    if not condition:
        raise ValueError('invalid study vote')


def _unique(pairs):
    result = dict(pairs)
    _require(len(result) == len(pairs))
    return result


def _invalid_constant(_):
    raise ValueError('non-JSON constant')


def _object(text):
    try:
        value = json.loads(text, object_pairs_hook=_unique, parse_constant=_invalid_constant)
    except RecursionError as exc:
        raise ValueError('JSON nesting too deep') from exc
    _require(type(value) is dict)
    return value


def _line(value):
    return type(value) is str and value.strip() and value.isprintable()


def _ballot(text, challenge, bundle, indices):
    reply = _object(text)
    _require(reply.keys() == {'challenge', 'bundle', 'items'} and
             reply['challenge'] == challenge and reply['bundle'] == bundle)
    items = reply['items']
    _require(type(items) is list and len(items) == len(indices))
    yes = set()
    for index, item in zip(indices, items):
        _require(type(item) is dict and item.keys() == {'index', 'bit', 'reason'})
        _require(type(item['index']) is int and item['index'] == index and
                 type(item['bit']) is int and item['bit'] in (0, 1) and _line(item['reason']))
        if item['bit'] == 1:
            yes.add(index)
    return yes


def votes(bundle: str, indices: list[int], receipts: list[tuple[str, str, bytes]],
          excluded: set[int]) -> list[int]:
    """Return unanimous yes indices in the supplied candidate order, or raise ValueError."""
    _require(type(bundle) is str and re.fullmatch('[0-9a-f]{64}', bundle))
    _require(type(indices) is list and all(type(i) is int and i >= 0 for i in indices)
             and len(set(indices)) == len(indices))
    _require(type(receipts) is list and len(receipts) == 2)
    _require(type(excluded) is set and all(type(pid) is int for pid in excluded))
    pids = excluded.copy()
    roles, challenges = set(), set()
    agreed = set(indices)
    for receipt in receipts:
        _require(type(receipt) is tuple and len(receipt) == 3)
        role, challenge, raw = receipt
        _require(_line(role) and re.fullmatch('[a-z][a-z0-9-]{0,39}', role) and role not in roles and type(raw) is bytes)
        _require(type(challenge) is str and re.fullmatch('[0-9a-f]{32}', challenge)
                 and challenge not in challenges)
        r = _object(raw.decode('utf-8'))
        _require('action_authorized' not in r and r.get('role') == role and r.get('profile') == 'test' and
                 r.get('thinking') == 'medium' and r.get('provider') == 'openai' and
                 r.get('model') == 'gpt-6.3-astra' and r.get('ok') is True and 'failure' not in r and
                 type(r.get('rc')) is int and r['rc'] == 0 and r.get('stop') == 'stop' and
                 type(r.get('tools')) is int and r['tools'] > 0 and
                 type(r.get('pid')) is int and r['pid'] > 0 and r['pid'] not in pids and
                 type(r.get('reply')) is str)
        roles.add(role)
        challenges.add(challenge)
        pids.add(r['pid'])
        agreed.intersection_update(_ballot(r['reply'], challenge, bundle, indices))
    return [i for i in indices if i in agreed]
