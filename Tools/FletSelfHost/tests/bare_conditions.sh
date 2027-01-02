#!/usr/bin/env bash
# Proves Examples/Froglet/bare-conditions: `if`, `else if`, `while` and `for` with the condition written without its
# parentheses (the shortcut shortcuts.bare-condition, FROGLET_SPEC.md §9 and §15.1, "Core shortcuts"). The program
# prints Examples/Froglet/bare-conditions/expected.txt on every live backend of the frog written in Froglet; a project
# that denies the shortcut gets FLET1759 naming the form in parentheses, and `frog fix` writes that form, so the file
# compiles; on a file of a project that denies nothing, `frog fix` changes nothing.
#
#   Tools/FletSelfHost/tests/bare_conditions.sh <native frog> <work folder> [<FletVm binary>]
#
# <native frog>: a frog built from Tools/FrogCliSelfHost (selfcompile.sh's frog-next); the frog written in C# refuses
# the bare form. <FletVm binary>: Tools/FletVm built by the new frog (see scripts/check.sh);
# without it the FletVm backend is skipped, and said. The backends: llvm (`frog run`), fletvm (`frog build --bytecode`,
# then FletVm), web (`frog build --target web`, then node with tests/shortcuts_web.mjs). One `FAIL` line per failing
# check, then `N of M checks passed`; exit 0 when all do.
set -u
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
frog=${1:?usage: bare_conditions.sh <native frog> <work folder> [<FletVm binary>]}
work=${2:?usage: bare_conditions.sh <native frog> <work folder> [<FletVm binary>]}
fletvm=${3:-}
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
mkdir -p "$work/home"; work=$(cd "$work" && pwd)
export FROG_REPO_ROOT=$root HOME=$work/home
example=$root/Examples/Froglet/bare-conditions
passed=0; total=0
check() { # check <name> <got file> <expected file>
    total=$((total + 1))
    # Bash 3.2 on macOS treats an empty array as unset under set -u.
    local name=$1
    shift
    case "$(uname -s)" in MINGW*|MSYS*|CYGWIN*) set -- --strip-trailing-cr "$@" ;; esac
    if diff "$@" > "$work/$name.diff" 2>&1; then passed=$((passed + 1)); echo "ok   $name"
    else echo "FAIL $name: $(head -3 "$work/$name.diff" | tr '\n' ' ')"; fi
}

# llvm: the native program.
(cd "$example" && timeout 300 "$frog" run main.flet > "$work/llvm.out" 2> "$work/llvm.err") || exit 1
# Compare program output exactly and keep the compiler's optional cycle warning separate.
if grep -v '^note: some objects of this program may point at each other in a loop' "$work/llvm.err"; then exit 1; fi
check llvm "$work/llvm.out" "$example/expected.txt"

# fletvm: the bytecode file on FletVm.
if [ -n "$fletvm" ]; then
    (cd "$example" && timeout 300 "$frog" build --bytecode main.flet -o "$work/bare.fletbc" > "$work/bytecode.log" 2>&1)
    FLETVM_FILE=$work/bare.fletbc timeout 30 "$fletvm" > "$work/fletvm.out" 2>&1 < /dev/null
    check fletvm "$work/fletvm.out" "$example/expected.txt"
else
    echo "skip fletvm: no FletVm binary given"
fi

# web: the bundle, run by node with the little of a page its start-up touches.
rm -rf "$work/web"
(cd "$example" && timeout 300 "$frog" build --target web main.flet -o "$work/web" > "$work/web.log" 2>&1)
timeout 30 node "$here/shortcuts_web.mjs" "$work/web/bare_conditions.js" > "$work/web.out" 2>&1
check web "$work/web.out" "$example/expected.txt"

# The denied project, copied so that the fix below does not touch the example: one FLET1759 per bare header, naming
# the form in parentheses; nothing built. `--no-fix`: this is about the diagnostic (frog check would apply the repairs).
rm -rf "$work/denied"; cp -R "$example/denied" "$work/denied"
# Diagnostics use paths relative to the caller. Check from the parent to keep denied/main.flet visible.
(cd "$work" && timeout 300 "$frog" check --no-fix denied/main.flet > "$work/denied.out" 2>&1)
status=$?
{
    grep '^error FLET' "$work/denied.out" | sed 's/ is denied by .*Write / -> /'
    sed 's/\\/\//g; s/\r$//' "$work/denied.out" | grep -oE '^ *--> denied/main\.flet:[0-9]+:[0-9]+$' | sed 's/^ *--> //'
    echo "exit $status"
} > "$work/denied.got"
cat > "$work/denied.want" <<'WANT'
error FLET1759: Shortcut 'if n > 0 {' (shortcuts.bare-condition) -> 'if (n > 0) {' or change the restriction.
error FLET1759: Shortcut 'if n < 0 {' (shortcuts.bare-condition) -> 'if (n < 0) {' or change the restriction.
error FLET1759: Shortcut 'while countdown > 0 {' (shortcuts.bare-condition) -> 'while (countdown > 0) {' or change the restriction.
error FLET1759: Shortcut 'for i in 0..3 {' (shortcuts.bare-condition) -> 'for (i in 0..3) {' or change the restriction.
denied/main.flet:4:5
denied/main.flet:6:12
denied/main.flet:13:1
denied/main.flet:17:1
exit 1
WANT
check denied "$work/denied.got" "$work/denied.want"

# frog fix in the denied project: four certain repairs, then the file compiles and runs.
(cd "$work/denied" && timeout 300 "$frog" fix main.flet > "$work/fix.out" 2>&1)
{
    grep -E '^(fixed|  [-+]) ' "$work/fix.out" | sed 's/ hint\.FLET1759\..*//'
    tail -1 "$work/fix.out"
} > "$work/fix.got"
cat > "$work/fix.want" <<'WANT'
fixed main.flet:4 FLET1759 shortcuts.bare-condition
  - if n > 0 {
  + if (n > 0) {
fixed main.flet:6 FLET1759 shortcuts.bare-condition
  - } else if n < 0 {
  + } else if (n < 0) {
fixed main.flet:13 FLET1759 shortcuts.bare-condition
  - while countdown > 0 {
  + while (countdown > 0) {
fixed main.flet:17 FLET1759 shortcuts.bare-condition
  - for i in 0..3 {
  + for (i in 0..3) {
main.flet compiles after 4 repairs.
WANT
check fix "$work/fix.got" "$work/fix.want"
(cd "$work/denied" && timeout 300 "$frog" run --gc-warning off main.flet > "$work/fixed-run.out" 2>&1)
printf 'negative\nzero\npositive\ndone\n' > "$work/fixed-run.want"
check fixed-run "$work/fixed-run.out" "$work/fixed-run.want"

# frog fix in a project that denies nothing: the bare forms compile, so the file is left as it is.
rm -rf "$work/allowed"; mkdir -p "$work/allowed"
cp "$example/main.flet" "$example/project.pad" "$work/allowed/"
(cd "$work/allowed" && timeout 300 "$frog" fix main.flet > "$work/allowed-fix.out" 2>&1)
check allowed-unchanged "$work/allowed/main.flet" "$example/main.flet"

echo "$passed of $total checks passed"
[ "$passed" -eq "$total" ]
