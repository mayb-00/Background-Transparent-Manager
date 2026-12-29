import os
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch

from tools.setting_locator import locate


VERSION = '1.2.3.4'
LAYOUT = 'skin/ConfigRes/SettingDlgRes/BasicSetting.xml'
ENGLISH = 'SampleUI/localization/app_english-json.js'
CHINESE = 'SampleUI/localization/app_schinese-json.js'


class SettingLocatorTests(unittest.TestCase):
    def setUp(self):
        temp = TemporaryDirectory(dir=Path.cwd())
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.version = self.root / VERSION
        self.populate(self.version)

    @staticmethod
    def populate(directory):
        path = directory / LAYOUT
        path.parent.mkdir(parents=True, exist_ok=True)
        path.touch()

    def test_unique_version(self):
        self.assertEqual(locate(self.root, VERSION), (self.version / LAYOUT).parent)

    def test_relative_root_rejected(self):
        with self.assertRaises(ValueError):
            locate(self.root.relative_to(Path.cwd()), VERSION)

    def test_never_enumerate_user_data_or_other_versions(self):
        excluded = (self.root / 'User Data', self.root / '1.2.3.5')
        self.populate(excluded[0] / VERSION)
        self.populate(excluded[1])

        def guarded(enumerate_dir):
            def check(path='.'):
                for directory in excluded:
                    self.assertFalse(Path(path).absolute().is_relative_to(directory), path)
                return enumerate_dir(path)
            return check

        with patch('os.scandir', guarded(os.scandir)), \
                patch('os.listdir', guarded(os.listdir)):
            self.assertEqual(locate(self.root, VERSION), (self.version / LAYOUT).parent)

    def test_no_fallback_to_other_version(self):
        self.version.rename(self.root / '1.2.3.5')
        with self.assertRaises(ValueError):
            locate(self.root, VERSION)

    def test_dictionary_requires_both(self):
        (self.version / LAYOUT).unlink()
        directory = (self.root / ENGLISH).parent
        directory.mkdir(parents=True)
        (self.root / ENGLISH).touch()
        with self.assertRaises(ValueError):
            locate(self.root, VERSION)
        (self.root / CHINESE).touch()
        self.assertEqual(locate(self.root, VERSION), directory)

    def test_ambiguous_installations(self):
        self.populate(self.root / 'assets' / VERSION)
        with self.assertRaises(ValueError):
            locate(self.root, VERSION)

    def test_hardlinked_layout(self):
        (self.root / 'alias').hardlink_to(self.version / LAYOUT)
        with self.assertRaises(ValueError):
            locate(self.root, VERSION)

    def test_symbolic_link_in_required_path(self):
        skin = self.version / 'skin'
        target = self.root / 'original'
        skin.rename(target)
        try:
            skin.symlink_to(target, target_is_directory=True)
        except OSError as exc:
            if os.name == 'nt' and exc.winerror == 1314:
                self.skipTest('creating symbolic links requires Windows privileges')
            raise
        with self.assertRaises(ValueError):
            locate(self.root, VERSION)

    def test_total_entry_budget_across_directories(self):
        for directory in (self.root, self.version, self.version / 'skin',
                          self.version / 'skin/ConfigRes'):
            for i in range(2048):
                (directory / str(i)).touch()
        # The required tree adds entries beyond the 8192 unrelated ones.
        with self.assertRaises(ValueError):
            locate(self.root, VERSION)
