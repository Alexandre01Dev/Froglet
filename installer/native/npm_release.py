"""Build the npm CDN release from the same five verified executables as the native channels."""
import argparse
from pathlib import Path
import re
import shutil
import subprocess
import tempfile

from catalog import TARGETS, VERSION, catalog, digest, native_binaries

HERE = Path(__file__).resolve().parent


def external_pins(version, listing):
    # made-elsewhere.sh checks that these pinned commits have the same compiler sources as the tag.
    approved = {}
    for line in listing.read_text().splitlines():
        fields = line.split()
        if not fields or fields[0] != version:
            continue
        _, rid, commit, expected = fields
        if rid not in TARGETS or rid in approved or rid == 'linux-x64':
            raise ValueError('Unexpected or duplicate archive for ' + rid)
        if not re.fullmatch('[0-9a-f]{40}', commit) or not re.fullmatch('[0-9a-f]{64}', expected):
            raise ValueError('Invalid revision or checksum for ' + rid)
        approved[rid] = (commit, expected)
    return approved


def approved_archives(folder, version, revision, listing):
    approved = external_pins(version, listing)
    missing = set(TARGETS) - {'linux-x64'} - set(approved)
    if missing:
        raise ValueError('No release will be published. Missing platforms: ' + ', '.join(sorted(missing)))
    commit, expected = (folder/'native-linux-x64.txt').read_text().split()
    if commit != revision:
        raise ValueError('Linux archive does not match the release commit')
    approved['linux-x64'] = (commit, expected)
    return approved


def stage(folder, version, approved):
    with tempfile.TemporaryDirectory() as tmp:
        work = Path(tmp)
        args = ['node', str(HERE.parent/'npm/pack.mjs'), '--cdn', '--version', version, '--out', str(work)]
        for platform, exe, data, *_ in native_binaries(folder, version, approved):
            binary = work/(platform + '-' + exe)
            binary.write_bytes(data)
            args.extend(['--frog', f'{platform}={binary}'])
        subprocess.run(args, check=True)
        for obj in work.glob('npm-*.gz'):
            shutil.copyfile(obj, folder/obj.name)
        shutil.copyfile(work/f'froglet-{version}.tgz', folder/'froglet.tgz')
    for installer in ['install.sh', 'install.ps1']:
        shutil.copyfile(HERE/installer, folder/installer)
    (folder/'native.txt').write_bytes(catalog(folder, approved, version))


def verify(folder, version, approved):
    for installer in ['install.sh', 'install.ps1']:
        if (folder/installer).read_bytes() != (HERE/installer).read_bytes():
            raise ValueError('Wrong staged installer: ' + installer)
    if (folder/'native.txt').read_bytes() != catalog(folder, approved, version):
        raise ValueError('Release catalogue differs from staged bytes')
    # Never use a glob for publishing. Only these validated objects belong to the release.
    return ['npm-' + digest(data) + '.gz' for _, _, data, *_ in native_binaries(folder, version, approved)]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('folder', type=Path)
    parser.add_argument('version')
    parser.add_argument('revision')
    parser.add_argument('--check', action='store_true')
    args = parser.parse_args()
    if not re.fullmatch(VERSION, args.version) or not re.fullmatch('[a-f0-9]{40}', args.revision):
        parser.error('Invalid release version or commit')
    approved = approved_archives(args.folder, args.version, args.revision, HERE/'archives.txt')
    if args.check:
        for name in verify(args.folder, args.version, approved):
            print(name)
    else:
        stage(args.folder, args.version, approved)


if __name__ == '__main__':
    main()
