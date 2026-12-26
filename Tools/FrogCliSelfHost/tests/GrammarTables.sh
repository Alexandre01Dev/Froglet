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

# Test the guard outside Moss, including a mode change on the checked token.
cat > units.fgram <<'GRAMMAR'
language units { start = File }
tokens {
    token VALUE = /[a-zA-Z0-9.+%-]+/ finite push end
}
mode end {
    token END = ";" pop
}
rules {
    File = value:VALUE END EOF
}
lower {
    File = "print(42);"
}
GRAMMAR
for text in '1em' '+.5%' '-25.25px' '1e500' '.' '2..1' 'em' "$(printf '%0310d' 0 | tr 0 9)px"; do
    printf '%s;' "$text" > number.units
    for mode in 0 1; do
        if FROG_FGRAM_TABLES=$mode "$frog" lower number.units > "$mode.result" 2>&1; then
            case "$text" in 1em|+.5%|-25.25px) grep -q 'print(42)' "$mode.result";; *) exit 1;; esac
        else
            case "$text" in 1em|+.5%|-25.25px) cat "$mode.result"; exit 1;; esac
            grep -q 'FLW1001' "$mode.result"
        fi
    done
    cmp 0.result 1.result
done
for declaration in 'skip SPACE = / +/ finite' 'token WORD = "abc" finite' 'token N = /[0-9]+/ finite finite' 'words "go" finite'; do
    sed "s@token VALUE = .*@${declaration}@" units.fgram > invalid.fgram
    if "$frog" doc invalid.fgram > invalid.result 2>&1; then exit 1; fi
    grep -q 'finite' invalid.result
done
echo 'ok   finite decimals, overflow, mode changes and invalid declarations'

# The check travels with a renamed token and distinguishes declarations in separate pieces.
cat > digits.fgram <<'GRAMMAR'
tokens { token DIGITS = /[0-9]+/ numeric }
GRAMMAR
cat > units.fgram <<'GRAMMAR'
language units { start = File }
include "digits.fgram" { DIGITS = VALUE }
include "other.fgram"
rules { File = VALUE EOF }
lower { File = "print(42);" }
GRAMMAR
sed 's/DIGITS/VALUE/' digits.fgram > other.fgram
printf '9223372036854775808' > number.units
for mode in 0 1; do
    if FROG_FGRAM_TABLES=$mode "$frog" lower number.units > "$mode.result" 2>&1; then exit 1; fi
    grep -q 'FLW1001' "$mode.result"
done
cmp 0.result 1.result
sed 's/DIGITS/VALUE/;s/numeric/finite/' digits.fgram > other.fgram
if "$frog" doc units.fgram > invalid.result 2>&1; then exit 1; fi
grep -q "token 'VALUE' is declared differently" invalid.result
for declaration in 'skip SPACE = / +/ numeric' 'token WORD = "abc" numeric' 'words "go" numeric' \
                   'token N = /[0-9]+/ numeric numeric' 'token N = /[0-9]+/ numeric finite' 'token N = /[0-9]+/ finite numeric'; do
    printf 'language invalid { start = File }\ntokens { %s }\nrules { File = EOF }\n' "$declaration" > invalid.fgram
    if "$frog" doc invalid.fgram > invalid.result 2>&1; then exit 1; fi
    grep -q 'numeric' invalid.result
done
echo 'ok   numeric checks on renamed tokens, conflicting declarations and invalid options'
