#!/usr/bin/env bash
# FROG=/path/to/frog bash Tools/FletSelfHost/tests/kernel_packages.sh [scratch parent]
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
example=$(cd "$here/../../../Examples/modular/kernel-packages" && pwd)
frog=${FROG:?set FROG to a built frog}
work=$(mktemp -d "${1:-${TMPDIR:-/tmp}}/kernel-packages.XXXXXX")
work=$(cd "$work" && pwd -P)
export FROG_NO_CACHE=1 TMPDIR="$work"
v1="$work/1.0.0"
v2="$work/2.0.0"
bad="$work/broken"
app="$work/consumer"
other="$work/other"
separator=:
case "$OSTYPE" in msys*|cygwin*) separator=';' ;; esac

refuse() {
    local reason=$1 diagnostic
    shift
    if diagnostic=$("$@" 2>&1); then
        echo "Unexpected success: $*" >&2
        exit 1
    fi
    grep -Fq "$reason" <<< "$diagnostic" || { echo "$diagnostic" >&2; exit 1; }
}

# Run the installed modules together, including their private Froglet code.
run_app() {
    local registry=$1 project=$2 limit=$3 output
    FROGLET_LANGUAGES="$registry" "$frog" build --no-cache --target web "$project/main.flet" -o "$work/web"
    output=$(node "$here/shortcuts_web.mjs" "$work/web/totals.js")
    diff -u <(printf '%s\n' -2147483648 "$limit" 2147483648) <(echo "$output")
}

for project in "$app" "$other"; do
    mkdir "$project"
    cp "$example/app"/{project.pad,main.flet,math.wrapsum,math.capsum} "$project/"
done
cmp "$app/math.wrapsum" "$app/math.capsum"
export FROGLET_LANGUAGES=""
refuse "No workbench language claims '.capsum'" "$frog" lower --no-cache "$app/math.capsum"
bash "$example/install.sh" "$v1"
refuse "Already installed" bash "$example/install.sh" "$v1"
for piece in syntax.fgram sum.fgram; do
    [[ "$v1/wrapsum/$piece" -ef "$v1/capsum/$piece" ]]
done
[[ ! "$v1/wrapsum/kernel/add.flet" -ef "$v1/capsum/kernel/add.flet" ]]
export FROGLET_LANGUAGES="$v1"
for id in wrapsum capsum; do
    "$frog" lower --no-cache "$app/math.$id" > "$work/$id.lowered"
done
cmp "$work/wrapsum.lowered" "$work/capsum.lowered"
grep -Fq 'include "../kernel/add.flet" as ' "$work/capsum.lowered"
"$frog" check --no-cache --no-fix "$app/main.flet"
run_app "$v1" "$app" 100
echo "ok   shared syntax and identical lowering, independent implementations"

# Simulate a later release of capsum alone, with the same id, extension and module path.
mkdir "$v2"
cp -R "$v1/capsum" "$v2/"
sed 's/version = "1\.0\.0"/version = "2.0.0"/' "$v1/capsum/main.fgram" > "$v2/capsum/main.fgram"
sed 's/^const limit = 100;/const limit = 75;/' "$v1/capsum/kernel/add.flet" > "$v2/capsum/kernel/add.flet"
for version in 1.0.0 2.0.0; do
    "$frog" doc --no-cache "$work/$version/capsum/main.fgram" --json > "$work/book.json"
    grep -Fq "\"version\": \"$version\"" "$work/book.json"
done
run_app "$v2$separator$v1" "$app" 75
run_app "$v1$separator$v2" "$app" 100
mkdir -p "$other/.froglet/languages"
cp -R "$v2/capsum" "$other/.froglet/languages/"
run_app "$v1" "$other" 75
run_app "$v1" "$app" 100
echo "ok   registry order, project override, fallback for a different id and no version leak"

# A selected package cannot borrow a missing runtime from the next version or reach its sibling.
mkdir -p "$bad/capsum/kernel"
cp "$v1/capsum"/{language.json,main.fgram,syntax.fgram,sum.fgram} "$bad/capsum/"
cp -R "$v1/wrapsum" "$bad/"
export FROGLET_LANGUAGES="$bad$separator$v1"
refuse 'the file "kernel/add.flet" does not exist' "$frog" lower --no-cache "$app/math.capsum"
cp "$v1/capsum/kernel/add.flet" "$bad/capsum/kernel/"
for path in syntax.fgram kernel/add.flet; do
    sed "s|\"$path\"|\"../wrapsum/$path\"|" "$v1/capsum/main.fgram" > "$bad/capsum/main.fgram"
    refuse "\"../wrapsum/$path\" is outside the folder" "$frog" lower --no-cache "$app/math.capsum"
done
cp "$v1/capsum/main.fgram" "$bad/capsum/"
cat > "$bad/capsum/kernel/add.flet" <<'FLET'
include "../../wrapsum/kernel/add.flet" as sibling;
export fun add(left: Int, right: Int): Int { return sibling.add(left, right); }
FLET
refuse "FLET1738" "$frog" check --no-fix --no-cache "$app/main.flet"
echo "ok   missing module and out-of-package grammar, from and Froglet includes refused"
