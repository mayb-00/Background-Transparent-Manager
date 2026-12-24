import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import unittest


@unittest.skipUnless(os.name == 'nt', 'Windows PowerShell lab fixture')
class LabPulseTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        folder = Path(temp.name)
        self.tool = folder / 'lab-pulse.ps1'
        shutil.copyfile(Path(__file__).resolve().parents[1] / 'tools' / self.tool.name, self.tool)
        self.log = folder / 'BTM-Pulse-test.csv'

    def invoke(self, mode='Review', expected=0):
        proc = subprocess.run(['powershell.exe', '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File',
                               self.tool, '-Mode', mode, '-Trial', 'test', '-Seconds', '2'],
                              capture_output=True, timeout=20)
        self.assertEqual(proc.returncode, expected, proc.stderr[:250])
        return json.loads(proc.stdout) if proc.stdout else None

    def test_real_run_readback_and_no_replay(self):
        result = self.invoke('Run')
        self.assertEqual(result['status'], 'continuous')
        self.assertGreaterEqual(result['elapsedMs'], 2000)
        first = self.log.read_bytes()
        self.assertEqual(self.invoke(), result)
        self.invoke('Run', 1)
        self.assertEqual(self.log.read_bytes(), first)

    def test_interrupted_or_truncated_is_not_success(self):
        for end in [b'', b'end,3', b'2,20']:
            self.log.write_bytes(b'pulse1,2\n0,0,100000\n1,1000,101000\n2,2000,102000\n' + end)
            self.assertEqual(self.invoke(expected=1)['status'], 'incomplete')

    def test_time_anomalies(self):
        for row in [b'2,5000,105000', b'2,2000,100000', b'2,2000,104000']:
            self.log.write_bytes(b'pulse1,2\n0,0,100000\n1,1000,101000\n' + row + b'\nend,3\n')
            self.assertEqual(self.invoke(expected=1)['status'], 'interrupted')

    def pair(self, left, right, expected=1, seconds=2):
        for name, content in [('host', left), ('guest', right)]:
            folder = self.tool.parent / name
            folder.mkdir(exist_ok=True)
            (folder / self.log.name).write_bytes(content)
        proc = subprocess.run(['powershell.exe', '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File',
                               self.tool, '-Mode', 'Pair', '-Trial', 'test', '-OverlapSeconds', str(seconds)],
                              capture_output=True, timeout=20)
        self.assertEqual(expected, proc.returncode, proc.stderr[:250])
        self.assertFalse(self.log.exists())
        self.assertNotIn(b'100000', proc.stdout)
        for name, content in [('host', left), ('guest', right)]:
            self.assertEqual(content, (self.tool.parent / name / self.log.name).read_bytes())
        return json.loads(proc.stdout)

    def test_pair_requires_overlap_not_just_individual_duration(self):
        a = b'pulse1,3\n0,0,100000\n1,1500,101500\n2,3000,103000\nend,3\n'
        b = b'pulse1,3\n0,0,101000\n1,1500,102500\n2,3000,104000\nend,3\n'
        result = self.pair(a, b, 0)
        self.assertEqual(('window-covered', 2000), (result['status'], result['overlapMs']))
        self.assertEqual('short-window', self.pair(a, b, seconds=3)['status'])
        self.assertEqual('duplicate', self.pair(a, a)['status'])
        self.assertEqual('invalid-side', self.pair(a, b[:-1])['status'])
        self.assertEqual('invalid-side', self.pair(a, b.replace(b'104000', b'107000'))['status'])

    def test_pair_never_credits_time_before_first_sample(self):
        a = b'pulse1,2\n0,500,100500\n1,2000,102000\nend,2\n'
        b = b'pulse1,2\n0,0,100000\n1,2000,102000\nend,2\n'
        result = self.pair(a, b)
        self.assertEqual(('short-window', 1500), (result['status'], result['overlapMs']))

    def test_reject_bad_evidence(self):
        for tail in [b'2,2000,102000\nend,2\n', b'1,1000,101000\nend,2\n',
                     b'1,2000,102000\nend,2\nend,2\n', b'\xff\n']:
            self.log.write_bytes(b'pulse1,2\n0,0,100000\n' + tail)
            self.assertIsNone(self.invoke(expected=1))
