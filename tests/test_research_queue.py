import unittest
from unittest.mock import patch
import json
from pathlib import Path
import sys
import tempfile
import subprocess

from test_field_course import example

from tools import field_course as c
from tools.research_queue import choose


def stopped(name, reason, binding='a'):
    course = c.FieldCourse(name, binding * 64)
    course.add('baseline', dict(id=name, count=0, current=True))
    course.add('stop', reason)
    packet, anchor = course.freeze()
    return [packet], {name: dict(anchor=anchor, binding=binding * 64)}


class QueueTests(unittest.TestCase):
    def test_freeze_repeat_skip_and_new_evidence(self):
        a, x = stopped('paper', 'timeout')
        b, y = stopped('paper', 'uncertain')
        one = choose([a], [x], [])
        self.assertFalse(one['action_authorized'])
        self.assertEqual(one['next']['method'], 'incomplete-replay')
        receipts = choose([a], [x], [], run=True)['receipts']
        self.assertEqual(receipts[0]['result'], 'verified')
        self.assertIsNone(choose([a], [x], receipts)['next'])
        changed = choose([a, b], [x, y], receipts)
        self.assertEqual(changed, choose([b, a], [y, x], receipts))
        self.assertEqual(changed['stale'], 1)
        self.assertEqual(len(changed['next']['sources']), 2)
        with self.assertRaises(ValueError):
            choose([a], [x], receipts + receipts)
        for change in [dict(checks=True), dict(evidence='0'*64), dict(result='failed')]:
            with self.assertRaises(ValueError):
                choose([a], [x], [dict(receipts[0], **change)])

    def test_hard_boundary_excludes_every_version(self):
        for reason in ('service', 'identity', 'dedicated-residual'):
            a, x = stopped('boat', 'timeout')
            b, y = stopped('boat', reason, 'b')
            report = choose([a, b], [x, y], [])
            self.assertEqual(report['protected']['boat'], [reason])
            self.assertEqual(report['outstanding'], 0)

    def test_interrupted_cli_only_recovers_offline_receipts(self):
        packet, entry = example()
        with tempfile.TemporaryDirectory() as root:
            path = Path(root) / 'verified.json'

            def cli(receipts, *args, expected=0):
                path.write_text(json.dumps(dict(manifests=[dict(paper=entry)], receipts=receipts)), encoding='utf8')
                result = subprocess.run([sys.executable, '-I', str(Path(c.__file__).with_name('research_queue.py')),
                    '--manifest', str(path), *args], input=json.dumps([[packet]]).encode(), capture_output=True, timeout=15)
                self.assertEqual(result.returncode, expected, result.stderr)
                report = json.loads(result.stdout)
                self.assertFalse(report['action_authorized'])
                return report

            plan = cli([])
            self.assertEqual(plan['receipts'], [])
            self.assertEqual(plan['outstanding'], 2)
            full = cli([], '--replay')
            self.assertEqual(full['failed'], 0)
            self.assertEqual(sum(r['checks'] for r in full['receipts']), 6)
            half = full['receipts'][:1]
            self.assertEqual(cli(half)['outstanding'], 1)
            self.assertEqual(cli(half, '--replay'), full)
            for extra in ('handle', 'expires', 'dispatch', 'action_authorized'):
                cli([{**half[0], extra: 1}], '--replay', expected=2)

    def test_failure_interrupts_even_on_resume(self):
        packet, entry = example()
        args = ([[packet]], [dict(paper=entry)])
        with patch('tools.research_queue.replay', side_effect=lambda job, _: dict(job=job['job'],
                result='failed', checks=1, evidence='1'*64)):
            result = choose(*args, [], run=True)
            self.assertEqual(result['failed'], 1)
            self.assertEqual(result['outstanding'], 1)
            self.assertEqual(choose(*args, result['receipts'], run=True), result)

    def test_process_interruption_before_and_after_publication(self):
        packet, entry = example()
        data = json.dumps([[[packet]], [dict(paper=entry)]]).encode()
        worker = '''
import sys, os, json
sys.path.insert(0, sys.argv[1])
import research_queue as queue
link = os.link
def cut(src, dst):
    if sys.argv[3] == 'before': os._exit(81)
    link(src, dst)
    os._exit(82)
queue.os.link = cut
queue.choose(*json.load(sys.stdin), [], run=True, checkpoint=sys.argv[2])
'''
        for phase, code in [('before', 81), ('after', 82)]:
            with tempfile.TemporaryDirectory() as root:
                result = subprocess.run([sys.executable, '-I', '-c', worker, str(Path(c.__file__).parent), root, phase],
                                        input=data, timeout=15)
                self.assertEqual(result.returncode, code)
                prefix = list(Path(root).glob('*.json'))
                self.assertEqual(len(prefix), int(phase == 'after'))
                args = ([[packet]], [dict(paper=entry)], [])
                expected = choose(*args, run=True)
                self.assertEqual(choose(*args, run=True, checkpoint=root), expected)
                with patch('tools.research_queue.os.link', side_effect=AssertionError('republished')):
                    self.assertEqual(choose(*args, run=True, checkpoint=root), expected)
                first, second = sorted(Path(root).glob('*.json'))
                first.write_bytes(second.read_bytes())
                with self.assertRaises(ValueError):
                    choose(*args, run=True, checkpoint=root)
                first.unlink()
                with self.assertRaises(ValueError):
                    choose(*args, run=True, checkpoint=root)

    def test_checkpoint_only_for_explicit_replay_and_same_input(self):
        a, x = stopped('boat', 'timeout')
        b, y = stopped('boat', 'timeout')
        with tempfile.TemporaryDirectory() as root:
            with self.assertRaises(ValueError):
                choose([a], [x], [], checkpoint=root)
            self.assertEqual(list(Path(root).iterdir()), [])
            report = choose([a], [x], [], run=True, checkpoint=root)
            with self.assertRaises(ValueError):
                choose([b], [y], [], run=True, checkpoint=root)
            with self.assertRaises(ValueError):
                choose([a], [x], report['receipts'], run=True, checkpoint=root)
            with patch('tools.research_queue.os.fsync', side_effect=OSError('disk error')):
                with tempfile.TemporaryDirectory() as other, self.assertRaises(OSError):
                    choose([a], [x], [], run=True, checkpoint=other)

    def test_budget_and_failure_stop_before_further_writes(self):
        packet, entry = example()
        args = ([[packet]], [dict(paper=entry)], [])
        with tempfile.TemporaryDirectory() as root:
            with patch('tools.research_queue.MAX_JOBS', 1), self.assertRaises(ValueError):
                choose(*args, run=True, checkpoint=root)
            self.assertEqual(list(Path(root).iterdir()), [])
            with patch('tools.research_queue.replay', side_effect=lambda job, _: dict(
                    job=job['job'], result='failed', checks=1, evidence='1'*64)):
                for _ in range(2):
                    report = choose(*args, run=True, checkpoint=root)
                    self.assertEqual((report['failed'], report['outstanding']), (1, 1))
                    self.assertEqual(len(list(Path(root).glob('*.json'))), 1)
            with self.assertRaises(ValueError):
                choose(*args, run=True, checkpoint=root)

    def test_mixed_scopes_and_bad_inputs(self):
        a, x = stopped('paper', 'task')
        b, y = stopped('boat', 'timeout')
        self.assertEqual(choose([a, b], [x, y], [])['next']['id'], 'boat')
        for batch, manifests in [([a], [y]), ([a, a], [x, x]), ([a], []), ([], [])]:
            with self.assertRaises(ValueError):
                choose(batch, manifests, [])
