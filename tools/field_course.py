"""Bounded, read-only catalog study. Only a trusted host supplies facts; never dispatch actions."""
import hashlib
import json
import re
import secrets
import sys
import time
from pathlib import Path


def check(condition):
    if not condition:
        raise ValueError('invalid field evidence')


def digest(obj):
    return hashlib.sha256(json.dumps(obj, sort_keys=True, separators=(',', ':'), allow_nan=False).encode()).hexdigest()


def shape(obj, keys):
    check(type(obj) is dict and set(obj) == set(keys.split()))


def number(value, high=60):
    check(type(value) is int and 0 <= value <= high)
    return value


def code(value, size=32):
    check(type(value) is str and re.fullmatch('[0-9a-f]{%d}' % size, value))
    return value


def valid_event(kind, value, product):
    if kind in ('baseline', 'running', 'final'):
        shape(value, 'id current count')
        check(value['id'] == product and value['current'] is True)
        number(value['count'])
    elif kind == 'surface':
        shape(value, 'stage status')
        check(value['stage'] in ('settings', 'general', 'visual-review', 'preference', 'unknown'))
        check(value['status'] in ('gap', 'ambiguous', 'review', 'candidate', 'incomplete', 'unconfirmed'))
        check((value['stage'] == 'unknown') == (value['status'] == 'unconfirmed'))
    elif kind in ('armed', 'result'):
        shape(value, 'id run state count login actionAuthorized' + (' wake elapsedMs samples' if kind == 'result' else ''))
        code(value['run'])
        check(value['actionAuthorized'] is False and value['id'] == product)
        check(value['login'] in ('Direct', 'WithArguments', 'Multiple', 'NotMatched', 'PreferenceOverlay'))
        number(value['count'])
        if kind == 'armed':
            check(value['state'] == 'armed' and value['count'] > 0)
        else:
            check(value['wake'] in ('member-exit', 'run-key', 'deadline'))
            check(value['state'] in ('twice-empty', 'remaining', 'reappeared', 'retain-changed', 'same-sample',
                                     'empty-sample', 'subset-sample', 'incomplete'))
            end = number(value['elapsedMs'], 360000)
            samples = value['samples']
            check(type(samples) is list and 1 <= len(samples) <= 3)
            for item in samples:
                shape(item, 'Ms Count')
                number(item['Ms'], end)
                number(item['Count'])
            check(samples[-1]['Count'] == value['count'])
    elif kind == 'native':
        shape(value, 'method idle')
        check(value['method'] in ('menu', 'visual', 'operator') and value['idle'] is True)
    else:
        check(kind == 'stop' and value in ('service', 'dedicated-residual', 'identity', 'task', 'timeout', 'uncertain'))


ORDER = ('baseline', 'running', 'surface', 'armed', 'native', 'result', 'final')


