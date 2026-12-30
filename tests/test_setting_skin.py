import io
import stat
import unittest
import zipfile
from unittest.mock import patch

from tools.setting_skin import layouts, control_ids, setting_discovery


MIB = 1024 * 1024


def package(entries):
    stream = io.BytesIO()
    with zipfile.ZipFile(stream, 'w', zipfile.ZIP_DEFLATED) as archive:
        for name, data in entries:
            archive.writestr(name, data)
    return stream.getvalue()


class SkinTests(unittest.TestCase):
    def test_leaf_filter_order_and_opaque_bytes(self):
        wanted = [('Z/MoreSETTINGS.Xml', b'\x00\xff'),
                  ('a/myPreferencePanel.XML', b'<layout/>'),
                  ('other/MoreSETTINGS.Xml', b'')]
        ignored = [('settings/page.xml', b'x'), ('setting.xml.js', b'x'),
                   ('../preferences_WiNe.XmL', b'x'), ('settings.json', b'x')]
        self.assertEqual([], layouts(package(ignored)))
        self.assertEqual(wanted, layouts(package(wanted + ignored)))

    def test_unselected_member_never_opened(self):
        raw = package([('ignored.bin', b'x'), ('setting.xml', b'ok')])
        opened = []
        original = zipfile.ZipFile.open

        def track(archive, entry, *args, **kwargs):
            opened.append(entry.filename)
            return original(archive, entry, *args, **kwargs)

        with patch.object(zipfile.ZipFile, 'open', track):
            self.assertEqual([('setting.xml', b'ok')], layouts(raw))
        self.assertEqual(['setting.xml'], opened)

    def test_unsafe_paths_and_duplicates(self):
        for path in ('../setting.xml', 'x/../setting.xml', r'x\..\setting.xml',
                     '/setting.xml', r'C:\setting.xml', r'\\host\setting.xml',
                     'setting.xml/'):
            with self.subTest(path=path), self.assertRaises(ValueError):
                layouts(package([(path, b'')]))
        raw = package([('X/setting.xml', b'a'), ('x/SETTING.XML', b'b')])
        with self.assertRaises(ValueError):
            layouts(raw)

    def test_ids_do_not_imply_labels(self):
        raw = (b'<ui><check name="AutoLogin" value="true"/><text name="outside"/>'
               b'<check name="dup"/><button name="DUP"/><check name="bad/path"/></ui>')
        if setting_discovery.pyexpat.version_info < (2, 7, 2):
            with self.assertRaises(ValueError):
                control_ids(raw)
            return
        self.assertEqual(control_ids(raw), ['AutoLogin'])
        self.assertEqual(setting_discovery.resource(raw), [])
        with self.assertRaises(ValueError):
            control_ids(b'<!DOCTYPE a><a/>')

    def test_file_types(self):
        for attr in (stat.S_IFLNK << 16, stat.S_IFIFO << 16, stat.S_IFDIR << 16,
                     stat.S_IFCHR << 16, 0x10, 0x400):
            entry = zipfile.ZipInfo('setting.xml')
            entry.create_system = 3
            entry.external_attr = attr
            with self.subTest(attr=attr), self.assertRaises(ValueError):
                layouts(package([(entry, b'target')]))

    def test_encryption_and_corruption(self):
        raw = package([('setting.xml', b'content')])
        for offset in (6, raw.index(b'PK\x01\x02') + 8):
            flagged = bytearray(raw)
            flagged[offset] |= 1
            with self.subTest(offset=offset), self.assertRaises(ValueError):
                layouts(bytes(flagged))
        with self.assertRaises(ValueError):
            layouts(b'not a zip')

    def test_counts(self):
        entries = [(str(i), b'') for i in range(8192)]
        self.assertEqual([], layouts(package(entries)))
        with self.assertRaises(ValueError):
            layouts(package(entries + [('extra', b'')]))
        selected = [(f'setting{i}.xml', b'') for i in range(32)]
        self.assertEqual(selected, layouts(package(selected)))
        with self.assertRaises(ValueError):
            layouts(package(selected + [('preference.xml', b'')]))

    def test_sizes(self):
        data = b'x' * (2 * MIB)
        selected = [(f'setting{i}.xml', data) for i in range(4)]
        self.assertEqual(selected, layouts(package(selected)))
        with self.assertRaises(ValueError):
            layouts(package(selected + [('preference.xml', b'x')]))
        with self.assertRaises(ValueError):
            layouts(package([('setting.xml', data + b'x')]))
        with patch.object(zipfile, 'ZipFile', side_effect=AssertionError):
            with self.assertRaises(ValueError):
                layouts(bytes(64 * MIB + 1))
