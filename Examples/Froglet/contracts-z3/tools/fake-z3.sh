#!/bin/sh
# A FAKE z3, for this example's README on a machine without Z3: it is not a solver and reads no formula. It
# prints what Z3 prints for the two obligations of obligations/ (found by their `; id:` line), so that the
# commands of the README can be run, and their output checked, anywhere:
#   square.ensures.1     unsat (proved), then the error Z3 gives (get-model) after unsat
#   pagesFor.ensures.1   sat, with one model; Z3 itself may pick other values that break the clause too
if [ "$1" = "--version" ]; then
    echo "Z3 version 4.99.0-fake - 64 bit (a stand-in, not Z3)"
    exit 0
fi
file=""
for a in "$@"; do file="$a"; done
case "$(sed -n 's/^; id: *//p' "$file" | head -n 1)" in
    square.ensures.1)
        echo "unsat"
        echo '(error "line 17 column 10: model is not available")'
        exit 1 ;;
    pagesFor.ensures.1)
        echo "sat"
        echo "("
        echo "  (define-fun count () Int"
        echo "    1)"
        echo "  (define-fun perPage () Int"
        echo "    2)"
        echo "  (define-fun result () Int"
        echo "    0)"
        echo ")"
        exit 0 ;;
    *)
        echo "unknown"
        exit 0 ;;
esac
