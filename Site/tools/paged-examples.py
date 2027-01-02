"""Prepare independent local copies of the nine storage examples, without a registry."""
import argparse
from pathlib import Path
import re
import shutil
import subprocess


root = Path(__file__).resolve().parents[2]
groups = ['notes/caching', 'notes/paged-data', 'perf/paged-collections']
libraries = ['block_storage', 'bounded_cache', 'append_log', 'paged_list', 'paged_queue',
             'paged_map', 'byte_buffer', 'lz4_block']
dependency = re.compile(r'\b(' + '|'.join(libraries) + r')\s*=\s*"\^([\d.]+)"')


def local(match):
    name, version = match.groups()
    package = (root/'Packages'/name/'project.pad').read_text(encoding='utf-8')
    if not re.search(r'\bversion\s*=\s*"' + re.escape(version) + '"', package):
        raise ValueError(f'Check version of {name} in the example and its package')
    return name + ' { path = "../' + name + '" }'


def copy(source, folder):
    target = folder/source.name
    shutil.copytree(source, target, ignore=shutil.ignore_patterns('build', '.frog', 'frog.lock'))
    pad = target/'project.pad'
    text = dependency.sub(local, pad.read_text(encoding='utf-8'))
    pad.write_text(text, encoding='utf-8')
    return target


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('folder', type=Path, help='new directory for the examples and their local dependencies')
    parser.add_argument('--check', metavar='FROG', help='also install, check and run each copy with this frog')
    options = parser.parse_args()
    options.folder.mkdir(parents=True)
    for name in libraries:
        copy(root/'Packages'/name, options.folder)
    for group in groups:
        for pad in sorted((root/'Site/examples'/group).glob('*/project.pad')):
            target = copy(pad.parent, options.folder)
            if options.check:
                for args in [['install'], ['check', '--no-fix', 'main.flet'], ['run', 'main.flet']]:
                    result = subprocess.run([options.check, *args], cwd=target, encoding='utf-8',
                                            capture_output=True, timeout=120)
                    if result.returncode:
                        raise SystemExit(f'{target.name}: {result.stdout}\n{result.stderr}')
                expected = (target/'expected.txt').read_text(encoding='utf-8')
                if result.stdout.splitlines() != expected.splitlines():
                    raise SystemExit(f'{target.name}: expected {expected!r}, got {result.stdout!r}')
                print('PASS', group, target.name, flush=True)


if __name__ == '__main__':
    main()
