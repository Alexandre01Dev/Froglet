#!/usr/bin/env bash
# Every check of the frog_memory package, in a temporary copy with its own FROG_HOME (nothing outside it is written):
#
#   1. docs/examples.md is what the doc comments give (tools/examples.py --check);
#   2. frog install builds the native library (frog-memory's C sources and csrc/ffm.c) with the ffi capability;
#   3. frog test: frog_memory_test.flet, against the real library;
#   4. every doc-comment example runs and prints what its comments say (tools/examples.py --run);
#   5. every program of examples/ prints its .out file;
#   6. frog doc accepts the package. The registry dry run is on aa94f6bcfba4.
#
#   Packages/frog_memory/tools/test.sh
#   FROG=/path/to/frog Packages/frog_memory/tools/test.sh
#   KEEP=1 …   keeps the temporary folder (printed at the end)
set -euo pipefail

HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
REPO="$(cd "$HERE/../.." && pwd)"
: "${FROG:?Set FROG to the full path of a native frog}"
[[ "$FROG" = /* && $("$FROG" --version) = *"native Froglet"* ]] || exit 64
export FROG_REPO_ROOT="${FROG_REPO_ROOT:-$REPO}"
[[ -x "$FROG" ]] || { echo "frog not found at $FROG (set FROG=…)" >&2; exit 64; }
WORK="$(mktemp -d "${TMPDIR:-/tmp}/frog-memory-package.XXXXXX")"
mkdir "$WORK/home"
export FROG_HOME="$WORK/home" HOME="$WORK/home" USERPROFILE="$WORK/home"
unset FROG_REGISTRY FROG_TOKEN
trap '[[ "${KEEP:-0}" == "1" ]] && echo "kept: $WORK" || rm -rf "$WORK"' EXIT

failed=0
python3 -I "$HERE/tools/examples.py" --check || failed=1

cp -R "$HERE" "$WORK/frog_memory"
cd "$WORK/frog_memory"
rm -rf .frog frog.lock
"$FROG" install --plain --allow-capability ffi >"$WORK/install.log" 2>&1 || { cat "$WORK/install.log"; exit 1; }
grep "native:" "$WORK/install.log" || true

echo "== frog test"
"$FROG" test --plain || failed=1

echo "== doc-comment examples"
python3 -I "$HERE/tools/examples.py" --run "$FROG" "$WORK/frog_memory" || failed=1

echo "== examples/"
for program in examples/*.flet; do
    name="$(basename "$program" .flet)"
    cp "$program" "run_$name.flet"      # imports resolve from the package root
    if "$FROG" run --plain "run_$name.flet" >"$WORK/$name.got" 2>&1 && diff -u "examples/$name.out" "$WORK/$name.got"; then
        echo "ok    examples/$name.flet"
    else
        echo "FAIL  examples/$name.flet"
        failed=1
    fi
    rm -f "run_$name.flet"
done

echo "== frog doc"
rm -f example_*.flet
"$FROG" doc --output "$WORK/doc" || failed=1
exit $failed
