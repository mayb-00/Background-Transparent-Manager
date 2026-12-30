import io
import stat
import struct
import zlib
import unittest
import zipfile
from unittest.mock import patch

from tools.setting_skin import layouts, control_ids, setting_discovery


MIB = 1024 * 1024


def package(entries, compression=zipfile.ZIP_DEFLATED):
    stream = io.BytesIO()
    with zipfile.ZipFile(stream, 'w', compression) as archive:
        for name, data in entries:
            archive.writestr(name, data)
    return stream.getvalue()


def rewrite_metadata(raw, *, crc=None, packed=None, size=None):
    raw = bytearray(raw)
    for offset in (14, raw.index(b'PK\x01\x02') + 16):
        for index, value in enumerate((crc, packed, size)):
            if value is not None:
                struct.pack_into('<I', raw, offset + 4 * index, value)
    return bytes(raw)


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

    def test_all_local_flags_checked_before_open(self):
        raw = package([('setting.xml', b'ok'), ('preferences.xml', b'bad')])
        second = raw.index(b'PK\x03\x04', 4)
        for flag in (1, 0x40, 0x2000):
            flagged = bytearray(raw)
            struct.pack_into('<H', flagged, second + 6, flag)
            with self.subTest(flag=flag), patch.object(zipfile.ZipFile, 'open',
                                                       side_effect=AssertionError):
                with self.assertRaises(ValueError):
                    layouts(bytes(flagged))

    def test_zip64_local_sizes_and_streaming_placeholders(self):
        class StreamingBuffer(io.BytesIO):
            def seek(self, *args):
                raise io.UnsupportedOperation

        for stream in (io.BytesIO(), StreamingBuffer()):
            with zipfile.ZipFile(stream, 'w', zipfile.ZIP_DEFLATED) as archive:
                with archive.open('setting.xml', 'w', force_zip64=True) as member:
                    member.write(b'ok')
            raw = stream.getvalue()
            self.assertEqual([('setting.xml', b'ok')], layouts(raw))
            changed = bytearray(raw)
            struct.pack_into('<Q', changed, 30 + len('setting.xml') + 4, 3)
            with self.assertRaises(ValueError):
                layouts(bytes(changed))

    def test_clipped_output_with_matching_prefix_crc(self):
        entries = [('setting.xml', b'ok' + b'x' * (2 * MIB - 2))]
        for method in (zipfile.ZIP_STORED, zipfile.ZIP_DEFLATED):
            raw = package(entries, method)
            self.assertEqual(entries, layouts(raw))
            for prefix in (b'', b'ok'):
                forged = rewrite_metadata(raw, size=len(prefix), crc=zlib.crc32(prefix))
                with self.subTest(method=method, prefix=prefix), self.assertRaises(ValueError):
                    layouts(forged)

    def test_deflate_requires_exact_stream(self):
        raw = package([('setting.xml', b'ok')])
        central = raw.index(b'PK\x01\x02')
        packed, = struct.unpack_from('<I', raw, 18)
        # Drop the final stream byte without losing any plaintext.
        stream = zlib.decompressobj(-zlib.MAX_WBITS)
        self.assertEqual(stream.decompress(raw[central - packed:central - 1]), b'ok')
        self.assertFalse(stream.eof)
        for length in (0, packed - 1):
            with self.subTest(length=length), self.assertRaises(ValueError):
                layouts(rewrite_metadata(raw, packed=length))
        with self.assertRaises(ValueError):
            layouts(rewrite_metadata(raw, size=3))
        # A valid stream followed by junk inside the declared compressed span.
        padded = bytearray(raw[:central] + b'!' + raw[central:])
        struct.pack_into('<I', padded, len(padded) - 6, central + 1)
        with self.assertRaises(ValueError):
            layouts(rewrite_metadata(padded, packed=packed + 1))

    def test_header_method_and_standard_zip_checks(self):
        raw = package([('setting.xml', b'ok')])
        for method in (zipfile.ZIP_STORED, 99):
            changed = bytearray(raw)
            struct.pack_into('<H', changed, 8, method)
            with self.subTest(method=method), self.assertRaises(ValueError):
                layouts(bytes(changed))
        with self.assertRaises(ValueError):
            layouts(rewrite_metadata(raw, crc=0))
        with self.assertRaises(ValueError):
            layouts(raw.replace(b'setting.xml', b'setting.bad', 1))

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
