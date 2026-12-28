#!/usr/bin/env bash
# Proves the forms refused for the bytecode backend (HANDOVER-gaps-after-p3.md, gap 1): `s[i]` on a String and an
# untyped lambda where a typed function is expected compile for every backend and fail whenever they run on FletVm;
# `frog check --bytecode` refuses them, `frog fix --bytecode` writes the form that runs everywhere, and `frog check`
# without `--bytecode` still accepts them. Examples/Froglet/bytecode-gaps/main.flet prints its expected.txt on every
# live backend.
#
#   Tools/FletSelfHost/tests/bytecode_gaps.sh <native frog> <work folder> [<FletVm binary>]
#
# <native frog>: a frog built from Tools/FrogCliSelfHost (selfcompile.sh's frog-next). <FletVm binary>: a FletVm that
# runs the file named by FLETVM_FILE (late_failures.sh says how to build one); without it the FletVm checks are
# skipped, and said. One `FAIL` line per failing check, then `N of M checks passed`; exit 0 when all do.
set -u
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
frog=${1:?usage: bytecode_gaps.sh <native frog> <work folder> [<FletVm binary>]}
work=${2:?usage: bytecode_gaps.sh <native frog> <work folder> [<FletVm binary>]}
fletvm=${3:-}
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
mkdir -p "$work/home"; work=$(cd "$work" && pwd)
export FROG_REPO_ROOT=$root HOME=$work/home
example=$root/Examples/Froglet/bytecode-gaps
passed=0; total=0
check() { # check <name> <got file> <expected file>
    total=$((total + 1))
    if diff "$2" "$3" > "$work/$1.diff" 2>&1; then passed=$((passed + 1)); echo "ok   $1"
    else echo "FAIL $1: $(head -3 "$work/$1.diff" | tr '\n' ' ')"; fi
}
on_fletvm() { # on_fletvm <name> <folder> <expected file>
    if [ -z "$fletvm" ]; then echo "skip $1: no FletVm binary given"; return; fi
    (cd "$2" && timeout 300 "$frog" build --bytecode main.flet -o "$work/$1.fletbc" > "$work/$1.log" 2>&1)
    FLETVM_FILE=$work/$1.fletbc timeout 30 "$fletvm" > "$work/$1.out" 2>&1 < /dev/null
    check "$1" "$work/$1.out" "$3"
}

# The forms that work, on each backend.
(cd "$example" && timeout 300 "$frog" run --gc-warning off main.flet > "$work/llvm.out" 2>&1)
check llvm "$work/llvm.out" "$example/expected.txt"
on_fletvm fletvm "$example" "$example/expected.txt"
mkdir -p "$work/web"
(cd "$example" && timeout 300 "$frog" build --target web main.flet -o "$work/web" > "$work/web.log" 2>&1)
timeout 30 node "$here/shortcuts_web.mjs" "$work/web/bytecode_gaps.js" > "$work/web.out" 2>&1
check web "$work/web.out" "$example/expected.txt"

# The refused forms run with the LLVM backend, and compile without --bytecode.
(cd "$example/refused" && timeout 300 "$frog" run --gc-warning off main.flet > "$work/refused-llvm.out" 2>&1)
check refused-llvm "$work/refused-llvm.out" "$example/expected.txt"
(cd "$example/refused" && timeout 300 "$frog" check --no-fix main.flet > "$work/refused-plain.out" 2>&1)
echo "exit $?" > "$work/refused-plain.got"
echo "exit 0" > "$work/refused-plain.want"
check refused-plain "$work/refused-plain.got" "$work/refused-plain.want"

# With --bytecode: one error per form, at its place, each with its write.
(cd "$example/refused" && timeout 300 "$frog" check --no-fix --bytecode main.flet > "$work/refused.out" 2>&1)
status=$?
{
    grep -o '^error FLET[0-9]*' "$work/refused.out"
    grep -o 'refused/main.flet:[0-9]*:[0-9]*' "$work/refused.out"
    grep -c '= write: ' "$work/refused.out"
    echo "exit $status"
} > "$work/refused.got"
cat > "$work/refused.want" <<'WANT'
error FLET2503
error FLET2005
error FLET2006
refused/main.flet:5:12
refused/main.flet:23:13
refused/main.flet:10:12
3
exit 1
WANT
check refused "$work/refused.got" "$work/refused.want"

