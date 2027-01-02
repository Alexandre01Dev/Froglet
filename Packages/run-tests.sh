#!/usr/bin/env bash
# FROG=/path/to/native/frog bash Packages/run-tests.sh [package ...]
# Use sibling folders in a temporary copy. Registry publication and its checks live on aa94f6bcfba4.
# KEEP=1 retains the folder. FILL=1 updates doc examples. MEASURE=1 runs the optional measurement program.
set -euo pipefail

HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO="$(cd "$HERE/.." && pwd)"
: "${FROG:?Set FROG to the full path of a native frog}"
[[ "$FROG" = /* && $("$FROG" --version) = *"native Froglet"* ]] || exit 64
export FROG_REPO_ROOT="${FROG_REPO_ROOT:-$REPO}"
[[ -x "$FROG" ]] || { echo "frog not found at $FROG (set FROG=…)" >&2; exit 64; }

# Dependency order: each package only depends on packages before it.
ORDER=(byte_buffer lz4_block block_storage file_storage append_log bounded_cache paged_list paged_queue paged_map)
WANTED=("$@")
WORK="$(mktemp -d "${TMPDIR:-/tmp}/paged-packages.XXXXXX")"
export FROG_HOME="$WORK/home" HOME="$WORK/home" USERPROFILE="$WORK/home"
mkdir "$WORK/home"
unset FROG_REGISTRY FROG_TOKEN
trap '[[ "${KEEP:-0}" == "1" ]] && echo "kept: $WORK" || rm -rf "$WORK"' EXIT

# The pages of doc-comment examples must be what the sources give (FILL=1 is how they are brought up to date).
if [[ "${FILL:-0}" != "1" ]]; then
    python3 -I "$HERE/tools/doc-examples.py" --check
fi

local_manifest() {
    # Only change the paged packages' own ^0.0.1 requirements in the copy.
    sed -E 's|([a-z0-9_]+)[[:space:]]*=[[:space:]]*"\^0\.0\.1"|\1 { path = "../\1" }|g' "$HERE/$1/project.pad" > project.pad
}

failed=0
for name in "${ORDER[@]}"; do
    [[ -d "$HERE/$name" && -f "$HERE/$name/project.pad" ]] || continue
    cp -R "$HERE/$name" "$WORK/$name"
    cd "$WORK/$name"
    rm -rf .frog frog.lock
    local_manifest "$name"
    # The package's own test project is not installed as a dependency.
    # Build its Windows DLL in this temporary copy, never in the checkout.
    case "$(uname -s):$name" in
        MINGW*:file_storage|MSYS*:file_storage|CYGWIN*:file_storage)
            mkdir -p native
            clang -shared csrc/file_storage.c -o native/file_storage_native.dll
            sed -i '/native file_storage_native {/,/}/c\    native file_storage_native { win-x64 = "native/file_storage_native.dll" }' project.pad
            ;;
    esac
    if grep -q 'dependencies' project.pad; then
        "$FROG" install --plain --allow-capability ffi >"$WORK/$name.install.log" 2>&1 \
            || { cat "$WORK/$name.install.log"; echo "FAILED install: $name"; failed=1; continue; }
    fi
    if [[ ${#WANTED[@]} -eq 0 || " ${WANTED[*]} " == *" $name "* ]]; then
        echo "== $name"
        "$FROG" test --plain ${TEST_ARGS:-} || { echo "FAILED tests: $name"; failed=1; }
    fi
    if [[ "${FILL:-0}" == "1" ]]; then
        python3 -I "$HERE/tools/fill-outputs.py" "$FROG" "$HERE/$name" "$WORK/$name" || { failed=1; continue; }
    fi
done
if [[ "${MEASURE:-0}" == "1" && $failed -eq 0 ]]; then
    cp -R "$HERE/measurements" "$WORK/measurements"
    cd "$WORK/measurements"
    local_manifest measurements
    "$FROG" install --plain >"$WORK/measurements.install.log" 2>&1 || { cat "$WORK/measurements.install.log"; exit 1; }
    "$FROG" run --plain "${MEASURE_FILE:-main.flet}" || failed=1
fi
exit $failed
