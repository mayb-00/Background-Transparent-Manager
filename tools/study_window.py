"""Optional foreground evidence. The caller must explicitly authorize this exact
executable and supply only reviewed, public, fixed labels. No implicit discovery.
A STOP marker in the working directory cancels the entire observation.
"""
from collections import Counter
import os
from pathlib import Path
import re


STOP = Path('STOP')


def _label(text):
    # Localized suffixes, inline accelerators and escaped literal ampersands.
    text = re.sub(r'\s*\(&[A-Za-z0-9]\)$', '', text.strip())
    return re.sub(r'&&|&(?=\S)', lambda m: '&' if m[0] == '&&' else '', text).strip()


def _focus(thread, root):
    import ctypes as c
    from ctypes import wintypes as w

    class GuiThreadInfo(c.Structure):
        _fields_ = [('size', w.DWORD), ('flags', w.DWORD), ('active', w.HWND),
                    ('focus', w.HWND), ('other', w.HWND * 4), ('caret', w.RECT)]

    info = GuiThreadInfo()
    info.size = c.sizeof(info)
    if not c.windll.user32.GetGUIThreadInfo(w.DWORD(thread), c.byref(info)) or info.active != root:
        return None
    return info.focus


def observe(entry: Path, labels: list[str]) -> list[int]:
    """Return zero-based unique matches in input order, or nothing on uncertainty."""
    try:
        if (not entry.is_absolute() or entry.drive.startswith('\\') or entry.suffix.lower() != '.exe'
                or not labels or any(type(s) is not str or '\0' in s for s in labels)):
            return []
        keys = [_label(s) for s in labels]
        if not all(keys):
            return []
        requested = Counter(keys)
        counts = dict.fromkeys(keys, 0)

        import psutil
        import win32api as api
        import win32gui as gui
        import win32process as process
        import win32security as security
        import win32ts

        def idle():
            try:
                STOP.lstat()
            except FileNotFoundError:
                last = api.GetLastInputInfo()
                elapsed = (api.GetTickCount() - last) & 0xffffffff
                if 6000 < elapsed < 0x80000000:
                    return last
            raise ValueError

        def ordinary_user(pid):
            handle = api.OpenProcess(0x1000, False, pid)  # PROCESS_QUERY_LIMITED_INFORMATION
            try:
                token = security.OpenProcessToken(handle, 8)  # TOKEN_QUERY
                try:
                    if security.GetTokenInformation(token, 20) != 0:  # TokenElevation
                        raise ValueError
                    sid, _ = security.GetTokenInformation(token, security.TokenUser)
                    return security.ConvertSidToStringSid(sid)
                finally:
                    token.Close()
            finally:
                handle.Close()

        last = idle()
        root = gui.GetForegroundWindow()
        if not root:
            return []
        thread, pid = process.GetWindowThreadProcessId(root)
        me = os.getpid()
        if not thread or not pid or pid == me:
            return []
        session = win32ts.ProcessIdToSessionId(me)
        if not session or win32ts.ProcessIdToSessionId(pid) != session:
            return []
        birth = psutil.Process(pid).create_time()
        if not birth or ordinary_user(me) != ordinary_user(pid):
            return []
        focus = _focus(thread, root)
        if not focus or not entry.is_file() or entry.resolve(strict=True) != entry:
            return []

        def guard():
            target = psutil.Process(pid)
            if (target.create_time() != birth or Path(target.exe()) != entry
                    or not gui.IsWindowVisible(root) or gui.IsIconic(root)
                    or process.GetWindowThreadProcessId(root) != (thread, pid)
                    or _focus(thread, root) != focus
                    or (focus != root and not gui.IsChild(root, focus))
                    or process.GetWindowThreadProcessId(focus)[1] != pid
                    or gui.GetForegroundWindow() != root or idle() != last):
                raise ValueError

        # GWL_STYLE & BS_TYPEMASK: check, auto-check, radio, three-state,
        # auto-three-state, auto-radio. Never query the checked state.
        def eligible(hwnd):
            return (hwnd != root and gui.IsChild(root, hwnd) and process.GetWindowThreadProcessId(hwnd)[1] == pid
                    and gui.IsWindowVisible(hwnd) and gui.GetClassName(hwnd) == 'Button'
                    and gui.GetWindowLong(hwnd, -16) & 0xf in (2, 3, 4, 5, 6, 9))

        failed = False

        def visit(hwnd, _):
            nonlocal failed
            try:
                if (failed or idle() != last or gui.GetForegroundWindow() != root
                        or _focus(thread, root) != focus):
                    raise ValueError
                if eligible(hwnd):
                    guard()
                    if not eligible(hwnd):
                        raise ValueError
                    # Foreign process only: no WM_GETTEXT or state queries.
                    key = _label(gui.GetWindowText(hwnd))
                    if not eligible(hwnd):
                        raise ValueError
                    if key in counts:
                        counts[key] += 1
                return True
            except Exception:
                # Never let the native callback print an exception or yield partial hits.
                failed = True
                return False

        guard()
        gui.EnumChildWindows(root, visit, None)
        guard()
        if failed:
            return []
        return [i for i, key in enumerate(keys) if counts[key] == requested[key] == 1]
    except Exception:
        return []
