"""Synthetic in-memory archives only."""

import io
import struct
import unittest
import warnings
import zipfile
import zlib

from tools.study_jar import resources


class _Pipe(io.BytesIO):
    def seek(self, *args):
        raise io.UnsupportedOperation


def _zip(items, method=8, pipe=False, comment=b''):
    out = _Pipe() if pipe else io.BytesIO()
    with warnings.catch_warnings(), zipfile.ZipFile(out, 'w', compression=method) as archive:
        warnings.simplefilter('ignore', UserWarning)
        archive.comment = comment
        for path, data in items:
            archive.writestr(path, data)
    return out.getvalue()


def _front(raw):
    end = bytearray(raw[-22:])
    offset, = struct.unpack_from('<I', end, 16)
    directory = bytearray(raw[offset:-22])
    struct.pack_into('<I', end, 16, 4)
    first = 4 + len(directory) + len(end)
    pos = 0
    while pos < len(directory):
        local, = struct.unpack_from('<I', directory, pos + 42)
        struct.pack_into('<I', directory, pos + 42, first + local)
        pos += 46 + sum(struct.unpack_from('<3H', directory, pos + 28))
    return struct.pack('<I', first + offset) + directory + end + raw[:offset] + end


def _patch(raw, pos, fmt, *values):
    buf = bytearray(raw)
    struct.pack_into('<' + fmt, buf, pos, *values)
    return bytes(buf)


class StudyJarTests(unittest.TestCase):
    def test_layouts(self):
        wanted = {'settings/a.ftl': b'x', 'Preferences.MJS': b'',
                  'ü/settings.js': b'abc', 'preferences/a.xhtml': b'\xff'}
        items = [('settings/', b''), ('preferences.json', b'a'), ('other.js', b'b')]
        for method in (0, 8):
            for pipe in (False, True):
                raw = _zip(items + list(wanted.items()), method, pipe)
                self.assertEqual(resources(raw), wanted)
                self.assertEqual(resources(_front(raw)), wanted)
        self.assertEqual(resources(_zip([], comment=b'abc')), {})
        self.assertEqual(resources(_front(_zip([]))), {})

    def test_unsafe_names(self):
        for path in ('../a', '/a', 'a//b', './a', 'a/../b', 'C:/a'):
            with self.subTest(path=path), self.assertRaises(ValueError):
                resources(_zip([(path, b'')]))
        with self.assertRaises(ValueError):
            resources(_zip([('a', b''), ('a', b'')]))
        # Inject directly: ZipInfo normalizes separators on Windows and strips NUL.
        for name in (b'a\\c', b'a\0c'):
            with self.assertRaises(ValueError):
                resources(_zip([('abc', b'')]).replace(b'abc', name))

    def test_structure(self):
        raw = _zip([('settings.js', b'xyz')], 0)
        front = _front(raw)
        c = raw.index(b'PK\x01\x02')
        pipe = _zip([('settings.js', b'xyz')], pipe=True)
        for bad in (b'', raw[:-1], raw + b'x', raw[:20] + raw[21:], front[:-1],
                    _patch(front, 0, 'I', 1), _patch(front, front.index(b'PK\x05\x06'), 'B', 0),
                    _patch(raw, c + 42, 'I', 1), _patch(raw, 30, 'B', 65),
                    _patch(_patch(raw, 6, 'H', 1), c + 8, 'H', 1),
                    _patch(raw, 18, 'I', 2), _patch(raw, c + 16, 'I', 0),
                    raw.replace(b'xyz', b'zyx'), _patch(raw, -14, 'HH', 0, 0),
                    _patch(pipe, pipe.index(b'PK\x07\x08') + 4, 'I', 0)):
            with self.assertRaises(ValueError):
                resources(bad)
        for i in range(len(front)):
            with self.assertRaises(ValueError):
                resources(front[:i])

    def test_deflate_boundaries(self):
        data = b'abc' * 100
        raw = _zip([('settings.js', data)])
        c = raw.index(b'PK\x01\x02')
        for delta in (-1, 1):
            # Keep both headers consistent while clipping or padding the stream.
            bad = raw[:c - 1] + (b'' if delta < 0 else raw[c - 1:c] + b'x') + raw[c:]
            size = c + delta - 30 - len('settings.js')
            bad = _patch(bad, 18, 'I', size)
            bad = _patch(bad, c + delta + 20, 'I', size)
            with self.assertRaises(ValueError):
                resources(_patch(bad, -6, 'I', c + delta))
        for n in (1, len(data) + 1):
            bad = raw.replace(struct.pack('<I', len(data)), struct.pack('<I', n))
            bad = bad.replace(struct.pack('<I', zlib.crc32(data)), struct.pack('<I', zlib.crc32(data[:n])))
            with self.assertRaises(ValueError):
                resources(bad)

    def test_limits(self):
        block = bytes(512 * 1024)
        items = [(f'settings/{i}.js', block) for i in range(24)]
        self.assertEqual(len(resources(_zip(items))), 24)
        names = [(f'preferences/{i}.ftl', b'') for i in range(500)]
        self.assertEqual(len(resources(_zip(names))), 500)
        for entries in (items + [('settings.js', b'x')], [('settings.js', block + b'x')],
                        names + [('settings.js', b'')], [(str(i), b'') for i in range(10001)]):
            with self.assertRaises(ValueError):
                resources(_zip(entries, 8 if len(entries) < 500 else 0))
        with self.assertRaises(ValueError):
            resources(bytes(96 * 1024 * 1024 + 1))
