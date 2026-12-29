"""Check contract structure and evidence bytes, not the truth of claims."""
import hashlib
import json
import os
from pathlib import Path, PureWindowsPath
import re
import stat
import sys


def require(condition):
    if not condition:
        raise ValueError


def unique_object(pairs):
    result = dict(pairs)
    require(len(result) == len(pairs))
    return result


def fields(obj, names):
    require(isinstance(obj, dict) and obj.keys() == set(names.split()))


def text(value):
    require(isinstance(value, str) and value.strip())
    return value


def regular(path):
    info = path.lstat()
    require(not stat.S_ISLNK(info.st_mode))
    require(not getattr(info, 'st_file_attributes', 0) & stat.FILE_ATTRIBUTE_REPARSE_POINT)
    return stat.S_ISREG(info.st_mode)


def evidence(base, entry):
    fields(entry, 'file sha256')
    name = text(entry['file'])
    expected = text(entry['sha256'])
    require(re.fullmatch('[0-9a-fA-F]{64}', expected))
    require(':' not in name and (os.name == 'nt' or '\\' not in name))
    for part in re.split(r'[/\\]', name):
        require(part and not part.endswith((' ', '.')))
        if os.name == 'nt':
            reserved = (os.path.isreserved(part) if hasattr(os.path, 'isreserved')
                        else PureWindowsPath(part).is_reserved())
            require(not reserved)
        base = base / part
        is_file = regular(base)
    require(is_file)
    with base.open('rb') as stream:
        return hashlib.file_digest(stream, 'sha256').hexdigest() == expected.lower()


def check(path):
    for parent in reversed(path.parents):
        regular(parent)
    require(regular(path))
    doc = json.loads(path.read_text(encoding='utf-8'), object_pairs_hook=unique_object)
    fields(doc, 'goal items')
    text(doc['goal'])
    require(isinstance(doc['items'], list) and doc['items'])
    seen = set()
    counts = dict(open=0, blocked=0, passed=0, drift=0)
    for item in doc['items']:
        fields(item, 'id claim accept reject dependencies authorization status evidence')
        key = text(item['id'])
        require(key not in seen)
        seen.add(key)
        for field in ('claim', 'accept', 'reject', 'dependencies', 'authorization'):
            text(item[field])
        status = text(item['status'])
        require(status in ('open', 'blocked', 'passed'))
        counts[status] += 1
        entries = item['evidence']
        require(isinstance(entries, list) and (entries or status != 'passed'))
        for entry in entries:
            counts['drift'] += not evidence(path.parent, entry)
    return counts


def main(args):
    if not args or args[0].startswith('-') or args[1:] not in ([], ['--require-passed']):
        print('usage: contract_check.py CONTRACT.json [--require-passed]')
        return 2
    try:
        counts = check(Path(args[0]).absolute())
    except (OSError, ValueError, RecursionError, OverflowError):
        print('invalid=1')
        return 2
    print(' '.join(f'{key}={value}' for key, value in counts.items()))
    unfinished = counts['open'] + counts['blocked']
    return int(bool(counts['drift'] or (len(args) == 2 and unfinished)))


if __name__ == '__main__':
    sys.exit(main(sys.argv[1:]))
