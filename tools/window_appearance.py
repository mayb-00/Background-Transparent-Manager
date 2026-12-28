"""Bounded Windows research probe. Reports observations, never titles, actions or ad verdicts."""
import ctypes as c
from collections import deque
import hashlib
import json
import os
from pathlib import Path
import re
import sys
import time


def check(ok):
    if not ok:
        raise ValueError()


class Budget:
    def __init__(self, count=64, size=512 * 1024 * 1024):
        self.count = count
        self.remaining = size

    def reserve(self, size):
        check(self.count > 0 and 0 < size <= self.remaining)
        self.count -= 1
        self.remaining -= size


def digest(path, budget):
    check(path.is_absolute() and path.suffix.lower() == '.exe' and len(path.drive) == 2)
    check(c.windll.kernel32.GetDriveTypeW(path.anchor) == 3)
    check(all(not (part.lstat().st_file_attributes & 1024) for part in (path, *path.parents)))
    with path.open('rb') as stream:
        size = os.fstat(stream.fileno()).st_size
        budget.reserve(size)
        stamp = hashlib.sha256()
        remaining = size
        while remaining:
            data = stream.read(min(262144, remaining))
            check(data)
            stamp.update(data)
            remaining -= len(data)
        check(os.fstat(stream.fileno()).st_size == size)
        return stamp.hexdigest()


def verify(records, fingerprint=None):
    budget = Budget(16)
    check(type(records) is list and 1 <= len(records) <= 16)
    result = {}
    for row in records:
        check(type(row) is dict and set(row) == {'path', 'sha256'})
        path = Path(row['path'])
        check('..' not in path.parts and path not in result and re.fullmatch('[0-9a-f]{64}', row['sha256']))
        check((fingerprint(path) if fingerprint else digest(path, budget)) == row['sha256'])
        result[path] = (len(result), row['sha256'])
    return result


def unique(pairs):
    check(len(pairs) == len(dict(pairs)))
    return dict(pairs)


def alias_name(raw, prefix):
    check(type(prefix) is str and re.fullmatch('[a-z]{1,12}', prefix))
    check(type(raw) is bytes and len(raw) <= 42)
    name = raw.decode('utf-16-le')
    check(re.fullmatch(prefix + r'[0-9]{4,5}\.exe', name))
    return name


def _ordinary(path):
    check(all(not part.is_symlink() and not (getattr(part.lstat(), 'st_file_attributes', 0) & 1024)
              for part in (path, *path.parents)))
    stat = path.stat()
    check(path.is_file() and stat.st_nlink == 1 and stat.st_ino != 0)
    return stat.st_dev, stat.st_ino, stat.st_size, stat.st_mtime_ns


def with_alias(images, spec):
    # Supplied by the lead. A marker may choose only a sibling whose content is already pinned.
    check(type(spec) is dict and set(spec) == {'template', 'marker', 'prefix'})
    index, marker, prefix = spec['template'], spec['marker'], spec['prefix']
    check(type(index) is int and 0 <= index < len(images) <= 16)
    check(type(marker) is str and re.fullmatch(r'[a-z][a-z0-9_-]{0,31}\.data', marker))
    base = list(images)[index]
    check(images[base][0] == index and base.is_absolute() and '..' not in base.parts)
    stamp = base.with_name(marker)
    original = _ordinary(base), _ordinary(stamp)

    def read_name():
        with stamp.open('rb') as stream:
            return alias_name(stream.read(43), prefix)

    name = read_name()
    candidate = base.with_name(name)
    check(candidate != base)
    identity = _ordinary(candidate)
    check(identity[:2] != original[0][:2])
    expected = images[base][1]
    budget = Budget(2)
    check(digest(base, budget) == expected and digest(candidate, budget) == expected)
    check(read_name() == name and (original[0], original[1], identity) ==
          (_ordinary(base), _ordinary(stamp), _ordinary(candidate)))
    result = images.copy()
    if candidate in result:
        check(result[candidate][1] == expected)
    else:
        check(len(result) < 16)
        result[candidate] = (len(result), expected)
    return result, result[candidate][0]


