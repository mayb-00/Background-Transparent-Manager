import unittest
from tools.setting_agenda import assemble, propose
from tools.setting_discovery import encode


class AgendaTests(unittest.TestCase):
    def setUp(self):
        labels = ['Already known', 'First choice', 'Demo name', 'file/path', 'Other choice']
        snap = dict(nonce='a'*32, stamp='b'*64, question=dict(wish='Find settings', challenge='c'*24,
                    choices=[dict(label=v, index=i, page=None) for i, v in enumerate(labels)]))
        facts = [dict(Name='Demo', Version='1', Finding='Already known')]
        self.args = [snap, 'Demo', '1', facts, 'goal']
        jobs, data = propose(*self.args)
        self.assertEqual(['First choice', 'Other choice'], [r['label'] for r in data['choices']])
        self.jobs = encode(jobs)
        self.rows = [dict(role=j['role'], profile='text', pid=i+1, provider='openai', model='gpt-6.3-astra',
                     thinking='medium', stop='stop', ok=True, rc=0, tools=0,
                     reply=encode(dict(challenge=data['challenge'], items=[dict(index=0, topic='Settings',
                                  wish='I prefer this')])).decode()) for i, j in enumerate(jobs)]

    def run_assembly(self):
        return assemble(*self.args, self.jobs, list(map(encode, self.rows)))

    def test_proposals_are_not_answers(self):
        report, spec = self.run_assembly()
        self.assertEqual(report['duplicates'], 1)
        self.assertEqual(spec, dict(name='Demo', prefix='goalq', questions=[dict(wish='I prefer this', topic='Settings')]))
        self.assertNotIn(b'Demo', self.jobs)
        self.assertNotIn(b'file/path', self.jobs)

    def test_bad_receipts(self):
        for key, value in [('role', 'wrong'), ('pid', 1), ('profile', 'test'), ('tools', 1), ('thinking', 'low')]:
            old = self.rows[1][key]
            self.rows[1][key] = value
            with self.assertRaises(ValueError):
                self.run_assembly()
            self.rows[1][key] = old

    def test_stale(self):
        self.args[0]['nonce'] = 'd'*32
        with self.assertRaises(ValueError):
            self.run_assembly()
