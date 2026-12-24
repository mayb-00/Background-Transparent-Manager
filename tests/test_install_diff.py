import copy
import itertools
import json
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest

from tools.install_diff import CATEGORIES, STAGES, compare

ROOT = Path(__file__).resolve().parents[1]
SCRIPT = ROOT / 'tools/install_diff.py'


def frame(stage, *rows):
    items = {k: [] for k in CATEGORIES}
    items['tasks'] = [[k * 64, v * 64] for k, v in rows]
    return dict(schema=1, stage=stage, scope='a' * 64, kind='synthetic', items=items)


def cli(data):
    return subprocess.run([sys.executable, str(SCRIPT)], input=data, capture_output=True, timeout=15)


class InstallDiffTests(unittest.TestCase):
    def test_inventory_not_count_subtraction(self):
        a = frame('before', '11', '22', '33')
        b = frame('installed', '33', '12', '44')
        report = compare([a, b])
        self.assertEqual(report['transitions'][0]['counts']['tasks'], dict(added=1, changed=1, removed=1))
        self.assertNotIn('a' * 64, json.dumps(report))
        self.assertNotIn('1' * 64, json.dumps(report))

    def test_missing_category_is_not_empty_or_restored(self):
        frames = [frame(s, '11') for s in STAGES]
        frames[2]['items']['tasks'] = None
        result = compare(frames)
        self.assertEqual('partial', result['status'])
        self.assertIsNone(result['since_install']['tasks'])
        self.assertIsNotNone(result['since_install']['services'])
        self.assertEqual([False, True, True, False], [x['counts']['tasks'] is None for x in result['transitions']])

    def test_skipped_open_is_no_start_claim(self):
        result = compare([frame('before'), frame('installed', '11'), frame('exited', '11')])
        self.assertEqual(result['skipped'], ['opened'])
        self.assertTrue(all(v is None for v in result['since_install'].values()))

    def test_all_one_entry_histories(self):
        for states in itertools.product(range(3), repeat=5):
            frames = [frame(s, *(['1' + str(v)] if v else [])) for s, v in zip(STAGES, states)]
            actual = compare(frames)['since_install']['tasks']
            new = not states[0] and bool(states[1])
            self.assertEqual(actual, dict(installation_additions=int(new),
                                         still_seen=int(new and all(states[2:])),
                                         unchanged_throughout=int(new and len(set(states[1:])) == 1),
                                         returned_at_end=int(new and bool(states[4]) and not all(states[2:4])),
                                         absent_at_end=int(new and not states[4]),
                                         first_seen_later=int(not any(states[:2]) and any(states[2:]))), states)

    def test_cross_trial_schema_kind_order_duplicates_and_unknown_fields(self):
        first = frame('before')
        for patch in (dict(scope='b' * 64), dict(kind='guest'), dict(stage='before'), dict(stage='opened'),
                      dict(schema=True), dict(extra='unexpected'), dict(items={}), dict(scope='a' * 64 + '\n')):
            with self.assertRaises(ValueError):
                compare([first, dict(frame('installed'), **patch)])
        for rows in (['11', '12'], ['gg'], ['11'] * 4097):
            with self.assertRaises(ValueError):
                compare([first, frame('installed', *rows)])

    def test_no_partial_results_or_raw_errors(self):
        a = json.dumps(frame('before')).encode() + b'\n'
        b = json.dumps(frame('installed')).encode() + b'\n'
        for raw in [a + b[:-1], a + b.replace(b'{', b'{"schema":1,', 1), a + b + b'private\n',
                    a + b'[' * 2000 + b'\n', a + b' ' * (4 * 1024 * 1024) + b'\n']:
            result = cli(raw)
            self.assertEqual(result.returncode, 2)
            self.assertEqual(result.stderr, b'')
            self.assertEqual(json.loads(result.stdout), {'status': 'invalid'})

    def test_two_sided_summary_does_not_mutate_evidence(self):
        frames = [frame(s, '11') for s in STAGES]
        original = copy.deepcopy(frames)
        self.assertEqual(compare(frames)['status'], 'review-only')
        self.assertEqual(original, frames)

    @unittest.skipUnless(sys.platform == 'win32', 'Windows PowerShell')
    def test_local_synthetic_fixture_and_duplicate_stage(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            ps = root / 'install-sample.ps1'
            shutil.copyfile(ROOT / 'tools' / ps.name, ps)
            args = ['powershell.exe', '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', str(ps)]

            def capture(stage, *options, kind='synthetic'):
                return subprocess.run(args + ['-Kind', kind, '-Trial', 'test01', '-Stage', stage, *options],
                                      capture_output=True, timeout=20)

            self.assertNotEqual(capture('before', kind='guest').returncode, 0)
            self.assertNotEqual(capture('before', '-IsolatedGuest').returncode, 0)
            self.assertFalse(list(root.glob('*.key')))
            a = capture('before')
            self.assertEqual(a.returncode, 0, a.stderr)
            first = root / 'sample-test01-before.jsonl'
            before = first.read_bytes()
            self.assertNotEqual(capture('before').returncode, 0)
            self.assertNotEqual(capture('opened').returncode, 0)
            self.assertFalse((root / 'sample-test01-opened.jsonl').exists())
            self.assertEqual(first.read_bytes(), before)
            app = root / 'sample-program'
            app.mkdir()
            (app / 'not-a-real-program.dll').write_bytes(b'fixture')
            (app / 'ignored.txt').write_text('not collected')
            installed = capture('installed')
            self.assertEqual(installed.returncode, 0, installed.stderr)
            after = (root / 'sample-test01-installed.jsonl').read_bytes()
            self.assertNotIn(b'not-a-real', after)
            self.assertNotIn(b'fixture', after)
            result = cli(before + after)
            self.assertEqual(result.returncode, 0, result.stderr)
            counts = json.loads(result.stdout)['transitions'][0]['counts']
            self.assertEqual([counts[k]['added'] for k in CATEGORIES], [1, 0, 1, 0, 1, 0, 1])
            (root / 'sample-test01-installed.jsonl').write_bytes(after[:-1])
            self.assertNotEqual(capture('opened').returncode, 0)
            self.assertFalse((root / 'sample-test01-opened.jsonl').exists())
