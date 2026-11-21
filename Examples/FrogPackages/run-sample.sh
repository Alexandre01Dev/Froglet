#!/usr/bin/env bash
# Runs the package-manager sample end to end on this machine:
#   1. starts a self-hosted registry (frog registry serve) on a free port,
#   2. publishes the `text` library, then `json` (which depends on text),
#   3. installs and runs the `weather` application, which imports json.
# Everything happens in a temporary folder: the sources here and ~/.frog stay untouched.
#
#   Examples/FrogPackages/run-sample.sh            # run once and stop the registry
#   KEEP=1 Examples/FrogPackages/run-sample.sh     # leave the registry running afterwards
set -euo pipefail

HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO="$(cd "$HERE/../.." && pwd)"
PORT="${PORT:-4873}"
WORK="$(mktemp -d "${TMPDIR:-/tmp}/frog-sample.XXXXXX")"

echo "Building frog…"
dotnet build "$REPO/Tools/FrogCli/FrogCli.csproj" -c Debug -p:SkipNativeEngineBuild=true -nologo -v q >/dev/null
FROG="$REPO/Tools/FrogCli/bin/Debug/net10.0/frog"

# A private frog home (cache, default registry) and the sample registry for every command below.
export FROG_HOME="$WORK/home"
export FROG_REGISTRY="http://localhost:$PORT"
export FROG_TOKEN="sample-token"

cp -R "$HERE/libraries" "$HERE/weather" "$WORK/"

"$FROG" registry serve --root "$WORK/registry" --port "$PORT" --token "$FROG_TOKEN" --plain &
SERVER=$!
cleanup() {
    if [[ "${KEEP:-0}" != "1" ]]; then
        kill "$SERVER" 2>/dev/null || true
        wait "$SERVER" 2>/dev/null || true
        rm -rf "$WORK"
    fi
}
trap cleanup EXIT

for _ in $(seq 1 50); do
    curl -fs "$FROG_REGISTRY/" >/dev/null 2>&1 && break
    sleep 0.1
done

# The packages are published seconds before they are installed. From an HTTP registry frog waits a day before a
# range picks a new version (a version published from a hijacked account gets that day to be caught and yanked),
# so the sample says it takes them anyway: --allow-new.
(cd "$WORK/libraries/text" && "$FROG" publish)
(cd "$WORK/libraries/json" && "$FROG" install --allow-new && "$FROG" publish)
"$FROG" search json
(cd "$WORK/weather" && "$FROG" install --allow-new && "$FROG" list && "$FROG" run)

if [[ "${KEEP:-0}" == "1" ]]; then
    echo
    echo "The registry keeps running on $FROG_REGISTRY (pid $SERVER, storage $WORK/registry)."
    echo "Use it from any project:  frog add json --registry $FROG_REGISTRY --allow-new"
fi
