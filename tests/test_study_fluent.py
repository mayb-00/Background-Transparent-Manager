import unittest

from tools.study_fluent import rows


class FluentRowsTests(unittest.TestCase):
    def test_locale_and_archive_scope(self):
        zh = 'one!/part!/locales/zh-CN/ui.ftl'
        en = 'one!/part!/locales/en-US/ui.ftl'
        js = 'one!/part!/src/view.mjs'
        other = 'two!/part!/src/view.js'
        fallback = 'two!/part!/en/ui.ftl'
        files = {
            zh: 'open = 打开\nunused = 未使用'.encode(),
            en: b'open = Open\nclose = Close',
            js: b'lookup("open"); lookup(\'close\');',
            other: b'lookup("open"); lookup("unused");',
            fallback: b'open = Open',
            'one!/part!/fr/ui.ftl': b'open = Ouvrir',
            'one!/part!/nested!/view.js': b'"unused"',
        }
        expected = sorted([(zh, js, 'open', '打开'), (en, js, 'close', 'Close'),
                           (fallback, other, 'open', 'Open')])
        self.assertEqual(rows(files), expected)
        self.assertEqual(rows(dict(reversed(files.items()))), expected)

    def test_attributes_and_multiple_sources(self):
        path = 'zh-CN/text.ftl'
        files = {
            path: ('\ufeff# 标题\r\nmenu-item_2 =\r\n    .accesskey = A\r\n'
                   '    .label = 最近  项目…\r\n    .title = 提示\r\n'
                   'info =\n    .aria-label = 信息\n'
                   'save = 保存\n    .accesskey = S').encode(),
            'a.js': b"'menu-item_2'; 'menu-item_2'; 'save'",
            'b.mjs': b'"menu-item_2"',
            'c.xhtml': b'''<main><p data-l10n-id = 'menu-item_2'/>
                <p\n data-l10n-id="info"/></main>''',
        }
        expected = [(path, source, 'menu-item_2', '最近  项目…')
                    for source in ('a.js', 'b.mjs', 'c.xhtml')]
        expected += [(path, 'c.xhtml', 'info', '信息'), (path, 'a.js', 'save', '保存')]
        self.assertEqual(rows(files), sorted(expected))

    def test_not_references(self):
        files = {
            'en-US/text.ftl': b'item = Item',
            'a.js': br'''item; `item`; "item-extra"; 'xitem'; " item ";
                total / count; // "item"
                /* 'item' */ `call('item')`; /"item"/; "call('item')";
                'escaped \'item\''; "item''',
            'b.xhtml': b'''<!-- <p data-l10n-id="item"/> -->
                <script>"item"</script><p id='item' other-data-l10n-id='item'
                title="data-l10n-id='item'" data-l10n-id='item-extra'/>''',
            'c.txt': b'"item"',
            'd.js': b'\xff"item"',
        }
        self.assertEqual(rows(files), [])

    def test_unsafe_or_nonliteral(self):
        values = ['{ $name }', 'prefix\n    { $name }', '{ -term }',
                  '\n    .label = { other }', '\n    .accesskey = S',
                  '\n    .unknown = hidden', '<b>bold</b>', 'https://invalid',
                  'javascript:invalid', '=SUM(1)', 'a\x00b', 'a\u202eb', 'x' * 201]
        for value in values:
            with self.subTest(value=value):
                self.assertEqual(rows({'zh-CN/t.ftl': f'item = {value}'.encode(),
                                       's.js': b'"item"'}), [])

    def test_selector_and_damaged_translation(self):
        files = {'zh-CN/shared.ftl': 'item = { $n ->\n   *[x] x\n}\n    .label = 选择'.encode(),
                 'en-US/shared.ftl': b'item = Select', 'a.js': b'function f(){return /"item"/;}'}
        self.assertEqual(rows(files), [])
        files['a.js'] = b'lookup("item")'
        self.assertEqual(rows(files)[0][-1], '选择')
        files['zh-CN/shared.ftl'] = b'\xff'
        self.assertEqual(rows(files), [])

    def test_budgets(self):
        files = {'en/t.ftl': b'item = Item', 's.js': b'"item"' + b' ' * (2 << 20)}
        self.assertEqual(rows(files), [])
        files['ok.js'] = b'"item"'
        self.assertEqual(rows(files), [('en/t.ftl', 'ok.js', 'item', 'Item')])
        many = {f'en/{i}.ftl': b'item = Item' for i in range(225)}
        many.update({f'{i}.js': b'"item"' for i in range(225)})
        self.assertEqual(rows(many), [])
