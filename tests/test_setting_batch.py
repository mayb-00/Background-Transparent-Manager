import json
from pathlib import Path
import tempfile
import unittest
from tools import setting_batch as batch


class BatchTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name).resolve()
        self.ui, self.inbox = self.root / 'assets', self.root / 'answers'
        self.ui.mkdir()
        self.inbox.mkdir()
        for locale in ('english', 'schinese'):
            (self.ui / ('app_' + locale + '.json')).write_text(json.dumps(dict(
                on='Run Demo at login', other='login/startup', ads='Marketing notifications')))
        (self.root / 'batch.json').write_text(json.dumps(dict(name='Demo', version='1', image='a'*64,
            prefix='trial', questions=[dict(wish=w, topic='Settings') for w in ['Startup', 'Marketing']])))
        batch.run(self.root, self.ui, 'freeze')
        self.jobs = json.loads((self.root / 'tasks.json').read_bytes())
        self.assertEqual(4, len(self.jobs))
        for i, job in enumerate(self.jobs):
            self.assertNotIn('Demo', job['task'])
            self.assertNotIn('login/startup', job['task'])
            q = json.loads(job['task'].splitlines()[-1])
            pick = next(r['index'] for r in q['choices'] if r['label'].startswith('Run')) if i < 2 else 'stop'
            self.save(i, pick)

    def save(self, index, pick):
        job = self.jobs[index]
        question = json.loads(job['task'].splitlines()[-1])
        (self.inbox / (job['role'] + '.json')).write_text(json.dumps(dict(role=job['role'], profile='text',
            pid=index+1, thinking='medium', stop='stop', ok=True, model='gpt-6.3-astra', provider='openai',
            rc=0, tools=0, reply=json.dumps(dict(challenge=question['challenge'], pick=pick)))))

    def stage(self, mode='review', approval=None):
        return batch.run(self.root, self.ui, mode, self.inbox, approval)

    def test_review_export(self):
        digest = self.stage()
        out = self.root / 'facts.json'
        self.assertFalse(out.exists())
        with self.assertRaises(ValueError):
            self.stage('export', 'b'*64)
        self.stage('export', digest)
        fact, = json.loads(out.read_bytes())
        self.assertIn('Run Demo at login', fact['Finding'])
        with self.assertRaises(FileExistsError):
            self.stage('export', digest)

    def review_bytes(self, *, both=False):
        if both:
            for i in (2, 3):
                q = json.loads(self.jobs[i]['task'].splitlines()[-1])
                self.save(i, next(r['index'] for r in q['choices'] if r['label'].startswith('Marketing')))
        digest = self.stage()
        raw = (self.root / 'review.json').read_bytes()
        self.assertEqual(digest, batch.c.sd.sha(raw))
        return raw

    def bound(self, raw, selected):
        sd = batch.c.sd
        return sd.sha(sd.encode(dict(review=sd.sha(raw), selected=selected)))

    def export(self, digest, selected):
        return batch.run(self.root, self.ui, 'export', self.inbox, digest, selected=selected)

    def reject(self, digest, selected):
        with self.assertRaises(ValueError):
            self.export(digest, selected)
        self.assertFalse((self.root / 'facts.json').exists())

    def test_selected_approval(self):
        raw = self.review_bytes()
        full = batch.c.sd.sha(raw)
        self.assertEqual(batch.approval(raw, None), full)
        digest = batch.approval(raw, [0])
        self.assertEqual(digest, self.bound(raw, [0]))
        self.reject(full, [0])
        self.reject(digest, None)
        self.export(digest, [0])
        self.assertEqual(json.loads((self.root / 'facts.json').read_bytes()),
                         [json.loads(raw)['items'][0]['fact']])

    def test_selected_requires_fact_for_every_index(self):
        raw = self.review_bytes()
        for selected in ([1], [0, 1]):
            with self.subTest(selected=selected):
                with self.assertRaises(ValueError):
                    batch.approval(raw, selected)
                self.reject(self.bound(raw, selected), selected)

    def test_invalid_selection(self):
        raw = self.review_bytes(both=True)
        for selected in ([], [False], [True], [0.0], ['0'], 0, (0,), [-1], [2], [0, 0], [1, 0]):
            with self.subTest(selected=selected):
                with self.assertRaises(ValueError):
                    batch.approval(raw, selected)
                self.reject(self.bound(raw, selected), selected)

    def test_selection_change_and_filter(self):
        raw = self.review_bytes(both=True)
        digest = batch.approval(raw, [1])
        self.assertEqual(digest, self.bound(raw, [1]))
        self.assertEqual(batch.approval(raw, [0, 1]), self.bound(raw, [0, 1]))
        self.reject(digest, [0])
        self.reject(digest, [0, 1])
        self.export(digest, [1])
        self.assertEqual(json.loads((self.root / 'facts.json').read_bytes()),
                         [json.loads(raw)['items'][1]['fact']])

    def test_unselected_receipts_rechecked(self):
        raw = self.review_bytes()
        digest = batch.approval(raw, [0])
        self.save(2, 0)
        self.reject(digest, [0])
        (self.inbox / (self.jobs[2]['role'] + '.json')).unlink()
        self.reject(digest, [0])

    def test_selection_only_on_export(self):
        fresh = self.root / 'fresh'
        fresh.mkdir()
        (fresh / 'batch.json').write_bytes((self.root / 'batch.json').read_bytes())
        with self.assertRaises(ValueError):
            batch.run(fresh, self.ui, 'freeze', selected=[0])
        self.assertFalse((fresh / 'frozen.json').exists())
        with self.assertRaises(ValueError):
            batch.run(self.root, self.ui, 'review', self.inbox, selected=[0])
        self.assertFalse((self.root / 'review.json').exists())

    def test_from_image_and_location_drift(self):
        install = self.root / 'installation'
        ui = install / 'locales'
        install.mkdir()
        self.ui.rename(ui)
        entry = install / 'demo.exe'
        entry.write_bytes(b'fixture only')
        stage = self.root / 'fresh'
        stage.mkdir()
        spec = json.loads((self.root / 'batch.json').read_bytes())
        spec['image'] = batch.c.sd.sha(entry.read_bytes())
        (stage / 'batch.json').write_bytes(batch.c.sd.encode(spec))

        def run(phase, approval=None):
            return batch.run(stage, None, phase, self.inbox, approval, entry=entry)

        run('freeze')
        self.jobs = json.loads((stage / 'tasks.json').read_bytes())
        for i, job in enumerate(self.jobs):
            q = json.loads(job['task'].splitlines()[-1])
            pick = next(r['index'] for r in q['choices'] if r['label'].startswith('Run')) if i < 2 else 'stop'
            self.save(i, pick)
        approval = run('review')
        entry.write_bytes(b'changed')
        with self.assertRaises(ValueError):
            run('export', approval)
        entry.write_bytes(b'fixture only')
        other = install / 'localization'
        ui.rename(other)
        with self.assertRaises(ValueError):
            run('export', approval)
        other.rename(ui)
        self.assertFalse((stage / 'facts.json').exists())
        run('export', approval)
        self.assertEqual(len(json.loads((stage / 'facts.json').read_bytes())), 1)

    def test_hidden_both_agree(self):
        q = json.loads(self.jobs[0]['task'].splitlines()[-1])
        hidden = next(r['index'] for r in q['choices'] if r['label'].startswith('已隐藏'))
        self.save(0, hidden)
        self.save(1, hidden)
        digest = self.stage()
        with self.assertRaises(ValueError):
            self.stage('export', digest)

    def test_task_drift(self):
        digest = self.stage()
        with (self.root / 'tasks.json').open('ab') as out:
            out.write(b' ')
        with self.assertRaises(ValueError):
            self.stage('export', digest)

    def test_missing_receipt(self):
        (self.inbox / 'trial1b.json').unlink()
        with self.assertRaises(ValueError):
            self.stage()
        self.assertFalse((self.root / 'review.json').exists())