def watch(images, seconds):
    from ctypes import wintypes as w
    import psutil
    import win32con
    import win32event
    import win32gui as gui
    import win32process as proc
    check(not c.windll.shell32.IsUserAnAdmin() and 1 <= seconds <= 900)
    user = c.windll.user32
    kernel = c.windll.kernel32
    callback = c.WINFUNCTYPE(None, w.HANDLE, w.DWORD, w.HWND, w.LONG, w.LONG, w.DWORD, w.DWORD)
    user.SetWinEventHook.argtypes = [w.DWORD, w.DWORD, w.HMODULE, callback, w.DWORD, w.DWORD, w.DWORD]
    user.SetWinEventHook.restype = w.HANDLE
    user.UnhookWinEvent.argtypes = [w.HANDLE]
    kernel.GetTickCount64.restype = c.c_ulonglong
    events = deque()
    budget = Budget()
    gap = False
    me = psutil.Process()
    names = {p.name.lower() for p in images}

    def session(pid):
        number = w.DWORD()
        check(kernel.ProcessIdToSessionId(pid, c.byref(number)))
        return number.value

    my_session = session(me.pid)
    account = me.username()

    @callback
    def receive(_, event, hwnd, obj, child, thread, stamp):
        nonlocal gap
        if hwnd and obj == child == 0:
            if len(events) < 256:
                events.append((hwnd, thread, stamp))
            else:
                gap = True

    def inspect(hwnd, thread, stamp):
        if not gui.IsWindowVisible(hwnd) or gui.GetWindowLong(hwnd, -16) & 0x40000000:
            return None
        owner = proc.GetWindowThreadProcessId(hwnd)
        if owner[0] != thread:
            return None
        p = psutil.Process(owner[1])
        if p.name().lower() not in names:
            return None
        path = Path(p.exe())
        if path not in images:
            return None
        index, expected = images[path]
        check(session(p.pid) == my_session and p.username() == account and digest(path, budget) == expected)
        elapsed = (kernel.GetTickCount64() - stamp) & 0xffffffff
        check(elapsed <= 2000 and p.is_running() and psutil.Process(p.pid).create_time() == p.create_time())
        check(p.create_time() <= time.time() - elapsed / 1000 + .020)
        check(proc.GetWindowThreadProcessId(hwnd) == owner and gui.IsWindowVisible(hwnd))
        check(not gui.GetWindowLong(hwnd, -16) & 0x40000000)
        return index

    begin = time.monotonic()
    end = begin + seconds
    hook = user.SetWinEventHook(0x8002, 0x8002, None, receive, 0, 0, 2)  # out-of-context, skip own process
    check(hook)
    rows = []
    try:
        print(json.dumps(dict(state='armed', action_authorized=False)), flush=True)
        while time.monotonic() < end and len(rows) < 64:
            ready = win32event.MsgWaitForMultipleObjects((), False, 100, win32con.QS_ALLINPUT)
            if ready != win32event.WAIT_TIMEOUT and gui.PumpWaitingMessages():
                gap = True
                break
            while events and time.monotonic() < end and len(rows) < 64:
                try:
                    index = inspect(*events.popleft())
                except (OSError, gui.error, psutil.Error, ValueError):
                    gap = True
                    continue
                if index is not None:
                    rows.append(dict(index=index, observed_ms=int((time.monotonic() - begin) * 1000)))
    finally:
        check(user.UnhookWinEvent(hook))
    return dict(state='limited' if len(rows) == 64 else 'ended', gap=gap or bool(events), shows=rows,
                identity_verified=False, mode='current-path-hint',
                elapsed_ms=int((time.monotonic() - begin) * 1000), action_authorized=False, content_verified=False)


if __name__ == '__main__':
    try:
        check(len(sys.argv) == 2 and sys.platform == 'win32' and sys.stdin.isatty() is False)
        raw = sys.stdin.buffer.read(16385)
        check(len(raw) <= 16384)
        request = json.loads(raw.decode('utf8'), object_pairs_hook=unique)
        if type(request) is dict:
            check(set(request) == {'images', 'alias'} and not c.windll.shell32.IsUserAnAdmin())
            images, index = with_alias(verify(request['images']), request['alias'])
            if sys.argv[1] == '--alias-check':
                print(json.dumps(dict(state='same-content', index=index, paths=len(images),
                                      identity_verified=False, content_verified=False, action_authorized=False)))
                sys.exit(0)
        else:
            images = verify(request)
        print(json.dumps(watch(images, int(sys.argv[1]))))
    except Exception:
        print(json.dumps(dict(state='unavailable', action_authorized=False)))
        sys.exit(2)
