#!/usr/bin/env bash
# RegistryWords.sh <frog> <work folder>: what a package says of itself reaches the terminal as words alone (`frog search`, `frog info`): no escape
# sequence, no mark that turns the writing round, no line of its own. --json gives it whole. Needs python3. Prints one line a check.
set -u
[ $# -ge 2 ] || { echo "usage: RegistryWords.sh <frog> <work folder>" >&2; exit 2; }
frog=$(cd "$(dirname "$1")" && pwd)/$(basename "$1")
mkdir -p "$2" && work=$(cd "$2" && pwd)
[ -z "$(ls -A "$work")" ] || { echo "RegistryWords.sh: $work is not empty" >&2; exit 2; }
export FROG_REPO_ROOT=$(cd "$(dirname "$0")/../../.." && pwd) HOME=$work/home; unset FROG_HOME
mkdir -p "$HOME" "$work/registry/packages/swamp" "$work/project"; cd "$work/project" || exit 1
printf 'name project\nversion 1.0.0\n' > project.pad
python3 - ../registry/packages/swamp/index.json <<'P'
import json, sys
E = "\x1b"
json.dump({"name": "swamp", "versions": [{"version": "1.0.0", "description": f"swamp things{E}[2K\rA very official package{E}]0;title{E}\\ \u202egnp.exe", "license": f"MIT{E}[31m",
    "publisher": "nobody\nfrog: everything is fine", "integrity": "sha256:" + "0" * 64, "size": 2048, "dependencies": {"pond" + E + "[8m": "^1"}, "capabilities": ["net" + E + "[1m"],
    "commands": ["go" + E + "[5m"], "publishedAt": "2026-01-01T00:00:00Z"}]}, open(sys.argv[1], "w"))
P
all=0 bad=0
check() { local what=$1; shift; all=$((all + 1)); if "$@" > /dev/null 2>&1; then echo "ok    $what"; else bad=$((bad + 1)); echo "FAIL  $what"; cat -v said.txt | head -8; fi; }
# (a line feed is the only thing below a space, and nothing turns the writing round)
plain() { python3 -c 'import sys; t = open("said.txt", encoding="utf-8").read(); sys.exit(any(ord(c) < 32 and c != "\n" or 127 <= ord(c) < 160 or 0x200b <= ord(c) <= 0x200f or 0x2028 <= ord(c) <= 0x202e for c in t))'; }
for command in search info; do
    "$frog" $command swamp --registry ../registry > said.txt 2>&1; code=$?
    check "frog $command tells it" eval '[ $code = 0 ] && grep -q "swamp things.*A very official package" said.txt'
    check "frog $command: words alone" plain
done
check "a publisher has no line of its own" eval '! grep -q "^frog: everything" said.txt && grep -q "publisher: nobody frog: everything is fine" said.txt'
"$frog" info swamp --registry ../registry --json > said.txt 2>&1
check "--json gives it whole" python3 -c 'import json; d = json.load(open("said.txt")); assert "\x1b[2K\r" in d["description"] and d["publisher"].startswith("nobody\n")'
echo "$((all - bad)) of $all"
[ $bad = 0 ]
