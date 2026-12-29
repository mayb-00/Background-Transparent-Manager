import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch


HERE = Path(__file__).absolute().parent
CLI = HERE.parent / 'tools' / 'contract_check.py'


class ContractTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory(dir=HERE)
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.path = self.root / 'private.json'
        self.file = self.root / 'data' / 'sample.bin'
        self.file.parent.mkdir()
        self.file.write_bytes(b'\x00\xff\r\n')
        self.entry = dict(file='data/sample.bin',
                          sha256=hashlib.sha256(self.file.read_bytes()).hexdigest())
        self.item = dict(id='A', claim='claim', accept='yes', reject='no',
                         dependencies='none', authorization='read only',
                         status='passed', evidence=[self.entry])
        self.doc = dict(goal='test', items=[self.item])

    def invoke(self, code, *args, raw=None):
        self.path.write_text(json.dumps(self.doc) if raw is None else raw, encoding='utf-8')
        result = subprocess.run([sys.executable, '-I', str(CLI), str(self.path), *args],
                                capture_output=True, text=True, timeout=10)
        self.assertEqual(result.stderr, '')
        self.assertEqual(result.returncode, code, result.stdout)
        if code == 2:
            self.assertEqual(result.stdout.strip(), 'invalid=1')
        return result.stdout.strip()

    def test_counts_and_gate(self):
        self.assertEqual(self.invoke(0, '--require-passed'), 'open=0 blocked=0 passed=1 drift=0')
        self.doc['items'] += [dict(self.item, id=s, status=s, evidence=[])
                              for s in ('open', 'blocked')]
        self.assertEqual(self.invoke(0), 'open=1 blocked=1 passed=1 drift=0')
        self.invoke(1, '--require-passed')

    def test_drift_even_if_open(self):
        self.file.write_bytes(b'changed')
        self.assertEqual(self.invoke(1), 'open=0 blocked=0 passed=1 drift=1')
        self.item['status'] = 'open'
        self.invoke(1)
        self.file.unlink()
        self.invoke(2)

    def test_bad_json_and_duplicate_keys(self):
        valid = json.dumps(self.doc)
        for raw in ('{', 'null', valid.replace('{', '{"goal":"x",', 1),
                    valid.replace('"file":', '"file":"x","file":')):
            self.invoke(2, raw=raw)

    def test_bad_fields(self):
        for obj, changes in [(self.doc, dict(goal=' ', items=[self.item] * 2)),
                             (self.item, dict(id='', claim=None, accept=1, reject='\t',
                                              status='drift', evidence=[])),
                             (self.entry, dict(file=' ', sha256='z' * 64))]:
            for key, value in changes.items():
                with self.subTest(key=key), patch.dict(obj, {key: value}):
                    self.invoke(2)
        del self.item['accept']
        self.invoke(2)

    def test_required_item_text(self):
        second = dict(self.item, id='B', status='open', evidence=[])
        self.doc['items'].append(second)
        for field in ('dependencies', 'authorization'):
            with self.subTest(field=field, missing=True), patch.dict(second):
                del second[field]
                self.invoke(2)
            for value in ('', ' \t', None, ['text']):
                with self.subTest(field=field, value=value), patch.dict(second, {field: value}):
                    self.invoke(2)

    def test_non_string_status(self):
        for value in (None, 1, ['open'], {}):
            with self.subTest(status=value):
                self.item['status'] = value
                self.invoke(2)

    def test_paths(self):
        for name in (str(self.file), '/root', 'C:sample.bin', r'\\server\share',
                     'data/../data/sample.bin', r'data\..\data\sample.bin',
                     'data/sample.bin:stream', 'data', 'data/./sample.bin'):
            with self.subTest(name=name):
                self.entry['file'] = name
                self.invoke(2)

    def test_symlinks(self):
        try:
            (self.root / 'link').symlink_to(self.file)
            (self.root / 'dir').symlink_to(self.file.parent, target_is_directory=True)
        except OSError:
            self.skipTest('symlink creation unavailable')
        for name in ('link', 'dir/sample.bin'):
            self.entry['file'] = name
            self.invoke(2)

    @unittest.skipUnless(os.name == 'nt', 'Windows junction')
    def test_junction(self):
        import _winapi
        _winapi.CreateJunction(str(self.file.parent), str(self.root / 'junction'))
        self.entry['file'] = 'junction/sample.bin'
        self.invoke(2)


if __name__ == '__main__':
    unittest.main()
