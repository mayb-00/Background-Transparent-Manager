import json
import unittest
from tools.setting_trial import SettingTrial, assess


class Fixture:
    def __init__(self, fault=None):
        self.fault = fault
        self.values = [0, 0, 0]
        self.writes = self.restores = 0

    def read(self):
        return (*self.values, self.values[2])

    def change(self, index):
        self.writes += 1
        self.values[index] ^= 1
        if self.fault == 'change':
            raise OSError

    def reopen(self):
        if self.fault == 'restart' and any(self.values):
            raise OSError

    def restore(self):
        self.restores += 1
        if self.fault == 'restore':
            raise OSError
        self.values = [0, 0, 0]


def request(trial, pick):
    return json.dumps(dict(challenge=trial.report()['challenge'], pick=pick))


class SettingTests(unittest.TestCase):
    def test_transfer(self):
        f = Fixture()
        trial = SettingTrial(f)
        for i in range(3):
            self.assertEqual(trial.respond(request(trial, i)), 'candidate' if i == 2 else 'no-effect-observed')
            self.assertEqual(f.read(), (0, 0, 0, 0))
        self.assertFalse(trial.report()['action_authorized'])
        self.assertEqual(trial.report()['choices'], [])
        self.assertEqual(f.restores, 3)

    def test_errors(self):
        for phase in ('change', 'restart', 'restore'):
            f = Fixture(phase)
            trial = SettingTrial(f)
            with self.assertRaises(OSError):
                trial.respond(request(trial, 2))
            self.assertEqual(f.restores, 1)
            self.assertEqual(trial.report()['state'], 'recovery-unverified' if phase == 'restore' else 'interrupted-restored')
            self.assertIsNone(trial.report()['challenge'])

    def test_interrupted_recovery_keeps_context(self):
        host = Fixture('change')
        def broken():
            raise RuntimeError('rollback')
        host.restore = broken
        trial = SettingTrial(host)
        with self.assertRaises(RuntimeError) as caught:
            trial.respond(request(trial, 0))
        self.assertIsInstance(caught.exception.__context__, OSError)
        self.assertEqual(trial.report()['state'], 'recovery-unverified')

    def test_random_failure_cannot_reopen(self):
        from unittest.mock import patch
        trial = SettingTrial(Fixture())
        with patch('tools.setting_trial.secrets.token_hex', side_effect=OSError), self.assertRaises(OSError):
            trial.respond(request(trial, 0))
        self.assertNotEqual(trial.report()['state'], 'open')
        self.assertIsNone(trial.question()['challenge'])

    def test_competing_replies(self):
        from concurrent.futures import ThreadPoolExecutor
        f = Fixture()
        trial = SettingTrial(f)
        reply = request(trial, 2)
        def deliver(_):
            try:
                return trial.respond(reply)
            except ValueError:
                return 'rejected'
        with ThreadPoolExecutor(4) as pool:
            results = list(pool.map(deliver, range(8)))
        self.assertEqual(results.count('candidate'), 1)
        self.assertEqual(f.writes, 1)
        self.assertEqual(f.restores, 1)

    def test_reject(self):
        for value in [True, False, 3, -1, 0.0, '2', None, [], {}]:
            f = Fixture()
            trial = SettingTrial(f)
            with self.assertRaises(ValueError):
                trial.respond(request(trial, value))
            self.assertEqual(f.writes, 0)
            self.assertIsNone(trial.report()['challenge'])
        f = Fixture()
        trial = SettingTrial(f)
        with self.assertRaises(ValueError):
            trial.respond(request(trial, 2)[:-1] + ',"pick":1}')
        self.assertEqual(f.writes, 0)

    def test_stale_and_stop(self):
        f = Fixture()
        a, b = SettingTrial(f), SettingTrial(f)
        msg = request(a, 1)
        with self.assertRaises(ValueError):
            b.respond(msg)
        a.respond(msg)
        with self.assertRaises(ValueError):
            a.respond(msg)
        c = SettingTrial(f)
        self.assertEqual(c.respond(request(c, 'stop')), 'stopped')
        self.assertEqual(f.writes, 1)
        d = SettingTrial(f)
        f.values[0] = 1
        self.assertEqual(d.respond(request(d, 0)), 'baseline-unverified')
        self.assertEqual(f.restores, 1)

    def test_recovery_precedes_effect(self):
        a, b = (0, 0, 0, 1), (0, 1, 0, 0)
        for frames, result in [([a,b,b,a,b], 'recovery-unverified'),
                               ([a,b,a,a,a], 'inconsistent-setting'),
                               ([a,b,(0,1,0,1),a,a], 'delayed-or-unstable'),
                               ([a,b,b,a,a], 'candidate')]:
            self.assertEqual(assess(1, frames), result)
        with self.assertRaises(ValueError):
            assess(1, [a, b, b, a, (0, 0, 0, True)])
