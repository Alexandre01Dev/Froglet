#!/usr/bin/env bash
# bash Tools/FrogCliSelfHost/tests/GrammarTables.sh /absolute/path/to/frog [scratch directory]
set -euo pipefail
frog=${1:?pass the self-hosted frog}
root=$(cd "$(dirname "$0")/../../../Examples/modular" && pwd)
work=$(mktemp -d "${2:-${TMPDIR:-/tmp}}/grammar-tables.XXXXXX")
cd "$work"
export NO_COLOR=1 FROG_NO_CACHE=1
for source in translate/example.{sums,words} units/main.units indentation/main.steps \
              grammar-doc/answer.tally temperatures/main.temp division/{integer,decimal,symbolic}/example.calc \
              file-languages/{today,legacy/report,legacy/winter/night}.temp; do
    for mode in 0 1; do
        export FROG_FGRAM_TABLES=$mode
        "$frog" lower "$root/$source" > "$mode.flet"
        "$frog" lower --map "$root/$source" > "$mode.map"
        "$frog" build --bytecode --no-cache -o "$mode.fletbc" "$root/$source" > "$mode.log"
    done
    for suffix in flet map fletbc; do cmp "0.$suffix" "1.$suffix"; done
    echo "ok   $source: identical lowering, source map and bytecode"
done
cp "$root/units/"{units.fgram,project.pad} .
for text in 'walk 1s' 'show 2m + 3s' 'show 2m +' 'show @' ''; do
    printf '%s\n' "$text" > bad.units
    for mode in 0 1; do
        if FROG_FGRAM_TABLES=$mode "$frog" check --no-cache --no-fix bad.units > "$mode.error" 2>&1; then
            echo "Unexpected acceptance: $text" >&2
            exit 1
        fi
        grep -Eq 'error (FLW|FLINT)[0-9]+' "$mode.error"
    done
    cmp 0.error 1.error
    echo "ok   $text: identical diagnostics"
done
