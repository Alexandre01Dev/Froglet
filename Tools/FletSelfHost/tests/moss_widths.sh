#!/usr/bin/env bash
# The CSS of a sheet, compared whole: the width, platform and media blocks of the example Examples/Froglet/moss-widths, and
# each sheet of moss_sheets/, whose classes are named by what they declare, as LilyFrame's (its examples/moss hold the same
# sheets, MOSS_EXAMPLES=<that folder> compares them all). Then the default widths, a style that inherits, the frames of the
# animations, the classes a program is given, and two sheets that name a style and an animation alike. Only the MOSS part
# of the compiler is built, not the frog.
#
#   FROG=<a frog> bash Tools/FletSelfHost/tests/moss_widths.sh [work folder]
set -euo pipefail
frog=${FROG:?set FROG to a frog}
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/.." && pwd)
export FROG_REPO_ROOT="${FROG_REPO_ROOT:-$(cd "$root/../.." && pwd)}"
work=${1:-$(mktemp -d)}
"$root/../FrogCliSelfHost/assemble.sh" "$work/src" > /dev/null
cp "$here/moss_widths.flet" "$work/src/main.flet"
"$frog" build --native --dev --entry main -o "$work/moss-css" "$work/src/main.flet" > "$work/build.log" 2>&1 || { cat "$work/build.log"; exit 1; }

failed=0
check() { # <label> <expected> <got>
    if [ "$2" = "$3" ]; then echo "ok   $1"; else echo "FAIL $1"; diff <(echo "$2" | tr '}' '\n') <(echo "$3" | tr '}' '\n') || true; failed=1; fi
}
css() { MOSS_FILE=$1 "$work/moss-css" | tr -d '\n' | sed 's/@layer lf-page{:where(html).*underline}}//'; } # without the page's base
module() { MOSS_FILE=$1 MOSS_MODULE=1 "$work/moss-css"; }
classes() { grep -o 'lfm*-[a-z0-9-]*[0-9a-f]\{6\}' | sort -u; }

check "the example with widths, platforms and media" "$(tr -d '\n' < "$here/moss_widths.css")" "$(css "$here/../../../Examples/Froglet/moss-widths/page.moss")"
for sheet in "$here"/moss_sheets/*.moss ${MOSS_EXAMPLES:+"$MOSS_EXAMPLES"/*.moss}; do
    if [ "$(dirname "$sheet")" != "$here/moss_sheets" ] && grep -q @keyframes "$sheet"; then continue; fi # the names of its frames differ
    check "$(basename "$sheet")" "$(tr -d '\n' < "${sheet%.moss}.css")" "$(css "$sheet")"
    check "a program gets the classes of $(basename "$sheet"), and no other" "$(css "$sheet" | classes)" "$(module "$sheet" | classes)"
done

printf 'style a { padding: 1px; @compact { padding: 2px } @medium { padding: 3px } @wide { padding: 4px } }\n' > "$work/defaults.moss"
check "the widths of a sheet that declares none" "\
@media (max-width: 767.98px){{padding:2px;}}
@media (min-width: 768px) and (max-width: 1199.98px){{padding:3px;}}
@media (min-width: 1200px){{padding:4px;}}" \
    "$(css "$work/defaults.moss" | grep -o '@media ([^{]*{[^}]*}}' | sed 's/\.lf-[0-9a-f]*//')"

printf 'style a { animation: rise 140ms ease-out }\nstyle b { animation: none }\n@keyframes rise { to { opacity: 1 } 50%%, 25%% { opacity: 0.5 } from { opacity: 0; transform: translateY(6px) scale(0.98) } }\n@keyframes along { from { left: -35%% } to { left: 100%% } }\n' > "$work/frames.moss"
check "the frames of the animations, and the name that asks for them" "\
animation:lf-kf-rise-# 140ms ease-out 0ms 1 normal none
animation:none
@keyframes lf-kf-along-#{0%{left:-35%;}100%{left:100%;}}
@keyframes lf-kf-rise-#{0%{opacity:0;transform:translateY(6px) scale(0.98);}25%,50%{opacity:0.5;}100%{opacity:1;}}" \
    "$(css "$work/frames.moss" | sed 's/\(lf-kf-[a-z]*-\)[0-9a-f]\{6\}/\1#/g' | grep -o 'animation:[^;]*\|@keyframes [^{]*{\([^{}]*{[^}]*}\)*}')"

