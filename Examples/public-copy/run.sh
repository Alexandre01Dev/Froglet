#!/usr/bin/env bash
# The public copy on a small repository (Tools/PublicCopy/README.md, "Example"): fixture/ holds one file of each kind
# the copy keeps or leaves out. This makes a git repository of it in a folder under /tmp, runs
# Tools/PublicCopy/public-copy.sh on it, and prints the copy's files and the report without its lines that change
# from one machine to another (paths, hashes, run time). expected-output.txt holds what it prints.
#
#   FROG=<Froglet-written frog> bash Examples/public-copy/run.sh [<empty folder>]
set -eu
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../.." && pwd)
work=${1:-$(mktemp -d /tmp/public-copy-example.XXXXXX)}
mkdir -p "$work"
work=$(cd "$work" && pwd)
[ -z "$(ls -A "$work")" ] || { echo "run.sh: '$work' is not empty" >&2; exit 64; }
mkdir "$work/repo"
cp -R "$here/fixture/." "$work/repo/"
(
    cd "$work/repo"
    git -c init.defaultBranch=main init -q
    git add -A
    GIT_AUTHOR_DATE=2026-12-19T00:00:00Z GIT_COMMITTER_DATE=2026-12-19T00:00:00Z \
        git -c user.name=example -c user.email=example@localhost commit -q -m "The example repository of the public copy."
)
bash "$root/Tools/PublicCopy/public-copy.sh" --repo "$work/repo" --out "$work/copy" --work "$work/work" > "$work/run.log"
echo "Files in the copy:"
(cd "$work/copy" && find . -type f | sed 's|^\./|  |' | LC_ALL=C sort)
echo
sed -n '/^Files in the copy/,$p' "$work/copy.report.txt"
