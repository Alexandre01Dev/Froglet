#!/usr/bin/env bash
# bash Tools/FrogCliSelfHost/tests/CoreSyntax.sh /path/to/frog [work folder]
# grammar_pieces.sh checks that each supported example actually takes the direct path.
set -euo pipefail
frog=${1:?pass the self-hosted frog}
root=$(cd "$(dirname "$0")/../../.." && pwd)
work=${2:-$(mktemp -d)}
mkdir -p "$work"
work=$(cd "$work" && pwd -P)
examples="$root/Examples/modular"
types="$root/Tools/FletSelfHost/tests/grammar_pieces/types"
compare_bytecode() {
    local path=$1
    for mode in 0 1; do
        FROG_CORE_TREE=$mode "$frog" build --bytecode --no-cache -o "$work/$mode.fletbc" "$path" > /dev/null
    done
    cmp "$work/0.fletbc" "$work/1.fletbc"
    echo "ok   ${path#"$root"/}: identical bytecode"
}
for path in translate/example.sums translate/example.words grammar-doc/answer.tally countdown/example.count \
            functions/example.scale division/{integer,decimal,symbolic}/example.calc; do
    compare_bytecode "$examples/$path"
done
compare_bytecode "$types/example.shapes"
handlers="$root/Tools/FletSelfHost/tests/grammar_pieces/handlers"
compare_bytecode "$handlers/example.guard"
FROG_CORE_TREE=1 "$frog" build --target web --no-cache -o "$work/handlers" "$handlers/example.guard" > /dev/null
node "$root/Tools/FletSelfHost/tests/shortcuts_web.mjs" "$work/handlers/handlers.js" > "$work/handlers.txt"
diff -u <(printf '0\n2\n4\nincomplete\ndone\n') "$work/handlers.txt"
echo "ok   range, throw, catch and finally"
FROG_CORE_TREE=1 "$frog" build --target web --no-cache -o "$work/shapes" "$types/example.shapes" > /dev/null
node "$root/Tools/FletSelfHost/tests/shortcuts_web.mjs" "$work/shapes/shapes.js" > "$work/shapes.txt"
diff -u <(printf '3\n4\n') "$work/shapes.txt"
echo "ok   shapes: record fields and enum construction"
FROG_CORE_TREE=1 "$frog" build --target web --no-cache -o "$work/web" "$examples/countdown/example.count" > /dev/null
node "$root/Tools/FletSelfHost/tests/shortcuts_web.mjs" "$work/web/countdown.js" > "$work/countdown.txt"
diff -u <(printf '12\n9\n21\n') "$work/countdown.txt"
echo "ok   countdown: even sum, odd sum and total"
FROG_CORE_TREE=1 "$frog" build --target web --no-cache -o "$work/functions" "$examples/functions/example.scale" > /dev/null
node "$root/Tools/FletSelfHost/tests/shortcuts_web.mjs" "$work/functions/functions.js" > "$work/functions.txt"
diff -u <(printf '42\n18\n') "$work/functions.txt"
echo "ok   functions: triple and twice"
check_error() {
    local path=$1 source=$2
    echo "$source" > "$path"
    for mode in 0 1; do
        if FROG_CORE_TREE=$mode "$frog" check --no-cache --no-fix "$path" > "$work/$mode.error" 2>&1; then
            echo "Unexpected acceptance: $source" >&2
            exit 1
        fi
        grep -Eq 'error (FLET|FLW)[0-9]+' "$work/$mode.error"
    done
    cmp "$work/0.error" "$work/1.error"
    echo "ok   $source: identical diagnostic"
}
cp "$examples/translate/"{project.pad,sums.fgram} "$work/"
for source in 'show 9223372036854775808' 'show 3 + )' 'show ?'; do
    check_error "$work/bad.sums" "$source"
done
mkdir -p "$work/countdown"
cp "$examples/countdown/"{project.pad,count.fgram} "$work/countdown/"
check_error "$work/countdown/bad.count" 'let n = 1; while n > 0 { set n = missing; }'
check_error "$work/countdown/bad.count" 'let return = 1;'
mkdir -p "$work/types"
cp "$types"/{project.pad,shapes.fgram} "$work/types/"
check_error "$work/types/bad.shapes" 'point Point x y make p Point x 3 y 4 show p missing'
check_error "$work/types/bad.shapes" 'point Point x y shape Shape Empty At Point make p Point x 3 y 4 wrap s Shape Missing p'
check_error "$work/types/bad.shapes" 'point Point return y'
mkdir -p "$work/guard"
cp "$handlers"/{project.pad,guard.fgram} "$work/guard/"
check_error "$work/guard/bad.guard" 'attempt i until 6 by 2 fail missing catch if finally done'
