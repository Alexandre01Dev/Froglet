#!/usr/bin/env bash
# ArchiveLimits.sh <frog> <work folder>: an archive is unpacked within its limits (unpackPackage of Cli/RegistryInstall.flet, that `frog install`,
# `frog extension install` and `frog tool install` share): 10,000 files, 128 MB as they are written, 32 folders deep; and what does not hold them leaves nothing.
# Needs python3. Prints one line a check.
set -u
[ $# -ge 2 ] || { echo "usage: ArchiveLimits.sh <frog> <work folder>" >&2; exit 2; }
frog=$(cd "$(dirname "$1")" && pwd)/$(basename "$1")
mkdir -p "$2" && work=$(cd "$2" && pwd)
[ -z "$(ls -A "$work")" ] || { echo "ArchiveLimits.sh: $work is not empty" >&2; exit 2; }
export FROG_REPO_ROOT=$(cd "$(dirname "$0")/../../.." && pwd) HOME=$work/home TMPDIR=$work/tmp; unset FROG_HOME
mkdir -p "$HOME" "$TMPDIR"; cd "$work" || exit 1
cat > make.py <<'P'
"""make.py <file> <id> <case>: an extension whose archive is written by hand, its entries free to say what they like."""
import json, os, struct, sys, zlib
file, id, case = sys.argv[1:]; body, central, count = b"", b"", 0
def add(name, data, packed=None, size=None, method=0, at=None):
    """An entry; `at`: where another's bytes begin, which it says are its own."""
    global body, central, count
    name = name.encode(); raw = zlib.compressobj(9, 8, -15); squeezed = raw.compress(data) + raw.flush() if method == 8 else data
    packed = len(squeezed) if packed is None else packed; size = len(data) if size is None else size; offset = len(body) if at is None else at
    if at is None: body += struct.pack("<4sHHHHHIIIHH", b"PK\3\4", 20, 0, method, 0, 0x5c21, 0, packed, size, len(name), 0) + name + squeezed
    central += struct.pack("<4sHHHHHHIIIHHHHHII", b"PK\1\2", 20, 20, 0, method, 0, 0x5c21, 0, packed, size, len(name), 0, 0, 0, 0, 0, offset) + name; count += 1
add("frog-extension.json", json.dumps({"format": 1, "id": id, "name": "Acme", "publisher": "Acme Ltd", "version": "1.0.0"}).encode())
M = 1 << 20
if case == "plain": add("notes/one.txt", b"one"); add("notes/two.txt", b"two" * 1000, method=8)
if case == "says-less":
    at = len(body); add("000.bin", os.urandom(M), size=0)
    for k in range(1, 40): add(f"{k:03}.bin", b"", packed=M, size=0, at=at)
if case == "shared":
    at = len(body); add("000.bin", os.urandom(M))
    for k in range(1, 200): add(f"{k:03}.bin", b"", packed=M, size=M, at=at)
if case == "zeros":
    for k in range(3): add(f"{k}.bin", bytes(60 * M), method=8)
if case == "says-more": add("a.bin", b"12345", size=9)
if case == "many":
    for k in range(10001): add(f"{k}.txt", b"")
if case == "deep": add("/".join(["a"] * 40) + "/b.txt", b"x")
open(file, "wb").write(body + central + struct.pack("<4sHHHHIIH", b"PK\5\6", 0, 0, count, count, len(central), len(body), 0))
P
all=0 bad=0
check() { local what=$1; shift; all=$((all + 1)); if "$@" > /dev/null 2>&1; then echo "ok    $what"; else bad=$((bad + 1)); echo "FAIL  $what"; head -4 said.txt; fi; }
python3 make.py plain.frogpkg plain plain; "$frog" extension install plain.frogpkg --yes > said.txt 2>&1; code=$?
check "an ordinary archive is unpacked" eval '[ $code = 0 ] && [ "$(cat home/.frog/extensions/plain/notes/one.txt)" = one ] && [ "$(wc -c < home/.frog/extensions/plain/notes/two.txt)" -eq 3000 ]'
for case in says-less says-more shared zeros many deep; do
    python3 make.py $case.frogpkg $case $case; "$frog" extension install $case.frogpkg --yes > said.txt 2>&1; code=$?
    check "refused, and nothing of it stays: $case" eval '[ $code != 0 ] && [ ! -e "home/.frog/extensions/$case" ] && [ -z "$(ls -A tmp)" ]'
done
echo "$((all - bad)) of $all"
[ $bad = 0 ]
