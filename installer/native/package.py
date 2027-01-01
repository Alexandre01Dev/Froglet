"""Build the native CLI distribution. No network, package manager or bootstrap.

package.py <source> <frog> <commit> <output folder> <folder of build-runners.sh's fletvm_dom>"""
import gzip
import hashlib
from pathlib import Path
import platform
import re
import shutil
import subprocess as sp
import sys
import tarfile
import tempfile

MACHINES = {'osx': 'libfletvm_dom.dylib', 'linux': 'libfletvm_dom.so', 'win': 'fletvm_dom.dll'}

def machine_of(folder, revision, rid):
    """What runs a page as it is written, from Tools/FletVm/build-runners.sh: of the very commit of the frog it goes with."""
    commit = folder/'fletvm.commit'
    if not commit.is_file() or commit.read_text().strip() != revision:
        raise SystemExit(f'{folder} was not built from {revision}: Tools/FletVm/build-runners.sh {folder} dom, in a clean tree of that commit')
    return folder/MACHINES[rid.split('-')[0]]

def pack(src, exe, revision, dest, machine):
    if not re.fullmatch('[0-9a-f]{40}', revision):
        raise SystemExit('Pass the full commit hash')
    rid = {('Darwin', 'arm64'): 'osx-arm64', ('Linux', 'x86_64'): 'linux-x64'}[platform.system(), platform.machine()]
    version = sp.check_output([exe, '--version'], text=True).strip()
    if not re.fullmatch(r'frog [0-9]+\.[0-9]+\.[0-9]+(?:-selfhost)? \(native Froglet, zero \.NET\)', version):
        raise SystemExit('Requires a self-hosted Froglet executable')
    libs = sp.check_output(['otool', '-L', exe] if rid.startswith('osx') else ['readelf', '-d', exe], text=True)
    if re.search(r'hostfxr|coreclr|hostpolicy|libmono|libclrjit', libs, re.I):
        raise SystemExit('Unexpected managed dependency')
    dest.mkdir(parents=True, exist_ok=True)
    name = f'frog-{revision}-{rid}.tar.gz'
    with tempfile.TemporaryDirectory() as tmp:
        stage = Path(tmp)
        (stage/'bin').mkdir()
        shutil.copyfile(exe, stage/'bin/frog')
        (stage/'fletvm').mkdir()
        runner = machine_of(machine, revision, rid)
        shutil.copyfile(runner, stage/'fletvm'/runner.name)
        for part in ('runtime','ai'):
            # (Given the frog, the runtime's has it compile what programs are linked with, on a Mac: else the first build in a new home does.)
            sp.run(['sh', src/f'installer/{part}/assemble.sh', src, stage/part] + ([exe] if part == 'runtime' else []), check=True, stdout=sp.DEVNULL)
        for file in ('LICENSE','LICENSE-MIT','LICENSE-APACHE','LICENSE-MPL'):
            shutil.copyfile(src/file, stage/file)
        for path in ('FrogCliSelfHost','FletSelfHost','FletLlvm','FletLlvm/runtime'):
            shutil.copyfile(src/'Tools'/path/'LICENSE', stage/('LICENSE-'+path.replace('/','-')))
        (stage/'VERSION').write_text(f'{version}\n{revision}\n{rid}\n')
        with gzip.GzipFile(filename=str(dest/name),mode='wb',mtime=0,compresslevel=6) as out, tarfile.open(fileobj=out,mode='w') as archive:
            for path in sorted(stage.rglob('*')):
                key = path.relative_to(stage).as_posix()
                if path.is_symlink() or any(p.startswith('.') and p != '.gitignore' for p in path.relative_to(stage).parts):
                    raise ValueError(key)
                if path.is_dir():
                    continue
                if not path.is_file() or path.suffix.lower() in ('.pfx','.dll','.cs','.csproj','.pem','.key','.env','.exe'):
                    raise ValueError(key)
                if re.search(rb'/Users/alexandre|192\.168\.\d+\.|-----BEGIN (?:OPENSSH |RSA |EC )?PRIVATE KEY-----',path.read_bytes()):
                    raise ValueError('Private data in '+key)
                info = tarfile.TarInfo(key)
                info.mode = 0o755 if key == 'bin/frog' or key.startswith('runtime/prebuilt/fletobj-') else 0o644
                info.size = path.stat().st_size
                with path.open('rb') as data:
                    archive.addfile(info, data)
    digest = hashlib.sha256((dest/name).read_bytes()).hexdigest()
    (dest/f'native-{rid}.txt').write_text(f'{revision} {digest}\n')
    print(f'{digest}  {name}')

if __name__ == '__main__':
    source,binary,rev,output,machine = sys.argv[1:]
    pack(Path(source).resolve(), Path(binary).resolve(), rev, Path(output).resolve(), Path(machine).resolve())
