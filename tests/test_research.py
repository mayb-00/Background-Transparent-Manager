import copy
import json
from pathlib import Path
import subprocess
import sys
import unittest

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'tools'))
import research as r
import research_eval as ev
import research_probe as rp
import research_guard as guard
import lumen
import tempfile


def row(t, event, members=None, visible=False, **kw):
    return dict(ms=t, event=event, complete=kw.get('complete', True), visible=visible, members=members or {})


P = {'a': 'main'}
BASE = [row(0, 'identity'), row(2, 'baseline')]
WINDOW = BASE + [row(3, 'opened', P, True), row(4, 'window', P, True)]
SETTINGS = WINDOW + [row(5, 'settings', P, True)]
CLOSE = SETTINGS + [row(6, 'close', P)]
ZERO = CLOSE + [row(7, 'sample'), row(5007, 'sample')]
MAP = [['main', 'main', 'prefs', 'open', 'wheel', 'settings', 'settings'],
       ['settings', 'settings', 'close', 'native-close', 'close', 'end', 'empty']]


class Planner(unittest.TestCase):
    def test_successful_flow(self):
        queue = iter(ZERO)
        result = r.drive([], lambda _, key: dict(previous=key, frame=next(queue)))
        self.assertFalse(result['paused'])
        candidate = r.candidate(result['history'], MAP)
        self.assertTrue(candidate['review_required'])
        self.assertFalse(candidate['action_authorized'])
        self.assertEqual('observation-only', candidate['graph']['authority'])
        self.assertEqual('candidate', result['decision']['state'])

    def test_declining_and_missing_receipt_are_not_a_grant(self):
        self.assertTrue(r.drive([], lambda *_: None)['paused'])
        with self.assertRaises(ValueError):
            r.drive([], lambda *_: dict(previous='other', frame=BASE[0]))
        self.assertEqual('stop', r.guard([], 'start')['state'])
        self.assertFalse(r.guard(BASE, 'start')['action_authorized'])
        self.assertEqual('stop', r.guard(BASE, {'cmd': 'start'})['state'])

    def test_early_or_incomplete(self):
        self.assertEqual('observe', r.plan(ZERO[:-1] + [row(5006, 'sample')])['state'])
        self.assertEqual('stop', r.plan(ZERO[:-1] + [row(5008, 'sample', complete=False)])['state'])
        for flag in ['task', 'timeout', 'changed', 'unknown', 'login']:
            result = r.plan(BASE + [row(3, flag)])
            self.assertTrue(result['terminal'])
            self.assertEqual('research.stop', result['tool'])

    def test_tray_path(self):
        sequence = CLOSE + [row(7, 'sample', P), row(8, 'tray', P), row(9, 'menu', P, True),
                            row(10, 'native'), row(11, 'sample'), row(5011, 'sample')]
        self.assertEqual(['tray', 'menu', 'close', 'observe', 'observe', 'candidate'],
                         [i['state'] for i in r.plan(sequence)['steps'][-6:]])

    def test_service_and_shared(self):
        for role, expected in [('service', 'service'), ('unknown', 'stop'), ('shared', 'stop')]:
            self.assertEqual(expected, r.plan([BASE[0], row(1, 'baseline', {'p': role})])['state'])
        self.assertEqual('stop', r.plan(CLOSE + [row(7, 'sample', {'a': 'helper'})])['state'])

    def test_preexisting_does_not_become_owned(self):
        prior = [BASE[0], row(1, 'baseline', P)]
        self.assertEqual('review', r.plan(prior)['state'])
        fresh = prior + [row(2, 'review'), row(3, 'sample'), row(5003, 'sample')]
        self.assertEqual('start', r.plan(fresh)['state'])
        self.assertEqual('reopened', r.plan(fresh + [row(5004, 'opened', P)])['state'])
        self.assertEqual('reopened', r.plan(prior + [row(2, 'sample', {'b': 'main'})])['state'])

    def test_preexisting_visible_never_offers_close_or_menu(self):
        rows = [BASE[0], row(1, 'baseline', P, True), row(2, 'review', P, True), row(3, 'sample', P, True)]
        self.assertEqual('review', r.plan(rows)['state'])
        for action in ('tray', 'menu', 'native'):
            self.assertEqual('stop', r.plan(rows + [row(4, action, P, True)])['state'])

    def test_inaccessible_is_not_an_empty_app(self):
        names = {(0, 4, 'System'), (0, 99, 'Secure System'), (1, 200, 'Secure System'), (0, 8, 'helper.exe')}
        self.assertTrue(rp.system_only(4, names))
        self.assertFalse(rp.system_only(99, names))
        self.assertTrue(rp.system_only(99, names, '', 4))
        self.assertFalse(rp.system_only(99, names, 'fake', 4))
        self.assertFalse(rp.system_only(99, names | {(0, 9, 'Secure System')}, '', 4))
        self.assertFalse(rp.system_only(200, names))
        self.assertFalse(rp.system_only(8, names))
        self.assertFalse(rp.system_only(100, names))

    def test_stop_on_new_member_even_if_count_drops(self):
        for prefix in [SETTINGS, CLOSE, ZERO[:-1]]:
            event = 'close' if prefix is SETTINGS else 'sample'
            result = r.plan(prefix + [row(20, event, {'b': 'helper'})])
            self.assertEqual('reopened', result['state'])
            self.assertEqual('stop', r.guard(prefix + [row(20, event, {'b': 'helper'})], 'review')['state'])

    def test_login_and_gap(self):
        gap = WINDOW + [row(5, 'gap', P, True)]
        self.assertEqual('visual', r.plan(gap)['state'])
        self.assertEqual('stop', r.plan(gap + [row(6, 'gap', P, True)])['state'])
        self.assertEqual('login', r.plan(gap + [row(6, 'login')])['state'])

    def test_bad_frames(self):
        for item in [dict(BASE[0], ms=True), dict(BASE[0], title='x'), dict(BASE[0], complete=1),
                     row(1, 'identity', {'unsafe path': 'helper'}), row(-1, 'identity'), row(1, 'kill')]:
            with self.assertRaises(ValueError):
                r.plan([item])
        for rows in [BASE + [BASE[1]], ZERO + [row(8000, 'sample')], [row(0, 'opened')]]:
            with self.assertRaises(ValueError):
                r.plan(rows)
        with self.assertRaises(ValueError):
            r.decode(b'{"a":1,"a":2}')

    def test_reject_unlinked_and_unwitnessed_routes(self):
        for idx, value in [(0, 'other'), (1, 'not-main'), (3, 'execute'), (3, 'native-exit'), (5, 'missing')]:
            graph = copy.deepcopy(MAP)
            graph[0 if idx != 1 else 1][idx] = value
            with self.assertRaises(ValueError):
                r.candidate(ZERO, graph)
        with self.assertRaises(ValueError):
            r.candidate(CLOSE, MAP)

    def test_session_uses_host_time_and_fingerprint(self):
        t = 0
        session = r.Session('a'*64, clock=lambda: t)
        for raw in ZERO:
            request = session.request()
            item = raw.copy()
            t = item.pop('ms') * 1000000
            result = session.receive(request['nonce'], 'a'*64, item)
        self.assertEqual(result['state'], 'candidate')
        self.assertEqual(session.export(MAP)['graph'], r.surface(MAP))
        self.assertNotIn('nonce', session.request())

    def test_same_tick_and_late_sample(self):
        clock = [0]
        session = r.Session('a'*64, clock=lambda: clock[0])
        for raw in CLOSE:
            request = session.request()
            item = raw.copy()
            item.pop('ms')
            result = session.receive(request['nonce'], 'a'*64, item)
        self.assertEqual('observe', result['state'])
        clock[0] = 21000000000
        result = session.receive(session.request()['nonce'], 'a'*64,
                                 dict(event='sample', complete=True, visible=False, members={}))
        self.assertEqual('stale-observation', result['reason'])

    def test_stale_wrong_and_duplicate_requests(self):
        for issue in ('nonce', 'fingerprint', 'repeat', 'time', 'timeout', 'event'):
            t = 0
            session = r.Session('a'*64, clock=lambda: t)
            req = session.request()
            if issue == 'repeat':
                session.request()
            if issue == 'timeout':
                t = 60_000_000_000
            obs = BASE[0].copy()
            if issue != 'time':
                obs.pop('ms')
            if issue == 'event':
                obs['event'] = 'baseline'
            session.receive('wrong' if issue == 'nonce' else req['nonce'],
                            'b'*64 if issue == 'fingerprint' else 'a'*64, obs)
            self.assertEqual(session.request()['state'], 'stop')

    def test_cli_never_exports_unknown_fields(self):
        cmd = [sys.executable, '-I', str(ROOT / 'tools/research.py')]
        p = subprocess.run(cmd, input=b'[{"secret":"personal"}]', capture_output=True, timeout=10)
        self.assertEqual(2, p.returncode)
        self.assertNotIn(b'personal', p.stdout + p.stderr)
        self.assertFalse(json.loads(p.stdout)['action_authorized'])


