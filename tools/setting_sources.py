"""Enumerate static UI sources in one approved directory, using metadata only."""
import os
from pathlib import Path
import re
import stat


_DICTIONARY = re.compile(r'(.*)_(english|schinese)(-json\.js|\.json)', re.DOTALL)


def _metadata(path: Path) -> os.stat_result:
    info = path.lstat()
    if (stat.S_ISLNK(info.st_mode) or
            getattr(info, 'st_file_attributes', 0) & stat.FILE_ATTRIBUTE_REPARSE_POINT):
        raise ValueError('linked resource path')
    if stat.S_ISREG(info.st_mode) and info.st_nlink != 1:
        raise ValueError('linked resource file')
    return info


def scan(root: Path) -> list[tuple[str, tuple[Path, ...]]]:
    """Return layouts then complete dictionary pairs, sorted by case-folded name."""
    if not stat.S_ISDIR(_metadata(root).st_mode):
        raise ValueError('expected a resource directory')

    seen = set()
    layouts = {}
    dictionaries = {}
    with os.scandir(root) as entries:
        for count, entry in enumerate(entries, 1):
            if count > 1024:
                raise ValueError('too many directory entries')
            path = root / entry.name
            if not stat.S_ISREG(_metadata(path).st_mode):
                continue
            name = entry.name.casefold()
            if name.endswith('.xml') and not name.endswith('_wine.xml'):
                layouts[name] = path
            elif match := _DICTIONARY.fullmatch(name):
                prefix, language, suffix = match.groups()
                if prefix.endswith('_sc'):
                    continue
                dictionaries.setdefault((prefix, suffix), {})[language] = path
            else:
                continue
            if name in seen:
                raise ValueError('duplicate resource name')
            seen.add(name)

    sources = [('layout', (layouts[name],)) for name in sorted(layouts)]
    complete = [pair for pair in dictionaries.values() if len(pair) == 2]
    for pair in sorted(complete, key=lambda item: item['english'].name.casefold()):
        sources.append(('dictionary', (pair['english'], pair['schinese'])))
    if len(sources) > 16:
        raise ValueError('too many UI sources')
    return sources
