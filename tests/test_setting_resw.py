import unittest
import pyexpat
from xml.sax.saxutils import escape

from tools.setting_resw import labels


def resource(body):
    return f'<root>{body}</root>'.encode('utf-8')


class ParserGate(unittest.TestCase):
    def test_parser_version(self):
        if pyexpat.version_info < (2, 7, 2):
            with self.assertRaises(ValueError):
                labels(resource(''))
        else:
            self.assertEqual(labels(resource('')), [])


@unittest.skipIf(pyexpat.version_info < (2, 7, 2), 'requires updated Expat')
class ReswTests(unittest.TestCase):
    def test_direct_labels_in_order(self):
        raw = resource('''
            <data name="A.Header" xml:space="preserve"><value>设置</value><comment>note</comment></data>
            <group><data name="A.Header"><value>nested</value></data></group>
            <data name="B.Content"><value>Sound &amp; display</value></data>
            <data name="C.Title"><value>设置</value></data>
            <data name="D.Title"><value>About</value></data>
            <data name="E.title"><value>wrong case</value></data>
            <data name="F.Title.More"><value>wrong suffix</value></data>
            <data><value>unnamed</value></data>''')
        self.assertEqual(['设置', 'Sound & display', 'About'], labels(b'\xef\xbb\xbf' + raw))

    def test_duplicate_keys_before_filtering(self):
        for key in ('A.Title', 'B.Other'):
            with self.subTest(key=key), self.assertRaises(ValueError):
                labels(resource(f'<data name="{key}" type="ignored"/>'
                                f'<data name="{key}"><value>Label</value></data>'))

    def test_skip_typed_references_and_mixed_content(self):
        self.assertEqual([], labels(resource('''
            <data name="A.Title" type="System.Resources.ResXFileRef"><value>File</value></data>
            <data name="B.Header" mimetype=""><value>Binary</value></data>
            <data name="C.Content"><value>A</value><value>A</value></data>
            <data name="D.Title"><value>before<b/>after</value></data>
            <data name="E.Title"><comment><value>nested</value></comment></data>
            <data name="F.Title"><value href="file:ignored">link</value></data>
            <data name="G.Title"><value>text</value>tail</data>
            <data name="H.Title"><value type="string">typed</value></data>''')))

    def test_text_filter(self):
        texts = ['', ' ', ' padded', 'tab\tstop', 'line\nbreak', 'x\u202e', 'x' * 97,
                 'Open {0}', '%1!s!', '%s', '$1', '<b>text</b>', r'C:\dir', r'\\host\share',
                 '../dir', '/tmp', 'https://example.invalid', 'www.example.invalid',
                 'ms-resource:Label', 'x' * 96]
        body = ''.join(f'<data name="{i}.Title"><value>{escape(text)}</value></data>'
                       for i, text in enumerate(texts))
        self.assertEqual(['x' * 96], labels(resource(body)))

    def test_invalid_documents(self):
        for raw in (b'<other/>', b'<root>', b'<root>\xff</root>', '<root/>'.encode('utf-16'),
                    b'<!DOCTYPE root SYSTEM "file:ignored"><root/>',
                    b'<root/>' + b' ' * 262144, resource('<x/>' * 4096)):
            with self.subTest(prefix=raw[:32]), self.assertRaises(ValueError):
                labels(raw)
