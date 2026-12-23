"""Read-only integrity gate. Reports file and line, never source or command output."""
import argparse
import re
import subprocess
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
TEXT = {'.cs', '.csproj', '.mjs', '.py', '.ps1', '.md', '.yml', '.json', '.slnx', '.props', '.txt'}
REPEAT = re.compile(r'([\w\u2600-\u27ff]{1,24})(?:[ \t,，]*\1){11,}')


def inspect(text, name=''):
    prior = None
    run = 0
    for number, line in enumerate(text.splitlines(), 1):
        if name == 'tests/BTM.FieldLab/ProtocolMatrix.cs':
            for script in re.findall(r'\("([^"\n]*)",\s*\d+,\s*Coverage\.', line):
                if not re.fullmatch(r'[MHNPBT?!-]+', script):
                    yield number, 'invalid lifecycle script'
        clean = line.strip()
        run = run + 1 if clean == prior else 1
        prior = clean
        if len(line) > 8192:
            yield number, 'overlong line'
        elif REPEAT.search(line):
            yield number, 'repeated token'
        if run == 6 and len(clean) >= 4:
            yield number, 'repeated lines'
        if '\ufffd' in line or '\x00' in line or line.startswith(('<<<<<<< ', '>>>>>>> ')):
            yield number, 'encoding or merge marker'


def git(*args):
    return subprocess.check_output(['git', *args], cwd=ROOT)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument('--staged', action='store_true')
    mode.add_argument('--all', action='store_true', help='scan all tracked text in checkout')
    options = parser.parse_args()
    index = ['--cached'] if options.staged else []
    git('diff', '--check', *index, 'HEAD')
    names = git('ls-files', '-z') if options.all else git('diff', '--no-renames', '--diff-filter=AMT', '--name-only', '-z', *index, 'HEAD')
    if not options.staged and not options.all:
        names += git('ls-files', '-z', '--others', '--exclude-standard')
    count = errors = 0
    for name in sorted(set(names.decode('utf-8').split('\0')) - {''}):
        path = ROOT / name
        if path.is_symlink() or name.lower().startswith(('artifacts/', 'private/', 'concept/', 'tools/host/')) or '.local.' in name.lower():
            print(f'{name}: excluded path or link')
            errors += 1
            continue
        if path.suffix.lower() not in TEXT and name != '.gitignore':
            continue
        data = git('show', ':' + name) if options.staged else path.read_bytes()
        count += 1
        for line, issue in inspect(data.decode('utf-8-sig'), name):
            if errors < 12:
                print(f'{name}:{line}: {issue}')
            errors += 1
    print(f'Integrity: {count} text files, {errors} flags')
    return int(errors != 0)


if __name__ == '__main__':
    raise SystemExit(main())
