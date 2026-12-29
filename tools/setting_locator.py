"""Locate one static settings source in a trusted, stationary installation."""
import os
from pathlib import Path
import re
import stat

if __package__:
    from . import setting_sources
else:
    import setting_sources


_LAYOUT = {'setting', 'settings', 'settingdlg', 'settingsdlg',
           'settingres', 'settingsres', 'settingdlgres', 'settingsdlgres'}
_LOCALIZED = {'localization', 'locales'}
_STATIC = {'skin', 'skins', 'configres', 'resource', 'resources', 'assets', 'res'}
_ALLOWED = _STATIC | _LAYOUT | _LOCALIZED


def _allowed(name: str, version: str) -> bool:
    if not name.isascii():
        return False
    key = name.lower()
    return name == version or key in _ALLOWED or (key.isalpha() and key.endswith('ui'))


def _candidate(directory: Path) -> bool:
    if not directory.name.isascii():
        return False
    name = directory.name.lower()
    if name in _LAYOUT:
        return any(kind == 'layout' and 'setting' in paths[0].stem.lower()
                   for kind, paths in setting_sources.scan(directory))
    if name in _LOCALIZED:
        return any(kind == 'dictionary' for kind, _ in setting_sources.scan(directory))
    return False


def locate(root: Path, version: str) -> Path:
    """Return the unique eligible directory, never following links or reading files."""
    if not root.is_absolute() or '..' in root.parts:
        raise ValueError('expected an absolute installation path')
    if not re.fullmatch(r'[0-9]+(?:\.[0-9]+)*', version):
        raise ValueError('expected a numeric installation version')
    for directory in (*reversed(root.parents), root):
        if not stat.S_ISDIR(setting_sources._metadata(directory).st_mode):
            raise ValueError('expected an installation directory')

    pending = [(root, 0)]
    remaining = 8192
    found = None
    while pending:
        directory, depth = pending.pop()
        # Charge every entry once, including ignored names, before scan rechecks
        # the same stationary directory under its own tighter source limits.
        with os.scandir(directory) as entries:
            for entry in entries:
                remaining -= 1
                if remaining < 0:
                    raise ValueError('installation entry limit exceeded')
                if not _allowed(entry.name, version):
                    continue
                child = directory / entry.name
                if stat.S_ISDIR(setting_sources._metadata(child).st_mode):
                    if depth >= 6:
                        raise ValueError('installation depth limit exceeded')
                    pending.append((child, depth + 1))
        if _candidate(directory):
            if found is not None:
                raise ValueError('ambiguous settings sources')
            found = directory
    if found is None:
        raise ValueError('no settings source')
    return found
