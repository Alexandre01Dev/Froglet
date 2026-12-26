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
for path in translate/example.sums translate/example.words grammar-doc/answer.tally \
            division/{integer,decimal,symbolic}/example.calc; do
    for mode in 0 1; do
        FROG_CORE_TREE=$mode "$frog" build --bytecode --no-cache -o "$work/$mode.fletbc" "$examples/$path" > /dev/null
    done
    cmp "$work/0.fletbc" "$work/1.fletbc"
    echo "ok   $path: identical bytecode"
done
cp "$examples/translate/"{project.pad,sums.fgram} "$work/"
for source in 'show 9223372036854775808' 'show 3 + )' 'show ?'; do
    echo "$source" > "$work/bad.sums"
    for mode in 0 1; do
        if FROG_CORE_TREE=$mode "$frog" check --no-cache --no-fix "$work/bad.sums" > "$work/$mode.error" 2>&1; then
            echo "Unexpected acceptance: $source" >&2
            exit 1
        fi
        grep -Eq 'error (FLET|FLW)[0-9]+' "$work/$mode.error"
    done
    cmp "$work/0.error" "$work/1.error"
    echo "ok   $source: identical diagnostic"
done
