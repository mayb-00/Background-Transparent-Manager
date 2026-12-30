"""Extract literal Windows .resw labels without resolving resource references."""
import re

from .setting_discovery import layout_nodes, require


_SPACE = '{http://www.w3.org/XML/1998/namespace}space'
_NON_LABEL = re.compile(r'[<>%{}@$\\/]|\b[a-z][a-z0-9+.-]*:\S|\bwww\.', re.I)


def labels(raw: bytes) -> list[str]:
    root = layout_nodes(raw)[0]
    require(root.tag == 'root')
    keys = set()
    result = {}
    for data in root.findall('data'):
        name = data.get('name')
        if not name:
            continue
        require(name not in keys)
        keys.add(name)
        if not name.endswith(('.Header', '.Content', '.Title')):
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
        if (0 < len(text) <= 96 and text.isprintable() and text == text.strip()
                and not _NON_LABEL.search(text)):
            result[text] = None
    return list(result)
