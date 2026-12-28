"""Choose the next offline investigation from verified field packets. Never executes a proposal."""
import copy
import json
import os
import re
import secrets
from pathlib import Path
import sys

if __package__:
    from .field_course import check, code, compile_batch, digest, review, shape, unique
else:
    sys.path.insert(0, str(Path(__file__).resolve().parent))
    from field_course import check, code, compile_batch, digest, review, shape, unique


MAX_JOBS = 4096
PRIORITY = ('incomplete-replay', 'task-guard', 'visual-gap', 'menu-replay', 'exit-regression')


def replay(job, packets):
    """Recheck a specific invariant. A verified replay is never a verified application action."""
    def outcome(packet):
        prev = digest(packet['header'])
        for event in packet['events']:
            event['previous'] = prev
            prev = digest(event)
        try:
            verdict = review(packet, digest(packet), job['binding'])
        except ValueError:
            return 'invalid'
        check(verdict['action_authorized'] is False)
        return verdict['state']

    tests = []
    for source in job['sources']:
        packet = packets[source]
        events = {e['kind']: e for e in packet['events']}
        method = job['method']
        if method in ('incomplete-replay', 'task-guard'):
            if 'stop' not in events and 'final' not in events:
                continue
            if ('stop' in events and events['stop']['data'] == 'task') != (method == 'task-guard'):
                continue
            if 'stop' not in events and events['result']['data']['state'] == 'twice-empty' and not events['final']['data']['count']:
                continue
            changed = copy.deepcopy(packet)
            changed['events'].pop()
            tests.append((source, 'no-terminal', 'pending', outcome(changed)))
            tests.append((source, 'preserve', 'protected', outcome(copy.deepcopy(packet))))
        elif method in ('visual-gap', 'menu-replay'):
            if 'surface' not in events or (events['surface']['data']['status'] == 'candidate') != (method == 'menu-replay'):
                continue
            changed = copy.deepcopy(packet)
            changed['events'] = changed['events'][:3]
            tests.append((source, 'surface-only', 'pending', outcome(changed)))
            changed['events'][2]['data']['action_authorized'] = True
            tests.append((source, 'no-authority', 'invalid', outcome(changed)))
        elif method == 'exit-regression' and 'final' in events and events['result']['data']['state'] == 'twice-empty' and not events['final']['data']['count']:
            for name, index, field, value, expect in [('reopen', 6, 'count', 4, 'protected'),
                    ('missing-idle', 4, 'idle', None, 'invalid'), ('late-wake', 5, 'wake', 'deadline', 'invalid'),
                    ('one-sample', 5, 'samples', events['result']['data']['samples'][-1:], 'invalid')]:
                changed = copy.deepcopy(packet)
                changed['events'][index]['data'][field] = value
                tests.append((source, name, expect, outcome(changed)))
    check(bool(tests))
    status = 'verified' if all(x[2] == x[3] for x in tests) else 'failed'
    return dict(job=job['job'], result=status, checks=len(tests), evidence=digest([job['job'], status, tests]))


class Journal:
    """Single trusted local directory, one writer. Survives process exit, not a power-loss guarantee."""
    def __init__(self, root, scope):
        self.root = Path(root)
        self.scope = scope
        self.prefix = []
        check(self.root.is_dir() and not self.root.is_symlink() and not getattr(self.root, 'is_junction', lambda: False)())
        paths = []
        for path in self.root.iterdir():
            check(not path.is_symlink() and path.is_file())
            if re.fullmatch(r'\.pending-[0-9a-f]{32}', path.name):
                continue
            check(re.fullmatch(r'[0-9]{5}\.json', path.name) and len(paths) < MAX_JOBS)
            paths.append(path)
        for index, path in enumerate(sorted(paths)):
            check(path.name == f'{index:05}.json' and path.stat().st_size <= 512)
            with path.open('rb') as stream:
                record = read(stream)
            shape(record, 'scope receipt')
            check(record['scope'] == scope)
            self.prefix.append(record['receipt'])

    def publish(self, receipt):
        target = self.root / f'{len(self.prefix):05}.json'
        pending = self.root / ('.pending-' + secrets.token_hex(16))
        with pending.open('xb') as tmp:
            tmp.write(json.dumps(dict(scope=self.scope, receipt=receipt), sort_keys=True).encode())
            tmp.flush()
            os.fsync(tmp.fileno())
        os.link(pending, target)
        pending.unlink()
        self.prefix.append(receipt)


