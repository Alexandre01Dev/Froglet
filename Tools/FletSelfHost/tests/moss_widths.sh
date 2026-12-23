#!/usr/bin/env bash
# The CSS of a sheet's width, platform and media blocks: the example Examples/Froglet/moss-widths, compared whole, then
# the default widths, a style that inherits, and what a theme's rules weigh against what the style that inherits them
# writes. Only the MOSS part of the compiler is built, not the frog.
#
#   FROG=<a frog> bash Tools/FletSelfHost/tests/moss_widths.sh [work folder]
set -euo pipefail
frog=${FROG:?set FROG to a frog}
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/.." && pwd)
work=${1:-$(mktemp -d)}
"$root/../FrogCliSelfHost/assemble.sh" "$work/src" > /dev/null
cp "$here/moss_widths.flet" "$work/src/main.flet"
"$frog" build --native --dev --entry main -o "$work/moss-css" "$work/src/main.flet" > "$work/build.log" 2>&1 || { cat "$work/build.log"; exit 1; }

failed=0
check() { # <label> <expected> <got>
    if [ "$2" = "$3" ]; then echo "ok   $1"; else echo "FAIL $1"; diff <(echo "$2") <(echo "$3") || true; failed=1; fi
}

example="$here/../../../Examples/Froglet/moss-widths/page.moss"
check "the whole base layer of the example" "$(cat "$here/moss_widths.css")" \
    "$(MOSS_FILE=$example "$work/moss-css" | sed -n '/^@layer lf-base{/,$p' | sed '/^@layer lf-variants/,$d' | sed '/^$/d')"

printf 'style a { padding: 1px; @compact { padding: 2px } @medium { padding: 3px } @wide { padding: 4px } }\n' > "$work/defaults.moss"
check "the widths of a sheet that declares none" "\
@media (max-width: 767.98px){.moss-a{padding:2px;}}
@media (min-width: 768px) and (max-width: 1199.98px){.moss-a{padding:3px;}}
@media (min-width: 1200px){.moss-a{padding:4px;}}" \
    "$(MOSS_FILE=$work/defaults.moss "$work/moss-css" | grep -o '@media ([^{]*{.moss-a{[^}]*}}')"

# Equal weights, so the last rule that applies wins: b keeps its own colours in the dark, and what it leaves to a follows
# the theme. (The last brace closes the layer.)
printf 'tokens { ink: #111111; paper: #ffffff }\ntokens @dark { ink: #eeeeee; paper: #000000 }\nstyle a { color: ink; background: paper; :hover { color: ink } }\nstyle b extends a { color: #ff0000; :hover { color: #00ff00 } }\n' > "$work/themes.moss"
check "a style's own colours after the themed ones it inherits" "\
.moss-b{color:#111111;background:#ffffff;}
:where(:root[data-theme=dark]) .moss-b{color:#eeeeee;background:#000000;}
@media (prefers-color-scheme:dark){:where(:root:not([data-theme])) .moss-b{color:#eeeeee;background:#000000;}}
.moss-b{color:#ff0000;}
.moss-b:hover{color:#111111;}
:where(:root[data-theme=dark]) .moss-b:hover{color:#eeeeee;}
@media (prefers-color-scheme:dark){:where(:root:not([data-theme])) .moss-b:hover{color:#eeeeee;}}
.moss-b:hover{color:#00ff00;}}" \
    "$(MOSS_FILE=$work/themes.moss "$work/moss-css" | grep '\.moss-b[:{]')"

exit $failed
