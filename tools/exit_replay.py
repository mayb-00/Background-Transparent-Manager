"""Read-only, aggregate replay of BTM session logs. Never feeds the live launcher."""
import argparse
import json
import re
from collections import Counter
from datetime import datetime
from pathlib import Path
from statistics import median


PAIR = re.compile(r'exit main=(-?\d+) tray=(-?\d+) deltaMs=(-?\d+)')
WINDOW = re.compile(r'residual (widget|helper) window-after-wait=(same|changed|gone)'
                    r'(?: original=(visible|hidden|unresolved|unknown))?')
LABELS = {'intentional', 'continue', 'restart', 'update', 'crash', 'unknown'}
STOP_SOURCES = {'main-window', 'tray-menu', 'host-closing', 'disposing', 'session-lock',
                'session-disconnect', 'power-suspend', 'power-resume', 'listener-lost'}
PROBE_RESULTS = {'pair-present', 'pair-ended', 'mismatch', 'unavailable', 'interrupted'}
RESUME_RESULTS = {'continued', 'pair-ended', 'timeout', 'query-timeout', 'mismatch', 'interrupted', 'unavailable'}
STAGES = {
    'pair_to_prompt': ('exit', 'exit-confirm-shown'),
    'consent_to_recheck': ('exit-confirmed', 'cleanup-grace-recheck'),
    'consent_to_grace_end': ('exit-confirmed', 'cleanup-grace-complete'),
    'consent_to_verify': ('exit-confirmed', 'verified'),
    'actions': ('cleanup-grace-complete', 'cleanup-actions-complete'),
    'settle_and_verify': ('cleanup-actions-complete', 'verified'),
    'pair_to_verify': ('exit', 'verified'),
}


def signal(event, code):
    match = PAIR.fullmatch(event)
    if not match:
        return 'missing'
    main, tray, ms = map(int, match.groups())
    # Milliseconds in historical logs are truncated towards zero. Do not infer
    # which side of an exact policy boundary an ambiguous sample falls on.
    if tray == 0 and main == 0:
        if abs(ms) == 15000:
            return 'boundary'
        if abs(ms) < 15000:
            return 'paired_zero'
    if tray == 0 and main == code and main != 0:
        if ms in (0, 5000):
            return 'boundary'
        if 0 < ms < 5000:
            return 'configured_after_tray'
    return 'other'


