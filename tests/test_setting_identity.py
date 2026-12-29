import json
import sys
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

from tools import setting_batch as batch


class IdentityTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name).resolve()
        self.job = self.root / 'study'
        self.job.mkdir()
        self.entry = self.root / 'install/app.exe'
        self.entry.parent.mkdir()
        self.entry.write_bytes(b'entry')
        self.peer = self.entry.parent / '4.3.2.1/app.exe'
        self.peer.parent.mkdir()
        self.peer.write_bytes(b'subject')
        self.ui = self.peer.parent / 'locales'
        self.ui.mkdir()
        for lang in ['english', 'schinese']:
            (self.ui / f'app_{lang}.json').write_text('{"start":"Start at login"}')
        (self.job / 'batch.json').write_text(json.dumps(dict(name='Demo', prefix='testing',
            questions=[dict(wish='Startup', topic='Startup')])))

    @staticmethod
    def version(path):
        return '1.0.0.0' if path.parent.name == 'install' else path.parent.name

    def freeze(self):
        batch.run(self.job, None, 'freeze', entry=self.entry)

    def test_launcher_and_payload_bound_separately(self):
        with patch.object(batch.setting_version, 'file_version', self.version):
            self.freeze()
            frozen = json.loads((self.job / 'frozen.json').read_bytes())
            self.assertEqual(frozen['identity'], dict(image=batch.c.sd.sha(b'entry'),
                subjectImage=batch.c.sd.sha(b'subject'), version='4.3.2.1', entryVersion='1.0.0.0'))
            with self.assertRaises(FileExistsError):
                self.freeze()
            for path in [self.entry, self.peer]:
                original = path.read_bytes()
                path.write_bytes(b'drift')
                with patch.object(batch.setting_inbox, 'collect', side_effect=AssertionError), self.assertRaises(ValueError):
                    batch.run(self.job, None, 'review', self.job, entry=self.entry)
                path.write_bytes(original)

    def test_wrong_version_and_multiple_peers(self):
        with patch.object(batch.setting_version, 'file_version', return_value='1.0.0.0'), self.assertRaises(ValueError):
            self.freeze()
        other = self.entry.parent / '2.2.2.2/app.exe'
        other.parent.mkdir()
        other.write_bytes(b'other')
        with patch.object(batch.setting_version, 'file_version', self.version), self.assertRaises(ValueError):
            self.freeze()
        self.assertFalse((self.job / 'tasks.json').exists())

    def test_reject_foreign_layout(self):
        self.ui.rename(self.entry.parent / 'locales')
        with patch.object(batch.setting_version, 'file_version', self.version), self.assertRaises(ValueError):
            self.freeze()

    def test_linked_peer(self):
        (self.root / 'alias').hardlink_to(self.peer)
        with patch.object(batch.setting_version, 'file_version', self.version), self.assertRaises(ValueError):
            self.freeze()

    @unittest.skipUnless(sys.platform == 'win32', 'Windows version resource')
    def test_missing_real_version(self):
        with self.assertRaises(ValueError):
            self.freeze()
        self.assertFalse((self.job / 'frozen.json').exists())
