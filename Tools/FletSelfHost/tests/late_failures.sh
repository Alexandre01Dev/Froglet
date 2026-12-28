#!/usr/bin/env bash
# Proves the late failures refused when compiling (step P3.1, HANDOVER-late-failures.md): a construct that compiles and
# then fails whenever it runs, on every backend, is refused by the compiler written in Froglet, and the programs near
# each rule that run still compile. Examples/Froglet/late-failures/main.flet (the forms that work) prints its
# expected.txt on every live backend; refused/main.flet gets one error per rule; `frog fix` writes the certain repairs.
#
#   Tools/FletSelfHost/tests/late_failures.sh <native frog> <work folder> [<FletVm binary>]
#
# <native frog>: a frog built from Tools/FrogCliSelfHost (selfcompile.sh's frog-next). <FletVm binary>: Tools/FletVm
# built by the C# frog's C backend (tests/backends/table.sh says how); without it the FletVm backend is skipped, and
# said. One `FAIL` line per failing check, then `N of M checks passed`; exit 0 when all do.
set -u
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
frog=${1:?usage: late_failures.sh <native frog> <work folder> [<FletVm binary>]}
work=${2:?usage: late_failures.sh <native frog> <work folder> [<FletVm binary>]}
fletvm=${3:-}
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
mkdir -p "$work/home"; work=$(cd "$work" && pwd)
export FROG_REPO_ROOT=$root HOME=$work/home
example=$root/Examples/Froglet/late-failures
passed=0; total=0
check() { # check <name> <got file> <expected file>
    total=$((total + 1))
    if diff "$2" "$3" > "$work/$1.diff" 2>&1; then passed=$((passed + 1)); echo "ok   $1"
    else echo "FAIL $1: $(head -3 "$work/$1.diff" | tr '\n' ' ')"; fi
}

# The forms that work, on each backend.
(cd "$example" && timeout 300 "$frog" run --gc-warning off main.flet > "$work/llvm.out" 2>&1)
check llvm "$work/llvm.out" "$example/expected.txt"
if [ -n "$fletvm" ]; then
    (cd "$example" && timeout 300 "$frog" build --bytecode main.flet -o "$work/late.fletbc" > "$work/bytecode.log" 2>&1)
    FLETVM_FILE=$work/late.fletbc timeout 30 "$fletvm" > "$work/fletvm.out" 2>&1 < /dev/null
    check fletvm "$work/fletvm.out" "$example/expected.txt"
else
    echo "skip fletvm: no FletVm binary given"
fi
mkdir -p "$work/web"
(cd "$example" && timeout 300 "$frog" build --target web main.flet -o "$work/web" > "$work/web.log" 2>&1)
timeout 30 node "$here/shortcuts_web.mjs" "$work/web/late_failures.js" > "$work/web.out" 2>&1
check web "$work/web.out" "$example/expected.txt"

# The refused forms: one error per rule, at its place (`--no-fix`: frog check would otherwise write the certain repairs).
(cd "$example/refused" && timeout 300 "$frog" check --no-fix main.flet > "$work/refused.out" 2>&1)
status=$?
{
    grep -o '^error FLET[0-9]*' "$work/refused.out"
    grep -o 'refused/main.flet:[0-9]*:[0-9]*' "$work/refused.out"
    echo "exit $status"
} > "$work/refused.got"
cat > "$work/refused.want" <<'WANT'
error FLET2503
error FLET3002
error FLET1224
error FLET2503
error FLET2002
error FLET2503
error FLET1224
error FLET1224
refused/main.flet:4:12
refused/main.flet:8:12
refused/main.flet:16:12
refused/main.flet:20:12
refused/main.flet:24:20
refused/main.flet:29:5
refused/main.flet:37:12
refused/main.flet:44:16
exit 1
WANT
check refused "$work/refused.got" "$work/refused.want"

