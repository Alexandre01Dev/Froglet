#!/usr/bin/env bash
# Proves std.contracts' lowering (Tools/FletSelfHost/Extensions/ContractsLowering.flet): every contract form becomes
# plain Froglet text with the same lines, so the core compiler knows nothing of contracts. `uses Name(args)` checks the
# named contract's requires at the entry and its ensures at each return; `before(e)` is read at the entry; a function
# that returns nothing is checked at each `return;` and at its end; a `=>` body is checked; a nested function's and a
# lambda's returns are left alone; a `?` that returns early is checked; an error after a contract keeps its line.
# Natively, on FletVm and on the web.
#
#   Tools/FletSelfHost/tests/contracts_lowering.sh <native frog> <work folder> [<FletVm binary>]
#
# <native frog>: a frog built from Tools/FrogCliSelfHost (selfcompile.sh's frog-next). <FletVm binary>: Tools/FletVm
# built natively; without it the FletVm checks are skipped, and said. One `FAIL` line per failing check, then
# `N of M checks passed`; exit 0 when all do.
set -u
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
frog=${1:?usage: contracts_lowering.sh <native frog> <work folder> [<FletVm binary>]}
work=${2:?usage: contracts_lowering.sh <native frog> <work folder> [<FletVm binary>]}
fletvm=${3:-}
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
if [ -n "$fletvm" ]; then fletvm=$(cd "$(dirname "$fletvm")" && pwd)/$(basename "$fletvm"); fi
mkdir -p "$work/home"; work=$(cd "$work" && pwd)
export FROG_REPO_ROOT=$root HOME=$work/home
unset FROG_FLETVM
. "$(cd "$(dirname "$0")" && pwd)/plain_errors.sh"
passed=0; total=0
check() { # check <name> <got file> <expected file>
    total=$((total + 1))
    if diff "$2" "$3" > "$work/$1.diff" 2>&1; then passed=$((passed + 1)); echo "ok   $1"
    else echo "FAIL $1: $(head -4 "$work/$1.diff" | tr '\n' ' ')"; fi
}
# run_all <name> <file in $work/p>: its output and exit status natively, on FletVm and on the web.
run_all() {
    (cd "$work/p" && timeout 300 "$frog" run --gc-warning off "$2" > "$work/$1.llvm" 2>&1; echo "exit $?" >> "$work/$1.llvm")
    plain_errors "$work/$1.llvm"
    if [ -n "$fletvm" ]; then
        (cd "$work/p" && timeout 300 "$frog" build --bytecode "$2" -o "$work/$1.fletbc" > "$work/$1.bclog" 2>&1)
        FLETVM_FILE=$work/$1.fletbc timeout 30 "$fletvm" > "$work/$1.fletvm" 2>&1 < /dev/null
        echo "exit $?" >> "$work/$1.fletvm"
        plain_errors "$work/$1.fletvm"
    fi
    # The web builds a project's startup file: the program is copied as main.flet of its own project.
    rm -rf "$work/$1-pw"; mkdir -p "$work/$1-pw/out"
    cp "$work/p/project.pad" "$work/$1-pw/project.pad"; cp "$work/p/$2" "$work/$1-pw/main.flet"
    (cd "$work/$1-pw" && timeout 300 "$frog" build --target web main.flet -o "$work/$1-pw/out" > "$work/$1.weblog" 2>&1)
    timeout 30 node "$here/shortcuts_web.mjs" "$work/$1-pw/out/probes.js" > "$work/$1.webout" 2>&1
}
# same_all <name> <expected file>: the three backends against it (the web: the printed lines, then its first uncaught
# error, without the exit line).
same_all() {
    check "$1-llvm" "$work/$1.llvm" "$2"
    if [ -n "$fletvm" ]; then check "$1-fletvm" "$work/$1.fletvm" "$2"; fi
    grep -v '^exit' "$2" > "$2.web"
    lines=$(grep -vc '^FLET' "$2.web")
    { head -n "$lines" "$work/$1.webout"; grep -m1 '^froglet: FLET' "$work/$1.webout" | sed 's/^froglet: //'; } > "$work/$1.web"
    check "$1-web" "$work/$1.web" "$2.web"
}
[ -n "$fletvm" ] || echo "skip fletvm: no FletVm binary given"
rm -rf "$work/p"; mkdir -p "$work/p"
printf 'project probes {\n    include std\n    syntax = [contracts]\n    startup = "main.flet"\n}\n' > "$work/p/project.pad"

