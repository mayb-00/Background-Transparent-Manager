import json
from pathlib import Path
import sys
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'tools'))
import window_appearance as probe


class Appearance(unittest.TestCase):
    def test_failed_reads_cannot_refund_budget(self):
        budget = probe.Budget(2, 7)
        budget.reserve(3)
        with self.assertRaises(ValueError):
            budget.reserve(5)
        budget.reserve(4)
        self.assertEqual(budget.remaining, 0)
        for size in (0, 1, -1):
            with self.assertRaises(ValueError):
                budget.reserve(size)
        one = probe.Budget(1, 500)
        one.reserve(1)
        with self.assertRaises(ValueError):
            one.reserve(1)

    def test_only_bound_indices(self):
        items = [dict(path=f'image{i}.exe', sha256=str(i) * 64) for i in range(2)]
        self.assertEqual(probe.verify(items, lambda path: path.stem[-1] * 64),
                         {Path(row['path']): (i, row['sha256']) for i, row in enumerate(items)})

    def test_wrong_file_duplicate_or_extra(self):
        one = dict(path='image.exe', sha256='0' * 64)
        for invalid in [[], [one, one], [dict(one, title='ignored')], [dict(one, sha256='1' * 64)],
                        [dict(one, path='../image.exe')], [dict(one, sha256='0' * 63)],
                        [dict(one, path=f'image{i}.exe') for i in range(17)]]:
            with self.assertRaises(ValueError):
                probe.verify(invalid, lambda _: '0' * 64)
        with self.assertRaises(ValueError):
            json.loads('{"path":"one","path":"two"}', object_pairs_hook=probe.unique)
