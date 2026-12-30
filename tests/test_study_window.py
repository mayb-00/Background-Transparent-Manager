"""Synthetic Win32 only. No installed Windows bindings or desktop required."""
import os
from pathlib import Path
from types import SimpleNamespace as NS
import unittest
from unittest.mock import Mock, patch

from tools import study_window as window


class Observation(unittest.TestCase):
    def setUp(self):
        self.entry = Path.cwd() / 'fixture.exe'
        self.pid = os.getpid() + 1
        self.owner = {1: self.pid, 2: self.pid}
        self.controls = {2: ('Button', 3, '&Open')}
        self.hidden = set()
        self.reads = []
        self.stop = Mock(lstat=Mock(side_effect=FileNotFoundError))
        self.focus = Mock(return_value=2)
        self.proc = NS(create_time=Mock(return_value=10), exe=Mock(return_value=str(self.entry)))
        self.ps = NS(Process=Mock(return_value=self.proc))
        self.session = Mock(return_value=1)
        self.token = Mock()
        self.security = NS(TokenUser=1, OpenProcessToken=lambda h, access: h,
                           GetTokenInformation=Mock(side_effect=lambda h, k: 0 if k == 20 else ('sid', 0)),
                           ConvertSidToStringSid=str)
        self.api = NS(OpenProcess=lambda access, inherit, pid: self.token,
                      GetLastInputInfo=Mock(return_value=100), GetTickCount=Mock(return_value=6101))

        def enumerate_children(root, visit, arg):
            for h in self.controls:
                if not visit(h, arg):
                    break

        def text(h):
            self.reads.append(h)
            return self.controls[h][2]

        self.gui = NS(GetForegroundWindow=Mock(return_value=1), IsIconic=lambda h: False,
                      IsWindowVisible=lambda h: h not in self.hidden,
                      IsChild=lambda root, h: root == 1 and h in self.controls,
                      GetClassName=lambda h: self.controls[h][0],
                      GetWindowLong=lambda h, i: self.controls[h][1], GetWindowText=text,
                      EnumChildWindows=enumerate_children)
        modules = dict(psutil=self.ps, win32api=self.api, win32gui=self.gui,
                       win32process=NS(GetWindowThreadProcessId=lambda h: (7, self.owner.get(h, self.pid))),
                       win32security=self.security, win32ts=NS(ProcessIdToSessionId=self.session))
        for p in (patch.dict('sys.modules', modules), patch.object(window, '_focus', self.focus),
                  patch.object(window, 'STOP', self.stop), patch.object(Path, 'is_file', return_value=True),
                  patch.object(Path, 'resolve', return_value=self.entry)):
            p.start()
            self.addCleanup(p.stop)

    def observe(self):
        return window.observe(self.entry, ['Open'])

    def test_only_visible_owned_check_and_radio_labels(self):
        self.controls.update({3: ('Edit', 3, 'Open'), 4: ('Button', 0, 'Open'),
                              5: ('Button', 4, 'Open'), 6: ('Button', 3, 'Open'),
                              7: ('Button', 0x50000009, '保存(&S)'), 8: ('Button', 2, 'unknown'),
                              9: ('Button', 6, 'A && B')})
        self.hidden.add(5)
        self.owner[6] = self.pid + 1
        self.assertEqual(window.observe(self.entry, ['保存', 'missing', 'Open', 'A & B']), [0, 2, 3])
        self.assertEqual(self.reads, [2, 7, 8, 9])
        self.assertEqual({c.args for c in self.ps.Process.call_args_list}, {(self.pid,)})

    def test_no_fallback_or_self_inspection(self):
        with patch.dict('sys.modules', win32gui=None):
            self.assertEqual(self.observe(), [])
        self.owner[1] = os.getpid()
        self.assertEqual(self.observe(), [])
        self.ps.Process.assert_not_called()
        self.assertEqual(self.reads, [])

    def test_ambiguous_or_partial(self):
        self.assertEqual(window.observe(self.entry, ['Open', '&Open', 'Op']), [])
        self.controls[3] = ('Button', 4, 'Open')
        self.assertEqual(self.observe(), [])

    def test_denied_before_text(self):
        for obj, attr, value in [
            (self.gui, 'GetForegroundWindow', lambda: 0), (self.gui, 'IsIconic', lambda h: True),
            (self.api, 'GetTickCount', lambda: 6100), (self.stop, 'lstat', lambda: True),
            (self.stop, 'lstat', Mock(side_effect=PermissionError)),
            (self.proc, 'exe', lambda: str(self.entry.parent / 'other' / self.entry.name)),
            (self.proc, 'create_time', Mock(side_effect=[1, 2])),
            (self.session, 'side_effect', [1, 2]), (self.focus, 'return_value', 999),
            (self.security, 'GetTokenInformation', Mock(side_effect=[1])),
            (self.security, 'GetTokenInformation', Mock(side_effect=[0, ('a', 0), 1])),
            (self.security, 'GetTokenInformation', Mock(side_effect=[0, ('a', 0), 0, ('b', 0)])),
        ]:
            with self.subTest(attr=attr), patch.object(obj, attr, value):
                self.assertEqual(self.observe(), [])
                self.assertEqual(self.reads, [])

    def test_discard_partial_evidence(self):
        original = self.gui.GetWindowText
        for obj, attr, value in [(self.focus, 'return_value', 1), (self.gui.GetForegroundWindow, 'return_value', 3),
                                 (self.stop.lstat, 'side_effect', None), (self.api.GetLastInputInfo, 'return_value', 99),
                                 (self.proc.create_time, 'return_value', 11)]:
            with self.subTest(attr=attr):
                before = getattr(obj, attr)
                def interrupt(h):
                    setattr(obj, attr, value)
                    return original(h)
                self.gui.GetWindowText = interrupt
                self.assertEqual(self.observe(), [])
                setattr(obj, attr, before)
        self.assertEqual(self.reads, [2] * 5)

    def test_callback_error_does_not_disclose_text(self):
        self.controls[3] = ('Button', 4, None)
        with patch('sys.stderr') as stderr, patch('sys.stdout') as stdout:
            self.assertEqual(self.observe(), [])
            stderr.write.assert_not_called()
            stdout.write.assert_not_called()
        self.assertEqual(self.reads, [2, 3])
