"""Build or verify native.txt from one fully staged, offline CDN release.

Stage the five archives, native-<rid>.txt files, final install.sh and install.ps1,
froglet.tgz (pack.mjs --cdn) and npm-<hash>.gz files together. Run
python installer/native/catalog.py DIST before uploading. Check the downloaded
release with the same command and --check, without executing any installer.
"""
import argparse
import gzip
import hashlib
import json
from pathlib import Path
import re
import tarfile
import zipfile

BASE = 'https://get.froglet.run'
TARGETS = {'osx-arm64': 'darwin-arm64', 'osx-x64': 'darwin-x64',
           'linux-x64': 'linux-x64', 'linux-arm64': 'linux-arm64', 'win-x64': 'win32-x64'}
REQUIRED = ['Bundled/std.core/project.pad', 'languages/dialogue/language.json',
            'languages/dialogue/dialogue.fgram', 'languages/dialogue/runtime/dialogue.flet']


def digest(data):
    return hashlib.sha256(data).hexdigest()


VERSION = r'\d+\.\d+\.\d+(?:-[a-z0-9]+(?:[.-][a-z0-9]+)*)?'


def native_binaries(folder, version, approved=None):
    revision = None
    for rid, platform in TARGETS.items():
        channel = f'native-{rid}.txt'
        commit, expected = (folder/channel).read_text().split()
        if not re.fullmatch('[a-f0-9]{40}', commit) or (not approved and revision and revision != commit):
            raise ValueError('Mixed or invalid revisions in ' + channel)
        if approved and approved[rid] != (commit, expected):
            raise ValueError('Unapproved archive in ' + channel)
        revision = commit
        windows = rid.startswith('win-')
        name = f'frog-{commit}-{rid}' + ('.zip' if windows else '.tar.gz')
        path = folder/name
        if digest(path.read_bytes()) != expected:
            raise ValueError('Wrong archive hash: ' + name)
        exe = 'frog.exe' if windows else 'frog'
        with (zipfile.ZipFile(path) if windows else tarfile.open(path, 'r:gz')) as archive:
            def contents(key):
                return archive.read(key) if windows else archive.extractfile(key).read()
            metadata = contents('VERSION').decode().splitlines()
            if metadata != [f'frog {version} (native Froglet, zero .NET)', commit, rid]:
                raise ValueError('Version or target mismatch: ' + name)
            for item in REQUIRED:
                if not contents(item):
                    raise ValueError('Empty native resource: ' + item)
            binary = contents('bin/' + exe)
        if not binary:
            raise ValueError('Empty executable: ' + name)
        yield platform, exe, binary, rid, channel, expected, name


def catalog(folder, approved=None, release=None):
    with tarfile.open(folder/'froglet.tgz', 'r:gz') as package:
        def read(name):
            return package.extractfile('package/' + name).read()
        meta = json.loads(read('package.json'))
        if meta.get('name') != 'froglet':
            raise ValueError('Unexpected npm package')
        version = meta['version']
        if not re.fullmatch(VERSION, version) or (release and version != release):
            raise ValueError('Invalid npm version')
        checks = json.loads(read('checksums.json'))
        platforms = json.loads(read('platforms.json'))
        if len(platforms) != len(TARGETS) or set(checks) != {'froglet-' + p for p in TARGETS.values()}:
            raise ValueError('Expected exactly five npm platforms')
        for item in REQUIRED + ['bin/frog.js', 'bin/download.js', 'bin/upgrade.js']:
            if not read(item):
                raise ValueError('Empty npm resource: ' + item)
    lines = [f'Frog CLI | Native Froglet {version}', 'https://froglet.run/en/install',
             'https://froglet.run/fr/install', '', f'Release {version} | SHA-256']
    for name in ['froglet.tgz', 'install.sh', 'install.ps1']:
        data = (folder/name).read_bytes()
        if not data:
            raise ValueError('Empty ' + name)
        lines.append(f'{digest(data)}  {name}')
    for platform, exe, data, rid, channel, expected, name in native_binaries(folder, version, approved):
        binary = digest(data)
        key = 'froglet-' + platform
        rows = [p for p in platforms if p['os'] + '-' + p['cpu'] == platform]
        if (len(rows) != 1 or rows[0]['package'] != key or rows[0]['exe'] != exe or
                not rows[0].get('cdn') or checks.get(key) != binary):
            raise ValueError('npm binary mismatch: ' + key)
        with gzip.open(folder/f'npm-{binary}.gz') as stream:
            if digest(stream.read()) != binary:
                raise ValueError('Wrong npm download: ' + key)
        lines.extend(['', rid, f'{BASE}/{channel}', f'{expected}  {name}', f'{BASE}/{name}'])
    return ('\n'.join(lines) + '\n').encode()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('folder', type=Path)
    parser.add_argument('--check', action='store_true')
    args = parser.parse_args()
    data = catalog(args.folder)
    output = args.folder/'native.txt'
    if args.check:
        if data != output.read_bytes():
            raise SystemExit('native.txt differs from the staged release')
    else:
        output.write_bytes(data)


if __name__ == '__main__':
    main()
