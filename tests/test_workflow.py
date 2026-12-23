import unittest
from tools.workflow import inspect


class IntegrityTests(unittest.TestCase):
    def test_repeated_unicode_and_tokens(self):
        for token in ('示例 ', '重复', 'abc, ', '⚠  '):
            self.assertEqual([(2, 'repeated token')], list(inspect('line\n' + token * 15)))

    def test_repeated_lines_and_merge(self):
        self.assertEqual([(6, 'repeated lines')], list(inspect('    repeat();\n' * 8)))
        for text in ('<<<<<<< HEAD', chr(0xfffd), chr(0), 'a' * 8193):
            self.assertTrue(list(inspect(text)))

    def test_protocol_alphabet_is_scoped_to_script_literals(self):
        path = 'tests/BTM.FieldLab/ProtocolMatrix.cs'
        self.assertFalse(list(inspect('说明\n("-MBB", 0, Coverage.L2)', path)))
        for extra in ('x', '字', ' ', '$'):
            snippet = f'("-M--", 1, Coverage.L3), ("-M{extra}", 0, Coverage.L2)'
            self.assertEqual([(1, 'invalid lifecycle script')], list(inspect(snippet, path)))

    def test_normal_code_and_separators(self):
        self.assertFalse(list(inspect('中文说明\n' + '}\n' * 7 + '---' * 30)))
