"""Synthetic RT_DIALOG fixtures only."""

from struct import pack
import unittest

from tools.study_dialog import decode


def text(value):
    return (value + '\0').encode('utf-16-le')


def ordinal(value):
    return pack('<HH', 0xffff, value)


def header(extended, count, style=0):
    if extended:
        return pack('<HHIIIH4h', 1, 0xffff, 7, 0, style, count, -1, 2, 80, 50)
    return pack('<IIH4h', style, 0, count, -1, 2, 80, 50)


def fixture(extended):
    data = header(extended, 5, 0x40) + ordinal(12) + text('C') + text('&窗')
    data += pack('<HHBB', 10, 400, 1, 1) if extended else pack('<H', 10)
    data += text('ABC')
    assert len(data) % 4 == 2
    for i, title in enumerate([text(' &A&& '), ordinal(9), text(''),
                               text('字😀\r\n'), text(' &A&& ')]):
        data += b'\xcc' * (-len(data) % 4)
        if extended:
            data += pack('<III4hI', 0, 0, 0, 1, 2, 3, 4, 70000 + i)
        else:
            data += pack('<II4hH', 0, 0, 1, 2, 3, 4, i)
        data += (text('Custom') if i == 3 else ordinal(0x80)) + title
        if i in (0, 4):
            data += pack('<H', 3 if extended else 5) + b'xyz'
        else:
            data += b'\0\0'
    return data


class DialogTests(unittest.TestCase):
    def test_fonts_alignment_and_titles(self):
        for extended in (False, True):
            with self.subTest(extended=extended):
                self.assertEqual(decode(fixture(extended)),
                                 ('&窗', [' &A&& ', '字😀\r\n', ' &A&& ']))

    def test_no_font_or_controls(self):
        for extended in (False, True):
            self.assertEqual(decode(header(extended, 0) + bytes(6)), ('', []))
            raw = header(extended, 0) + text('Menu') + ordinal(3) + text('Title')
            self.assertEqual(decode(raw), ('Title', []))

    def test_every_truncated_prefix(self):
        for extended in (False, True):
            raw = fixture(extended)
            for end in range(len(raw)):
                with self.subTest(extended=extended, end=end):
                    with self.assertRaises(ValueError):
                        decode(raw[:end])

    def test_invalid_fields(self):
        with self.assertRaises(ValueError):
            decode(b'\x02\0' + header(True, 0)[2:] + bytes(6))
        with self.assertRaises(ValueError):
            decode(header(False, 0) + bytes(4) + b'\0\xd8\0\0')
        with self.assertRaises(ValueError):
            decode(header(False, 1) + bytes(6 + 18 + 4) + b'\x01\0')

    def test_limits(self):
        base = header(False, 0) + bytes(4)
        self.assertEqual(len(decode(base + text('a' * 32767))[0]), 32767)
        with self.assertRaisesRegex(ValueError, 'too long'):
            decode(base + text('a' * 32768))
        with self.assertRaisesRegex(ValueError, 'too many'):
            decode(header(True, 4097) + bytes(6))
        with self.assertRaisesRegex(ValueError, 'too large'):
            decode(bytes(16 * 1024 * 1024 + 1))
