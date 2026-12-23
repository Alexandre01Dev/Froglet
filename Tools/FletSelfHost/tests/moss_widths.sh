#!/usr/bin/env bash
# The CSS of a sheet's width, platform and media blocks: the example Examples/Froglet/moss-widths, compared whole, then
# the default widths and a style that inherits. Only the MOSS part of the compiler is built, not the frog.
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

exit $failed
