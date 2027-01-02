#!/usr/bin/env python3
"""Check positive examples over stdio with the server used by VS Code.
python Tools/FrogCliSelfHost/tests/lsp_examples.py path/to/frog --output /tmp/lsp [--lilyframe ../lilyframe --extras]
--extras adds non-runnable examples and unclassified sources for investigation.
For a second pass in a real extension host, npm ci --omit=dev --ignore-scripts in Editors/VSCode,
then add --code path/to/Code.exe (the application binary, not a command shim).
--extension accepts a staged copy of Editors/VSCode with the same dependencies.
No dependencies are installed and no example code runs. Exit 1 for any failed required check.
"""
import argparse
import collections
import concurrent.futures
import csv
import json
import os
from pathlib import Path
import re
import subprocess
import tempfile
import sys
import time

from lsp_client import Client, initialize, read_text, uri_of, utf16_position

ROOT = Path(__file__).resolve().parents[3]
FIELDS = 'group example file required expected line character status errors warnings labels matched member detail ms'.split()


def sources(folder):
    for path in sorted(folder.rglob('*.flet*')):
        if path.suffix in ('.flet', '.fletx') and not any(p in ('.frog', 'out', 'build', 'vendor')
                                                         for p in path.relative_to(folder).parts):
            yield path


def inventory(lilyframe=None, extras=False):
    roots = [(ROOT / 'Site/examples', 'site'), (ROOT / 'Examples', 'examples')]
    if lilyframe:
        roots.append((lilyframe / 'site/documentation/examples', 'lilyframe'))
    for base, group in roots:
        if not base.is_dir():
            raise ValueError(f'No examples under {base}')
        covered = set()
        for manifest in sorted(base.rglob('example.json'), key=lambda p: (-len(p.parts), p)):
            spec = json.loads(manifest.read_text(encoding='utf-8-sig'))
            runnable = spec.get('run', True) is not False
            folder = manifest.parent
            name = folder.relative_to(base).as_posix()
            for source in sources(folder):
                if source in covered:
                    continue
                covered.add(source)
                if spec.get('expectExit', 0) == 0 and (runnable or extras):
                    kind = group if runnable else 'site-skipped'
                    if group == 'lilyframe' and source.name.endswith('.test.flet'):
                        kind = 'lily-test'
                    if group == 'lilyframe' and name == 'server/06-desktop':
                        kind = 'lily-export'
                        demo = lilyframe / 'examples/LilyServerDemo/src' / source.name
                        if demo.is_file() and demo.read_bytes() == source.read_bytes():
                            yield 'lily-demo', name, demo, True
                    yield kind, name, source, runnable
        if group == 'examples' and extras:
            for source in sources(base):
                if source not in covered:
                    yield 'unclassified', source.parent.relative_to(base).as_posix(), source, False


def probe(text):
    """Ask inside the actual code for an in-scope name or keyword, at UTF-16 offsets."""
    found = re.search(r'(?m)^[ \t]*(print)(?=\s*\()', text)
    if found:
        return 'print', utf16_position(text, found.start(1) + 2)
    found = re.search(r'(?m)^[ \t]*(fun|var|class|const|import|include|export|struct|enum|record)\b', text)
    if found:
        return found.group(1), utf16_position(text, found.start(1) + 1)
    return 'fun', {'line': 0, 'character': 0}


def start(frog):
    env = dict(os.environ, FROG_REPO_ROOT=str(ROOT))
    client = Client([str(frog), 'lsp', '--stdio'], str(ROOT), env)
    ready = initialize(client, uri_of(ROOT))
    if not ready.get('result', {}).get('capabilities', {}).get('completionProvider'):
        client.process.kill()
        raise RuntimeError(f'No completion provider: {ready}, {client.stderr[-3:]}')
    client.notify('initialized', {})
    return client


