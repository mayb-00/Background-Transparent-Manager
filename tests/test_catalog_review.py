"""Synthetic research tree only: no installed apps, real catalogs, or user profiles."""
import hashlib
import json
import os
from pathlib import Path
import subprocess
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[1]
SEAL = ROOT / 'tools/catalog/bin/Release/net10.0/Seal.dll'


def digest(path):
    return hashlib.sha256(path.read_bytes().replace(b'\r\n', b'\n')).hexdigest().upper()


def save(path, data):
    path.write_bytes(json.dumps(data, ensure_ascii=False).encode())


class CatalogReview(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.out = self.root / 'out'
        studies = self.root / 'processes'
        self.profile = studies / 'profiles/player.json'
        self.map = self.root / 'ui-maps/player.json'
        self.register = studies / 'review.json'
        self.study = studies / 'player.md'
        self.report = studies / 'field.md'
        self.profile.parent.mkdir(parents=True)
        self.map.parent.mkdir()
        self.study.write_bytes(b'synthetic\n')
        self.report.write_bytes(b'field\n')
        self.graph = dict(schema='btm-ui-map-1', authority='observation-only', entry='main',
                          scope=dict(product='Player', publisher='Example Co', version='1.0'),
                          observations=dict(reviewedFileVersion='2.0'),
                          pages=dict(main=dict(recognize='player', routes=dict(menu=dict(
                              expect='main', kind='open', locator='menu', evidence='observed')))))
        self.card = dict(Id='player', Name='Player', Folder='Example\\Player', Version='2.0',
                         ReviewedVersion='2.0', EvidenceVersion='1.0', Guide='guide', MenuExit='退出播放器',
                         Residual='helper.exe', StudyDigest=digest(self.study),
                         Images=[dict(File=f + '.exe', Signer='Example Co', Digest='A' * 64)
                                 for f in ('main', 'helper')])
        self.entry = dict(Id='player', Version='2.0', FieldRoutes=['operator', 'residual'],
                          Evidence=[dict(Report='field', Digest=digest(self.report))])
        self.book = dict(Schema=1, Entries=[self.entry])
        self.refresh()

    def refresh(self):
        save(self.map, self.graph)
        self.card['MapDigest'] = digest(self.map)
        save(self.profile, self.card)
        self.entry['Digest'] = digest(self.profile)
        save(self.register, self.book)

    def invoke(self, audit=False):
        args = ['--audit', self.root] if audit else [self.root, self.out]
        return subprocess.run([os.environ.get('BTM_DOTNET', 'dotnet'), SEAL, *args],
                              capture_output=True, timeout=20)

    def reject(self, stage):
        for audit in (True, False):
            r = self.invoke(audit)
            self.assertEqual(r.returncode, 1, r)
            self.assertFalse(r.stdout)
            error = json.loads(r.stderr)
            self.assertEqual(error['Stage'], stage)
            self.assertFalse(error['ActionAuthorized'])
            self.assertNotIn(str(self.root).encode(), r.stderr)
            self.assertFalse(self.out.exists())

    def test_same_checks_no_output_then_seal(self):
        self.report.write_bytes(b'field\r\n')
        before = {p: p.read_bytes() for p in self.root.rglob('*') if p.is_file()}
        r = self.invoke(True)
        self.assertEqual(r.returncode, 0, r)
        self.assertEqual(before, {p: p.read_bytes() for p in self.root.rglob('*') if p.is_file()})
        result = json.loads(r.stdout)
        self.assertEqual(result['Mode'], 'synthetic')
        self.assertFalse(result['ActionAuthorized'])
        self.assertEqual(result['Results'][0]['DeclaredFieldRoutes'], ['operator', 'residual'])
        self.assertTrue(result['Results'][0]['MenuConfigured'])
        self.assertGreater(result['Results'][0]['Checks'], 25)
        self.assertEqual(self.invoke().returncode, 0)
        self.assertEqual(sorted(p.name for p in self.out.iterdir()), ['edition.json', 'edition.pin', 'edition.sig'])
        data = (self.out / 'edition.json').read_bytes()
        self.assertEqual(hashlib.sha256(data).digest(), (self.out / 'edition.pin').read_bytes()[:32])
        self.assertNotIn(b'FieldRoutes', data)
        self.assertEqual(self.invoke().returncode, 2)

    def test_task_questions_require_a_second_generation_review(self):
        self.card['TaskChecks'] = ['Download', 'Edit']
        self.refresh()
        self.reject('profile')
        self.book['Schema'] = 2
        del self.card['TaskChecks']
        self.refresh()
        self.reject('profile')
        for value in (None, [], ['Audio', 'Audio'], ['audio'], ['Start'], [1]):
            self.card['TaskChecks'] = value
            self.refresh()
            self.reject('profile')
        self.card['TaskChecks'] = ['Playback', 'Download']
        self.refresh()
        self.assertEqual(self.invoke(True).returncode, 0)
        self.assertEqual(self.invoke().returncode, 0)
        edition = json.loads((self.out / 'edition.json').read_bytes())
        self.assertEqual(edition['Schema'], 2)
        profile = edition['Profiles'][0]
        self.assertEqual(profile['TaskChecks'], self.card['TaskChecks'])

    def test_close_preference_requires_reviewed_page_and_generation(self):
        self.book['Schema'] = 3
        self.card['TaskChecks'] = ['Playback']
        self.refresh()
        self.reject('profile')
        for item in (None, {}, dict(Page='', Route='Settings'), dict(Page='main', Route=''),
                     dict(Page='main', Route='one\ntwo'), dict(Page='main', Route='route', Selected=True)):
            self.card['ClosePreference'] = item
            self.refresh()
            self.reject('profile')
        self.card['ClosePreference'] = dict(Page='not-in-map', Route='Settings')
        self.refresh()
        self.reject('map')
        self.card['ClosePreference'] = dict(Page='', Route='')
        self.refresh()
        self.assertEqual(self.invoke(True).returncode, 0)
        self.book['Schema'] = 2
        self.refresh()
        self.reject('profile')
        self.book['Schema'] = 3
        self.card['ClosePreference'] = dict(Page='main', Route='Settings')
        self.refresh()
        self.assertEqual(self.invoke().returncode, 0)
        row = json.loads((self.out / 'edition.json').read_bytes())['Profiles'][0]
        self.assertEqual(row['ClosePreference'], self.card['ClosePreference'])

    def test_missing_extra_and_duplicate(self):
        self.profile.unlink()
        self.reject('inventory')
        self.refresh()
        self.profile.with_name('extra.json').write_bytes(self.profile.read_bytes())
        self.reject('inventory')
        self.book['Entries'].append(self.entry)
        self.refresh()
        self.reject('register')

    def test_reviewed_file_drift_even_when_digests_match(self):
        self.card['Version'] = '2.1'
        self.entry['Version'] = '2.1'
        self.refresh()
        self.reject('profile')

    def test_changed_secondary_image(self):
        self.card['Images'][1]['Digest'] = 'B' * 64
        save(self.profile, self.card)
        self.reject('profile')

    def test_missing_or_changed_evidence(self):
        self.report.unlink()
        self.reject('reports')
        self.report.write_bytes(b'changed')
        self.reject('reports')
        self.entry['Evidence'] = []
        self.refresh()
        self.reject('reports')

    def test_evidence_path_escape(self):
        self.entry['Evidence'][0]['Report'] = '../field'
        (self.root / 'field.md').write_bytes(self.report.read_bytes())
        self.refresh()
        self.reject('reports')

    def test_ambiguous_map(self):
        self.map.with_name('player-ui-map.json').write_bytes(self.map.read_bytes())
        self.reject('map')

    def test_shared_alias_map(self):
        self.map.rename(self.map.with_name('player-ui-map.json'))
        alias = dict(self.card, Id='player-ui-map', Folder='Example\\Other')
        other = self.profile.with_name('player-ui-map.json')
        save(other, alias)
        self.study.with_name('player-ui-map.md').write_bytes(self.study.read_bytes())
        self.book['Entries'].append(dict(self.entry, Id=alias['Id'], Digest=digest(other)))
        save(self.register, self.book)
        self.reject('map')

    def test_duplicate_nested_key(self):
        self.map.write_bytes(self.map.read_bytes().replace(b'"entry":', b'"entr\\u0079":"main","entry":'))
        self.card['MapDigest'] = digest(self.map)
        save(self.profile, self.card)
        self.entry['Digest'] = digest(self.profile)
        save(self.register, self.book)
        self.reject('map')

    def test_unreachable_and_missing_map_pages(self):
        self.graph['pages']['orphan'] = dict(recognize='x', routes={})
        self.refresh()
        self.reject('map')
        del self.graph['pages']['orphan']
        self.graph['pages']['main']['routes']['menu']['expect'] = 'lost'
        self.refresh()
        self.reject('map')

    def test_bad_authority_and_version(self):
        self.graph['authority'] = 'execute'
        self.refresh()
        self.reject('map')
        self.graph['authority'] = 'observation-only'
        self.graph['observations']['reviewedFileVersion'] = '1.0'
        self.refresh()
        self.reject('map')

    def test_unreviewed_or_unsupported_action(self):
        for routes in (['guided'], ['launcher', 'residual'], ['unknown'], [], ['residual', 'residual']):
            self.entry['FieldRoutes'] = routes
            self.refresh()
            self.reject('replay')

    def test_tree_replay_and_missing_route(self):
        self.card['Residual'] = ''
        self.card['Images'].extend(dict(File=f + '.exe', Signer='Example Co', Digest='B' * 64)
                                   for f in ('cloud', 'plugin'))
        self.card['Tree'] = dict(Root='cloud.exe', Worker='helper.exe', Plugin='plugin.exe', Marker='/start',
                                 PeerMarker='/peer', HomeMarker='/home', DocumentSwitch='/doc', HomeSwitch='/open')
        self.entry['FieldRoutes'] = ['root', 'peer']
        self.refresh()
        self.reject('replay')
        self.entry['FieldRoutes'].append('document')
        self.refresh()
        self.assertEqual(self.invoke(True).returncode, 0)
