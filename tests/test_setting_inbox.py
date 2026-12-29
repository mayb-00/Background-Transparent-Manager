import json
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest

from tools import setting_course as course
from tools.setting_inbox import collect


class InboxTests(unittest.TestCase):
    def setUp(self):
        temp = TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        root = Path(temp.name)
        self.folder = root / 'deliver'
        self.folder.mkdir()
        study = dict(name='Player', version='1', image='1' * 64, topic='Startup', wish='启动',
                     sources=[dict(kind='dictionary', terms=['Start'])])
        for name, data in [('study.json', study), ('0.first', {'Login': 'Start at login'}),
                           ('0.second', {'Login': '登录时启动'})]:
            (root / name).write_bytes(course.sd.encode(data))
        self.deliver(2)

    def deliver(self, count):
        self.snapshots = [course.prepare(self.folder.parent, str(i) * 32)[0] for i in range(count)]
        for i in reversed(range(count)):
            challenge = self.snapshots[i]['question']['challenge']
            for side, pick, pid in [('b', 'stop', 2), ('a', 0, 1)]:
                role = f'job-{i}{side}'
                receipt = dict(role=role, pid=2*i + pid, profile='text', provider='openai',
                               model='gpt-6.3-astra', thinking='medium', tools=0, rc=0, ok=True,
                               stop='stop', reply=json.dumps(dict(challenge=challenge, pick=pick)))
                self.path(role).write_bytes(json.dumps(receipt, indent=2).encode() + b'\n')

    def path(self, role):
        return self.folder / (role + '.json')

    def reject(self):
        with self.assertRaises(ValueError):
            collect(self.folder, 'job-', self.snapshots)

    def test_order_bytes_and_no_changes(self):
        def contents():
            return {p.name: p.read_bytes() for p in self.folder.iterdir()}
        (self.folder / 'notes.txt').write_bytes(b'ignored')
        before = contents()
        expected = [(before[f'job-{i}a.json'], before[f'job-{i}b.json']) for i in range(2)]
        self.assertEqual(expected, collect(self.folder, 'job-', self.snapshots))
        self.assertEqual(before, contents())

    def test_mixed_challenges_and_foreign_role(self):
        last = self.path('job-1b')
        original = course.load(last.read_bytes())
        other = course.load(self.path('job-0a').read_bytes())
        for change in [dict(reply=other['reply']), dict(role='foreign'), dict(pid=other['pid']),
                       dict(profile='image'), dict(tools=1), dict(reply=original['reply'][:-1] + ',"pick":0}')]:
            with self.subTest(change=change):
                last.write_bytes(course.sd.encode({**original, **change}))
                self.reject()

    def test_reject_low_thinking(self):
        path = self.path('job-1b')
        receipt = course.load(path.read_bytes())
        receipt['thinking'] = 'low'
        path.write_bytes(course.sd.encode(receipt))
        self.reject()

    def test_duplicate_outer_key(self):
        path = self.path('job-0a')
        path.write_bytes(b'{"profile":"text",' + path.read_bytes()[1:])
        self.reject()

    def test_exact_json_set(self):
        extra = self.folder / 'extra.JSON'
        extra.write_bytes(b'{}')
        self.reject()
        extra.unlink()
        self.path('job-1a').unlink()
        self.reject()

    def test_repeated_challenge_even_with_matching_replies(self):
        self.snapshots[1] = self.snapshots[0]
        for side in 'ab':
            path = self.path('job-1' + side)
            receipt = course.load(path.read_bytes())
            receipt['reply'] = course.load(self.path('job-0' + side).read_bytes())['reply']
            path.write_bytes(course.sd.encode(receipt))
        self.reject()

    def test_batch_bounds(self):
        for path in self.folder.iterdir():
            path.unlink()
        self.snapshots = []
        self.reject()
        for count in (1, 8):
            self.deliver(count)
            self.assertEqual(count, len(collect(self.folder, 'job-', self.snapshots)))
        self.deliver(9)
        self.reject()