def member_check(client, uri, text, timeout):
    # A controlled edit in an unsaved buffer tests that member completion resolves a receiver,
    # even in examples that contain no existing dot. Do not mix its diagnostics with the original's.
    suffix = '\nclass FrogLspProbe { var probeField: Int = 0; }\nfun probeMembers(value: FrogLspProbe) { value.'
    edited = text + suffix
    client.notify('textDocument/didChange', {'textDocument': {'uri': uri, 'version': 2},
                  'contentChanges': [{'text': edited + 'probeField; }\n'}]})
    answer = client.request('textDocument/completion', {'textDocument': {'uri': uri},
                            'position': utf16_position(edited, len(edited)),
                            'context': {'triggerKind': 2, 'triggerCharacter': '.'}}, timeout=timeout)
    result = answer.get('result') or []
    items = result if isinstance(result, list) else result['items']
    labels = {item['label'] for item in items}
    return 'probeField' in labels and 'print' not in labels


def check(client, item, timeout):
    group, example, path, required = item
    text = read_text(path)
    expected, pos = probe(text)
    uri = uri_of(path)
    doc = {'uri': uri}
    row = dict(group=group, example=example, file=str(path), required=int(required), expected=expected,
               **pos, status='ok', errors=0, warnings=0, labels=0, matched=0, detail='')
    since = client.mark()
    began = time.monotonic()
    try:
        lang = 'fletx' if path.suffix == '.fletx' else 'froglet'
        client.notify('textDocument/didOpen', {'textDocument': dict(doc, languageId=lang, version=1, text=text)})
        diagnostics = client.diagnostics(uri, since, timeout=timeout)
        if diagnostics is None:
            row.update(status='timeout', detail='No diagnostics notification. ' + ' '.join(client.stderr[-2:]))
            return row
        errors = [d for d in diagnostics if d.get('severity', 1) == 1]
        answer = client.request('textDocument/completion', {'textDocument': doc, 'position': pos,
                                'context': {'triggerKind': 1}}, timeout=timeout)
        result = answer.get('result') or []
        items = result if isinstance(result, list) else result['items']
        labels = {item['label'] for item in items}
        reasons = []
        if errors:
            reasons.append('diagnostic')
        if expected not in labels:
            reasons.append('completion')
        detail = ' | '.join(f"{e.get('code', '')} {e['message']}" for e in errors[:3])
        if 'error' in answer:
            detail += ' ' + str(answer['error'])
            reasons.append('rpc-error')
        if expected not in labels:
            detail += ' labels: ' + ', '.join(sorted(labels)[:12])
        row['member'] = int(member_check(client, uri, text, timeout))
        if not row['member']:
            reasons.append('member')
        row.update(status='+'.join(reasons) or 'ok', errors=len(errors),
                   warnings=sum(d.get('severity') == 2 for d in diagnostics), labels=len(labels),
                   matched=int(expected in labels), detail=detail[:600])
    finally:
        client.notify('textDocument/didClose', {'textDocument': doc})
        row['ms'] = round((time.monotonic() - began) * 1000)
    return row


def run_batch(frog, batch, timeout):
    client = None
    rows = []
    try:
        for item in batch:
            if not client or client.ended:
                client = start(frog)
            row = check(client, item, timeout)
            rows.append(row)
            if row['status'] == 'timeout' or 'rpc-error' in row['status']:
                client.process.kill()
                client.process.wait()
                client = None
    finally:
        if client:
            client.stop(timeout=3)
    return rows