class FieldCourse:
    def __init__(self, product, binding):
        self.start = time.monotonic_ns()
        self.header = dict(schema=1, id=product, binding=code(binding, 64), session=secrets.token_hex(16))
        self.events = []

    def add(self, kind, data):
        previous = digest(self.events[-1] if self.events else self.header)
        item = dict(previous=previous, kind=kind, data=json.loads(json.dumps(data)),
                    ms=(time.monotonic_ns() - self.start) // 1000000)
        packet = dict(header=self.header, events=self.events + [item])
        verdict = review(packet, digest(packet), self.header['binding'])
        self.events.append(item)
        return verdict

    def freeze(self):
        packet = json.loads(json.dumps(dict(header=self.header, events=self.events)))
        return packet, digest(packet)


def review(packet, anchor, binding):
    shape(packet, 'header events')
    h, events = packet['header'], packet['events']
    shape(h, 'schema id binding session')
    check(type(h['schema']) is int and h['schema'] == 1 and code(h['binding'], 64) == code(binding, 64))
    code(h['session'])
    check(type(h['id']) is str and re.fullmatch('[a-z][a-z0-9-]{0,47}', h['id']))
    check(type(events) is list and len(events) <= len(ORDER) and digest(packet) == code(anchor, 64))
    def decision(state, next_step):
        return dict(state=state, next=next_step, action_authorized=False, training='hold', review_required=True)
    previous, last = digest(h), 0
    for i, item in enumerate(events):
        shape(item, 'kind data previous ms')
        check(item['previous'] == previous and number(item['ms'], 1800000) >= last)
        previous, last = digest(item), item['ms']
        kind, data = item['kind'], item['data']
        valid_event(kind, data, h['id'])
        if kind == 'stop':
            check(i == len(events) - 1)
            return decision('protected', 'research.stop')
        check(kind == ORDER[i])
        if kind in ('baseline', 'running'):
            check((data['count'] == 0) == (kind == 'baseline'))
        if kind == 'armed':
            check(data['count'] == events[1]['data']['count'])
        if kind == 'result':
            armed = events[3]['data']
            check(data['run'] == armed['run'])
            if data['state'] == 'twice-empty':
                points = data['samples']
                check(data['wake'] == 'member-exit' and len(points) >= 2 and data['login'] == armed['login'])
                check(all(5000 <= y['Ms'] - x['Ms'] <= 15000 for x, y in zip(points, points[1:])))
                check([p['Count'] for p in points[-2:]] == [0, 0])
                check(len(points) == 2 or 0 < points[0]['Count'] <= armed['count'])
                check(5000 <= last - events[3]['ms'] <= 360000)
                # Observer time starts before armed is received. Native receipts are
                # logged after dispatch. Allow bounded delivery skew, not causal proof.
                check(data['elapsedMs'] <= last - events[3]['ms'] + 3000)
                check(events[4]['ms'] - events[3]['ms'] <= points[0]['Ms'] + 2000)
                check(last - events[4]['ms'] >= 3000 and data['elapsedMs'] - points[-1]['Ms'] <= 5000)
    if len(events) < len(ORDER):
        return decision('pending', ORDER[len(events)])
    if events[5]['data']['state'] != 'twice-empty' or events[6]['data']['count'] != 0:
        return decision('protected', 'research.stop')
    return decision('exit-observed', 'knowledge.propose')


def map_plan(profile, raw, goal):
    """Plan only from a host-verified profile. Never include click targets or command strings."""
    check(type(raw) is bytes and 0 < len(raw) <= 262144)
    stamp = hashlib.sha256(raw.replace(b'\r\n', b'\n')).hexdigest().upper()
    check(stamp == profile['MapDigest'])
    card = json.loads(raw.decode('utf8'), object_pairs_hook=unique)
    check(card['schema'] == 'btm-ui-map-1' and card['authority'] == 'observation-only')
    check(card['observations']['reviewedFileVersion'] == profile['ReviewedVersion'] == profile['Version'])
    check(card['scope']['version'] == profile['EvidenceVersion'])
    pages = card['pages']
    check(0 < len(pages) <= 128 and goal in pages and card['entry'] in pages)
    # Traversal is historical only. Stop at any confirmation, change or exit boundary.
    queue, seen = [(card['entry'], [])], {card['entry']}
    for page, route in queue:
        if page == goal:
            return dict(state='historical', steps=route, map_digest=stamp, action_authorized=False)
        edges = pages[page]['routes']
        check(len(edges) <= 64)
        for key in sorted(edges):
            edge = edges[key]
            dest = edge['expect']
            check(dest in pages)
            if dest in seen or edge['kind'] not in ('open', 'hover', 'inspect', 'context-menu'):
                continue
            seen.add(dest)
            queue.append((dest, route + [dict(page=page, edge=key, expect=dest, kind=edge['kind'])]))
    return dict(state='manual-boundary', steps=[], map_digest=stamp, action_authorized=False)


def compile_batch(entries, expected):
    """Review a fixed manifest. Anchors are held separately by the controller.

    Reject duplicate sessions, event IDs and missing products, never sign or authorize.
    A protected route remains useful evidence but cannot count as a successful exit.
    """
    check(type(entries) is list and type(expected) is dict and 1 <= len(entries) == len(expected) <= 64)
    reports, sessions, runs = {}, set(), set()
    for packet in entries:
        h = packet['header']
        key = h['id']
        check(key in expected and key not in reports)
        ref = expected[key]
        shape(ref, 'anchor binding')
        verdict = review(packet, **ref)
        check(verdict['state'] != 'pending' and h['session'] not in sessions)
        sessions.add(h['session'])
        facts = {e['kind']: e['data'] for e in packet['events']}
        if 'armed' in facts:
            run = facts['armed']['run']
            check(run not in runs)
            runs.add(run)
        reports[key] = dict(source=ref['anchor'], state=verdict['state'], surface=facts.get('surface'),
                            final_count=facts.get('final', {}).get('count'),
                            reason=facts.get('stop'), exit_method=facts.get('native', {}).get('method'),
                            wake=facts.get('result', {}).get('wake'), samples=facts.get('result', {}).get('samples', []))
    return dict(schema=1, products=reports, action_authorized=False, training='hold', review_required=True)


def unique(pairs):
    check(len(pairs) == len(dict(pairs)))
    return dict(pairs)


if __name__ == '__main__':
    try:
        check(len(sys.argv) == 3 and sys.argv[1] == '--manifest')
        with Path(sys.argv[2]).open('rb') as stream:
            refs = stream.read(32769)
        check(len(refs) <= 32768)
        expected = json.loads(refs.decode('utf8'), object_pairs_hook=unique)
        raw = sys.stdin.buffer.read(524289)
        check(len(raw) <= 524288)
        entries = json.loads(raw.decode('utf8'), object_pairs_hook=unique)
        print(json.dumps(compile_batch(entries, expected), sort_keys=True))
    except (TypeError, ValueError, RecursionError, OverflowError, KeyError, OSError):
        print('{"state":"invalid","action_authorized":false}')
        sys.exit(2)
