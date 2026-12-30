"""Offline integration test. Pass the native frog and a folder holding the two built Canon packages."""
from collections import Counter
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

if not __debug__:
    raise SystemExit('Run tests without -O')
frog = Path(sys.argv[1]).resolve(strict=True)
packages = Path(sys.argv[2]).resolve(strict=True)
timeline = (packages / 'timeline-profiler').resolve(strict=True)
tracy = (packages / 'tracy-profiler').resolve(strict=True)
env = {k: v for k, v in os.environ.items() if not k.startswith(('FROG', 'FLETVM', 'TRACY', 'PYTHON'))}
if os.environ.get('FROG_REPO_ROOT'):
    env['FROG_REPO_ROOT'] = os.environ['FROG_REPO_ROOT']


def run(*words, code=0):
    r = subprocess.run([frog, *words], cwd=app, env=env, text=True, capture_output=True,
                       stdin=subprocess.DEVNULL, timeout=220)
    if (r.returncode not in (1, 64) if code is None else r.returncode != code):
        raise RuntimeError(f'{words} returned {r.returncode}\n{r.stdout[-1300:]}\n{r.stderr[-1300:]}')
    print('PASS frog', *words, 'exit', r.returncode, flush=True)
    return r.stdout + r.stderr


def history():
    # A separate file witnesses every actual program invocation, even if a profiler redirects stdout.
    return marker.read_text() if marker.exists() else ''


def profile(folder, names, status=0):
    report = json.loads((folder / 'profile.json').read_text())
    assert report['exitCode'] == status, report
    assert sorted(report['profilers']) == sorted(names), report
    for field in ('compileUs', 'executionUs', 'peakRssBytes', 'peakHeapBytes', 'allocations'):
        assert report[field] >= 0, (field, report)
    assert report['compileUs'] > 0 and report['executionUs'] > 0, report
    assert report['peakRssBytes'] > 0, report
    rows = report['functions']
    assert rows and len({row['id'] for row in rows}) == len(rows), rows
    for row in rows:
        assert row['name'] and row['calls'] > 0, row
        assert 0 <= row['selfNs'] <= row['totalNs'] and 0 <= row['maxNs'] <= row['totalNs'], row
        assert isinstance(row['slow'], bool), row
    if not status:
        assert report['allocations'] > 0 and report['peakHeapBytes'] > 0, report
        assert sum(row['calls'] for row in rows if 'sumTo' in row['name']) == 4, rows
    return rows


def events(folder, rows, status=0, provider='timeline'):
    data = json.loads((folder / provider / 'timeline.json').read_text())
    assert data['otherData']['exitCode'] == status
    calls = Counter()
    stack = []
    previous = -1
    for event in data['traceEvents']:
        assert previous <= event['ts']
        previous = event['ts']
        key = (event['args']['functionId'], event['name'])
        if event['ph'] == 'B':
            stack.append(key)
            calls[key] += 1
        else:
            assert event['ph'] == 'E' and stack and stack.pop() == key, event
    assert not stack
    assert calls == {(row['id'], row['name']): row['calls'] for row in rows}, (calls, rows)


def rejected(*args):
    before = history()
    run('diagnose', 'main.flet', *args, code=None)
    assert history() == before, args


