import unittest
from copy import deepcopy

from tools.study_audit import verify


def fixture():
    return {
        'schema': 1, 'version': 'v', 'image': 'ab' * 32,
        'action_authorized': False, 'review_required': True,
        'questions': ['q'],
        'rows': [dict(kind='k', source='s', page='p', key='0', label='标', digest='0' * 64)],
        'answers': [dict(state='candidate', index=0, location='l', reason='r')],
    }


class VerifyTests(unittest.TestCase):
    def setUp(self):
        self.package = fixture()
        self.row = self.package['rows'][0]
        self.answer = self.package['answers'][0]

    def reject(self, obj, field, *values):
        original = obj[field]
        for value in values:
            with self.subTest(field=field, value=value):
                obj[field] = value
                with self.assertRaises(ValueError):
                    verify(self.package)
        obj[field] = original

    def test_valid_unchanged(self):
        self.assertIsNone(verify(self.package))
        self.assertEqual(self.package, fixture())

    def test_exact_fields(self):
        for obj in (self.package, self.row, self.answer):
            for key in list(obj):
                original = obj.pop(key)
                with self.assertRaises(ValueError):
                    verify(self.package)
                obj[key] = original
            obj['extra'] = None
            with self.assertRaises(ValueError):
                verify(self.package)
            del obj['extra']

    def test_types_and_flags(self):
        with self.assertRaises(ValueError):
            verify([])
        self.reject(self.package, 'schema', True, 1.0, 2, '1')
        self.reject(self.package, 'version', '', 1, None)
        self.reject(self.package, 'action_authorized', True, 0, None)
        self.reject(self.package, 'review_required', False, 1, None)
        self.reject(self.package, 'rows', None, (self.row,), [None])
        self.reject(self.package, 'answers', [], [self.answer] * 2, (self.answer,), [1])
        self.reject(self.package, 'questions', [], [1], 'q', ('q',))

    def test_digests(self):
        for obj, field in ((self.package, 'image'), (self.row, 'digest')):
            self.reject(obj, field, None, 'A' * 64, 'g' * 64, '0' * 63, '1' * 65,
                        '0' * 64 + '\n', '１' * 64)

    def test_text_and_candidate(self):
        bad = ('', None, 1, 'a\n', '\x00', 'a\u200b')
        for field in self.row.keys() - {'digest'}:
            self.reject(self.row, field, *bad)
        self.reject(self.answer, 'reason', *bad)
        self.reject(self.answer, 'location', *bad)
        self.reject(self.answer, 'state', [], None, 'other')
        self.reject(self.answer, 'index', True, False, -1, 1, 0.0, '0', None)
        self.reject(self.package, 'rows', [])

    def test_non_candidates(self):
        self.package['rows'] = []
        for state in ('stop', 'conflict'):
            self.answer.update(state=state, index=None, location='')
            self.assertIsNone(verify(self.package))
            self.reject(self.answer, 'index', 0, False)
            self.reject(self.answer, 'location', None, 'x', [])
            self.reject(self.answer, 'reason', '', '\t', None)

    def test_duplicates_ignore_field_order(self):
        other = dict(reversed(self.row.items()))
        self.package['rows'].append(other)
        with self.assertRaises(ValueError):
            verify(self.package)
        for field in self.row:
            other.update(self.row)
            other[field] = 'a' * 64
            self.assertIsNone(verify(self.package))

    def test_limits(self):
        self.package['questions'] = ['q'] * 10
        self.package['answers'] = [deepcopy(self.answer) for _ in range(10)]
        self.assertIsNone(verify(self.package))
        self.package['questions'].append('q')
        self.package['answers'].append(self.answer)
        with self.assertRaises(ValueError):
            verify(self.package)
        self.package = fixture()
        self.package['rows'] = [dict(self.row, key=str(i)) for i in range(4096)]
        self.package['answers'][0]['index'] = 4095
        self.assertIsNone(verify(self.package))
        self.package['rows'].append(dict(self.row, key='4096'))
        with self.assertRaises(ValueError):
            verify(self.package)
