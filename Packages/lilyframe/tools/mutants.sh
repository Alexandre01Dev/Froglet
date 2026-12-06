#!/usr/bin/env bash
# Runs tools/mutants.tsv: each mutant applied to a copy of its package, whose tests must then fail ("killed").
# A mutant whose tests still pass ("SURVIVED") is a gap in the tests, or a change that is equivalent.
#
#   FROG=/path/to/frog Packages/lilyframe/tools/mutants.sh [package…]
#
# The libraries come from Packages/lilyframe/build-natives.sh (<package>/native/<platform>/, cronet/.native-test/).
set -euo pipefail

HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
FROG="${FROG:?set FROG to a frog}"
case "$(uname -s)-$(uname -m)" in
    Linux-x86_64) RID=linux-x64 ;;
    Darwin-arm64) RID=osx-arm64 ;;
    MINGW*-x86_64|MSYS*-x86_64|CYGWIN*-x86_64) RID=win-x64 ;;
    *) echo "no LilyFrame build for $(uname -s)-$(uname -m)" >&2; exit 64 ;;
esac
WORK="$(mktemp -d "${TMPDIR:-/tmp}/lilyframe-mutants.XXXXXX")"
export FROG_HOME="$WORK/home"
unset FROG_REGISTRY FROG_TOKEN
trap 'rm -rf "$WORK"' EXIT

WANTED=" $* "
killed=0
survived=0
n=0
while IFS=$'\t' read -r package file text replacement; do
    [[ -z "$package" || "$package" == \#* ]] && continue
    [[ "$WANTED" == "  " || "$WANTED" == *" $package "* ]] || continue
    n=$((n + 1))
    natives="$HERE/$package/native/$RID"
    [[ -d "$natives" ]] || natives="$HERE/$package/.native-test/$RID"
    [[ -d "$natives" ]] || { echo "no library for $package in $RID" >&2; exit 1; }
    dir="$WORK/m$n"
    cp -R "$HERE/$package" "$dir"
    rm -rf "$dir/.frog" "$dir/frog.lock" "$dir/.native-test"
    mkdir -p "$dir/native/$RID"
    cp "$natives"/* "$dir/native/$RID/"
    if [[ -f "$dir/testdata/site_folder.flet" ]]; then
        # Under Git Bash, the library wants the Windows form of the path (C:/…), not MSYS's (/tmp/…).
        site="$dir/testdata/site"
        [[ "$RID" == win-x64 ]] && site="$(cygpath -m "$site")"
        printf 'export fun siteFolder(): String { return "%s"; }\n' "$site" > "$dir/testdata/site_folder.flet"
    fi
    python3 -I - "$dir/$file" "$text" "$replacement" <<'PY'
import sys
path, old, new = sys.argv[1], sys.argv[2], sys.argv[3]
source = open(path, encoding="utf-8").read()
if source.count(old) != 1:
    sys.exit(f"{path}: the text occurs {source.count(old)} times: {old}")
open(path, "w", encoding="utf-8").write(source.replace(old, new))
PY
    (
        cd "$dir"
        "$FROG" install --plain --allow-capability ffi > install.log 2>&1 || { cat install.log; exit 2; }
        PATH="$dir/native/$RID:$PATH" LD_LIBRARY_PATH="$dir/native/$RID" DYLD_LIBRARY_PATH="$dir/native/$RID" \
            timeout 280 "$FROG" test --plain > test.log 2>&1
    ) && status=0 || status=$?
    if [[ $status -eq 0 ]]; then
        survived=$((survived + 1))
        printf 'SURVIVED %s/%s: %s  =>  %s\n' "$package" "$file" "$text" "$replacement"
    else
        killed=$((killed + 1))
        printf 'killed   %s/%s: %s  =>  %s\n' "$package" "$file" "$text" "$replacement"
    fi
    rm -rf "$dir"
done < "$HERE/tools/mutants.tsv"
echo "$killed of $n killed, $survived survived"
