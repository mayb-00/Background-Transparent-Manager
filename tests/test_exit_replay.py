import json
import tempfile
import unittest
from pathlib import Path

from tools.exit_replay import replay, signal


class ReplayTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.folder = Path(temp.name)

    def log(self, digit, *events):
        name = digit * 32
        path = self.folder / (name + '.log')
        path.write_text(''.join(f'2026-01-01T00:00:{i:02d}.0000000+00:00 {event}\n'
                                for i, event in enumerate(events)), encoding='utf8')
        return name

    def test_identical_signals_cannot_distinguish_restart_from_user_exit(self):
        pair = 'exit main=0 tray=0 deltaMs=184'
        first = self.log('a', 'session-request', 'main-start', pair, 'exit-confirm-shown', 'exit-unconfirmed')
        second = self.log('b', 'session-request', 'main-start', pair, 'exit-review NoResiduals')
        labels = {first + ':1': 'intentional', second + ':1': 'restart'}
        result = replay(self.folder, 1, labels)
        self.assertEqual(result['pair_only_baseline'], {'true_positive': 1, 'false_positive': 1})
        self.assertEqual(result['prompts'], 1)
        self.assertNotIn(first, json.dumps(result))

    def test_missing_signals_and_consent_do_not_assign_intent(self):
        first = self.log('c', 'session-request', 'main-start', 'exit main=0 tray=0 deltaMs=200', 'exit-confirmed',
                         'main-start', 'observation-stop-request tray-menu')
        self.log('d', 'session-request')
        self.log('e', 'session-request', 'round-start 1', 'main-start', 'exit main=1 tray=0 deltaMs=643',
                 'exit-confirmed', 'cleanup-grace-complete', 'cleanup-actions-complete', 'verified cleaned=2 remaining=0',
                 'round-start 2')
        result = replay(self.folder, 1, {first + ':2': 'intentional', 'f' * 32 + ':1': 'crash'})
        self.assertEqual(result['rounds'], 5)
        self.assertEqual(result['unmatched_labels'], 1)
        self.assertEqual(result['signals'], {'missing': 3, 'paired_zero': 1, 'configured_after_tray': 1})
        self.assertEqual(result['pair_only_baseline'], {'unlabelled': 4, 'insufficient': 1})
        self.assertEqual(result['timing_ms']['pair_to_verify'], {'samples': 1, 'median': 4000})
        self.assertEqual(result['timing_ms']['actions']['median'], 1000)

    def test_retention_and_natural_exit_are_not_intent_labels(self):
        pair = 'exit main=0 tray=0 deltaMs=175'
        self.log('a', 'main-start', pair, 'exit-confirm-shown', 'exit-feedback keep')
        self.log('b', 'main-start', pair, 'exit-prompt targets-gone', 'verified cleaned=0 remaining=0')
        self.log('c', 'main-start', pair, 'exit-confirmed', 'cleanup-natural all-exited')
        self.log('d', 'main-start', pair, 'exit-unconfirmed')
        result = replay(self.folder)
        self.assertEqual(result['observed_events'], {'keep': 1, 'targets_gone': 1, 'cleanup_confirmed': 1,
                                                     'natural_during_grace': 1, 'unconfirmed': 1})
        self.assertEqual(result['pair_only_baseline'], {'unlabelled': 4})

    def test_inventory_veto_does_not_count_as_an_answer_or_intent_label(self):
        self.log('e', 'main-start', 'exit main=0 tray=0 deltaMs=175', 'exit-confirm-shown',
                 'exit-prompt inventory-veto', 'paused InvalidOperationException')
        result = replay(self.folder)
        self.assertEqual(result['observed_events'], {'prompt_inventory_veto': 1})
        self.assertEqual(result['prompts'], 1)
        self.assertEqual(result['pair_only_baseline'], {'unlabelled': 1})
        self.assertEqual(result['timing_ms']['pair_to_verify']['samples'], 0)

    def test_stopping_observation_is_not_an_application_exit(self):
        self.log('a', 'main-start', 'tray-observed', 'observation-stop-request main-window')
        self.log('b', 'main-start', 'tray-observed')
        self.log('c', 'main-start', 'exit main=0 tray=0 deltaMs=175', 'round-start 2',
                 'main-start', 'observation-stop-request tray-menu')
        self.log('d', 'main-start', 'observation-stop-request private-value')
        self.log('e', 'main-start', 'observation-stop-request host-closing', 'observation-stop-request disposing')
        result = replay(self.folder)
        self.assertEqual(result['observation_stop_requests'], {'main-window': 1, 'tray-menu': 1, 'unknown': 2})
        self.assertEqual(result['signals'], {'missing': 5, 'paired_zero': 1})
        self.assertEqual(result['observed_events'], {})
        self.assertEqual(result['pair_only_baseline'], {'unlabelled': 6})
        self.assertNotIn('private-value', json.dumps(result))

    def test_timeout_stage_is_never_inferred_from_old_logs_or_query_failure(self):
        prefix = ('main-start', 'tray-observed', 'lock-resume armed', 'lock-resume paused')
        for i, stage in enumerate(['no-unlock', 'late-unlock', 'dispatch', 'recheck', 'private']):
            self.log(str(i), *prefix, 'lock-timeout ' + stage, 'lock-resume timeout')
        self.log('a', *prefix, 'lock-resume timeout', 'observation-stop-request session-lock')
        self.log('b', *prefix, 'lock-resume query-timeout')
        self.log('c', *prefix, 'lock-timeout dispatch', 'lock-timeout recheck', 'lock-resume timeout')
        self.log('d', *prefix, 'lock-resume continued', 'lock-timing waitMs=120000 recheckMs=520 limitSec=180')
        self.log('e', *prefix, 'lock-resume continued', 'lock-timing waitMs=120000 recheckMs=500 limitSec=60')
        r = replay(self.folder)
        self.assertEqual(r['lock_timeout_stages'], {'no-unlock': 1, 'late-unlock': 1, 'dispatch': 1,
                         'recheck': 1, 'unknown': 2, 'not_recorded': 1})
        self.assertEqual(r['timing_ms']['unlock_to_resume'], {'samples': 1, 'median': 520})
        self.assertEqual(r['lock_resume']['query-timeout'], 1)
        self.assertNotIn('private', json.dumps(r))

    def test_power_resume_does_not_count_as_unlock_or_consent(self):
        self.log('a', 'main-start', 'tray-observed', 'lock-resume armed', 'pause-source suspend',
                 'lock-resume paused', 'lock-resume continued', 'lock-timing waitMs=12000 recheckMs=300 limitSec=60')
        self.log('b', 'main-start', 'exit main=0 tray=0 deltaMs=200', 'exit-declared one-shot')
        result = replay(self.folder)
        self.assertEqual(result['power_resume'], {'continued': 1})
        self.assertEqual(result['lock_resume'], {})
        self.assertEqual(result['timing_ms']['suspend_to_return'], {'samples': 1, 'median': 12000})
        self.assertEqual(result['observed_events'], {'declared_once': 1})
        self.assertEqual(result['verification'], {'not_recorded': 2})

    def test_only_complete_successful_resume_has_split_timings(self):
        prefix = ('main-start', 'tray-observed', 'lock-resume armed', 'lock-resume paused')
        continued = 'lock-resume continued'
        sample = 'lock-timing waitMs=40410 recheckMs=650'
        self.log('a', *prefix, continued, sample, 'exit main=0 tray=0 deltaMs=202', 'preserved-only remaining=2')
        self.log('b', *prefix, continued)  # old format: do not guess from wall-clock timestamps
        self.log('c', *prefix, sample, continued)
        self.log('d', *prefix, continued, sample, sample)
        self.log('e', *prefix, continued, 'lock-timing waitMs=59999 recheckMs=1')
        self.log('f', *prefix, 'lock-resume mismatch', sample)
        self.log('1', *prefix, continued, 'lock-timing waitMs=45000')
        result = replay(self.folder)
        self.assertEqual(result['timing_ms']['lock_to_unlock'], {'samples': 1, 'median': 40410})
        self.assertEqual(result['timing_ms']['unlock_to_resume'], {'samples': 1, 'median': 650})
        self.assertEqual(result['observed_events'], {'preserved_only': 1})
        self.assertEqual(result['verification'], {'not_recorded': 7})

    def test_resume_requires_ordered_evidence_and_is_not_cleanup_or_intent(self):
        prefix = ('main-start', 'tray-observed', 'lock-resume armed', 'lock-resume paused')
        for i, result in enumerate(['continued', 'pair-ended', 'timeout', 'unavailable', 'mismatch', 'interrupted']):
            self.log(str(i), *prefix, 'lock-resume ' + result)
        self.log('a', *prefix, 'lock-resume continued', 'lock-resume continued')
        self.log('b', *prefix, 'observation-stop-request session-lock', 'lock-resume continued')
        self.log('c', *prefix, 'lock-resume private detail')
        self.log('d', 'main-start', 'tray-observed', 'lock-resume continued')
        self.log('e', *prefix)
        self.log('f', *prefix, 'lock-resume continued', 'exit main=0 tray=0 deltaMs=123', 'exit-feedback keep')
        r = replay(self.folder)
        self.assertEqual(r['lock_resume'], {'continued': 2, 'pair-ended': 1, 'timeout': 1, 'unavailable': 1,
                                            'mismatch': 1, 'interrupted': 1, 'paused': 1, 'unknown': 4})
        self.assertEqual(r['lock_probes'], {})
        self.assertEqual(r['observed_events'], {'keep': 1})
        self.assertEqual(r['pair_only_baseline'], {'unlabelled': 12})
        self.assertNotIn('private detail', json.dumps(r))

    def test_lock_diagnostics_are_not_exit_signals_or_intent_labels(self):
        stop = 'observation-stop-request session-lock'
        start = ('main-start', 'tray-observed')
        for i, sample in enumerate(['pair-present', 'pair-ended', 'mismatch', 'unavailable', 'interrupted']):
            self.log(str(i), *start, 'lock-probe ' + sample, stop)
        self.log('a', *start, stop)
        self.log('b', *start, 'lock-probe pair-present')
        self.log('c', *start, 'lock-probe pair-present', 'lock-probe pair-present', stop)
        self.log('d', *start, 'lock-probe private detail', stop)
        self.log('e', *start, stop, 'lock-probe pair-present')
        self.log('f', 'lock-probe pair-present', stop)
        result = replay(self.folder)
        self.assertEqual(result['lock_probes'], {'pair-present': 1, 'pair-ended': 1, 'mismatch': 1,
                         'unavailable': 1, 'interrupted': 1, 'not_recorded': 1, 'unknown': 5})
        self.assertEqual(result['signal_by_intent_label'], {'missing:unknown': 11})
        self.assertNotIn('private detail', json.dumps(result))

    def test_same_exit_pair_has_distinct_independent_causes_regardless_of_cleanup(self):
        labels = {}
        for digit, cause in enumerate(['continue', 'restart', 'update', 'crash', 'intentional']):
            key = self.log(str(digit), 'main-start', 'exit main=0 tray=0 deltaMs=184', 'exit-confirmed')
            labels[key + ':1'] = cause
        result = replay(self.folder, labels=labels)
        self.assertEqual(result['signal_by_intent_label'], {'paired_zero:' + v: 1 for v in labels.values()})
        self.assertEqual(result['pair_only_baseline'], {'true_positive': 1, 'false_positive': 4})

    def test_power_and_session_stops_do_not_imply_cleanup(self):
        for digit, source in enumerate(['session-lock', 'session-disconnect', 'power-suspend',
                                        'power-resume', 'listener-lost']):
            self.log(str(digit), 'main-start', 'exit main=0 tray=0 deltaMs=180', 'exit-confirmed',
                     'observation-stop-request ' + source)
        result = replay(self.folder)
        self.assertEqual(result['observation_stop_requests'], {'session-lock': 1, 'session-disconnect': 1,
                         'power-suspend': 1, 'power-resume': 1, 'listener-lost': 1})
        self.assertEqual(result['verification'], {'not_recorded': 5})
        self.assertEqual(result['pair_only_baseline'], {'unlabelled': 5})

    def test_recheck_is_not_completion_and_preserved_is_not_zero(self):
        pair = 'exit main=0 tray=0 deltaMs=182'
        self.log('a', 'main-start', pair, 'exit-confirmed', 'cleanup-grace-recheck',
                 'cleanup-grace-complete', 'cleanup-actions-complete', 'verified cleaned=2 remaining=0')
        self.log('b', 'main-start', pair, 'exit-confirmed', 'cleanup-grace-recheck')
        self.log('c', 'main-start', pair, 'preserved-only remaining=2')
        self.log('d', 'main-start', pair, 'verified cleaned=1 remaining=1')
        self.log('e', 'main-start', pair, 'verified cleaned=2 remaining=')
        self.log('f', 'main-start', pair, 'verified cleaned=2 remaining=0', 'verified cleaned=0 remaining=1')
        result = replay(self.folder)
        self.assertEqual(result['verification'], {'zero': 1, 'not_recorded': 2, 'remaining': 1, 'unknown': 2})
        self.assertEqual(result['timing_ms']['consent_to_recheck'], {'samples': 2, 'median': 1000})
        self.assertEqual(result['timing_ms']['consent_to_verify'], {'samples': 1, 'median': 4000})
        self.assertEqual(result['timing_ms']['pair_to_verify']['samples'], 2)

    def test_preexisting_only_is_not_preference_consent_or_verified_zero(self):
        self.log('c', 'preserved-start excluded=2', 'round-start 1', 'main-start',
                 'exit main=0 tray=0 deltaMs=176', 'exit-review PreservedOnly', 'preserved-only remaining=2')
        self.log('d', 'main-start', 'preserved-only remaining=0')
        self.log('e', 'main-start', 'preserved-only remaining=2 extra')
        result = replay(self.folder)
        self.assertEqual(result['observed_events'], {'preserved_only': 1})
        self.assertEqual(result['prompts'], 0)
        self.assertEqual(result['timing_ms']['pair_to_verify']['samples'], 0)
        self.assertEqual(result['pair_only_baseline'], {'unlabelled': 3})

    def test_saved_keep_is_neither_explicit_feedback_nor_cleanup(self):
        self.log('e', 'main-start', 'exit main=0 tray=0 deltaMs=179', 'exit-preference keep')
        result = replay(self.folder)
        self.assertEqual(result['observed_events'], {'keep_by_preference': 1})
        self.assertEqual(result['prompts'], 0)
        self.assertEqual(result['pair_only_baseline'], {'unlabelled': 1})
        self.assertEqual(result['timing_ms']['pair_to_verify']['samples'], 0)

    def test_window_samples_are_whitelisted_and_not_intent_evidence(self):
        self.log('a', 'main-start', 'exit main=0 tray=0 deltaMs=179',
                 'residual widget window-after-wait=changed',
                 'residual widget window-after-wait=changed original=hidden',
                 'residual helper window-after-wait=gone original=unresolved',
                 'residual widget window-after-wait=changed original=private-data')
        result = replay(self.folder)
        self.assertEqual(result['window_observations'], {'widget:changed:not-recorded': 1,
                         'widget:changed:hidden': 1, 'helper:gone:unresolved': 1})
        self.assertNotIn('private-data', json.dumps(result))
        self.assertEqual(result['pair_only_baseline'], {'unlabelled': 1})
        self.assertEqual(result['observed_events'], {})

    def test_conservative_on_ambiguous_timing_and_malformed_files(self):
        for main, ms in [(0, 15000), (0, -15000), (1, 0), (1, 5000)]:
            self.assertEqual(signal(f'exit main={main} tray=0 deltaMs={ms}', 1), 'boundary')
        self.assertEqual(signal('exit main=1 tray=0 deltaMs=643', None), 'other')
        self.assertEqual(signal('exit main=1 tray=0 deltaMs=-200', 1), 'other')
        (self.folder / ('a' * 32 + '.log')).write_bytes(b'\xff')
        self.log('b', 'main-start', 'exit main=0 tray=0 deltaMs=1', 'exit main=1 tray=0 deltaMs=1')
        result = replay(self.folder)
        self.assertEqual(result['unreadable'], 1)
        self.assertEqual(result['signals'], {'missing': 2})
        with self.assertRaises(ValueError):
            replay(self.folder, 0)