# frog fix on a copy: the four certain repairs written; the String's slice, the Set's index, the division by 0 and the
# String's index assignment (its rebuilt String shown to check) left to the reader.
mkdir -p "$work/fix"
cp "$example/refused/main.flet" "$work/fix/main.flet"
(cd "$work/fix" && timeout 300 "$frog" fix main.flet > "$work/fix.out" 2>&1)
{
    grep -c 'word.substring(1)' "$work/fix/main.flet"
    grep -c '"count: ${count}"' "$work/fix/main.flet"
    grep -c '"visits: ${visits}"' "$work/fix/main.flet"
    grep -c '"calls: ${calls}"' "$work/fix/main.flet"
    grep -c 'word\[1:3\]' "$work/fix/main.flet"
    grep -c 'seen\[0\]' "$work/fix/main.flet"
    grep -c 'total / 0' "$work/fix/main.flet"
    grep -c 'loud\[0\] = "F"' "$work/fix/main.flet"
    grep -c '^to check main.flet:29 FLET2503' "$work/fix.out"
} > "$work/fix.got"
printf '1\n1\n1\n1\n1\n1\n1\n1\n1\n' > "$work/fix.want"
check fix "$work/fix.got" "$work/fix.want"

# Programs near each rule that run: each still compiles (`--no-fix`, nothing written).
mkdir -p "$work/near"
cat > "$work/near/main.flet" <<'FLET'
fun reassigned(): String {
    var n = 5;
    n = "five";
    return "n=" + n;
}
fun captured(): String {
    var n = 5;
    var change = fun() { n = "five"; };
    change();
    return "n=" + n;
}
fun copied(k: Any): String {
    var n = k;
    return "n=" + n;
}
fun fromLocal(): String {
    var text = "five";
    var n = text;
    return "n=" + n;
}
fun loopVariable(words: List<String>): String {
    var out = "";
    for (w in words) {
        out = out + w;
    }
    return out;
}
fun reference(): String {
    var n = 5;
    ref var alias = n;
    alias = "five";
    return "n=" + n;
}
fun fromStart(word: String, i: Int): String {
    return word.substring(0, word.length) + word.substring(i, word.length);
}
fun indexed(word: String): String {
    return word[1];
}
fun listSlice(xs: List<Int>): List<Int> {
    return xs[1:3];
}
fun caught(): Int {
    try {
        return 1 / 0;
    } catch (error) {
        return -1;
    }
}
fun divided(n: Int, d: Int): Float {
    return n / d + n % d + n / 0.5;
}
fun written(xs: List<Int>, m: Map<String, Int>): Int {
    xs[0] = 1;
    m["a"] = 2;
    return xs[0] + m["a"];
}
print(reassigned(), captured(), copied("five"), fromLocal(), loopVariable(["a", "b"]), reference());
print(fromStart("frog", 0), indexed("frog"), listSlice([1, 2, 3, 4]));
var renamed = 0;
fun rename() {
    renamed = "none";
}
fun globalSometimesText(): String {
    return "renamed: " + renamed;
}
export var shared = 0;
fun exported(): String {
    return "shared: " + shared;
}
var hidden = 0;
fun shadowed(hidden: String): String {
    return "hidden: " + hidden;
}
fun capturedSometimesText(): String {
    var calls = 0;
    var change = fun() { calls = "many"; };
    change();
    return (fun(): String { return "calls: " + calls; })();
}
print(caught(), divided(7, 2), written([0], {"a": 0}));
print(globalSometimesText(), exported(), shadowed("x"), capturedSometimesText());
FLET
(cd "$work/near" && timeout 300 "$frog" check --no-fix main.flet > "$work/near.out" 2>&1)
echo "exit $?" > "$work/near.got"
echo "exit 0" > "$work/near.want"
check near "$work/near.got" "$work/near.want"

echo "$passed of $total checks passed"
[ "$passed" -eq "$total" ]
