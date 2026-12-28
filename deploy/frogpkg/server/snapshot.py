"""Online backup and offline verification for frogpkg's SQLite and FileBlobStore profile."""
import contextlib
import datetime
import fcntl
import hashlib
import os
from pathlib import Path
import re
import shutil
import sqlite3
import sys
import tempfile
import time

def digest(file):
    h = hashlib.sha256()
    with file.open('rb') as f:
        for chunk in iter(lambda: f.read(1024 * 1024), b''):
            h.update(chunk)
    return h.hexdigest()

def readonly(path, frozen=False):
    uri = path.resolve().as_uri() + '?mode=ro' + ('&immutable=1' if frozen else '')
    return contextlib.closing(sqlite3.connect(uri, uri=True, timeout=15))

def check_archives(data):
    with readonly(data / 'registry.db', True) as db:
        if db.execute('pragma integrity_check').fetchall() != [('ok',)]:
            raise ValueError('SQLite integrity check failed')
        if db.execute('pragma foreign_key_check').fetchone():
            raise ValueError('Inconsistent SQLite foreign keys')
        count = 0
        for integrity, size in db.execute('select integrity,size from versions'):
            if not re.fullmatch('sha256:[0-9a-f]{64}', integrity):
                raise ValueError('Unexpected archive digest')
            sha = integrity[7:]
            # RegistryService.ArchiveKey and FileBlobStore.PathOf
            key = f'archives/sha256/{sha[:2]}/{sha}.zip'
            name = hashlib.sha256(key.encode()).hexdigest()
            file = data / 'blobs' / name[:2] / (name + '.blob')
            if file.stat().st_size != size or digest(file) != sha:
                raise ValueError('Archive differs from the registry ' + sha)
            count += 1
        return count

def manifest(data):
    paths = [data / 'registry.db', *sorted((data / 'blobs').glob('*/*.blob'))]
    return ''.join(f'{digest(path)}  {path.relative_to(data)}\n' for path in paths)

def verify(data):
    if not (data / 'blobs').is_dir() or manifest(data) != (data / 'SHA256SUMS').read_text():
        raise ValueError('Snapshot does not match its inventory')
    return check_archives(data)

def snapshot(src, backups, keep=0):
    if not (src / 'blobs').is_dir():
        raise ValueError('Missing blob directory')
    backups.mkdir(mode=0o700, parents=True, exist_ok=True)
    with (backups / '.lock').open('a') as lock:
        fcntl.flock(lock, fcntl.LOCK_EX)
        label = datetime.datetime.now(datetime.timezone.utc).strftime('%Y%m%dT%H%M%S.%fZ')
        with tempfile.TemporaryDirectory(dir=backups) as tmp:
            dst = Path(tmp) / 'data'
            (dst / 'blobs').mkdir(parents=True)
            with readonly(src / 'registry.db') as live, contextlib.closing(sqlite3.connect(dst / 'registry.db')) as copy:
                live.backup(copy, pages=500)
                copy.execute('pragma journal_mode=delete')
            # Only completed blobs. The registry publishes an archive before committing its row.
            for path in (src / 'blobs').glob('*/*.blob'):
                target = dst / path.relative_to(src)
                target.parent.mkdir(exist_ok=True)
                shutil.copyfile(path, target)
            count = check_archives(dst)
            (dst / 'SHA256SUMS').write_text(manifest(dst))
            result = backups / label
            dst.rename(result)
        print(f'Backup {result} verified ({count} versions)', flush=True)
        if keep:
            completed = sorted(d for d in backups.iterdir() if re.fullmatch(r'\d{8}T\d{6}\.\d{6}Z', d.name)
                               and (d / 'SHA256SUMS').is_file())
            for old in completed[:-keep]:
                shutil.rmtree(old)
        return result

def restore(src, new):
    verify(src)
    if new.exists():
        raise ValueError('Restore needs a new, empty destination path')
    new.parent.mkdir(mode=0o700, parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=new.parent) as tmp:
        stage = Path(tmp) / 'restore'
        shutil.copytree(src / 'blobs', stage / 'blobs')
        shutil.copyfile(src / 'registry.db', stage / 'registry.db')
        if manifest(stage) != (src / 'SHA256SUMS').read_text():
            raise ValueError('Restore copy failed verification')
        check_archives(stage)
        stage.rename(new)

if __name__ == '__main__':
    os.umask(0o077)
    if sys.argv[1:] == ['daily']:
        while True:
            snapshot(Path('/data'), Path('/backups'), keep=14)
            time.sleep(86400)
    elif len(sys.argv) == 3 and sys.argv[1] == 'verify':
        print(verify(Path(sys.argv[2])), 'versions verified')
    elif len(sys.argv) == 4 and sys.argv[1] in ('backup', 'restore'):
        (snapshot if sys.argv[1] == 'backup' else restore)(Path(sys.argv[2]), Path(sys.argv[3]))
    else:
        sys.exit('snapshot.py backup DATA DEST | verify SNAPSHOT | restore SNAPSHOT NEW_DATA')
