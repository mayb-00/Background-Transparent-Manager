"""Local setting discovery over host-approved public labels, never executable targets."""
import hashlib
import json
import pyexpat
import re
import secrets
from threading import Lock
import xml.etree.ElementTree as ET
from collections import Counter


def require(ok):
    if not ok:
        raise ValueError('invalid setting evidence')


def label(value):
    require(type(value) is str and 0 < len(value) <= 96 and value.strip() == value and value.isprintable())
    return value


def sha(data):
    return hashlib.sha256(data).hexdigest()


def encode(data):
    return json.dumps(data, ensure_ascii=False, sort_keys=True, separators=(',', ':'), allow_nan=False).encode()


def stamp(value):
    require(type(value) is str and re.fullmatch('[0-9a-f]{64}', value))
    return value


def layout_nodes(raw):
    """Parse one bounded UTF-8 resource. Only reviewed callers select fields."""
    require(type(raw) is bytes and 0 < len(raw) <= 262144 and pyexpat.version_info >= (2, 7, 2))
    text = raw.decode('utf-8-sig')
    require('\0' not in text and '<!DOCTYPE' not in text and '<!ENTITY' not in text)
    if text.startswith('<?xml'):
        declaration, end, text = text.partition('?>')
        require(end and ('encoding' not in declaration or re.search(r'''encoding\s*=\s*["']utf-8["']''', declaration, re.I)))
    try:
        root = ET.fromstring(text)
    except ET.ParseError as error:
        raise ValueError('invalid layout') from error
    nodes = []
    for node in root.iter():
        require(len(nodes) < 4096)
        nodes.append(node)
    return nodes


def resource(raw):
    """Parse only bounded UTF-8 layout bytes; ignore paths, names, actions and declared defaults."""
    rows = []
    for node in layout_nodes(raw):
        kind = node.tag.rsplit('}', 1)[-1].casefold()
        if kind not in ('checkbox', 'radiobutton', 'togglebutton', 'toggleswitch'):
            continue
        labels = {v.strip() for k, v in node.attrib.items() if k.casefold() in ('text', 'content', 'label', 'header') and v.strip()}
        if len(labels) != 1:
            continue
        choice = kind == 'radiobutton' or any(k.lower() in ('group', 'groupname') or
                 (k.lower() == 'style' and 'radio' in v.lower()) for k, v in node.attrib.items())
        rows.append(('choice' if choice else 'toggle', label(labels.pop())))
    return rows


def page(route, evidence, controls, source):
    """Host supplies only reviewed settings labels, not general window contents or account data."""
    require(source in ('layout', 'observed') and type(controls) is list and len(controls) <= 128)
    require(type(route) is list and 1 <= len(route) <= 8)
    result = dict(route=[label(x) for x in route], evidence=stamp(evidence), source=source, controls=[])
    for role, name in controls:
        require(role in ('toggle', 'choice'))
        result['controls'].append([role, label(name)])
    return result


def unique(pairs):
    require(len(pairs) == len(dict(pairs)))
    return dict(pairs)


class Inquiry:
    """One blind question. Both responses must refer to the same frozen options, not UI positions."""
    def __init__(self, binding, pages, wish):
        require(type(pages) is list and 1 <= len(pages) <= 24)
        frozen = [page(**p) for p in pages]
        require(len({tuple(p['route']) for p in frozen}) == len(frozen))
        self.binding = stamp(binding)
        self.wish = label(wish)
        self.anchor = sha(encode([binding, frozen, wish]))
        self.rows = [(p, role, name) for p in frozen for role, name in p['controls']]
        require(len(self.rows) <= 256)
        secrets.SystemRandom().shuffle(self.rows)
        self.challenge = secrets.token_hex(12)
        self.used = False
        self._lock = Lock()

    def question(self):
        return dict(wish=self.wish, challenge=self.challenge, choices=[
            dict(index=i, name=name, role=role, route=list(p['route']))
            for i, (p, role, name) in enumerate(self.rows)])

    def conclude(self, replies):
        with self._lock:
            require(not self.used)
            self.used = True
        require(type(replies) is list and len(replies) == 2)
        answer = []
        for raw in replies:
            require(type(raw) is str and len(raw) <= 160)
            item = json.loads(raw, object_pairs_hook=unique)
            require(type(item) is dict and item.keys() == {'challenge', 'pick'} and item['challenge'] == self.challenge)
            i = item['pick']
            require(i == 'stop' or (type(i) is int and 0 <= i < len(self.rows)))
            answer.append(i)
        result = dict(schema='setting-candidate-1', binding=self.binding, anchor=self.anchor,
                      state='unresolved', wish=self.wish, review_required=True,
                      action_authorized=False, current_value=None, training='hold')
        if answer[0] != answer[1] or 'stop' in answer:
            return result
        p, role, name = self.rows[answer[0]]
        if Counter(n for _, n in p['controls'])[name] != 1:
            return result
        return dict(result, state='candidate', route=list(p['route']), source=p['source'],
                    evidence=p['evidence'], role=role, name=name,
                    preserve=[n for _, n in p['controls'] if n != name])


def reviewed_hint(candidate, approved_sha, binding, pages):
    """Recheck a separately approved candidate against a fresh, ordered host capture."""
    require(stamp(approved_sha) == sha(encode(candidate)))
    require(candidate['state'] == 'candidate' and candidate['binding'] == stamp(binding))
    fresh = Inquiry(binding, pages, candidate['wish'])
    require(fresh.anchor == candidate['anchor'])
    match = [(p, role, name) for p, role, name in fresh.rows
             if p['route'] == candidate['route'] and name == candidate['name']]
    require(len(match) == 1)
    p, role, name = match[0]
    require(candidate['source'] == p['source'] and candidate['evidence'] == p['evidence']
            and candidate['role'] == role and candidate['action_authorized'] is False
            and candidate['current_value'] is None and candidate['training'] == 'hold'
            and candidate['review_required'] is True and candidate['schema'] == 'setting-candidate-1'
            and candidate['preserve'] == [n for _, n in p['controls'] if n != name])
    return dict(Route=' → '.join(p['route']), Label=name, Source=p['source'])
