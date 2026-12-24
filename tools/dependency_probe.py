"""Offline phase comparison. No system access, process names, commands or permissions."""
from collections import Counter
import json
import sys


PHASES = ('prior', 'arrival', 'use', 'after')
GUARDS = {'isolated', 'matched', 'one_change', 'restored', 'safe'}


def require(condition):
    if not condition:
        raise ValueError('invalid evidence')


def ordinal(x, limit=65535, low=1):
    require(type(x) is int and low <= x <= limit)
    return x


def unique(pairs):
    result = dict(pairs)
    require(len(result) == len(pairs))
    return result


def natural(samples, anchor, scope=1):
    """Convert one already sealed, complete, anonymous observation into a draft.

    Rows are [elapsed_ms, [[instance, component, parent_hint, visible], ...]].
    Phase 1 starts at the first new anchor. It can be shorter than one sample.
    """
    ordinal(anchor, 64)
    require(type(samples) is list and 6 <= len(samples) <= 1801)
    phase, frames, identity = 0, [], None
    for sample in samples:
        require(type(sample) is list and len(sample) == 2)
        ms, members = sample
        require(type(members) is list and len(members) <= 128)
        for member in members:
            require(type(member) is list and len(member) == 4 and type(member[3]) is bool)
        anchors = [m for m in members if m[1] == anchor]
        require(len(anchors) <= 1)
        visible = bool(anchors and anchors[0][3])
        if phase == 0 and anchors:
            identity = anchors[0][0]
            phase = 1
        if anchors:
            require(anchors[0][0] == identity)
        if phase == 1:
            require(anchors)
            if visible:
                phase = 2
        elif phase == 2 and not visible:
            phase = 3
        elif phase == 3:
            require(not visible)
        frames.append([ms, phase, [m[:3] for m in members]])
    run = dict(id=1, scope=scope, complete=True, success=None, frames=frames)
    return dict(schema=1, kind='natural', scope=scope, protected=[anchor], runs=[run], contrast=None)


def summarize(run, scope):
    require(type(run) is dict and set(run) == {'id', 'scope', 'complete', 'success', 'frames'})
    require(ordinal(run['scope']) == scope and run['complete'] is True)
    ordinal(run['id'])
    require(type(run['success']) is bool or run['success'] is None)
    frames = run['frames']
    require(type(frames) is list and 6 <= len(frames) <= 1801)
    identities, spans, intervals = {}, {}, {}
    previous, retired = set(), set()
    last_phase, last_time = 0, -1
    for index, frame in enumerate(frames):
        require(type(frame) is list and len(frame) == 3)
        ms, phase, members = frame
        ordinal(ms, 3600000, 0)
        ordinal(phase, 3, 0)
        require((index == 0 and phase == ms == 0) or
                (index > 0 and 0 < ms - last_time <= 20000 and
                 (last_phase <= phase <= last_phase + 1 or (last_phase, phase) == (0, 2))))
        intervals.setdefault(phase, [ms, ms])[1] = ms
        require(type(members) is list and len(members) <= 128)
        current = set()
        for item in members:
            require(type(item) is list and len(item) == 3)
            key, component, parent = item
            ordinal(key, 512)
            pair = ordinal(component, 64), ordinal(parent, 64, 0)
            require(key not in current and key not in retired and identities.setdefault(key, pair) == pair)
            current.add(key)
            spans.setdefault(key, [phase, phase])[1] = phase
        retired.update(previous - current)
        previous, last_phase, last_time = current, phase, ms
    require(last_phase == 3 and all(intervals[i][1] - intervals[i][0] >= 5000 for i in (0, 2, 3)))
    groups = Counter((*identities[k], start, end, k in previous) for k, (start, end) in spans.items())
    return groups, intervals[3][1] - intervals[3][0], 1 in intervals


def profile(groups, component):
    # Count distinct instances, not samples. Parent hints never partition absence evidence.
    return tuple(sum(n for (c, _, start, end, _), n in groups.items() if c == component and start <= i <= end)
                 for i in range(4))


def evidence(counts, successes):
    if any(s is False for s in successes):
        return 'review-failure'
    if not all(successes):
        return 'verify-task'
    if any(row[1] is None for row in counts):
        return 'arrival-unobserved'
    if any(not any(row[:3]) for row in counts):
        return 'not-seen-through-use'
    if any(not row[2] for row in counts):
        return 'not-seen-during-use'
    if any(not row[0] for row in counts):
        return 'not-seen-in-baseline'
    return 'always-preexisting'


