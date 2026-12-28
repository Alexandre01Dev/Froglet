#!/usr/bin/env bash
# The values of a page of the frog written in Froglet (Tools/FrogCliSelfHost/web/froglet-vm.js): each program of
# page_values/ is built with `frog build --target web`, run with node (page_values.mjs), and must print
# page_values/<name>.expected, what the C# virtual machine prints (page.expected apart: a page's own answers), then
# "[exit <status>]".
#   dom-names    types of the program called Node, Document, Element, Text, Event and DocumentFragment, as the DOM's
#   type-tests   is, as and declared types, every kind of value against every kind of type
#   members      the members of String, List, Map, Int, Float, Error and Json, and the functions of std and std.math
#   type-names   types of the program called Function and Style, as the language's
#   sets         Set, its members, its order, what it refuses
#   deque        Deque, PriorityQueue, the sorted and persistent collections, SlotMap
#   futures      async functions, await, then, sleep, cancel, Future.failed
#   numbers      the integers of a fixed width and lengths
#   values       how each kind of value shows, what is equal, what is the same key; slot maps; a missing return
#   page         the DOM's types, and the modules that ask a machine: std.platform, std.memory, std.system, std.trace
# Then: Cli/PageRuntime.flet is what web/generate.sh writes, and a program that uses little loads a runtime cut to it.
#
#   Tools/FrogCliSelfHost/tests/PageValues.sh <native frog> <work folder>
#   Tools/FrogCliSelfHost/tests/PageValues.sh expected <C# frog>        (writes page_values/*.expected again)
#
# One line per check, then "N of M checks pass"; exit 0 when all do. Tools/FletSelfHost/tests/web_values.sh has the
# fields and the errors.
set -u
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
programs=$here/page_values
usage="usage: PageValues.sh <native frog> <work folder> | PageValues.sh expected <C# frog>"

if [ "${1:-}" = expected ]; then
    csfrog=${2:?$usage}
    for name in dom-names type-tests members sets deque futures numbers values type-names; do
        (cd "$programs" && "$csfrog" run --vm "$name.flet" 2>&1; echo "[exit $?]") > "$programs/$name.expected"
    done
    exit 0
fi

frog=${1:?$usage}
work=${2:?$usage}
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
mkdir -p "$work/home"
work=$(cd "$work" && pwd)
export FROG_REPO_ROOT="$root" HOME="$work/home" USERPROFILE="$work/home"
total=0
passed=0
check() { # <label> <expected text> <actual text>
    total=$((total + 1))
    if [ "$2" = "$3" ]; then
        passed=$((passed + 1))
        echo "ok   $1"
    else
        echo "FAIL $1"
        diff <(printf '%s\n' "$2") <(printf '%s\n' "$3") | head -12
    fi
}

for program in "$programs"/*.flet; do
    name=$(basename "$program" .flet)
    out="$work/$name"
    mkdir -p "$out"
    printf 'project page {\n    include std\n    capability system "a test"\n    capability process "a test"\n}\n' > "$out/project.pad"
    cp "$program" "$out/$name.flet"
    # The module as JavaScript, then as bytecode with its machine.
    for form in "" --no-direct-js; do
        if (cd "$out" && "$frog" build --target web "$name.flet" -o "web$form" $form) > "$out/build.log" 2>&1; then
            said=$(cd "$out" && node "$here/page_values.mjs" "web$form/page.js" 2>&1; echo "[exit $?]")
        else
            said=$(cat "$out/build.log")
        fi
        check "$name $form" "$(cat "$programs/$name.expected")" "$said"
    done
done

bash "$root/Tools/FrogCliSelfHost/web/generate.sh" --check
check "Cli/PageRuntime.flet is what web/generate.sh writes" 0 $?
printf 'print(1 + 1);\n' > "$work/small.flet"
"$frog" build --target web "$work/small.flet" -o "$work/small" --no-direct-js > "$work/small.log" 2>&1
check "a page is not given what it does not call" 0 "$(grep -c 'nativemath\|std\.trace\|utf8Length' "$work/small/froglet-vm.js")"
check "a synchronous page omits Future callbacks and cancellation" 0 "$(grep -Ec 'case"then":|case"cancel":|const \$(wa|wt|wy)=|let (\$wz|SLEEPS)=' "$work/small/froglet-vm.js")"
check "the synchronous page runs after trimming" $'2\n[exit 0]' "$(cd "$work/small" && node "$here/page_values.mjs" small.js 2>&1; echo "[exit $?]")"

echo "$passed of $total checks pass"
[ "$passed" = "$total" ]