# frog fix --bytecode on a copy: the three repairs written, and the copy runs on FletVm.
mkdir -p "$work/fix"
cp "$example/refused/main.flet" "$work/fix/main.flet"
cp "$example/project.pad" "$work/fix/project.pad"
(cd "$work/fix" && timeout 300 "$frog" fix --bytecode main.flet > "$work/fix.out" 2>&1)
{
    grep -c 'return name.substring(0, 1);' "$work/fix/main.flet"
    grep -c 'return fun(): Int {' "$work/fix/main.flet"
    grep -c 'twice(fun(x: Int): Int => x \* 3, 2)' "$work/fix/main.flet"
} > "$work/fix.got"
printf '1\n1\n1\n' > "$work/fix.want"
check fix "$work/fix.got" "$work/fix.want"
on_fletvm fix-fletvm "$work/fix" "$example/expected.txt"

# A block that ends without a written return gets the header to check, not applied.
mkdir -p "$work/tocheck"
cat > "$work/tocheck/main.flet" <<'FLET'
fun make(): fun(): Int {
    return () -> {
        var n = 2;
        n * 3
    };
}
print(make()());
FLET
cp "$work/tocheck/main.flet" "$work/tocheck/before.flet"
(cd "$work/tocheck" && timeout 300 "$frog" fix --bytecode main.flet > "$work/tocheck.out" 2>&1)
{
    cmp -s "$work/tocheck/main.flet" "$work/tocheck/before.flet" && echo unchanged
    grep -c '^to check' "$work/tocheck.out"
} > "$work/tocheck.got"
printf 'unchanged\n1\n' > "$work/tocheck.want"
check tocheck "$work/tocheck.got" "$work/tocheck.want"

# Programs near each rule that FletVm runs: each still compiles with --bytecode (typed lambdas whose return type is
# not their parameter's included: FletVm reads a function type's parameters first, then its return type).
mkdir -p "$work/near"
cat > "$work/near/main.flet" <<'FLET'
fun twice(f: fun(Int): Int, x: Int): Int {
    return f(f(x));
}
fun keep(value: Any): Any {
    return value;
}
fun makeAdder(k: Int): fun(Int): Int {
    return fun(x: Int): Int => x + k;
}
fun makeTyped(): fun(Int): Int {
    return (x: Int) => x * 2;
}
fun first(xs: List<String>): String {
    return xs[0];
}
fun lookup(m: Map<String, Int>): Int {
    return m["a"];
}
fun test(f: fun(Int): Bool): Bool {
    return f(3);
}
fun name(f: fun(Int): String): String {
    return f(3);
}
fun each(f: fun(Int): Void) {
    f(3);
}
fun within(limit: Int): Bool {
    return test(fun(v: Int): Bool { return v <= limit; });
}
print(twice(fun(x: Int): Int { return x * 2; }, 3), twice((x: Int) => x + 1, 3));
print([1, 2, 3].map(x -> x * 2), keep(x -> x));
print(makeAdder(1)(2), makeTyped()(4), first(["frog"]), lookup({"a": 1}));
print(test(fun(v: Int): Bool => v > 1), test((v: Int) => v > 1), name(fun(v: Int): String { return str(v); }), within(5));
each(fun(v: Int): Void { print(v); });
FLET
(cd "$work/near" && timeout 300 "$frog" check --no-fix --bytecode main.flet > "$work/near.out" 2>&1)
echo "exit $?" > "$work/near.got"
echo "exit 0" > "$work/near.want"
check near "$work/near.got" "$work/near.want"

echo "$passed of $total checks passed"
[ "$passed" -eq "$total" ]
