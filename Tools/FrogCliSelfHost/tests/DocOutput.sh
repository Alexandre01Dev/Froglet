#!/usr/bin/env bash
# DocOutput.sh <native frog> <scratch folder>
set -euo pipefail
root=$(cd "$(dirname "$0")/../../.." && pwd)
python3 -I - "$1" "$2" "$root" <<'PY'
from pathlib import Path
import json, os, shutil, subprocess, sys, tempfile

frog, scratch, root = [Path(p).resolve() for p in sys.argv[1:]]
work = Path(tempfile.mkdtemp(dir=scratch, prefix='doc-output.'))
project = work / 'project'
shutil.copytree(root / 'Examples/modular/library-doc', project,
                ignore=shutil.ignore_patterns('.frog', 'build'))

def run(output, error=None, api=False):
    p = subprocess.run([frog, 'doc', '.', '--json' if api else '--frogpkg', '-o', str(output)],
                       cwd=project, text=True, capture_output=True, timeout=90)
    if error:
        assert p.returncode == 1 and error in p.stdout+p.stderr, (output, p)
    else:
        assert p.returncode == 0, (output, p)

def contents(folder):
    return {p.relative_to(folder): p.read_bytes() for p in folder.rglob('*') if p.is_file()}

pages = work / "My library's $docs; (1)"
run(str(pages) + os.sep)
original = contents(pages)
assert json.loads((pages/'frogdoc.json').read_bytes())['format'] == 'frogdoc/0'
run(pages)
assert contents(pages) == original
run(project / 'docs' / 'nested', 'staging folder')
run(str(project) + os.sep, 'staging folder')
run(work / 'public.json', api=True)
assert (work/'public.json').read_bytes() == (pages/'api.json').read_bytes()

broken = work / 'other'
broken.mkdir()
(broken / 'mine.txt').write_text('keep me')
for marker in [None, '', '{}', '{"format":"frogdoc/0","pages":[]}']:
    if marker is not None:
        (broken/'frogdoc.json').write_text(marker)
        (broken/'api.json').write_text('{}')
    saved = contents(broken)
    run(broken, 'not a documentation package')
    assert contents(broken) == saved

blocked = work / 'blocked'
blocked.mkdir()
for name in ['frogdoc.json', 'api.json']:
    shutil.copyfile(pages/name, blocked/name)
(blocked/'languages').write_text('not a folder')
(blocked/'old.md').write_text('do not remove before checking destinations')
saved = contents(blocked)
run(blocked, 'occupies the documentation folder')
assert contents(blocked) == saved

if os.name != 'nt':
    alias = work / 'alias'
    alias.symlink_to(pages, target_is_directory=True)
    run(str(alias) + '/', 'symbolic link')
    run(alias / 'missing' / 'child', 'symbolic link')
    run(alias / 'api.json', 'symbolic link', True)
    assert not (pages/'missing').exists()
    dangling = work / 'dangling'
    dangling.symlink_to(work / 'absent')
    run(dangling, 'symbolic link')
    run(dangling, 'symbolic link', True)
    assert not (work/'absent').exists()
    shared = work / 'shared'
    os.link(pages/'index.md', shared)
    run(pages, 'shared file')
    run(shared, 'shared file', True)
    assert contents(pages) == original
print('ok   documentation output: repeat, markers, preflight, parent links, aliases and JSON')
PY
