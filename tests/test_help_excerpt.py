import unittest

from tools.help_excerpt import excerpts


class ExcerptsTests(unittest.TestCase):
    def test_whole_text_and_normalization(self):
        raw = ('<p>  First sentence.\nDo <span>n<b>ot</b></span> enable<br>'
               'Straße&nbsp;mode &amp; retry. Last sentence. </p>').encode()
        self.assertEqual(excerpts(raw, ['NOT   enable STRASSE']),
                         ['First sentence. Do not enable Straße mode & retry. Last sentence.'])

    def test_blocks_order_and_exact_dedup(self):
        tags = ['h1', 'h2', 'h3', 'h4', 'p', 'li', 'td']
        html = ''.join(f'<{t}>Example {t}</{t}>' for t in tags)
        html += '<p> Example  p </p><div>Example div</div><p>Other</p><p>example p</p>'
        self.assertEqual(excerpts(html.encode(), ['other', 'EXAMPLE', '']),
                         ['Example ' + t for t in tags] + ['Other', 'example p'])
        self.assertEqual(excerpts(html.encode(), ['  ']), [])
        self.assertEqual(excerpts(html.encode(), []), [])

    def test_structure_and_hidden_subtrees(self):
        tags = 'nav sidebar aside header footer script style template noscript'.split()
        html = ''.join(f'<{t}><p>match</p></{t}>' for t in tags)
        for attr in ['hidden', 'aria-hidden="TRUE"', 'id="doc-sidebar"', 'class="site-nav"',
                     'role="navigation"', 'style="color:red; Display: none!important"',
                     'style="visibility: hidden"', 'class="visually-hidden"']:
            html += f'<div {attr}><div><p>match</p></div></div>'
        html += '<p title="match">irrelevant</p><p>match<span hidden>secret</span> only</p>'
        self.assertEqual(excerpts(html.encode(), ['match']), ['match only'])

    def test_no_markup_attributes_or_urls(self):
        html = '<p><a href="https://example.org" title="extra">Read more</a></p>'
        for bad in ['https://example.org', 'www.example.com', '//example.org', 'example.net',
                    '/help', 'mailto:info@example.org', '&lt;em&gt;', 'https&#58;//localhost']:
            html += f'<p>Read {bad} now.</p>'
        self.assertEqual(excerpts(html.encode(), ['read']), ['Read more'])

    def test_navigation_arrow_is_plain_text(self):
        raw = b'<td>Main -&gt; Preferences -&gt; <strong>Login</strong></td><td>&lt;Login-&gt;</td>'
        self.assertEqual(excerpts(raw, ['login']), ['Main -> Preferences -> Login'])

    def test_nested_and_optional_end_tags(self):
        raw = (b'<ul><li>Item A<ul><li>Item B</li></ul></li><li>Item C<li>Item D</ul>'
               b'<table><tr><td>Item E<td>Item F</tr></table><p>Item G<p>Item H')
        self.assertEqual(excerpts(raw, ['item']), ['Item ' + c for c in 'ABCDEFGH'])

    def test_nested_negation_rejects_entire_parent(self):
        raw = b'<li>Do <p>not</p> enable</li>'
        self.assertEqual(excerpts(raw, ['Do enable']), [])
        self.assertEqual(excerpts(raw, ['Do', 'not', 'enable']), ['not'])

    def test_nested_lists_preserve_prefix_only_without_suffix(self):
        raw = (b'<ul><li>Item <b>A</b><ol><li>Item B<li>Item C</ol> \n</li>'
               b'<li>Item D<ul><li>Item E</li></ul> <span>suffix</span></li>'
               b'<li>Item F</li></ul>')
        self.assertEqual(excerpts(raw, ['item', 'suffix']), ['Item ' + c for c in 'ABCEF'])

    def test_input_limits(self):
        raw = b'<p>match</p>'
        self.assertEqual(excerpts(raw + b'\xff', ['match']), [])
        limit = raw.ljust(2 * 1024 * 1024)
        self.assertEqual(excerpts(limit, ['match']), ['match'])
        self.assertEqual(excerpts(limit + b' ', ['match']), [])

    def test_no_clipping_or_partial_overflow(self):
        def blocks(n, size):
            return ''.join('<p>' + str(i).ljust(size, 'x') + '</p>' for i in range(n)).encode()

        self.assertEqual(excerpts(blocks(1, 513), ['x']), [])
        self.assertEqual(len(excerpts(blocks(20, 10) * 2, ['x'])), 20)
        self.assertEqual(excerpts(blocks(21, 10), ['x']), [])
        self.assertEqual(len(excerpts(blocks(8, 512), ['x'])), 8)
        self.assertEqual(excerpts(blocks(9, 512), ['x']), [])


if __name__ == '__main__':
    unittest.main()
