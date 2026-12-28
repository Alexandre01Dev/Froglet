#!/usr/bin/env bash
# Proves contracts (step P3.9, DESIGN-CONTRACTS.md, HANDOVER-p3-contracts.md): `requires` and `ensures` are checked
# when the program runs, with the same message on every backend (native, FletVm, web); `--no-contracts` leaves them
# out; the compiler refuses a clause it cannot check (FLET1370 to FLET1375); `frog test --contracts` tries functions on
# drawn inputs and shrinks a failing one; `frog run --compare` runs one program natively and on FletVm.
#
#   Tools/FletSelfHost/tests/contracts.sh <native frog> <work folder> [<FletVm binary>]
#
# <native frog>: a frog built from Tools/FrogCliSelfHost (selfcompile.sh's frog-next). <FletVm binary>: Tools/FletVm
# built natively (`frog build --native Tools/FletVm/main.flet`); without it the FletVm checks are skipped, and said.
# One `FAIL` line per failing check, then `N of M checks passed`; exit 0 when all do.
set -u
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
frog=${1:?usage: contracts.sh <native frog> <work folder> [<FletVm binary>]}
work=${2:?usage: contracts.sh <native frog> <work folder> [<FletVm binary>]}
fletvm=${3:-}
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
if [ -n "$fletvm" ]; then fletvm=$(cd "$(dirname "$fletvm")" && pwd)/$(basename "$fletvm"); fi
mkdir -p "$work/home"; work=$(cd "$work" && pwd)
export FROG_REPO_ROOT=$root HOME=$work/home
unset FROG_FLETVM
example=$root/Examples/Froglet/contracts
. "$(cd "$(dirname "$0")" && pwd)/plain_errors.sh"
passed=0; total=0
check() { # check <name> <got file> <expected file>
    total=$((total + 1))
    if diff "$2" "$3" > "$work/$1.diff" 2>&1; then passed=$((passed + 1)); echo "ok   $1"
    else echo "FAIL $1: $(head -4 "$work/$1.diff" | tr '\n' ' ')"; fi
}
# run_all <name> <file.flet in $work/p>: its output and exit status on each backend, in <name>.<backend>.
run_all() {
    (cd "$work/p" && timeout 300 "$frog" run --gc-warning off "$2" > "$work/$1.llvm" 2>&1; echo "exit $?" >> "$work/$1.llvm")
    plain_errors "$work/$1.llvm"
    if [ -n "$fletvm" ]; then
        (cd "$work/p" && timeout 300 "$frog" build --bytecode "$2" -o "$work/$1.fletbc" > "$work/$1.bclog" 2>&1)
        FLETVM_FILE=$work/$1.fletbc timeout 30 "$fletvm" > "$work/$1.fletvm" 2>&1 < /dev/null
        echo "exit $?" >> "$work/$1.fletvm"
        plain_errors "$work/$1.fletvm"
    fi
}

# 1. The example prints expected.txt on every backend.
(cd "$example" && timeout 300 "$frog" run --gc-warning off main.flet > "$work/example.llvm" 2>&1)
check example-llvm "$work/example.llvm" "$example/expected.txt"
if [ -n "$fletvm" ]; then
    (cd "$example" && timeout 300 "$frog" build --bytecode main.flet -o "$work/example.fletbc" > "$work/example.bclog" 2>&1)
    FLETVM_FILE=$work/example.fletbc timeout 30 "$fletvm" > "$work/example.fletvm" 2>&1 < /dev/null
    check example-fletvm "$work/example.fletvm" "$example/expected.txt"
else
    echo "skip fletvm: no FletVm binary given"
fi
mkdir -p "$work/web"
(cd "$example" && timeout 300 "$frog" build --target web main.flet -o "$work/web" > "$work/web.log" 2>&1)
timeout 30 node "$here/shortcuts_web.mjs" "$work/web/contracts.js" > "$work/example.web" 2>&1
# The web backend reads a caught Error's code and message as null (a gap of the web runtime, not of contracts: a
# plain `throw Error(...)` caught there prints the same), so the caught line is left out here; section 2 checks the
# uncaught message on the web.
head -3 "$work/example.web" > "$work/example.web3"
head -3 "$example/expected.txt" > "$work/example.want3"
check example-web "$work/example.web3" "$work/example.want3"

