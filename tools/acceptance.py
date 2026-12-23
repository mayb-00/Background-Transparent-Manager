"""Offline scorecard for paired isolated trials. Never discovers or changes processes."""
import json
import sys


METRICS = ('unwanted_survivors', 'promotional_windows', 'unrequested_downloads', 'unrequested_installs')
GUARDS = ('isolated', 'matched_conditions', 'complete', 'exit_verified', 'attribution_verified',
          'security_healthy', 'normal_use', 'unrelated_untouched', 'rollback_verified')


def unique(pairs):
    result = dict(pairs)
    if len(result) != len(pairs):
        raise ValueError('duplicate')
    return result


def evaluate(data):
    if (type(data) is not dict or set(data) != {'schema', 'kind', 'pairs'} or
            type(data['schema']) is not int or data['schema'] != 1 or
            data['kind'] not in ('synthetic', 'isolated') or type(data['pairs']) is not list or
            not 1 <= len(data['pairs']) <= 12):
        raise ValueError('schema')
    missing, failed = set(), set()
    observed = dict.fromkeys(METRICS, 0)
    for pair in data['pairs']:
        if type(pair) is not dict or set(pair) != {*GUARDS, 'baseline', 'managed'}:
            raise ValueError('pair')
        for key in GUARDS:
            value = pair[key]
            if value is None:
                missing.add(key)
            elif type(value) is not bool:
                raise ValueError('guard')
            elif not value:
                failed.add(key)
        for side in ('baseline', 'managed'):
            row = pair[side]
            if type(row) is not dict or set(row) != set(METRICS):
                raise ValueError('metrics')
            for key in METRICS:
                count = row[key]
                if count is None:
                    missing.add(key)
                elif type(count) is not int or not 0 <= count <= 1000000:
                    raise ValueError('count')
                elif count and side == 'managed':
                    failed.add(key)
                elif count:
                    observed[key] += 1
    missing.update(key for key, n in observed.items() if n < 3)
    status = 'failed' if failed else 'incomplete' if missing else 'synthetic-only' if data['kind'] == 'synthetic' else 'review-required'
    return {'kind': data['kind'], 'status': status, 'pairs': len(data['pairs']),
            'baseline_positive_pairs': observed, 'failed': sorted(failed), 'missing': sorted(missing)}


def main():
    try:
        raw = sys.stdin.buffer.read(32769)
        if len(raw) > 32768 or len(sys.argv) != 1:
            raise ValueError('limit')
        result = evaluate(json.loads(raw.decode('utf-8'), object_pairs_hook=unique))
    except (ValueError, RecursionError, OSError):
        print('{"status":"invalid"}')
        return 2
    print(json.dumps(result, sort_keys=True))
    return int(result['status'] in ('failed', 'incomplete'))


if __name__ == '__main__':
    sys.exit(main())
