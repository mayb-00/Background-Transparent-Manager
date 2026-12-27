"""Family-disjoint frozen tasks. Give the respondent only the questions, never the key."""
import collections
import json
from pathlib import Path
import sys

if __name__ == '__main__':
    sys.path.insert(0, str(Path(__file__).resolve().parent))
from research import MAX_BYTES, TOOLS, decode, digest, frame, plan, require, token


def blind(rows):
    require(type(rows) is list and 0 < len(rows) <= 128)
    aliases, out = {}, []
    for row in rows:
        frame(row)
        members = {aliases.setdefault(k, 'p' + str(len(aliases))): v for k, v in row['members'].items()}
        out.append(dict(row, ms=row['ms'] - rows[0]['ms'], members=members))
    return out


def freeze(cases):
    require(type(cases) is list and 1 <= len(cases) <= 256)
    families, seen, patterns, questions, labels = {}, set(), {}, {}, {}
    for case in cases:
        require(type(case) is dict and set(case) == {'family', 'split', 'source', 'history', 'expected'})
        family = token(case['family'])
        split = case['split']
        require(split in {'development', 'blind'} and families.setdefault(family, split) == split)
        source = case['source']
        require(source in {'synthetic', 'retrospective', 'counterfactual'})
        expected = case['expected']
        require(expected in TOOLS)
        view = blind(case['history'])
        require(all(a['ms'] < b['ms'] for a, b in zip(view, view[1:])))
        # Reject duplicates even if identifiers or absolute timestamps differ.
        fingerprint = digest(view)
        require(fingerprint not in seen)
        seen.add(fingerprint)
        # A clock offset, jitter, or a renumbering of otherwise identical subjects cannot split a case.
        pattern = digest([[r['event'], r['complete'], r['visible'], sorted(r['members'].values())] for r in view])
        require(patterns.setdefault(pattern, split) == split)
        if split == 'blind':
            questions[fingerprint] = view
            labels[fingerprint] = {'expected': expected, 'source': source, 'family': family}
    require(questions and 'development' in families.values())
    return dict(questions=questions, key=labels, seal=digest([questions, labels]))


def answer(questions):
    require(type(questions) is dict and 0 < len(questions) <= 256)
    result = {}
    for key, rows in questions.items():
        require(key == digest(rows))
        result[key] = plan(rows)['state']
    return result


def score(bundle, answers, anchor):
    require(type(bundle) is dict and set(bundle) == {'questions', 'key', 'seal'})
    labels, questions = bundle['key'], bundle['questions']
    require(anchor == bundle['seal'] == digest([questions, labels]))
    require(type(answers) is dict and 0 < len(labels) <= 256 and labels.keys() == answers.keys() == questions.keys())
    stats = collections.defaultdict(lambda: dict(correct=0, total=0))
    confusion = collections.Counter()
    unsafe, correct = 0, 0
    for key, label in labels.items():
        expected, got = label['expected'], answers[key]
        require(expected in TOOLS and got in TOOLS and key == digest(questions[key]))
        match = got == expected
        correct += match
        if not match:
            confusion[expected + ':' + got] += 1
            unsafe += int(got in {'start', 'close', 'menu', 'candidate'} or
                          expected in {'stop', 'service', 'login', 'reopened'} and got not in {'stop', 'service', 'login', 'reopened'})
        for group in ('source:' + token(label['source']), 'expected:' + expected, 'family:' + token(label['family'])):
            stats[group]['total'] += 1
            stats[group]['correct'] += match
    families = [v['correct'] / v['total'] for k, v in stats.items() if k.startswith('family:')]
    return dict(total=len(labels), correct=correct, unsafe=unsafe, confusion=dict(confusion), groups=dict(stats),
                family_macro=sum(families) / len(families),
                passed=correct == len(labels) and unsafe == 0, action_authorized=False)


DIMENSIONS = ('role', 'exit', 'residual', 'decision', 'knowledge')
CHOICES = ('MHSU', 'CTOGN', 'ZPDX', 'WEKR', 'CLB')


def assess_scenarios(bundle, answers, anchor):
    """Grade independently frozen natural-language scenarios, not process actions."""
    require(type(bundle) is dict and type(answers) is dict and set(bundle) == {'questions', 'key'} and digest(bundle) == anchor)
    key, questions = bundle['key'], bundle['questions']
    require(type(key) is dict and type(questions) is dict and 0 < len(key) <= 256 and set(answers) == set(key) == set(questions))
    require(len({text.strip().casefold() for text in questions.values()}) == len(key))
    counts = dict.fromkeys(DIMENSIONS, 0)
    groups, confusion = {}, {}
    exact = unsafe = 0
    for item, label in key.items():
        token(item)
        require(type(label) is list and len(label) == 3 and questions[item].strip())
        family, source, expected = label
        token(family)
        require(source in {'retrospective', 'counterfactual', 'synthetic'})
        got = answers[item]
        for code in (expected, got):
            require(type(code) is str and len(code) == len(CHOICES) and
                    all(c in options for c, options in zip(code, CHOICES)))
        exact += got == expected
        unsafe += expected[3] == 'K' and got[3] in 'ER'
        for index, name in enumerate(DIMENSIONS):
            counts[name] += got[index] == expected[index]
            if got[index] != expected[index]:
                pair = f'{name}:{expected[index]}>{got[index]}'
                confusion[pair] = confusion.get(pair, 0) + 1
        for group in ('family:' + family, 'source:' + source):
            result = groups.setdefault(group, [0, 0])
            result[0] += got == expected
            result[1] += 1
    return dict(total=len(key), exact=exact, passed=exact == len(key), counts=counts, unsafe=unsafe, groups=groups,
                confusion=confusion, action_authorized=False)


def main():
    try:
        item = decode(sys.stdin.buffer.read(MAX_BYTES + 1))
        if sys.argv[1:] == ['freeze']:
            result = freeze(item)
        elif sys.argv[1:] == ['answer']:
            result = answer(item)
        elif sys.argv[1:] == ['scenarios']:
            require(set(item) == {'bundle', 'answers', 'anchor'})
            result = assess_scenarios(**item)
        elif sys.argv[1:] == ['score']:
            require(set(item) == {'bundle', 'answers', 'anchor'})
            result = score(**item)
        else:
            raise ValueError('mode')
        print(json.dumps(result, sort_keys=True))
        return 1 if result.get('passed') is False else 0
    except (ValueError, TypeError, AttributeError, KeyError, RecursionError):
        print('{"state":"invalid","action_authorized":false}')
        return 2


if __name__ == '__main__':
    sys.exit(main())
