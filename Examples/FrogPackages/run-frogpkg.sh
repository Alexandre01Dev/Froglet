#!/usr/bin/env bash
# The package sample end to end on frogpkg, the hosted registry (DESIGN-FROGPKG.md):
#   1. starts frogpkg on 127.0.0.1 (SQLite and blobs in a temporary folder), creates the account alice and a token,
#   2. alice makes a signing key and registers it, then publishes text and json, signed,
#   3. the package page, the docs shown from the documentation package (pages, API, search, .md, llms.txt), `frog doc`,
#   4. weather: install, list, run — the signature checked and the key pinned in frog.lock,
#   5. alice yanks json 1.0.0: weather's lock still installs it, a new `frog add json` refuses it.
# Nothing leaves the machine; the temporary folder is removed at the end (KEEP=1 keeps the server and the folder).
set -euo pipefail

HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO="$(cd "$HERE/../.." && pwd)"
PORT="${PORT:-8790}"
WORK="$(mktemp -d "${TMPDIR:-/tmp}/frogpkg-sample.XXXXXX")"
BASE="http://127.0.0.1:$PORT"

echo "Building frog and frogpkg…"
dotnet build "$REPO/Tools/FrogCli/FrogCli.csproj" -c Debug -p:SkipNativeEngineBuild=true -nologo -v q >/dev/null
dotnet build "$REPO/Froglet.Registry/Froglet.Registry.csproj" -c Debug -nologo -v q >/dev/null
FROG="$REPO/Tools/FrogCli/bin/Debug/net10.0/frog"
FROGPKG="$REPO/Froglet.Registry/bin/Debug/net10.0/frogpkg"

export FROG_HOME="$WORK/home" FROG_REGISTRY="$BASE"
export FROGPKG_DB="sqlite:$WORK/registry/registry.db" FROGPKG_BLOBS="file:$WORK/registry/blobs"
cp -R "$HERE/libraries" "$HERE/weather" "$WORK/"

"$FROGPKG" admin user add alice >/dev/null
export FROG_TOKEN="$("$FROGPKG" admin token add alice --scopes publish,yank,keys --label sample)"
# Runnable examples: the published playground (dotnet publish Web/Froglet.Playground.Wasm -c Release) and, if
# MONACO_DIR names Monaco's min folder, Monaco; without them examples stay static.
SERVE_EXTRA=()
PLAYGROUND="${FROGPKG_PLAYGROUND:-$REPO/Web/Froglet.Playground.Wasm/bin/Release/net10.0/publish/wwwroot}"
[[ -f "$PLAYGROUND/runtime.html" ]] && SERVE_EXTRA+=(--playground "$PLAYGROUND")
[[ -n "${MONACO_DIR:-}" ]] && SERVE_EXTRA+=(--monaco "$MONACO_DIR")
"$FROGPKG" serve --port "$PORT" "${SERVE_EXTRA[@]}" > "$WORK/frogpkg.log" 2>&1 &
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

echo "== 2. a signing key, then publish (signed)"
"$FROG" key generate --plain
"$FROG" key register --plain --label sample
(cd "$WORK/libraries/text" && "$FROG" publish --plain)
(cd "$WORK/libraries/json" && "$FROG" install --allow-new --plain && "$FROG" publish --plain)

echo "== 3. the site, the docs (from the documentation package frog publish put in the archive), the model"
for _ in $(seq 1 100); do
    curl -fs "$BASE/docs/json/1.0.0/" >/dev/null 2>&1 && break; sleep 0.2
done
curl -fs "$BASE/packages/json" | grep -o 'signature valid' | head -1
curl -fs "$BASE/packages/json" | grep -o 'new: 24 h cooldown' | head -1
curl -fs "$BASE/docs/json/1.0.0/" | grep -o 'Write simple JSON objects from Froglet' | head -1
curl -fs "$BASE/docs/json/1.0.0/guide" | grep -o 'On this page' | head -1
curl -fs "$BASE/docs/json/1.0.0/api/json" | grep -o 'id="sym-json.quote"' | head -1
curl -fs "$BASE/docs/json/1.0.0/search?q=quote" | grep -o 'json.quote' | head -1
curl -fs "$BASE/docs/json/1.0.0/api.md" | head -1
curl -fs "$BASE/docs/json/1.0.0/llms.txt" | head -1
curl -fs "$BASE/llms.txt" | head -1
(cd "$WORK/libraries/json" && "$FROG" doc --plain && "$FROG" doc --json | head -8)

echo "== 4. install, list, run"
(cd "$WORK/weather" && "$FROG" install --allow-new --plain && "$FROG" list --plain && "$FROG" run --plain)
grep -c '"signer": "ed25519:' "$WORK/weather/frog.lock" | sed 's/^/signers pinned in frog.lock: /'

echo "== 5. yank"
"$FROG" yank json@1.0.0 --plain
(cd "$WORK/weather" && rm -rf .frog && "$FROG" install --plain && "$FROG" run --plain)
mkdir -p "$WORK/fresh" && (cd "$WORK/fresh" && "$FROG" init --plain >/dev/null && if "$FROG" add json --allow-new --plain; then
    echo "error: a yanked version was picked" >&2; exit 1
else
    echo "frog add json refuses the yanked version, as it should"
fi)
curl -fs "$BASE/packages/json/1.0.0" | grep -o '>yanked<' | head -1

if [[ "${KEEP:-0}" == "1" ]]; then
    echo
    echo "frogpkg keeps running on $BASE (pid $SERVER, data in $WORK/registry). alice's token: \$FROG_TOKEN in this shell."
fi
echo "OK"
