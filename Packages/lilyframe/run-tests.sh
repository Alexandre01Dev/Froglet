#!/usr/bin/env bash
# Tests LilyFrame's packages against their native libraries: each package's tests (frog test), then its README's
# example run on each Froglet tier (frog run --vm, --il, --native), which must all print the same thing.
#
#   Packages/lilyframe/run-tests.sh                   # every package
#   Packages/lilyframe/run-tests.sh jsbridge host     # the named ones
#   TIERS="vm il" Packages/lilyframe/run-tests.sh     # the tiers the examples run on (default: vm il native)
#   FROG=/path/to/frog KEEP=1 Packages/lilyframe/run-tests.sh
#
# The libraries come from Packages/lilyframe/build-natives.sh: <package>/native/<platform>/, and for cronet, whose real
# library no one has built yet, cronet/.native-test/<platform>/ (LilyFrame's stand-in). A package whose library is
# missing is reported and skipped, not failed. Nothing leaves the machine and neither these sources nor ~/.frog are
# touched: everything happens in a temporary folder with its own FROG_HOME.
set -euo pipefail

HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO="$(cd "$HERE/../.." && pwd)"
FROG="${FROG:-$REPO/Tools/FrogCli/bin/Release/net10.0/frog}"
[[ -x "$FROG" ]] || { echo "frog not found at $FROG (set FROG=…)" >&2; exit 64; }
TIERS="${TIERS:-vm il native}"

case "$(uname -s)-$(uname -m)" in
    Linux-x86_64) RID=linux-x64; LIBPATH_VAR=LD_LIBRARY_PATH ;;
    MINGW*-x86_64|MSYS*-x86_64|CYGWIN*-x86_64) RID=win-x64; LIBPATH_VAR=PATH ;;
    Darwin-arm64) RID=osx-arm64; LIBPATH_VAR=DYLD_LIBRARY_PATH ;;
    *) echo "no LilyFrame build for $(uname -s)-$(uname -m)" >&2; exit 64 ;;
esac

ALL=(jsbridge compiler ui webview host cronet)
WANTED=("$@")
[[ ${#WANTED[@]} -gt 0 ]] || WANTED=("${ALL[@]}")
WORK="$(mktemp -d "${TMPDIR:-/tmp}/lilyframe-packages.XXXXXX")"
export FROG_HOME="$WORK/home"
unset FROG_REGISTRY FROG_TOKEN
trap '[[ "${KEEP:-0}" == "1" ]] && echo "kept: $WORK" || rm -rf "$WORK"' EXIT

# The first ```froglet block of a README, as a program.
example_of() {
    awk '/^```froglet$/ { inside = 1; next } inside && /^```$/ { exit } inside { print }' "$1"
}

failed=0
skipped=()
for name in "${WANTED[@]}"; do
    [[ -f "$HERE/$name/project.pad" ]] || { echo "no package $name" >&2; failed=1; continue; }
    natives="$HERE/$name/native/$RID"
    [[ -d "$natives" ]] || natives="$HERE/$name/.native-test/$RID"
    if [[ ! -d "$natives" ]] || [[ -z "$(ls -A "$natives" 2>/dev/null)" ]]; then
        echo "== $name: skipped, no library in $name/native/$RID (Packages/lilyframe/build-natives.sh)"
        skipped+=("$name")
        continue
    fi
    dir="$WORK/$name"
    cp -R "$HERE/$name" "$dir"
    rm -rf "$dir/.frog" "$dir/frog.lock" "$dir/.native-test"
    mkdir -p "$dir/native/$RID"
    cp "$natives"/* "$dir/native/$RID/"
    if [[ -f "$dir/testdata/site_folder.flet" ]]; then
        # The compiler reads absolute folders only: the tests' site is where this copy put it.
        printf 'export fun siteFolder(): String { return "%s"; }\n' "$dir/testdata/site" > "$dir/testdata/site_folder.flet"
    fi
    cd "$dir"
    "$FROG" install --plain --allow-capability ffi > "$WORK/$name.install.log" 2>&1 \
        || { cat "$WORK/$name.install.log"; echo "FAILED install: $name"; failed=1; continue; }
    # frog run and frog test do not map the project's own native library yet (FLET3102): the loader is told where.
    export "$LIBPATH_VAR=$dir/native/$RID${!LIBPATH_VAR:+:${!LIBPATH_VAR}}"
    echo "== $name"
    timeout 280 "$FROG" test --plain || { echo "FAILED tests: $name"; failed=1; }

    example_of "$dir/README.md" > "$dir/readme_example.flet"
    first=""
    for tier in $TIERS; do
        out="$WORK/$name.$tier.out"
        if ! timeout 280 "$FROG" run --plain "--$tier" readme_example.flet > "$out" 2>&1; then
            echo "FAILED README example on --$tier: $name"; sed 's/^/    /' "$out" | head -20; failed=1; continue
        fi
        if [[ -z "$first" ]]; then
            first="$tier"
            echo "   README example (--$tier):"; sed 's/^/    /' "$out"
        elif ! diff -q "$WORK/$name.$first.out" "$out" > /dev/null; then
            echo "FAILED README example: --$tier prints otherwise than --$first ($name)"
            diff "$WORK/$name.$first.out" "$out" | head -20; failed=1
        else
            echo "   README example (--$tier): the same"
        fi
    done
    cd "$HERE"
done

[[ ${#skipped[@]} -eq 0 ]] || echo "skipped (no library for $RID): ${skipped[*]}"
exit $failed
