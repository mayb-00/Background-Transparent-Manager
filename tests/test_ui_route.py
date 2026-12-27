import json
from pathlib import Path
import runpy
import subprocess
import sys
import unittest

TOOL = Path(__file__).resolve().parents[1] / 'tools' / 'ui_route.py'
API = runpy.run_path(str(TOOL))


class MapReview(unittest.TestCase):
    def setUp(self):
        self.card = API['load_card']()
        self.group = [['Hyperlink', label, True] for label in ('纸型', '页边', '折痕', '封底')]
        self.query = dict(scope=self.card['scope'].copy(), page='general', route='basic', groups=[self.group])

    def state(self, **changes):
        answer = API['match'](self.card, dict(self.query, **changes))
        self.assertIs(answer['action_authorized'], False)
        return answer['state']

    def test_graph_and_restricted_fields(self):
        pages = self.card['pages']
        reached = {self.card['entry']}
        for _ in pages:
            for key in list(reached):
                for route in pages[key]['routes'].values():
                    self.assertLessEqual(set(route), {'kind', 'expect', 'locator', 'label', 'role', 'siblings', 'restore', 'evidence'})
                    if route['kind'] == 'reversible-choice':
                        self.assertTrue(route['restore'])
                    reached.add(route['expect'])
        self.assertEqual(reached, set(pages))
        self.assertEqual(self.state(page='theme', route='appearance'), 'manual_review')
        self.assertEqual(self.state(page='main', route='close'), 'manual_review')

    def test_only_known_scope_and_complete_siblings(self):
        self.assertEqual(self.state(), 'candidate')
        root = [[['Hyperlink', x, True] for x in ('稿件', '画布', '装订')]]
        for route in ('theme', 'general'):
            self.assertEqual(self.state(page='menu', route=route, groups=root), 'candidate')
        for k, v in [('version', '9'), ('locale', 'en'), ('dpi', 144.0), ('publisher', 'other')]:
            self.assertEqual(self.state(scope={**self.query['scope'], k: v}), 'scope_changed')
        self.assertEqual(self.state(groups=[]), 'absent')
        self.assertEqual(self.state(groups=[self.group, self.group]), 'ambiguous')
        self.assertEqual(self.state(groups=[self.group + [self.group[0]]]), 'ambiguous')
        self.assertEqual(self.state(groups=[self.group[::-1]]), 'layout_changed')
        self.assertEqual(self.state(groups=[self.group[:2], self.group[2:]]), 'layout_changed')
        self.group[0][2] = False
        self.assertEqual(self.state(), 'disabled_or_unknown')
        self.group[0][0] = 'Edit'
        self.assertEqual(self.state(), 'layout_changed')
        self.group[0][2] = 1
        with self.assertRaises(ValueError):
            self.state()

    def test_limits_and_malformed_map(self):
        from unittest.mock import patch
        unknown = [['Hyperlink', '', False]]
        self.assertEqual(self.state(groups=[unknown] * 31 + [self.group]), 'candidate')
        with self.assertRaises(ValueError):
            self.state(groups=[unknown] * 32 + [self.group])
        with self.assertRaises(ValueError):
            self.state(groups=[unknown * 33])
        with self.assertRaises(ValueError):
            self.state(screenshot='private')
        with patch.object(Path, 'read_bytes', return_value=b'{"schema":"btm-ui-map-1","authority":"execute"}'):
            with self.assertRaises(ValueError):
                API['load_card']()

    def test_explicit_card(self):
        self.assertEqual(API['load_card'](API['CARD']), self.card)
        from tempfile import TemporaryDirectory
        with TemporaryDirectory() as temp:
            path = Path(temp) / 'fixture.json'
            path.write_text('[]', encoding='utf8')
            p = subprocess.run([sys.executable, '-I', str(TOOL), '--map', str(path)],
                               input=b'{}', capture_output=True, timeout=10)
            self.assertEqual(p.returncode, 2)
            self.assertFalse(p.stderr)
            self.assertEqual(json.loads(p.stdout), {'state':'invalid', 'action_authorized':False})

    def test_cli_no_echo(self):
        def invoke(raw):
            p = subprocess.run([sys.executable, '-I', str(TOOL)], input=raw, capture_output=True, timeout=10)
            self.assertNotIn(b'private', p.stdout + p.stderr)
            return p.returncode, json.loads(p.stdout)
        code, answer = invoke(json.dumps(self.query).encode())
        self.assertEqual((code, answer['expected_page']), (0, 'basic'))
        other = json.dumps(dict(self.query, groups=[[['Hyperlink', 'private', True]]])).encode()
        self.assertEqual(invoke(other), (0, {'state':'absent', 'action_authorized':False}))
        for raw in (b'{"page":"private","page":1}', b'private' * 3000, b'\xff'):
            self.assertEqual(invoke(raw), (2, {'state':'invalid', 'action_authorized':False}))
