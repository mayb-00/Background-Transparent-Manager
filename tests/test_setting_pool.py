import unittest

from tools.setting_pool import pool


class PoolTests(unittest.TestCase):
    def test_all_duplicates_removed_originals_preserved(self):
        labels = ['Ｂeta  Mode', 'Straße  １', '重复标签', 'Alpha', 'STRASSE 1', '重复标签']
        before = labels.copy()
        self.assertEqual(pool(labels, []), ['Ｂeta  Mode', 'Alpha'])
        self.assertEqual(labels, before)

    def test_normalized_length_and_masks(self):
        labels = ['三字符', 'a   b', 'abß', '四个字符', '选项■一', '◆测试标签', '已隐藏，不可选择']
        self.assertEqual(pool(labels, []), ['abß', '四个字符'])

    def test_literal_substring_in_one_finding_only(self):
        known = ['前缀ＳTRASSE  2后缀', '选项 A+B，末尾', '开头，蓝色']
        labels = ['Straße 2', 'A+B，末尾', '末尾 开头', '蓝色选项', 'AAAB，末尾']
        self.assertEqual(pool(labels, known), labels[2:])

    def test_limits_and_types(self):
        self.assertEqual(pool([], []), [])
        labels = [f'标签{i:03}' for i in range(256)]
        self.assertEqual(pool(labels, ['无关'] * 256), labels)
        for bad in (labels + ['超限'], ('标签',), '文本', [None], [False]):
            with self.assertRaises(ValueError):
                pool(bad, [])
            with self.assertRaises(ValueError):
                pool([], bad)

    def test_validate_even_excluded_labels(self):
        for bad in ('', 'x' * 97, ' 前缀', 'a\nb', '■＠', '已隐藏/测试'):
            with self.subTest(label=bad), self.assertRaises(ValueError):
                pool([bad, bad], [bad])
