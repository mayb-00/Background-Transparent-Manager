"""Extract literal Windows .resw labels without resolving resource references."""
import re
import unicodedata
from collections import Counter

from .setting_discovery import layout_nodes, require
from .setting_questions import _text


_SPACE = '{http://www.w3.org/XML/1998/namespace}space'
_NON_LABEL = re.compile(r'[<>%{}@$\\/]|\b[a-z][a-z0-9+.-]*:\S|\bwww\.', re.I)


def _strings(raw, suffixes):
    root = layout_nodes(raw)[0]
    require(root.tag == 'root')
    keys = set()
    for data in root.findall('data'):
        name = data.get('name')
        if not name:
            continue
        require(name not in keys)
        keys.add(name)
        if not name.endswith(suffixes):
            continue
        # Allow only ordinary string metadata, never type, mimetype or references.
        if set(data.attrib) - {'name', _SPACE} or (data.text or '').strip():
            continue
        if any(child.tag not in ('value', 'comment') or (child.tail or '').strip() for child in data):
            continue
        values = data.findall('value')
        if len(values) != 1:
            continue
        value = values[0]
        if len(value) or set(value.attrib) - {_SPACE}:
            continue
        text = value.text or ''
        if 0 < len(text) <= 96 and text.isprintable() and text == text.strip():
            yield name, text


def labels(raw: bytes) -> list[str]:
    strings = _strings(raw, ('.Header', '.Content', '.Title'))
    return list(dict.fromkeys(text for _, text in strings if not _NON_LABEL.search(text)))


def _literal(text):
    folded = unicodedata.normalize('NFKC', text)
    return not (_NON_LABEL.search(text) or _NON_LABEL.search(folded) or
                any(token in folded for token in (':', '٪', '■', '◆', '已隐藏', ' · ')))


def contextual(raw: bytes) -> list[str]:
    """Return unambiguous module-qualified labels in Header order."""
    titles = {}
    headers = []
    for name, text in _strings(raw, ('.ModuleTitle', '.Header')):
        title = re.fullmatch(r'([A-Za-z0-9]+)\.ModuleTitle', name)
        if title and _literal(text):
            titles[title[1]] = text
        header = re.fullmatch(r'([A-Za-z0-9]+)_.+\.Header', name)
        if header and _literal(text.removesuffix(' (%)')):
            headers.append((header[1], text))

    # A shared title is ambiguous even if only one module has headers.
    def canonical(value):
        return ' '.join(unicodedata.normalize('NFKC', value).casefold().split())

    counts = Counter(canonical(title) for title in titles.values())
    candidates = []
    for module, text in headers:
        title = titles.get(module)
        if title is None or counts[canonical(title)] != 1:
            continue
        try:
            candidate = _text(f'{title} · {text}')
        except ValueError:
            continue
        candidates.append(candidate)
    occurrences = Counter(map(canonical, candidates))
    return [text for text in candidates if occurrences[canonical(text)] == 1]
