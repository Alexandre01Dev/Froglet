#!/usr/bin/env bash
# Runs one package walkthrough (publish, add, lock or yank) against a local frogpkg, as
# Tests/Froglet.Registry.Tests/PackageWalkthroughTests.cs does: every `$` line of its console blocks, in order.
#
#   Examples/FrogPackages/walkthroughs/walkthrough.sh add
#   KEEP=1 Examples/FrogPackages/walkthroughs/walkthrough.sh yank   # leave the server and the folder afterwards
set -euo pipefail

NAME="${1:?usage: walkthrough.sh publish|add|lock|yank}"
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
SAMPLE="$(cd "$HERE/.." && pwd)"
REPO="$(cd "$SAMPLE/../.." && pwd)"
PAGE="$HERE/$NAME.md"
[[ -f "$PAGE" ]] || { echo "no walkthrough $PAGE" >&2; exit 2; }
PORT="${PORT:-8791}"
BASE="http://127.0.0.1:$PORT"
WORK="$(mktemp -d "${TMPDIR:-/tmp}/frog-walkthrough.XXXXXX")"

echo "Building frog and frogpkg…"
dotnet build "$REPO/Tools/FrogCli/FrogCli.csproj" -c Debug -p:SkipNativeEngineBuild=true -nologo -v q >/dev/null
dotnet build "$REPO/Froglet.Registry/Froglet.Registry.csproj" -c Debug -nologo -v q >/dev/null
FROG_BIN="$REPO/Tools/FrogCli/bin/Debug/net10.0/frog"
FROGPKG="$REPO/Froglet.Registry/bin/Debug/net10.0/frogpkg"

export FROG_HOME="$WORK/home" FROG_REGISTRY="$BASE"
export FROGPKG_DB="sqlite:$WORK/registry/registry.db" FROGPKG_BLOBS="file:$WORK/registry/blobs"
mkdir -p "$WORK/sample" "$WORK/registry"
cp -R "$SAMPLE/libraries" "$SAMPLE/weather" "$SAMPLE/walkthroughs" "$WORK/sample/"

"$FROGPKG" admin user add alice >/dev/null
export FROG_TOKEN="$("$FROGPKG" admin token add alice --scopes publish,yank,keys --label walkthrough)"
"$FROGPKG" serve --port "$PORT" > "$WORK/frogpkg.log" 2>&1 &
SERVER=$!
cleanup() {
    if [[ "${KEEP:-0}" != "1" ]]; then
        kill "$SERVER" 2>/dev/null || true
        wait "$SERVER" 2>/dev/null || true
        rm -rf "$WORK"
    fi
}
trap cleanup EXIT
for _ in $(seq 1 100); do curl -fs "$BASE/healthz" >/dev/null 2>&1 && break; sleep 0.1; done

frog() { "$FROG_BIN" "$@"; }
cd "$WORK/sample"
# The `$` lines of the ```console blocks, in order.
awk '/^```console/{inside=1; next} /^```/{inside=0} inside && /^\$ /{print substr($0, 3)}' "$PAGE" > "$WORK/commands"
while IFS= read -r line; do
    expected=0
    if [[ "$line" =~ \#[[:space:]]*exits[[:space:]]+([0-9]+)[[:space:]]*$ ]]; then
        expected="${BASH_REMATCH[1]}"
    fi
    echo
    echo "\$ $line"
    set +e
    eval "${line%%#*}" </dev/null
    status=$?
    set -e
    if [[ "$status" != "$expected" ]]; then
        echo "error: exited with $status, the walkthrough says $expected" >&2
        exit 1
    fi
done < "$WORK/commands"

echo
if [[ "${KEEP:-0}" == "1" ]]; then
    echo "frogpkg keeps running on $BASE (pid $SERVER); the projects are in $WORK/sample."
fi
echo "OK: $NAME.md ran as written"
