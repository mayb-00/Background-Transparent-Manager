import hashlib
import os
from pathlib import Path
import subprocess
import tempfile
import unittest
import zipfile


@unittest.skipUnless(os.name == 'nt', 'Windows staging')
class StageTests(unittest.TestCase):
    def setUp(self):
        self.root = Path(__file__).resolve().parents[1]
        temp = tempfile.TemporaryDirectory(dir=self.root)
        self.addCleanup(temp.cleanup)
        self.base = Path(temp.name)
        self.dest = self.base / '新目录'
        self.files = {name: name.encode() for name in ['BTM.exe', 'BTM.dll', 'BTM.Core.dll', 'LICENSE', 'README.txt', 'nested/ok']}

    def stage(self, success=False, wrong_pin=False, wrong_manifest=False):
        archive = self.base / 'public.zip'
        manifest = archive.with_suffix('.sha256')
        with zipfile.ZipFile(archive, 'w') as out:
            for name, data in self.files.items():
                out.writestr(name, data)
        manifest.write_text(''.join(f'{hashlib.sha256(v).hexdigest()}  {k}\n' for k, v in self.files.items()), encoding='utf-8')
        def digest(file):
            return hashlib.sha256(file.read_bytes()).hexdigest()
        result = subprocess.run(['powershell.exe', '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File',
                                 self.root / 'tools' / 'stage-portable.ps1', '-Archive', archive,
                                 '-ZipSha256', 'f' * 64 if wrong_pin else digest(archive),
                                 '-ManifestSha256', 'a' * 64 if wrong_manifest else digest(manifest),
                                 '-Destination', self.dest], capture_output=True, timeout=25,
                                env={k: v for k, v in os.environ.items() if k.upper() != 'PSMODULEPATH'})
        self.assertEqual(success, result.returncode == 0, result.stderr)
        self.assertFalse((self.base / 'outside').exists())

    def test_fresh_then_reject_overwrite(self):
        self.stage(True)
        file = self.dest / 'App' / 'BTM.exe'
        self.assertEqual(file.read_bytes(), b'BTM.exe')
        file.write_bytes(b'keep')
        self.stage()
        self.assertEqual(file.read_bytes(), b'keep')

    def test_pins_before_extraction(self):
        self.stage(wrong_pin=True)
        self.stage(wrong_manifest=True)
        self.assertFalse(self.dest.exists())
        self.assertFalse(list(self.base.glob('BTM-pending-*')))

    def test_paths(self):
        for bad in ['../outside', 'nested/CON.txt', 'nested/a:stream', 'btm.EXE', 'rules/app.json']:
            self.files[bad] = b'no'
            self.stage()
            del self.files[bad]
            self.assertFalse(self.dest.exists())
        self.assertFalse(list(self.base.glob('BTM-pending-*')))

    def test_private_never_published(self):
        self.files['BTM.dll'] = b'BTM.LabProfile.json'
        self.stage()
        self.assertFalse(self.dest.exists())