# 2. A broken requires and a broken ensures, uncaught: the message names the arguments, the clause and the result.
mkdir -p "$work/p"
# Contracts are std.contracts' optional syntax: the probes' project turns it on.
printf 'project probes {\n    include std\n    syntax = [contracts]\n}\n' > "$work/p/project.pad"
cat > "$work/p/requires.flet" <<'FLET'
fun divide(a: Int, b: Int): Int
    requires b != 0
{
    return a / b;
}
print("start");
print(divide(7, 0));
FLET
cat > "$work/requires.want" <<'WANT'
start
FLET2016: divide(a = 7, b = 0) breaks its requires: b != 0
exit 2
WANT
run_all requires requires.flet
check requires-llvm "$work/requires.llvm" "$work/requires.want"
[ -n "$fletvm" ] && check requires-fletvm "$work/requires.fletvm" "$work/requires.want"

cat > "$work/p/ensures.flet" <<'FLET'
fun absolute(x: Int): Int ensures result >= 0 {
    if (x < -5) {
        return -x;
    }
    return x;
}
print(absolute(-9));
print(absolute(-3));
FLET
cat > "$work/ensures.want" <<'WANT'
9
FLET2017: absolute(x = -3) breaks its ensures: result >= 0 (result = -3)
exit 2
WANT
run_all ensures ensures.flet
check ensures-llvm "$work/ensures.llvm" "$work/ensures.want"
[ -n "$fletvm" ] && check ensures-fletvm "$work/ensures.fletvm" "$work/ensures.want"
mkdir -p "$work/pw/out"
printf 'project ensures_web {\n    include std\n    syntax = [contracts]\n    startup = "main.flet"\n}\n' > "$work/pw/project.pad"
cp "$work/p/ensures.flet" "$work/pw/main.flet"
(cd "$work/pw" && timeout 300 "$frog" build --target web main.flet -o "$work/pw/out" > "$work/pw.log" 2>&1)
timeout 30 node "$here/shortcuts_web.mjs" "$work/pw/out/ensures_web.js" > "$work/ensures.webout" 2>&1
{ head -1 "$work/ensures.webout"; grep -m1 '^froglet: FLET' "$work/ensures.webout" | sed 's/^froglet: //'; } > "$work/ensures.web"
head -2 "$work/ensures.want" > "$work/ensures.want2"
check ensures-web "$work/ensures.web" "$work/ensures.want2"

# 3. Methods, local functions, before(...), a `?`-style Err return, Strings quoted; caught failures.
cat > "$work/p/forms.flet" <<'FLET'
class Account {
    var balance: Int = 0;

    fun deposit(amount: Int): Void
        requires amount > 0
        ensures this.balance == before(this.balance) + amount
    {
        this.balance += amount;
    }

    fun take(amount: Int): Int
        requires amount <= this.balance
        ensures result == amount
    {
        this.balance -= amount;
        return amount;
    }
}

fun outer(n: Int): Int {
    fun twice(k: Int): Int ensures result == k * 2 {
        return k + k;
    }
    return twice(n);
}

fun parse(text: String): Result<Int, String>
    ensures text.length > 0
{
    if (text == "") {
        return Err("empty");
    }
    return Ok(text.length);
}

fun firstOf(xs: List<String>, n: Int): String
    requires n >= 0 && n < xs.length
    ensures result.length > 0
{
    return xs[n];
}

fun count(xs: List<Int>): Void
    ensures xs.length == before(xs.length)
{
    xs.add(0);
}