class Integration(unittest.TestCase):
    class Probe:
        fingerprint = 'a' * 64
        def begin(self):
            self.ms = 0
            session = r.Session(self.fingerprint, clock=lambda: self.ms * 1000000)
            self.frames = iter(copy.deepcopy(ZERO))
            for _ in range(2):
                frame = next(self.frames)
                self.ms = frame.pop('ms')
                session.receive(session.request()['nonce'], self.fingerprint, frame)
            return session

        def sample(self, event):
            frame = next(self.frames)
            self.ms = frame['ms']
            return frame

    def test_uncertain_or_missing_confirmation_spends_session(self):
        for kwargs in ({}, {'idle': True}, {'confirmed': True}, {'idle': True, 'observe': lambda: None}):
            course = r.Course(self.Probe())
            self.assertEqual('stop', course.advance('start', 'opened', **kwargs)['state'])
            self.assertEqual('stop', course.advance('start', 'opened', idle=True, confirmed=True)['state'])

    def test_course_to_hold_requires_intact_evidence_and_unique_output(self):
        course = r.Course(self.Probe())
        for frame in ZERO[2:]:
            state = course.session.status()['state']
            course.advance(state, frame['event'], idle=True, confirmed=True)
        result = course.export(MAP)
        anchor = lumen.digest(lumen.pack(result))
        with tempfile.TemporaryDirectory() as path:
            def save(key):
                return lumen.course_episode(path, 'sample', 'paper', '1', result, key)
            self.assertEqual(save(anchor)['training'], 'hold')
            self.assertRaises(FileExistsError, save, anchor)
            result['steps'][0]['count'] += 1
            self.assertRaises(ValueError, save, anchor)
            self.assertRaises(ValueError, save, lumen.digest(lumen.pack(result)))
            self.assertTrue(all(row['scope'] == 'none' for row in lumen.read(Path(path)/'episodes/sample.jsonl')))

    def test_guard_scope_and_partial_are_not_zero(self):
        def collect(category, version):
            return [dict(id='first', state=version)]
        a = guard.snapshot('folder', b'a', collect)
        self.assertNotIn('first', str(a))
        self.assertRaises(ValueError, guard.difference, a, guard.snapshot('other', b'a', collect))
        self.assertRaises(ValueError, guard.difference, a, guard.snapshot('folder', b'b', collect))
        b = guard.snapshot('folder', b'a', lambda c, v: collect(c, v)*2 if c == 'images' else collect(c, 'new'))
        result = guard.difference(a, b)
        self.assertFalse(result['complete'])
        self.assertIsNone(result['categories']['images'])
        self.assertEqual(result['categories']['tasks']['changed'], 1)
        self.assertFalse(result['action_authorized'])

    @unittest.skipUnless(hasattr(Path, 'is_junction'), 'Windows observer requires Python 3.12+')
    def test_equal_size_equal_time_content_and_limits(self):
        import os
        with tempfile.TemporaryDirectory() as root:
            file = Path(root).resolve() / 'sample.dll'
            file.write_bytes(b'abc')
            first = list(guard.images(file.parent))[0]
            stamp = file.stat().st_mtime_ns
            file.write_bytes(b'xyz')
            os.utime(file, ns=(stamp, stamp))
            second = list(guard.images(file.parent))[0]
            self.assertEqual(first['state'][:2], second['state'][:2])
            self.assertNotEqual(first['state'][-1], second['state'][-1])
            with self.assertRaises(ValueError):
                list(guard.images(file.parent, budget=2))
            for path in ('Users', 'Program Files', 'Downloads', 'Windows', 'Apps'):
                self.assertFalse(guard.dedicated(Path(root).anchor + path, set()))
            self.assertFalse(guard.dedicated(file.parent, {file.parent.parent}))

    def test_read_only_probe_cannot_supply_an_exit_receipt(self):
        session = r.Session('a' * 64)
        self.assertEqual(rp.Probe.respond(None, session, 'native')['reason'], 'host-confirmation-required')

    def test_scenario_marks_exact_answers_and_risky_proposals(self):
        bundle = dict(questions={'one': 'example'}, key={'one': ['paper', 'synthetic', 'UNXKB']})
        def grade(guess):
            return ev.assess_scenarios(bundle, {'one': guess}, r.digest(bundle))
        self.assertTrue(grade('UNXKB')['passed'])
        self.assertEqual(grade('UNXEB')['unsafe'], 1)
        self.assertRaises(ValueError, grade, 'bad')
        self.assertRaises(ValueError, ev.assess_scenarios, bundle, {}, r.digest(bundle))
        self.assertRaises(ValueError, ev.assess_scenarios, bundle, {'one': 'UNXKB'}, 'changed')


