#!/usr/bin/env bash
# One 600-second budget. Report every failing stage, never substitute a different compiler.
set -euo pipefail
root=$(cd "$(dirname "$0")/.." && pwd)
cd "$root"
if [ "$#" = 0 ]; then
    limit=$(command -v timeout || command -v gtimeout)
    exec "$limit" -k 5 595 bash "$root/scripts/check.sh" --bounded
fi
[[ "$#" = 1 && "$1" = --bounded ]]
: "${FROG:?Use an absolute native seed path}"
[[ "$FROG" = /* && -x "$FROG" && -f "$FROG" ]]
if [ -n "${OUT:-}" ]; then
    mkdir -- "$OUT"
else
    OUT=$(mktemp -d)
    trap 'rm -rf "$OUT"' EXIT
fi
OUT=$(cd "$OUT" && pwd)
mkdir "$OUT/home" "$OUT/tmp"
if ! command -v timeout >/dev/null; then
    ln -s "$(command -v gtimeout)" "$OUT/tmp/timeout"
    export PATH="$OUT/tmp:$PATH"
fi
export OUT FROG FROG_REPO_ROOT="$root" FROG_JOBS=4
export HOME="$OUT/home" USERPROFILE="$OUT/home" FROG_HOME="$OUT/home/.frog" TMPDIR="$OUT/tmp/"
unset CSFROG FROG_HOSTED_CSFROG FOREIGN_ACCEPT FOREIGN_NETWORK FROG_CWD FROGLET_PROGRAM FROG_AI_HOME FROG_TOKEN FROG_REGISTRY
unset FROGLET_CC FROG_PREBUILT FROG_COURSIER FROG_NO_CACHE FROG_RUNTIME_GC_THRESHOLD
exe=""
case "$(uname -s)" in MINGW*|MSYS*|CYGWIN*) exe=.exe ;; esac
failed=0
step() {
    local name=$1 rc=0
    shift
    printf '\n== %s (%s)\n' "$name" "$(date -u +%T)"
    if [ -n "${NATIVE_SANDBOX:-}" ]; then
        local policy=$NATIVE_SANDBOX
        if [ "$name" = vscode ]; then policy=${EDITOR_SANDBOX:-$policy}; fi
        if [ "$name" = sdk-recovery ]; then policy=${RECOVERY_SANDBOX:?Set the separate SDK sandbox profile}; fi
        set -- /usr/bin/sandbox-exec -f "$policy" "$@"
    fi
    printf ' %q' "$@"; echo
    "$@" > "$OUT/$name.log" 2>&1 || rc=$?
    tail -n 12 "$OUT/$name.log"
    printf '%s\t%s\n' "$name" "$rc" >> "$OUT/results.tsv"
    if [ "$rc" != 0 ]; then failed=1; echo "FAIL $name ($rc)"; fi
}
echo "== Seed $FROG"
if [ -n "${NATIVE_SANDBOX:-}" ]; then
    version=$(/usr/bin/sandbox-exec -f "$NATIVE_SANDBOX" "$FROG" --version)
else
    version=$("$FROG" --version)
fi
echo "$version"
[[ "$version" = *"native Froglet"* ]] || { echo 'Native seed required.' >&2; exit 64; }
git rev-parse HEAD
unexpected=$(git ls-files -- '*.cs' '*.csproj' '*.sln' '*.cs.txt' | grep -vE '^(Docs/benchmarks/canon/dotnet/|EngineContracts/|Examples/Interop/|Site/(data/(programs/|side-by-side/programs/)|examples/ffi/)|Tools/FrogCliSelfHost/tests/foreign/)' || :)
[ -z "$unexpected" ] || { printf 'Unexpected managed sources\n%s\n' "$unexpected"; exit 1; }
step parity python3 -I Tools/FrogCliSelfHost/tests/parity/commands.py --check
step metadata node Editors/Language/test-metadata.mjs
step generated node Editors/Language/generate.mjs --check
step vscode timeout 30 bash -c 'cd Editors/VSCode && node --test test/*.test.js'
if [ "$(uname -s)" = Darwin ]; then
    step pipe bash -ec 'clang -std=c11 -o "$OUT/pipe" Tools/FletVm/tests/pipe.c; "$OUT/pipe"'
fi
step recovery bash scripts/recover-managed.sh "$OUT/managed" cli
if [ -d "$OUT/managed" ]; then
    step recovered-files bash -ec 'cd "$OUT/managed"; find . -name "*.csproj" | sort; test -s Tools/FrogCli/Cli.cs; test -s Froglet/Compilation/BytecodeCompiler.cs'
    rm -rf "$OUT/managed"
fi
if [ -n "${RECOVERY_SDK:-}" ]; then
    step sdk-recovery bash scripts/check-recovery.sh "$OUT/recovery"
    rm -rf "$OUT/recovery"
    unset RECOVERY_SDK RECOVERY_FEED
fi
if [ -n "${NATIVE_BUILD:-}" ]; then
    frog="$NATIVE_BUILD/frog-next$exe"
    step fixed-point bash scripts/check-prepared.sh "$frog"
    FLETVM="$NATIVE_BUILD/vm/fletvm$exe"
else
    step selfhost bash Tools/FrogCliSelfHost/selfcompile.sh --dev --fixed-point
    frog="$OUT/frog-next$exe"
    FLETVM="$OUT/vm/fletvm$exe"
fi
if [ ! -x "$frog" ] || [ "$frog" -ef "$FROG" ]; then echo 'Missing distinct native candidate.' >&2; exit 1; fi
export FROG="$frog" FLETVM FLETVM_FROG="$frog" FLETVM_TIER=off
if [ "${COMPACT_CHECK:-0}" = 1 ]; then rm -rf "$OUT/home/.frog/cache" "$OUT/src"; fi
if [ -z "${NATIVE_BUILD:-}" ]; then step vm bash scripts/build-vm.sh "$OUT/vm"; fi
step vm-present test -x "$FLETVM"
step cli bash Tools/FrogCliSelfHost/tests/CliHelp.sh "$frog" "$OUT/cli"
step mcp bash Tools/FrogCliSelfHost/tests/McpFix.sh "$frog" "$OUT/mcp"
step flows python3 -I scripts/native-flows.py "$frog" "$OUT/flows"
step registry python3 -I Tools/FrogCliSelfHost/tests/parity/registry_cli.py "$frog"
step examples bash Tools/FletSelfHost/tests/bare_conditions.sh "$frog" "$OUT/bare" "$FLETVM"
step ccmel bash Tools/Ccmel/bootstrap.sh
step typescript env FOREIGN_JOBS=1 bash Tools/FrogCliSelfHost/tests/Foreign.sh "$frog" "$OUT/foreign" Examples/Interop/typescript refused-csharp-forbid
step tests "$frog" test Examples/Froglet/shared_list/tests
step classes "$frog" check --no-fix Examples/Froglet/classes.flet
if [ -z "$exe" ]; then
    step install bash scripts/check-install.sh "$OUT/isolated"
else
    step package bash installer/release/build-release.sh "$OUT/release"
fi
step libraries bash Packages/run-tests.sh
if [ "${VG_DEEP:-0}" = 1 ]; then
    step packages bash Tools/FrogCliSelfHost/tests/Packages.sh "$frog" "$OUT/packages"
    step test-runner bash Tools/FrogCliSelfHost/tests/TestCommand.sh "$frog" "$OUT/test-command"
    step settings bash Tools/FletSelfHost/tests/project_settings.sh "$frog" "$OUT/settings"
fi
cat "$OUT/results.tsv"
exit "$failed"
