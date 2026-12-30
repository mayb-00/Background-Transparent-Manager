import hashlib
import json
import unittest
import pyexpat
from copy import deepcopy
from pathlib import Path
from tempfile import TemporaryDirectory

from tools import setting_questions, setting_shard_course as course


PARAMS = dict(name='Player', version='1.2.3', wish='登录时启动', prefix='quiz-',
              nonce='0123456789abcdef' * 2)
LABELS = [f'普通选项 {i:04}' for i in range(514)] + ['登录时启动程序']
RAW = ('<root>' + ''.join(f'<data name="Item{i}.Header"><value>{text}</value></data>'
                         for i, text in enumerate(LABELS)) + '</root>').encode()


def question(job):
    return json.loads(job['task'].splitlines()[-1])


def deliver(folder, jobs, picks):
    # Delivery order must not determine either shard order or reviewer identity.
    for i in reversed(range(len(jobs))):
        job = jobs[i]
        answer = dict(challenge=question(job)['challenge'], pick=picks.get(i, 'stop'))
        receipt = dict(role=job['role'], pid=100 + i, profile='text', provider='openai',
                       model='gpt-6.3-astra', thinking='medium', tools=0, rc=0, ok=True,
                       stop='stop', reply=json.dumps(answer))
        (folder / (job['role'] + '.json')).write_bytes(json.dumps(receipt).encode() + b'\n')


