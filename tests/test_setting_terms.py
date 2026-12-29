import json
import unittest

from tools.setting_strings import leads
from tools.setting_terms import terms


CASES = (
    ('开机自动运行应用', 'Run app at system startup',
     '登录时打开此应用', 'Launch when my computer starts'),
    ('关闭营销通知', 'Disable marketing notifications',
     '接收促销消息', 'Notify me about special offers'),
    ('玩游戏时允许下载', 'Allow downloads during play',
     '游戏期间继续下载', 'Keep downloading while playing'),
    ('下载完自动关机', 'After downloads shut down the computer',
     '全部任务结束后关闭电脑', 'Power off once transfers finish'),
    ('关闭窗口时最小化', 'Minimise on close',
     '点叉后收起到托盘', 'Hide in the system tray instead of quitting'),
)


def paired(rows):
    return tuple(json.dumps(dict(enumerate(column))).encode() for column in zip(*rows))


class SettingTermsTests(unittest.TestCase):
    def test_both_languages_independently_and_no_generic_hits(self):
        # Neutral translations ensure neither language can mask missing terms.
        rows = [(zh, 'Other') for _, _, zh, _ in CASES]
        rows += [('其他', en) for _, _, _, en in CASES]
        rows += [('启动应用 系统设置 自动更新', 'Start app automatically with system updates'),
                 ('消息通知 下载游戏 关闭声音', 'Game download notifications and play sounds'),
                 ('退出程序 窗口设置', 'Close window and exit')]
        first, second = paired(rows)
        for i, (cn, en, _, _) in enumerate(CASES):
            for wish in (cn, en, en.upper()):
                with self.subTest(wish=wish):
                    result = leads(first, second, terms(wish))
                    self.assertEqual(2, result['matched'])
                    self.assertCountEqual([rows[i], rows[i + len(CASES)]], [
                        (r['alternate'], r['label']) for r in result['leads']])

    def test_turn_off_can_negate_play_downloads(self):
        self.assertEqual(terms('下载游戏时关机'), terms('Turn off the PC after downloads'))
        self.assertEqual(terms('游戏期间禁止下载'), terms('Turn off downloads while playing'))

    def test_unknown_literal_ngrams(self):
        first, second = paired([('星砂亮度', 'Other'), ('其他', 'Quasar hue'),
                                ('其他', 'a.b'), ('其他', 'axb')])
        for wish in ('调节星砂', 'disable the quasars', 'a.b'):
            with self.subTest(wish=wish):
                self.assertEqual(1, leads(first, second, terms(wish))['matched'])

    def test_contract(self):
        raw = b'{"k":"Neutral"}'
        for wish in ('', 'x', 'a b', '\t\x00\ud800', 'a\u202eb\nxyz', '界' * 200,
                     'abcdefghijklmnopqrstuvwxyz' * 40, 'ＭＡＲＫＥＴＩＮＧ', '👋🏻'):
            found = terms(wish)
            self.assertEqual(found, terms(wish))
            self.assertEqual(len(found), len(set(found)))
            leads(raw, raw, found)