def rounds(lines):
    # Before P2.4 only main-start separated rounds. Keep interrupted and
    # unprompted observations; a refusal or reopen is not a reference label.
    current = {}
    for line in lines:
        timestamp, _, event = line.strip().partition(' ')
        key = event.partition(' ')[0]
        if key == 'lock-timeout':
            stage = event.partition(' ')[2]
            try:
                valid = (current.get('resume') == 'paused' and 'timeout_stage' not in current and
                         datetime.fromisoformat(timestamp) >= current['resume_time'] and
                         stage in {'no-unlock', 'late-unlock', 'dispatch', 'recheck'})
            except (ValueError, TypeError):
                valid = False
            current['timeout_stage'] = stage if valid else 'unknown'
            continue
        if key == 'lock-timing':
            match = re.fullmatch(r'lock-timing waitMs=([0-9]{1,6}) recheckMs=([0-9]{1,6})(?: limitSec=(60|180))?', event)
            valid = (match and current.get('resume') == 'continued' and 'lock_times' not in current
                     and 'exit' not in current and 'stop' not in current)
            try:
                valid = valid and datetime.fromisoformat(timestamp) >= current['resume_time']
            except (ValueError, TypeError):
                valid = False
            values = tuple(map(int, match.groups()[:2])) if valid else None
            current['lock_times'] = values if values and sum(values) < int(match[3] or 60) * 1000 else None
            continue
        if key == 'lock-resume':
            step = event.partition(' ')[2]
            last = current.get('resume')
            try:
                when = datetime.fromisoformat(timestamp)
                valid = (when.tzinfo is not None and 'tray' in current and when >= current.get('resume_time', current['tray'])
                         and not any(k in current for k in ('stop', 'exit', 'exit-confirmed', 'probe')))
                current['resume_time'] = when
            except ValueError:
                valid = False
            if valid and ((last is None and step in ('armed', 'not-armed')) or
                          (last == 'armed' and step == 'paused') or (last == 'paused' and step in RESUME_RESULTS)):
                current['resume'] = step
            else:
                current['resume'] = 'unknown'
            continue
        if key == 'pause-source':
            if event != 'pause-source suspend' or current.get('resume') != 'armed' or 'suspend' in current:
                current['resume'] = 'unknown'
            current['suspend'] = True
            continue
        if key == 'lock-probe':
            sample = event.partition(' ')[2]
            try:
                when = datetime.fromisoformat(timestamp)
                if (sample not in PROBE_RESULTS or 'probe' in current or 'stop' in current or
                        'tray' not in current or when.tzinfo is None or when < current['tray']):
                    sample = 'unknown'
                current['probe_time'] = when
            except ValueError:
                sample = 'unknown'
            current['probe'] = sample
            continue
        if event == 'tray-observed':
            try:
                when = datetime.fromisoformat(timestamp)
                if 'main-start' in current and when.tzinfo is not None and when >= current['main-start']:
                    current['tray'] = when
            except ValueError:
                pass
            continue
        if key == 'observation-stop-request':
            source = event.partition(' ')[2]
            try:
                when = datetime.fromisoformat(timestamp)
                valid_time = when.tzinfo is not None
                if valid_time and current.get('probe') in PROBE_RESULTS and when < current['probe_time']:
                    current['probe'] = 'unknown'
            except ValueError:
                valid_time = False
            if not valid_time or 'stop' in current or source not in STOP_SOURCES:
                source = 'unknown'
            current['stop'] = source
            continue
        window = WINDOW.fullmatch(event)
        if window:
            try:
                if datetime.fromisoformat(timestamp).tzinfo is not None:
                    role, selected, original = window.groups()
                    current.setdefault('windows', []).append(f'{role}:{selected}:{original or "not-recorded"}')
            except ValueError:
                pass  # A malformed diagnostic must not alter the exit signal.
            continue
        if re.fullmatch(r'preserved-only remaining=[1-9][0-9]*', event):
            current['preserved-only'] = True
            continue
        if event in ('exit-declared one-shot', 'exit-feedback keep', 'exit-preference keep', 'exit-prompt targets-gone',
                     'exit-prompt inventory-veto', 'cleanup-natural all-exited', 'exit-unconfirmed'):
            current[event] = True
            continue
        if key == 'cleanup-grace-recheck' and event != key:
            continue
        if key not in {'session-request', 'round-start', 'main-start', 'exit', 'exit-confirm-shown',
                      'exit-confirmed', 'cleanup-grace-recheck', 'cleanup-grace-complete',
                      'cleanup-actions-complete', 'verified'}:
            continue
        if (key == 'round-start' and ('round-start' in current or 'main-start' in current)) or (
                key == 'main-start' and 'main-start' in current):
            yield current
            current = {}
        try:
            when = datetime.fromisoformat(timestamp)
            if when.tzinfo is None:
                raise ValueError
        except ValueError:
            current['invalid'] = True
            continue
        if key in current:
            current['invalid'] = True
        if key == 'verified':
            # A partial line or a successful action is not evidence of zero residuals.
            match = re.fullmatch(r'verified cleaned=(?:0|[1-9][0-9]*) remaining=(0|[1-9][0-9]*)', event)
            if not match or 'verification' in current:
                current['verification'] = 'unknown'
                current.pop('verified', None)
                continue
            current['verification'] = 'zero' if match.group(1) == '0' else 'remaining'
        current[key] = when
        if key == 'exit':
            current['pair'] = event
    yield current


