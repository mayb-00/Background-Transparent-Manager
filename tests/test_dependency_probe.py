import json
import subprocess
import sys
import unittest
from pathlib import Path

from tools.dependency_probe import analyze, GUARDS, natural


def run(number, optional=True):
    frames = []
    for i, phase in enumerate((0, 0, 1, 2, 2, 3, 3)):
        members = [[1, 1, 0], [2, 2, 1]]
        if phase == 1:
            members.append([3, 3, 0])
        if phase >= 2:
            members.extend([[4, 4, 0], [5, 2, 4]])
            if optional:
                members.append([6, 5, 4])
        frames.append([i * 5000, phase, members])
    return dict(id=number, scope=7, complete=True, success=True, frames=frames)


def case():
    return dict(schema=1, kind='synthetic', scope=7, protected=[1], runs=[run(1), run(2, False), run(3)],
                contrast=dict(target=5, **dict.fromkeys(GUARDS, True)))


class DependencyProbeTests(unittest.TestCase):
    def test_groups_split_by_parent_but_absence_never_by_parent(self):
        report = analyze(case())
        self.assertEqual('synthetic-only', report['status'])
        self.assertIn([2, 1, 0, 3, True, 1], report['trials'][0]['groups'])
        self.assertIn([2, 4, 2, 3, True, 1], report['trials'][0]['groups'])
        protected, worker, launcher, runtime, addon = report['components']
        self.assertEqual('protect', protected['next'])
        self.assertEqual((1, 1, 2, 2), worker['distinct_by_phase'][0])
        self.assertEqual('always-preexisting', worker['signal'])
        self.assertEqual('not-seen-during-use', launcher['signal'])
        self.assertEqual('not-seen-in-baseline', runtime['signal'])
        self.assertEqual('not-seen-through-use', addon['signal'])

    def test_one_passive_question_can_cover_multiple_components_without_batch_changes(self):
        data = case()
        data['contrast'] = None
        data['runs'] = data['runs'][:1]
        result = analyze(data)
        self.assertEqual([4, 5], result['questions']['seek-matched-absence'])
        self.assertNotIn(1, sum(result['questions'].values(), []))
        self.assertEqual('observation-only', result['status'])

    def test_unknown_and_failed_tasks_never_count_as_counterexamples(self):
        for value, status in [(False, 'stop-review'), (None, 'incomplete')]:
            for field in GUARDS | {'success'}:
                data = case()
                (data['runs'][1] if field == 'success' else data['contrast'])[field] = value
                self.assertEqual(status, analyze(data)['status'])

    def test_only_isolated_absence_review_no_permission(self):
        data = case()
        data['kind'] = 'isolated'
        self.assertEqual('absence-review', analyze(data)['status'])
        data['kind'] = 'natural'
        with self.assertRaises(ValueError):
            analyze(data)
        data['contrast'] = None
        self.assertEqual('observation-only', analyze(data)['status'])

    def test_prelaunch_and_runtime_are_separate_questions(self):
        data = case()
        data['kind'] = 'isolated'
        data['runs'][1] = run(2)
        for i in (0, 2):
            for frame in data['runs'][i]['frames'][:3]:
                frame[2].append([6, 5, 4])
        self.assertEqual('on-demand-review', analyze(data)['status'])
        data['runs'][1]['success'] = False
        self.assertEqual('stop-review', analyze(data)['status'])

    def test_real_child_processes_logical_sampling_clock(self):
        # Identical executable; the task needs a reply from only one of its two workers.
        def trial(n, without):
            frames, workers = [], {}
            program = 'import sys; print(sys.stdin.readline().strip()[::-1])'
            try:
                for i, phase in enumerate((0, 0, 1, 2, 2, 3, 3)):
                    if phase == 1:
                        for k in (1, 2):
                            if k != without:
                                workers[k] = subprocess.Popen([sys.executable, '-I', '-S', '-c', program],
                                                              stdin=subprocess.PIPE, stdout=subprocess.PIPE)
                    if i == 5:
                        replies = {}
                        for key, child in workers.items():
                            replies[key] = child.communicate(b'abc', timeout=10)[0].strip()
                            self.assertEqual(b'cba', replies[key])
                            self.assertEqual(0, child.returncode)
                    members = [[k, k, 0] for k, child in workers.items() if child.poll() is None]
                    frames.append([i * 5000, phase, members])
                return dict(id=n, scope=7, complete=True, success=replies.get(1) == b'cba', frames=frames)
            finally:
                for child in workers.values():
                    if child.poll() is None:
                        child.communicate(timeout=10)

        data = case()
        data['protected'] = []
        for target, status in ((2, 'synthetic-only'), (1, 'stop-review')):
            data['contrast']['target'] = target
            data['runs'] = [trial(1, None), trial(2, target), trial(3, None)]
            self.assertEqual(status, analyze(data)['status'])

    def test_changed_parent_or_return_or_target_in_launch_phase_is_inconclusive(self):
        for change in ('parent', 'present', 'restore', 'returned'):
            data = case()
            frames = data['runs'][1]['frames']
            if change == 'parent':
                for _, _, members in frames:
                    members[1][2] = 0
            elif change == 'present':
                frames[2][2].append([7, 5, 0])
            elif change == 'restore':
                data['runs'][2]['frames'][-1][2].pop()
            else:
                frames[-1][2][1][0] = 9
            self.assertEqual('inconclusive', analyze(data)['status'])

    def test_no_merging_versions_sessions_or_protected_components(self):
        for k, v in [('scope', 8), ('id', 1), ('complete', False), ('success', 1)]:
            data = case()
            data['runs'][1][k] = v
            with self.assertRaises(ValueError):
                analyze(data)
        data = case()
        data['protected'].append(5)
        with self.assertRaises(ValueError):
            analyze(data)

    def test_duplicate_identity_reuse_and_gaps_rejected(self):
        data = case()
        data['runs'][1]['frames'][2][1] = 2
        self.assertEqual('incomplete', analyze(data)['status'])
        for i, position, value in [(1, 0, 0), (1, 0, 22000), (2, 1, 3), (4, 1, 3),
                                   (2, 2, []), (1, 2, [[1, 2, 0]]), (1, 2, [[1, 1, 0]] * 2),
                                   (1, 2, [[True, 1, 0]]), (1, 2, [[1, 'name', 0]])]:
            data = case()
            data['runs'][0]['frames'][i][position] = value
            with self.assertRaises(ValueError):
                analyze(data)

    def test_late_exit_and_replacement_not_continuity(self):
        data = case()
        data['contrast'] = None
        data['runs'][0]['frames'][-1][2][-1][0] = 7
        groups = analyze(data)['trials'][0]['groups']
        self.assertIn([5, 4, 2, 3, False, 1], groups)
        self.assertIn([5, 4, 3, 3, True, 1], groups)

    def test_one_segment_without_arrival_cannot_infer_absence(self):
        samples = [[i * 5000, [[1, 1, 0, False]] + ([[2, 2, 0, 2 <= i < 4]] if i >= 2 else [])]
                   for i in range(6)]
        data = natural(samples, 2)
        report = analyze(data)
        self.assertEqual((1, None, 1, 1), report['components'][0]['distinct_by_phase'][0])
        self.assertEqual('verify-task', report['components'][0]['signal'])
        data['runs'][0]['success'] = True
        self.assertEqual('arrival-unobserved', analyze(data)['components'][0]['signal'])
        samples[-1][1][-1][-1] = True
        with self.assertRaises(ValueError):
            natural(samples, 2)

    def test_automatic_phases_distinguish_hidden_engine_from_exited_anchor(self):
        for retained in (True, False):
            samples = [[i * 5000, [[2, 2, 0, 3 <= i < 5]] if i >= 2 and (retained or i < 5) else []]
                       for i in range(7)]
            report = analyze(natural(samples, 2))
            self.assertEqual([[2, 0, 1, 3 if retained else 2, retained, 1]], report['trials'][0]['groups'])
            samples[3][1][0][0] = 3
            with self.assertRaises(ValueError):
                natural(samples, 2)

    def test_cli_rejects_unknown_text_duplicate_fields_and_oversize(self):
        tool = Path(__file__).resolve().parents[1] / 'tools' / 'dependency_probe.py'
        for payload in [b'{"schema":1,"schema":1}', b'x' * 2097153,
                        json.dumps(dict(case(), private='test-private')).encode()]:
            result = subprocess.run([sys.executable, tool], input=payload, capture_output=True, timeout=10)
            self.assertEqual(2, result.returncode)
            self.assertEqual({'status': 'invalid'}, json.loads(result.stdout))
            self.assertFalse(result.stderr)
