#!/usr/bin/env python3
"""Check the runnable source layout of the six LilyFrame server lessons in English and French.

    python Tools/FrogCliSelfHost/tests/lsp_lily_exports.py path/to/frog ../lilyframe --output /tmp/exports

Use a trusted checkout. This runs the lesson's Node code generator and allows net, fs and ffi
in temporary lockfiles for local packages. No server, browser or example program is launched.
The desktop lesson uses examples/LilyServerDemo instead and is covered by lsp_examples.py.
"""
import argparse
import csv
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

from lsp_examples import FIELDS, ROOT, check, sources, start


LESSONS = ['01-answer', '02-contract', '03-database', '04-accounts', '05-live', '07-online']
PACKAGES = ['lilyframe', 'lilyframe.backend', 'lilyframe.database', 'lilyframe.cache', 'lilyframe.orm',
            'lilyframe.auth', 'lilyframe.realtime', 'lilyframe.crud', 'lilyframe.deploy']


def assemble(base, packages, lesson, language, work, frog):
    folder = base / lesson
    manifest = json.loads((folder/'example.json').read_text(encoding='utf-8-sig'))
    if manifest['folder'] != 'notes':
        raise ValueError(f'Unexpected folder for {lesson}')
    source = folder/'froglet'
    project = work/f'notes-{lesson}-{language}'
    shutil.copytree(source/'notes', project, ignore=shutil.ignore_patterns('frog.lock', '.frog', 'build', 'web'))
    if language == 'fr':
        # The site replaces individual files from notes.fr, retaining other files including project.pad.
        shutil.copytree(source/'notes.fr', project, dirs_exist_ok=True)
    env = dict(os.environ, FROG_HOME=str(work/'home'), FROG_REPO_ROOT=str(ROOT))
    if (project/'notes.lily').exists():
        subprocess.run(['node', packages/'lilyframe/rest/generate.mjs', 'notes.lily', '.', 'api'],
                       cwd=project, env=env, timeout=30, check=True)
    subprocess.run([frog, 'install', '--offline', '--allow-capability', 'net,fs,ffi'],
                   cwd=project, env=env, timeout=60, check=True)
    return project


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('frog', type=Path)
    parser.add_argument('lilyframe', type=Path)
    parser.add_argument('--output', type=Path, required=True)
    args = parser.parse_args()
    args.output.mkdir(parents=True, exist_ok=True)
    base = args.lilyframe.resolve()/'site/documentation/examples/server'
    frog = args.frog.resolve()
    failures = 0
    count = 0
    with tempfile.TemporaryDirectory(dir=args.output.resolve(), prefix='lf-') as name:
        work = Path(name)
        packages = work/'LilyFrame/packages'
        for package in PACKAGES:
            shutil.copytree(args.lilyframe/'packages'/package, packages/package,
                            ignore=shutil.ignore_patterns('build', '.frog', '.git', '*.zip', '*.dll',
                                                         '*.dylib', '*.so', '*.exe', '*.o', '*.obj'))
        with (args.output/'assembled.csv').open('w', encoding='utf-8-sig', newline='') as stream:
            writer = csv.DictWriter(stream, FIELDS)
            writer.writeheader()
            for lesson in LESSONS:
                for language in ['en', 'fr']:
                    project = assemble(base, packages, lesson, language, work, frog)
                    client = start(frog)
                    try:
                        files = list(sources(project))
                        if not files:
                            raise ValueError(f'No sources for {lesson} ({language})')
                        for path in files:
                            row = check(client, (language, lesson, path, True), 20)
                            row['file'] = path.relative_to(project).as_posix()
                            writer.writerow(row)
                            count += 1
                            if row['status'] != 'ok':
                                failures += 1
                                print(lesson, language, row['file'], row['status'], row['detail'])
                    finally:
                        client.stop(timeout=3)
    print(f'{count} assembled source checks, {failures} failures')
    return int(failures != 0)


if __name__ == '__main__':
    sys.exit(main())
