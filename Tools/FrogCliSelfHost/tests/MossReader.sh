#!/usr/bin/env bash
# bash Tools/FrogCliSelfHost/tests/MossReader.sh /absolute/path/to/frog [scratch directory]
set -euo pipefail
frog=${1:?pass the self-hosted frog}
root=$(cd "$(dirname "$0")/../../.." && pwd)
work=$(mktemp -d "${2:-${TMPDIR:-/tmp}}/moss-reader.XXXXXX")
export FROG_REPO_ROOT="$root" HOME="$work/home" USERPROFILE="$work/home" NO_COLOR=1 FROG_NO_CACHE=1
mkdir -p "$HOME"
cd "$work"
printf 'project sheets {\n    include std\n}\n' > project.pad
printf 'This must never be loaded.\n' > moss.fgram
cat > main.fletx <<'FLETX'
include std.dom;
include "theme.moss" as theme;
export fun App(): Node { return <article class={theme.card}>Card</article>; }
FLETX
cat > theme.moss <<'MOSS'
tokens {
    color.accent: #356
    space.unit: 4px
}
style card {
    padding: space.unit
    color: color.accent
    :hover { opacity: 0.5 }
}
MOSS
for mode in 0 1; do
    export FROG_FGRAM_MOSS=$mode
    "$frog" build --bytecode --no-cache -o "$mode.fletbc" main.fletx > "$mode.log"
    "$frog" build --target web --no-cache -o "$mode" main.fletx >> "$mode.log"
done
cmp 0.fletbc 1.fletbc
test -s 0/main.css
grep -q ':hover' 0/main.css
diff -r 0 1
echo 'ok   identical module bytecode and web assets, including CSS'
for sheet in 'style card { width: 0' 'style card { width: ; }' 'style card { width: 42oops }' \
             'style card { :hvoer {} }' 'style card { colr: red }' 'style card {} style card {}' \
             "style card { width: $(printf '%0310d' 0 | tr 0 9)px }"; do
    printf '%s\n' "$sheet" > theme.moss
    for mode in 0 1; do
        if FROG_FGRAM_MOSS=$mode "$frog" check --no-cache --no-fix main.fletx > "$mode.error" 2>&1; then
            echo "unexpected acceptance: $sheet" >&2
            exit 1
        fi
        grep -q 'theme.moss' "$mode.error"
    done
    cmp 0.error 1.error
done
echo 'ok   identical lexical, syntax and resolution diagnostics'
large=$(printf '%0308d' 0 | tr 0 9)
for expr in "$large% * 10" "calc($large% * 10)" "$large% + $large%"; do
    printf 'style card { width: %s }\n' "$expr" > theme.moss
    for mode in 0 1; do
        if FROG_FGRAM_MOSS=$mode "$frog" check --no-cache --no-fix main.fletx > "$mode.error" 2>&1; then
            echo 'unexpected acceptance of an overflowing calculation' >&2
            exit 1
        fi
        grep -q 'LF1117' "$mode.error"
    done
    cmp 0.error 1.error
done
echo 'ok   overflowing calculations report LF1117 in both readers'
