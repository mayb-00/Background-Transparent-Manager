import json
from pathlib import Path
import subprocess
import sys
import unittest

from tools.store_routes import plan, project


def data():
    a = dict(product='A00000000001', title='Demo Reader', publisher='Synthetic', route='TencentAndroid',
             installer_id='org.demo.reader', package='org.demo.reader')
    b = dict(a, product='A00000000002', title='Ｄｅｍｏ  reader', route='WPM', installer_id=None, package=None)
    c = dict(a, product='A00000000003', title='Audio', installer_id='org.demo.audio', package='org.demo.audio')
    origin = dict(app=a['package'], entry=a['package'], verified=True, source=True)
    return dict(schema=1, listings=[a, b, c], origins=[origin])


class StoreRouteTests(unittest.TestCase):
    def test_name_collision_is_not_identity_or_shared_runtime(self):
        r = plan(data())
        self.assertEqual([[1, 2]], r['same_title'])
        self.assertEqual([1, 3], r['shared_questions'])
        self.assertEqual('separate-route', r['listings'][1]['status'])
        self.assertEqual([dict(index=1, status='consistent', listing=1)], r['origins'])
        self.assertNotIn('org.demo', json.dumps(r))

    def test_engine_first_install_record_cannot_cover_another_application(self):
        d = data()
        d['origins'][0]['entry'] = d['listings'][2]['package']
        self.assertEqual('conflict', plan(d)['origins'][0]['status'])
        d['origins'][0]['entry'] = 'org.demo.Reader'
        self.assertIsNone(plan(d)['origins'][0]['listing'])

    def test_unverified_and_conflicting_evidence(self):
        for field in ('verified', 'source', 'entry', 'app'):
            d = data()
            d['origins'][0][field] = None
            self.assertEqual('unverified', plan(d)['origins'][0]['status'])
        for field in ('verified', 'source'):
            d = data()
            d['origins'][0][field] = False
            self.assertEqual('conflict', plan(d)['origins'][0]['status'])

    def test_partial_or_conflicting_claim_blocks_unique_assignment(self):
        for other in ('org.demo.audio', 'org.demo.reader', None):
            d = data()
            d['listings'][2].update(installer_id='org.demo.reader', package=other)
            report = plan(d)
            self.assertEqual('ambiguous', report['origins'][0]['status'])
            self.assertEqual([], report['shared_questions'])

    def test_catalog_projection_drops_unneeded_fields(self):
        payload = dict(ProductId='A00000000005', Title='Example', PublisherName='Synthetic',
                       Installer=dict(Type='WindowsUpdate', Id='not-needed', Extra='private'))
        d = dict(schema=1, listings=[project(payload)], origins=[])
        self.assertNotIn('private', json.dumps(d))
        self.assertEqual('separate-route', plan(d)['listings'][0]['status'])
        for route in ('NewInstaller', None, 'TencentAndroid'):
            payload['Installer'] = dict(Type=route)
            d['listings'] = [project(payload)]
            self.assertEqual('unknown', plan(d)['listings'][0]['status'])

    def test_invalid_schema_and_duplicate_ids(self):
        for change in (dict(product='A00000000002'), dict(title='\n'), dict(product='url'),
                       dict(package='../../x'), dict(route='WPM'), dict(extra='bad')):
            d = data()
            d['listings'][0].update(change)
            with self.assertRaises(ValueError):
                plan(d)
        d = data()
        d['origins'][0]['verified'] = 1
        with self.assertRaises(ValueError):
            plan(d)

    def test_offline_catalog_batch_no_payload_echo(self):
        tool = Path(__file__).resolve().parents[1] / 'tools' / 'store_routes.py'
        batch = [dict(Payload=dict(ProductId=x['product'], Title=x['title'], PublisherName=x['publisher'],
                                   Installer=dict(Type=x['route'], Id=x['installer_id'],
                                                  Extras=dict(PackageId=x['package']), Ignored='discard-me')))
                 for x in data()['listings']]
        for payload, code in [(batch, 0), ([None], 2), ([{}], 2), (batch * 43, 2)]:
            q = subprocess.run([sys.executable, tool, '--catalog'], input=json.dumps(payload).encode(),
                               capture_output=True, timeout=10)
            self.assertEqual(code, q.returncode)
            self.assertFalse(q.stderr)
            self.assertNotIn(b'discard-me', q.stdout)
            if not code:
                self.assertEqual([1, 3], json.loads(q.stdout)['shared_questions'])

    def test_cli_input_boundary(self):
        tool = Path(__file__).resolve().parents[1] / 'tools' / 'store_routes.py'
        d = data()
        d['origins'][0]['source'] = None
        for raw, expected in [(b'{"schema":1,"schema":1}', 2), (b' ' * 262145, 2),
                              (json.dumps(d).encode(), 1), (json.dumps(data()).encode(), 0)]:
            q = subprocess.run([sys.executable, tool], input=raw, capture_output=True, timeout=10)
            self.assertEqual(expected, q.returncode)
            self.assertNotIn(b'Synthetic', q.stdout)
            self.assertFalse(q.stderr)
