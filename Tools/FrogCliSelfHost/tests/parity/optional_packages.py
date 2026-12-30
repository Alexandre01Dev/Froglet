"""Exercise the installed, native frog with local packages, never a remote registry."""
import argparse
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

if not __debug__:
    raise SystemExit('Run tests without -O')
parser = argparse.ArgumentParser()
parser.add_argument('frog', type=Path)
parser.add_argument('--tracy-source', type=Path)
parser.add_argument('--capture', type=Path)
parser.add_argument('--converter', type=Path)
parser.add_argument('--prepared', type=Path, help='Root of the extracted optional package examples')
parser.add_argument('--report', type=Path, help='New directory in which to retain a successful capture')
args = parser.parse_args()
frog = args.frog.resolve(strict=True)
repo = Path(__file__).resolve().parents[4]
prepared = args.prepared.resolve(strict=True) if args.prepared else None
root = prepared or repo
if not prepared and not (args.capture and args.tracy_source):
    parser.error('Use --tracy-source and --capture, or --prepared.')
capture = (args.capture or root / 'bin/tracy-capture').resolve(strict=True)
adapter = (root / 'Packages/tracy/diagnose.sh').resolve(strict=True)
env = {k: v for k, v in os.environ.items() if not k.startswith(('FROG', 'TRACY', 'PYTHON', 'FLETVM'))}
env.update(NO_COLOR='1', FROG_JOBS='2')


def run(where, *cmd, expected=0, contains='', variables=None):
    result = subprocess.run(cmd, cwd=where, env={**env, **(variables or {})}, text=True,
                            capture_output=True, stdin=subprocess.DEVNULL, timeout=220)
    message = result.stdout + result.stderr
    if result.returncode != expected or contains not in message:
        raise RuntimeError(f'{cmd} returned {result.returncode}\n{message[-2500:]}')
    print('PASS', Path(cmd[0]).name, *cmd[1:], 'exit', expected, flush=True)
    return result.stdout.strip()


with tempfile.TemporaryDirectory(prefix='frog packages ') as tmp:
    temp = Path(tmp).resolve()
    home = temp / 'home'
    home.mkdir()
    env.update(HOME=str(home), USERPROFILE=str(home), FROG_HOME=str(home / '.frog'), FROG_REGISTRY=str(temp / 'registry'))
    run(temp, frog, '--version', contains='native Froglet')
    examples = temp / 'Examples/Froglet'
    graph = examples / 'optional-graphics'
    profile = examples / 'tracy-local'
    for target in (graph, profile):
        target.mkdir(parents=True)
        for file in ('main.flet', 'project.pad'):
            shutil.copyfile(root / target.relative_to(temp) / file, target / file)
    shutil.copytree(root / 'Packages/tracy', temp / 'Packages/tracy')
    if prepared:
        shutil.copytree(root / graph.relative_to(temp) / 'modules', graph / 'modules')
        shutil.copytree(root / profile.relative_to(temp) / 'native', profile / 'native')
    else:
        run(temp, sys.executable, '-I', root / 'Packages/optional/assemble.py', graph / 'modules')
        run(temp, 'bash', root / 'Packages/tracy/build.sh', args.tracy_source.resolve(strict=True), profile / 'native')
    run(profile, frog, 'diagnose', 'main.flet', '--profiler', 'tracy', expected=1, contains='Unknown profiler')
    run(profile, frog, 'diagnose', 'main.flet', '--stack-depth', '63', expected=64)
    run(profile, frog, 'diagnose', 'main.flet', '--seconds', '0', expected=64)
    run(profile, frog, 'diagnose', 'main.flet', expected=1, variables={'FROG_DIAGNOSE_TOOL': './main.flet'})
    assert not (profile / 'build/diagnostics').exists()
    run(profile, frog, 'install', expected=1, contains='ffi')
    run(profile, frog, 'install', '--allow-capability', 'ffi', contains='tracy')
    settings = {'FROG_DIAGNOSE_TOOL': str(adapter), 'FROG_TRACY_CAPTURE': str(capture)}
    converter = args.converter or (root / 'bin/frog-tracy-export' if prepared else None)
    if converter:
        settings['FROG_TRACY_EXPORT'] = str(converter.resolve(strict=True))
    run(profile, frog, 'diagnose', 'main.flet', '--output', 'my report', '--seconds', '2', '--stack-depth', '6',
        contains='capture.tracy', variables=settings)
    output = profile / 'my report'
    assert (output / 'program.log').read_text().strip() == '42'
    assert (output / 'capture.tracy').stat().st_size
    assert 'Zones: 1' in (output / 'capture.log').read_text()
    run(profile, frog, 'diagnose', 'main.flet', '--output', 'my report', expected=1, contains='new report', variables=settings)
    run(profile, frog, 'export', '--format', 'folder', expected=1, contains='profiling adapter')
    if converter:
        trace = json.loads((output / 'trace.json').read_text())
        events = trace['traceEvents']
        assert any(e.get('name') == 'Calculate' and e.get('ph') == 'X' for e in events), events[:10]
        print('PASS JSON contains the Calculate zone', flush=True)
    if args.report:
        args.report.mkdir()
        for filename in ['capture.tracy', 'capture.log', 'program.log'] + (['trace.json'] if converter else []):
            shutil.copy2(output / filename, args.report / filename)
    run(graph, frog, 'install', contains='lilyframe.moss')
    names = run(graph, frog, 'x', '--list')
    assert 'moss' in names and 'dew' in names
    assert run(graph, frog, 'run', 'main.flet', '--vm').splitlines() == ['true', 'true']
    run(graph, frog, 'x', 'moss', 'style note { padding: 8px }', contains='padding:8px')
    run(graph, frog, 'x', 'dew', 'Tint', 'export effect Tint() { pixel { color = picture(uv) } }', contains='#version 300 es')
    print('PASS local packages and profiling')
