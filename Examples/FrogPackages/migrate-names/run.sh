#!/usr/bin/env bash
# Moves a project from a package's old name to owner.name, offline, on this machine:
#   1. a folder registry gets the old 'text' 0.1.0 and its new home 'alice.text' 0.2.0,
#   2. frog registry move marks 'text' as moved to 'alice.text',
#   3. the app, still written with 'text' in an old froglet.fletproj, installs (with a deprecation note) and runs,
#   4. frog migrate --check fails; frog migrate writes project.pad (the block format, 'alice.text') in place of
#      froglet.fletproj, and rewrites main.flet and the README,
#   5. the app runs again, and frog.lock pins alice.text with no alias left.
# Everything happens in a temporary folder with a private FROG_HOME: these sources and ~/.frog stay untouched.
#
#   Examples/FrogPackages/migrate-names/run.sh
#   KEEP=1 Examples/FrogPackages/migrate-names/run.sh     # keep the temporary folder to look at it
set -euo pipefail

HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO="$(cd "$HERE/../../.." && pwd)"
WORK="$(mktemp -d "${TMPDIR:-/tmp}/frog-migrate.XXXXXX")"
cleanup() { [[ "${KEEP:-0}" == "1" ]] && echo "Kept: $WORK" || rm -rf "$WORK"; }
trap cleanup EXIT

echo "Building frog…"
dotnet build "$REPO/Tools/FrogCli/FrogCli.csproj" -c Debug -p:SkipNativeEngineBuild=true -nologo -v q >/dev/null
FROG="$REPO/Tools/FrogCli/bin/Debug/net10.0/frog"
[[ -x "$FROG" ]] || FROG="$FROG.exe"

export FROG_HOME="$WORK/home"
export FROG_REGISTRY="$WORK/registry"
mkdir -p "$FROG_REGISTRY"

# The same library twice: under its old name, and under its owner (the files are the same, only the name moved).
cp -R "$HERE/../libraries/text" "$WORK/text"
mkdir -p "$WORK/alice-text"
cp "$HERE/owned-text/project.pad" "$WORK/alice-text/"
cp "$HERE/../libraries/text/text.flet" "$WORK/alice-text/"
cp -R "$HERE/app" "$WORK/app"

step() { printf '\n\033[1m$ %s\033[0m\n' "$*"; }

step "frog publish   # text 0.1.0, the old name"
(cd "$WORK/text" && "$FROG" publish --plain)
step "frog publish   # alice.text 0.2.0, its new home"
(cd "$WORK/alice-text" && "$FROG" publish --plain)
step "frog registry move text alice.text"
"$FROG" registry move text alice.text --root "$FROG_REGISTRY" --plain

cd "$WORK/app"
step "frog install   # the app still says 'text'"
"$FROG" install --plain
step "frog run"
"$FROG" run --plain

step "frog migrate --check"
if "$FROG" migrate --check --plain; then
    echo "expected frog migrate --check to fail" >&2
    exit 1
fi
step "frog migrate"
"$FROG" migrate --plain

step "cat project.pad main.flet"
if [[ -e froglet.fletproj ]]; then
    echo "frog migrate left froglet.fletproj behind" >&2
    exit 1
fi
cat project.pad
grep -q 'alice.text = "^0.2"' project.pad || { echo "project.pad does not depend on alice.text" >&2; exit 1; }
grep '^import' main.flet
step "frog run"
"$FROG" run --plain
if grep -q '"aliases"' frog.lock; then
    echo "frog.lock still records an old name" >&2
    exit 1
fi
echo
echo "frog.lock pins alice.text, and nothing in the project says 'text' any more."
