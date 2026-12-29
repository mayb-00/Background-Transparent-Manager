import json
import unittest
from concurrent.futures import ThreadPoolExecutor
from unittest.mock import patch

from tools import setting_discovery as s


class SettingDiscoveryTests(unittest.TestCase):
    def setUp(self):
        self.binding = 'a' * 64
        self.controls = [('toggle', '开播预告'), ('toggle', '接收特价消息'), ('choice', '自动更新')]
        self.pages = [s.page(['设置', '消息'], 'b' * 64, self.controls, 'observed')]
        self.query = s.Inquiry(self.binding, self.pages, '不要折扣消息')
        self.index = next(c['index'] for c in self.query.question()['choices'] if c['name'] == '接收特价消息')

    def answer(self, index):
        return json.dumps(dict(challenge=self.query.challenge, pick=index))

    @patch.object(s.pyexpat, 'version_info', (2, 8, 5))
    def test_layout_drops_defaults_and_commands(self):
        xml = '<Page><CheckBox text="开播预告" checked="1"/><ToggleSwitch Header="接收特价消息"/><CheckBox group="g" text="自动更新"/><Button Text="确认"/></Page>'
        self.assertEqual(self.controls, s.resource(xml.encode()))
        self.assertEqual([], s.resource(b'<CheckBox text="x" label="y"/>'))

    @patch.object(s.pyexpat, 'version_info', (2, 8, 5))
    def test_reject_layout(self):
        for raw in (b'', b'<!DOCTYPE page><page/>', b'<x>', b'<' * 262145, b'<x>\0</x>',
                    b'<?xml version="1.0" encoding="UTF-16"?><x/>', b'<x>' + b'<a/>' * 4096 + b'</x>'):
            with self.assertRaises(ValueError):
                s.resource(raw)

    @patch.object(s.pyexpat, 'version_info', (2, 6, 2))
    def test_outdated_parser(self):
        with self.assertRaises(ValueError):
            s.resource(b'<Page/>')

    def test_stop_disagree_and_duplicate(self):
        for other in ('stop', (self.index + 1) % 3):
            q = s.Inquiry(self.binding, self.pages, '折扣')
            answers = [json.dumps(dict(challenge=q.challenge, pick=x)) for x in (self.index, other)]
            self.assertEqual('unresolved', q.conclude(answers)['state'])
        self.pages[0]['controls'] = [['toggle', '一样']] * 2
        self.query = s.Inquiry(self.binding, self.pages, '例子')
        self.assertEqual('unresolved', self.query.conclude([self.answer(0)] * 2)['state'])

    def test_malformed_reply_is_spent(self):
        for raw in (self.answer(True), self.answer(8), '{}', self.answer(1)[:-1] + ',"pick":1}', 'x' * 161):
            self.query = s.Inquiry(self.binding, self.pages, '折扣')
            with self.assertRaises(ValueError):
                self.query.conclude([raw, raw])
            with self.assertRaises(ValueError):
                self.query.conclude([self.answer(0)] * 2)

    def test_review_rebind(self):
        self.query.question()['choices'][0]['route'].clear()
        c = self.query.conclude([self.answer(self.index)] * 2)
        stamp = s.sha(s.encode(c))
        self.assertEqual(c['preserve'], ['开播预告', '自动更新'])
        self.assertEqual(s.reviewed_hint(c, stamp, self.binding, self.pages),
                         dict(Route='设置 → 消息', Label='接收特价消息', Source='observed'))
        for field, value in [('name', '开播预告'), ('current_value', True), ('action_authorized', True)]:
            bad = {**c, field: value}
            with self.assertRaises(ValueError):
                s.reviewed_hint(bad, stamp, self.binding, self.pages)
        with self.assertRaises(ValueError):
            s.reviewed_hint(c, stamp, '0' * 64, self.pages)
        self.pages[0]['controls'].reverse()
        with self.assertRaises(ValueError):
            s.reviewed_hint(c, stamp, self.binding, self.pages)

    def test_parallel(self):
        def finish(_):
            try:
                return self.query.conclude([self.answer(self.index)] * 2)['state']
            except ValueError:
                return 'spent'
        with ThreadPoolExecutor(8) as pool:
            self.assertCountEqual(['candidate'] + ['spent'] * 7, pool.map(finish, range(8)))
