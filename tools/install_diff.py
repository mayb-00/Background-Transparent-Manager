"""Compare pseudonymous installation checkpoints offline. No scans, actions or attribution."""
import json
import re
import sys


CATEGORIES = ('apps', 'packages', 'services', 'tasks', 'run', 'startup', 'files')
STAGES = ('before', 'installed', 'opened', 'exited', 'login')
HEX = re.compile('[0-9a-f]{64}')
LIMIT = 4096


def require(condition):
    if not condition:
        raise ValueError('invalid evidence')


def unique(pairs):
    obj = dict(pairs)
    require(len(obj) == len(pairs))
    return obj


def tag(value):
    require(type(value) is str and HEX.fullmatch(value))
    return value


def inventory(value):
    if value is None:
        return None
    require(type(value) is list and len(value) <= LIMIT)
    result = {}
    for row in value:
        require(type(row) is list and len(row) == 2)
        key, state = map(tag, row)
        require(key not in result)
        result[key] = state
    return result


def delta(left, right):
    if left is None or right is None:
        return None
    return dict(added=len(right.keys() - left.keys()), removed=len(left.keys() - right.keys()),
                changed=sum(left[k] != right[k] for k in left.keys() & right.keys()))


def summarize(sets):
    # Distinguish a continuing registration from one absent and later seen again.
    # A gap breaks all such claims even if endpoints happen to match.
    if any(s is None for s in sets):
        return None
    before, installed = sets[:2]
    new = installed.keys() - before.keys()
    continuing = new.intersection(*[s.keys() for s in sets[2:]])
    last = sets[-1]
    return dict(installation_additions=len(new), still_seen=len(continuing),
                unchanged_throughout=sum(all(s[k] == installed[k] for s in sets[2:]) for k in continuing),
                returned_at_end=len((new & last.keys()) - continuing),
                absent_at_end=len(new - last.keys()),
                first_seen_later=len(set().union(*sets[2:]) - before.keys() - installed.keys()))


def compare(frames):
    require(type(frames) is list and 2 <= len(frames) <= len(STAGES))
    columns = {c: [] for c in CATEGORIES}
    stages = []
    contexts = set()
    for frame in frames:
        require(type(frame) is dict and set(frame) == {'schema', 'scope', 'kind', 'stage', 'items'})
        require(type(frame['schema']) is int and frame['schema'] == 1)
        require(frame['kind'] in ('synthetic', 'archive', 'guest'))
        contexts.add((frame['kind'], tag(frame['scope'])))
        require(len(contexts) == 1)
        stage = frame['stage']
        require(stage in STAGES and (not stages or STAGES.index(stage) > STAGES.index(stages[-1])))
        stages.append(stage)
        items = frame['items']
        require(type(items) is dict and set(items) == set(CATEGORIES))
        for key in CATEGORIES:
            columns[key].append(inventory(items[key]))
    require(stages[:2] == ['before', 'installed'])
    skipped = [s for s in STAGES[:STAGES.index(stages[-1]) + 1] if s not in stages]
    unknown = {stage: [c for c in CATEGORIES if columns[c][i] is None] for i, stage in enumerate(stages)}
    comparisons = []
    for i in range(1, len(stages)):
        comparisons.append(dict(start=stages[i - 1], end=stages[i],
                                counts={c: delta(v[i - 1], v[i]) for c, v in columns.items()}))
    return dict(schema=1, kind=frames[0]['kind'], status='partial' if skipped or any(unknown.values()) else 'review-only',
                skipped=skipped, unknown=unknown, transitions=comparisons,
                since_install={k: None if skipped else summarize(v) for k, v in columns.items()})


def main():
    try:
        require(len(sys.argv) == 1)
        frames = []
        while True:
            line = sys.stdin.buffer.readline(4 * 1024 * 1024 + 1)
            if not line:
                break
            require(len(frames) < 5 and len(line) <= 4 * 1024 * 1024 and line.endswith(b'\n'))
            frames.append(json.loads(line.decode('utf-8'), object_pairs_hook=unique))
        result = compare(frames)
    except (ValueError, RecursionError, OSError):
        print('{"status":"invalid"}')
        return 2
    print(json.dumps(result, separators=(',', ':')))
    return int(result['status'] == 'partial')


if __name__ == '__main__':
    sys.exit(main())
