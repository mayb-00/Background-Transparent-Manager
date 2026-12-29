import json
import unittest
from tools.setting_strings import dictionary, leads


class StringsTests(unittest.TestCase):
    def test_paired(self):
        a = b'''prefix JSON.parse(`{"x":"Start at login","y":"unused"}`)'''
        b = br'''JSON.parse('{"x":"\u767b\u5f55\u542f\u52a8","z":"\x41"}')'''
        data = leads(a, b, ['start'])
        self.assertEqual('登录启动', data['leads'][0]['label'])
        self.assertIsNone(data['route'])
        self.assertIsNone(data['value'])
        self.assertFalse(data['action_authorized'])
        self.assertEqual('A', dictionary(b)['z'])

    def test_no_execution(self):
        for raw in (b'JSON.parse(`{"x":"${bad}"}`)', b'JSON.parse(variable)',
                    b'JSON.parse(\'{"a":"x"}\'+more)', b'JSON.parse(`{}`);JSON.parse(`{}`)',
                    b'{"x":"x","x":"b"}', b'{"x":false}', b'{"x":{}}', b'[]',
                    br'''JSON.parse('{"x":"\x9Z"}')''', br'''JSON.parse('{"x":"\u12"}')''',
                    b'JSON.parse(`', b'x' * 2097153):
            with self.subTest(raw=raw[:30]), self.assertRaises(ValueError):
                dictionary(raw)

    def test_exclude_non_labels(self):
        raw = json.dumps(dict(a='Start', b='Start now', c='Start %s', d='Start http://x',
                              e='Start\n', f='Start\u202e', g='<Start>')).encode()
        info = leads(raw, raw, ['start'], 1)
        self.assertEqual(2, info['matched'])
        self.assertTrue(info['truncated'])
        self.assertEqual(1, len(info['leads']))

    def test_plain_text_and_escapes(self):
        data = {'caption': 'A \\ "label" and `text`'}
        nested = json.dumps(json.dumps(data))
        self.assertEqual(data, dictionary(f'JSON.parse({nested})'.encode()))
        self.assertEqual({}, {x['label']: 1 for x in leads(b'{"x":"Alpha"}', b'{"y":"Alpha"}', ['al'])['leads']})