def vscode_check(options, rows):
    """Run the same probes via the real extension, using a fresh profile and no installed user extensions."""
    out = options.output.resolve()
    extension = options.extension.resolve()
    if not (extension / 'node_modules/vscode-languageclient').is_dir():
        raise ValueError(f'Run npm ci --omit=dev --ignore-scripts in {extension} before testing the extension.')
    selected = [r for r in rows if r['required'] or r['group'] == 'lily-demo']
    if not selected:
        raise ValueError('No files selected for VS Code.')
    cases, results = out/'cases.json', out/'vscode.jsonl'
    cases.write_text(json.dumps(selected), encoding='utf-8')
    results.write_text('', encoding='utf-8')
    env = dict(os.environ, FROG_REPO_ROOT=str(ROOT), FROGLET_LSP=str(options.frog.resolve()),
               FROGLET_VSCODE_CASES=str(cases), FROGLET_VSCODE_RESULTS=str(results))
    with tempfile.TemporaryDirectory(dir=out, prefix='profile-', ignore_cleanup_errors=True) as name:
        profile = Path(name)
        (profile/'User').mkdir()
        settings = {'telemetry.telemetryLevel': 'off', 'extensions.autoUpdate': False,
                    'extensions.autoCheckUpdates': False, 'update.mode': 'none', 'editor.wordBasedSuggestions': 'off',
                    'workbench.startupEditor': 'none', 'window.restoreWindows': 'none'}
        (profile/'User/settings.json').write_text(json.dumps(settings), encoding='utf-8')
        args = [str(options.code.resolve()), f'--user-data-dir={profile}', f'--extensions-dir={profile}/addons',
                f'--extensionDevelopmentPath={extension}',
                f'--extensionTestsPath={ROOT}/Editors/VSCode/test/lsp-examples.js',
                '--disable-telemetry', '--disable-gpu', '--disable-updates', '--skip-welcome',
                '--skip-release-notes', '--disable-extensions', '--no-cached-data', '--disable-crash-reporter',
                '--disable-backgrounding-occluded-windows', '--new-window']
        info = None
        if os.name == 'nt':
            info = subprocess.STARTUPINFO()
            info.dwFlags |= subprocess.STARTF_USESHOWWINDOW
            info.wShowWindow = subprocess.SW_HIDE
        with (out/'vscode.log').open('w', encoding='utf-8') as log:
            result = subprocess.run(args, env=env, cwd=ROOT, timeout=480, stdout=log, stderr=subprocess.STDOUT,
                                    startupinfo=info)
    records = [json.loads(line) for line in results.read_text(encoding='utf-8').splitlines()]
    print('VS Code', len(records), 'of', len(selected), collections.Counter(r['status'] for r in records))
    if [r['file'] for r in selected] != [r['file'] for r in records]:
        raise RuntimeError(f'Incomplete VS Code run. See {out}/vscode.log')
    return result.returncode != 0 or any(r['status'] != 'ok' for r in records)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('frog', type=Path)
    parser.add_argument('--output', type=Path, required=True)
    parser.add_argument('--lilyframe', type=Path)
    parser.add_argument('--extras', action='store_true')
    parser.add_argument('--jobs', type=int, default=2)
    parser.add_argument('--limit', type=int)
    parser.add_argument('--timeout', type=float, default=20)
    parser.add_argument('--code', type=Path)
    parser.add_argument('--extension', type=Path, default=ROOT/'Editors/VSCode')
    options = parser.parse_args()
    options.output.mkdir(parents=True, exist_ok=True)
    items = list(inventory(options.lilyframe.resolve() if options.lilyframe else None, options.extras))[:options.limit]
    if not items:
        parser.error('No examples selected.')
    print('Sources', collections.Counter(item[0] for item in items), flush=True)
    batches = [items[i:i + 50] for i in range(0, len(items), 50)]
    counts = collections.Counter()
    failures = 0
    rows = []
    with (options.output / 'lsp.csv').open('w', encoding='utf-8-sig', newline='') as stream:
        writer = csv.DictWriter(stream, FIELDS)
        writer.writeheader()
        with concurrent.futures.ThreadPoolExecutor(options.jobs) as pool:
            jobs = [pool.submit(run_batch, options.frog.resolve(), batch, options.timeout) for batch in batches]
            for job in concurrent.futures.as_completed(jobs):
                for row in job.result():
                    rows.append(row)
                    writer.writerow(row)
                    counts[row['status']] += 1
                    failures += row['required'] and row['status'] != 'ok'
                stream.flush()
                print(sum(counts.values()), 'of', len(items), dict(counts), flush=True)
    print(f'{failures} required checks failed.', flush=True)
    host_failed = bool(options.code) and vscode_check(options, sorted(rows, key=lambda row: row['file']))
    return int(failures != 0 or host_failed)


if __name__ == '__main__':
    sys.exit(main())
