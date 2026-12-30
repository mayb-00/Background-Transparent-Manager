from copy import deepcopy
import tempfile
from pathlib import Path
import unittest
from tools import study_library as lib
from tests import test_study_research as research


def sample():
    data = research.material()
    raw = lib.encode(research.Research().trial())
    digest = lib.sha(raw)
    reviews = []
    for pid in (5, 6):
        token = str(pid)*32
        role = 'review'+str(pid)
        reply = dict(bundle=digest, challenge=token, items=[dict(index=1, bit=1, reason='checked')])
        reviews.append((role, token, lib.encode(dict(role=role, profile='test', pid=pid, tools=1,
            rc=0, stop='stop', ok=True, model='gpt-6.3-astra', thinking='medium', provider='openai',
            reply=lib.encode(reply).decode()))))
    return [data, raw, digest, 'Example', 'Tool/App.exe', reviews, {1:'鼠标'}]


class StudyLibrary(unittest.TestCase):
    def test_only_reviewed_candidates(self):
        pack = lib.prepare(*sample())
        self.assertFalse(pack['action_authorized'])
        record, = pack['records']
        self.assertEqual(record['index'], 1)
        self.assertEqual(record['fact']['Finding'], '鼠标：Cursor')
        self.assertEqual(record['fact']['Pin']['Image'], '0'*64)
        for bad in ({0:'虚构'}, {True:'伪造'}, {1:'title', 2:'另加'}, {}):
            args = sample()
            args[-1] = bad
            self.assertRaises(ValueError, lib.prepare, *args)

    def test_excludes_author_and_rejects_negative(self):
        for edit in ('author', 'reject'):
            args = sample()
            role, token, raw = args[5][0]
            data = lib.load(raw)
            if edit == 'author':
                data['pid'] = 1
            else:
                reply = lib.load(data['reply'])
                reply['items'][0]['bit'] = 0
                data['reply'] = lib.encode(reply).decode()
            args[5][0] = (role, token, lib.encode(data))
            self.assertRaises(ValueError, lib.prepare, *args)

    def test_bound_publish(self):
        packs = [lib.prepare(*sample())]
        base = b'[]'
        approval = lib.approval_digest(packs, lib.sha(base))
        with tempfile.TemporaryDirectory() as folder:
            out = Path(folder)/'compiled.json'
            changed = deepcopy(packs)
            changed[0]['records'][0]['fact']['Finding'] = 'changed'
            self.assertRaises(ValueError, lib.publish, changed, approval, base, lib.sha(base), out)
            self.assertRaises(ValueError, lib.publish, packs, approval, base, '0'*64, out)
            self.assertRaises(ValueError, lib.publish, packs, approval, b'[ ]', lib.sha(b'[ ]'), out)
            both = packs + changed
            self.assertRaises(ValueError, lib.publish, both, lib.approval_digest(both, lib.sha(base)), base, lib.sha(base), out)
            different = lib.encode([changed[0]['records'][0]['fact']])
            self.assertRaises(ValueError, lib.publish, packs, lib.approval_digest(packs, lib.sha(different)),
                              different, lib.sha(different), out)
            self.assertFalse(out.exists())
            self.assertEqual(lib.publish(packs, approval, base, lib.sha(base), out), lib.sha(out.read_bytes()))
            self.assertRaises(FileExistsError, lib.publish, packs, approval, base, lib.sha(base), out)
            first, = lib.load(out.read_bytes())
            first['Pin']['Image'] = '1'*64
            first['Finding'] = 'other'
            base = lib.encode([first])
            self.assertRaises(ValueError, lib.publish, packs, lib.approval_digest(packs, lib.sha(base)), base, lib.sha(base), out)

    def test_path_and_kind(self):
        for entry in ('../Tool/App.exe', 'X:/Tool/App.exe', 'tool/COM1.exe', 'app.exe', 'Tool/Bad.exe:ads'):
            args = sample()
            args[4] = entry
            self.assertRaises(ValueError, lib.prepare, *args)
        fact = lib.prepare(*sample())['records'][0]['fact']
        for archive in ('Tool/../x.zip', 'Other/x.ja', 'Tool/data.js'):
            fact['Pin'].update(Resource=archive, ResourceHash='a'*64)
            self.assertRaises(ValueError, lib.fact_key, fact)
