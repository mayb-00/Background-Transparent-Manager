"""Synthetic standard RT_MENU fixtures only."""

from struct import pack
import unittest

from tools.study_menu import decode


HEADER = bytes(4)


def item(flags, label, command=7):
    fields = pack('<H', flags) if flags & 0x10 else pack('<HH', flags, command)
    return fields + (label + '\0').encode('utf-16-le')


def fixture():
    return (pack('<HH', 0, 2) + b'XX' + item(0x10, '&文件')
            + item(3, ' 打开&&\tCtrl+O ', 0xffff) + item(0x800, '')
            + item(0x90, '最近😀') + item(0, 'A') + item(0x80, 'A')
            + item(0x90, '&Help') + item(0x80, '&About'))


class MenuTests(unittest.TestCase):
    def test_extended(self):
        def record(info, text):
            return pack('<IIIH', 0, 0, 4, info) + (text + '\0').encode('utf-16le')
        group = record(129, 'Tab')
        menu = pack('<HHI', 1, 4, 0) + group + bytes(-len(group) % 4 + 4) + record(128, 'Test')
        self.assertEqual(decode(menu), ['Tab>Test'])
        for i in range(len(menu)):
            with self.assertRaises(ValueError):
                decode(menu[:i])

    def test_paths(self):
        self.assertEqual(decode(fixture()), [
            '&文件> 打开&&\tCtrl+O ', '&文件>最近😀>A', '&文件>最近😀>A', '&Help>&About'])

    def test_empty_labels_and_separators(self):
        raw = HEADER + item(0x90, '') + item(0, '') + item(0, 'X') + item(0x880, '')
        self.assertEqual(decode(raw), ['X'])
        self.assertEqual(decode(HEADER + item(0x80, '', 0)), [])

    def test_every_truncated_prefix(self):
        raw = fixture()
        for end in range(len(raw)):
            with self.subTest(end=end), self.assertRaises(ValueError):
                decode(raw[:end])

    def test_invalid_fields(self):
        last = item(0x80, 'X')
        for raw in (pack('<HHI', 1, 4, 0) + last, pack('<HH', 0, 1) + b'X' + last,
                    HEADER + last[:-4] + b'\0\xd8\0\0'):
            with self.assertRaises(ValueError):
                decode(raw)

    def test_limits(self):
        popup = item(0x90, 'P')
        last = item(0x80, 'X')
        self.assertEqual(decode(HEADER + popup * 32 + last), ['P>' * 32 + 'X'])
        self.assertEqual(len(decode(HEADER + item(0x80, 'a' * 32767))[0]), 32767)
        for raw, message in (
                (bytes(16 * 1024 * 1024 + 1), 'template too large'),
                (HEADER + popup * 33 + last, 'too deep'),
                (HEADER + item(0, '') * 4096 + last, 'too many'),
                (HEADER + item(0x80, 'a' * 32766 + '😀'), 'too long'),
                (HEADER + item(0x90, 'P' * 32767) + item(0, 'X') * 255 + last,
                 'output too large')):
            with self.subTest(message=message), self.assertRaisesRegex(ValueError, message):
                decode(raw)
