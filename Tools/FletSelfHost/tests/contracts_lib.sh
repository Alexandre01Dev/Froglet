#!/usr/bin/env bash
# Proves that contracts are the optional library syntax std.contracts (DESIGN-CONTRACTS-LIB.md, Docs/froglet/contracts.md):
# off unless a project or a file turns them on, refused by `syntax.deny`, declined by `without syntax`; `implies` read in
# a clause on every backend (native, FletVm, web) and refused elsewhere; the project's `contracts { checks = ... }`;
# named contracts; class invariants; the standard set; the library's text kept in step with the host surface.
#
#   Tools/FletSelfHost/tests/contracts_lib.sh <native frog> <work folder> [<FletVm binary>]
#
# <native frog>: a frog built from Tools/FrogCliSelfHost (selfcompile.sh's frog-next). <FletVm binary>: Tools/FletVm
# built natively; without it the FletVm checks are skipped, and said. One `FAIL` line per failing check, then
# `N of M checks passed`; exit 0 when all do.
set -u
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
frog=${1:?usage: contracts_lib.sh <native frog> <work folder> [<FletVm binary>]}
work=${2:?usage: contracts_lib.sh <native frog> <work folder> [<FletVm binary>]}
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
# project <folder> <lines of project.pad inside the block>: a fresh project folder.
project() {
    rm -rf "$1"; mkdir -p "$1"
    printf 'project probe {\n    include std\n%s\n}\n' "$2" > "$1/project.pad"
}
# codes <folder> <file>: `frog check --no-fix` there, one line per diagnostic code, then the exit status.
codes() {
    (cd "$1" && timeout 300 "$frog" check --no-fix "$2" > "$1/check.out" 2>&1; echo "exit $?" >> "$1/check.out")
    { grep -oE '(error|warning) FLET[0-9]+' "$1/check.out" | sed 's/^[a-z]* //'; grep '^exit' "$1/check.out"; } > "$1/codes.got"
}
# run_all <name> <folder> <file>: its output and exit status natively, on FletVm and on the web (the web's output is
# its printed lines and the first uncaught error, as contracts.sh reads it).
run_all() {
    (cd "$2" && timeout 300 "$frog" run --gc-warning off "$3" > "$work/$1.llvm" 2>&1; echo "exit $?" >> "$work/$1.llvm")
    plain_errors "$work/$1.llvm"
    if [ -n "$fletvm" ]; then
        (cd "$2" && timeout 300 "$frog" build --bytecode "$3" -o "$work/$1.fletbc" > "$work/$1.bclog" 2>&1)
        FLETVM_FILE=$work/$1.fletbc timeout 30 "$fletvm" > "$work/$1.fletvm" 2>&1 < /dev/null
        echo "exit $?" >> "$work/$1.fletvm"
        plain_errors "$work/$1.fletvm"
    fi
    mkdir -p "$work/$1-web"
    (cd "$2" && timeout 300 "$frog" build --target web "$3" -o "$work/$1-web" > "$work/$1.weblog" 2>&1)
    timeout 30 node "$here/shortcuts_web.mjs" "$work/$1-web/probe.js" > "$work/$1.webout" 2>&1
}
# same_all <name> <expected file>: the three backends against it (the web without the exit line).
same_all() {
    check "$1-llvm" "$work/$1.llvm" "$2"
    if [ -n "$fletvm" ]; then check "$1-fletvm" "$work/$1.fletvm" "$2"; fi
    # The web: the lines the program printed (as many as expected before the error), then its first uncaught error.
    grep -v '^exit' "$2" > "$2.web"
    lines=$(grep -vc '^FLET' "$2.web")
    { head -n "$lines" "$work/$1.webout"; grep -m1 '^froglet: FLET' "$work/$1.webout" | sed 's/^froglet: //'; } > "$work/$1.web"
    check "$1-web" "$work/$1.web" "$2.web"
}
[ -n "$fletvm" ] || echo "skip fletvm: no FletVm binary given"

