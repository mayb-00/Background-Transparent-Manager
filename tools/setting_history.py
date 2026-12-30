"""Read an approved historical observation from memory; never dispatch actions."""
from collections import deque
import hashlib
import json
import re


MAX_BYTES = 256 * 1024
MAX_PAGES = 256
MAX_ROUTES = 1024
MAX_PATHS = 128
_PAGE_ID = re.compile(r'[A-Za-z0-9_][A-Za-z0-9_.-]{0,63}')


def _unique(pairs):
    obj = dict(pairs)
    if len(obj) != len(pairs):
        raise ValueError('duplicate key')
    return obj


def _reject_constant(_):
    raise ValueError('invalid JSON number')


def matched(raw: bytes, profile: dict, entry_sha: str, file_version: str) -> list[tuple[str, ...]]:
    """A trusted reviewed profile binds map scope separately from executable FileVersion."""
    if type(raw) is not bytes or len(raw) > MAX_BYTES:
        return []
    try:
        image = profile['Images'][0]
        if (not all(type(v) is str and v.strip() for v in (file_version, image['Signer'], entry_sha)) or
                not re.fullmatch('[0-9a-f]{64}', entry_sha) or entry_sha != image['Digest'].lower() or
                file_version != profile['Version'] or file_version != profile['ReviewedVersion']):
            return []
        # Review.cs binds UTF-8 text with CRLF normalized, unlike standalone routes().
        data = raw.replace(b'\r\n', b'\n')
        paths = routes(data, profile['MapDigest'].lower(), profile['Name'], profile['EvidenceVersion'])
        if not paths:
            return []
        card = json.loads(data)
        if (card['scope']['publisher'] == image['Signer'] and
                card['observations']['reviewedFileVersion'] == file_version):
            return paths
    except (AttributeError, IndexError, KeyError, TypeError):
        pass
    return []


def routes(raw: bytes, digest: str, product: str, version: str) -> list[tuple[str, ...]]:
    """Return all distinct shortest observed paths, or [] on rejection or overflow."""
    if (type(raw) is not bytes or len(raw) > MAX_BYTES or
            not all(type(s) is str and s.strip() for s in (digest, product, version)) or
            hashlib.sha256(raw).hexdigest() != digest):
        return []
    try:
        card = json.loads(raw.decode('utf-8'), object_pairs_hook=_unique,
                          parse_constant=_reject_constant)
    except (ValueError, RecursionError):
        return []
    if (not isinstance(card, dict) or card.get('schema') != 'btm-ui-map-1' or
            card.get('authority') != 'observation-only'):
        return []
    scope = card.get('scope')
    if (not isinstance(scope, dict) or scope.get('product') != product or
            scope.get('version') != version or scope.get('platform') != 'windows-desktop'):
        return []

    entry, pages = card.get('entry'), card.get('pages')
    if (not isinstance(entry, str) or not isinstance(pages, dict) or len(pages) > MAX_PAGES
            or entry not in pages or 'settings' not in pages):
        return []
    budget = MAX_ROUTES
    for name, page in pages.items():
        if (not _PAGE_ID.fullmatch(name) or not isinstance(page, dict) or
                not isinstance(page.get('routes'), dict)):
            return []
        budget -= len(page['routes'])
        if budget < 0:
            return []

    # Keep only shortest predecessors. Parallel controls are one page transition.
    queue = deque([entry])
    distance = {entry: 0}
    parents = {entry: set()}
    while queue:
        source = queue.popleft()
        if source == 'settings':
            break
        depth = distance[source] + 1
        for edge in pages[source]['routes'].values():
            if (not isinstance(edge, dict) or edge.get('kind') != 'open' or
                    edge.get('evidence') != 'observed'):
                continue
            target = edge.get('expect')
            if not isinstance(target, str) or target not in pages:
                continue
            if target not in distance:
                distance[target] = depth
                parents[target] = set()
                queue.append(target)
            if distance[target] == depth:
                parents[target].add(source)

    if 'settings' not in distance:
        return []
    # Every pending suffix has at least one completion back to entry.
    pending = [('settings',)]
    result = []
    while pending:
        path = pending.pop()
        if path[0] == entry:
            result.append(path)
        else:
            pending.extend((parent,) + path for parent in parents[path[0]])
            if len(pending) + len(result) > MAX_PATHS:
                return []
    return sorted(result)