# 1. uses: the named contract's requires at the entry, its ensures at each return; before(...) as an argument.
cat > "$work/p/uses.flet" <<'FLET'
// uses Name(args): the named contract's requires checked at the entry, its ensures at each return.
contract Within(n: Int, low: Int, high: Int) {
    requires low <= high
    ensures low <= n && n <= high
}

contract Grows(xs: List<Int>, start: Int) {
    ensures xs.length == start + 1
}

fun clamp(x: Int, low: Int, high: Int): Int
    uses Within(result, low, high)
{
    if (x < low) {
        return low;
    }
    return if (x > high) high else x;
}

fun push(xs: List<Int>, x: Int): Void
    uses Grows(xs, before(xs.length))
{
    xs.add(x);
}

// Wrong on purpose: one past the top.
fun badClamp(x: Int, low: Int, high: Int): Int
    uses Within(result, low, high)
{
    return high + 1;
}

List<Int> xs = [];
push(xs, 4);
print(xs);
print(clamp(9, 0, 3));
print(clamp(-2, 0, 3));
print(badClamp(1, 0, 3));
FLET
cat > "$work/uses.want" <<'WANT'
[4]
3
0
FLET2017: badClamp(x = 1, low = 0, high = 3) breaks its ensures: Within(result, low, high) (result = 4)
exit 2
WANT
run_all uses uses.flet
same_all uses "$work/uses.want"

cat > "$work/p/uses_requires.flet" <<'FLET'
contract Within(n: Int, low: Int, high: Int) {
    requires low <= high
    ensures low <= n && n <= high
}

fun clamp(x: Int, low: Int, high: Int): Int
    uses Within(result, low, high)
{
    if (x < low) {
        return low;
    }
    return if (x > high) high else x;
}
print(clamp(1, 0, 3));
print(clamp(1, 4, 2));
FLET
(cd "$work/p" && timeout 300 "$frog" run --gc-warning off uses_requires.flet > "$work/uses-requires.got" 2>&1; echo "exit $?" >> "$work/uses-requires.got")
plain_errors "$work/uses-requires.got"
cat > "$work/uses-requires.want" <<'WANT'
1
FLET2016: clamp(x = 1, low = 4, high = 2) breaks its requires: Within(result, low, high)
exit 2
WANT
check uses-requires "$work/uses-requires.got" "$work/uses-requires.want"

# 2. --no-contracts leaves uses out of what runs.
(cd "$work/p" && timeout 300 "$frog" run --gc-warning off --no-contracts uses.flet > "$work/uses-off.got" 2>&1; echo "exit $?" >> "$work/uses-off.got")
printf '[4]\n3\n0\n4\nexit 0\n' > "$work/uses-off.want"
check uses-no-contracts "$work/uses-off.got" "$work/uses-off.want"

# 3. frog test --contracts draws inputs that meet a used contract's requires.
mkdir -p "$work/t"
cp "$work/p/project.pad" "$work/t/project.pad"
sed '$d' "$work/p/uses_requires.flet" | sed '$d' > "$work/t/main.flet"
(cd "$work/t" && timeout 600 "$frog" test --contracts main.flet --seed 3 > "$work/uses-test.got" 2>&1; echo "exit $?" >> "$work/uses-test.got")
printf 'ok   clamp: 100 inputs\nContracts: 1 passed, 0 failed, 0 skipped\nexit 0\n' > "$work/uses-test.want"
check uses-test-contracts "$work/uses-test.got" "$work/uses-test.want"