Account a = Account();
a.deposit(5);
print(a.take(3));
print(a.balance);
print(outer(4));
print(parse("abc"));
for (attempt in 0..4) {
    try {
        if (attempt == 0) { a.deposit(0); }
        if (attempt == 1) { print(firstOf(["a", ""], 1)); }
        if (attempt == 2) { print(parse("")); }
        if (attempt == 3) { count([1]); }
    } catch (e: Error) {
        print("${e.code}: ${e.message}");
    }
}
FLET
cat > "$work/forms.want" <<'WANT'
3
2
8
Ok(3)
FLET2016: Account.deposit(amount = 0) breaks its requires: amount > 0
FLET2017: firstOf(xs = [a, ], n = 1) breaks its ensures: result.length > 0 (result = "")
FLET2017: parse(text = "") breaks its ensures: text.length > 0 (result = Err(empty))
FLET2017: count(xs = [1, 0]) breaks its ensures: xs.length == before(xs.length)
exit 0
WANT
run_all forms forms.flet
check forms-llvm "$work/forms.llvm" "$work/forms.want"
[ -n "$fletvm" ] && check forms-fletvm "$work/forms.fletvm" "$work/forms.want"

# 4. --no-contracts: the clauses are left out of what runs (and still checked when compiling).
(cd "$work/p" && timeout 300 "$frog" run --gc-warning off --no-contracts ensures.flet > "$work/off.got" 2>&1; echo "exit $?" >> "$work/off.got")
printf '9\n-3\nexit 0\n' > "$work/off.want"
check no-contracts "$work/off.got" "$work/off.want"

# 5. The clauses the compiler refuses, each at its place.
cat > "$work/p/refused_parse.flet" <<'FLET'
interface Shape {
    fun area(): Int requires true
}

class Base {
    fun size(n: Int): Int {
        return n;
    }
}

class Child extends Base {
    override fun size(n: Int): Int
        requires n > 0
    {
        return n;
    }
}

fun ancient(xs: List<Int>): Int
    ensures result == old(xs.length)
{
    return xs.length;
}

fun two(xs: List<Int>): Int
    ensures result == before(xs.length, 1)
{
    return xs.length;
}

class Point {
    var x: Int = 0;
    init(x: Int) requires x >= 0 {
        this.x = x;
    }
}

async fun later(n: Int): Int requires n > 0 {
    return n;
}

var f = fun(x: Int): Int requires x > 0 { return x; };
FLET
cat > "$work/p/refused_check.flet" <<'FLET'
fun notBool(x: Int): Int
    requires x
{
    return x;
}

fun nothing(xs: List<Int>): Void
    ensures result == 0
{
    xs.add(1);
}

fun named(result: Int): Int
    ensures result > 0
{
    return result;
}

fun guarded(text: String): Int
    ensures result >= 0
{
    try {
        return text.length;
    } catch (e: Error) {
        return 0;
    }
}

print(notBool(1));
FLET
for f in refused_parse refused_check; do
    (cd "$work/p" && timeout 300 "$frog" check --no-fix $f.flet > "$work/$f.out" 2>&1; echo "exit $?" >> "$work/$f.out")
    { grep -o '^error FLET[0-9]*' "$work/$f.out"; grep -o "$f.flet:[0-9]*:[0-9]*" "$work/$f.out"; grep '^exit' "$work/$f.out"; } > "$work/$f.got"
done
cat > "$work/refused_parse.want" <<'WANT'
error FLET1371
error FLET1372
error FLET1374
error FLET1374
error FLET1371
error FLET1371
error FLET1371
refused_parse.flet:2:21
refused_parse.flet:13:9
refused_parse.flet:20:23
refused_parse.flet:26:23
refused_parse.flet:33:18
refused_parse.flet:38:30
refused_parse.flet:42:26
exit 1
WANT
cat > "$work/refused_check.want" <<'WANT'
error FLET1370
error FLET1373
error FLET1373
error FLET1375
refused_check.flet:2:14
refused_check.flet:8:13
refused_check.flet:13:11
refused_check.flet:23:9
exit 1
WANT
check refused-parse "$work/refused_parse.got" "$work/refused_parse.want"
check refused-check "$work/refused_check.got" "$work/refused_check.want"
"$frog" explain FLET2017 > "$work/explain.out" 2>&1
grep -c 'frog test --contracts' "$work/explain.out" > "$work/explain.got"
echo 1 > "$work/explain.want"
check explain "$work/explain.got" "$work/explain.want"

