#!/usr/bin/env bash
# Publishes the paged-collection packages to a private folder registry, in dependency order, and runs each
# package's tests against the published versions of its dependencies.
#
#   Packages/run-tests.sh                 # every package
#   Packages/run-tests.sh append_log      # the named packages only (their dependencies are still published)
#   FROG=/path/to/frog Packages/run-tests.sh
#   KEEP=1 Packages/run-tests.sh          # keep the temporary folder (printed at the end)
#   FILL=1 Packages/run-tests.sh none     # write the ```output block of doc examples that hold a lone ?
#   MEASURE=1 Packages/run-tests.sh none  # publish, then run measurements/main.flet (sizes of a process history)
#   MEASURE=1 MEASURE_FILE=speed.flet Packages/run-tests.sh none   # the speed of each layer
#
# Nothing leaves the machine and neither these sources nor ~/.frog are touched: everything happens in a
# temporary folder with its own FROG_HOME. Without FROG, the frog of this checkout is used and must be built:
#   dotnet build Tools/FrogCli/FrogCli.csproj -c Release -p:SkipNativeEngineBuild=true
set -euo pipefail

HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO="$(cd "$HERE/.." && pwd)"
FROG="${FROG:-$REPO/Tools/FrogCli/bin/Release/net10.0/frog}"
[[ -x "$FROG" ]] || { echo "frog not found at $FROG (set FROG=…)" >&2; exit 64; }

# Dependency order: each package only depends on packages before it.
ORDER=(byte_buffer lz4_block block_storage file_storage append_log bounded_cache paged_list paged_queue paged_map)
WANTED=("$@")
WORK="$(mktemp -d "${TMPDIR:-/tmp}/paged-packages.XXXXXX")"
export FROG_HOME="$WORK/home"
unset FROG_REGISTRY FROG_TOKEN
trap '[[ "${KEEP:-0}" == "1" ]] && echo "kept: $WORK" || rm -rf "$WORK"' EXIT

# The pages of doc-comment examples must be what the sources give (FILL=1 is how they are brought up to date).
if [[ "${FILL:-0}" != "1" ]]; then
    python3 -I "$HERE/tools/doc-examples.py" --check
fi

failed=0
for name in "${ORDER[@]}"; do
    [[ -d "$HERE/$name" && -f "$HERE/$name/froglet.fletproj" ]] || continue
    cp -R "$HERE/$name" "$WORK/$name"
    cd "$WORK/$name"
    rm -rf .frog frog.lock
    if grep -q '^dependency\|^native .* source' froglet.fletproj; then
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
    "$FROG" publish --plain --no-sign >"$WORK/$name.publish.log" 2>&1 \
        || { cat "$WORK/$name.publish.log"; echo "FAILED publish: $name"; failed=1; }
done
if [[ "${MEASURE:-0}" == "1" && $failed -eq 0 ]]; then
    cp -R "$HERE/measurements" "$WORK/measurements"
    cd "$WORK/measurements"
    "$FROG" install --plain >"$WORK/measurements.install.log" 2>&1 || { cat "$WORK/measurements.install.log"; exit 1; }
    "$FROG" run --plain "${MEASURE_FILE:-main.flet}" || failed=1
fi
exit $failed
