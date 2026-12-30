import unittest

from tools.setting_shards import resolve, split


def labels(n):
    return [f'设置 {i}' for i in range(n)]


class SettingShardTests(unittest.TestCase):
    def test_order_sizes_and_independent_slices(self):
        for n, sizes in ((1, [1]), (255, [255]), (256, [256]), (257, [256, 1]),
                         (2047, [256] * 7 + [255]), (2048, [256] * 8)):
            with self.subTest(n=n):
                items = labels(n)
                shards = split(items)
                self.assertEqual([len(s) for s in shards], sizes)
                self.assertEqual([x for s in shards for x in s], labels(n))
                shards[0].clear()
                self.assertEqual(items, labels(n))

    def test_invalid_labels(self):
        self.assertEqual(split(['字' * 96]), [['字' * 96]])
        for items in (None, 'x', ('x',), [], labels(2049), labels(256) + ['设置 0'],
                      [''], [' '], [' x'], ['x '], ['a\nb'], ['a\x00b'], ['x' * 97], [1], [[]]):
            with self.assertRaises(ValueError):
                split(items)
        with self.assertRaises(ValueError):
            resolve(['x', 'x'], [[0, 0]])

    def test_global_index_and_stop(self):
        for n, index in ((1, 0), (257, 255), (257, 256), (513, 300), (2048, 2047)):
            replies = [[None, None] for _ in range((n + 255) // 256)]
            self.assertEqual(resolve(labels(n), replies), ('stop', None))
            replies[index // 256] = [index % 256] * 2
            self.assertEqual(resolve(labels(n), replies), ('candidate', index))

    def test_conflicts(self):
        stop = [None, None]
        for replies in ([[0, 1], stop], [[None, 0], stop], [stop, [0, None]],
                        [[0, 0], [0, 0]], [[0, 1], [0, 0]], [[1, 1], [None, 0]]):
            self.assertEqual(resolve(labels(257), replies), ('conflict', None))

    def test_strict_reply_shape(self):
        stop = [None, None]
        for replies in (None, (stop,), [], [stop, stop], [None], [(0, 0)], [[]], [[0]], [[0, 0, 0]]):
            with self.assertRaises(ValueError):
                resolve(['x'], replies)

    def test_invalid_indices_even_after_conflict(self):
        for bad in (True, False, 0.0, '0', -1, 256, [], {}):
            for pair in ([bad, 0], [0, bad]):
                with self.assertRaises(ValueError):
                    resolve(labels(256), [pair])
        with self.assertRaises(ValueError):
            resolve(labels(257), [[0, 1], [1, 1]])
