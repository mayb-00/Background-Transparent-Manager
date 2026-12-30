"""Read static layout candidates from an approved skin ZIP, without extraction."""
from collections import Counter
import io
import re
import stat
import struct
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


_LOCAL_HEADER = struct.Struct('<4s2xHH4xIIIHH')


def _zip64_sizes(extra):
    # The local ZIP64 extra field must contain both sizes, in this order.
    while len(extra) >= 4:
        tag, length = struct.unpack_from('<HH', extra)
        if length + 4 > len(extra):
            break
        if tag == 1 and length >= 16:
            return struct.unpack_from('<QQ', extra, 4)
        extra = extra[4 + length:]
    raise ValueError('missing ZIP64 layout sizes')


def _payload(raw, entry):
    offset = entry.header_offset
    if offset < 0 or offset + _LOCAL_HEADER.size > len(raw):
        raise ValueError('missing layout header')
    signature, flags, method, crc, packed, size, name_len, extra_len = (
        _LOCAL_HEADER.unpack_from(raw, offset))
    if flags & _ENCRYPTED:
        raise ValueError('encrypted layout')
    if (signature != b'PK\x03\x04' or method != entry.compress_type or
            flags != entry.flag_bits):
        raise ValueError('inconsistent layout header')
    extra = offset + _LOCAL_HEADER.size + name_len
    start = extra + extra_len
    end = start + entry.compress_size
    if end > len(raw):
        raise ValueError('truncated layout')
    if size == packed == 0xffffffff:
        size, packed = _zip64_sizes(memoryview(raw)[extra:start])
    # Streaming writers may leave zeroes for fields deferred to a descriptor.
    for local, central in ((crc, entry.CRC), (size, entry.file_size),
                           (packed, entry.compress_size)):
        if local != central and not (flags & 0x08 and local == 0):
            raise ValueError('inconsistent layout metadata')
    if method == zipfile.ZIP_STORED and entry.compress_size != entry.file_size:
        raise ValueError('invalid stored layout size')
    return memoryview(raw)[start:end]


def _check_deflate(payload, size):
    # ZipExtFile clips output to file_size. Independently require exactly one
    # complete raw stream, with at most one extra byte of output for detection.
    stream = zlib.decompressobj(-zlib.MAX_WBITS)
    remaining = size
    for start in range(0, len(payload), 65536):
        chunk = payload[start:start + 65536]
        remaining -= len(stream.decompress(chunk, remaining + 1))
        if remaining < 0 or stream.unconsumed_tail or stream.unused_data:
            raise ValueError('invalid deflate layout length')
    if not stream.eof or remaining:
        raise ValueError('incomplete deflate layout')


def layouts(raw: bytes) -> list[tuple[str, bytes]]:
    """Return original member names and opaque bytes in ZIP order, or raise ValueError."""
    if len(raw) > 64 * _MIB:
        raise ValueError('skin package too large')
    result = []
    try:
        with zipfile.ZipFile(io.BytesIO(raw)) as archive:
            # Preflight every selected local header before opening any member.
            selected = [(entry, _payload(raw, entry)) for entry in _candidates(archive)]
            for entry, payload in selected:
                with archive.open(entry) as member:
                    if entry.compress_type == zipfile.ZIP_DEFLATED:
                        _check_deflate(payload, entry.file_size)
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
