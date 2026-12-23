import json
import subprocess
import sys
import unittest
from pathlib import Path

from tools.acceptance import evaluate


def pair():
    return dict(isolated=True, matched_conditions=True, complete=True, exit_verified=True,
                attribution_verified=True, security_healthy=True, normal_use=True,
                unrelated_untouched=True, rollback_verified=True,
                baseline=dict(unwanted_survivors=3, promotional_windows=2,
                              unrequested_downloads=1, unrequested_installs=1),
                managed=dict(unwanted_survivors=0, promotional_windows=0,
                             unrequested_downloads=0, unrequested_installs=0))


def trial():
    return dict(schema=1, kind='synthetic', pairs=[pair(), pair(), pair()])


class AcceptanceTests(unittest.TestCase):
    def test_cannot_award_real_pass_from_counts(self):
        data = trial()
        self.assertEqual('synthetic-only', evaluate(data)['status'])
        data['kind'] = 'isolated'
        self.assertEqual('review-required', evaluate(data)['status'])

    def test_no_baseline_event_is_not_prevention(self):
        for key in pair()['baseline']:
            data = trial()
            data['pairs'][1]['baseline'][key] = 0
            self.assertEqual([key], evaluate(data)['missing'])
            data['pairs'][1]['managed'][key] = 1
            self.assertEqual('failed', evaluate(data)['status'])

    def test_every_guard_can_veto_and_unknown_is_not_true(self):
        for key in pair().keys() - {'baseline', 'managed'}:
            data = trial()
            data['pairs'][0][key] = False
            self.assertEqual([key], evaluate(data)['failed'])
            data['pairs'][0][key] = None
            self.assertEqual('incomplete', evaluate(data)['status'])

    def test_bad_counts_and_unknowns(self):
        for value in (-1, 1.5, True, '0', 1000001):
            data = trial()
            data['pairs'][0]['managed']['promotional_windows'] = value
            with self.assertRaises(ValueError):
                evaluate(data)
        data = trial()
        data['pairs'][0]['managed']['unrequested_downloads'] = None
        self.assertEqual('incomplete', evaluate(data)['status'])

    def test_reject_without_echo(self):
        tool = Path(__file__).resolve().parents[1] / 'tools' / 'acceptance.py'
        good = json.dumps(trial()).encode()
        for raw in (good.replace(b'{', b'{"schema":1,', 1), good.replace(b'{', b'{"path":"private",', 1),
                    good + b' ' * 32768, b'\xff'):
            r = subprocess.run([sys.executable, tool], input=raw, capture_output=True, timeout=8)
            self.assertEqual((2, b'{"status":"invalid"}', b''), (r.returncode, r.stdout.strip(), r.stderr))