# 1. Off by default: a clause in a project that does not turn the syntax on is FLET1709, naming both ways to turn it on.
project "$work/off" ""
cat > "$work/off/main.flet" <<'FLET'
fun half(n: Int): Int
    requires n % 2 == 0
{
    return n / 2;
}
print(half(4));
FLET
codes "$work/off" main.flet
printf 'FLET1709\nexit 1\n' > "$work/off.want"
check off-refused "$work/off/codes.got" "$work/off.want"
{ grep -c "syntax = \[contracts\]" "$work/off/check.out"; grep -c "import std.contracts.\* with syntax" "$work/off/check.out"; } > "$work/off.names"
printf '1\n1\n' > "$work/off.names.want"
check off-names-the-lines "$work/off.names" "$work/off.names.want"

# 2. Denied: `syntax.deny = [contracts]` refuses a clause (FLET1759) and `with syntax` on the library (FLET1760).
project "$work/deny" "    syntax.deny = [contracts]"
cp "$work/off/main.flet" "$work/deny/main.flet"
codes "$work/deny" main.flet
printf 'FLET1759\nexit 1\n' > "$work/deny.want"
check deny-clause "$work/deny/codes.got" "$work/deny.want"
{ echo 'import std.contracts.* with syntax;'; echo 'print(NonEmpty([1]));'; } > "$work/deny/with.flet"
codes "$work/deny" with.flet
printf 'FLET1760\nexit 1\n' > "$work/deny-with.want"
check deny-with-syntax "$work/deny/codes.got" "$work/deny-with.want"

# 3. One file turns it on with `import std.contracts.* with syntax`, in a project that does not: the clause is checked,
#    and the standard set's functions are there.
project "$work/file" ""
cat > "$work/file/main.flet" <<'FLET'
import std.contracts.* with syntax;

fun average(xs: List<Int>): Int
    requires NonEmpty(xs)
{
    return xs.sum() / xs.length;
}
print(average([2, 4]));
print(average([]));
FLET
(cd "$work/file" && timeout 300 "$frog" run --gc-warning off main.flet > "$work/file.got" 2>&1; echo "exit $?" >> "$work/file.got")
plain_errors "$work/file.got"
cat > "$work/file.want" <<'WANT'
3
FLET2016: average(xs = []) breaks its requires: NonEmpty(xs)
exit 2
WANT
check file-with-syntax "$work/file.got" "$work/file.want"

# 4. A file declines the project's syntax with `import std.contracts.* without syntax`: its clause is refused there.
project "$work/declined" "    syntax = [contracts]"
{ echo 'import std.contracts.* without syntax;'; cat "$work/off/main.flet"; } > "$work/declined/main.flet"
codes "$work/declined" main.flet
check declined "$work/declined/codes.got" "$work/off.want"
grep -c "without syntax' on line 1" "$work/declined/check.out" > "$work/declined.line"
echo 1 > "$work/one.want"
check declined-names-the-line "$work/declined.line" "$work/one.want"

# 5. `implies` in a clause, on every backend: `a implies b` holds when a is false, and when both are true.
project "$work/implies" "    syntax = [contracts]
    startup = \"main.flet\""
cat > "$work/implies/main.flet" <<'FLET'
// A discount lowers the price; no discount keeps it.
fun price(total: Int, discount: Int): Int
    requires total >= 0 && discount >= 0
    ensures discount > 0 implies result < total
    ensures discount == 0 implies result == total
{
    if (discount >= total) {
        return 0;
    }
    return total - discount;
}

// Wrong on purpose: a discount of 0 still takes 1 off.
fun wrongPrice(total: Int, discount: Int): Int
    ensures discount == 0 implies result == total
{
    return total - discount - 1;
}

print(price(100, 0));
print(price(100, 30));
print(wrongPrice(100, 5));
print(wrongPrice(100, 0));
FLET
run_all implies "$work/implies" main.flet
cat > "$work/implies.want" <<'WANT'
100
70
94
FLET2017: wrongPrice(total = 100, discount = 0) breaks its ensures: discount == 0 implies result == total (result = 99)
exit 2
WANT
same_all implies "$work/implies.want"