def analyze(data):
    require(type(data) is dict and set(data) == {'schema', 'kind', 'scope', 'protected', 'runs', 'contrast'})
    ordinal(data['schema'], 1)
    scope = ordinal(data['scope'])
    require(data['kind'] in ('synthetic', 'natural', 'isolated'))
    runs = data['runs']
    require(type(runs) is list and 1 <= len(runs) <= 12)
    summaries = [summarize(run, scope) for run in runs]
    require(len({run['id'] for run in runs}) == len(runs))
    protected = data['protected']
    require(type(protected) is list and len(protected) <= 64)
    require(len({ordinal(c, 64) for c in protected}) == len(protected))
    components = sorted({key[0] for groups, _, _ in summaries for key in groups})
    require(components and set(protected) <= set(components))

    def measured(component, groups, _, arrival):
        prior, start, use, after = profile(groups, component)
        return prior, start if arrival else None, use, after

    counts = {c: [measured(c, *summary) for summary in summaries] for c in components}
    outcomes = [run['success'] for run in runs]
    candidates, questions = [], {}
    for c, rows in counts.items():
        signal = evidence(rows, outcomes)
        if c in protected:
            next_step = 'protect'
        elif signal == 'arrival-unobserved':
            next_step = 'check-arrival-gap'
        elif signal in ('review-failure', 'verify-task'):
            next_step = 'check-task'
        elif signal in ('not-seen-through-use', 'not-seen-during-use'):
            next_step = 'check-sampling-and-alternatives'
        elif signal == 'always-preexisting':
            next_step = 'seek-cold-baseline'
        else:
            next_step = 'seek-matched-absence'
        candidates.append(dict(component=c, distinct_by_phase=rows, signal=signal, next=next_step))
        if next_step != 'protect':
            # One passive comparison can cover many hypotheses, never a batch intervention.
            questions.setdefault(next_step, []).append(c)
    status = 'observation-only'
    contrast = data['contrast']
    if contrast is not None:
        require(data['kind'] != 'natural' and len(runs) == 3 and type(contrast) is dict)
        require(set(contrast) == GUARDS | {'target'})
        target = ordinal(contrast['target'], 64)
        require(target in counts and target not in protected)
        require(all(type(contrast[k]) is bool or contrast[k] is None for k in GUARDS))
        a, b, restored = counts[target]
        # Other component counts changing may be a downstream effect or a confounder.
        def others(groups):
            return {key: n for key, n in groups.items() if key[0] != target}

        original, changed, recovered = (g for g, _, _ in summaries)
        confounded = original != recovered or others(original) != others(changed)
        if any(contrast[k] is False for k in GUARDS) or any(ok is False for ok in outcomes):
            status = 'stop-review'
        elif not all(contrast[k] for k in GUARDS) or not all(outcomes) or not all(s[2] for s in summaries):
            status = 'incomplete'
        elif confounded or not a[2] or a != restored:
            status = 'inconclusive'
        elif not any(b[:3]):
            status = 'synthetic-only' if data['kind'] == 'synthetic' else 'absence-review'
        elif a[0] and not b[0] and b[2] == a[2]:
            status = 'synthetic-only' if data['kind'] == 'synthetic' else 'on-demand-review'
        else:
            status = 'inconclusive'
    return dict(kind=data['kind'], status=status, phases=PHASES, components=candidates, questions=questions,
                trials=[dict(id=run['id'], after_ms=duration, groups=[[*key, n] for key, n in sorted(groups.items())])
                        for run, (groups, duration, _) in zip(runs, summaries)])


def main():
    try:
        raw = sys.stdin.buffer.read(2097153)
        require(len(sys.argv) == 1 and len(raw) <= 2097152)
        data = json.loads(raw.decode('utf-8'), object_pairs_hook=unique)
        if type(data) is dict and set(data) == {'schema', 'anchor', 'samples', 'complete'}:
            require(data['complete'] is True and ordinal(data['schema'], 1))
            data = natural(data['samples'], data['anchor'])
        result = analyze(data)
    except (OSError, ValueError, RecursionError):
        print('{"status":"invalid"}')
        return 2
    print(json.dumps(result, separators=(',', ':')))
    return int(result['status'] in ('stop-review', 'incomplete', 'inconclusive'))


if __name__ == '__main__':
    sys.exit(main())
