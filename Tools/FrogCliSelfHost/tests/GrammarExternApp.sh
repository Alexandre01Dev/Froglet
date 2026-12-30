#!/usr/bin/env bash
# GrammarExternApp.sh <frog> <work folder>
# A language that extends froglet.fgram and says how an extern function is written says it of the application's too
# (`extern "app"`): the library keeps its name, and ExternFunction and ExternParameter are the rules of both. Exit 1: one differs.
set -uo pipefail
frog=$(cd "$(dirname "$1")" && pwd)/$(basename "$1"); mkdir -p "$2"; work=$(cd "$2" && pwd)
passed=0; total=0
lowers() { # lowers <name> <the lowering> <the program> <what frog lower writes> [<rules>]
    total=$((total + 1)); rm -rf "$work/$1"; mkdir -p "$work/$1"
    printf 'project tally {\n    include std\n    languages { tally = "tally.fgram" }\n}\n' > "$work/$1/project.pad"
    printf 'language tally { }\nextends "froglet.fgram"\nlower { %s }\n%s\n' "$2" "${5:-}" > "$work/$1/tally.fgram"
    printf '%s\n' "$3" > "$work/$1/main.tally"; printf '%s\n' "$4" > "$work/$1/want"
    (cd "$work/$1" && "$frog" lower main.tally > got 2>&1)
    if diff "$work/$1/want" "$work/$1/got" > "$work/$1/diff"; then passed=$((passed + 1)); echo "ok   $1"
    else echo "FAIL $1"; head -8 "$work/$1/diff"; fi
}
lowers library 'Extern = "print({library});"' $'extern "other" fun show()\nextern "app" fun notify()' $'print("other");\nprint("app");'
lowers function 'ExternFunction = "called()"' $'extern "other" fun show()\nextern "app" fun notify()' $'extern "other" called()\nextern "app" called()'
lowers parameter 'ExternParameter = "newName: String"' $'extern "other" fun show(x: Int)\nextern "app" fun notify(x: Int)' \
    $'extern "other" fun show(newName: String)\nextern "app" fun notify(newName: String)'
lowers callback 'Extern = "print({library});"' 'extern "app" fun later(then: fun(Int))' 'print("app");'
# A callback without its Void changes nothing for the members beside it.
lowers siblings 'ExternParameter = "newName: String"' $'extern "app" {\n    fun one(x: Int)\n    fun later(then: fun(Int))\n}' \
    $'extern "app" {\n    fun one(newName: String)\n    fun later(newName: String)\n}'
# A language that takes only constants takes no function of the application either.
lowers constants 'ExternConstant = "MARK"' $'extern "app" {\n    const A: Int32 = 0\n}' $'extern "app" {\n    MARK\n}' 'rules { ExternMember = ExternConstant }'
total=$((total + 1)); printf 'extern "app" {\n    fun one()\n}\n' > "$work/constants/main.tally"
if (cd "$work/constants" && "$frog" lower main.tally > got 2>&1); then echo "FAIL constants: a function is taken"; else passed=$((passed + 1)); echo "ok   constants alone"; fi
# Nor does the callback let in a type that the language refuses.
lowers types 'Extern = "MARK"' 'extern "app" fun one(x: Int)' 'MARK' 'rules { Type = Name }'
total=$((total + 1)); printf 'extern "app" fun one(x: fun(Int): Void)\n' > "$work/types/main.tally"
if (cd "$work/types" && "$frog" lower main.tally > got 2>&1); then echo "FAIL types: a function type is taken"; else passed=$((passed + 1)); echo "ok   types alone"; fi
echo "$passed of $total checks passed"
[ "$passed" -eq "$total" ]