@unittest.skipIf(pyexpat.version_info < (2, 7, 2), 'requires updated Expat')
class ShardCourseTests(unittest.TestCase):
    def setUp(self):
        temp = TemporaryDirectory(dir=Path(__file__).parent)
        self.addCleanup(temp.cleanup)
        self.folder = Path(temp.name)
        self.frozen = course.freeze(RAW, **PARAMS)
        self.jobs = self.frozen['jobs']

    def path(self, i):
        return self.folder / (self.jobs[i]['role'] + '.json')

    def reject(self, raw=RAW, frozen=None):
        with self.assertRaises(ValueError):
            course.review(raw, self.frozen if frozen is None else frozen, self.folder)

    def outcome(self, state, index=None):
        result = course.review(RAW, self.frozen, self.folder)
        self.assertEqual(result['state'], state)
        if index is None:
            self.assertIsNone(result['index'])
            self.assertIsNone(result['label'])
        else:
            self.assertIs(type(result['index']), int)
            self.assertEqual(result['index'], index)
            self.assertEqual(result['label'], LABELS[index])
        self.assertIs(result['action_authorized'], False)
        self.assertTrue(result['receipts_sha256'])
        return result['receipts_sha256']

    def test_freeze_standard_pairs_in_source_order(self):
        for key, value in PARAMS.items():
            self.assertEqual(self.frozen[key], value)
        self.assertEqual(self.frozen['digest'], hashlib.sha256(RAW).hexdigest())
        self.assertEqual(self.frozen, course.freeze(RAW, **PARAMS))
        self.assertEqual(len(self.jobs), 6)
        snapshots = []
        for shard in range(3):
            labels = LABELS[256 * shard:256 * (shard + 1)]
            order = self.frozen['orders'][shard]
            self.assertEqual(sorted(order), list(range(len(labels))))
            self.assertNotEqual(order, sorted(order))
            rows = [dict(index=i, label=labels[j], page=None) for i, j in enumerate(order)]
            challenge = question(self.jobs[2 * shard])['challenge']
            snapshots.append(dict(nonce=PARAMS['nonce'], stamp='0' * 64,
                                  question=dict(challenge=challenge, wish=PARAMS['wish'], choices=rows)))
        self.assertEqual(self.jobs, setting_questions.jobs(PARAMS['prefix'], PARAMS['name'], snapshots))

    def test_nonce(self):
        for nonce in ('a' * 31, 'a' * 33, 'A' * 32, 'g' * 32, 'a' * 32 + '\n', None):
            with self.subTest(nonce=nonce), self.assertRaises(ValueError):
                course.freeze(RAW, **{**PARAMS, 'nonce': nonce})

    def test_reverse_delivery_last_item_and_original_label(self):
        last = self.frozen['orders'][2].index(2)
        deliver(self.folder, self.jobs, {4: last, 5: last})
        self.outcome('candidate', 514)

    def test_stop_and_conflicts(self):
        for picks in ({}, {0: 0}, {2: 0, 3: 1}, {0: 0, 1: 0, 4: 2, 5: 2}):
            with self.subTest(picks=picks):
                deliver(self.folder, self.jobs, picks)
                self.outcome('conflict' if picks else 'stop')

    def test_original_bytes(self):
        deliver(self.folder, self.jobs, {0: 0, 1: 0})
        index = self.frozen['orders'][0][0]
        before = self.outcome('candidate', index)
        self.assertEqual(before, self.outcome('candidate', index))
        for i in range(6):
            with self.subTest(job=i):
                path = self.path(i)
                raw = path.read_bytes()
                path.write_bytes(raw + b' ')
                self.assertNotEqual(before, self.outcome('candidate', index))
                path.write_bytes(raw)
        self.reject(raw=RAW + b'\n')

    def test_recompute_identity_and_jobs(self):
        deliver(self.folder, self.jobs, {})
        for key, value in dict(name='Other', version='2.0', wish='通知', prefix='other-',
                               nonce='f' * 32, digest='0' * 64).items():
            with self.subTest(key=key):
                self.reject(frozen={**self.frozen, key: value})
        for jobs in (self.jobs[2:4] + self.jobs[:2] + self.jobs[4:], self.jobs[:-2]):
            with self.subTest(first=jobs[0]['role']):
                self.reject(frozen={**self.frozen, 'jobs': jobs})
        changed = deepcopy(self.frozen)
        for job in changed['jobs'][:2]:
            job['task'] = job['task'].replace(LABELS[0], '另一选项')
        self.assertNotEqual(changed, self.frozen)
        self.reject(frozen=changed)

    def test_incomplete_even_after_conflict(self):
        deliver(self.folder, self.jobs, {0: 0, 1: 1})
        self.path(5).unlink()
        self.reject()
        self.path(4).unlink()
        self.reject()

    def test_identity_cross_question_and_invalid_pick(self):
        deliver(self.folder, self.jobs, {})
        path = self.path(5)
        receipt = json.loads(path.read_bytes())
        other = json.loads(self.path(0).read_bytes())
        answer = json.loads(receipt['reply'])
        changes = [dict(pid=other['pid']), dict(pid=104), dict(role=other['role']),
                   dict(profile='image'), dict(thinking='low'), dict(tools=1),
                   dict(failure='bad'), dict(calls={'a': {}}),
                   dict(reply=other['reply']), dict(reply=receipt['reply'][:-1] + ',"pick":0}')]
        changes.extend(dict(reply=json.dumps({**answer, 'pick': pick}))
                       for pick in (True, -1, 3, 514, '2'))
        for change in changes:
            with self.subTest(change=change):
                path.write_bytes(json.dumps({**receipt, **change}).encode())
                self.reject()

    def test_agreement_on_index_removed_from_both_tasks(self):
        changed = deepcopy(self.frozen)
        for job in changed['jobs'][-2:]:
            prompt, payload = job['task'].split('\n')
            data = json.loads(payload)
            data['choices'].pop()
            job['task'] = prompt + '\n' + json.dumps(data, ensure_ascii=False, separators=(',', ':'))
        deliver(self.folder, changed['jobs'], {4: 2, 5: 2})
        self.reject(frozen=changed)

    def test_redacted_app_name_is_not_a_candidate(self):
        raw = RAW.replace(LABELS[-1].encode(), b'Run Player')
        frozen = course.freeze(raw, **PARAMS)
        pick = frozen['orders'][2].index(2)
        self.assertNotIn('Player', question(frozen['jobs'][4])['choices'][pick]['label'])
        deliver(self.folder, frozen['jobs'], {4: pick, 5: pick})
        self.reject(raw, frozen)

    def test_module_identity_is_bound_even_with_same_input(self):
        raw = ('<root><data name="A.ModuleTitle"><value>View</value></data>'
               '<data name="A_X.Header"><value>Opacity (%)</value></data>'
               '<data name="B.Title"><value>View · Opacity</value></data>'
               '<data name="A_Y.Header"><value>Opacity</value></data></root>').encode()
        frozen = course.freeze_modules(raw, **PARAMS)
        self.assertEqual(frozen['mode'], 'module-v1')
        rows = question(frozen['jobs'][0])['choices']
        pick, = [row['index'] for row in rows if row['label'] == 'View · Opacity (%)']
        deliver(self.folder, frozen['jobs'], {0: pick, 1: pick})
        self.assertEqual(course.review(raw, frozen, self.folder)['label'], 'View · Opacity (%)')
        self.reject(raw, course.freeze(raw, **PARAMS))
        self.reject(raw, dict(frozen, mode='other'))
        del frozen['mode']
        self.reject(raw, frozen)

    def test_hidden_pick(self):
        raw = RAW.replace(LABELS[0].encode(), '已隐藏，不可选择'.encode())
        try:
            frozen = course.freeze(raw, **PARAMS)
        except ValueError:
            return  # Rejecting the reserved placeholder at freeze time is safe too.
        rows = question(frozen['jobs'][0])['choices']
        for row in rows:
            if '已隐藏' in row['label']:
                pick = row['index']
                deliver(self.folder, frozen['jobs'], {0: pick, 1: pick})
                self.reject(raw, frozen)
                return
        self.assertNotIn('已隐藏', json.dumps(frozen['jobs'], ensure_ascii=False))
