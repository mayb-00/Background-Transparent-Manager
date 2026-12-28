import json
from pathlib import PureWindowsPath
import unittest

from tools.startup_study import direct, correlate


class Origins(unittest.TestCase):
    def test_canonical_unambiguous_matches(self):
        self.assertEqual(direct('"D:\\Paper Boat\\client.exe" /silent'), (r'D:\Paper Boat\client.exe', True))
        self.assertEqual(direct(r'D:\Boat\client.exe /silent'), (r'D:\Boat\client.exe', True))
        self.assertEqual(direct(r'D:\Paper Boat\client.exe', separate=True), (r'D:\Paper Boat\client.exe', False))
        self.assertEqual(direct('"D:\\Boat\\client.exe"'), (r'D:\Boat\client.exe', False))

    def test_reject_ambiguous_and_nonlocal(self):
        for raw in (None, '', 'cmd.exe /c go', r'\\remote\path\client.exe', r'D:\Paper Boat\client.exe',
                    r'D:\Paper\..\client.exe', r'D:\Paper\client.exe:foo.exe', r'%PROGRAMFILES%\x.exe',
                    '"D:\\Boat\\client.exe"/foo', r'D:\Boat\client.exeX', r'D:/Boat/client.exe'):
            self.assertIsNone(direct(raw))

    def test_only_scope_and_no_raw_parameters(self):
        scopes = {'paper': (PureWindowsPath('D:/Boat'), {r'd:\boat\client.exe': 0})}
        rows = [dict(source='user64-Run', command=p, override='not-seen') for p in
                (r'D:\Boat\client.exe /secret', r'D:\Boat2\client.exe', r'D:\Boat\old.exe',
                 r'C:\Windows\cmd.exe /c D:\Boat\client.exe', r'X:\Boat\client.exe', 'missing')]
        result = correlate(rows, scopes)
        self.assertEqual([row['image'] for row in result['matches']], [0, None])
        self.assertEqual([row['scope'] for row in result['matches']], ['listed', 'directory-only'])
        self.assertEqual(result['unparsed'], 1)
        self.assertFalse(result['action_authorized'] or result['execution_proven'])
        for text in ('secret', 'Boat', 'exe', 'missing'):
            self.assertNotIn(text, json.dumps(result['matches']))
