"""Bounded desktop research planner. Structured receipts in, candidate knowledge out.

The caller owns permissions, UI and real actions. Never deserialize tool calls from a trace.
"""
import hashlib
import json
import re
import sys
import time
import secrets


TOOLS = {
    'identify': 'app.identify', 'baseline': 'process.snapshot', 'start': 'app.launch',
    'inspect': 'window.inspect', 'settings': 'ui.find', 'visual': 'ui.capture',
    'close': 'app.request_exit', 'tray': 'tray.find', 'menu': 'tray.menu',
    'observe': 'process.snapshot', 'review': 'residual.inspect', 'candidate': 'knowledge.propose',
    'stop': 'research.stop', 'service': 'research.stop', 'login': 'research.stop', 'reopened': 'research.stop'
}
TERMINAL = {'stop', 'service', 'login', 'reopened', 'candidate'}
EVENTS = {'identity', 'baseline', 'opened', 'window', 'settings', 'gap', 'close', 'tray', 'menu',
          'native', 'review', 'sample', 'login', 'timeout', 'unknown', 'task', 'changed'}
ROLES = {'main', 'helper', 'widget', 'service', 'shared', 'unknown'}
MAX_BYTES = 512 * 1024


def require(ok):
    if not ok:
        raise ValueError('invalid observation')


def unique(pairs):
    require(len(pairs) == len(dict(pairs)))
    return dict(pairs)


def decode(raw):
    require(0 < len(raw) <= MAX_BYTES)
    return json.loads(raw.decode('utf8'), object_pairs_hook=unique)


def digest(value):
    return hashlib.sha256(json.dumps(value, sort_keys=True, separators=(',', ':')).encode()).hexdigest()


def token(s):
    require(isinstance(s, str) and re.fullmatch('[a-z][a-z0-9-]{0,47}', s))
    return s


def frame(row):
    require(type(row) is dict and set(row) == {'ms', 'event', 'complete', 'visible', 'members'})
    require(type(row['ms']) is int and 0 <= row['ms'] <= 86400000 and row['event'] in EVENTS)
    require(type(row['complete']) is bool and type(row['visible']) is bool)
    require(type(row['members']) is dict and len(row['members']) <= 128)
    for key, role in row['members'].items():
        token(key)
        require(role in ROLES)
    require(not row['visible'] or row['members'] or not row['complete'])


def plan(rows):
    """Reduce an append-only course of observations. No clock, path, PID, or action grant."""
    require(type(rows) is list and len(rows) <= 128)
    state, reason, last, empty = 'identify', 'new', -1, None
    previous, seen, retired = {}, {}, set()
    started = surveyed = gap = closing = False
    saw_main = False
    steps = []
    for row in rows:
        frame(row)
        t, event, members = row['ms'], row['event'], row['members']
        require(t >= last and state not in TERMINAL)
        last = t
        window = row['visible']
        roles = set(members.values())
        before = state
        if event == 'login':
            state, reason = 'login', 'human-required'
        elif event in {'timeout', 'unknown', 'task', 'changed'} or not row['complete'] or roles & {'unknown', 'shared'}:
            state, reason = 'stop', event if event in {'timeout', 'task', 'changed'} else 'uncertain'
        elif any(k in seen and seen[k] != role for k, role in members.items()):
            state, reason = 'stop', 'identity-changed'
        elif before == 'identify':
            require(event == 'identity' and not members and not window)
            state, reason = 'baseline', 'identity-checked'
        elif before == 'baseline':
            require(event == 'baseline')
            if 'service' in roles:
                state, reason = 'service', 'protected-service'
            elif members:
                state, reason = 'review', 'preexisting'
                closing = True
            else:
                state, reason = 'start', 'clear-baseline'
        elif (closing and members.keys() - previous.keys()) or members.keys() & retired:
            state, reason = 'reopened', 'new-or-returned'
        elif before == 'start':
            require(event == 'opened')
            if not members:
                state, reason = 'stop', 'no-launch-evidence'
            else:
                started = True
                state, reason = 'inspect', 'observe-window'
        elif not closing:
            require(started)
            saw_main = saw_main or ('main' in roles and window)
            if event == 'gap' and before == 'settings' and not gap:
                gap = True
                state, reason = 'visual', 'bounded-crop'
            elif event == 'window' and before == 'inspect' and window:
                state, reason = 'settings', 'structured-first'
            elif event == 'settings' and before in {'settings', 'visual'} and window and saw_main:
                surveyed = True
                state, reason = 'close', 'settings-observed'
            elif event in {'close', 'native'} and before == 'close':
                closing = True
                state, reason = 'observe', 'exit-requested'
            else:
                state, reason = 'stop', 'insufficient-surface'
        else:
            require(event in {'review', 'sample', 'tray', 'menu', 'native'})
            if not started and event in {'tray', 'menu', 'native'}:
                state, reason = 'stop', 'preexisting-not-owned'
            elif event == 'menu':
                require(before == 'menu' and window)
                state, reason = 'close', 'native-menu-verified'
            elif event == 'tray':
                require(before == 'tray' and members)
                state, reason = 'menu', 'tray-identified'
            elif event == 'native':
                require(before in {'close', 'tray', 'review'})
                state, reason = 'observe', 'native-requested'
            elif event == 'review':
                require(before == 'review')
                state, reason = 'observe', 'external-review'
            elif members:
                empty = None
                if not started:
                    state, reason = 'review', 'preexisting'
                elif roles == {'service'}:
                    state, reason = 'service', 'protected-service'
                elif window or 'widget' in roles or ('main' in roles and reason == 'exit-requested'):
                    state, reason = 'tray', 'seek-native-exit'
                else:
                    state, reason = 'review', 'residual-not-authority'
            elif empty is None:
                empty = t
                state, reason = 'observe', 'first-empty'
            elif t - empty < 5000:
                state, reason = 'observe', 'settling'
            elif not started:
                state, reason = 'start', 'baseline-cleared'
                closing, empty = False, None
            else:
                state, reason = 'candidate', 'two-empty-samples'
        if event not in {'identity', 'baseline'} and closing and members.keys() - previous.keys() and state not in TERMINAL:
            state, reason = 'reopened', 'new-at-exit'
        if 'service' in roles and state not in {'stop', 'login', 'reopened'}:
            state, reason = 'service', 'protected-service'
        if members or event != 'sample':
            empty = None
        retired.update(previous.keys() - members.keys())
        seen.update(members)
        previous = members
        steps.append({'state': state, 'reason': reason, 'count': len(members), 'tool': TOOLS[state]})
    if len(rows) == 128 and state not in TERMINAL:
        state, reason = 'stop', 'budget'
    return dict(state=state, reason=reason, tool=TOOLS[state], terminal=state in TERMINAL,
                action_authorized=False, surveyed=surveyed, steps=steps, digest=digest(rows))


