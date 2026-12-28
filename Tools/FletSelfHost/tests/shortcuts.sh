#!/usr/bin/env bash
# Proves Examples/Froglet/shortcuts: a core shortcut and the method it stands for (FROGLET_SPEC.md §15.1, "Core
# shortcuts"). The program prints Examples/Froglet/shortcuts/expected.txt on every live backend of the frog written in
# Froglet, and a project that denies a shortcut gets FLET1759 naming the method to write.
#
#   Tools/FletSelfHost/tests/shortcuts.sh <native frog> <work folder> [<FletVm binary>]
#
# <native frog>: a frog built from Tools/FrogCliSelfHost (selfcompile.sh's frog-next). <FletVm binary>: Tools/FletVm built
# by the C# frog's C backend (tests/backends/table.sh says how); without it the FletVm backend is skipped, and said.
# The backends: llvm (`frog run`), fletvm (`frog build --bytecode`, then FletVm), web (`frog build --target web`, then
# node with tests/shortcuts_web.mjs). One `FAIL` line per failing check, then `N of M checks passed`; exit 0 when all do.
set -u
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
frog=${1:?usage: shortcuts.sh <native frog> <work folder> [<FletVm binary>]}
work=${2:?usage: shortcuts.sh <native frog> <work folder> [<FletVm binary>]}
fletvm=${3:-}
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
mkdir -p "$work/home"; work=$(cd "$work" && pwd)
export FROG_REPO_ROOT=$root HOME=$work/home
example=$root/Examples/Froglet/shortcuts
passed=0; total=0
check() { # check <name> <got file> <expected file>
    total=$((total + 1))
    if diff "$2" "$3" > "$work/$1.diff" 2>&1; then passed=$((passed + 1)); echo "ok   $1"
    else echo "FAIL $1: $(head -3 "$work/$1.diff" | tr '\n' ' ')"; fi
}

# llvm: the native program.
(cd "$example" && timeout 300 "$frog" run --gc-warning off main.flet > "$work/llvm.out" 2>&1)
check llvm "$work/llvm.out" "$example/expected.txt"

# fletvm: the bytecode file on FletVm.
if [ -n "$fletvm" ]; then
    (cd "$example" && timeout 300 "$frog" build --bytecode main.flet -o "$work/shortcuts.fletbc" > "$work/bytecode.log" 2>&1)
    FLETVM_FILE=$work/shortcuts.fletbc timeout 30 "$fletvm" > "$work/fletvm.out" 2>&1 < /dev/null
    check fletvm "$work/fletvm.out" "$example/expected.txt"
else
    echo "skip fletvm: no FletVm binary given"
fi

# web: the bundle, run by node with the little of a page its start-up touches.
rm -rf "$work/web"
(cd "$example" && timeout 300 "$frog" build --target web main.flet -o "$work/web" > "$work/web.log" 2>&1)
timeout 30 node "$here/shortcuts_web.mjs" "$work/web/shortcuts.js" > "$work/web.out" 2>&1
check web "$work/web.out" "$example/expected.txt"

# The denied project: FLET1759 on line 3, naming the method; nothing built. `--no-fix`: this is about the diagnostic,
# and frog check would otherwise write the repair into the example (it applies frog fix's certain repairs).
(cd "$example/denied" && timeout 300 "$frog" check --no-fix main.flet > "$work/denied.out" 2>&1)
status=$?
{
    grep -m1 '^error' "$work/denied.out"
    grep -m1 -oE '^ *--> main\.flet:[0-9]+:[0-9]+$' "$work/denied.out" | sed 's/^ *--> //'
    echo "exit $status"
} > "$work/denied.got"
cat > "$work/denied.want" <<'WANT'
error FLET1759: Shortcut '"-" * 20' (shortcuts.repeat) is denied by line 3 of project.pad ('syntax.deny = [shortcuts.repeat]'). Write '"-".repeat(20)' or change the restriction.
main.flet:3:7
exit 1
WANT
check denied "$work/denied.got" "$work/denied.want"

# The whole family denied: each shortcut is FLET1759 naming its method; the methods compile (`--no-fix`: the diagnostics).
mkdir -p "$work/family"
printf 'project {\n    include std\n    syntax.deny = [shortcuts]\n}\n' > "$work/family/project.pad"
cat > "$work/family/main.flet" <<'FLET'
List<Int> xs = [1, 2, 3, 4, 5];
print(xs[1:3]);
print(xs[:]);
print(xs[::2]);
for (i in 0..3 step 2) { print(i); }
var line = "=";
line *= 3;
print(xs.skip(1).take(2), xs.clone(), "=".repeat(3));
for (i in range(0, 3, 2)) { print(i); }
FLET
(cd "$work/family" && timeout 300 "$frog" check --no-fix main.flet > "$work/family.out" 2>&1)
grep '^error FLET1759' "$work/family.out" | sed 's/ is denied by .*Write / -> /; s/ is denied by .*No method/ -> no method/' | sort > "$work/family.got"
sort > "$work/family.want" <<'WANT'
error FLET1759: Shortcut 'xs[1:3]' (shortcuts.slice) -> 'xs.skip(1).take(2)' or change the restriction.
error FLET1759: Shortcut 'xs[:]' (shortcuts.slice) -> 'xs.clone()' or change the restriction.
error FLET1759: Shortcut 'xs[::2]' (shortcuts.slice) -> no method does the same yet: write it out with a loop, or change the restriction.
error FLET1759: Shortcut '0..3 step 2' (shortcuts.range) -> 'range(0, 3, 2)' or change the restriction.
error FLET1759: Shortcut 'line *= 3' (shortcuts.repeat) -> 'line = line.repeat(3)' or change the restriction.
WANT
check family "$work/family.got" "$work/family.want"

echo "$passed of $total checks passed"
[ "$passed" -eq "$total" ]
