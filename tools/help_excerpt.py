"""Extract whole matching blocks from host-approved local public HTML."""

import re
from html.parser import HTMLParser

_BLOCK = set('h1 h2 h3 h4 p li td'.split())
_SKIP = set('nav sidebar aside header footer script style template noscript head title iframe svg'.split())
_VOID = set('area base br col embed hr img input link meta param source track wbr'.split())
_CHROME = re.compile(r'(?<![a-z0-9])(?:nav(?:igation|bar)?|sidebar|side-bar|header|footer|'
                     r'banner|complementary|contentinfo|hidden|sr-only|visually-hidden|d-none)(?![a-z0-9])', re.I)
_INVISIBLE = re.compile(r'(?:^|;)\s*(?:display\s*:\s*none|visibility\s*:\s*(?:hidden|collapse)|'
                        r'content-visibility\s*:\s*hidden)\b', re.I)
_UNSAFE = re.compile(r'[<\x00]|(?<!-)>|//|\b(?:https?|ftp|file|mailto|javascript|data|tel):(?=\S)|'
                     r'(?:^|[\s(])(?:/|\.\.?/)\S|\bwww\.|'
                     r'\b(?:[\w-]+\.)+[a-z]{2,}\b|\b(?:\d{1,3}\.){3}\d{1,3}\b', re.I)


def _hidden(tag, attrs):
    for name, value in attrs:
        value = value or ''
        if name == 'hidden' or (name == 'aria-hidden' and value.strip().lower() == 'true'):
            return True
        if name in ('id', 'class', 'role') and _CHROME.search(value):
            return True
        if name == 'style' and ('/*' in value or _INVISIBLE.search(value)):
            return True
    return tag in _SKIP


class _Block:
    def __init__(self):
        self.parts = []
        self.has_nested = False
        self.rejected = False

    def append(self, data):
        # A trailing child leaves a contiguous prefix; later text invalidates it.
        if not self.has_nested:
            self.parts.append(data)
        elif data.strip():
            self.rejected = True


class _Blocks(HTMLParser):
    def __init__(self):
        super().__init__()
        self.stack = [('', False, None)]
        self.blocks = []

    def handle_starttag(self, tag, attrs):
        # Respect omitted list, cell and paragraph end tags within their scope.
        if tag in _BLOCK or tag in ('div', 'ul', 'ol', 'table', 'section'):
            for i in range(len(self.stack) - 1, 0, -1):
                parent, hidden, _ = self.stack[i]
                if hidden or parent in ('ul', 'ol', 'table', 'tr'):
                    break
                if parent == 'p' or parent == tag in ('li', 'td'):
                    del self.stack[i:]
        _, hidden, block = self.stack[-1]
        hidden = hidden or _hidden(tag, attrs)
        if not hidden:
            if tag in _BLOCK:
                if block is not None:
                    block.has_nested = True
                block = _Block()
                self.blocks.append(block)
            elif block is not None and tag in {'br', 'div', 'ul', 'ol', 'table'}:
                block.append(' ')
        if tag not in _VOID:
            if len(self.stack) > 256:
                raise ValueError('excessive nesting')
            self.stack.append((tag, hidden, block))

    def handle_endtag(self, tag):
        for i in range(len(self.stack) - 1, 0, -1):
            if self.stack[i][0] == tag:
                del self.stack[i:]
                return

    def handle_data(self, data):
        _, hidden, block = self.stack[-1]
        if not hidden and block is not None:
            block.append(data)


def excerpts(raw: bytes, terms: list[str]) -> list[str]:
    """Match any nonempty normalized substring case-insensitively, in source order.

    Skip blocks over 512 characters. Reject the entire result on input errors
    or more than 20 unique matches / 4096 total characters. Never truncate.
    """
    if len(raw) > 2 * 1024 * 1024:
        return []
    needles = {' '.join(term.split()).casefold() for term in terms}
    needles.discard('')
    if not needles:
        return []
    parser = _Blocks()
    try:
        parser.feed(raw.decode('utf-8'))
        parser.close()
    except (ValueError, AssertionError):
        return []
    result = []
    total = 0
    for block in parser.blocks:
        if block.rejected:
            continue
        text = ' '.join(''.join(block.parts).split())
        if not text or len(text) > 512 or text in result or _UNSAFE.search(text):
            continue
        folded = text.casefold()
        if any(term in folded for term in needles):
            total += len(text)
            if len(result) >= 20 or total > 4096:
                return []
            result.append(text)
    return result
