import os
from pathlib import Path
import stat
from tempfile import TemporaryDirectory
from types import SimpleNamespace
import unittest
from unittest.mock import patch

from tools.setting_sources import scan


class SettingSourcesTests(unittest.TestCase):
    def setUp(self):
        temp = TemporaryDirectory(dir=Path.cwd())
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)

    def file(self, name):
        path = self.root / name
        path.touch()
        return path

    def test_all_sources_in_stable_order_without_opening_files(self):
        z = self.file('Z.XML')
        js_cn = self.file('Base_sChinese-JSON.js')
        json_en = self.file('base_ENGLISH.json')
        a = self.file('arbitrary.xml')
        js_en = self.file('BASE_english-json.JS')
        json_cn = self.file('Base_schinese.JSON')
        with patch('builtins.open', side_effect=AssertionError), \
                patch.object(Path, 'open', side_effect=AssertionError):
            self.assertEqual(scan(self.root), [
                ('layout', (a,)), ('layout', (z,)),
                ('dictionary', (js_en, js_cn)), ('dictionary', (json_en, json_cn)),
            ])

    def test_ignore_variants_mismatches_and_subdirectories(self):
        for name in ('a_WINE.XML', 'b.xml.bak', 'a_english.json', 'a_schinese-json.js',
                     'b_schinese.json', 'a_sc_schinese.json', 'a_SC_english.json',
                     'a_tchinese.json', 'b_english.js', 'misc'):
            self.file(name)
        sub = self.root / 'nested.xml'
        sub.mkdir()
        (sub / 'layout.xml').touch()
        self.assertEqual(scan(self.root), [])

    def test_duplicate_casefolded_names(self):
        self.file('Straße.xml')
        self.file('STRASSE.XML')
        with self.assertRaises(ValueError):
            scan(self.root)

    def test_hardlink(self):
        (self.root / 'alias.xml').hardlink_to(self.file('original.xml'))
        with self.assertRaises(ValueError):
            scan(self.root)

    def test_symbolic_link(self):
        try:
            (self.root / 'alias.xml').symlink_to(self.file('original.xml'))
        except OSError as exc:
            if os.name == 'nt' and exc.winerror == 1314:
                self.skipTest('creating symbolic links requires Windows privileges')
            raise
        with self.assertRaises(ValueError):
            scan(self.root)

    def test_reparse_point(self):
        self.file('alias.xml')
        reparse = SimpleNamespace(st_mode=stat.S_IFREG, st_nlink=1,
                                  st_file_attributes=stat.FILE_ATTRIBUTE_REPARSE_POINT)
        with patch.object(Path, 'lstat', side_effect=[self.root.lstat(), reparse]):
            with self.assertRaises(ValueError):
                scan(self.root)

    def test_entry_limit_counts_unrelated_entries(self):
        for i in range(1024):
            self.file(str(i))
        self.assertEqual(scan(self.root), [])
        (self.root / 'subdir').mkdir()
        with self.assertRaises(ValueError):
            scan(self.root)

    def test_source_limit_counts_pairs_once(self):
        for i in range(15):
            self.file(f'{i}.xml')
        self.file('a_english.json')
        self.file('a_schinese.json')
        self.assertEqual(len(scan(self.root)), 16)
        self.file('extra.xml')
        with self.assertRaises(ValueError):
            scan(self.root)
