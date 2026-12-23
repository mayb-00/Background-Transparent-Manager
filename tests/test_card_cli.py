import json
import os
from pathlib import Path
import subprocess
import tempfile
import unittest


ROOT = Path(__file__).resolve().parents[1]
APP = ROOT / 'src/BTM.App/bin/Release/net10.0-windows/BTM.exe'


@unittest.skipUnless(os.name == 'nt' and APP.exists(), 'requires Windows Release build')
class CardCommandTests(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory(dir=ROOT)
        self.addCleanup(folder.cleanup)
        self.cards = []
        for i in range(2):
            path = Path(folder.name) / f'synthetic{i}.btmcard'
            card = dict(Schema=1, Name='PrivateName', Folder=f'PrivateFolder{i}', Publisher='PrivateOrg', Version='PrivateBuild',
                        Components=[dict(File='app.exe', Role='Main', Label='PrivateLabel')], Services=['PrivateService'])
            path.write_text(json.dumps(card), encoding='utf-8')
            self.cards.append(path)

    def invoke(self, code, *args):
        result = subprocess.run([APP, *args], capture_output=True, timeout=15)
        self.assertEqual(result.returncode, code)
        self.assertNotIn(b'Private', result.stdout)
        self.assertNotIn(b'synthetic', result.stdout)
        return json.loads(result.stdout) if result.stdout else None

    def test_offline_overlap_no_raw_fields(self):
        result = self.invoke(0, '--plan-cards', *self.cards)
        self.assertFalse(result['local'])
        self.assertEqual([1, 2], [r['index'] for r in result['results']])
        for row in result['results']:
            self.assertIsNone(row['processes'])
            self.assertIsNone(row['work'])
            self.assertIsNone(row['turns'])
            self.assertEqual('L0', row['Level'])
            self.assertIsNone(row['candidates'])
            self.assertIn('CheckIdentity', row['Steps'])
            self.assertIn('ReviewSharing', row['Steps'])
            self.assertIn('SharedService', [e['Finding'] for e in row['Evidence']])

    def test_survey_does_not_accept_targets_or_launch_modes(self):
        for extra in (str(self.cards[0]), '--launch', '--study-cards'):
            self.assertIsNone(self.invoke(2, '--survey-apps', extra))

    def test_protocol_names_only_select_questions(self):
        card = json.loads(self.cards[0].read_text(encoding='utf-8'))
        card['Components'][0]['File'] = 'steam.exe'
        self.cards[0].write_text(json.dumps(card), encoding='utf-8')
        row = self.invoke(0, '--plan-cards', self.cards[0])['results'][0]
        self.assertEqual('L0', row['Level'])
        self.assertEqual({'Comparison': 'GameCloud', 'Cycles': 0, 'Needs': ['Identity', 'VerifyTask']}, row['protocol'])
        self.assertNotIn('steam', json.dumps(row).lower())

    def test_reject_duplicate_or_bad_set_before_sampling(self):
        self.assertEqual(self.invoke(1, '--study-cards', *self.cards, self.cards[0])['error'], 'invalid-card-set')
        self.cards[1].write_text('{}', encoding='utf-8')
        self.assertEqual(self.invoke(1, '--plan-cards', *self.cards)['error'], 'invalid-card-set')

    def test_missing_install_is_not_zero_eligible_candidates(self):
        result = self.invoke(1, '--discover-cards', *self.cards)
        self.assertTrue(result['local'] and result['incomplete'])
        for row in result['results']:
            self.assertEqual('L0', row['Level'])
            self.assertIsNone(row['candidates'])
            self.assertIsNone(row['Components'][0]['Instances'])

    def test_anonymous_version_drift(self):
        card = json.loads(self.cards[0].read_text(encoding='utf-8'))
        card['Version'] = 'PrivateNext'
        card['Components'].append(dict(File='extra.exe', Role='Background', Label='PrivateHelper'))
        self.cards[1].write_text(json.dumps(card), encoding='utf-8')
        delta = self.invoke(0, '--compare-cards', *self.cards)['delta']
        self.assertEqual(1, delta['Added'])
        self.assertTrue(delta['VersionChanged'] and delta['RestartEvidence'])
        self.assertFalse(delta['IdentityChanged'])

    def test_missing_install_never_reports_quiet_or_task_evidence(self):
        result = self.invoke(1, '--study-cards', *self.cards)
        for row in result['results']:
            self.assertIsNone(row['work'])
            self.assertIsNone(row['turns'])
            self.assertIsNone(row['state'])

    def test_trace_rejects_before_sampling(self):
        self.assertEqual('invalid-card-set', self.invoke(1, '--trace-cards', *self.cards, self.cards[0])['error'])
        self.assertIsNone(self.invoke(2, '--readiness', '--trace-cards'))

    def test_await_never_launches_or_trusts_missing_install(self):
        self.assertEqual('usage', self.invoke(2, '--await-card', *self.cards)['state'])
        self.assertEqual('usage', self.invoke(2, '--launch', '--await-card')['state'])
        result = self.invoke(1, '--await-card', self.cards[0])
        self.assertEqual({'state': 'unavailable', 'source': 'unverified', 'creationToSampleMs': None}, result)

    def test_limit_and_mixed_modes(self):
        self.assertEqual(self.invoke(2, '--plan-cards', *self.cards * 9)['error'], 'usage')
        self.assertIsNone(self.invoke(2, '--readiness', '--plan-cards'))
