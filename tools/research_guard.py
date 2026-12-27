"""Paired, short-lived Windows observations. No raw names in reports; no startup or event log access."""
import argparse
import hashlib
import hmac
import json
import os
from pathlib import Path
import secrets
import subprocess
import time


CATEGORIES = ('apps', 'services', 'tasks', 'images', 'processes')
QUERY = r'''$ErrorActionPreference='Stop'
[Console]::OutputEncoding=[Text.Encoding]::UTF8
$mac=[Security.Cryptography.HMACSHA256]::new([Convert]::FromBase64String([Console]::ReadLine()))
function Tag($text) { [BitConverter]::ToString($mac.ComputeHash([Text.Encoding]::UTF8.GetBytes($text))) }
$raw = @(& {
switch ($env:BTM_CATEGORY) {
'apps' {
 foreach ($base in 'HKLM:\SOFTWARE','HKCU:\SOFTWARE','HKLM:\SOFTWARE\WOW6432Node') {
  $path="$base\Microsoft\Windows\CurrentVersion\Uninstall"
  if(Test-Path -LiteralPath $path){Get-ChildItem -LiteralPath $path | ForEach-Object {
    [pscustomobject]@{id=$_.Name;state=[string]$_.GetValue('DisplayVersion')}
  }}
 }
}
'services' {Get-CimInstance Win32_Service -Property Name,PathName,ServiceType -OperationTimeoutSec 10 | ForEach-Object {
 [pscustomobject]@{id=$_.Name;state=@($_.PathName,$_.ServiceType)} }}
 'tasks' {Get-CimInstance -Namespace root/Microsoft/Windows/TaskScheduler -ClassName MSFT_ScheduledTask -Property TaskPath,TaskName,Date -OperationTimeoutSec 10 | ForEach-Object {
 [pscustomobject]@{id=$_.TaskPath+$_.TaskName;state=$_.Date} }}
 'processes' {Get-CimInstance Win32_Process -Property ProcessId,CreationDate,ParentProcessId,Name -OperationTimeoutSec 10 | Where-Object {$_.ProcessId -ne $PID} | ForEach-Object {
 [pscustomobject]@{id=([string]$_.ProcessId+':'+$_.CreationDate.Ticks);state=@($_.Name,$_.ParentProcessId)} }}
}
} | Select-Object -First 8193)
try {
 if ($raw.Count -gt 8192) { throw 'limit' }
 foreach ($row in $raw) {
  if(!$row.id) { throw 'missing' }
  $h = Tag ([string]$row.id)
  [pscustomobject]@{id=$h;state=Tag ($h+(ConvertTo-Json -InputObject $row.state -Compress))}
 }
} finally { $mac.Dispose() }'''


def dedicated(root, protected):
    root = Path(root)
    wide = {'users', 'documents and settings', 'downloads', 'temp', 'windows', 'programdata',
            'public', 'desktop', 'documents', 'pictures', 'videos', 'music', 'recovery', '$recycle.bin'}
    return (root.is_absolute() and root.parent != root and not root.drive.startswith('\\') and
            not any(part.casefold() in wide or part == '..' for part in root.parts[1:]) and
            root.name.casefold() not in {'program files', 'program files (x86)', 'programs', 'apps', 'applications'} and
            not any(p == root or p in root.parents or root in p.parents for p in protected))


def images(root, budget=1024**3):
    # Explicit dedicated installed application root, not a drive, profile or download folder.
    root = Path(root)
    if not root.is_absolute() or root.drive.startswith('\\') or root.parent == root or '..' in root.parts:
        raise ValueError('scope')
    for path in (root, *root.parents):
        if path.is_symlink() or path.is_junction() or not path.is_dir():
            raise ValueError('redirect')
    queue, count = [root], 0
    while queue:
        directory = queue.pop()
        if directory.resolve(strict=True) != directory or len(directory.relative_to(root).parts) > 12:
            raise ValueError('partial')
        for item in directory.iterdir():
            count += 1
            if count > 16384 or item.is_symlink() or item.is_junction():
                raise ValueError('partial')
            if item.is_dir():
                queue.append(item)
            elif item.suffix.lower() in ('.exe', '.dll'):
                st = item.stat()
                budget -= st.st_size
                if budget < 0 or st.st_nlink != 1:
                    raise ValueError('budget or hard link')
                digest = hashlib.sha256()
                with item.open('rb') as stream:
                    left = st.st_size
                    while left:
                        chunk = stream.read(min(left, 1024**2))
                        if not chunk:
                            raise ValueError('truncated')
                        digest.update(chunk)
                        left -= len(chunk)
                    if stream.read(1):
                        raise ValueError('grew')
                end = item.stat()
                if (end.st_ino, end.st_mtime_ns, end.st_size) != (st.st_ino, st.st_mtime_ns, st.st_size):
                    raise ValueError('unstable')
                yield dict(id=str(item.relative_to(root)), state=[st.st_size, st.st_mtime_ns, digest.hexdigest()])