def guard(rows, proposal):
    """A model can abstain. It cannot relax a stop rule, insert parameters, or trigger a tool."""
    expected = plan(rows)
    if not isinstance(proposal, str) or proposal != expected['state']:
        return dict(state='stop', reason='proposal-conflict', tool='research.stop', terminal=True,
                    action_authorized=False, digest=expected['digest'])
    return expected


class Session:
    """In-memory live controller. The trusted host supplies identities and receipts, not the model."""
    EVENTS = {
        'identify': {'identity'}, 'baseline': {'baseline'}, 'start': {'opened'}, 'inspect': {'window'},
        'settings': {'settings', 'gap'}, 'visual': {'settings'}, 'close': {'close', 'native'},
        'observe': {'sample'}, 'tray': {'tray', 'native'}, 'menu': {'menu'}, 'review': {'review'}
    }

    def __init__(self, fingerprint, *, clock=time.monotonic_ns):
        require(isinstance(fingerprint, str) and re.fullmatch('[0-9a-f]{64}', fingerprint))
        self._fingerprint = fingerprint
        self._clock = clock
        self._start = clock()
        self._pending = None
        self._rows = []
        self._halt = None

    def halt(self, reason):
        self._pending = None
        self._halt = reason
        return self.status()

    def status(self):
        if self._pending and self._clock() >= self._pending[1]:
            return self.halt('timeout')
        if self._halt:
            return dict(state='stop', terminal=True, tool='research.stop', reason=self._halt,
                        digest=digest(self._rows), action_authorized=False)
        return plan(self._rows)

    def request(self, suggestion=None):
        result = self.status()
        if result['terminal']:
            return result
        if self._pending:
            return self.halt('outstanding-request')
        if suggestion is not None and guard(self._rows, suggestion)['reason'] == 'proposal-conflict':
            return self.halt('proposal-conflict')
        nonce = secrets.token_hex(16)
        self._pending = nonce, self._clock() + 60_000_000_000, result['state']
        return dict(result, nonce=nonce)

    def receive(self, nonce, fingerprint, observation):
        if self.status()['terminal']:
            return self.status()
        if not self._pending or self._pending[0] != nonce or fingerprint != self._fingerprint:
            return self.halt('receipt-mismatch')
        _, deadline, state = self._pending
        self._pending = None
        try:
            require(type(observation) is dict and 'ms' not in observation)
            now = self._clock()
            require(now < deadline)
            item = dict(observation, ms=(now - self._start) // 1_000_000)
            frame(item)
            require(item['event'] in self.EVENTS[state] | {'timeout', 'unknown', 'task', 'changed', 'login'})
            if state == 'observe' and self._rows and item['ms'] - self._rows[-1]['ms'] > 20000:
                return self.halt('stale-observation')
            item['members'] = item['members'].copy()
            plan(self._rows + [item])
        except (ValueError, TypeError, KeyError):
            return self.halt('bad-receipt')
        self._rows.append(item)
        return self.status()

    def export(self, observations):
        require(self.status()['state'] == 'candidate')
        return dict(candidate(self._rows, observations), fingerprint=self._fingerprint)


class Course:
    """A single trusted host drives the probe. No commands, model-supplied parameters or retries."""
    def __init__(self, probe):
        self.probe = probe
        self.session = probe.begin()
        self.steps = []

    def advance(self, state, event, *, observe=None, idle=None, confirmed=False):
        request = self.session.request(state)
        if request['terminal']:
            return request
        needs_receipt = event not in {'sample', 'window', 'gap'}
        if (event not in Session.EVENTS[state] or
                ((needs_receipt or observe is not None) and idle is not True) or
                (needs_receipt and observe is None and confirmed is not True)):
            return self.session.halt('blocked')
        try:
            if observe is not None and observe() is not True:
                return self.session.halt('unconfirmed')
            sample = self.probe.sample(event)
            del sample['ms']
            result = self.session.receive(request['nonce'], self.probe.fingerprint, sample)
        except Exception:
            self.session.halt('adapter-failed')
            raise
        self.steps.append(dict(tool=request['tool'], event=event, state=result['state'],
                               reason=result['reason'], digest=result['digest'], count=len(sample['members'])))
        return result

    def export(self, edges):
        return dict(self.session.export(edges), steps=[dict(item) for item in self.steps])


def drive(history, observe, *, limit=32):
    """Host-supplied connector. One fresh observation per turn, never retry an uncertain dispatch."""
    require(type(limit) is int and 1 <= limit <= 128)
    rows = json.loads(json.dumps(history))
    for _ in range(limit):
        decision = plan(rows)
        if decision['terminal']:
            break
        receipt = observe(decision['tool'], decision['digest'])
        if receipt is None:
            return dict(history=rows, decision=decision, paused=True)
        require(type(receipt) is dict and set(receipt) == {'previous', 'frame'} and receipt['previous'] == decision['digest'])
        rows.append(receipt['frame'])
    result = plan(rows)
    return dict(history=rows, decision=result, paused=not result['terminal'])


def surface(observations):
    """Compile reviewed page-to-page observations. No coordinates or raw UI dumps."""
    require(type(observations) is list and 0 < len(observations) <= 96)
    pages = {}
    for row in observations:
        require(type(row) is list and len(row) == 7)
        src, recognize, route, kind, locator, dst, target = row
        for value in (src, route, dst):
            token(value)
        require(kind in {'open', 'hover', 'inspect', 'native-close', 'native-exit', 'context-menu', 'confirm'})
        for text in (recognize, locator, target):
            require(isinstance(text, str) and text.isprintable() and 0 < len(text.strip()) <= 160)
        require(src == 'main' or src in pages)
        for key, label in ((src, recognize), (dst, target)):
            page = pages.setdefault(key, dict(recognize=label, routes={}))
            require(label == page['recognize'])
        edges = pages[src]['routes']
        edge = dict(kind=kind, locator=locator, expect=dst, evidence='observed')
        require(route not in edges or edges[route] == edge)
        edges[route] = edge
    return dict(schema='btm-ui-map-1', authority='observation-only', entry='main', pages=pages)


def candidate(rows, observations):
    result = plan(rows)
    require(result['state'] == 'candidate' and result['surveyed'])
    graph = surface(observations)
    edges = [r for p in graph['pages'].values() for r in p['routes'].values()]
    events = {r['event'] for r in rows}
    require(any(r['expect'] == 'settings' and r['kind'] in {'open', 'inspect'} for r in edges))
    require(any(r['kind'] in {'native-close', 'native-exit'} for r in edges))
    for kind, required in [('native-close', 'close'), ('native-exit', 'native'), ('context-menu', 'menu')]:
        require(not any(r['kind'] == kind for r in edges) or required in events)
    return dict(schema='research-candidate-1', decision=result, graph=graph,
                evidence=digest([rows, observations]), review_required=True, action_authorized=False)


def main():
    try:
        item = decode(sys.stdin.buffer.read(MAX_BYTES + 1))
        if sys.argv[1:] == ['--candidate']:
            require(set(item) == {'history', 'observations'})
            result = candidate(item['history'], item['observations'])
        else:
            require(not sys.argv[1:])
            result = plan(item)
        print(json.dumps(result, sort_keys=True))
        return 0
    except (TypeError, ValueError, RecursionError, KeyError):
        print('{"state":"invalid","action_authorized":false}')
        return 2


if __name__ == '__main__':
    sys.exit(main())
