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
from release_plan import plan, AUTO, TAG, current_rows
from npm_release import approved_archives, verify, HERE


def tar(path, files):
    with tarfile.open(path, 'w:gz') as archive:
        for name, data in files.items():
            entry = tarfile.TarInfo(name)
            entry.size = len(data)
            archive.addfile(entry, io.BytesIO(data))


class CatalogTests(unittest.TestCase):
    def setUp(self):
        self.fixture("0.0.2")

    def fixture(self, version):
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
                     f'frog {version} (native Froglet, zero .NET)\n{commit}\n{rid}\n'.encode()}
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
        for script in ('frog.js', 'upgrade.js', 'download.js'):
            self.files['package/bin/' + script] = b'launcher'
        for name, value in [('package', dict(name='froglet', version=version)), ('platforms', platforms), ('checksums', checks)]:
            self.files['package/' + name + '.json'] = json.dumps(value).encode()
        tar(folder/'froglet.tgz', self.files)
        (folder/'install.ps1').write_bytes(b'current\r\n')
        (folder/'install.sh').write_bytes(b'current\n')

    def pins(self, version):
        listing = self.folder/'archives.txt'
        listing.write_text(''.join(f'{version} {rid} ' + (self.folder/f'native-{rid}.txt').read_text()
                                   for rid in TARGETS if rid != 'linux-x64'))
        return listing

    def test_auto_release_only_from_dedicated_manifest_commit(self):
        source = 'export fun frogRelease(): String { return "0.0.2-c"; }'
        pins = self.pins('0.0.2-c')
        self.assertEqual(plan(AUTO, pins, source, True), '0.0.2-c')
        self.assertEqual(plan(TAG + '0.0.2-c', pins, source, False), '0.0.2-c')
        self.assertFalse(plan(AUTO, pins, source, False))
        for ref in ('refs/heads/main', 'refs/heads/release/native-v0.0.2',
                    'refs/heads/release/native-v0.0.2-b', 'refs/heads/release/native-froglet-20261230'):
            self.assertFalse(plan(ref, pins, source, True))
        with self.assertRaisesRegex(ValueError, 'does not match'):
            plan(TAG + '0.0.2', pins, source, True)

    def test_only_new_pins_can_trigger_a_release(self):
        text = self.pins('0.0.2-c').read_text()
        self.assertNotEqual(current_rows(''), current_rows(text))
        reordered = '\n'.join(reversed(text.splitlines()))
        self.assertEqual(current_rows(text), current_rows('# note\n0.0.2 osx-x64 old old\n' + reordered))

    def test_auto_release_waits_for_matching_external_builds(self):
        source = 'export fun frogRelease(): String { return "0.0.2-c"; }'
        self.assertFalse(plan(AUTO, self.pins('0.0.2'), source, True))
        self.assertFalse(plan(AUTO, self.pins('0.0.2-b'), source, True))
        pins = self.pins('0.0.2-c')
        complete = pins.read_text()
        for line in complete.splitlines(keepends=True):
            pins.write_text(complete.replace(line, ''))
            self.assertFalse(plan(AUTO, pins, source, True))
            with self.assertRaisesRegex(ValueError, 'Waiting'):
                plan(TAG + '0.0.2-c', pins, source, True)
        pins.write_text(complete + complete)
        with self.assertRaisesRegex(ValueError, 'duplicate'):
            plan(AUTO, pins, source, True)
        pins.write_text(complete.replace(complete.split()[3], 'bad'))
        with self.assertRaisesRegex(ValueError, 'checksum'):
            plan(AUTO, pins, source, True)

    def test_prerelease_readback(self):
        version = '0.0.2-c'
        self.fixture(version)
        approved = approved_archives(self.folder, version, 'a'*40, self.pins(version))
        for name in ['install.sh', 'install.ps1']:
            (self.folder/name).write_bytes((HERE/name).read_bytes())
        (self.folder/'native.txt').write_bytes(catalog(self.folder, approved, version))
        self.assertEqual(len(verify(self.folder, version, approved)), 5)
        (self.folder/'native.txt').write_bytes(b'stale')
        with self.assertRaisesRegex(ValueError, 'catalogue'):
            verify(self.folder, version, approved)

    def test_missing_target_stops_publication(self):
        listing = self.pins('0.0.2')
        listing.write_text('\n'.join(line for line in listing.read_text().splitlines() if 'win-x64' not in line))
        with self.assertRaisesRegex(ValueError, 'win-x64'):
            approved_archives(self.folder, '0.0.2', 'a'*40, listing)

    def test_unapproved_build(self):
        approved = approved_archives(self.folder, '0.0.2', 'a'*40, self.pins('0.0.2'))
        approved['win-x64'] = ('a'*40, 'b'*64)
        with self.assertRaisesRegex(ValueError, 'Unapproved'):
            catalog(self.folder, approved, '0.0.2')

    def test_missing_launcher(self):
        del self.files['package/bin/upgrade.js']
        tar(self.folder/'froglet.tgz', self.files)
        with self.assertRaises(KeyError):
            catalog(self.folder)

    def test_hash_exact_script_bytes(self):
        before = catalog(self.folder)
        self.assertIn((digest(b'current\r\n') + '  install.ps1').encode(), before)
        (self.folder/'install.ps1').write_bytes(b'current\n')
        self.assertNotEqual(catalog(self.folder), before)

    def test_mixed_version(self):
        self.files['package/package.json'] = b'{"name":"froglet","version":"0.0.1"}'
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
