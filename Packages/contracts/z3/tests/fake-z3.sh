#!/bin/sh
# A stand-in for z3 in the tests of contracts.z3. It is not a solver: it reads no formula. It answers what the
# obligation's `; fake: <mode>` line asks, the way Z3 prints it, so that every path of the package's reading is run
# without Z3 on the machine. `; fake-model: <line>` lines are the model it prints after `sat`.
#
#   unsat     unsat, then the error Z3 gives (get-model) after unsat; exit code 1
#   sat       sat, then the model of the fake-model lines
#   unknown   unknown
#   timeout   timeout (what Z3 prints when its own -T limit passes)
#   hang      sleeps 100 s: the package's watchdog must stop it
#   crash     a message on standard error, killed by SIGSEGV
#   garbage   text that is no S-expression
#   error     an (error ...) and no verdict: Z3 refusing the script
#
# Every call is logged, one line of arguments, to $FAKE_Z3_LOG when it is set.
if [ -n "$FAKE_Z3_LOG" ]; then echo "$*" >> "$FAKE_Z3_LOG"; fi
if [ "$1" = "--version" ]; then
    echo "Z3 version 4.99.0-fake - 64 bit"
    exit 0
fi
file=""
for a in "$@"; do file="$a"; done
mode=$(sed -n 's/^; fake: *//p' "$file" | head -n 1)
case "$mode" in
    unsat)
        echo "unsat"
        echo '(error "line 12 column 10: model is not available")'
        exit 1 ;;
    sat)
        echo "sat"
        echo "("
        sed -n 's/^; fake-model: *//p' "$file"
        echo ")"
        exit 0 ;;
    unknown)
        echo "unknown"
        exit 0 ;;
    timeout)
        echo "timeout"
        exit 0 ;;
    hang)
        sleep 100
        echo "unsat"
        exit 0 ;;
    crash)
        echo "fake z3: internal error" >&2
        kill -SEGV $$ ;;
    garbage)
        echo "hello ((( this is not what a solver prints"
        exit 0 ;;
    error)
        echo '(error "line 3 column 12: unknown constant y")'
        exit 1 ;;
    *)
        echo "fake z3: no '; fake:' line in $file" >&2
        exit 2 ;;
esac
