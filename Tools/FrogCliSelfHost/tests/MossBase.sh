#!/usr/bin/env bash
# FLET1355: a page whose .moss files do not agree on the `page { }` section has the MOSS base everywhere, and `frog build`
# (web, a library's page) and `frog embed` say so, once, naming the files without the section. Files that agree say nothing.
#
#   bash Tools/FrogCliSelfHost/tests/MossBase.sh <native frog> <work folder>
#
# <native frog>: a frog built from this tree (selfcompile.sh's frog-next). One `FAIL` line per failing check, then
# `N of M checks passed`; exit 0 when all do.
set -u
usage="usage: MossBase.sh <native frog> <work folder>"
frog=${1:?$usage}
work=${2:?$usage}
root=$(cd "$(dirname "$0")/../../.." && pwd)
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
mkdir -p "$work/home"; work=$(cd "$work" && pwd)
export FROG_REPO_ROOT=$root HOME=$work/home USERPROFILE=$work/home
unset FROGLET_MOSS_TOKENS FROG_FORMAT
passed=0; total=0
check() { # check <name> <expected> <got>
    total=$((total + 1))
    if [ "$2" = "$3" ]; then passed=$((passed + 1)); echo "ok   $1"
    else echo "FAIL $1"; diff <(echo "$2") <(echo "$3") | head -12; fi
}
page() { # page <folder> <sheet>...: a page of these sheets, `+` before those that have a section
    local folder=$work/$1; shift; mkdir -p "$folder"
    { echo 'include std.dom;'
      for sheet in "$@"; do echo "include \"${sheet#+}.moss\" as ${sheet#+};"; done
      echo 'export fun App(): Node {'
      echo "    return <div class={${1#+}.box}><p>{\"one\"}</p><p>{\"two\"}</p></div>;"
      echo '}'; } > "$folder/app.fletx"
    for sheet in "$@"; do
        { [ "$sheet" = "${sheet#+}" ] || echo 'page { body { margin: 0 } }'; echo 'style box { gap: 0 }'; } > "$folder/${sheet#+}.moss"
    done
}
said() { grep -o 'warning FLET1355: .*' <<< "$1"; }
web() { timeout 300 "$frog" build --target web "$work/$1/app.fletx" -o "$work/$1/out" "${@:2}" 2>&1; echo "exit $?"; }
rule="so the MOSS base applies to the whole page: a bare \`div\` is a row."

page one +a b
one=$(web one)
check a-file-without-is-named "warning FLET1355: b.moss has no \`page { }\` section, $rule Add a section to it, or remove it from the others." "$(said "$one")"
check and-the-page-is-built "exit 0" "$(tail -1 <<< "$one")"
check quiet-says-nothing "" "$(said "$(web one --quiet)")"
library=$(cd "$work/one" && timeout 300 "$frog" build --lib app.fletx --shared 2>&1)
check a-page-built-as-a-library-says-it-once "1" "$(grep -c 'warning FLET1355: b\.moss has' <<< "$library")"
page two a +b c
check two-are-named "warning FLET1355: a.moss and c.moss have no \`page { }\` section, $rule Add a section to them, or remove it from the others." "$(said "$(web two)")"
page many a b +c d e
check of-many-two-are-named "warning FLET1355: a.moss, b.moss and 2 others have no \`page { }\` section, $rule Add a section to them, or remove it from the others." "$(said "$(web many)")"
page all +a +b
check all-with-it-say-nothing "" "$(said "$(web all)")"
page none a b
check none-with-it-say-nothing "" "$(said "$(web none)")"
check embed-says-it-too "1" "$(timeout 300 "$frog" embed "$work/one/app.fletx" -o "$work/one/embedded" 2>&1 | grep -c 'FLET1355.*b\.moss')"
check the-code-is-explained "1" "$("$frog" explain FLET1355 2>&1 | grep -c 'page { body { margin: 0 } }')"

echo "$passed of $total checks passed"
[ "$passed" -eq "$total" ]
