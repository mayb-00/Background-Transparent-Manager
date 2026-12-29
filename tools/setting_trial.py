"""Closed-menu experiments for trusted, disposable synthetic fixtures only.

A controller owns one fixture exclusively. No paths, commands or real application
adapters are accepted from the model. A fixture supplies read(), change(index),
reopen() and restore(); only the host holds the exact rollback image.
"""
import json
import secrets
from threading import Lock


def sample(value):
    # Three saved binary controls followed by one independently observed effect.
    if type(value) is not tuple or len(value) != 4 or any(type(x) is not int or x not in (0, 1) for x in value):
        raise ValueError('invalid observation')
    return value


def assess(index, frames):
    if type(index) is not int or index not in range(3) or len(frames) != 5:
        raise ValueError('invalid trial')
    a, b, restart, undo, final = map(sample, frames)
    if a != undo or a != final:
        return 'recovery-unverified'
    expected = list(a[:3])
    expected[index] ^= 1
    if b[:3] != tuple(expected) or restart[:3] != tuple(expected):
        return 'inconsistent-setting'
    if b[-1] != restart[-1]:
        return 'delayed-or-unstable'
    return 'candidate' if restart[-1] != a[-1] else 'no-effect-observed'


class SettingTrial:
    def __init__(self, fixture):
        self._host = fixture
        self._lock = Lock()
        self._base = sample(fixture.read())
        self._remaining = {0, 1, 2}
        self._challenge = secrets.token_hex(12)
        self._history = []
        self._state = 'open'

    def report(self):
        with self._lock:
            return dict(state=self._state, challenge=self._challenge, baseline=self._base,
                        choices=sorted(self._remaining) if self._challenge else [],
                        trials=tuple(self._history), scope='synthetic', review_required=True,
                        action_authorized=False, training='hold')

    def question(self):
        # A selection is a research question for a disposable fixture, not
        # approval to change anything in an installed application.
        result = self.report()
        return {key: result[key] for key in ('scope', 'challenge', 'baseline', 'choices', 'trials')}

    def respond(self, raw):
        with self._lock:
            if not self._challenge:
                raise ValueError('closed')
            token, self._challenge = self._challenge, None
            self._state = 'rejected'
            if type(raw) is not str or len(raw) > 128:
                raise ValueError('invalid choice')
            pairs = json.loads(raw, object_pairs_hook=tuple)
            if type(pairs) is not tuple or len(pairs) != 2 or {k for k, _ in pairs} != {'challenge', 'pick'}:
                raise ValueError('wrong fields')
            request = dict(pairs)
            pick = request['pick']
            if request['challenge'] != token:
                raise ValueError('wrong session')
            if pick == 'stop':
                self._state = 'stopped'
                return self._state
            if type(pick) is not int or pick not in self._remaining:
                raise ValueError('invalid choice')
            self._remaining.remove(pick)
            self._state = 'baseline-unverified'
            a = sample(self._host.read())
            if a != self._base:
                return self._state
            self._state = 'recovery-unverified'
            try:
                self._host.change(pick)
                b = sample(self._host.read())
                self._host.reopen()
                restart = sample(self._host.read())
            finally:
                self._host.restore()
                undo = sample(self._host.read())
                self._host.reopen()
                final = sample(self._host.read())
                if undo == final == a:
                    self._state = 'interrupted-restored'
            frames = (a, b, restart, undo, final)
            verdict = assess(pick, frames)
            self._history.append((pick, verdict, frames))
            self._state = verdict
            if verdict == 'no-effect-observed' and self._remaining:
                self._challenge = secrets.token_hex(12)
                self._state = 'open'
            return verdict
