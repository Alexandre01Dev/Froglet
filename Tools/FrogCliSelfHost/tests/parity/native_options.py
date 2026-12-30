"""Verify artifacts produced by Python bindings and by Clang PGO with an isolated native CLI."""
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import zipfile

if not __debug__:
    raise SystemExit('Run tests without -O')
frog = Path(sys.argv[1]).resolve(strict=True)
root = Path(sys.argv[2]).absolute() if len(sys.argv)>2 else Path(tempfile.mkdtemp()) / 'work'
root.mkdir()
home = root / 'home'
home.mkdir()
env = {k:v for k,v in os.environ.items() if not k.startswith(('FROG', 'PYTHON', 'TRACY'))}
env.update(HOME=str(home), USERPROFILE=str(home), FROG_HOME=str(home / '.frog'), FROG_JOBS='2',
           FROG_REGISTRY=str(home / 'registry'), NO_COLOR='1')
if os.environ.get('FROG_REPO_ROOT'):
    env['FROG_REPO_ROOT'] = os.environ['FROG_REPO_ROOT']


def run(*words, code=0, directory=root, expect=''):
    r = subprocess.run(words, cwd=directory, env=env, stdin=subprocess.DEVNULL, capture_output=True, text=True, timeout=220)
    if r.returncode != code or expect not in r.stdout + r.stderr:
        raise RuntimeError(f'{words} returned {r.returncode}\n{r.stdout[-1300:]}\n{r.stderr[-1300:]}')
    print('PASS', Path(words[0]).name, *words[1:], 'exit', code, flush=True)
    return r.stdout.strip()


run(frog, '--version', expect='native Froglet')
(root / 'maths.flet').write_text('export fun add(a: Int, b: Int): Int { return a + b; }\n')
(root / 'main.flet').write_text('fun add(a: Int, b: Int): Int { return a + b; }\nprint(add(38, 4));\n')
run(frog, 'build', 'maths.flet', '--python', '--python-package', '../outside', code=64)
run(frog, 'build', 'maths.flet', '--python', '--wheel-version', '1.x.0', code=64)
run(frog, 'build', 'maths.flet', '--python-package', 'demo_math', code=64)
run(frog, 'build', 'maths.flet', '--python', '--python-package', 'demo_math', '--wheel-version', '1.2.3', '-o', 'output')
project = root / 'output/python'
dist = project / 'dist'
dist.mkdir()
name = run(sys.executable, '-B', '-c', 'import make_wheel; print(make_wheel.build_wheel("dist"))', directory=project)
assert name.startswith('demo_math-1.2.3-')
with zipfile.ZipFile(dist/name) as archive:
    assert not archive.testzip()
    assert 'demo_math/__init__.py' in archive.namelist()
    assert b'Version: 1.2.3' in archive.read('demo_math-1.2.3.dist-info/METADATA')
run(sys.executable, '-m', 'pip', 'install', '--disable-pip-version-check', '--no-deps', '--no-index', '--target', 'lib', dist/name)
run(sys.executable, '-I', '-B', '-c', 'import sys; sys.path.insert(0,"lib"); import demo_math; print(demo_math.__version__, demo_math.add(39,3))', expect='1.2.3 42')
run(frog, 'run', 'main.flet', '--vm', '--pgo-use', 'missing.profdata', code=64)
run(frog, 'build', 'main.flet', '--pgo-generate', 'a.profraw', '--pgo-use', 'a.profdata', code=64)
run(frog, 'build', 'main.flet', '--pgo-use', 'missing.profdata', code=1)
assert run(frog, 'run', 'main.flet', '--pgo-generate', 'raw data/app.profraw', '--release') == '42'
assert (root/'raw data/app.profraw').stat().st_size > 0
run(frog, 'build', '--pgo-use', 'raw data/app.profraw', 'main.flet', '-o', 'answer')
suffix = '.exe' if os.name == 'nt' else ''
assert run(root/('answer'+suffix)) == '42'
run(frog, 'build', '--pgo-generate', 'build.profraw', 'main.flet', '-o', 'instrumented')
assert run(root/('instrumented'+suffix)) == '42'
profdata = [env['LLVM_PROFDATA']] if env.get('LLVM_PROFDATA') else (['xcrun', 'llvm-profdata'] if sys.platform == 'darwin' else ['llvm-profdata'])
run(*profdata, 'merge', 'build.profraw', '-o', 'build.profdata')
run(*profdata, 'show', 'build.profdata', expect='Total functions:')
assert run(frog, 'run', '--pgo-use', 'build.profdata', 'main.flet', '--release') == '42'
print('PASS Python wheel and native profiling')
