"""Static Fluent label/reference join. Archive members use outer!inner!/path.

Plain paths share one archive. This is a bounded lexical subset, not a JS
interpreter or a Fluent renderer. Results are plain text, not trusted markup.
"""

import re
import unicodedata
from collections import defaultdict
from html.parser import HTMLParser

_KEY = r"[a-zA-Z][a-zA-Z0-9_-]{0,127}"
_MESSAGE = re.compile(rf"({_KEY})[ \t]*=[ \t]*(.*)", re.S)
_ATTR = re.compile(rf"\n[ \t]+\.({_KEY})[ \t]*=[ \t]*")
_LABELS = ('label', 'title', 'tooltiptext', 'tooltip', 'aria-label', 'placeholder', 'alt')
_LOCALE = re.compile(r'/(zh-cn|en-us|en-gb|en)/')
_UNSAFE = re.compile(r'^[=+@-]|[{}<>`$\\|;&\u2028\u2029]|://|(?:javascript|data|file|vbscript)\s*:', re.I)


def _labels(text):
    for block in re.split(r'\n(?=[^\s}])', text.replace('\r\n', '\n')):
        match = _MESSAGE.fullmatch(block)
        if not match:
            continue
        key, body = match.groups()
        value, *attrs = _ATTR.split(body)
        fields = dict(zip(attrs[::2], attrs[1::2]))
        for candidate in (value, *(fields.get(name, '') for name in _LABELS)):
            label = candidate.strip(' \t\n')
            if (0 < len(label) <= 200 and not _UNSAFE.search(label)
                    and not any(unicodedata.category(c).startswith('C') for c in label)
                    and any(c.isalnum() for c in label)):
                yield key, label
                break


# Consume comments, templates and escaped strings as whole tokens. Only an
# entire unescaped string literal can match a key. Skip simple regex literals.
_JS = re.compile(r'''//[^\n\r]*|/\*.*?(?:\*/|\Z)
    | (?:^|(?<=[=(:,;!])|\breturn\b)[ \t]*+/(?![/*])(?:\\.|[^/\\\r\n]++)++/
    | `(?:\\.|[^`\\]++)*+(?:`|\Z)
    | "(?:\\.|[^"\\\r\n]++)*+(?:"|$)
    | '(?:\\.|[^'\\\r\n]++)*+(?:'|$)
    ''', re.S | re.X | re.M)
_LITERAL = re.compile(rf'''(['"])({_KEY})\1''')


def _js_keys(text):
    for token in _JS.finditer(text):
        if match := _LITERAL.fullmatch(token.group()):
            yield match[2]


class _Markup(HTMLParser):
    def __init__(self):
        super().__init__()
        self.keys = []

    def handle_starttag(self, tag, attrs):
        for name, value in attrs:
            if name == 'data-l10n-id' and value and re.fullmatch(_KEY, value):
                self.keys.append(value)


def _markup_keys(text):
    parser = _Markup()
    try:
        parser.feed(text)
        parser.close()
    except (AssertionError, ValueError):
        return []
    return parser.keys


def rows(files: dict[str, bytes]) -> list[tuple[str, str, str, str]]:
    """Prefer zh-CN per archive/key. Keep distinct file pairs, not repeats
    within one source file. Fail closed on aggregate budget exhaustion.
    """
    if len(files) > 20_000 or any(len(p) > 1024 for p in files):
        return []
    definitions = defaultdict(list)
    references = defaultdict(list)
    budget = 32 << 20
    entries = 100_000
    for path in sorted(files):
        if not path.isprintable():
            continue
        archive, _, member = path.replace('\\', '/').rpartition('!')
        member = '/' + member.lower().lstrip('/')
        ext = member.rsplit('.', 1)[-1]
        if ext not in ('ftl', 'js', 'mjs', 'xhtml'):
            continue
        locale = _LOCALE.search(member)
        if ext == 'ftl' and not locale:
            continue
        data = files[path]
        if len(data) > 2 << 20:
            if ext == 'ftl':
                return []
            continue
        budget -= len(data)
        if budget < 0:
            return []
        try:
            text = data.decode('utf-8-sig')
        except UnicodeDecodeError:
            if ext == 'ftl':
                return []
            continue
        if ext == 'ftl':
            for key, label in _labels(text):
                definitions[archive, key].append((locale[1] == 'zh-cn', path, label))
                entries -= 1
                if entries < 0:
                    return []
        else:
            keys = _markup_keys(text) if ext == 'xhtml' else _js_keys(text)
            seen = set()
            for key in keys:
                if key in seen:
                    continue
                seen.add(key)
                references[archive, key].append(path)
                entries -= 1
                if entries < 0:
                    return []

    result = []
    for scope, candidates in definitions.items():
        sources = references.get(scope)
        if not sources:
            continue
        prefer_zh = any(zh for zh, _, _ in candidates)
        for zh, path, label in candidates:
            if zh == prefer_zh:
                if len(result) + len(sources) > 50_000:
                    return []
                result.extend((path, source, scope[1], label) for source in sources)
    return sorted(result)
