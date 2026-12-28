"""Read-only local startup evidence. Neither parses scripts nor invokes registered commands."""
import argparse
import hashlib
import json
import os
from pathlib import Path, PureWindowsPath
import re
import subprocess


SYSTEM = r'''$ErrorActionPreference='Stop'
[Console]::OutputEncoding=[Text.Encoding]::UTF8
$rows = @(
 Get-CimInstance Win32_Service -Property PathName,State,StartMode,DelayedAutoStart -OperationTimeoutSec 20 | ForEach-Object {
  [pscustomobject]@{source='service';command=$_.PathName;mode=$_.StartMode;state=$_.State;delayed=$_.DelayedAutoStart}
 }
 Get-ScheduledTask -ErrorAction Stop | ForEach-Object {
  $t=$_; $triggers=@($t.Triggers | ForEach-Object {$_.CimClass.CimClassName})
  foreach($a in $t.Actions){
   [pscustomobject]@{source='task';command=$a.Execute;enabled=$t.Settings.Enabled;triggers=$triggers}
  }
 }
)
ConvertTo-Json -InputObject $rows -Compress -Depth 4'''


def direct(line, *, separate=False):
    # An unquoted command with spaces is deliberately ambiguous. Task Execute is a separate field.
    if not isinstance(line, str) or not line or not line.isprintable() or '%' in line:
        return None
    if separate and '"' not in line:
        path, tail = line, ''
    else:
        match = re.fullmatch(r'(?:"([^"\r\n]+)"|([^"\s]+))(?: +(.*))?', line)
        if not match or separate and match[3] is not None:
            return None
        path, tail = match[1] or match[2], match[3] or ''
    if (not re.fullmatch(r'[A-Za-z]:\\[^<>:"|?*/]+\.exe', path, re.I) or str(PureWindowsPath(path)) != path or
            any(part == '..' or part.endswith((' ', '.')) for part in path.split('\\'))):
        return None
    return path, bool(tail)


def correlate(rows, scopes):
    found, unresolved = [], 0
    for row in rows:
        target = direct(row['command'], separate=row['source'] == 'task')
        if target is None:
            unresolved += 1
            continue
        path, args = target
        for key, (folder, images) in scopes.items():
            if not PureWindowsPath(path).is_relative_to(folder):
                continue
            known = images.get(path.casefold())
            result = dict(id=key, source=row['source'], image=known, scope='listed' if known is not None else 'directory-only')
            if row['source'] == 'service':
                result.update(mode=row['mode'], state=row['state'], delayed=row['delayed'])
            elif row['source'] == 'task':
                result.update(enabled=row['enabled'], triggers=sorted(set(row['triggers'])))
            else:
                result.update(arguments=args, override=row['override'])
            found.append(result)
    return dict(matches=found, unparsed=unresolved, action_authorized=False, execution_proven=False)


def registry():
    import winreg as w
    base = 'Software\\Microsoft\\Windows\\CurrentVersion\\'
    for hive, label, view in [(w.HKEY_CURRENT_USER, 'user', 64), (w.HKEY_LOCAL_MACHINE, 'machine', 64),
                              (w.HKEY_LOCAL_MACHINE, 'machine', 32)]:
        for section in ('Run', 'RunOnce'):
            access = w.KEY_READ | (w.KEY_WOW64_64KEY if view == 64 else w.KEY_WOW64_32KEY)
            try:
                key = w.OpenKey(hive, base + section, 0, access)
            except FileNotFoundError:
                continue
            with key:
                info = w.QueryInfoKey(key)
                for i in range(info[1]):
                    name, value, kind = w.EnumValue(key, i)
                    override = 'not-applicable'
                    if section == 'Run':
                        suffix = 'Run32' if view == 32 else 'Run'
                        try:
                            with w.OpenKey(hive, base + 'Explorer\\StartupApproved\\' + suffix, 0, w.KEY_READ | w.KEY_WOW64_64KEY) as approved:
                                data, tp = w.QueryValueEx(approved, name)
                            override = 'present-unknown'
                            if tp == w.REG_BINARY and len(data) == 12:
                                override = {2: 'enabled-hint', 3: 'disabled-hint'}.get(int.from_bytes(data[:4], 'little'), override)
                        except FileNotFoundError:
                            override = 'not-seen'
                    yield dict(source=f'{label}{view}-{section}', override=override,
                               command=value if kind in (w.REG_SZ, w.REG_EXPAND_SZ) else None)
                if w.QueryInfoKey(key) != info:
                    raise ValueError('registry changed')


def observe(scopes):
    shell = Path(os.environ['SystemRoot']) / 'System32/WindowsPowerShell/v1.0/powershell.exe'
    raw = subprocess.run([shell, '-NoProfile', '-NonInteractive', '-Command', SYSTEM], capture_output=True,
                         check=True, timeout=50, creationflags=subprocess.CREATE_NO_WINDOW)
    if raw.stderr or len(raw.stdout) > 4194304:
        raise ValueError('incomplete')
    result = correlate([*registry(), *json.loads(raw.stdout.decode('utf-8-sig'))], scopes)
    # Ask Windows for the configured folders; never resolve or open their shortcuts.
    import ctypes
    result['unresolved_startup_entries'] = {}
    for key, csidl in [('user', 7), ('common', 24)]:
        buffer = ctypes.create_unicode_buffer(260)
        if ctypes.windll.shell32.SHGetFolderPathW(None, csidl | 0x4000, None, 0, buffer) != 0:
            raise ValueError('unknown folder')
        directory = Path(buffer.value)
        if (not directory.is_absolute() or directory.drive.startswith('\\') or
                ctypes.windll.kernel32.GetDriveTypeW(directory.anchor) != 3 or
                any(p.is_symlink() or p.is_junction() for p in reversed((directory, *directory.parents)))):
            raise ValueError('redirected')
        result['unresolved_startup_entries'][key] = sum(e.name.lower() != 'desktop.ini' for e in directory.iterdir())
    return result


def main():
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument('edition', type=Path)
    cli.add_argument('digest', help='SHA256 independently verified by the pinned build')
    cli.add_argument('drive', help='Local drive letter without colon')
    cli.add_argument('ids', nargs='+')
    args = cli.parse_args()
    try:
        import ctypes
        if (os.name != 'nt' or not hasattr(Path, 'is_junction') or ctypes.windll.shell32.IsUserAnAdmin() or not re.fullmatch('[a-zA-Z]', args.drive) or
                ctypes.windll.kernel32.GetDriveTypeW(args.drive + ':\\') != 3):
            raise ValueError('scope')
        with args.edition.open('rb') as stream:
            raw = stream.read(262145)
        if len(raw) > 262144 or hashlib.sha256(raw).hexdigest() != args.digest.lower():
            raise ValueError('unreviewed')
        scopes = {}
        for card in json.loads(raw)['Profiles']:
            if card['Id'] in args.ids:
                root = PureWindowsPath(args.drive + ':\\') / card['Folder']
                scopes[card['Id']] = root, {str(root / i['File']).casefold(): n for n, i in enumerate(card['Images'])}
        if len(scopes) != len(args.ids):
            raise ValueError('scope')
        print(json.dumps(observe(scopes), sort_keys=True))
        return 0
    except (ValueError, KeyError, OSError, TypeError, subprocess.SubprocessError):
        print('{"state":"incomplete","action_authorized":false}')
        return 2


if __name__ == '__main__':
    raise SystemExit(main())