# 6. frog test --contracts: the example's functions keep their contracts; the buggy ones are found and shrunk.
(cd "$example" && timeout 600 "$frog" test --contracts main.flet > "$work/tests.got" 2>&1; echo "exit $?" >> "$work/tests.got")
cat > "$work/tests.want" <<'WANT'
ok   divide: 100 inputs
ok   clamp: 100 inputs
ok   push: 100 inputs
Contracts: 3 passed, 0 failed, 0 skipped
exit 0
WANT
check test-contracts "$work/tests.got" "$work/tests.want"
(cd "$example/buggy" && timeout 600 "$frog" test --contracts main.flet > "$work/buggy.out" 2>&1; echo "exit $?" >> "$work/buggy.out")
{
    grep -o '^FAIL absolute(x = -[0-9]*)' "$work/buggy.out"
    grep -o '^FAIL largest(xs = \[[-0-9, ]*\])' "$work/buggy.out"
    grep -c '^ok   middle: 100 inputs' "$work/buggy.out"
    grep '^Contracts:' "$work/buggy.out"
    grep '^exit' "$work/buggy.out"
} > "$work/buggy.got"
cat > "$work/buggy.want" <<'WANT'
FAIL absolute(x = -1)
FAIL largest(xs = [-1])
1
Contracts: 1 passed, 2 failed, 0 skipped
exit 1
WANT
check test-contracts-buggy "$work/buggy.got" "$work/buggy.want"
(cd "$example/buggy" && timeout 600 "$frog" test --contracts main.flet --seed 7 --runs 20 --filter middle > "$work/filter.got" 2>&1; echo "exit $?" >> "$work/filter.got")
printf 'ok   middle: 20 inputs\nContracts: 1 passed, 0 failed, 0 skipped\nexit 0\n' > "$work/filter.want"
check test-contracts-filter "$work/filter.got" "$work/filter.want"

# 7. frog run --compare: native and FletVm agree on the example and on a failing program; no FletVm, exit 2.
if [ -n "$fletvm" ]; then
    (cd "$example" && timeout 600 "$frog" run --compare main.flet --fletvm "$fletvm" > "$work/compare.got" 2>&1; echo "exit $?" >> "$work/compare.got")
    printf 'native: 4 lines, exit 0\nfletvm: 4 lines, exit 0\nsame on native and fletvm\nexit 0\n' > "$work/compare.want"
    check compare "$work/compare.got" "$work/compare.want"
    (cd "$work/p" && FROG_FLETVM=$fletvm timeout 600 "$frog" run --compare ensures.flet > "$work/compare2.got" 2>&1; echo "exit $?" >> "$work/compare2.got")
    cat > "$work/compare2.want" <<'WANT'
native: 1 lines, exit 2, FLET2017: absolute(x = -3) breaks its ensures: result >= 0 (result = -3)
fletvm: 1 lines, exit 2, FLET2017: absolute(x = -3) breaks its ensures: result >= 0 (result = -3)
same on native and fletvm
exit 0
WANT
    check compare-failure "$work/compare2.got" "$work/compare2.want"
fi
limit=$(command -v timeout)
(cd "$work/p" && PATH=/usr/bin:/bin "$limit" 300 "$frog" run --compare ensures.flet > "$work/nofletvm.out" 2>&1; echo "exit $?" >> "$work/nofletvm.out")
{ grep -c 'no FletVm to compare with' "$work/nofletvm.out"; grep '^exit' "$work/nofletvm.out"; } > "$work/nofletvm.got"
printf '1\nexit 2\n' > "$work/nofletvm.want"
check compare-no-fletvm "$work/nofletvm.got" "$work/nofletvm.want"

echo "$passed of $total checks passed"
[ "$passed" -eq "$total" ]
