import json
import unittest

from tools.setting_proposals import resolve


LABELS = ['自动启动', '提示音', '深色模式', '通知']
CHALLENGE = 'abcdef012345' * 2


def proposal(index, wish, topic='Settings'):
    return dict(index=index, topic=topic, wish=wish)


def reply(*items):
    return json.dumps(dict(challenge=CHALLENGE, items=items), ensure_ascii=False)


class ProposalTests(unittest.TestCase):
    def test_empty(self):
        self.assertEqual(resolve(LABELS, CHALLENGE, [reply(), reply()]),
                         dict(total=0, duplicates=0, conflicts=[], accepted=[]))

    def test_order_and_first_wish(self):
        a = proposal(3, '想关闭消息提醒')
        b = proposal(0, '开机后自动运行', 'Startup')
        c = proposal(2, '晚上希望界面暗一点')
        replies = [reply(a, b), reply(c, proposal(3, '不想收到通知'))]
        self.assertEqual(resolve(LABELS, CHALLENGE, replies),
                         dict(total=4, duplicates=1, conflicts=[], accepted=[a, b, c]))

    def test_topic_conflict(self):
        keep = proposal(1, '希望静音')
        replies = [reply(proposal(0, '希望自动运行'), keep),
                   reply(proposal(0, '登录后自动运行', 'Startup'))]
        self.assertEqual(resolve(LABELS, CHALLENGE, replies),
                         dict(total=3, duplicates=0, conflicts=[0], accepted=[keep]))

    def test_wish_conflict_includes_redundant_proposals(self):
        wish = '不希望被打扰'
        replies = [reply(proposal(3, '屏蔽提醒'), proposal(1, wish)),
                   reply(proposal(3, wish), proposal(0, wish, 'Startup'))]
        self.assertEqual(resolve(LABELS, CHALLENGE, replies),
                         dict(total=4, duplicates=1, conflicts=[0, 1, 3], accepted=[]))

    def test_normalized_label_copy_at_another_index(self):
        labels = ['Ａuto  Start', '通知']
        with self.assertRaises(ValueError):
            resolve(labels, CHALLENGE, [reply(proposal(1, 'auto START')), reply()])

    def test_normalized_conflict_preserves_original_survivor(self):
        keep = proposal(2, '开启 DARK  Mode')
        replies = [reply(keep, proposal(3, '关闭 ＡPP  提醒')),
                   reply(proposal(1, '关闭 app 提醒'))]
        self.assertEqual(resolve(LABELS, CHALLENGE, replies),
                         dict(total=3, duplicates=0, conflicts=[1, 3], accepted=[keep]))

    def test_masked_or_nonprintable_wishes(self):
        for wish in ('关闭■提醒', '关闭◆提醒', '关闭已隐藏提醒', '关闭\u00a0提醒', '关闭\u200b提醒'):
            with self.subTest(wish=wish), self.assertRaises(ValueError):
                resolve(LABELS, CHALLENGE, [reply(), reply(proposal(1, wish))])

    def test_identical_proposals(self):
        item = proposal(1, '不要发出声音')
        self.assertEqual(resolve(LABELS, CHALLENGE, [reply(item)] * 2),
                         dict(total=2, duplicates=1, conflicts=[], accepted=[item]))

    def test_inputs(self):
        for challenge in (None, CHALLENGE.upper(), 'a'*23, 'g'*24, CHALLENGE+'\n'):
            raw = json.dumps(dict(challenge=challenge, items=[]))
            with self.assertRaises(ValueError):
                resolve(LABELS, challenge, [raw, raw])
        for replies in ([], [reply()], [reply()]*3, (reply(), reply())):
            with self.assertRaises(ValueError):
                resolve(LABELS, CHALLENGE, replies)
        for labels in ('标签', [None]):
            with self.assertRaises(ValueError):
                resolve(labels, CHALLENGE, [reply(), reply()])

    def test_raw_schema(self):
        item = proposal(1, '希望静音')
        raw = reply(item)
        for bad in (None, {}, raw.encode(), raw + ' trailing', '[]', '{}',
                    raw.replace(CHALLENGE, '0'*24), raw.replace('[', 'null, "other": ['),
                    reply().replace('[]', '{}'), raw.replace('{', '{"extra":0,', 1),
                    raw.replace('"items":', '"items":[], "items":'),
                    raw.replace('"index":', '"\\u0069ndex":1, "index":'),
                    reply(dict(item, extra=True)), reply({'index': 1}), reply(None),
                    reply(item, proposal(1, '关闭声音', 'Startup')),
                    reply(item, proposal(2, '调暗界面'), proposal(3, '关闭提醒'))):
            with self.subTest(bad=bad), self.assertRaises(ValueError):
                resolve(LABELS, CHALLENGE, [raw, bad])

    def test_item_values(self):
        for key, values in [('index', [False, True, -1, len(LABELS), 1.0, '1', None]),
                            ('topic', ['startup', 'Other', [], None]),
                            ('wish', ['', None, 'x'*97, ' 前导', 'a\nb', 'a＠b', 'https://a',
                                      'a\u202eb', *LABELS])]:
            for value in values:
                item = proposal(1, '希望静音')
                item[key] = value
                with self.subTest(key=key, value=value), self.assertRaises(ValueError):
                    resolve(LABELS, CHALLENGE, [reply(item), reply()])
