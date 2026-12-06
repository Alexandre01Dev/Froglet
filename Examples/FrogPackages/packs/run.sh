#!/usr/bin/env bash
# A pack, offline, on this machine:
#   1. a folder registry gets four libraries: demo.words, demo.count, demo.letters, and demo.banner (which uses
#      demo.letters inside),
#   2. frog publish sends the pack demo.toolkit, which brings demo.words, demo.banner and demo.count: the registry
#      checks they are published, resolve together and stay within the pack's capabilities line,
#   3. the app adds the pack in one line, installs (frog says what the pack brings), lists and runs.
# Everything happens in a temporary folder with a private FROG_HOME: these sources and ~/.frog stay untouched.
#
#   Examples/FrogPackages/packs/run.sh
#   KEEP=1 Examples/FrogPackages/packs/run.sh     # keep the temporary folder to look at it
set -euo pipefail

HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO="$(cd "$HERE/../../.." && pwd)"
WORK="$(mktemp -d "${TMPDIR:-/tmp}/frog-packs.XXXXXX")"
cleanup() { [[ "${KEEP:-0}" == "1" ]] && echo "Kept: $WORK" || rm -rf "$WORK"; }
trap cleanup EXIT

echo "Building frog…"
dotnet build "$REPO/Tools/FrogCli/FrogCli.csproj" -c Debug -p:SkipNativeEngineBuild=true -nologo -v q >/dev/null
FROG="$REPO/Tools/FrogCli/bin/Debug/net10.0/frog"
[[ -x "$FROG" ]] || FROG="$FROG.exe"

export FROG_HOME="$WORK/home"
export FROG_REGISTRY="$WORK/registry"
mkdir -p "$FROG_REGISTRY"
cp -R "$HERE/libraries" "$HERE/toolkit" "$HERE/app" "$WORK/"

step() { printf '\n\033[1m$ %s\033[0m\n' "$*"; }

for library in words count letters banner; do
    step "frog publish   # demo.$library"
    (cd "$WORK/libraries/$library" && "$FROG" install --plain && "$FROG" publish --plain)
done

cd "$WORK/toolkit"
step "frog publish   # the pack demo.toolkit"
"$FROG" publish --plain

cd "$WORK/app"
step "frog install   # the app depends on demo.toolkit only"
"$FROG" install --plain
step "frog list"
"$FROG" list --plain
step "frog run"
"$FROG" run --plain
grep -q '"kind": "pack"' frog.lock || { echo "frog.lock does not mark demo.toolkit as a pack" >&2; exit 1; }
