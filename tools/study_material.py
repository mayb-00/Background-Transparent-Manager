"""Read-only, trusted stationary Windows application trees. Never start the target."""
import hashlib
import os
from pathlib import Path
import re
import stat
from . import setting_version, study_dialog, study_menu, study_jar, study_fluent


def sha(data):
    return hashlib.sha256(data).hexdigest()


def require(ok):
    if not ok:
        raise ValueError('invalid study evidence or unsupported boundary')


def regular(p):
    s = p.lstat()
    return not (s.st_file_attributes & stat.FILE_ATTRIBUTE_REPARSE_POINT) and s.st_nlink == 1


def location(p):
    import ctypes
    require(p.is_absolute() and re.fullmatch('[a-zA-Z]:', p.drive) and '..' not in p.parts
            and ':' not in str(p)[2:] and ctypes.windll.kernel32.GetDriveTypeW(p.anchor) == 3)
    for a in reversed(p.parents):
        require(not a.lstat().st_file_attributes & stat.FILE_ATTRIBUTE_REPARSE_POINT)
    require(p.resolve(strict=True) == p and regular(p) and p.is_file())


def archives(root):
    # Never recurse through arbitrary folders (notably user profiles and caches).
    dirs = [root]
    count = total = 0
    for folder in dirs:
        with os.scandir(folder) as listing:
            for e in listing:
                count += 1
                require(count <= 8192)
                name = e.name.lower()
                if not re.fullmatch(r'[a-z0-9_.-]{1,100}', name):
                    continue
                path = Path(e.path)
                if name in {'browser', 'resources', 'ui', 'app', 'locales', 'assets', 'lib'}:
                    if folder == root and e.is_dir(follow_symlinks=False) and regular(path):
                        dirs.append(path)
                elif (name.endswith(('.ja', '.jar', '.zip')) and e.is_file(follow_symlinks=False)
                      and regular(path)):
                    size = path.stat().st_size
                    total += size
                    require(size <= 96 << 20 and total <= 256 << 20)
                    yield path


def templates(entry, notes):
    import win32api as api
    import pywintypes
    handle = api.LoadLibraryEx(str(entry), 0, 2)  # LOAD_LIBRARY_AS_DATAFILE
    try:
        for kind in (4, 5):
            try:
                names = api.EnumResourceNames(handle, kind)
            except pywintypes.error as exc:
                if exc.winerror not in (1812, 1813, 1814):
                    raise
                names = []
            require(len(names) <= 2048)
            for name in names:
                raw = api.LoadResource(handle, kind, name)
                try:
                    if kind == 4:
                        yield 'menu', str(name), '', study_menu.decode(raw), sha(raw)
                    else:
                        page, items = study_dialog.decode(raw)
                        yield 'dialog', str(name), page, items, sha(raw)
                except ValueError:
                    notes.append(f'unsupported resource {kind}:{name}')
    finally:
        api.FreeLibrary(handle)


def clean(label):
    return 0 < len(label) <= 200 and label.isprintable() and not re.search(
        r'[:/\\]\\|://|[\w.-]+@\w|\d{9,}|[<>`]|\{.+\}', label)


def collect(entry):
    entry = Path(entry)
    require(os.name == 'nt' and entry.suffix.lower() == '.exe')
    location(entry)
    require(entry.stat().st_size <= 512 << 20)
    image = sha(entry.read_bytes())
    version = setting_version.file_version(entry)
    rows, extra, menus, notes = [], [], [], []

    def add(kind, source, page, key, label, digest, context):
        if clean(page) and clean(label) and clean(key) and clean(source):
            require(len(rows) < 4096)
            rows.append(dict(kind=kind, source=source, page=page, key=key, label=label, digest=digest))
            extra.append(context)

    for kind, rid, page, labels, digest in templates(entry, notes):
        if kind == 'menu':
            for text in labels:
                path = text.split('\t')[0].replace('>', ' → ')
                if clean(path):
                    menus.append(path)
        else:
            for i, text in enumerate(labels):
                nearby = [s for s in labels[max(0, i-4):i+5] if clean(s)]
                add(kind, 'RT_DIALOG:' + rid, page, str(i), text, digest, nearby)
    for p in sorted(archives(entry.parent)):
        location(p)
        rel = p.relative_to(entry.parent).as_posix()
        raw = p.read_bytes()
        digest = sha(raw)
        try:
            files = study_jar.resources(raw)
        except ValueError:
            notes.append('unsupported archive ' + digest)
            continue
        pairs = study_fluent.rows(files)
        if not pairs:
            notes.append('no corroborated labels ' + digest)
        index = {}
        for definition, page, key, label in pairs:
            if page not in index:
                locations = {}
                for number, line in enumerate(files[page].decode('utf-8-sig').splitlines(), 1):
                    for _, token in re.findall(r'''(["'])([a-zA-Z][\w-]{0,127})\1''', line):
                        locations.setdefault(token, []).append(number)
                index[page] = locations
            positions = index[page]
            if key not in positions:
                continue
            # Neighbouring label keys only, never send arbitrary source lines.
            hits = positions[key]
            related = [other for other in positions if other != key and '-' in other
                       and abs(positions[other][0] - hits[0]) <= 18][:8]
            add('fluent', rel + '!' + definition, page, key, label, digest,
                dict(lines=hits[:8], related=related))
    require(sha(entry.read_bytes()) == image)
    return dict(image=image, version=version, rows=rows, menus=menus, extra=extra, notes=notes)
