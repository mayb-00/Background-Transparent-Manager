from copy import deepcopy
import io
import unittest
import zipfile
from tools import study_research as s
from tools.study_jar import resources


def material():
    rows = [dict(kind='dialog', page=page, source='RT_DIALOG:23', key=str(i), label='Opacity', digest='a'*64)
            for i, page in enumerate(['Display', 'Cursor'])]
    return dict(version='1.2.3.4', image='0'*64, rows=rows, menus=['Tools'], extra=[[], []], notes=[])


def fake(job, answers, pid):
    reply = dict(challenge=job['role'][1:], answers=answers)
    return dict(ok=True, pid=pid, tools=0, rc=0, profile='text', thinking='medium', role=job['role'],
                provider='openai', model='gpt-6.3-astra', stop='stop', reply=s.encode(reply).decode())


class Research(unittest.TestCase):
    def trial(self, other=1):
        data = material()
        trace = []

        def run(stage, jobs):
            def choice(index):
                return dict(index=index, location='Cursor', reason='label')
            replies = [fake(job, [[i], []] if stage == 'plan' else [choice(index),
                       dict(index=None, location='', reason='unknown')], 2*len(trace)+1+i)
                       for i, (job, index) in enumerate(zip(jobs, [1, other]))]
            trace.append(replies)
            return replies
        result = s.study(data, ['cursor', 'out'], 'a'*32, run, lambda subset: {})
        return dict(result=result, trace=trace)

    def test_offline_replay(self):
        bundle = self.trial()
        raw = s.encode(bundle)
        package = s.replay(material(), raw, s.sha(raw))
        self.assertFalse(package['action_authorized'])
        self.assertEqual([x['state'] for x in package['answers']], ['candidate', 'stop'])
        self.assertEqual(self.trial(0)['result']['package']['answers'][0]['state'], 'conflict')
        self.assertRaises(ValueError, s.replay, material(), raw, 'f'*64)

    def test_receipts(self):
        orig = self.trial()
        for change in (dict(ok=False), dict(pid=1), dict(rc=False), dict(tools=1), dict(model='wrong'),
                       dict(provider='wrong'), dict(profile='test'), dict(action_authorized=True), dict(failure='bad')):
            b = deepcopy(orig)
            b['trace'][1][0].update(change)
            self.reject(b)
        for key in ('role', 'reply'):
            b = deepcopy(orig)
            b['trace'][1][0][key] = b['trace'][0][0][key]
            self.reject(b)

    def reject(self, bundle):
        raw = s.encode(bundle)
        self.assertRaises(ValueError, s.replay, material(), raw, s.sha(raw))

    def test_disclosure(self):
        def snapshot(labels, urls):
            return s.encode(s.disclosure(material(), ['q'], labels, urls))
        self.assertRaises(ValueError, snapshot, ['Outside'], [])
        self.assertRaises(ValueError, snapshot, 'Opacity', [])
        self.assertNotEqual(snapshot([], []), snapshot(['Opacity'], []))
        self.assertNotEqual(snapshot([], []), snapshot([], ['https://www.example.com/docs']))

    def test_disagreeing_location(self):
        a = dict(index=1, location='View → Cursor', reason='proof')
        for original, expected in [('View > Cursor', 'candidate'), ('View → Display', 'conflict')]:
            b = dict(a, location=original)
            self.assertEqual(s.resolve([a], [b])[0]['state'], expected)
            self.assertEqual(s.resolve([b], [a])[0]['state'], expected)

    def test_cross_question(self):
        def run(stage, jobs):
            answers = [[0], [1]] if stage == 'plan' else [dict(index=1, location='Cursor', reason='r')]*2
            return [fake(job, answers, i + (1 if stage == 'plan' else 3)) for i, job in enumerate(jobs)]
        result = s.study(material(), ['a', 'b'], 'f'*32, run, lambda subset: {})
        self.assertEqual([a['state'] for a in result['package']['answers']], ['conflict', 'candidate'])

    def test_drift(self):
        for key in ('rows', 'questions', 'answers'):
            b = self.trial()
            b['result']['package'][key].reverse()
            self.reject(b)
        b = self.trial()
        b['trace'][1].reverse()
        self.reject(b)
        b = self.trial()
        b['result']['package']['action_authorized'] = True
        self.reject(b)
        raw = s.encode(self.trial())
        m = material()
        m['extra'][1].append('changed')
        self.assertRaises(ValueError, s.replay, m, raw, s.sha(raw))

    def test_no_evidence_no_model(self):
        data = material()
        data.update(rows=[], extra=[])
        result = s.study(data, ['unknown'], '1'*32, self.fail, self.fail)
        self.assertEqual(result['package']['answers'][0]['state'], 'stop')

    def test_input_contract(self):
        self.assertRaises(ValueError, s.load, '{"test":1,"test":2}')
        for q in ([], [''], ['a', 'a'], ['a\nb'], ['x'*201], [None]):
            self.assertRaises(ValueError, s.check_questions, q)
        job = s.request(material(), ['q'], 'f'*32, 'plan', 1)
        for answer in ([[True]], [[1, 1]], [[-1]], [[2]], []):
            self.assertRaises(ValueError, s.parse, job, fake(job, answer, 4), set(), 1, range(2), True)

    def test_shared(self):
        buf = io.BytesIO()
        with zipfile.ZipFile(buf, 'w') as z:
            z.writestr('preferences/view.xhtml', '<p data-l10n-id="x"/>')
            z.writestr('en-US/shared.ftl', 'x = Option')
        self.assertEqual(len(resources(buf.getvalue())), 2)