def query(category, root, key):
    import base64
    if category == 'images':
        return images(root)
    shell = Path(os.environ['SystemRoot']) / 'System32/WindowsPowerShell/v1.0/powershell.exe'
    command = '$items = & {' + QUERY + '}; ConvertTo-Json -Compress -InputObject @($items)'
    result = subprocess.run([shell, '-NoProfile', '-NonInteractive', '-Command', command], timeout=24,
                            input=base64.b64encode(key) + b'\n', capture_output=True, check=True,
                            creationflags=subprocess.CREATE_NO_WINDOW,
                            env=dict(os.environ, BTM_CATEGORY=category))
    if result.stderr or len(result.stdout) > 4_194_304:
        raise ValueError('partial')
    return json.loads(result.stdout.decode('utf-8-sig'))


def snapshot(root, key, collect=None):
    if collect is None:
        def collect(category, root):
            return query(category, root, key)
    def tag(data):
        return hmac.digest(key, json.dumps(data, sort_keys=True).encode(), hashlib.sha256).hex()
    sets = {}
    for category in CATEGORIES:
        try:
            items = {}
            for row in collect(category, root):
                if not isinstance(row['id'], str) or not row['id'] or len(items) >= 8192:
                    raise ValueError('identity')
                token = tag([category, row['id'].casefold()])
                if token in items:
                    raise ValueError('duplicate')
                items[token] = tag([token, row['state']])
            sets[category] = items
        except (OSError, subprocess.SubprocessError, TypeError, ValueError, KeyError):
            sets[category] = None
    return dict(scope=tag(['scope', str(root)]), sets=sets)


def difference(before, after):
    if before['scope'] != after['scope']:
        raise ValueError('unrelated')
    rows = {}
    for name in CATEGORIES:
        a, b = before['sets'][name], after['sets'][name]
        if a is None or b is None:
            rows[name] = None
            continue
        rows[name] = dict(before=len(a), after=len(b), added=len(b.keys() - a.keys()),
                          removed=len(a.keys() - b.keys()), changed=sum(a[k] != b[k] for k in a.keys() & b.keys()))
    return dict(complete=all(v is not None for v in rows.values()), categories=rows, action_authorized=False)


def main():
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument('--dedicated', action='store_true', required=True, help='Confirm an exclusive application folder')
    cli.add_argument('--entry', required=True, type=Path, help='Reviewed launcher in a dedicated application directory')
    cli.add_argument('--sha256', required=True, help='Independently reviewed file digest')
    cli.add_argument('--gap', type=int, choices=range(1, 301), metavar='1..300', default=5)
    args = cli.parse_args()
    if os.name != 'nt':
        return 2
    import ctypes
    entry = args.entry
    root = entry.parent
    protected = {Path.home().parent, Path(os.environ['SystemRoot']), Path(os.environ['ProgramData'])}
    if (ctypes.windll.shell32.IsUserAnAdmin() or not root.is_absolute() or root.drive.startswith('\\') or
            ctypes.windll.kernel32.GetDriveTypeW(root.anchor) != 3 or not root.is_dir() or
            entry.suffix.lower() != '.exe' or not entry.is_file() or root.parent == root or
            not dedicated(root, protected) or entry.stat().st_size > 1024**3 or entry.stat().st_nlink != 1 or
            any(p.is_junction() or p.is_symlink() for p in (entry, *entry.parents)) or
            entry.resolve() != entry):
        return 2
    def valid():
        with entry.open('rb') as stream:
            return hashlib.file_digest(stream, 'sha256').hexdigest() == args.sha256.lower()
    if not valid():
        return 2
    key = secrets.token_bytes(32)
    first = snapshot(root, key)
    time.sleep(args.gap)
    if not valid():
        return 2
    report = difference(first, snapshot(root, key))
    if not valid():
        return 2
    print(json.dumps(report))
    return 0 if report['complete'] else 1


if __name__ == '__main__':
    raise SystemExit(main())
