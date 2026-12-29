import json
import unittest
from copy import deepcopy
from pathlib import Path
from tempfile import TemporaryDirectory

from tools import setting_course as course
from tools.setting_questions import jobs


def frozen(n=0, labels=('自动启动', '播放')):
    choices = [dict(index=i, label=text, page=None) for i, text in enumerate(labels)]
    return dict(nonce='1'*32, stamp='2'*64,
                question=dict(challenge=f'{n:024x}', wish='自动启动', choices=choices))


class QuestionTests(unittest.TestCase):
    def test_prepare_and_projection(self):
        with TemporaryDirectory() as directory:
            root = Path(directory)
            manifest = dict(name='A+B', version='1', image='f'*64, topic='Startup', wish='启动 a+b',
                            sources=[dict(kind='dictionary', terms=['Start'])])
            for filename, data in [('study.json', manifest), ('0.first', {'key': 'Start'}),
                                   ('0.second', {'key': '启动 A+B'})]:
                (root / filename).write_bytes(course.sd.encode(data))
            snapshot = course.prepare(root, 'a'*32)[0]
        other = frozen(labels=('打开 A+b 和 a+B', 'AAAB'))
        other['question']['choices'][0]['page'] = 'a+B 设置'
        batch = [snapshot, other]
        before = deepcopy(batch)
        tasks = jobs('quiz-', 'A+B', batch)
        self.assertEqual(before, batch)
        self.assertEqual([t['role'] for t in tasks], ['quiz-0a', 'quiz-0b', 'quiz-1a', 'quiz-1b'])
        for i, t in enumerate(tasks):
            self.assertEqual(set(t), {'role', 'profile', 'thinking', 'task'})
            self.assertEqual((t['profile'], t['thinking']), ('text', 'medium'))
            self.assertEqual(t['task'], tasks[i ^ 1]['task'])
            instruction, raw = t['task'].split('\n')
            for token in ('JSON', 'challenge', 'pick', '整数', 'index', '重复', 'stop'):
                self.assertIn(token, instruction)
            self.assertNotIn('a+b', raw.lower())
            expected = deepcopy(batch[i // 2]['question'])
            if i < 2:
                expected['wish'] = expected['choices'][0]['label'] = '启动 ■'
            else:
                expected['choices'][0].update(label='打开 ■ 和 ■', page='■ 设置')
            self.assertEqual(json.loads(raw), expected)

    def test_limits_and_identity(self):
        batch = [frozen(i) for i in range(9)]
        self.assertEqual(len(jobs('x'*38, '名'*80, batch[:8])), 16)
        for bad in ([], batch, [batch[0]]*2, tuple(batch[:2]), [None]):
            with self.assertRaises(ValueError):
                jobs('q', 'App', bad)
        for prefix in ('', '1bad', 'Q', 'q_', 'q\n', 'x'*39, None):
            with self.assertRaises(ValueError):
                jobs(prefix, 'App', batch[:1])
        for name in ('', ' ', 'x'*81, 'a\tb', None):
            with self.assertRaises(ValueError):
                jobs('q', name, batch[:1])
        self.assertEqual(len(jobs('q', 'App', [frozen(labels=['x'*96]*256)])), 2)

    def test_application_name_in_generated_role(self):
        batch = [frozen(), frozen(1)]
        for name in ('ApP', 'P1B'):
            with self.subTest(name=name), self.assertRaises(ValueError):
                jobs('quiz-app', name, batch)
        self.assertEqual(len(jobs('quiz-app', 'App Player', batch)), 4)

    def test_schema(self):
        for level, key, bad in [(0, 'nonce', 'z'*32), (0, 'stamp', None), (1, 'challenge', 'a'*23),
                                (1, 'choices', []), (1, 'choices', [{}]*257), (1, 'wish', 'x'*97),
                                (2, 'index', False), (2, 'index', 1), (2, 'page', {}), (2, 'label', '')]:
            s = frozen()
            q = s['question']
            (s, q, q['choices'][0])[level][key] = bad
            with self.subTest(key=key), self.assertRaises(ValueError):
                jobs('q', 'App', [s])
        s = frozen()
        for obj in (s, s['question'], s['question']['choices'][0]):
            obj['answer'] = 1
            with self.assertRaises(ValueError):
                jobs('q', 'App', [s])
            del obj['answer']

    def test_unsafe_before_masking(self):
        for bad in ('https://App.test', 'www.example.org', 'a@app.test', '/tmp/a', r'C:\App',
                    '../App', 'file:App', 'a\x00b', 'a\nb', 'a\u202eb', 'a＠b', 'a\u200bb'):
            for key in ('wish', 'label', 'page'):
                s = frozen()
                q = s['question']
                (q if key == 'wish' else q['choices'][0])[key] = bad
                with self.subTest(key=key, bad=bad), self.assertRaises(ValueError):
                    jobs('q', 'App', [s])

    def test_mask_collision(self):
        for labels in [('App 设置', 'APP 设置'), ('App 设置', '■ 设置')]:
            with self.assertRaises(ValueError):
                jobs('q', 'App', [frozen(labels=labels)])
        task = jobs('q', 'App', [frozen(labels=['App 设置']*2)])[0]['task']
        self.assertEqual(task.count('■ 设置'), 2)
