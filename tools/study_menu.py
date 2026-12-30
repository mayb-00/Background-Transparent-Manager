"""Read an extracted standard or extended Win32 RT_MENU without loading it."""

_MAX_BYTES = 16 * 1024 * 1024
_MAX_ITEMS = 4096
_MAX_DEPTH = 32  # nested popups
_MAX_UNITS = 32767  # UTF-16 units per label
_MAX_OUTPUT = 8 * 1024 * 1024  # characters, including repeated prefixes
_POPUP = 0x10
_END = 0x80
_SEPARATOR = 0x800


def decode(raw: bytes) -> list[str]:
    """Return nonempty command paths in menu order, joining raw labels with '>'.

    Skip separators and empty labels. Raise ValueError for MENUEX, truncation,
    malformed UTF-16 or exceeded limits.
    """
    if len(raw) > _MAX_BYTES:
        raise ValueError('menu template too large')
    pos = 0

    def word() -> int:
        nonlocal pos
        if pos + 2 > len(raw):
            raise ValueError('truncated menu template')
        pos += 2
        return raw[pos - 2] | (raw[pos - 1] << 8)

    version = word()
    offset = word()
    if version not in (0, 1) or (version == 1 and (offset < 4 or offset % 4)) or offset % 2:
        raise ValueError('unaligned menu header offset')
    pos += offset
    paths = []
    remaining = _MAX_OUTPUT
    count = 0

    def level(prefix: str, depth: int) -> None:
        nonlocal count, remaining, pos
        if depth > _MAX_DEPTH:
            raise ValueError('menu nesting too deep')
        while True:
            count += 1
            if count > _MAX_ITEMS:
                raise ValueError('too many menu items')
            if version:
                pos = (pos + 3) & ~3
                kind = word()
                pos += 10  # high type word, state and id
                info = word()
                flags = (kind & _SEPARATOR) | (info & _END) | (_POPUP if info & 1 else 0)
            else:
                flags = word()
                if not flags & _POPUP:
                    word()  # command ID
            start = pos
            while word():
                if pos - start > 2 * _MAX_UNITS:
                    raise ValueError('menu label too long')
            label = raw[start:pos - 2].decode('utf-16-le')
            if flags & _POPUP:
                if version:
                    pos = ((pos + 3) & ~3) + 4  # popup help ID
                level(prefix + label + '>' if label else prefix, depth + 1)
            elif label and not flags & _SEPARATOR:
                remaining -= len(prefix) + len(label)
                if remaining < 0:
                    raise ValueError('menu output too large')
                paths.append(prefix + label)
            # END on a popup closes this level only after its children.
            if flags & _END:
                return

    level('', 0)
    return paths
