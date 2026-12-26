#!/usr/bin/env bash
# FROG=/path/to/self-hosted/frog bash Tools/FletSelfHost/tests/kernel_isolation.sh [scratch parent]
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
example=$(cd "$here/../../../Examples/modular/kernel-packages" && pwd)
frog=${FROG:?set FROG to a built self-hosted frog}
work=$(mktemp -d "${1:-${TMPDIR:-/tmp}}/kernel-isolation.XXXXXX")
work=$(cd "$work" && pwd -P)
export FROG_NO_CACHE=1 TMPDIR="$work" FROGLET_LANGUAGES="$work/languages"
bash "$example/install.sh" "$FROGLET_LANGUAGES"
mkdir "$work/app"
cp "$example/app"/{project.pad,math.wrapsum,math.capsum} "$work/app/"
cmp "$work/app/math.wrapsum" "$work/app/math.capsum"
entry="$work/app/main.flet"
cat > "$entry" <<'FLET'
include "math.wrapsum" as words;
include "math.capsum" as scores;
include std.yaml as yaml;
include std.json as json;

Int maximum = 2147483647;
print(words.increment(maximum));
print(scores.increment(maximum));
print(maximum + 1);
print(words.increment(41));
print(scores.increment(41));
print(words.increment(scores.increment(maximum)));
print(scores.increment(words.increment(41)));
print(json.encode(yaml.parse("value: 42")));
FLET

build() {
    local name=$1
    shift
    "$frog" build --no-cache --bytecode "$entry" -o "$work/$name.fletbc"
    "$frog" build --no-cache --target web "$entry" -o "$work/web"
    node "$here/shortcuts_web.mjs" "$work/web/totals.js" > "$work/$name.out"
    diff -u <(printf '%s\n' "$@" '{"value":42}') "$work/$name.out"
    echo "ok   $name: both languages, both call orders, Froglet and YAML to JSON"
}

# Keep paths and expression widths fixed: even spans, jumps and debug tables must match.
wrap="$FROGLET_LANGUAGES/wrapsum/kernel/add.flet"
cap="$FROGLET_LANGUAGES/capsum/kernel/add.flet"
build original -2147483648 100 2147483648 42 42 101 43
cp "$wrap" "$work/word.flet"
sed 's/int32(left) + int32(right)/int32(left) - int32(right)/' "$work/word.flet" > "$wrap"
build wrapsum 2147483646 100 2147483648 40 42 99 41
cp "$work/word.flet" "$wrap"
sed 's/return left + right;/return left - right;/' "$example/../kernels/froglet.kernel/capped.flet" > "$cap"
build capsum -2147483648 100 2147483648 42 40 101 41
node "$here/kernel_isolation.mjs" "$work"