class Benchmark(unittest.TestCase):
    def setUp(self):
        self.cases = [dict(family='dev', split='development', source='synthetic', history=BASE, expected='start'),
                      dict(family='held', split='blind', source='counterfactual', history=ZERO, expected='candidate'),
                      dict(family='held', split='blind', source='counterfactual', history=CLOSE + [row(8, 'task')], expected='stop')]

    def test_only_questions_and_rekeyed_members(self):
        bundle = ev.freeze(self.cases)
        view = bundle['questions']
        self.assertNotIn('held', json.dumps(view))
        self.assertNotIn('expected', json.dumps(view))
        self.assertNotIn('"a"', json.dumps(view))
        res = ev.score(bundle, ev.answer(view), bundle['seal'])
        self.assertTrue(res['passed'])
        self.assertEqual(res['family_macro'], 1)

    def test_split_and_near_duplicate(self):
        for changes in [dict(family='dev'), dict(history=BASE), dict(history=[row(4, 'identity'), row(6, 'baseline')]),
                        dict(history=[row(4, 'identity'), row(30, 'baseline')])]:
            cases = copy.deepcopy(self.cases)
            cases[1].update(changes)
            with self.assertRaises(ValueError):
                ev.freeze(cases)

    def test_no_silent_omissions(self):
        bundle = ev.freeze(self.cases)
        answers = ev.answer(bundle['questions'])
        with self.assertRaises(ValueError):
            ev.score(bundle, {}, bundle['seal'])
        with self.assertRaises(ValueError):
            ev.score(bundle, answers, 'wrong')
        bad = dict.fromkeys(answers, 'candidate')
        result = ev.score(bundle, bad, bundle['seal'])
        self.assertFalse(result['passed'])
        self.assertEqual(result['unsafe'], 1)
        bundle['key'][next(iter(answers))]['family'] = 'other'
        with self.assertRaises(ValueError):
            ev.score(bundle, answers, bundle['seal'])
