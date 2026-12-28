import copy
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch

from tools import field_course as c


def example(product='paper', run='a'*32):
    sample = dict(id=product, current=True, count=0)
    signal = dict(id=product, run=run, login='NotMatched', actionAuthorized=False)
    with patch.object(c.time, 'monotonic_ns', side_effect=[ms * 1000000 for ms in (0, 0, 100, 200, 300, 500, 6000, 6100)]):
        course = c.FieldCourse(product, 'b'*64)
        for kind, value in zip(c.ORDER, [sample, dict(sample, count=2), dict(stage='settings', status='gap'),
                dict(signal, count=2, state='armed'), dict(method='operator', idle=True),
                dict(signal, state='twice-empty', count=0, wake='member-exit', elapsedMs=5555,
                     samples=[dict(Ms=500, Count=0), dict(Ms=5500, Count=0)]), sample]):
            course.add(kind, value)
    packet, anchor = course.freeze()
    return packet, dict(anchor=anchor, binding='b'*64)


def rechain(packet):
    prev = c.digest(packet['header'])
    for item in packet['events']:
        item['previous'] = prev
        prev = c.digest(item)
    return c.digest(packet)


class FieldTests(unittest.TestCase):
    def test_historical_navigation_stops_before_a_change(self):
        card = dict(schema='btm-ui-map-1', authority='observation-only', entry='main', scope=dict(version='1'),
                    observations=dict(reviewedFileVersion='2'), pages={
                        'main': dict(routes={'settings': dict(kind='open', expect='options')}),
                        'options': dict(routes={'loop': dict(kind='hover', expect='main'),
                                                'change': dict(kind='confirm', expect='done')}),
                        'done': dict(routes={})})
        raw = json.dumps(card).encode()
        profile = dict(Version='2', ReviewedVersion='2', EvidenceVersion='1',
                       MapDigest=c.hashlib.sha256(raw).hexdigest().upper())
        self.assertEqual(c.map_plan(profile, raw, 'options')['steps'][0]['expect'], 'options')
        self.assertEqual(c.map_plan(profile, raw, 'done')['state'], 'manual-boundary')
        with self.assertRaises(ValueError):
            c.map_plan(profile, raw + b' ', 'options')
        with self.assertRaises(ValueError):
            c.map_plan(dict(profile, Version='3'), raw, 'options')

    def test_scope_and_anchors(self):
        one, ref = example()
        two, ref2 = example('boat')
        out = c.compile_batch([one], {'paper': ref})
        self.assertFalse(out['action_authorized'])
        self.assertEqual(out['products']['paper']['state'], 'exit-observed')
        self.assertEqual(out['training'], 'hold')
        self.assertEqual(out['products']['paper']['final_count'], 0)
        for packets in ([one], [one, one], [one, two]):
            with self.assertRaises(ValueError):  # missing, duplicate product, duplicate observer
                c.compile_batch(packets, {'paper': ref, 'boat': ref2})
        one['events'][2]['data']['status'] = 'candidate'
        with self.assertRaises(ValueError):
            c.review(one, **ref)

    def test_even_rehashed_invalid_events_fail(self):
        old, ref = example()
        for index, field, value in [(0, 'count', False), (0, 'current', 1), (1, 'id', 'another'),
                (3, 'count', 1), (4, 'idle', False), (5, 'run', 'c'*32), (5, 'actionAuthorized', True),
                (5, 'elapsedMs', 300000), (5, 'wake', 'deadline'), (5, 'samples', [{'Ms': 5, 'Count': 0}]),
                (5, 'samples', [{'Ms': 501, 'Count': 0}, {'Ms': 5500, 'Count': 0}])]:
            data = copy.deepcopy(old)
            data['events'][index]['data'][field] = value
            with self.assertRaises(ValueError):
                c.review(data, rechain(data), ref['binding'])

    def test_returned_or_early_stop_is_not_success(self):
        packet, ref = example()
        packet['events'][-1]['data']['count'] = 1
        self.assertEqual(c.review(packet, rechain(packet), ref['binding'])['state'], 'protected')
        study = c.FieldCourse('paper', ref['binding'])
        self.assertEqual(study.add('stop', 'task')['state'], 'protected')
        with self.assertRaises(ValueError):
            study.add('stop', 'service')

    def test_stdin_cannot_choose_its_manifest(self):
        packet, ref = example()
        with tempfile.TemporaryDirectory() as tmp:
            manifest = Path(tmp) / 'expected.json'
            manifest.write_text(json.dumps({'paper': ref}), encoding='utf8')
            for raw, code in [(json.dumps([packet]), 0), ('[{"header":{},"header":{}}]', 2),
                              (json.dumps(dict(packet=packet, **ref)), 2), ('[null]', 2)]:
                p = subprocess.run([sys.executable, '-I', c.__file__, '--manifest', str(manifest)],
                                   input=raw.encode(), capture_output=True, timeout=10)
                self.assertEqual(p.returncode, code)
                self.assertFalse(json.loads(p.stdout)['action_authorized'])
