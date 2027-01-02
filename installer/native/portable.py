"""Repackage an already tested runtime with a tested executable of the same revision."""
import gzip
import hashlib
import io
from pathlib import Path
import re
import sys
import tarfile
import zipfile


def assemble(base, channel, binary, target, out, machine):
    if target not in ('osx-x64', 'win-x64', 'linux-arm64', 'linux-x64'):
        raise ValueError('Unsupported target')
    revision, checksum = channel.read_text().split()
    if not re.fullmatch('[a-f0-9]{40}', revision) or hashlib.sha256(base.read_bytes()).hexdigest() != checksum:
        raise ValueError('Unexpected base archive')
    with tarfile.open(base, 'r:gz') as archive:
        files = {}
        for member in archive:
            if not member.isfile() or member.name.startswith('/') or '..' in member.name.split('/'):
                raise ValueError(member.name)
            files[member.name] = archive.extractfile(member).read()
    version, commit, platform = files['VERSION'].decode().splitlines()
    if revision != commit or platform != 'osx-arm64' or not re.fullmatch(r'frog [0-9]+\.[0-9]+\.[0-9]+(?:-[a-z0-9]+(?:[.-][a-z0-9]+)*)? \(native Froglet, zero \.NET\)', version):
        raise ValueError('Unexpected base release')
    del files['bin/frog']
    data = binary.read_bytes()
    if target == 'win-x64':
        pe = int.from_bytes(data[60:64], 'little')
        if not (data.startswith(b'MZ') and data[pe:pe+6] == b'PE\x00\x00\x64\x86'):
            raise ValueError('Expected Windows x64')
    elif target == 'linux-x64':
        if not (data.startswith(b'\x7fELF\x02\x01') and data[18:20] == b'\x3e\x00'):
            raise ValueError('Expected Linux x64')
    elif target == 'linux-arm64':
        if not (data.startswith(b'\x7fELF\x02\x01') and data[18:20] == b'\xb7\x00'):
            raise ValueError('Expected Linux ARM64')
    elif not data.startswith(bytes.fromhex('cffaedfe07000001')):
        raise ValueError('Expected macOS x86-64')
    if re.search(rb'/Users/alexandre|192\.168\.\d+\.|-----BEGIN (?:OPENSSH |RSA |EC )?PRIVATE KEY-----|hostfxr\.dll|coreclr\.dll', data):
        raise ValueError('Unexpected data in binary')
    files['bin/frog.exe' if target == 'win-x64' else 'bin/frog'] = data
    # What the base holds compiled is for its own system alone: a Mac with Apple silicon. The target's frog compiles it again, with
    # the clang of the machine it is on. What runs a page as it is written (fletvm) goes with it where it was built for that
    # target: Tools/FletVm/build-runners.sh <folder> dom, there, in Git Bash on Windows.
    for name in [name for name in files if name.startswith(('fletvm/', 'runtime/prebuilt/'))]:
        del files[name]
    if machine is not None:
        sys.path.insert(0, str(Path(__file__).resolve().parent))
        from package import machine_of
        runner = machine_of(machine, revision, target)
        code = runner.read_bytes()
        if re.search(rb'/Users/alexandre|192\.168\.\d+\.|-----BEGIN (?:OPENSSH |RSA |EC )?PRIVATE KEY-----', code):
            raise ValueError('Unexpected data in the machine')
        files['fletvm/' + runner.name] = code
    files['VERSION'] = f'{version}\n{revision}\n{target}\n'.encode()
    out.mkdir(exist_ok=True, parents=True)
    name = f'frog-{revision}-{target}'
    if target == 'win-x64':
        path = out / (name + '.zip')
        with zipfile.ZipFile(path, 'w') as archive:
            for key, content in sorted(files.items()):
                archive.writestr(zipfile.ZipInfo(key), content, compress_type=zipfile.ZIP_DEFLATED)
    else:
        path = out / (name + '.tar.gz')
        with gzip.GzipFile(str(path), mode='wb', mtime=0, compresslevel=6) as stream, tarfile.open(fileobj=stream, mode='w') as archive:
            for key, content in sorted(files.items()):
                info = tarfile.TarInfo(key)
                info.size = len(content)
                info.mode = 0o755 if key == 'bin/frog' else 0o644
                archive.addfile(info, io.BytesIO(content))
    digest = hashlib.sha256(path.read_bytes()).hexdigest()
    (out / f'native-{target}.txt').write_text(f'{revision} {digest}\n')
    print(f'{digest}  {path.name}')


if __name__ == '__main__':
    base, channel, binary, target, out, *machine = sys.argv[1:]
    assemble(Path(base), Path(channel), Path(binary), target, Path(out), Path(machine[0]) if machine else None)