mkdir -p "$work/one" "$work/two"
printf 'style card { padding: 1px; animation: rise 1s; variant wide { color: red } }\nstyle same { gap: 3px }\n@keyframes rise { to { opacity: 1 } }\n' > "$work/one/a.moss"
printf 'style card { color: red; animation: rise 1s; variant wide { padding: 1px } }\nstyle same { gap: 3px }\n@keyframes rise { to { opacity: 0 } }\n' > "$work/two/b.moss"
check "of two sheets that name a style and an animation alike, only what they both say is shared" "\
.lf-#{gap:3px;}" \
    "$(comm -12 <(css "$work/one/a.moss" | tr '}' '\n' | grep '^\.lf\|{\.lf\|@keyframes' | sed 's/.*{\.lf/.lf/' | sort) <(css "$work/two/b.moss" | tr '}' '\n' | grep '^\.lf\|{\.lf\|@keyframes' | sed 's/.*{\.lf/.lf/' | sort) | sed 's/$/}/;s/lf-[0-9a-f]*{/lf-#{/')"
check "and each program gets its own card" "different" \
    "$([ "$(module "$work/one/a.moss" | sed -n '/fun card/,/^}/p' | classes)" = "$(module "$work/two/b.moss" | sed -n '/fun card/,/^}/p' | classes)" ] && echo alike || echo different)"

# A page of two sheets that say a rule alike, in both orders: what a style of the first settles on stays its own.
# <style> <property> <sheet> <sheet> <the states that hold, for grep -E>: what the last of the style's rules says.
mkdir -p "$work/first" "$work/second"
settled() {
    local own; own=$(module "$work/first/a.moss" | sed -n "/fun $1(/,/^}/p" | classes | paste -s -d '|' -)
    printf '%s\n%s\n' "$(css "$work/$3")" "$(css "$work/$4")" | tr '{}' '\n\n' | grep -A 1 -E "^(.* )?\.($own)$5\$" | grep -o -E "^(${2}|${2%%-*}):[^;]*" | tail -1
}
both() { echo "$(settled "$1" "$2" first/a.moss second/b.moss "${3:-}") $(settled "$1" "$2" second/b.moss first/a.moss "${3:-}")"; }
printf 'breakpoints { wide: 700px }
style board { display: none; direction: column; gap: 4px; @wide { display: flex; direction: row; gap: 9px; width: 7px } }
style edge { padding: 8px; padding-left: 2px }
style key { background: #111111; :hover { background: #222222 } :active { background: #333333 } }
style night { :hover { color: #444444 } @dark { color: #555555 } }
style shown { variant lit { gap: 1px; @wide { gap: 2px } } }\n' > "$work/first/a.moss"
printf 'breakpoints { wide: 500px }
style other { display: none; direction: column; padding: 8px }
style hovered { :hover { background: #222222 } @dark { color: #555555 } }
style once { @wide { width: 7px } }
style shown { variant lit { gap: 1px } }\n' > "$work/second/b.moss"
check "a breakpoint's direction holds, whichever sheet is last" "flex-direction:row flex-direction:row" "$(both board flex-direction)"
check "and its display" "display:flex display:flex" "$(both board display)"
check "a part holds after its whole" "padding-left:2px padding-left:2px" "$(both edge padding-left)"
check "a pressed key keeps its colour under the pointer" "background:#333333 background:#333333" "$(both key background '(:hover|:active)')"
check "a hovered one in the dark too" "color:#444444 color:#444444" "$(both night color '(:hover)?')"
check "and a variant under a breakpoint" "gap:2px gap:2px" "$(both shown gap)"
check "a breakpoint of one name and two widths is two" "" \
    "$(comm -12 <(css "$work/first/a.moss" | grep -o '@media (min.*' | classes) <(css "$work/second/b.moss" | grep -o '@media (min.*' | classes))"
check "what no order touches is shared" ".lf-#{gap:3px;}" \
    "$(printf 'style a { gap: 3px; padding: 1px; padding-top: 2px }\n' > "$work/first/c.moss"; printf 'style b { gap: 3px; padding: 1px }\n' > "$work/second/d.moss"
       comm -12 <(css "$work/first/c.moss" | tr '}' '\n' | sed 's/.*{\.lf/.lf/' | grep '^\.lf' | sort) <(css "$work/second/d.moss" | tr '}' '\n' | sed 's/.*{\.lf/.lf/' | grep '^\.lf' | sort) | sed 's/$/}/;s/lf-[0-9a-f]*{/lf-#{/')"

exit $failed