def choose(batches, manifests, receipts, *, run=False, checkpoint=None):
    """One proposal per binding, method and frozen evidence set, with no implicit retries."""
    check(type(batches) is list and type(manifests) is list and 0 < len(batches) == len(manifests) <= 64)
    check(type(receipts) is list and len(receipts) <= MAX_JOBS)
    completed, packets = {}, {}
    for receipt in receipts:
        shape(receipt, 'job result checks evidence')
        key = code(receipt['job'], 64)
        code(receipt['evidence'], 64)
        check(type(receipt['checks']) is int and receipt['checks'] > 0)
        check(key not in completed and receipt['result'] in ('verified', 'failed'))
        completed[key] = receipt
    sessions, runs, groups, protected = set(), set(), {}, {}
    for batch, manifest in zip(batches, manifests):
        report = compile_batch(batch, manifest)
        for packet in batch:
            h = packet['header']
            check(h['session'] not in sessions)
            sessions.add(h['session'])
            for event in packet['events']:
                if event['kind'] == 'armed':
                    run_id = event['data']['run']
                    check(run_id not in runs)
                    runs.add(run_id)
            key = h['id']
            row = report['products'][key]
            packets[row['source']] = packet
            reason = row['reason']
            if reason in ('service', 'dedicated-residual', 'identity'):
                protected.setdefault(key, set()).add(reason)
            groups.setdefault((key, h['binding']), []).append(row)
    jobs, done = [], []
    for (key, binding), rows in groups.items():
        if key in protected:
            continue
        methods = set()
        for row in rows:
            if row['reason'] == 'task':
                methods.add('task-guard')
            elif row['state'] == 'protected':
                methods.add('incomplete-replay')
            if row['surface']:
                methods.add('menu-replay' if row['surface']['status'] == 'candidate' else 'visual-gap')
            if row['state'] == 'exit-observed':
                methods.add('exit-regression')
        anchors = sorted(r['source'] for r in rows)
        for method in methods:
            job = dict(id=key, binding=binding, method=method, sources=anchors)
            stamp = digest(job)
            job['job'] = stamp
            if stamp in completed:
                check(completed[stamp] == replay(job, packets))
                done.append(completed[stamp])
            else:
                jobs.append(job)
    check(len(jobs) + len(done) <= MAX_JOBS)
    jobs.sort(key=lambda j: (PRIORITY.index(j['method']), j['id'], j['binding']))
    if checkpoint is not None:
        check(run and not receipts)
        journal = Journal(checkpoint, digest(['offline-replay-v1', batches, manifests]))
        for stored in journal.prefix:
            check(jobs and not (done and done[-1]['result'] == 'failed'))
            shape(stored, 'job result checks evidence')
            check(type(stored['checks']) is int and stored == replay(jobs.pop(0), packets))
            done.append(stored)
    if run and not any(r['result'] == 'failed' for r in done):
        while jobs:
            result = replay(jobs.pop(0), packets)
            if checkpoint is not None:
                journal.publish(result)
            done.append(result)
            if result['result'] == 'failed':
                break
    done.sort(key=lambda row: row['job'])
    return dict(next=jobs[0] if jobs else None, outstanding=len(jobs), receipts=done,
                failed=sum(r['result'] == 'failed' for r in done), stale=len(set(completed) - {r['job'] for r in done}),
                protected={k: sorted(v) for k, v in protected.items()},
                mode='offline-only', action_authorized=False, training='hold')


def read(stream):
    raw = stream.read(2097153)
    check(len(raw) <= 2097152)
    return json.loads(raw.decode('utf8'), object_pairs_hook=unique)


if __name__ == '__main__':
    try:
        tail = sys.argv[3:]
        check(len(sys.argv) >= 3 and sys.argv[1] == '--manifest' and
              (tail in ([], ['--replay']) or (len(tail) == 3 and tail[:2] == ['--replay', '--checkpoint'] and tail[2])))
        with Path(sys.argv[2]).open('rb') as trusted:
            controls = read(trusted)
        shape(controls, 'manifests receipts')
        report = choose(read(sys.stdin.buffer), **controls, run=bool(tail), checkpoint=tail[2] if len(tail) == 3 else None)
        print(json.dumps(report, sort_keys=True))
        sys.exit(1 if report['failed'] else 0)
    except (ValueError, TypeError, KeyError, OSError, RecursionError, OverflowError):
        print('{"state":"invalid","action_authorized":false}')
        sys.exit(2)
