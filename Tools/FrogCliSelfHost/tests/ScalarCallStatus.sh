#!/usr/bin/env bash
# ScalarCallStatus.sh <native frog> <scratch folder>
# A standalone LLVM driver can use --source and --ir <unit folder> <check kinds: 0 or 1>.
set -euo pipefail

program() {
    cat <<'FLET'
fun negative(x: Int): Bool { return x < 0; }
fun choose(x: Int, y: Int): Int { return if (x < y) x else y; }
fun flip(x: Bool): Bool { return !x; }
fun scale(x: Float, y: Float): Float { return x * y + x; }
fun checked(x: Int): Int { return x + 1; }
fun divide(x: Int, y: Int): Int { return x / y; }
fun quotient(x: Float, y: Float): Float { return x / y; }
fun outside(x: Int): Int { return [1, 2][x]; }
fun fail(x: Int): Int {
    if (x == 0) { throw Error("Rejected", "zero"); }
    return x;
}
Int visits = 0;
fun count(x: Int): Int { visits += 1; return x; }
fun apply(x: Int, op: fun(Int): Int): Int { return op(x); }
fun relay(x: Int, y: Int): Int { return choose(x, y); }
fun identity(value: Int): Int { return value; }
fun narrow(value: Int8): Int { return value; }
// Even unused arguments must pass their checks.
fun required(a: Int, b: Int): Int { return a; }
fun mismatch(a: Int, b: Int): Int { return b; }
fun main() {
    print(negative(-3));
    print(relay(8, 2));
    print(flip(true));
    print(scale(0.75, 3.0));
    print(choose(count(4), count(1)));
    print(visits);
    try { print(checked(9223372036854775807)); } catch (e: Error) { print(e.code); }
    try { print(divide(10, 0)); } catch (e: Error) { print(e.code); }
    try { print(quotient(2.0, 0.0)); } catch (e: Error) { print(e.code); }
    try { print(outside(2)); } catch (e: Error) { print(e.code); }
    try { print(fail(0)); } catch (e: Error) { print(e.code); }
    print(apply(2, fun(x: Int): Int => x));
    try { print(apply(0, fun(x: Int): Int => 5 / x)); } catch (e: Error) { print(e.code); }
    print(relay(0, -4));
    Any boxed = 6;
    Any other = 42;
    Any wrong = "text";
    Any large = 300;
    print(choose(other, boxed));
    print(identity(boxed));
    try { print(checked(large)); } catch (e: Error) { print(e.code); }
    try { print(narrow(large)); } catch (e: Error) { print(e.code); }
    try { print(required(7, wrong)); } catch (e: Error) { print(e.code); }
    try { print(mismatch(wrong, other)); } catch (e: Error) { print(e.code); }
}
FLET
}

# Examine the caller before LLVM can inline a body. The argument checks
# and the tests after a call have separate reasons to remain.
check_ir() {
    python3 - "$1" "$2" <<'PY'
import re, sys
from pathlib import Path
ir = '\n'.join(p.read_text() for p in Path(sys.argv[1]).glob('unit_f*.ll'))
debug = sys.argv[2] == '1'
leaves = {'negative', 'choose', 'flip', 'scale', 'identity'}
others = {'checked', 'divide', 'quotient', 'outside', 'fail', 'count', 'apply',
          'relay', 'narrow', 'required', 'mismatch'}
seen = set()
for name, following in re.findall(r'call [^\n@]*@flcall_flet_f_(\w+)\(.*\)\n([^\n]*)', ir):
    if name in leaves | others:
        seen.add(name)
        assert ('load ptr, ptr %status' in following) == (debug or name in others), (name, following)
assert seen == leaves | others, (leaves | others) - seen
assert re.search(r'call i64 %\w+\(ptr %mod, .*\)\n.*load ptr, ptr %status', ir), 'indirect call'
assert ir.count('call void @fletllvm_check_given(') == (6 if debug else 3)
PY
}

if [ "$1" = --source ]; then program; exit; fi
if [ "$1" = --ir ]; then check_ir "$2" "$3"; exit; fi
frog=$1
work=$(mktemp -d "$2/scalar-calls.XXXXXX")
export HOME="$work" USERPROFILE="$work" FROG_CHECK_NATIVE_MODULE=1 FROG_FLETOBJ=0
program > "$work/calls.flet"
cat > "$work/want" <<'EXPECTED'
true
2
false
3
1
2
FLET2003
FLET2002
FLET2002
FLET2501
Rejected
2
FLET2002
-4
6
6
301
FLET2005
FLET2005
FLET2005
EXPECTED
for config in 128:0 1:1 1:0; do
    chunks=${config%:*}
    check=${config#*:}
    FROG_CHECK_KINDS=$check "$frog" build --native --release --keep-ir --chunks "$chunks" \
        --entry main "$work/calls.flet" -o "$work/calls"
    "$work/calls" > "$work/got"
    diff -u "$work/want" "$work/got"
    FROGLET_MEMORY_QUOTA=16777216 FROGLET_GC_BUDGET_NS=1 "$work/calls" > "$work/got"
    diff -u "$work/want" "$work/got"
    if [ "$chunks" = 1 ]; then check_ir "$work"/.frog/cache/selfhost-rt/work_calls-* "$check"; fi
done

if FROGLET_FAIL_ALLOC_AT=16 "$work/calls" > "$work/got" 2> "$work/err"; then
    echo "Expected the injected allocation failure" >&2
    exit 1
fi
grep -q FLET9030 "$work/err"

# The argument and result kinds have not changed. The caller must still
# be rebuilt when a checked operation appears in the callee's unit.
sed 's/identity(value: Int): Int { return value;/identity(value: Int): Int { return value + 9223372036854775807;/' \
    "$work/calls.flet" > "$work/changed"
cp "$work/changed" "$work/calls.flet"
FROG_CHECK_KINDS=0 "$frog" build --native --release --keep-ir --chunks 1 \
    --entry main "$work/calls.flet" -o "$work/calls"
if "$work/calls" > "$work/got" 2> "$work/err"; then
    echo "Expected the new overflow to reach the caller" >&2
    exit 1
fi
grep -q FLET2003 "$work/err"
echo "Scalar call status: ok"