# 4. before(e), a function that returns nothing, a `=>` body, a nested function's and a lambda's returns left alone.
cat > "$work/p/forms.flet" <<'FLET'
// before(e), a function that returns nothing (early return and end), a `=>` body, nested functions left alone.
fun fill(xs: List<Int>, n: Int): Void
    requires n >= 0
    ensures xs.length >= n
{
    if (xs.length >= n) {
        return;
    }
    while (xs.length < n) {
        xs.add(0);
    }
}

fun double(n: Int): Int ensures result == n * 2 => n + n;

fun total(xs: List<Int>): Int
    ensures result >= 0
{
    fun minus(k: Int): Int {
        return -k;
    }
    var flip = fun(k: Int): Int { return -k; };
    var sum = 0;
    for (x in xs) {
        sum = sum + x;
    }
    return sum + minus(1) + flip(-1);
}

fun drain(xs: List<Int>): Int
    ensures result == before(xs.length)
    ensures xs.length == 0
{
    Int n = xs.length;
    xs.clear();
    return n;
}

// Wrong on purpose: returns early without filling.
fun lazyFill(xs: List<Int>, n: Int): Void
    ensures xs.length >= n
{
    if (n > 2) {
        return;
    }
    xs.add(0);
}

List<Int> ys = [7];
fill(ys, 3);
fill(ys, 1);
print(ys);
print(double(21));
print(total([1, 2]));
print(drain(ys));
print(ys);
lazyFill(ys, 5);
FLET
cat > "$work/forms.want" <<'WANT'
[7, 0, 0]
42
3
3
[]
FLET2017: lazyFill(xs = [], n = 5) breaks its ensures: xs.length >= n
exit 2
WANT
run_all forms forms.flet
same_all forms "$work/forms.want"

# 5. `?` returns early: the body becomes a local function, so the ensures is checked on that path too.
cat > "$work/p/propagate.flet" <<'FLET'
// `?` returns early: the ensures is checked on that path too.
fun digits(text: String): Result<Int, String> {
    if (text == "") {
        return Err("empty");
    }
    return Ok(text.length);
}

fun twoDigits(a: String, b: String): Result<Int, String>
    ensures a.length + b.length > 1
{
    Int x = digits(a)?;
    Int? unused = null;
    Int y = digits(b)?;
    return Ok(x * 10 + y);
}
print(twoDigits("ab", "c"));
print(twoDigits("", "c"));
FLET
cat > "$work/propagate.want" <<'WANT'
Ok(21)
FLET2017: twoDigits(a = "", b = "c") breaks its ensures: a.length + b.length > 1 (result = Err(empty))
exit 2
WANT
run_all propagate propagate.flet
same_all propagate "$work/propagate.want"

# 6. An error after a contract, in a contract's function, after a named contract and in a class with an invariant:
# each at its own line and column.
cat > "$work/p/lines.flet" <<'FLET'
fun bump(x: Int): Int
    requires x > 0
    ensures result > x
{
    Int y = "no";
    return x + 1;
}

contract Small(n: Int) {
    n < 10
}

class Box {
    var size: Int = 1;
    invariant this.size > 0
    fun grow(): Void {
        Bool b = 3;
    }
}
Int z = "also no";
FLET
(cd "$work/p" && timeout 300 "$frog" check --no-fix lines.flet > "$work/lines.out" 2>&1; echo "exit $?" >> "$work/lines.out")
{ grep -o '^error FLET[0-9]*' "$work/lines.out"; grep -o 'lines.flet:[0-9]*:[0-9]*' "$work/lines.out" | sort -t: -k2,2n; grep '^exit' "$work/lines.out"; } > "$work/lines.got"
cat > "$work/lines.want" <<'WANT'
error FLET1215
error FLET1215
error FLET1215
lines.flet:5:13
lines.flet:17:18
lines.flet:20:9
exit 1
WANT
check lines-after-contracts "$work/lines.got" "$work/lines.want"

echo "$passed of $total checks passed"
[ "$passed" -eq "$total" ]
