"""Offline totals for BTM laboratory snapshots. Never a runtime identity check."""
import argparse
import json
from pathlib import Path, PureWindowsPath


def totals(sample, root):
    root = PureWindowsPath(root)
    if not root.is_absolute() or root == root.parent or '..' in root.parts:
        raise ValueError('Expected an absolute application directory')

    def inside(path):
        if not path:
            return False
        path = PureWindowsPath(path)
        return '..' not in path.parts and path.is_relative_to(root)

    owners = {}
    for service in sample['persistence']['services']:
        pid = service['processId']
        if pid and inside(service.get('serviceDll')):
            owners.setdefault(pid, set()).add(service['name'].casefold())

    matched = set()
    ambiguous = set()
    sizes = {'workingSetBytes': 0, 'privateBytes': 0}
    for process in sample['processes']:
        pid = process['pid']
        if not inside(process.get('executablePath')):
            if pid not in owners:
                continue
            hosted = process.get('hostedServices') or []
            if isinstance(hosted, str):
                hosted = [hosted]
            if {name.casefold() for name in hosted} != owners[pid]:
                ambiguous.add(pid)
                continue
        if pid in matched:
            raise ValueError(f'Duplicate PID {pid}')
        matched.add(pid)
        for key in sizes:
            value = process.get(key)
            if not isinstance(value, int) or value < 0:
                raise ValueError(f'Missing or invalid {key} for PID {pid}')
            sizes[key] += value
    return {
        'count': len(matched),
        'wsMiB': round(sizes['workingSetBytes'] / 2**20, 2),
        'privateMiB': round(sizes['privateBytes'] / 2**20, 2),
        'excludedHostPids': sorted((owners.keys() - matched) | ambiguous),
    }


def summarize(document, root):
    for sample in document.get('samples', [document]):
        yield {'delaySeconds': sample.get('delaySeconds'), **totals(sample, root)}


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--root', required=True)
    parser.add_argument('files', nargs='+', type=Path)
    args = parser.parse_args()
    for file in args.files:
        data = json.loads(file.read_text(encoding='utf-8-sig'))
        for row in summarize(data, args.root):
            print(json.dumps({'file': file.name, **row}, ensure_ascii=False))
