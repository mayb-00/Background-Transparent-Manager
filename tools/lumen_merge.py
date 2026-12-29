"""Merge controller-reviewed Lumen facts from stationary local files."""
import argparse
from pathlib import Path
import sys
from unicodedata import category

if __package__:
    from . import setting_course as course
else:
    sys.path.insert(0, str(Path(__file__).resolve().parent))
    import setting_course as course


_LIMITS = {'Name': 80, 'Version': 64, 'Finding': 280, 'Limit': 180}
_REQUIRED = set(_LIMITS) | {'Topic', 'Source'}


def _text(value, limit):
    course.check(type(value) is str and value and value == value.strip() and
                 len(value.encode('utf-16-le')) <= 2 * limit)
    # Also exclude supplementary format characters before display.
    course.check(not any(category(c) in ('Cc', 'Cf', 'Zl', 'Zp') for c in value))


def _key(fact):
    course.check(type(fact) is dict and _REQUIRED <= fact.keys() <= _REQUIRED | {'SourceReference'})
    for field, limit in _LIMITS.items():
        _text(fact[field], limit)
    if fact.get('SourceReference') is not None:
        _text(fact['SourceReference'], 200)
    course.check(fact['Topic'] in ('Settings', 'Startup', 'Background'))
    course.check(fact['Source'] in ('Layout', 'Observation', 'Documentation', 'Dictionary'))
    return fact['Name'].casefold(), fact['Version'], fact['Topic'], fact['Source'], fact['Finding']


def merge(inputs: list[tuple[Path, str]], output: Path) -> str:
    """Keep the first spelling and order; return the verified output SHA-256."""
    course.check(type(inputs) is list and 1 <= len(inputs) <= 32 and isinstance(output, Path))
    unique = {}
    for item in inputs:
        course.check(type(item) is tuple and len(item) == 2 and isinstance(item[0], Path))
        path, digest = item
        course.sd.stamp(digest)
        try:
            raw = course.read(path, 1 << 20)
            course.check(course.sd.sha(raw) == digest)
            facts = course.load(raw)
        except (OSError, RecursionError) as exc:
            raise ValueError('invalid Lumen input') from exc
        course.check(type(facts) is list and facts)
        for fact in facts:
            first = unique.setdefault(_key(fact), fact)
            # Case folding may equate distinct application names in the client.
            course.check(first['Name'] == fact['Name'])
            if first['Limit'] != fact['Limit'] or first.get('SourceReference') != fact.get('SourceReference'):
                raise ValueError('conflicting Lumen facts')
            course.check(len(unique) <= 256)

    data = course.sd.encode(list(unique.values()))
    course.check(len(data) <= 262144)  # LumenDialog's UTF-8 byte limit
    with output.open('xb') as stream:
        stream.write(data)
    course.check(course.read(output, len(data)) == data)
    return course.sd.sha(data)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(allow_abbrev=False, description=__doc__)
    parser.add_argument('output', type=Path)
    parser.add_argument('--input', nargs=2, action='append', required=True, metavar=('FILE', 'SHA256'))
    args = parser.parse_args()
    print(merge([(Path(path), digest) for path, digest in args.input], args.output))
