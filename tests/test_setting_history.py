import hashlib
import json
from pathlib import Path
import runpy
import unittest


API = runpy.run_path(str(Path(__file__).resolve().parents[1] / 'tools' / 'setting_history.py'))
routes = API['routes']


def page(*targets):
    return {'routes': {str(i): dict(kind='open', evidence='observed', expect=t,
                                   label='not returned') for i, t in enumerate(targets)}}


def encode(card):
    return json.dumps(card, ensure_ascii=False).encode()


def review(raw):
    return routes(raw, hashlib.sha256(raw).hexdigest(), '样机', '1')


class History(unittest.TestCase):
    def setUp(self):
        self.pages = {'main': page('settings'), 'settings': page()}
        self.card = dict(schema='btm-ui-map-1', authority='observation-only', entry='main',
                         scope=dict(product='样机', version='1', platform='windows-desktop'),
                         pages=self.pages)

    def test_shortest_only_with_cycles_parallel_edges_and_join(self):
        self.pages.update(main=page('z', 'a', 'a', 'main', 'slow', 'missing'),
                          slow=page('z'), z=page('join'), a=page('main', 'join'),
                          join=page('settings', 'a'))
        self.assertEqual(review(encode(self.card)), [('main', 'a', 'join', 'settings'),
                                                    ('main', 'z', 'join', 'settings')])
        self.card['entry'] = 'settings'
        self.assertEqual(review(encode(self.card)), [('settings',)])

    def test_profile_distinguishes_evidence_and_display_version(self):
        self.card['scope']['publisher'] = 'Vendor'
        self.card['observations'] = {'reviewedFileVersion': '1.0'}
        raw = encode(self.card) + b'\n'
        profile = dict(Name='样机', Version='1.0', ReviewedVersion='1.0', EvidenceVersion='1',
                       MapDigest=hashlib.sha256(raw).hexdigest().upper(),
                       Images=[dict(Signer='Vendor', Digest='A'*64)])
        matched = API['matched']
        self.assertEqual(matched(raw.replace(b'\n', b'\r\n'), profile, 'a'*64, '1.0'), [('main', 'settings')])
        self.assertEqual(matched(raw, profile, 'a'*64, '1'), [])
        self.assertEqual(matched(raw, profile, 'b'*64, '1.0'), [])
        for change in [dict(Images=[]), dict(ReviewedVersion='1'), dict(EvidenceVersion='1.0'),
                       dict(Images=[dict(Signer='Other', Digest='A'*64)]), dict(MapDigest='b'*64)]:
            self.assertEqual(matched(raw, dict(profile, **change), 'a'*64, '1.0'), [])

    def test_no_inferred_edges(self):
        self.pages.update(main=page('main', 'missing', [], 'settings', 'settings', 'settings'),
                          unreachable=page('settings'))
        edges = self.pages['main']['routes']
        edges['3']['kind'] = 'hover'
        edges['4']['evidence'] = 'inferred'
        del edges['5']['evidence']
        self.assertEqual(review(encode(self.card)), [])
        self.pages['main'] = page('settings')
        del self.pages['settings']
        self.assertEqual(review(encode(self.card)), [])

    def test_exact_digest_and_unique_keys(self):
        raw = encode(self.card)
        digest = hashlib.sha256(raw).hexdigest()
        self.assertEqual(review(raw), [('main', 'settings')])
        for data, pin in [(raw + b' ', digest), (raw, digest.upper()), (raw, digest + ' ')]:
            self.assertEqual(routes(data, pin, '样机', '1'), [])
        duplicate = raw.replace(b'"kind":', b'"k\\u0069nd":"hover","kind":')
        for data in (duplicate, b'\xff', b'[]', b'[' * 5000 + b']' * 5000,
                     b'{"extra":NaN,' + raw[1:]):
            self.assertEqual(review(data), [])

    def test_contract_and_scope(self):
        for change in [dict(schema='other'), dict(authority='execute'), dict(entry=[]),
                       dict(scope=None), dict(pages=[]), dict(entry='missing')]:
            self.assertEqual(review(encode({**self.card, **change})), [])
        for change in [dict(product='other'), dict(version=1), dict(version='2'),
                       dict(platform='web')]:
            scope = {**self.card['scope'], **change}
            self.assertEqual(review(encode(dict(self.card, scope=scope))), [])
        self.pages['settings'] = None
        self.assertEqual(review(encode(self.card)), [])

    def test_size_and_graph_limits(self):
        self.assertEqual(review(encode(self.card) + b' ' * API['MAX_BYTES']), [])
        self.pages['main'] = page(*(['settings'] * (API['MAX_ROUTES'] + 1)))
        self.assertEqual(review(encode(self.card)), [])
        self.pages['main'] = page('settings')
        self.pages.update({str(i): page() for i in range(API['MAX_PAGES'])})
        self.assertEqual(review(encode(self.card)), [])

    def test_exponential_paths_rejected_not_truncated(self):
        targets = ['settings']
        for i in range(30):
            layer = [f'a{i}', f'b{i}']
            self.pages.update({name: page(*targets) for name in layer})
            targets = layer
            self.pages['main'] = page(*targets)
            if i == 6:
                self.assertEqual(len(review(encode(self.card))), 128)
        self.assertEqual(review(encode(self.card)), [])


if __name__ == '__main__':
    unittest.main()
