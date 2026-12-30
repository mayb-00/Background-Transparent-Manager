import pyexpat
import unittest
from xml.sax.saxutils import escape

from tools.setting_resw import contextual, labels


def resource(*rows):
    return ('<root>' + ''.join(rows) + '</root>').encode()


def item(key, text):
    return f'<data name="{key}"><value>{escape(text)}</value></data>'


class ParserGate(unittest.TestCase):
    def test_version(self):
        raw = resource(item('M.ModuleTitle', '模块'), item('M_X.Header', '标签'))
        if pyexpat.version_info < (2, 7, 2):
            with self.assertRaises(ValueError):
                contextual(raw)
        else:
            self.assertEqual(contextual(raw), ['模块 · 标签'])


@unittest.skipIf(pyexpat.version_info < (2, 7, 2), 'requires updated Expat')
class ModuleTests(unittest.TestCase):
    def test_exact_context_in_header_order(self):
        raw = resource(
            item('A2_X_Y.Header', '显示'), item('A.ModuleTitle', '声音'),
            item('A_X.Header', '显示'), item('A2.ModuleTitle', '画面'),
            item('A_.Header', 'Empty'), item('a_X.Header', 'Case'),
            item('A3_X.Header', 'Prefix'), item('A_X.Content', 'Content'),
            item('A_Y.header', 'Suffix'), item('A_X.Header.More', 'Extra'),
            item('B.Title', 'Wrong'), item('B_X.Header', 'Missing'),
            '<group>' + item('C.ModuleTitle', 'Nested') + '</group>', item('C_X.Header', 'Missing'),
            '<group>' + item('A_X.Header', 'Nested') + '</group>')
        self.assertEqual(contextual(raw), ['画面 · 显示', '声音 · 显示'])
        for module in ('', 'é', 'Ａ', 'A-B', 'A_B', 'A.B'):
            with self.subTest(module=module):
                self.assertEqual(contextual(resource(item(module + '.ModuleTitle', 'Title'),
                                                     item(module + '_X.Header', 'Text'))), [])

    def test_ambiguities(self):
        raw = resource(item('A.ModuleTitle', 'Shared'), item('B.ModuleTitle', 'Shared'),
                       item('A_X.Header', 'Only'), item('C.ModuleTitle', 'Unique'),
                       item('C_X.Header', 'Repeat'), item('C_Y.Header', 'Repeat'),
                       item('C_Z.Header', 'Keep'))
        self.assertEqual(contextual(raw), ['Unique · Keep'])
        self.assertEqual(contextual(raw.replace(b'Shared', b'SHARED', 1)), ['Unique · Keep'])
        self.assertEqual(contextual(raw.replace(b'Repeat', b'REPEAT', 1)), ['Unique · Keep'])

    def test_duplicate_keys_before_filtering(self):
        for key in ('A.ModuleTitle', 'A_X.Header', 'Other'):
            with self.subTest(key=key), self.assertRaises(ValueError):
                contextual(resource(f'<data name="{key}" type="ignored"/>', item(key, 'Text')))

    def test_unit_and_combined_limit(self):
        raw = resource(item('M.ModuleTitle', '图'), item('M_A.Header', '比例 (%)'),
                       item('M_B.Header', 'x' * 92), item('M_C.Header', 'y' * 93))
        self.assertEqual(contextual(raw), ['图 · 比例 (%)', '图 · ' + 'x' * 92])
        self.assertEqual(labels(raw), ['x' * 92, 'y' * 93])

    def test_unsafe_fields(self):
        for text in ('', ' padded', 'a\nb', 'x\u202e', '50%', '%1!s!', 'x(%)', 'x (%) more',
                     'x (%) (%)', '%s (%)', 'x ％', 'Size (٪)', 'Size ٪ (%)', '{0}', '$1', '<tag>', 'ms-resource:Key',
                     'a.example', 'file: path', 'ms-resource: Key (%)', 'ms-resource: (%)', 'ms-resource： Key', 'a＠b', 'x／y'):
            with self.subTest(text=text):
                self.assertEqual(contextual(resource(item('A.ModuleTitle', text), item('A_X.Header', 'OK'),
                                                     item('B.ModuleTitle', 'Safe'), item('B_X.Header', text))), [])

    def test_nonliteral_resources(self):
        raw = resource('<data name="A.ModuleTitle" type="string"><value>Title</value></data>',
                       item('A_X.Header', 'Typed module'), item('B.ModuleTitle', 'Normal'),
                       '<data name="B_X.Header" mimetype=""><value>Binary</value></data>',
                       '<data name="B_Y.Header"><value href="ref">Link</value></data>',
                       '<data name="B_Z.Header"><value>Mixed<b/></value></data>')
        self.assertEqual(contextual(raw), [])

    def test_document_gate(self):
        for raw in (b'<other/>', b'<!DOCTYPE root><root/>', b'<root>', resource('<x/>' * 4096)):
            with self.subTest(prefix=raw[:16]), self.assertRaises(ValueError):
                contextual(raw)