with tempfile.TemporaryDirectory(prefix='frog profilers ') as tmp:
    root = Path(tmp).resolve()
    app = root / 'sample program'
    home = root / 'home'
    app.mkdir()
    home.mkdir()
    env.update(HOME=str(home), USERPROFILE=str(home), FROG_HOME=str(home / 'frog profile'),
               FROG_REGISTRY=str(root / 'empty registry'), FROG_JOBS='2', NO_COLOR='1')
    marker = app / 'runs.txt'
    (app / 'main.flet').write_text('''include std.fs as fs;
fun sumTo(n: Int): Int {
    if (n <= 1) { return n; }
    return n + sumTo(n - 1);
}
String runs = if (fs.exists("runs.txt")) fs.readText("runs.txt") else "";
fs.writeText("runs.txt", runs + "x");
print(sumTo(4));
''')
    (app / 'failed.flet').write_text('''fun fail() {
    throw Error("ProfileSample", "Sample failed");
}
fail();
''')
    assert 'native Froglet' in run('--version')
    assert '--profiler' in run('help', 'diagnose')
    run('diagnose', 'main.flet', '--output', 'built in')
    assert history() == 'x'
    profile(app / 'built in', [])
    run('profiler', 'install', timeline, code=None)
    assert 'canon.timeline-profiler' not in run('profiler', 'list')
    rejected('--output', 'missing', '--profiler', 'timeline')
    for package in (timeline, tracy):
        run('profiler', 'install', package, '--allow-capability', 'ffi')
    listing = run('profiler', 'list')
    assert 'canon.timeline-profiler' in listing and 'canon.tracy-profiler' in listing
    rejected('--output', 'unknown', '--profiler', 'timeline', '--profiler', 'missing')
    rejected('--output', 'duplicate', '--profiler', 'timeline,timeline')
    rejected('--output', 'bad depth', '--stack-depth', '63')
    rejected('--output', 'bad duration', '--seconds', '0')
    before = (app / 'built in/profile.json').read_bytes()
    rejected('--output', 'built in', '--profiler', 'timeline')
    assert (app / 'built in/profile.json').read_bytes() == before
    run('diagnose', 'main.flet', '--output', 'plain')
    profile(app / 'plain', [])
    assert history() == 'xx'
    assert not (app / 'plain/tracy').exists() and not (app / 'plain/timeline').exists()
    run('diagnose', 'main.flet', '--output', 'both', '--profiler', 'timeline', '--profiler', 'tracy',
        '--stack-depth', '6', '--seconds', '2')
    assert history() == 'xxx'
    both = app / 'both'
    rows = profile(both, ['timeline', 'tracy'])
    events(both, rows)
    assert (both / 'tracy/capture.tracy').stat().st_size > 0
    captured = json.loads((both / 'tracy/trace.json').read_text())['traceEvents']
    assert sum(e.get('ph') == 'X' and 'sumTo' in e['name'] for e in captured) == 4, captured[:10]
    print('PASS one execution, four recursive calls in the built-in report, timeline and Tracy')
    run('diagnose', 'failed.flet', '--output', 'failure', '--profiler', 'timeline', code=2)
    failure = app / 'failure'
    events(failure, profile(failure, ['timeline'], status=2), status=2)
    run('profiler', 'remove', 'timeline')
    assert 'canon.timeline-profiler' not in run('profiler', 'list')
    rejected('--output', 'removed', '--profiler', 'timeline')
    run('profiler', 'remove', 'tracy')
    assert 'canon.tracy-profiler' not in run('profiler', 'list')
    # "program" used to be the diagnostic binary's filename, preventing this legal alias.
    package = root / 'program-profiler'
    shutil.copytree(timeline, package)
    pad = package / 'project.pad'
    pad.write_text(pad.read_text().replace('canon.timeline-profiler', 'demo.program-profiler'))
    run('profiler', 'install', package, '--allow-capability', 'ffi')
    run('diagnose', 'main.flet', '--output', 'collision', '--profiler', 'builtin,demo.program-profiler')
    collision = app / 'collision'
    events(collision, profile(collision, ['program']), provider='program')
    assert history() == 'xxxx'
    print('PASS the program alias coexists with the measured executable')
    storage = Path(env['FROG_HOME']) / 'profilers/v1/program'
    foreign = storage / 'personal-notes.txt'
    foreign.write_text('Keep this file.')
    contents = {p.name: p.read_bytes() for p in storage.iterdir()}
    run('profiler', 'remove', 'program', code=1)
    assert contents == {p.name: p.read_bytes() for p in storage.iterdir()}
    assert 'demo.program-profiler' in run('profiler', 'list')
    print('PASS removal refused without touching unowned files or the installed package')
    print('PASS isolated native diagnostics and provider lifecycle')
