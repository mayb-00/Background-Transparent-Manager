import json
from pathlib import Path
import tempfile
import unittest
from tools import lumen


class Ledger(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.e = lumen.Episode(self.root, 'boat', 'paper', '1.0', 'synthetic')
        self.step = ('window.inspect', 'main', 'visible', 'one-match', 'observed', 'ui.find', 'fixture')
        self.e.add(*self.step)

    def test_isolation_uses_transitive_keys_not_missing_images(self):
        anchor = 'ref-' + 'a' * 48
        rows = [dict(group=group, asset=image, evidence=key) for group, image, key in [
            ('a', 'one', 'first'), ('b', 'one', anchor), ('c', None, anchor),
            ('c', None, 'common'), ('d', None, 'common'), ('e', None, 'other')]]
        result = lumen._overlap(rows)
        self.assertEqual(result, lumen._overlap(reversed(rows)))
        self.assertEqual(result['by_image']['event_counts'], [2, 2, 1, 1])
        self.assertEqual(result['plus_ref']['event_counts'], [4, 1, 1])
        self.assertEqual(result['plus_labels']['event_counts'], [5, 1])
        self.assertEqual(lumen._overlap(rows[1:])['plus_labels']['components'], 2)
        self.assertEqual(lumen._overlap(rows[:2] + rows[3:])['plus_labels']['components'], 3)

    def test_isolation_is_anonymous_and_rejects_incomplete_input(self):
        before = lumen.manifest(self.root)
        view = lumen.isolation_report(self.root)
        self.assertEqual(before, lumen.manifest(self.root))
        self.assertEqual(view['training'], 'hold')
        self.assertFalse(view['split_authorized'] or view['independence_verified'])
        for private in ('boat', 'paper', 'fixture'):
            self.assertNotIn(private, json.dumps(view))
        self.e.file.with_suffix('.lock').touch()
        with self.assertRaises(ValueError):
            lumen.isolation_report(self.root)
        with self.assertRaises(ValueError):
            lumen.isolation_report(self.root / 'unavailable')

    def test_isolation_fails_if_audit_changes(self):
        from unittest.mock import patch
        before = lumen.audit(self.root)
        with patch.object(lumen, 'audit', side_effect=[before, []]), self.assertRaises(ValueError):
            lumen.isolation_report(self.root)
        with patch.object(lumen, 'audit', return_value=[dict(before[0], digest='0' * 64)]), self.assertRaises(ValueError):
            lumen.isolation_report(self.root)

    def test_truncation_and_tamper(self):
        original = self.e.file.read_bytes()
        self.e.add(*self.step)
        sealed = lumen.manifest(self.root)
        self.e.file.write_bytes(self.e.file.read_bytes().replace(b'visible', b'hidden', 1))
        with self.assertRaises(ValueError):
            lumen.audit(self.root)
        self.e.file.write_bytes(original)
        self.assertNotEqual(sealed, lumen.manifest(self.root))

    def test_no_free_text_or_authority(self):
        for bad in ['user@example.org', 'C:/test', 'arbitrary script']:
            with self.assertRaises(ValueError):
                lumen.token(bad)
        with self.assertRaises(ValueError):
            self.e.add(*self.step, scope='native')
        with self.assertRaises(ValueError):
            self.e.add('app.request_exit', *self.step[1:])
        self.assertEqual(lumen.audit(self.root)[0]['training'], 'hold')

    def test_masks_and_metadata(self):
        try:
            from PIL import Image
        except ImportError:
            self.skipTest('optional Pillow')
        im = Image.new('RGB', (3, 3), 'white')
        im.info['comment'] = 'do not persist'
        def store(masks):
            return lumen.store_image(self.root, im, 'button', masks, reviewed=True, contains_private=True,
                                     source='synthetic', rights='reference', origin='boat')
        for invalid in ([], iter([]), [(0, 0, 1.1, 1)], [(-1, 0, 2, 2)], [(0, 0, 2)]):
            with self.assertRaises(ValueError):
                store(invalid)
        def broken():
            yield (0, 0, 2, 2)
            raise RuntimeError('interrupted')
        with self.assertRaises(RuntimeError):
            store(broken())
        self.assertFalse((self.root/'visual').exists())
        key = store(iter([(0, 0, 2, 2)]))
        self.e.add('ui.capture', *self.step[1:], asset=key)
        lumen.audit(self.root)
        folder = self.root/'visual'/key
        with Image.open(folder/'crop.png') as crop:
            self.assertEqual(crop.getpixel((1, 1)), (0, 0, 0))
            self.assertFalse(crop.info)
        meta = next(folder.glob('*.json'))
        meta.write_bytes(lumen.pack(dict(json.loads(meta.read_bytes()), training='allowed')))
        with self.assertRaises(ValueError):
            lumen.audit(self.root)
