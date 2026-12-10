#!/usr/bin/env bash
# Froglet Canon end to end, as a user gets it: a local frogpkg registry, the canon packages published to it, then
# lines (Examples/canon/lines) installed from it and run on the VM, the IL tier and natively.
#   1. starts frogpkg on 127.0.0.1 (SQLite and blobs in a temporary folder), an account and a token,
#   2. publishes canon.sys, text, path, fs, process, cli, log, test, then the pack canon.all,
#   3. lines: frog add canon.sys (frogsys is a cargo crate: cargo runs only for a package added by name),
#      frog install, then frog run on each tier with arguments after --, and the exit codes.
# Nothing leaves the machine; the temporary folder is removed at the end (KEEP=1 keeps the server and the folder).
# Natively on Windows, run it from a shell where the MSVC tools are set up (vcvars64.bat).
set -euo pipefail

HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO="$(cd "$HERE/../.." && pwd)"
PORT="${PORT:-8791}"
WORK="$(mktemp -d "${TMPDIR:-/tmp}/canon-lines.XXXXXX")"
BASE="http://127.0.0.1:$PORT"

if [[ "${SKIP_BUILD:-0}" != "1" ]]; then
    echo "Building frog and frogpkg…"
    dotnet build "$REPO/Tools/FrogCli/FrogCli.csproj" -c Debug -p:SkipNativeEngineBuild=true -nologo -v q >/dev/null
    # frogpkg's site is MOSS: building it needs a LilyFrame checkout (LILYFRAME_ROOT). FROGPKG_BIN names a frogpkg
    # already built instead.
    [[ -n "${FROGPKG_BIN:-}" ]] || dotnet build "$REPO/Froglet.Registry/Froglet.Registry.csproj" -c Debug -nologo -v q >/dev/null
fi
FROG="$REPO/Tools/FrogCli/bin/Debug/net10.0/frog"
FROGPKG="${FROGPKG_BIN:-$REPO/Froglet.Registry/bin/Debug/net10.0/frogpkg}"

export FROG_HOME="$WORK/home" FROG_REGISTRY="$BASE"
export FROGPKG_DB="sqlite:$WORK/registry/registry.db" FROGPKG_BLOBS="file:$WORK/registry/blobs"
mkdir -p "$WORK/canon"
cp -R "$REPO/Packages/canon/." "$WORK/canon/"
rm -rf "$WORK/canon/sys/frogsys/target"
cp -R "$HERE/lines" "$WORK/lines"

"$FROGPKG" admin user add canon >/dev/null
export FROG_TOKEN="$("$FROGPKG" admin token add canon --scopes publish,yank,keys --label canon)"
"$FROGPKG" serve --port "$PORT" > "$WORK/frogpkg.log" 2>&1 &
SERVER=$!
cleanup() {
    if [[ "${KEEP:-0}" != "1" ]]; then
        kill "$SERVER" 2>/dev/null || true
        wait "$SERVER" 2>/dev/null || true
        rm -rf "$WORK"
    else
        echo "kept: $WORK (frogpkg pid $SERVER)"
    fi
}
trap cleanup EXIT
for _ in $(seq 1 100); do curl -fs "$BASE/healthz" >/dev/null 2>&1 && break; sleep 0.1; done

echo "== 2. publish"
"$FROG" key generate --plain >/dev/null
"$FROG" key register --plain --label canon >/dev/null
# frogsys is built by cargo, which frog runs only for a package added by name. Each package over canon.sys (directly
# or not) adds it once, which frog.lock remembers, then gets its own manifest back, so what is published declares
# only its real dependencies. Published prebuilt frogsys binaries would spare users this step.
for package in sys text path fs process cli log test; do
    (cd "$WORK/canon/$package"
     if [[ "$package" != "sys" && "$package" != "path" ]]; then
         cp project.pad project.pad.orig
         "$FROG" add canon.sys --allow-new --allow-capability ffi --plain >/dev/null
         mv project.pad.orig project.pad
     fi
     "$FROG" install --allow-new --allow-capability ffi --plain >/dev/null
     "$FROG" publish --plain | tail -1)
done
# A frogpkg older than the block-format pack manifest refuses the pack; lines does not need it.
(cd "$WORK/canon/all" && "$FROG" publish --plain | tail -1) || echo "the pack canon.all was not published (see above)"

echo "== 3. install lines"
cd "$WORK/lines"
"$FROG" add canon.sys --allow-new --allow-capability ffi --plain >/dev/null
"$FROG" install --allow-new --allow-capability ffi --plain
"$FROG" list --plain

mkdir -p sample/src sample/target
printf 'a\n\nb\n' > sample/src/one.flet
printf 'x\ny' > sample/src/two.flet
printf '# t\n' > sample/README.md
printf 'skipped\n' > sample/target/big.flet

status=0
for tier in vm il native; do
    echo "-- $tier"
    "$FROG" run --$tier --plain -- --verbose sample || status=$?
    echo "exit $status"
    status=0
    "$FROG" run --$tier --plain -- --json --ext flet sample
    "$FROG" run --$tier --plain -- --top x sample || status=$?
    echo "exit $status (2 expected)"
    status=0
done
