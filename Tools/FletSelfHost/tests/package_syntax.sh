#!/usr/bin/env bash
# The syntaxes a project's packages bring (Extensions/FletSyntaxActivation.flet, FletExtensionLowerer.flet): each program
# of the list is checked with FROG against the documented activation and conflict rules.
#
#   FROG=<a frog> bash Tools/FletSelfHost/tests/package_syntax.sh [--check]     (--check: no native build)
set -u
frog=${FROG:?set FROG to a frog}
root=$(cd "$(dirname "$0")/../../.." && pwd)
failed=0; total=0
report() { # <label> <ok: 0|1> <detail>
    total=$((total + 1))
    if [ "$2" = 0 ]; then echo "ok   $1"; else echo "FAIL $1"; echo "$3" | head -6; failed=$((failed + 1)); fi
}
refuses() { # <code> <file>
    out=$("$frog" check --no-fix "$root/$2" 2>&1) && { report "$2 ($1)" 1 "it compiles"; return; }
    echo "$out" | grep -q "$1"; report "$2 ($1)" $? "$out"
}
accepts() { # <file>
    out=$("$frog" check --no-fix "$root/$1" 2>&1); report "$1" $? "$out"
}
accepts Examples/Froglet/ecs/main.flet
accepts Examples/Froglet/packages/shortcuts.flet
accepts Examples/Froglet/syntax-policy/main.flet
accepts Examples/modular/ribbit-module/main.flet
accepts Examples/modular/scopes/main.flet
accepts Examples/modular/providers/main.flet
accepts Examples/modular/shader/main.flet
refuses FLET1426 Tests/Froglet.Conformance/modular/ribbit-interface/main.flet
refuses FLET1764 Tests/Froglet.Conformance/modular/mismatch/main.flet
refuses FLET1760 Tests/Froglet.Conformance/modular/denied-provider/main.flet
refuses FLET1765 Tests/Froglet.Conformance/modular/allocation/main.flet
refuses FLET1766 Tests/Froglet.Conformance/modular/recursion/main.flet
for name in alias async await block import loop; do refuses FLET1759 Tests/Froglet.Conformance/modular/$name/main.flet; done
for code in 1741 1742 1743 1744; do refuses FLET$code Site/examples/reference/diagnostics/flet$code/wrong/main.flet; done
# Both owners are active in the wrong example. Only acme.twice is active in the fixed one.
refuses FLET1745 Site/examples/reference/diagnostics/flet1745/wrong/main.flet
accepts Site/examples/reference/diagnostics/flet1745/fixed/main.flet
refuses FLET1746 Tools/FletSelfHost/tests/package_syntax/flet1746/main.flet
echo "$((total - failed)) of $total programs match the syntax policy"
[ "$failed" = 0 ]