# 6. `implies` outside a contract is refused, naming what to write.
cat > "$work/implies/stray.flet" <<'FLET'
Bool a = true;
Bool b = false;
print(a implies b);
FLET
codes "$work/implies" stray.flet
printf 'FLET1371\nexit 1\n' > "$work/stray.want"
check implies-outside-refused "$work/implies/codes.got" "$work/stray.want"
grep -c "write '!(a) || (b)'" "$work/implies/check.out" > "$work/stray.names"
check implies-outside-names-the-form "$work/stray.names" "$work/one.want"

# 7. `contracts { checks = requires }`: a broken ensures runs on, a broken requires still stops; `checks = off`: neither
#    stops. A wrong value is FLET1756.
cat > "$work/checks.flet" <<'FLET'
fun twice(n: Int): Int
    requires n >= 0
    ensures result == n * 2
{
    return n * 3;
}
print(twice(2));
print(twice(-1));
print("end");
FLET
project "$work/checks-requires" "    syntax = [contracts]
    contracts {
        checks = requires
    }"
cp "$work/checks.flet" "$work/checks-requires/main.flet"
(cd "$work/checks-requires" && timeout 300 "$frog" run --gc-warning off main.flet > "$work/checks-requires.got" 2>&1; echo "exit $?" >> "$work/checks-requires.got")
plain_errors "$work/checks-requires.got"
cat > "$work/checks-requires.want" <<'WANT'
6
FLET2016: twice(n = -1) breaks its requires: n >= 0
exit 2
WANT
check checks-requires "$work/checks-requires.got" "$work/checks-requires.want"
project "$work/checks-off" "    syntax = [contracts]
    contracts {
        checks = off
    }"
cp "$work/checks.flet" "$work/checks-off/main.flet"
(cd "$work/checks-off" && timeout 300 "$frog" run --gc-warning off main.flet > "$work/checks-off.got" 2>&1; echo "exit $?" >> "$work/checks-off.got")
printf '6\n-3\nend\nexit 0\n' > "$work/checks-off.want"
check checks-off "$work/checks-off.got" "$work/checks-off.want"
project "$work/checks-bad" "    syntax = [contracts]
    contracts {
        checks = sometimes
    }"
cp "$work/checks.flet" "$work/checks-bad/main.flet"
codes "$work/checks-bad" main.flet
printf 'FLET1756\nexit 1\n' > "$work/checks-bad.want"
check checks-bad-value "$work/checks-bad/codes.got" "$work/checks-bad.want"

# 8. A named contract: declared once, used in clauses; inside it `result` means nothing (FLET1373).
project "$work/named" "    syntax = [contracts]"
cat > "$work/named/main.flet" <<'FLET'
contract Percent(p: Int) {
    p >= 0
    p <= 100
}

fun discount(price: Int, percent: Int): Int
    requires Percent(percent)
    ensures result >= 0 && result <= price
{
    return price * percent / 100;
}
print(Percent(50));
print(discount(200, 25));
print(discount(200, 150));
FLET
(cd "$work/named" && timeout 300 "$frog" run --gc-warning off main.flet > "$work/named.got" 2>&1; echo "exit $?" >> "$work/named.got")
plain_errors "$work/named.got"
cat > "$work/named.want" <<'WANT'
true
50
FLET2016: discount(price = 200, percent = 150) breaks its requires: Percent(percent)
exit 2
WANT
check named-contract "$work/named.got" "$work/named.want"
cat > "$work/named/result.flet" <<'FLET'
contract Small(n: Int) {
    result < 10
}
print(Small(1));
FLET
codes "$work/named" result.flet
printf 'FLET1373\nexit 1\n' > "$work/named-result.want"
check named-contract-result-refused "$work/named/codes.got" "$work/named-result.want"

