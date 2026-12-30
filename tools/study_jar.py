"""Read selected resources from single-disk ZIPs and front-indexed Gecko JARs."""

import io
import struct
import zipfile
import zlib


_MIB = 1 << 20
_ENTRY = _MIB // 2
_END = struct.Struct('<4s4H2IH')
_LOCAL = struct.Struct('<4s5H3I2H')


def _check(ok):
    if not ok:
        raise ValueError('invalid or unsupported archive')


def _index(raw):
    tail = raw.rfind(b'PK\x05\x06', max(0, len(raw) - 65557))
    _check(tail >= 0)
    _, disk, start, n, count, size, offset, comment = _END.unpack_from(raw, tail)
    _check(disk == start == 0 and n == count <= 10000)
    _check(tail + _END.size + comment == len(raw))
    end = offset + size
    _check(end <= tail)
    first, limit, preload = 0, offset, 0
    if end != tail:
        _check(offset == 4 and end + _END.size + comment <= tail)
        first, limit = end + _END.size + comment, tail
        _check(raw[end:first] == raw[tail:])
        preload, = struct.unpack_from('<I', raw)

    # Bound actual directory records before zipfile allocates ZipInfo objects.
    pos = offset
    for _ in range(count):
        _check(raw[pos:pos + 4] == b'PK\x01\x02')
        name, extra, note, volume = struct.unpack_from('<4H', raw, pos + 28)
        _check(volume == 0)
        pos += 46 + name + extra + note
    _check(pos == end)
    # No ZIP64 locator; use the first EOCD so zipfile sees the real offsets.
    _check(end < 20 or raw[end - 20:end - 16] != b'PK\x06\x07')
    with zipfile.ZipFile(io.BytesIO(raw[:end + _END.size + comment])) as archive:
        entries = sorted(archive.infolist(), key=lambda item: item.header_offset)
        _check(len(entries) == count and archive.start_dir == offset)
    _check((entries[0].header_offset if entries else limit) == first)
    _check(preload in (0, limit) or any(i.header_offset == preload for i in entries))
    return entries, limit


def _member(raw, info, stop):
    pos = info.header_offset
    sig, _, flags, method, _, _, crc, packed, size, n, extra = _LOCAL.unpack_from(raw, pos)
    _check(sig == b'PK\x03\x04' and flags == info.flag_bits and not flags & ~0x80e)
    _check(method == info.compress_type and method in (0, 8))
    _check(method or info.compress_size == info.file_size)
    pos += _LOCAL.size
    encoding = 'utf-8' if flags & 0x800 else 'cp437'
    _check(raw[pos:pos + n].decode(encoding) == info.orig_filename == info.filename)
    pos += n + extra
    end = pos + info.compress_size
    _check(end <= stop)
    expected = info.CRC, info.compress_size, info.file_size
    if flags & 8:
        _check((crc, packed, size) in ((0, 0, 0), expected))
        descriptor = struct.pack('<3I', *expected)
        _check(stop - end in (12, 16) and raw[end:stop] in (descriptor, b'PK\x07\x08' + descriptor))
    else:
        _check(end == stop and (crc, packed, size) == expected)
    return memoryview(raw)[pos:end]


def _decode(info, data):
    # ZipExtFile can silently stop at the declared size before DEFLATE EOF.
    if info.compress_type == 8:
        stream = zlib.decompressobj(-15)
        data = stream.decompress(data, info.file_size + 1)
        _check(stream.eof and not stream.unused_data and not stream.unconsumed_tail)
    _check(len(data) == info.file_size and zlib.crc32(data) == info.CRC)
    return bytes(data)


def resources(raw: bytes) -> dict[str, bytes]:
    """Validate container structure; inflate and CRC-check only matching files."""
    _check(isinstance(raw, bytes) and len(raw) <= 96 * _MIB)
    result, seen, total = {}, set(), 0
    try:
        entries, limit = _index(raw)
        for index, info in enumerate(entries):
            path = info.filename
            key = path.casefold()
            parts = path.removesuffix('/').split('/')
            _check('\\' not in path and ':' not in path and '\x00' not in path)
            _check(all(part not in ('', '.', '..') for part in parts))
            _check(path not in seen)
            seen.add(path)
            stop = entries[index + 1].header_offset if index + 1 < len(entries) else limit
            data = _member(raw, info, stop)
            shared = key.endswith('/shared.ftl') and any(x in key.split('/') for x in ('en-us', 'zh-cn', 'en-gb', 'en'))
            if not ('settings' in key or 'preferences' in key or shared):
                continue
            if not key.endswith(('.ftl', '.mjs', '.js', '.xhtml')):
                continue
            total += info.file_size
            _check(info.file_size <= _ENTRY and total <= 12 * _MIB and len(result) < 500)
            result[path] = _decode(info, data)
    except (struct.error, zipfile.BadZipFile, NotImplementedError, zlib.error, EOFError) as exc:
        raise ValueError('invalid or unsupported archive') from exc
    return result
