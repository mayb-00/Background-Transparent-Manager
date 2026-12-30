"""Read static layout candidates from an approved skin ZIP, without extraction."""
from collections import Counter
import io
import re
import stat
import zipfile
import zlib

from . import setting_discovery


_MIB = 1024 * 1024
_ENCRYPTED = 0x01 | 0x40 | 0x2000


def _candidates(archive):
    entries = archive.infolist()
    if len(entries) > 8192:
        raise ValueError('too many skin entries')

    selected, seen, total = [], set(), 0
    for entry in entries:
        path = entry.filename.replace('\\', '/').casefold()
        leaf = path.rstrip('/').rsplit('/', 1)[-1]
        if not leaf.endswith('.xml') or leaf.endswith('_wine.xml'):
            continue
        if 'setting' not in leaf and 'preference' not in leaf:
            continue

        if ('\0' in entry.orig_filename or ':' in path or
                any(part in ('', '.', '..') for part in path.split('/'))):
            raise ValueError('unsafe layout path')
        if path in seen:
            raise ValueError('duplicate layout path')
        seen.add(path)

        # Permission-only Unix modes are common. Reject explicit non-files
        # and DOS volume labels, directories and reparse points.
        kind = stat.S_IFMT(entry.external_attr >> 16)
        if kind not in (0, stat.S_IFREG) or entry.external_attr & 0x418:
            raise ValueError('not a regular layout file')
        if entry.compress_type not in (zipfile.ZIP_STORED, zipfile.ZIP_DEFLATED):
            raise ValueError('unsupported layout compression')
        if entry.flag_bits & _ENCRYPTED:
            raise ValueError('encrypted layout')
        total += entry.file_size
        if len(seen) > 32 or entry.file_size > 2 * _MIB or total > 8 * _MIB:
            raise ValueError('layout budget exceeded')
        selected.append(entry)
    return selected


def layouts(raw: bytes) -> list[tuple[str, bytes]]:
    """Return original member names and opaque bytes in ZIP order, or raise ValueError."""
    if len(raw) > 64 * _MIB:
        raise ValueError('skin package too large')
    result = []
    try:
        with zipfile.ZipFile(io.BytesIO(raw)) as archive:
            for entry in _candidates(archive):
                # ZipFile.open checks encryption using the central directory.
                # Also reject inconsistent encryption flags in the local header.
                start = entry.header_offset + 6
                if int.from_bytes(raw[start:start + 2], 'little') & _ENCRYPTED:
                    raise ValueError('encrypted layout')
                with archive.open(entry) as member:
                    data = member.read(entry.file_size + 1)
                if len(data) != entry.file_size:
                    raise ValueError('invalid layout size')
                result.append((entry.orig_filename, data))
    except (zipfile.BadZipFile, RuntimeError, EOFError, OSError, zlib.error) as exc:
        raise ValueError('invalid skin package') from exc
    return result


def control_ids(data: bytes) -> list[str]:
    """Research only: unique checkbox identifiers, not visible labels or values."""
    # Reuse the public-layout XML encoding, parser version, entity and size checks.
    nodes = setting_discovery.layout_nodes(data)
    counts = Counter(node.get('name', '').casefold() for node in nodes)
    return [node.get('name') for node in nodes
            if node.tag in ('check', 'checkbox')
            and re.fullmatch('[a-zA-Z][a-zA-Z0-9_]{1,63}', node.get('name', ''))
            and counts[node.get('name').casefold()] == 1]