# 9. A class invariant: checked after the constructor and after each method.
project "$work/invariant" "    syntax = [contracts]
    startup = \"main.flet\""
cat > "$work/invariant/main.flet" <<'FLET'
class Account {
    var balance: Int;
    invariant this.balance >= 0

    init(balance: Int) {
        this.balance = balance;
    }

    fun deposit(amount: Int) {
        this.balance = this.balance + amount;
    }

    fun withdraw(amount: Int) {
        this.balance = this.balance - amount;
    }
}

Account account = Account(10);
account.deposit(5);
print(account.balance);
account.withdraw(20);
print(account.balance);
FLET
run_all invariant "$work/invariant" main.flet
cat > "$work/invariant.want" <<'WANT'
15
FLET2017: Account.withdraw(amount = 20) breaks the invariant of Account: this.balance >= 0
exit 2
WANT
same_all invariant "$work/invariant.want"
cat > "$work/invariant/init.flet" <<'FLET'
class Account {
    var balance: Int;
    invariant this.balance >= 0

    init(balance: Int) {
        this.balance = balance;
    }
}
Account account = Account(-5);
print(account.balance);
FLET
(cd "$work/invariant" && timeout 300 "$frog" run --gc-warning off init.flet > "$work/invariant-init.got" 2>&1; echo "exit $?" >> "$work/invariant-init.got")
plain_errors "$work/invariant-init.got"
printf 'FLET2017: Account(balance = -5) breaks the invariant of Account: this.balance >= 0\nexit 2\n' > "$work/invariant-init.want"
check invariant-after-init "$work/invariant-init.got" "$work/invariant-init.want"

# 10. The standard set, as plain functions.
project "$work/set" "    syntax = [contracts]"
cat > "$work/set/main.flet" <<'FLET'
import std.contracts.*;
print([NonEmpty([1]), NotBlank(" "), InRange(5, 1, 5), Positive(0), NonNegative(0)]);
print([Sorted([1, 2, 2]), Distinct([1, 2, 1]), SameLength([1], [2]), SameElements([3, 1, 2], [1, 2, 3]), OneOf(4, [1, 2])]);
FLET
(cd "$work/set" && timeout 300 "$frog" run --gc-warning off main.flet > "$work/set.got" 2>&1; echo "exit $?" >> "$work/set.got")
printf '[true, false, true, false, true]\n[true, false, true, true, false]\nexit 0\n' > "$work/set.want"
check standard-set "$work/set.got" "$work/set.want"

# 11. The library's text and the host surface's copy agree.
awk -F '\t' '$1 == "generatedSource" && $2 == "std.contracts"' "$root/Tools/FrogCliSelfHost/surface/cli-host-surface.txt" | cut -f3- | tr '\t' '\n' > "$work/surface.flet"
sed 's/\r$//' "$root/Tools/FletSelfHost/Bundled/std.contracts/contracts.flet" > "$work/library.flet"
check library-in-surface "$work/surface.flet" "$work/library.flet"

# 12. The example project prints expected.txt natively and on FletVm; its refused/ project shows FLET1709.
example=$root/Examples/Froglet/contracts-lib
(cd "$example" && timeout 300 "$frog" run --gc-warning off main.flet > "$work/example.llvm" 2>&1)
check example-llvm "$work/example.llvm" "$example/expected.txt"
if [ -n "$fletvm" ]; then
    (cd "$example" && timeout 300 "$frog" build --bytecode main.flet -o "$work/example.fletbc" > "$work/example.bclog" 2>&1)
    FLETVM_FILE=$work/example.fletbc timeout 30 "$fletvm" > "$work/example.fletvm" 2>&1 < /dev/null
    check example-fletvm "$work/example.fletvm" "$example/expected.txt"
fi
rm -rf "$work/refused"; cp -r "$example/refused" "$work/refused"
codes "$work/refused" main.flet
check example-refused "$work/refused/codes.got" "$work/off.want"

echo "$passed of $total checks passed"
[ "$passed" -eq "$total" ]
