"""Read fixed FileVersion metadata from a vetted, stationary local file."""

import ctypes as ct
import sys
from pathlib import Path


_MAX_INFO_BYTES = 16 * 1024 * 1024


class _VS_FIXEDFILEINFO(ct.Structure):
    _fields_ = [
        (name, ct.c_uint32)
        for name in (
            "dwSignature", "dwStrucVersion", "dwFileVersionMS", "dwFileVersionLS",
            "dwProductVersionMS", "dwProductVersionLS", "dwFileFlagsMask",
            "dwFileFlags", "dwFileOS", "dwFileType", "dwFileSubtype",
            "dwFileDateMS", "dwFileDateLS",
        )
    ]


def file_version(path: Path) -> str:
    """Return major.minor.build.revision, or raise ValueError for unusable metadata."""
    if sys.platform != "win32":
        raise NotImplementedError("FileVersion requires Windows")

    from ctypes.wintypes import BOOL, DWORD, LPCVOID, LPCWSTR, LPVOID, UINT

    # LOAD_LIBRARY_SEARCH_SYSTEM32; never load the target as an executable.
    api = ct.WinDLL("version.dll", winmode=0x00000800)
    size_of = api.GetFileVersionInfoSizeW
    size_of.argtypes = (LPCWSTR, ct.POINTER(DWORD))
    size_of.restype = DWORD
    read_info = api.GetFileVersionInfoW
    read_info.argtypes = (LPCWSTR, DWORD, DWORD, LPVOID)
    read_info.restype = BOOL
    query = api.VerQueryValueW
    query.argtypes = (LPCVOID, LPCWSTR, ct.POINTER(LPVOID), ct.POINTER(UINT))
    query.restype = BOOL

    filename = str(path.absolute())
    if "\0" in filename:
        raise ValueError("Embedded NUL in file path")
    size = size_of(filename, None)
    fixed_size = ct.sizeof(_VS_FIXEDFILEINFO)
    if not fixed_size <= size <= _MAX_INFO_BYTES:
        raise ValueError("Missing or out-of-budget version information")
    data = ct.create_string_buffer(size)
    if not read_info(filename, 0, size, data):
        raise ValueError("Cannot read version information")

    root = LPVOID()
    length = UINT()
    if not query(data, "\\", ct.byref(root), ct.byref(length)) or not root.value:
        raise ValueError("Missing VS_FIXEDFILEINFO")
    offset = root.value - ct.addressof(data)
    if length.value < fixed_size or not 0 <= offset <= size - length.value:
        raise ValueError("Invalid VS_FIXEDFILEINFO bounds")
    info = _VS_FIXEDFILEINFO.from_buffer_copy(data, offset)
    if info.dwSignature != 0xFEEF04BD:
        raise ValueError("Invalid VS_FIXEDFILEINFO signature")
    ms, ls = info.dwFileVersionMS, info.dwFileVersionLS
    if not (ms or ls):
        raise ValueError("All-zero FileVersion")
    return f"{ms >> 16}.{ms & 0xffff}.{ls >> 16}.{ls & 0xffff}"
