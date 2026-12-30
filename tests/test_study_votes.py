import json
import unittest

from tools.study_votes import votes


BUNDLE = 'a0' * 32
INDICES = [0, 3, 8, 12]


def receipt(role, challenge, pid, bits, *, indices=INDICES, patch=None, reply=None, item=None):
    items = [dict(index=i, bit=b, reason='合成证据') for i, b in zip(indices, bits)]
    if item:
        items[-1].update(item)
    answer = dict(challenge=challenge, bundle=BUNDLE, items=items)
    answer.update(reply or {})
    data = dict(role=role, pid=pid, profile='test', thinking='medium', provider='openai',
                model='gpt-6.3-astra', ok=True, rc=0, stop='stop', tools=2,
                reply=json.dumps(answer, ensure_ascii=False))
    data.update(patch or {})
    return role, challenge, json.dumps(data, ensure_ascii=False).encode()


def second(role='right', challenge='c' * 32, pid=12, bits=(1, 0, 1, 1), **kwargs):
    return receipt(role, challenge, pid, bits, **kwargs)


FIRST = receipt('left', 'b' * 32, 11, [1, 1, 0, 1])


class StudyVotes(unittest.TestCase):
    def reject(self, other):
        with self.assertRaises(ValueError):
            votes(BUNDLE, INDICES, [FIRST, other], {10})

    def test_intersection_keeps_original_indices(self):
        excluded = {10}
        self.assertEqual(votes(BUNDLE, INDICES, [FIRST, second()], excluded), [0, 12])
        self.assertEqual(excluded, {10})
        no = second(bits=[0] * 4)
        self.assertEqual(votes(BUNDLE, INDICES, [no, FIRST], excluded), [])
        with self.assertRaises(ValueError):
            votes(BUNDLE, INDICES, [no, (*FIRST[:2], b'{}')], excluded)

    def test_arguments_and_independence(self):
        pair = [FIRST, second()]
        for args in [(BUNDLE, INDICES, group, set()) for group in ([], [FIRST], pair + [FIRST])] + [
                (BUNDLE, [False, 3, 8, 12], pair, set()), (BUNDLE, INDICES, pair, {True}),
                (BUNDLE, INDICES, pair, []), (None, INDICES, pair, set())]:
            with self.subTest(args=args), self.assertRaises(ValueError):
                votes(*args)
        for other in [second(role='left'), second(challenge='b' * 32), second(pid=11),
                      second(pid=10), second(challenge='C' * 32), second(challenge='c' * 31),
                      second(role=' '), (), list(second()), (*second()[:2], '{}')]:
            self.reject(other)
        for bundle in (BUNDLE.upper(), BUNDLE[:-1], 'z' * 64):
            both = [receipt(str(i), str(i) * 32, i, [1] * 4, reply={'bundle': bundle}) for i in (1, 2)]
            with self.assertRaises(ValueError):
                votes(bundle, INDICES, both, set())

    def test_envelope(self):
        for key, values in dict(role=['wrong'], profile=['text'], thinking=['low'], provider=['other'],
                                model=['other'], ok=[1, False], failure=[None, False], rc=[False, 0.0, 1],
                                stop=['limit'], tools=[0, True, 1.0, -1], pid=[0, True, 1.0, -1],
                                reply=[{}, '[]', '{} trailing']).items():
            for value in values:
                with self.subTest(key=key, value=value):
                    self.reject(second(patch={key: value}))
        role, challenge, raw = second()
        for key in json.loads(raw):
            data = json.loads(raw)
            del data[key]
            self.reject((role, challenge, json.dumps(data).encode()))

    def test_reply_binding_and_coverage(self):
        for patch in [dict(challenge='b' * 32), dict(bundle='0' * 64), dict(extra=True),
                      dict(items={}), dict(items=[{}] * 4)]:
            self.reject(second(reply=patch))
        for indices in [INDICES[:-1], INDICES + [13], INDICES[::-1], [0, 3, 8, 8], [False, 3, 8, 12]]:
            self.reject(second(indices=indices, bits=[1] * len(indices)))
        for item in [dict(extra=1), dict(index=12.0), dict(reason=None), dict(reason='  '),
                     dict(reason='x\n'), dict(reason='a\rb'), dict(reason='a\u2028b')]:
            self.reject(second(item=item))
        for bit in (True, False, 1.0, 0.0, 2, -1, '1', None):
            self.reject(second(item=dict(bit=bit)))

    def test_strict_json_at_both_layers(self):
        role, challenge, raw = second()
        for bad in [b'\xff', b'[]', raw + b'{}', b'{"ok":true,' + raw[1:],
                    b'{"meta":[{"x":1,"x":1}],' + raw[1:], b'{"meta":NaN,' + raw[1:]]:
            self.reject((role, challenge, bad))
        text = json.loads(raw)['reply']
        for bad in [text + '{}', '```json\n' + text + '\n```',
                    '{"bundle":"' + BUNDLE + '",' + text[1:],
                    text.replace('"bit":', '"b\\u0069t": 1, "bit":', 1)]:
            self.reject(second(patch=dict(reply=bad)))
