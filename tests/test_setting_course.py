import json
import pyexpat
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest
from tools import setting_course as c


class CourseTests(unittest.TestCase):
    def setUp(self):
        temp = TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.m = dict(name='Player', version='1', image='1' * 64, topic='Startup', wish='开机启动',
                      sources=[dict(kind='dictionary', terms=['Start'])])
        self.save('study.json', self.m)
        self.save('0.first', {'Login': 'Start at login', 'Other': 'Start playback'})
        self.save('0.second', {'Login': '登录时启动', 'Other': '开始播放'})
        c.run(self.root, 'freeze')
        self.frozen = (self.root / 'frozen.json').read_bytes()
        q = json.loads(self.frozen)['question']
        self.pick = next(t['index'] for t in q['choices'] if t['label'] == '登录时启动')
        self.challenge = q['challenge']
        self.save('a.json', self.member('alpha', 1, self.pick))
        self.save('b.json', self.member('beta', 2, self.pick))

    def save(self, file, value):
        (self.root / file).write_bytes(c.sd.encode(value))

    def member(self, role, pid, pick):
        return dict(role=role, pid=pid, model='gpt-6.3-astra', provider='openai', ok=True,
                    tools=0, rc=0, thinking='medium', stop='stop', reply=json.dumps(dict(challenge=self.challenge, pick=pick)))

    def auto_directory(self):
        static = self.root / 'ui'
        static.mkdir()
        for lang, text in [('english', 'Run on startup'), ('schinese', '开机时运行')]:
            (static / ('menu_' + lang + '.json')).write_bytes(c.sd.encode({'one': text}))
        job = self.root / 'auto'
        job.mkdir()
        (job / 'study.json').write_bytes(c.sd.encode({k: v for k, v in self.m.items() if k != 'sources'}))
        return job, static

    def test_auto_dictionary_only(self):
        job, static = self.auto_directory()
        c.run(job, 'freeze', resources=static)
        q = c.load((job / 'frozen.json').read_bytes())['question']
        self.assertEqual([('开机时运行', None)], [(r['label'], r['page']) for r in q['choices']])
        self.challenge = q['challenge']
        for i, role in enumerate(('a', 'b'), 1):
            (job / (role + '.json')).write_bytes(c.sd.encode(self.member(role, i, q['choices'][0]['index'])))
        digest = c.run(job, 'review', resources=static)
        c.run(job, 'export', digest, static)
        fact, = c.load((job / 'facts.json').read_bytes())
        self.assertEqual('Dictionary', fact['Source'])
        self.assertIn('开机时运行', fact['Finding'])

    def test_auto_directory_without_page_or_dictionary_terms(self):
        job, static = self.auto_directory()
        (static / 'panel.xml').write_bytes(b'<Page><CheckBox Text="Start" /></Page>')
        if pyexpat.version_info < (2, 7, 2):
            with self.assertRaises(ValueError):
                c.run(job, 'freeze', resources=static)
            self.assertFalse((job / 'frozen.json').exists())
            return
        c.run(job, 'freeze', resources=static)
        q = c.load((job / 'frozen.json').read_bytes())['question']
        self.challenge = q['challenge']
        self.assertEqual({'Start', '开机时运行'}, {row['label'] for row in q['choices']})
        self.assertTrue(all(r['page'] is None for r in q['choices']))
        pick = next(row['index'] for row in q['choices'] if row['label'] == 'Start')
        for i, role in enumerate(('a', 'b'), 1):
            (job / (role + '.json')).write_bytes(c.sd.encode(self.member(role, i, pick)))
        digest = c.run(job, 'review', resources=static)
        file = static / 'panel.xml'
        original = file.read_bytes()
        file.write_bytes(original + b' ')
        with self.assertRaises(ValueError):
            c.run(job, 'export', digest, static)
        file.write_bytes(original)
        (static / 'another.xml').write_bytes(b'<Page/>')
        with self.assertRaises(ValueError):
            c.run(job, 'export', digest, static)
        (static / 'another.xml').unlink()
        c.run(job, 'export', digest, static)
        fact, = c.load((job / 'facts.json').read_bytes())
        self.assertEqual('Layout', fact['Source'])
        self.assertNotIn('panel', fact['Finding'])

    def test_round_trip(self):
        digest = c.run(self.root, 'review')
        self.assertFalse((self.root / 'facts.json').exists())
        with self.assertRaises(ValueError):
            c.run(self.root, 'export', '0'*64)
        c.run(self.root, 'export', digest)
        fact, = json.loads((self.root / 'facts.json').read_bytes())
        self.assertEqual('Dictionary', fact['Source'])
        self.assertIn('登录时启动', fact['Finding'])
        self.assertNotIn('role', fact)
        with self.assertRaises(FileExistsError):
            c.run(self.root, 'export', digest)

    def test_answers(self):
        for change in [dict(pid=1), dict(role='alpha'), dict(rc=False), dict(tools=1), dict(provider='other'),
                       dict(reply='{"challenge":"stale","pick":0}'), dict(reply=self.member('x', 2, True)['reply'])]:
            self.save('b.json', {**self.member('beta', 2, self.pick), **change})
            with self.assertRaises(ValueError):
                c.run(self.root, 'review')
        self.save('b.json', self.member('beta', 2, 'stop'))
        digest = c.run(self.root, 'review')
        with self.assertRaises(ValueError):
            c.run(self.root, 'export', digest)
        self.assertFalse((self.root / 'facts.json').exists())

    def test_change_after_review(self):
        digest = c.run(self.root, 'review')
        for filename, obj in [('study.json', {**self.m, 'image': '2'*64}), ('a.json', self.member('other', 3, self.pick)),
                              ('0.first', {'Login': 'Start'}), ('candidate.json', {}),
                              ('frozen.json', {**json.loads(self.frozen), 'nonce': '3'*32})]:
            original = (self.root / filename).read_bytes()
            self.save(filename, obj)
            with self.assertRaises(ValueError):
                c.run(self.root, 'export', digest)
            (self.root / filename).write_bytes(original)

    def test_freeze_covers_manifest_bytes(self):
        path = self.root / 'study.json'
        path.write_bytes(path.read_bytes() + b' ')
        with self.assertRaises(ValueError):
            c.run(self.root, 'review')

    def test_approval_covers_manifest_bytes(self):
        digest = c.run(self.root, 'review')
        path = self.root / 'study.json'
        path.write_bytes(path.read_bytes() + b' ')
        with self.assertRaises(ValueError):
            c.run(self.root, 'export', digest)

    def test_display_text_only(self):
        for label in ('<tag>', 'line\nwrap', '\u202eoverride', 'url://example'):
            self.save('0.second', {'Login': label})
            _, options, _ = c.material(self.root)
            self.assertEqual([], options)
        self.save('0.second', {'Login': 'A & B'})
        _, options, _ = c.material(self.root)
        self.assertEqual('A & B', options[0]['label'])

    def test_duplicate_labels(self):
        self.save('0.second', {'Login': '登录时启动', 'Other': '登录时启动'})
        snapshot, _, _ = c.prepare(self.root, '1'*32)
        self.challenge = snapshot['question']['challenge']
        replies = [c.sd.encode(self.member(name, pid, 0)) for pid, name in enumerate(['alpha', 'beta'], 1)]
        packet = c.assess(self.root, c.sd.encode(snapshot), replies)
        self.assertIsNone(packet['fact'])
        self.assertFalse(packet['action_authorized'])
