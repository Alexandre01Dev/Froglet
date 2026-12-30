#!/usr/bin/env bash
# How the frog written in Froglet reads its command line, against the C# frog's answers (tests/cli/help.txt): wrong commands
# and options, `frog help <command>`, `frog <command> --help`, and frog explain.
#
#   Tools/FrogCliSelfHost/tests/CliHelp.sh <frog> <work folder> [--write]          (tests/cli/transcript.sh)
. "$(dirname "$0")/cli/transcript.sh" help "$@"

f chekc
f frobnicate
f chek main.flet
f check --bogus=3
f check --json=1
f check -z
f check -o
f new x --kind
f fmt
f format
f help trace
f trace --help
f help bundled
f bundled -h
f help list
f explain
f explain 1202
f explain flet1401
f explain FLET1106
f explain il1401
f explain FLET6021
f explain FLET2001 --json
f explain 9999
f explain 1209
f explain 1209 --json
f explain foo
f explain 1 2
f explain LF0001
if [ "$mode" != "--write" ]; then
    failed=0
    # An option of the C# frog a command here would do nothing with, and a command it does not have yet, are refused by name.
    refuses() { # refuses <what is said> <arguments...>
        local said=$1; shift
        "$frog" "$@" > "$work/refused.out" 2>&1 < /dev/null; local code=$?
        if [ $code -eq 1 ] && grep -qF -- "$said" "$work/refused.out"; then echo "ok   frog $* is refused"; else echo "FAIL frog $* is refused"; cat "$work/refused.out"; failed=1; fi
    }
    refuses "this frog has no 'frog build --hybrid' yet" build --hybrid
    "$frog" run --il main.flet > "$work/removed.out" 2>&1 < /dev/null
    if [ $? -eq 64 ] && grep -qF -- "unknown option '--il'" "$work/removed.out"; then
        echo "ok   frog run --il is unknown"
    else
        echo "FAIL frog run --il"; cat "$work/removed.out"; failed=1
    fi
    if "$frog" doctor --ides > "$work/ides.json" && grep -q '"id": "tadpole"' "$work/ides.json"; then
        echo "ok   frog doctor --ides lists Tadpole"
    else
        echo "FAIL frog doctor --ides"; failed=1
    fi
    refuses "this frog has no wizard" new --wizard
    if [ "$failed" != 0 ]; then exit 1; fi
fi
finish
