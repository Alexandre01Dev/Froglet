#!/usr/bin/env bash
# Compare the ordinary and embedded readers through the self-hosted compiler.
# bash Tools/FrogCliSelfHost/tests/FrogletGrammar.sh /absolute/path/to/frog [scratch directory]
set -euo pipefail
frog=${1:?pass the self-hosted frog}
root=$(cd "$(dirname "$0")/../../.." && pwd)
work=$(mktemp -d "${2:-${TMPDIR:-/tmp}}/froglet-reader.XXXXXX")
cd "$work"
export FROG_NO_CACHE=1 NO_COLOR=1
mkdir -p froglet/text
printf 'not a grammar\n' > froglet.fgram
cp froglet.fgram froglet/text/flet-text.fgram
printf 'project reader {\n    include std\n    capability system "a test"\n    capability process "a test"\n}\n' > project.pad
cat > math.flet <<'EOF'
export fun twice(n: Int): Int { return n * 2 }
EOF
cat > main.flet <<'EOF'
import math as numbers
record Pair { x: Int, y: Int }
var p = Pair(x: 20, y: 1)
if (p.x > 0) { print("sum: ${numbers.twice(p.x + p.y)}") }
EOF
cp "$root/Examples/Froglet/hello.flet" "$root/Tools/FrogCliSelfHost/tests/page_values/"*.flet .
for source in *.flet; do
    for mode in 0 1; do
        FROG_FGRAM_PARSER=$mode "$frog" build --bytecode --no-cache -o "$mode.fletbc" "$source" > "$mode.log"
    done
    cmp 0.fletbc 1.fletbc
    echo "ok   $source: identical bytecode"
done
for source in 'print(9223372036854775808)' 'print(9223372036854775808px)' 'print(9223372036854775808%)' \
              'print("${9223372036854775808}")' 'var x = )' 'print(noSuchName)' 'for (a, a in items) {}'; do
    printf '%s\n' "$source" > bad.flet
    for mode in 0 1; do
        if FROG_FGRAM_PARSER=$mode "$frog" check --no-cache --no-fix bad.flet > "$mode.error" 2>&1; then
            echo "Unexpected acceptance: $source" >&2
            exit 1
        fi
        grep -Eq 'error FLET[0-9]+' "$mode.error"
        case "$source" in *9223372036854775808*) grep -q 'error FLET1002' "$mode.error";; esac
    done
    cmp 0.error 1.error
    echo "ok   $source: identical diagnostics"
done
