"""Select a release only for a native tag or the dedicated 0.0.2-c staging branch."""
import re
import subprocess
import sys

from catalog import TARGETS, VERSION
from npm_release import HERE, external_pins

VERSION_AUTO = '0.0.2-c'
AUTO = 'refs/heads/release/native-v' + VERSION_AUTO
TAG = 'refs/tags/frog-native-v'


def plan(ref, listing, source, changed):
    tagged = ref.startswith(TAG)
    if not tagged and (ref != AUTO or not changed):
        return ''
    version = ref[len(TAG):] if tagged else VERSION_AUTO
    declared = re.search(r'export fun frogRelease\(\): String\s*\{\s*return "([^"]+)";', source)
    if not re.fullmatch(VERSION, version) or not declared or declared[1] != version:
        raise ValueError('Release ref does not match frogRelease()')
    pins = external_pins(version, listing)
    missing = sorted(set(TARGETS) - {'linux-x64'} - set(pins))
    if missing:
        message = 'Waiting for verified archives: ' + ', '.join(missing)
        if tagged:
            raise ValueError(message)
        print(message, file=sys.stderr)
        return ''
    return version


def current_rows(text):
    return sorted(line.split() for line in text.splitlines() if line.split()[:1] == [VERSION_AUTO])


def main():
    ref = sys.argv[1]
    listing = HERE/'archives.txt'
    changed = False
    if ref == AUTO:
        # A comment, a reordered list or another version must not republish a release.
        previous = subprocess.check_output(['git', 'show', 'HEAD^1:installer/native/archives.txt'], encoding='utf-8')
        changed = current_rows(previous) != current_rows(listing.read_text(encoding='utf-8'))
    source = (HERE.parents[1]/'Tools/FrogCliSelfHost/src/Cli/Said.flet').read_text(encoding='utf-8')
    print(plan(ref, listing, source, changed))


if __name__ == '__main__':
    main()
