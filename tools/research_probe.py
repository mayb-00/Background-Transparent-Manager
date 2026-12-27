"""Windows read-only connector. Never starts the subject, inspects titles, or changes settings."""
import argparse
import hashlib
import hmac
import json
import os
from pathlib import Path
import secrets
import subprocess
import sys
import time

if __name__ == '__main__':
    sys.path.insert(0, str(Path(__file__).resolve().parent))
import research


def identity(path):
    # Only the fixed script is parsed. The caller's path is a literal environment value.
    script = r'''$ErrorActionPreference='Stop';[Console]::OutputEncoding=[Text.Encoding]::UTF8
    $p=$env:BTM_RESEARCH_IMAGE
    $s=Get-AuthenticodeSignature -LiteralPath $p
    if([int]$s.Status -ne 0){exit 3}
    [PSCustomObject]@{issuer=$s.SignerCertificate.GetNameInfo('SimpleName',$false);
    version=(Get-Item -LiteralPath $p).VersionInfo.FileVersion;hash=(Get-FileHash -LiteralPath $p).Hash}|ConvertTo-Json -Compress'''
    shell = Path(os.environ['SystemRoot']) / 'System32/WindowsPowerShell/v1.0/powershell.exe'
    output = subprocess.run([shell, '-NoProfile', '-NonInteractive', '-Command', script], capture_output=True,
                            env=dict(os.environ, BTM_RESEARCH_IMAGE=str(path)), check=True, timeout=20,
                            creationflags=subprocess.CREATE_NO_WINDOW)
    return json.loads(output.stdout.decode('utf-8-sig'))


def system_only(pid, system_rows):
    # Independent WTS evidence for the kernel pseudo-processes without Win32 image paths.
    return (0, pid, {0: '', 4: 'System'}.get(pid, 'Secure System')) in system_rows


class Probe:
    def __init__(self, entry, expected):
        entry = Path(entry)
        research.require(os.name == 'nt' and entry.is_absolute() and not entry.drive.startswith('\\') and
                         entry.suffix.lower() == '.exe' and entry.resolve(strict=True) == entry and
                         entry.parent != entry.parent.parent and entry.is_file())
        self.entry, self.root = entry, entry.parent
        self.origin = identity(entry)
        research.require(self.origin['issuer'] and self.origin['hash'] == expected.upper())
        self.fingerprint = research.digest([str(entry), self.origin])
        self.key = secrets.token_bytes(32)
        self.start = time.monotonic_ns()

    def begin(self):
        session = research.Session(self.fingerprint)
        first = session.request()
        session.receive(first['nonce'], self.fingerprint, dict(event='identity', complete=True, visible=False, members={}))
        self.respond(session, 'baseline')
        return session

    def respond(self, session, event, *, proposal=None):
        request = session.request(proposal)
        if request['terminal']:
            return request
        try:
            receipt = self.sample(event)
            del receipt['ms']
        except Exception:
            return session.halt('probe-failed')
        return session.receive(request['nonce'], self.fingerprint, receipt)

    def rows(self):
        import psutil
        import win32gui
        import win32process
        import win32service
        import win32ts
        manager = win32service.OpenSCManager(None, None, 5)
        try:
            services = {s['ProcessId'] for s in win32service.EnumServicesStatusEx(manager) if s['ProcessId']}
        finally:
            win32service.CloseServiceHandle(manager)
        me = psutil.Process().username()
        session = win32ts.ProcessIdToSessionId(os.getpid())
        pins, visible = {}, set()
        complete = True
        system_rows = {(session_id, pid, name) for session_id, pid, name, _ in
                       win32ts.WTSEnumerateProcesses(None, 1, 0) if session_id == 0}
        psutil.process_iter.cache_clear()
        for proc in psutil.process_iter(['name', 'exe']):
            file = proc.info['exe']
            if not file:
                if not system_only(proc.pid, system_rows):
                    complete = False
                continue
            path = Path(file)
            if not path.is_relative_to(self.root):
                continue
            if len(pins) >= 128 or path.resolve(strict=True) != path:
                raise ValueError('scope')
            try:
                if proc.pid in services:
                    role = 'service'
                elif proc.username() != me or win32ts.ProcessIdToSessionId(proc.pid) != session:
                    role = 'shared'
                else:
                    role = 'main' if path == self.entry else 'helper'
                pins[proc.pid] = (path, proc.create_time(), role)
            except psutil.Error:
                complete = False

        def window(h, _):
            pid = win32process.GetWindowThreadProcessId(h)[1]
            if pid in pins and win32gui.IsWindowVisible(h):
                visible.add(pid)
        win32gui.EnumWindows(window, None)
        return pins, visible, complete

    def sample(self, event):
        first, visible, ok = self.rows()
        files = {self.entry, *(pin[0] for pin in first.values())}
        research.require(len(files) <= 24)
        for file in files:
            stamp = identity(file)
            if stamp['issuer'] != self.origin['issuer'] or file == self.entry and stamp != self.origin:
                ok = False
        second, more, again = self.rows()
        members = {}
        for pid, (path, birth, role) in first.items():
            raw = f'{pid}:{birth!r}:{path}'.encode()
            key = 'p' + hmac.new(self.key, raw, hashlib.sha256).hexdigest()[:24]
            members[key] = role
        return dict(ms=(time.monotonic_ns() - self.start) // 1000000, event=event,
                    complete=ok and again and first == second and visible == more,
                    visible=bool(visible), members=members)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('entry')
    parser.add_argument('expected_sha256')
    args = parser.parse_args()
    try:
        probe = Probe(args.entry, args.expected_sha256)
        session = probe.begin()
        print(json.dumps(dict(decision=session.status()), sort_keys=True))
        return 0
    except Exception:
        print('{"state":"unavailable","action_authorized":false}')
        return 2


if __name__ == '__main__':
    sys.exit(main())
