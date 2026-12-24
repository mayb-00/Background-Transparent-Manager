"""Offline Store route triage. No network, installation, registry access or rule generation."""
import json
import re
import sys
import unicodedata


PRODUCT = re.compile(r'[A-Z0-9]{12,14}')
PACKAGE = re.compile(r'[A-Za-z][A-Za-z0-9_]*(?:\.[A-Za-z][A-Za-z0-9_]*)+')
ANDROID = 'TencentAndroid'


def require(value):
    if not value:
        raise ValueError('invalid projection')


def unique(pairs):
    obj = dict(pairs)
    require(len(obj) == len(pairs))
    return obj


def token(value, pattern):
    require(type(value) is str and 0 < len(value) <= 200 and pattern.fullmatch(value))
    return value


def title_key(value):
    require(type(value) is str and 1 <= len(value) <= 200 and value.isprintable() and value.strip())
    return ' '.join(unicodedata.normalize('NFKC', value).casefold().split())


def project(payload):
    # Only public catalog fields. Never accept installation URLs or command lines as input to plan().
    require(type(payload) is dict)
    installer = payload.get('Installer') or {}
    require(type(installer) is dict)
    route = installer.get('Type')
    row = dict(product=payload.get('ProductId'), title=payload.get('Title'), publisher=payload.get('PublisherName'),
               route=route, installer_id=None, package=None)
    if route == ANDROID:
        extra = installer.get('Extras') or {}
        require(type(extra) is dict)
        row.update(installer_id=installer.get('Id'), package=extra.get('PackageId'))
    return row


def plan(data):
    require(type(data) is dict and set(data) == {'schema', 'listings', 'origins'} and
            type(data['schema']) is int and data['schema'] == 1)
    rows, origins = data['listings'], data['origins']
    require(type(rows) is list and 1 <= len(rows) <= 128 and type(origins) is list and len(origins) <= 128)
    products, titles, packages, queue = {}, {}, {}, []
    for index, row in enumerate(rows, 1):
        require(type(row) is dict and set(row) == {'product', 'title', 'publisher', 'route', 'installer_id', 'package'})
        product = token(row['product'], PRODUCT)
        require(product not in products)
        products[product] = index
        titles.setdefault(title_key(row['title']), []).append(index)
        title_key(row['publisher'])
        route = row['route']
        require(route is None or (type(route) is str and re.fullmatch('[a-zA-Z0-9_-]{1,48}', route)))
        status = 'unknown'
        if route == ANDROID:
            identifier, package = row['installer_id'], row['package']
            for value in (identifier, package):
                if value is not None:
                    token(value, PACKAGE)
            if identifier is not None and package is not None:
                status = 'android-hypothesis' if identifier == package else 'conflict'
            # Include partial/conflicting claims in the ambiguity check, not in the reusable group.
            for value in {identifier, package} - {None}:
                packages.setdefault(value, []).append(index)
        else:
            require(row['installer_id'] is None and row['package'] is None)
            if route in ('WPM', 'WindowsUpdate'):
                status = 'separate-route'
        queue.append(dict(index=index, status=status))
    shared = []
    for item, row in zip(queue, rows):
        if item['status'] == 'android-hypothesis':
            if len(packages[row['package']]) != 1:
                item['status'] = 'ambiguous'
            else:
                shared.append(item['index'])
    links = []
    for index, origin in enumerate(origins, 1):
        require(type(origin) is dict and set(origin) == {'app', 'entry', 'verified', 'source'})
        # The channel record is a single piece of evidence, not independent votes.
        for key in ('app', 'entry'):
            if origin[key] is not None:
                token(origin[key], PACKAGE)
        require(all(type(origin[k]) is bool or origin[k] is None for k in ('verified', 'source')))
        app, entry = origin['app'], origin['entry']
        flags = (origin['verified'], origin['source'])
        matches = packages.get(app, [])
        linked = None
        if False in flags or (app and entry and app != entry):
            status = 'conflict'
        elif not app or not entry or None in flags or not matches:
            status = 'unverified'
        elif len(matches) != 1:
            status = 'ambiguous'
        else:
            candidate = matches[0]
            status = queue[candidate - 1]['status']
            if status == 'android-hypothesis':
                status, linked = 'consistent', candidate
            elif status == 'unknown':
                status = 'unverified'
        links.append(dict(index=index, status=status, listing=linked))
    return dict(schema=1, listings=queue, same_title=[ids for ids in titles.values() if len(ids) > 1],
                shared_questions=shared, origins=links)


def main():
    try:
        require(sys.argv[1:] in ([], ['--catalog']))
        catalog = len(sys.argv) == 2
        limit = 4194304 if catalog else 262144
        raw = sys.stdin.buffer.read(limit + 1)
        require(len(raw) <= limit)
        data = json.loads(raw.decode('utf8'), object_pairs_hook=unique)
        if catalog:
            require(type(data) is list and 1 <= len(data) <= 128)
            require(all(type(item) is dict for item in data))
            data = dict(schema=1, listings=[project(item.get('Payload')) for item in data], origins=[])
        report = plan(data)
    except (ValueError, OSError, RecursionError):
        print('{"status":"invalid"}')
        return 2
    print(json.dumps(report, separators=(',', ':')))
    return int(any(item['status'] in ('conflict', 'unknown', 'unverified', 'ambiguous')
                   for item in report['listings'] + report['origins']))


if __name__ == '__main__':
    sys.exit(main())