def replay(folder, code=None, labels=None):
    if code is not None and not 1 <= code <= 255:
        raise ValueError('Expected a code between 1 and 255')
    labels = {} if labels is None else labels
    if not isinstance(labels, dict) or any(not re.fullmatch(r'[0-9a-f]{32}:[1-9][0-9]*', k) or v not in LABELS
                                           for k, v in labels.items()):
        raise ValueError('Invalid independent label map')
    signals, scores, outcomes = Counter(), Counter(), Counter()
    windows, stops, verification = Counter(), Counter(), Counter()
    probes, resumes, labelled_signals, timeouts = Counter(), Counter(), Counter(), Counter()
    powers = Counter()
    durations = {name: [] for name in (*STAGES, 'lock_to_unlock', 'unlock_to_resume', 'suspend_to_return', 'return_to_resume')}
    seen = set()
    files = prompts = unreadable = 0
    for file in folder.glob('*.log'):
        if not re.fullmatch(r'[0-9a-f]{32}', file.stem):
            continue
        files += 1
        try:
            if file.is_symlink() or file.stat().st_size > 4 * 1024 * 1024:
                raise ValueError
            observations = list(rounds(file.read_text(encoding='utf-8-sig').splitlines()))
        except (OSError, ValueError):
            unreadable += 1
            observations = [{'verification': 'unknown'}]
        for number, events in enumerate(observations, 1):
            ref = f'{file.stem}:{number}'
            seen.add(ref)
            label = labels.get(ref, 'unknown')
            prompts += int('exit-confirm-shown' in events)
            windows.update(events.get('windows', ()))
            verification['unknown' if 'invalid' in events else events.get('verification', 'not_recorded')] += 1
            if 'stop' in events:
                stops[events['stop']] += 1
            if 'resume' in events:
                state = 'unknown' if 'invalid' in events or 'probe' in events else events['resume']
                if 'suspend' in events:
                    powers[state] += 1
                else:
                    resumes[state] += 1
                if state == 'timeout' and 'suspend' not in events:
                    timeouts[events.get('timeout_stage', 'not_recorded')] += 1
                if state == 'continued' and events.get('lock_times') and 'timeout_stage' not in events:
                    wait, recheck = events['lock_times']
                    durations['suspend_to_return' if 'suspend' in events else 'lock_to_unlock'].append(wait)
                    durations['return_to_resume' if 'suspend' in events else 'unlock_to_resume'].append(recheck)
            if 'probe' in events:
                valid = 'resume' not in events and events.get('stop') == 'session-lock' and not any(k in events for k in (
                    'invalid', 'exit', 'exit-confirm-shown', 'exit-confirmed', 'verification'))
                probes[events['probe'] if valid else 'unknown'] += 1
            elif events.get('stop') == 'session-lock' and 'resume' not in events:
                probes['not_recorded'] += 1
            # Observed UI responses are not independent labels and cannot train or authorize a decision.
            for event, name in [('exit-declared one-shot', 'declared_once'), ('exit-confirmed', 'cleanup_confirmed'), ('exit-feedback keep', 'keep'),
                                ('exit-preference keep', 'keep_by_preference'),
                                ('preserved-only', 'preserved_only'),
                                ('exit-prompt inventory-veto', 'prompt_inventory_veto'),
                                ('exit-unconfirmed', 'unconfirmed'), ('exit-prompt targets-gone', 'targets_gone'),
                                ('cleanup-natural all-exited', 'natural_during_grace')]:
                if event in events:
                    outcomes[name] += 1
            category = ('missing' if 'invalid' in events or 'main-start' not in events
                        else signal(events.get('pair', ''), code))
            signals[category] += 1
            labelled_signals[f'{category}:{label}'] += 1
            if label == 'unknown':
                scores['unlabelled'] += 1
            elif category in ('missing', 'boundary'):
                scores['insufficient'] += 1
            else:
                candidate = category in ('paired_zero', 'configured_after_tray')
                if candidate:
                    scores['true_positive' if label == 'intentional' else 'false_positive'] += 1
                else:
                    scores['false_negative' if label == 'intentional' else 'true_negative'] += 1
            for stage, (start, end) in STAGES.items():
                if 'invalid' not in events and start in events and end in events and events[end] >= events[start]:
                    durations[stage].append((events[end] - events[start]).total_seconds() * 1000)
    return {'files': files, 'rounds': len(seen), 'prompts': prompts, 'unreadable': unreadable,
            'unmatched_labels': len(set(labels) - seen), 'signals': dict(signals), 'observed_events': dict(outcomes),
            'observation_stop_requests': dict(stops), 'verification': dict(verification),
            'lock_probes': dict(probes), 'power_resume': dict(powers), 'lock_resume': dict(resumes), 'lock_timeout_stages': dict(timeouts),
            'signal_by_intent_label': dict(labelled_signals),
            'window_observations': dict(windows), 'pair_only_baseline': dict(scores),
            'timing_ms': {k: {'samples': len(v), 'median': round(median(v), 1) if v else None}
                          for k, v in durations.items()}}


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('folder', type=Path, help='one local cohort, not a mixture of apps or versions')
    parser.add_argument('--configured-code', type=int)
    parser.add_argument('--labels', type=Path, help='independent local JSON: {"<session>:<round>": "intentional"}')
    args = parser.parse_args()
    if not args.folder.is_dir():
        parser.error('Choose an existing directory')
    reference = json.loads(args.labels.read_text(encoding='utf-8-sig')) if args.labels else None
    print(json.dumps(replay(args.folder, args.configured_code, reference), indent=2))
