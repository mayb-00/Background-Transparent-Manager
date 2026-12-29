"""Static, local label leads from an approved pair of UI dictionaries. Never evaluate scripts."""
import hashlib
import json
import re


def check(value):
    if not value:
        raise ValueError('unsupported or ambiguous language resource')


def pairs(items):
    check(len(items) <= 40000 and len(dict(items)) == len(items))
    return dict(items)


def literal(text):
    # Decode a deliberately small subset of a quoted string containing one JSON object.
    # Neither the wrapper nor any expressions surrounding the literal are interpreted.
    marker = 'JSON.parse('
    check(text.count(marker) == 1)
    tail = text.partition(marker)[2]
    check(len(tail) > 3 and tail[0] in "'\"`" and '${' not in tail)
    quote = tail[0]
    out, start = [], 1
    escapes = dict(zip("'\"`\\/bfnrtv", "'\"`\\/\b\f\n\r\t\v"))
    token = re.compile(r'[\\' + re.escape(quote) + r'\r\n]')
    while True:
        match = token.search(tail, start)
        check(match and len(out) < 600000)
        i = match.start()
        out.append(tail[start:i])
        if tail[i] == quote:
            check(tail[i+1:i+2] == ')')
            return ''.join(out)
        check(tail[i] == '\\' and i+1 < len(tail))
        code = tail[i+1]
        start = i + 2
        if code in 'xu':
            width = 2 if code == 'x' else 4
            digits = tail[start:start+width]
            check(len(digits) == width and re.fullmatch(r'[a-fA-F0-9]+', digits))
            out.append(chr(int(digits, 16)))
            start += width
        else:
            check(code in escapes)
            out.append(escapes[code])


def dictionary(raw):
    check(type(raw) is bytes and 0 < len(raw) <= 2097152)
    text = raw.decode('utf-8-sig').strip()
    try:
        data = json.loads(text if text.startswith('{') else literal(text), object_pairs_hook=pairs)
    except RecursionError as error:
        raise ValueError('invalid dictionary') from error
    check(type(data) is dict and data and all(type(v) is str for v in data.values()))
    return data


def leads(first, second, terms, limit=64):
    """Return local candidates, not settings, values, menu paths or permission to edit."""
    check(type(terms) is list and 1 <= len(terms) <= 16 and type(limit) is int and 1 <= limit <= 128)
    check(all(type(t) is str and 2 <= len(t) <= 40 and t.strip() == t and t.isprintable() for t in terms))
    a, b = dictionary(first), dictionary(second)
    keys = set(a) & set(b)
    rows = []
    for key in sorted(keys):
        if not re.fullmatch('[a-zA-Z0-9_./#-]{1,140}', key):
            continue
        labels = (a[key], b[key])
        if not all(1 <= len(v) <= 80 and v.isprintable() and v.strip() == v and
                   not any(c in v for c in '<>{}%@$') and '://' not in v for v in labels):
            continue
        if any(term.casefold() in v.casefold() for term in terms for v in labels):
            rows.append(dict(ref=hashlib.sha256(key.encode()).hexdigest(), label=b[key], alternate=a[key]))
    return dict(kind='localization-only', matched=len(rows), truncated=len(rows) > limit,
                evidence=[hashlib.sha256(raw).hexdigest() for raw in (first, second)],
                leads=rows[:limit], route=None, value=None, action_authorized=False, training='hold')
