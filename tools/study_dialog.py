"""Read text from an extracted Windows RT_DIALOG resource, without loading it."""

from struct import Struct

_MAX_BYTES = 16 * 1024 * 1024
_MAX_ITEMS = 4096
_MAX_UNITS = 32767  # UTF-16 code units per string, excluding the terminator
_DS_SETFONT = 0x40
_WORD = Struct('<H')
_DIALOG = Struct('<IIHhhhh')
_DIALOG_EX = Struct('<HHIIIHhhhh')
_ITEM = Struct('<IIhhhhH')
_ITEM_EX = Struct('<IIIhhhhI')


class _Reader:
    def __init__(self, raw: bytes):
        self.raw = raw
        self.pos = 0

    def skip(self, size: int) -> None:
        if self.pos + size > len(self.raw):
            raise ValueError('truncated dialog template')
        self.pos += size

    def word(self) -> int:
        start = self.pos
        self.skip(2)
        return _WORD.unpack_from(self.raw, start)[0]

    def string(self, *, ordinal: bool = False) -> str:
        start = self.pos
        first = self.word()
        if ordinal and first == 0xffff:
            self.skip(2)
            return ''
        if not first:
            return ''
        while self.word():
            if self.pos - start > 2 * _MAX_UNITS:
                raise ValueError('dialog string too long')
        return self.raw[start:self.pos - 2].decode('utf-16-le')


def decode(raw: bytes) -> tuple[str, list[str]]:
    """Return the caption and nonempty textual control titles in template order.

    Raise ValueError on truncation, malformed fields or exceeded resource limits.
    No trailing alignment is required after the last control.
    """
    if len(raw) > _MAX_BYTES:
        raise ValueError('dialog template too large')
    r = _Reader(raw)
    extended = raw[2:4] == b'\xff\xff'
    if extended:
        r.skip(_DIALOG_EX.size)
        version, _, _, _, style, count, *_ = _DIALOG_EX.unpack_from(raw)
        if version != 1:
            raise ValueError('unsupported dialog template version')
        item_size = _ITEM_EX.size
    else:
        r.skip(_DIALOG.size)
        style, _, count, *_ = _DIALOG.unpack_from(raw)
        item_size = _ITEM.size
    if count > _MAX_ITEMS:
        raise ValueError('too many dialog controls')

    r.string(ordinal=True)  # menu
    r.string(ordinal=True)  # window class
    caption = r.string()
    if style & _DS_SETFONT:
        r.skip(6 if extended else 2)  # point size; EX adds weight, italic, charset
        r.string()  # typeface

    titles = []
    for _ in range(count):
        r.skip((-r.pos) % 4)  # each item starts on a DWORD boundary
        r.skip(item_size)
        r.string(ordinal=True)  # control class
        title = r.string(ordinal=True)
        if title:
            titles.append(title)
        size = r.word()
        if size:
            # Standard creation data includes the size WORD; EX counts payload only.
            if not extended:
                if size < 2:
                    raise ValueError('invalid creation data size')
                size -= 2
            r.skip(size)
    return caption, titles
