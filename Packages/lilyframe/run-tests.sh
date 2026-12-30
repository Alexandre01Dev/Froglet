#!/usr/bin/env bash
# Tests LilyFrame's packages against their native libraries: each package's tests (frog test), then every runnable
# example of its README and docs pages (```froglet run) on each Froglet tier (frog run --vm, --il, --native): each
# must print its ```output block, or, without one, the same thing on every tier. frog publish does not run them (a
# package with native code has its examples shown without Run), so this is what keeps the pages true.
#
#   Packages/lilyframe/run-tests.sh                   # every package
#   Packages/lilyframe/run-tests.sh jsbridge host     # the named ones
#   TIERS="native" Packages/lilyframe/run-tests.sh     # the tiers the examples run on (default: native)
#   FROG=/path/to/frog KEEP=1 Packages/lilyframe/run-tests.sh
#
# The libraries come from Packages/lilyframe/build-natives.sh: <package>/native/<platform>/, and for cronet, whose real
# library no one has built yet, cronet/.native-test/<platform>/ (LilyFrame's stand-in). A package whose library is
# missing is reported and skipped, not failed. Nothing leaves the machine and neither these sources nor ~/.frog are
# touched: everything happens in a temporary folder with its own FROG_HOME.
set -euo pipefail

HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO="$(cd "$HERE/../.." && pwd)"
: "${FROG:?Set FROG to the full path of a native frog}"
[[ "$FROG" = /* && $("$FROG" --version) = *"native Froglet"* ]] || exit 64
export FROG_REPO_ROOT="${FROG_REPO_ROOT:-$REPO}"
[[ -x "$FROG" ]] || { echo "frog not found at $FROG (set FROG=…)" >&2; exit 64; }
TIERS="${TIERS:-native}"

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
mkdir "$WORK/home"
export FROG_HOME="$WORK/home" HOME="$WORK/home" USERPROFILE="$WORK/home"
unset FROG_REGISTRY FROG_TOKEN
trap '[[ "${KEEP:-0}" == "1" ]] && echo "kept: $WORK" || rm -rf "$WORK"' EXIT

# Writes each ```froglet run block of the pages as <dir>/doc_example_NN.flet, the ```output block that follows it
# (blank lines between allowed) as doc_example_NN.expected, and where it comes from as doc_example_NN.where.
split_examples() {
    local dir="$1"; shift
    awk -v dir="$dir" '
        FNR == 1 { page = FILENAME; sub(".*/", "", page) }
        /^```froglet run/ { n++; inside = 1; base = sprintf("%s/doc_example_%02d", dir, n)
                            printf "" > (base ".flet"); print page ":" FNR > (base ".where"); next }
        inside && /^```$/ { inside = 0; waiting = 1; next }
        inside { print > (base ".flet"); next }
        waiting && /^```output$/ { output = 1; waiting = 0; printf "" > (base ".expected"); next }
        output && /^```$/ { output = 0; next }
        output { print > (base ".expected"); next }
        waiting && NF { waiting = 0 }
    ' "$@"
}

# The pages of the C API are what the raw modules and the headers give.
python3 -I "$HERE/tools/c-api-pages.py" --check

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
        # Under Git Bash, the library wants the Windows form of the path (C:/…), not MSYS's (/tmp/…).
        site="$dir/testdata/site"
        [[ "$RID" == win-x64 ]] && site="$(cygpath -m "$site")"
        printf 'export fun siteFolder(): String { return "%s"; }\n' "$site" > "$dir/testdata/site_folder.flet"
    fi
    cd "$dir"
    "$FROG" install --plain --allow-capability ffi > "$WORK/$name.install.log" 2>&1 \
        || { cat "$WORK/$name.install.log"; echo "FAILED install: $name"; failed=1; continue; }
    # frog run and frog test do not map the project's own native library yet (FLET3102): the loader is told where.
    export "$LIBPATH_VAR=$dir/native/$RID${!LIBPATH_VAR:+:${!LIBPATH_VAR}}"
    # Nor does frog run --native pass it to the linker (-l<lib> without its folder): the compiler driver is told.
    export LIBRARY_PATH="$dir/native/$RID${LIBRARY_PATH:+:$LIBRARY_PATH}"
    echo "== $name"
    timeout 280 "$FROG" test --plain || { echo "FAILED tests: $name"; failed=1; }

    # Every runnable example of the README and the docs pages (```froglet run), with the ```output block after it.
    split_examples "$dir" "$dir/README.md" "$dir"/docs/*.md
    for example in "$dir"/doc_example_*.flet; do
        [[ -f "$example" ]] || continue
        base="${example%.flet}"
        label="$(head -1 "$base.where")"
        first=""
        # An example that says "// Not on --<tier> ..." in a comment line of its own is not run on that tier.
        not_on=" $(sed -n 's|^ *// Not on --\([a-z]*\).*|\1|p' "$example" | tr '\n' ' ')"
        ran=""
        for tier in $TIERS; do
            [[ "$not_on" == *" $tier "* ]] && continue
            ran="$ran $tier"
            out="$base.$tier.out"
            if ! timeout 280 "$FROG" run --plain "--$tier" "$(basename "$example")" > "$out" 2> "$base.$tier.err"; then
                echo "FAILED example $label on --$tier ($name)"; sed 's/^/    /' "$out" "$base.$tier.err" | head -20
                failed=1; continue
            fi
            # A program prints its lines with the system's line ending (CRLF on Windows); the pages show LF.
            tr -d '\r' < "$out" > "$out.lf" && mv "$out.lf" "$out"
            if [[ -f "$base.expected" ]] && ! diff -q "$base.expected" "$out" > /dev/null; then
                echo "FAILED example $label on --$tier ($name): it prints otherwise than its output block"
                { diff "$base.expected" "$out" || true; } | head -20; failed=1
            elif [[ -n "$first" ]] && ! diff -q "$base.$first.out" "$out" > /dev/null; then
                echo "FAILED example $label: --$tier prints otherwise than --$first ($name)"
                { diff "$base.$first.out" "$out" || true; } | head -20; failed=1
            fi
            [[ -n "$first" ]] || first="$tier"
        done
        echo "   example $label: ran on$ran"
    done
    cd "$HERE"
done

[[ ${#skipped[@]} -eq 0 ]] || echo "skipped (no library for $RID): ${skipped[*]}"
exit $failed
