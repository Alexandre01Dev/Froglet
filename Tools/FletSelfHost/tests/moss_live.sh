#!/usr/bin/env bash
# Live tokens (Moss/MossLive.flet): the CSS of each sheet of moss_live/ whose values read their tokens, compared whole, and
# the tokens that stay as built with the reason; then, for those sheets, the ones of moss_sheets/ and every .moss file of
# Examples/: a rule reads no property that the root does not define, a program is given the classes of the CSS, and the
# mistakes are those found without live tokens. Only the MOSS part of the compiler is built, not the frog.
#
#   FROG=<a frog> bash Tools/FletSelfHost/tests/moss_live.sh [work folder]
#
# MOSS_PROGRAM=<the program moss_widths.sh built from these sources> uses it instead of building it.
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/.." && pwd)
work=${1:-$(mktemp -d)}
mkdir -p "$work"
program=${MOSS_PROGRAM:-}
if [ -z "$program" ]; then
    frog=${FROG:?set FROG to a frog}
    program=$work/moss-css
    "$root/../FrogCliSelfHost/assemble.sh" "$work/src" > /dev/null
    cp "$here/moss_widths.flet" "$work/src/main.flet"
    "$frog" build --native --dev --entry main -o "$program" "$work/src/main.flet" > "$work/build.log" 2>&1 || { cat "$work/build.log"; exit 1; }
fi

failed=0
check() { # <label> <expected> <got>
    if [ "$2" = "$3" ]; then echo "ok   $1"; else echo "FAIL $1"; diff <(echo "$2" | tr '}' '\n') <(echo "$3" | tr '}' '\n') || true; failed=1; fi
}
css() { MOSS_LIVE=${2-1} MOSS_FILE=$1 "$program" | tr -d '\n' | sed 's/@layer lf-page{:where(html).*underline}}//'; } # without the page's base
classes() { grep -o 'lfm*-[a-z0-9-]*[0-9a-f]\{6\}' | grep -v '^lf-kf-' | sort -u; } # the frames of an animation are no class
mistakes() { MOSS_LIVE=$2 MOSS_FILE=$1 "$program" | grep '^LF[0-9]*: ' || true; }

for sheet in "$here"/moss_live/*.moss; do
    name=$(basename "$sheet" .moss)
    if [ "${MOSS_WRITE:-}" != "" ]; then # writes what is expected, to be read before it is committed
        css "$sheet" | sed 's/}/}\n/g' > "${sheet%.moss}.css"
        MOSS_LIST=1 MOSS_LIVE=1 MOSS_FILE=$sheet "$program" > "${sheet%.moss}.list"
    fi
    check "$name: the values read their tokens" "$(tr -d '\n' < "${sheet%.moss}.css")" "$(css "$sheet")"
    check "$name: the tokens, and what stays as built" "$(cat "${sheet%.moss}.list")" "$(MOSS_LIST=1 MOSS_LIVE=1 MOSS_FILE=$sheet "$program")"
    check "$name: no rule reads a token without the option" "0" "$(css "$sheet" "" | grep -c 'var(--lf-' || true)"
done

sheets=0; undefined=""; other=""; differ=""
while read -r sheet; do
    sheets=$((sheets + 1))
    text=$(css "$sheet")
    # What a theme's own property, unset, gives way to is beside it: --lf-ink--dark.
    lost=$(comm -13 <(grep -o '[{;]--lf-[^:;{}]*:' <<< "$text" | tr -d '{;:' | sort -u) <(grep -o 'var(--lf-[^),]*' <<< "$text" | sed 's/var(//' | sort -u) | grep -v -E -- '--(dark|light)$' || true)
    [ -z "$lost" ] || undefined="$undefined $sheet: $lost"
    module=$(MOSS_LIVE=1 MOSS_MODULE=1 MOSS_FILE=$sheet "$program")
    # Some sheets of LilyFrame's are none that a program can include.
    [ "$module" = "no module" ] || [ "$(classes <<< "$text")" = "$(classes <<< "$module")" ] || other="$other $sheet"
    [ "$(mistakes "$sheet" 1)" = "$(mistakes "$sheet" "")" ] || differ="$differ $sheet"
done < <(find "$here/moss_live" "$here/moss_sheets" "$root/../../Examples" ${MOSS_EXAMPLES:+"$MOSS_EXAMPLES"} -name '*.moss' | sort)
check "every property read in $sheets sheets is defined on the root" "" "$undefined"
check "a program gets the classes of the CSS" "" "$other"
check "the mistakes are the same" "" "$differ"

printf 'tokens { space: 8px; ink: #112233 }\nstyle a { padding: space * ink; color: space; margin: nope; @medium { color: space } }\n' > "$work/wrong.moss"
check "a wrong value is a mistake with live tokens too" "$(mistakes "$work/wrong.moss" "")" "$(mistakes "$work/wrong.moss" 1)"
check "and there are some" "4" "$(mistakes "$work/wrong.moss" 1 | wc -l | tr -d ' ')"

exit $failed
