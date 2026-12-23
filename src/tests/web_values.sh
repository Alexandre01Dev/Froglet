#!/usr/bin/env bash
# The values of the web target of the frog written in Froglet against the C# virtual machine: each program of
# web_values/ is built with `frog build --target web`, run with node (tests/shortcuts_web.mjs), and must print
# web_values/<name>.expected, what the C# virtual machine (`frog run --vm`, the reference) prints, then "[exit <status>]",
# then "[error <first FLET code>]" when it failed, as tests/backends does.
#   field-defaults   a class's field defaults (Int, String, Float from an Int, Bool, an Int past 2^53, null, empty
#                    List and Map, inherited): the page holds the default values themselves (qwen audit Q1)
#   error-members    code and message of an Error made, thrown or raised at run time, and its text in print, str,
#                    interpolation and a List (qwen audit Q2, Q3)
#
#   Tools/FletSelfHost/tests/web_values.sh <native frog> <work folder>
#   Tools/FletSelfHost/tests/web_values.sh expected <C# frog>        (writes web_values/*.expected again)
#
# <native frog>: a frog built from Tools/FrogCliSelfHost (selfcompile.sh's frog-next). One `FAIL` line per program that
# differs (with its first differing lines), then `N of M programs print what the C# VM prints`; exit 0 when all do.
set -u
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
programs=$here/web_values
usage="usage: web_values.sh <native frog> <work folder> | web_values.sh expected <C# frog>"

normalize() { # normalize <stdout> <stderr> <status>
    sed 's/[[:space:]]*$//' "$1" | awk '{l[n++]=$0} END{e=n; while(e>0 && l[e-1]=="") e--; for(i=0;i<e;i++) print l[i]}'
    echo "[exit $3]"
    local code
    code=$(grep -v '^warning' "$2" 2>/dev/null | grep -o -m1 'FLET[A-Z]*[0-9]\+' | head -n 1)
    [ -n "$code" ] && echo "[error $code]"
    return 0
}

if [ "${1:-}" = expected ]; then
    csfrog=${2:?$usage}
    w=$(mktemp -d)
    for f in "$programs"/*.flet; do
        p=$(basename "$f" .flet)
        (cd "$programs" && timeout 120 "$csfrog" run --vm "$p.flet" > "$w/out" 2> "$w/err" < /dev/null)
        normalize "$w/out" "$w/err" $? > "$programs/$p.expected"
    done
    rm -r "$w"
    echo "expected: $(ls "$programs"/*.flet | wc -l) programs"
    exit 0
fi

frog=${1:?$usage}
work=${2:?$usage}
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
mkdir -p "$work/home"; work=$(cd "$work" && pwd)
export FROG_REPO_ROOT=$root HOME=$work/home USERPROFILE=$work/home
passed=0; total=0
for f in "$programs"/*.flet; do
    p=$(basename "$f" .flet); d=$work/$p
    total=$((total + 1))
    rm -rf "$d"; mkdir -p "$d"; cp "$f" "$d/main.flet"
    (cd "$d" && timeout 300 "$frog" build --target web main.flet -o out > build.log 2>&1)
    js=$(ls "$d"/out/*.js 2>/dev/null | grep -v '/froglet-vm.js$' | head -n 1)
    if [ -z "$js" ]; then normalize /dev/null "$d/build.log" 1 > "$d.txt"
    else
        (cd "$d" && timeout 30 node "$root/Tools/FletSelfHost/tests/shortcuts_web.mjs" "$js" > out.txt 2> err.txt < /dev/null)
        normalize "$d/out.txt" "$d/err.txt" $? > "$d.txt"
    fi
    if cmp -s "$programs/$p.expected" "$d.txt"; then passed=$((passed + 1)); echo "ok   $p"
    else echo "FAIL $p: $(diff "$programs/$p.expected" "$d.txt" | grep -m3 '^[<>]' | tr '\n' ' ' | cut -c1-200)"; fi
done
echo "$passed of $total programs print what the C# VM prints"
[ "$passed" -eq "$total" ]
