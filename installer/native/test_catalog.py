"""Offline fixtures for the public release catalogue. No installation or network."""
import gzip
import io
import json
from pathlib import Path
import tarfile
import tempfile
import unittest
import zipfile

from catalog import catalog, digest, REQUIRED, TARGETS


def tar(path, files):
    with tarfile.open(path, 'w:gz') as archive:
        for name, data in files.items():
            entry = tarfile.TarInfo(name)
            entry.size = len(data)
            archive.addfile(entry, io.BytesIO(data))


class CatalogTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.folder = folder = Path(directory.name)
        commit = 'a' * 40
        checks, platforms = {}, []
        resources = dict.fromkeys(REQUIRED, b'resource')
        for rid, target in TARGETS.items():
            system, cpu = target.split('-')
            exe = 'frog.exe' if system == 'win32' else 'frog'
            binary = rid.encode()
            files = {**resources, 'bin/' + exe: binary, 'VERSION':
                     f'frog 0.0.2 (native Froglet, zero .NET)\n{commit}\n{rid}\n'.encode()}
            path = folder / (f'frog-{commit}-{rid}' + ('.zip' if system == 'win32' else '.tar.gz'))
            if system == 'win32':
                with zipfile.ZipFile(path, 'w') as archive:
                    for key, data in files.items():
                        archive.writestr(key, data)
            else:
                tar(path, files)
            (folder/f'native-{rid}.txt').write_text(f'{commit} {digest(path.read_bytes())}\n')
            key = 'froglet-' + target
            checks[key] = digest(binary)
            platforms.append(dict(os=system, cpu=cpu, package=key, exe=exe, cdn=True))
            (folder/f'npm-{digest(binary)}.gz').write_bytes(gzip.compress(binary))
        self.files = {'package/' + key: value for key, value in resources.items()}
        for name, value in [('package', dict(version='0.0.2')), ('platforms', platforms), ('checksums', checks)]:
            self.files['package/' + name + '.json'] = json.dumps(value).encode()
        tar(folder/'froglet.tgz', self.files)
        (folder/'install.ps1').write_bytes(b'current\r\n')
        (folder/'install.sh').write_bytes(b'current\n')

    def test_hash_exact_script_bytes(self):
        before = catalog(self.folder)
        self.assertIn((digest(b'current\r\n') + '  install.ps1').encode(), before)
        (self.folder/'install.ps1').write_bytes(b'current\n')
        self.assertNotEqual(catalog(self.folder), before)

    def test_mixed_version(self):
        self.files['package/package.json'] = b'{"version":"0.0.1"}'
        tar(self.folder/'froglet.tgz', self.files)
        with self.assertRaisesRegex(ValueError, 'Version'):
            catalog(self.folder)

    def test_mixed_revision(self):
        (self.folder/'native-win-x64.txt').write_text('b' * 40 + ' 0000')
        with self.assertRaisesRegex(ValueError, 'revisions'):
            catalog(self.folder)

    def test_wrong_archive(self):
        next(self.folder.glob('*.zip')).write_bytes(b'incomplete')
        with self.assertRaisesRegex(ValueError, 'archive hash'):
            catalog(self.folder)

    def test_wrong_download(self):
        next(self.folder.glob('npm-*.gz')).write_bytes(gzip.compress(b'different'))
        with self.assertRaisesRegex(ValueError, 'npm download'):
            catalog(self.folder)


if __name__ == '__main__':
    unittest.main()
