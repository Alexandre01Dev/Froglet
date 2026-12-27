#!/usr/bin/env python3
"""Generate new, publishable sample projects for a tester, without sending anything."""
from pathlib import Path
import re
import shutil
import sys

def create(owner, dest):
    if not re.fullmatch('[a-z][a-z0-9_]{0,31}', owner) or owner in ('froglet', 'std'):
        raise ValueError('Expected a lowercase registry owner')
    shutil.copytree(Path(__file__).resolve().parent / 'examples', dest)
    for folder in ('json', 'text'):
        shutil.copyfile(Path(__file__).resolve().parent / 'licenses/LICENSE-MIT', dest / 'libraries' / folder / 'LICENSE')
    for file in dest.rglob('*'):
        if not file.is_file():
            continue
        source = file.read_text(encoding='utf-8')
        for package in ('json', 'text'):
            name = owner + '.' + package
            for before, after in [('project ' + package + ' {', 'project ' + name + ' {'),
                                  ('{ ' + package + ' =', '{ ' + name + ' ='),
                                  ('import ' + package + '.', 'import ' + name + '.'),
                                  ('`' + package + '.', '`' + name + '.'),
                                  ('`' + package + '`', '`' + name + '`'),
                                  ('frog add ' + package, 'frog add ' + name)]:
                source = source.replace(before, after)
        file.write_text(source, encoding='utf-8')

if __name__ == '__main__':
    if len(sys.argv) != 3:
        sys.exit('python3 example.py OWNER NEW_FOLDER')
    create(sys.argv[1], Path(sys.argv[2]))
