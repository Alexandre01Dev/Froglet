#!/usr/bin/env bash
# Runs the foreign-library sample end to end on this machine:
#   1. publishes two packages that carry sources to a folder registry: fnv (C) and stats (a header-only C++
#      library behind an extern "C" shim),
#   2. builds the "prebuilt" adler library as a package's CI would, serves it on localhost and pins it in the
#      app's manifest by its SHA-256,
#   3. adds fnv and stats to the app — frog builds them and downloads adler for this platform only —
#   4. runs the same computation on the VM, the IL tier and natively, and shows a C++ exception arriving as a
#      Froglet error.
# Everything happens in a temporary folder: the sources here and ~/.frog stay untouched. Needs a C and a C++
# compiler and python3 (for the local file server).
#
#   Examples/FrogForeignLibraries/run-sample.sh
set -euo pipefail

HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO="$(cd "$HERE/../.." && pwd)"
WORK="$(mktemp -d "${TMPDIR:-/tmp}/frog-foreign.XXXXXX")"

case "$(uname -s)-$(uname -m)" in
    Darwin-arm64) PLATFORM=osx-arm64; FILE=libadler.dylib ;;
    Darwin-x86_64) PLATFORM=osx-x64; FILE=libadler.dylib ;;
    Linux-x86_64) PLATFORM=linux-x64; FILE=libadler.so ;;
    Linux-aarch64 | Linux-arm64) PLATFORM=linux-arm64; FILE=libadler.so ;;
    *) echo "This sample runs on macOS and Linux." >&2; exit 1 ;;
esac

echo "Building frog…"
MSBUILDDISABLENODEREUSE=1 dotnet build "$REPO/Tools/FrogCli/FrogCli.csproj" -c Debug -p:SkipNativeEngineBuild=true -nologo -v q >/dev/null
FROG="$REPO/Tools/FrogCli/bin/Debug/net10.0/frog"

export FROG_HOME="$WORK/home"
export FROG_REGISTRY="$WORK/registry"
cp -R "$HERE/fnv" "$HERE/stats" "$HERE/adler" "$HERE/app" "$WORK/"

SERVER=""
cleanup() {
    if [[ -n "$SERVER" ]]; then
        { kill "$SERVER" && wait "$SERVER"; } 2>/dev/null || true
    fi
    rm -rf "$WORK"
}
trap cleanup EXIT

echo
echo "== Publishing fnv (C sources) and stats (C++ sources)"
(cd "$WORK/fnv" && "$FROG" publish --plain)
(cd "$WORK/stats" && "$FROG" publish --plain)

echo
echo "== Building and serving the prebuilt adler library for $PLATFORM"
mkdir -p "$WORK/served"
if [[ "$FILE" == *.dylib ]]; then
    cc -std=c11 -O2 -fPIC -dynamiclib -install_name "@rpath/$FILE" "$WORK/adler/adler32.c" -o "$WORK/served/$FILE"
else
    cc -std=c11 -O2 -fPIC -shared "$WORK/adler/adler32.c" -o "$WORK/served/$FILE"
fi
SHA="$(shasum -a 256 "$WORK/served/$FILE" | cut -d' ' -f1)"
PORT="$(python3 -I -c 'import socket; s = socket.socket(); s.bind(("127.0.0.1", 0)); print(s.getsockname()[1])')"
python3 -I -m http.server "$PORT" --bind 127.0.0.1 --directory "$WORK/served" >/dev/null 2>&1 &
SERVER=$!
for _ in $(seq 1 50); do
    /usr/bin/curl -fs "http://localhost:$PORT/$FILE" -o /dev/null && break
    sleep 0.1
done
# A local mirror may use plain http on localhost; a published package must use https.
echo "native adler $PLATFORM http://localhost:$PORT/$FILE sha256:$SHA" >> "$WORK/app/froglet.fletproj"
cat "$WORK/app/froglet.fletproj"

cd "$WORK/app"
echo
echo "== frog add fnv stats"
"$FROG" add fnv stats --plain
echo
echo "== frog list"
"$FROG" list --plain

echo
echo "== The same computation on the three tiers"
printf 'VM      '; "$FROG" run --entry main --vm --plain | tail -n 1
printf 'native  '; "$FROG" run --entry main --native --plain 2>/dev/null | tail -n 1
printf 'IL      '; "$FROG" run il.flet --il --plain | tail -n 1

echo
echo "== A C++ exception becomes a Froglet error"
"$FROG" run errors.flet --plain | tail -n 1
