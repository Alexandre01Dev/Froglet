#!/usr/bin/env python3
"""Read-only public checks, or an end-to-end rehearsal on disposable local stores."""
import contextlib
import json
import os
import re
from pathlib import Path
import socket
import subprocess as sp
import sys
import tempfile
import time
import urllib.error
import urllib.request
from urllib.parse import urlparse

ROOT = Path(__file__).resolve().parent
def require(test, message):
    if not test:
        raise RuntimeError(message)

def read(base, path, status=200):
    try:
        with urllib.request.urlopen(base + path, timeout=15) as result:
            require(result.status == status and result.url == base + path, 'Unexpected response for ' + path)
            return result.read()
    except urllib.error.HTTPError as error:
        if error.code == status:
            return error.read()
        raise

def retry(probe, seconds=60):
    deadline = time.monotonic() + seconds
    while True:
        try:
            return probe()
        except (OSError, urllib.error.URLError):
            if time.monotonic() >= deadline:
                raise
            time.sleep(1)

def public(base):
    require(read(base, '/healthz') == b'ok', 'Health check failed')
    schema = read(base, '/readyz').decode()
    require(schema.startswith('ok schema '), 'Not ready')
    info = json.loads(read(base, '/.well-known/frogpkg.json'))
    require(info['name'] == 'frogpkg' and info['private'] is False, 'Expected a public registry')
    for path in ('/', '/login', '/search?q=std', '/bundled'):
        require(b'frogpkg' in read(base, path).lower(), 'Unexpected page ' + path)
    read(base, '/register', 404)
    print(f'{base} · {schema} · home, login, search, bundled, public reads and closed registration OK', flush=True)

@contextlib.contextmanager
def serve(env, data, tmp):
    with socket.socket() as sock:
        sock.bind(('127.0.0.1', 0))
        port = sock.getsockname()[1]
    base = f'http://127.0.0.1:{port}'
    env.update(FROGPKG_DB='sqlite:' + str(data / 'registry.db'), FROGPKG_BLOBS='file:' + str(data / 'blobs'),
               FROGPKG_PUBLIC_URL=base+'/', FROGPKG_PORT=str(port), FROGPKG_HOST='127.0.0.1',
               FROGPKG_OPEN_REGISTRATION='0', FROGPKG_PRIVATE='0', FROGPKG_NO_MIRROR='1', FROG_REGISTRY=base)
    with (tmp / 'service.log').open('w+') as log:
        proc = sp.Popen(['dotnet', ROOT / 'server/frogpkg.dll', 'serve'], env=env, cwd=tmp, stdout=log, stderr=sp.STDOUT)
        try:
            def ready():
                require(proc.poll() is None, 'Server exited during startup')
                return read(base, '/readyz')
            retry(ready)
            public(base)
            yield base
        except Exception:
            log.seek(0)
            summary = sorted(set(re.findall(r"\b([A-Za-z0-9_.]+Exception)\b", log.read())))
            if summary:
                print("Service error classes:", ", ".join(summary), file=sys.stderr)
            raise
        finally:
            proc.terminate()
            try:
                proc.wait(timeout=15)
            except sp.TimeoutExpired:
                proc.kill()
                proc.wait()

def rehearsal(tmp):
    import snapshot, example, essai
    env = {k:v for k,v in os.environ.items() if not k.startswith(('FROG_', 'FROGPKG_', 'ASPNETCORE_'))}
    env.update(HOME=str(tmp), FROG_HOME=str(tmp / 'publisher'), DOTNET_CLI_TELEMETRY_OPTOUT='1',
               NO_PROXY='localhost,127.0.0.1', no_proxy='localhost,127.0.0.1')
    data = tmp / 'data'
    data.mkdir()
    example.create('alice', tmp / 'example')
    app = tmp / 'example/weather'
    def run(folder, *args, admin=False):
        command = ['dotnet', ROOT / ('server/frogpkg.dll' if admin else 'client/frog.dll'), *args]
        return sp.check_output(command, cwd=folder, env=env, timeout=80, text=True).strip()
    with serve(env, data, tmp) as base:
        run(tmp, 'admin', 'user', 'add', 'alice', admin=True)
        env['FROG_TOKEN'] = run(tmp, 'admin', 'token', 'add', 'alice', '--scopes', 'publish,keys', '--packages', 'alice.*', '--days', '1', admin=True)
        signer = essai.run_example("publier", base, "alice", tmp / "publisher", env["FROG_TOKEN"])
        require(essai.existing(base, "alice.json", "1.0.0", signer), "Missing signed JSON index")
        require(essai.existing(base, "alice.text", "0.1.0", signer), "Missing signed text index")
        print('Two signed packages published and indexed', flush=True)
        env.pop('FROG_TOKEN')
        env['FROG_HOME'] = str(tmp / 'reader')
        require(b'signature valid' in read(base, '/packages/alice.json'), 'Package signature missing')
        require(b'json.quote' in retry(lambda: read(base, '/docs/alice.json/1.0.0/api/alice.json')), 'Missing API')
        require(b'json' in read(base, '/api/v2/search?q=json'), 'Missing package in search')
        run(app, 'install', '--allow-new', '--plain')
        essai.validate_lock(app / "frog.lock", "alice", signer)
        require('Lyon' in run(app, 'run', '--plain'), 'Unexpected program output')
        print('Anonymous install, lock, search, docs, run OK', flush=True)
        snap = snapshot.snapshot(data, tmp / 'backups')
        require(snapshot.verify(snap) == 2, 'Missing versions in backup')
    restored = tmp / 'restored'
    snapshot.restore(snap, restored)
    with serve(env, restored, tmp) as base:
        for name, version in (('text', '0.1.0'), ('json', '1.0.0')):
            require(read(base, f'/v1/packages/alice.{name}/{version}.zip').startswith(b'PK'), 'Missing archive')
        require(b'json.quote' in read(base, '/docs/alice.json/1.0.0/api/alice.json'), 'Missing restored docs')
        essai.run_example("lire", base, "alice", tmp / "guest", signer=signer)
        print('Restart from restored database and both archives OK', flush=True)

if __name__ == '__main__':
    if len(sys.argv) == 2 and sys.argv[1] == 'local':
        os.umask(0o077)
        with tempfile.TemporaryDirectory() as temp:
            rehearsal(Path(temp))
    elif len(sys.argv) == 2 and urlparse(sys.argv[1]).scheme == 'https':
        public(sys.argv[1].rstrip('/'))
    else:
        sys.exit('python3 check.py local | https://YOUR-DOMAIN')
