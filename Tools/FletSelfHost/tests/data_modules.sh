#!/usr/bin/env bash
# std.csv, std.dataset, std.dotenv, std.ini, std.kdl, std.toml, std.xml and std.yaml (Docs/DATA.md): one program per
# module, data_modules/<name>.flet, against what the C# frog prints (data_modules/<name>.txt), then the two examples that
# use them, and each module's text against the host surface's copy of it.
#
#   FROG="<a frog> run" bash Tools/FletSelfHost/tests/data_modules.sh [work folder]
#   CSFROG=<the C# frog> bash Tools/FletSelfHost/tests/data_modules.sh --record
#
# FROG is the command that runs a program. A first line `== <program> [0]`, which a runner of pages may print, is left out.
set -uo pipefail
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
names="csv dataset dotenv ini kdl toml xml yaml"
example=$root/Examples/modular/data/runtime.flet
if [ "${1:-}" = "--record" ]; then
    for name in $names; do "${CSFROG:?}" run --vm "$here/data_modules/$name.flet" > "$here/data_modules/$name.txt" || exit 1; done
    "$CSFROG" run --vm "$example" > "$here/data_modules/runtime.txt"
    exit $?
fi
frog=${FROG:?set FROG to a command that runs a .flet file}
passed=0; total=0
check() { # <name> <expected> <got>
    total=$((total + 1))
    if [ "$2" = "$3" ]; then passed=$((passed + 1)); echo "ok   $1"
    else echo "FAIL $1"; diff <(echo "$2") <(echo "$3") | head -20; fi
}
answer() { (cd "$(dirname "$1")" && $frog "$1" 2>&1) | grep -v '^== .* \[0\]$'; } # <program>
for name in $names; do
    check "std.$name" "$(cat "$here/data_modules/$name.txt")" "$(answer "$here/data_modules/$name.flet")"
    # One line per field, a backslash doubled.
    check "std.$name in the host surface" "$(cat "$root/Tools/FletSelfHost/Bundled/std.$name/$name.flet")" \
        "$(awk -F '\t' -v module="std.$name" '$1 == "generatedSource" && $2 == module { sub(/^[^\t]*\t[^\t]*\t/, ""); gsub(/\t/, "\n"); gsub(/\\\\/, "\\"); print }' "$root/Tools/FrogCliSelfHost/surface/cli-host-surface.txt")"
done
check "Examples/modular/data/runtime.flet" "$(cat "$here/data_modules/runtime.txt")" "$(answer "$example")"
# The other example reads a file with std.fs, which a page does not have.
environment=$(answer "$root/Examples/modular/environment/main.flet")
case $environment in
    *FLET1725*std.fs*) echo "skip Examples/modular/environment/main.flet: std.fs does not exist for this frog" ;;
    *) check "Examples/modular/environment/main.flet" "$(printf 'Froglet demo\neu\n9090')" "$environment" ;;
esac
echo "$passed of $total checks passed"
[ "$passed" = "$total" ]
