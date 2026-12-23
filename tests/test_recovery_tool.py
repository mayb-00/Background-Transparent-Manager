import hashlib
import os
from pathlib import Path
import subprocess
import tempfile
import unittest


@unittest.skipUnless(os.name == 'nt', 'Windows recovery kit')
class RecoveryToolTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory(dir=Path(__file__).resolve().parents[1])
        self.addCleanup(temp.cleanup)
        self.kit = Path(temp.name)
        self.base = self.kit / 'baseline.json'
        self.script = self.kit / 'Rescue.ps1'
        self.base.write_bytes(b'not even json')
        self.script.write_bytes(b'Set-Content -Path "$PSScriptRoot/executed" -Value 1')
        self.pins = [hashlib.sha256(f.read_bytes()).hexdigest() for f in (self.base, self.script)]

    def verify(self, match, kit=None):
        tool = Path(__file__).resolve().parents[1] / 'tools' / 'check-recovery.ps1'
        result = subprocess.run(['powershell.exe', '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', tool,
                                 '-Kit', kit or self.kit, '-BaselineSha256', self.pins[0], '-RescueSha256', self.pins[1]],
                                capture_output=True, timeout=15)
        self.assertEqual(0 if match else 1, result.returncode, result.stderr)
        self.assertEqual(b'matched' if match else b'unverified', result.stdout.strip())
        self.assertFalse((self.kit / 'executed').exists())

    def test_does_not_parse_or_execute(self):
        self.verify(True)

    def test_replaced_script(self):
        self.script.write_bytes(b'changed')
        self.verify(False)

    def test_replaced_baseline(self):
        self.base.write_bytes(b'changed')
        self.verify(False)

    def test_missing_script(self):
        self.script.unlink()
        self.verify(False)

    def test_bad_pin(self):
        self.pins[0] = 'f' * 63
        self.verify(False)

    def test_parent_traversal(self):
        self.verify(False, self.kit / 'child' / '..')
