import hashlib
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import unittest
import zipfile


@unittest.skipUnless(os.name == 'nt', 'Windows release tooling')
class PackageTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        base = Path(temp.name)
        self.package = base / 'artifacts' / 'Sample'
        self.package.mkdir(parents=True)
        self.script = base / 'tools' / 'verify-package.ps1'
        self.script.parent.mkdir()
        shutil.copyfile(Path(__file__).resolve().parents[1] / 'tools' / self.script.name, self.script)
        self.files = {name: name.encode() for name in ('BTM.exe', 'BTM.dll', 'BTM.Core.dll', 'README.txt', 'LICENSE', 'nested/sample')}

    def verify(self, expected, extra=None, archived=None, missing=None, pin=None, link=False, tree=False):
        manifest = []
        for name, data in self.files.items():
            file = self.package / name
            file.parent.mkdir(exist_ok=True)
            if name != missing:
                file.write_bytes(data)
            manifest.append(f'{hashlib.sha256(data).hexdigest()}  {name}\n')
        self.package.with_suffix('.sha256').write_text(''.join(manifest), encoding='utf-8')
        if extra:
            (self.package / extra).write_bytes(b'unlisted')
        with zipfile.ZipFile(self.package.with_suffix('.zip'), 'w') as archive:
            for name, data in (self.files if archived is None else archived).items():
                if link and name == 'BTM.dll':
                    entry = zipfile.ZipInfo(name)
                    entry.create_system = 3
                    entry.external_attr = 0o120777 << 16
                    archive.writestr(entry, data)
                else:
                    archive.writestr(name, data)
        options = []
        if pin is not None:
            digest = hashlib.sha256(self.package.with_suffix('.sha256').read_bytes()).hexdigest()
            options = ['-PackageRoot', self.package.parent, '-ManifestSha256', digest if pin else '0' * 64]
        # A pwsh parent (including Actions) can export a Core-only module path.
        # Let Windows PowerShell discover its own built-in commands instead.
        env = {k: v for k, v in os.environ.items() if k.upper() != 'PSMODULEPATH'}
        result = subprocess.run(['powershell.exe', '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File',
                                 self.script, '-DirectoryName', 'Sample', '-PublicTree' if tree else '-PublicZip', *options], capture_output=True, timeout=25, env=env)
        self.assertNotIn(b'CommandNotFoundException', result.stderr)
        self.assertEqual(expected, result.returncode == 0, result.stderr)

    def test_valid_without_executing_dummy_exe(self):
        self.verify(True)

    def test_detached_verification(self):
        self.verify(True, pin=True)

    def test_untrusted_manifest(self):
        self.verify(False, pin=False)

    def test_link_metadata(self):
        self.verify(False, link=True)

    def test_extra_file(self):
        self.verify(False, extra='stray.txt')

    def test_missing_file(self):
        self.verify(False, missing='nested/sample')

    def test_unlisted_archive_entry(self):
        self.verify(False, archived=self.files | {'../outside': b'no'})
        self.assertFalse((self.package.parent / 'outside').exists())

    def test_same_length_archive_change(self):
        self.verify(False, archived=self.files | {'BTM.dll': b'wrong!!'})

    def test_private_adaptation_inputs_rejected_before_and_after_archiving(self):
        for marker in ('BTM.Edition.pin', 'BTM.Close.card', 'BTM.Shell.card', 'BTM.Login.routes', 'BTM.Behavior.notes', 'BTM.Lumen.facts',
                       'BTM.Life.observers', 'BTM.Life.close', 'BTM.Gear.normal', 'BTM.Gear.alternate',
                       'BTM.LabProfile.json', 'BTM.HostDemoProfile.json'):
            self.files['BTM.dll'] = marker.encode('utf-16-le')
            self.verify(True, tree=True)
            self.files['BTM.dll'] = b'\xff' + marker.encode() + b'\0'
            for tree in (True, False):
                with self.subTest(marker=marker, tree=tree):
                    self.verify(False, tree=tree)

    def test_nested_private_sidecars(self):
        for name in ('nested/Edition.JSON', 'edition.sig', 'edition.pin', 'nested/RuLes/app.json'):
            self.files[name] = b'test'
            self.verify(False)
            del self.files[name]
            (self.package / name).unlink()

    def test_private_resource_even_when_manifest_matches(self):
        self.files['BTM.dll'] = b'BTM.LabProfile.json'
        self.verify(False)
