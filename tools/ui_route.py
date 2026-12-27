"""Offline review of a sanitized menu observation. No desktop access or action dispatch."""
import json
from pathlib import Path
import sys

CARD = Path(__file__).resolve().parents[1] / 'samples' / 'ui-map.json'


def unique(pairs):
    if len(dict(pairs)) != len(pairs):
        raise ValueError('duplicate key')
    return dict(pairs)


def load_card(path=CARD):
    card = json.loads(path.read_bytes(), object_pairs_hook=unique)
    if card['schema'] != 'btm-ui-map-1' or card['authority'] != 'observation-only':
        raise ValueError('invalid map')
    return card


def match(card, query):
    """Return a historical route hint only; sibling lists must come from one parent each."""
    def result(state, **extra):
        return dict(state=state, action_authorized=False, **extra)

    if type(query) is not dict or set(query) != {'scope', 'page', 'route', 'groups'}:
        raise ValueError('invalid query')
    scope = query['scope']
    if (type(scope) is not dict or scope != card['scope'] or
            any(type(scope[k]) is not type(v) for k, v in card['scope'].items())):
        return result('scope_changed')
    if not all(type(query[k]) is str for k in ('page', 'route')):
        raise ValueError('invalid query')
    page = card['pages'].get(query['page'])
    route = page and page['routes'].get(query['route'])
    if not route or 'siblings' not in route:
        return result('manual_review')
    groups = query['groups']
    if type(groups) is not list or len(groups) > 32:
        raise ValueError('invalid groups')
    wanted = route['label']
    matches = []
    for group in groups:
        if type(group) is not list or not 1 <= len(group) <= 32:
            raise ValueError('invalid group')
        for row in group:
            if (type(row) is not list or len(row) != 3 or type(row[0]) is not str or
                    type(row[1]) is not str or type(row[2]) is not bool):
                raise ValueError('invalid observation')
            if row[1] == wanted:
                matches.append((group, row))
    if not matches:
        return result('absent')
    if len(matches) > 1:
        return result('ambiguous')
    group, row = matches[0]
    if [item[1] for item in group] != route['siblings'] or any(item[0] != route['role'] for item in group):
        return result('layout_changed')
    if not row[2]:
        return result('disabled_or_unknown')
    return result('candidate', label=wanted, expected_page=route['expect'])


def main():
    try:
        if sys.argv[1:] and (len(sys.argv) != 3 or sys.argv[1] != '--map'):
            raise ValueError('invalid arguments')
        card = load_card(Path(sys.argv[2]) if len(sys.argv) == 3 else CARD)
        raw = sys.stdin.buffer.read(16385)
        if len(raw) > 16384:
            raise ValueError('oversize')
        answer = match(card, json.loads(raw.decode('utf8'), object_pairs_hook=unique))
    except (OSError, ValueError, KeyError, TypeError, AttributeError, RecursionError):
        print('{"state":"invalid","action_authorized":false}')
        return 2
    print(json.dumps(answer, sort_keys=True))
    return 0


if __name__ == '__main__':
    sys.exit(main())
