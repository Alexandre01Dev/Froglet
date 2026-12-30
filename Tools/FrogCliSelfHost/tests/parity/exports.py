"""Offline smoke tests: python3 -I exports.py /absolute/path/to/frog [fresh-test-directory]."""
from pathlib import Path
import json
import os
import platform
import shutil
import subprocess
import sys
import tempfile
import zipfile

if not __debug__:
    raise SystemExit('Run tests without -O')
repo = Path(__file__).resolve().parents[4]
examples = repo / 'Examples/Froglet'
bin = Path(sys.argv[1]).resolve(strict=True)
base = Path(sys.argv[2]).absolute() if len(sys.argv) > 2 else Path(tempfile.mkdtemp()) / 'test'
base.mkdir()
home = base / 'home'
home.mkdir()
env = {k:v for k,v in os.environ.items() if not k.startswith(('FROG', 'TRACY', 'PYTHON'))}
env.update(HOME=str(home), USERPROFILE=str(home), FROG_HOME=str(home / '.frog'), FROG_JOBS='2',
           FROG_REGISTRY=str(home / 'registry'), NO_COLOR='1')
if os.environ.get('FROG_REPO_ROOT'):
    env['FROG_REPO_ROOT'] = os.environ['FROG_REPO_ROOT']
mac = sys.platform == 'darwin'
win = os.name == 'nt'
suffix = '.exe' if win else ''


def run(cmd, cwd=base, expected=0, output=None):
    result = subprocess.run(cmd, cwd=cwd, env=env, stdin=subprocess.DEVNULL, capture_output=True, text=True, timeout=220)
    message = result.stdout + result.stderr
    if result.returncode != expected or (output is not None and output not in message):
        raise RuntimeError(f'{cmd} returned {result.returncode} in {cwd}\n{message[-2600:]}')
    print('PASS', Path(cmd[0]).name, *[str(x).replace(str(base), '<test>') for x in cmd[1:]], 'exit', expected, flush=True)
    return result.stdout.strip()


def frog(cwd, *args, **kw):
    return run([bin, *args], cwd=cwd, **kw)


def answer(path):
    assert run([path, '--check']) == '42'


assert 'native Froglet' in frog(base, '--version')
project = shutil.copytree(examples / 'export-demo', base / 'example') / 'app'
frog(project, 'install')
assert frog(project, 'export', '--list').splitlines() == ['default', 'portable', 'archive', 'mac', 'windows']
frog(project, 'export', 'unknown', expected=64, output='Unknown profile')
frog(project, 'export', 'portable', '--format', 'single', expected=64, output='side files')
if not win:
    frog(project, 'export', 'windows', expected=1, output='Windows')
frog(project, 'export')
root = project / 'build/exports'
assert len(list((root / 'default').iterdir())) == 1
answer(shutil.copy2(root / 'default' / ('answer' + suffix), base / ('moved' + suffix)))
frog(project, 'export', expected=1, output='already exists')
frog(project, 'export', 'portable')
folder = root / 'portable/payload'
answer(folder / ('Quick Answer' + suffix))
assert (folder / 'assets/example.txt').read_text() == '6 * 7 = 42\n'
frog(project, 'export', 'archive')
with zipfile.ZipFile(root / 'archive/Quick Answer-1.2.0.zip') as archive:
    assert not archive.testzip()
    assert {p.removeprefix('./') for p in archive.namelist() if not p.endswith('/')} == {'Quick Answer' + suffix, 'assets/example.txt'}
if mac:
    frog(project, 'export', 'mac')
    dmg = root / 'mac/Quick Answer-1.2.0.dmg'
    mount = base / 'Disk image'
    mount.mkdir()
    run(['hdiutil', 'attach', '-readonly', '-nobrowse', '-noautoopen', '-mountpoint', mount, dmg])
    try:
        app = mount / 'Quick Answer.app'
        run(['codesign', '--verify', '--strict', app])
        assert (mount / 'Applications').readlink() == Path('/Applications')
        assert (app / 'Contents/Resources/assets/example.txt').read_text() == '6 * 7 = 42\n'
        answer(app / 'Contents/MacOS/Quick Answer')
    finally:
        run(['hdiutil', 'detach', mount])
if win:
    frog(project, 'export', 'windows')
    installer = root / 'windows/Quick Answer-1.2.0-Setup.exe'
    assert installer.read_bytes().startswith(b'MZ')

config = project / 'export.json'
for row, expected in [({'resources':['../math']},64),({'format':'other'},64),({'bad':1},64),({'resources':['absent']},1)]:
    config.write_text(json.dumps({'bad':row}))
    frog(project, 'export', 'bad', expected=expected)
if not win:
    (project / 'assetlink').symlink_to(project / 'assets')
    config.write_text(json.dumps({'bad':{'resources':['assetlink']}}))
    frog(project, 'export', 'bad', expected=1)
    ext = shutil.copytree(examples / 'extern_package', base/'extern')
    app = ext/'app'
    run(['sh', 'build-native.sh'], app)
    frog(app, 'install', '--allow-capability', 'ffi')
    frog(app, 'export', '--format', 'single', '-o', 'one', expected=1, output='needs a native library')
    frog(app, 'export', '--format', 'folder', '-o', 'many')
    moved = shutil.copytree(app/'many/payload',base/'relocated')
    lib = 'libtally.dylib' if mac else 'libtally.so'
    assert (moved/lib).is_file()
    (app/'native'/lib).rename(app/'native'/('held-'+lib))
    assert run([moved/'tallies']) == (ext/'expected.txt').read_text().strip()
    (moved/lib).rename(moved/('held-'+lib))
    run([moved/'tallies'], expected=2, output='FLET3102')
print('PASS export contracts', platform.system(), platform.machine())
