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

    def test_marker_is_not_a_path(self):
        for valid in ['ab1234.exe', 'ab12345.exe']:
            self.assertEqual(valid, probe.alias_name(valid.encode('utf-16-le'), 'ab'))
        for name in ['ab123.exe', 'ab123456.exe', 'ab１２３４.exe', 'ab1234.exe\n', 'ab1234.exe\0',
                     '../ab1234.exe', 'ab1234.exe:stream', '\ufeffab1234.exe', 'ac1234.exe', 'ab1234.exe.exe']:
            with self.assertRaises(ValueError):
                probe.alias_name(name.encode('utf-16-le'), 'ab')
        with self.assertRaises(ValueError):
            probe.alias_name(b'X', 'ab')

    def test_alias_is_read_only_bounded_and_content_pinned(self):
        import tempfile
        from unittest.mock import patch
        with tempfile.TemporaryDirectory() as root, patch.object(probe, 'digest', lambda p, _: p.read_bytes().hex()):
            base = Path(root).resolve() / 'base.exe'
            marker = base.with_name('hint.data')
            alias = base.with_name('ab12345.exe')
            base.write_bytes(b'A' * 32)
            marker.write_bytes(alias.name.encode('utf-16-le'))
            alias.write_bytes(base.read_bytes())
            images = {base: (0, base.read_bytes().hex())}
            spec = dict(template=0, marker=marker.name, prefix='ab')
            result, idx = probe.with_alias(images, spec)
            self.assertEqual((len(images), len(result), idx), (1, 2, 1))
            self.assertEqual(probe.with_alias(result, spec), (result, idx))
            full = {**images, **{base.with_name(f'x{i}.exe'): (i, 'a' * 64) for i in range(1, 16)}}
            with self.assertRaises(ValueError):
                probe.with_alias(full, spec)
            for bad in [dict(spec, template=True), dict(spec, marker='../hint.data'), dict(spec, prefix='ab.*')]:
                with self.assertRaises(ValueError):
                    probe.with_alias(images, bad)
            alias.write_bytes(b'B' * 32)
            with self.assertRaises(ValueError):
                probe.with_alias(images, spec)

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
