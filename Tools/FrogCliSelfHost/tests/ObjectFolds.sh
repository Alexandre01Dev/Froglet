#!/usr/bin/env bash
# ObjectFolds.sh <native frog> <scratch folder>
set -euo pipefail
frog=$1
work=$(mktemp -d "$2/temporary.XXXXXX")
export HOME="$work" USERPROFILE="$work"
echo "Object fold scratch: $work"
export FROG_CHECK_KINDS=0 FROG_FLETOBJ=0

# Test the IR as well as the answers: falling back everywhere would print
# the right answers too. Each source uses a single chunk size per work folder.
check_ir() {
    python3 - "$work" "$@" <<'PY'
from pathlib import Path
import re, sys
root, name, *expected = sys.argv[1:]
files = list(Path(root).glob(f".frog/cache/selfhost-rt/work_{name}-*/*.ll"))
assert files, name
ir = "\n".join(f.read_text() for f in files)
assert ir.count("load i8, ptr @froglet_oom_catchable") == len(expected), (name, expected)
assert ir.count("call ptr @froglet_world_current()") == len(expected), name
if not expected:
    assert "@froglet_oom_catchable" not in ir, name
for value in expected:
    assert re.search(fr"phi i64 \[ {value}, %", ir), (name, value)
PY
}

build() {
    "$frog" build --native --chunks "$2" "$work/$1.flet" -o "$work/$1"
}

cat > "$work/shapes.flet" <<'FLET'
class Path {
    var before: Path?;
    var amount: Int;
    init(before: Path?, amount: Int) { this.before = before; this.amount = amount; }
}
fun path(n: Int): Path? {
    Path? last = null;
    for (i in 1..n) { last = Path(last, i * 2); }
    return last;
}
fun reducePath(last: Path?): Int {
    var result = 5;
    Path? p = last;
    while (true) {
        Path? item = p;
        if (item == null) { return result; }
        result -= item.amount;
        p = item.before;
    }
    return result;
}
class Fork {
    var low: Fork?;
    var high: Fork?;
    init(low: Fork?, high: Fork?) { this.low = low; this.high = high; }
}
fun uneven(n: Int): Fork {
    return if (n <= 1) Fork(null, null) else Fork(uneven(n - 1), uneven(n - 2));
}
fun weight(f: Fork?): Int {
    return if (f == null) 2 else weight(f.low) + weight(f.high);
}
fun pathResult(): Int { return reducePath(path(11)); }
fun forkResult(): Int { return weight(uneven(7)); }
fun live(n: Int): Int { return reducePath(path(n)); }
Int visits = 0;
fun visible(n: Int): Path? { visits += 1; return Path(null, n); }
fun observed(): Int { return reducePath(visible(6)); }
fun touch(last: Path?): Int {
    if (last == null) { return 0; }
    last.amount += 1;
    return last.amount;
}
fun mutableRead(): Int { return touch(path(10)); }
fun large(n: Int): Path { return Path(null, 2147483647 + n); }
fun largeRead(): Int { return reducePath(large(2)); }
// No constructor call, an effectful one, and one that reads its defaults.
class Defaulted { var amount: Int = 41; }
fun automatic(n: Int): Defaulted { return Defaulted(); }
fun value(d: Defaulted): Int { return d.amount; }
fun defaultRead(): Int { return value(automatic(2)); }
class Changed {
    var amount: Int = 7;
    init(amount: Int) { visits += 1; this.amount += amount; }
}
fun changed(n: Int): Changed { return Changed(n); }
fun changedValue(d: Changed): Int { return d.amount; }
fun constructorRead(): Int { return changedValue(changed(4)); }
class Decimal {
    var amount: Float;
    init(amount: Float) { this.amount = amount; }
}
fun decimal(n: Int): Decimal { return Decimal(n); }
fun decimalValue(d: Decimal): Int { return if (d.amount is Float) 8 else 9; }
fun decimalRead(): Int { return decimalValue(decimal(1)); }
// The literal is only one predecessor of the call.
fun joined(flag: Bool): Int { return reducePath(path(if (flag) 6 else 3)); }
// The first subtree primes the memo for the second. Its true height
// exceeds the limit, though the evaluator itself never goes that deep.
fun tall(n: Int): Fork {
    if (n == 60) { return Fork(tall(29), tall(55)); }
    return if (n == 0) Fork(null, null) else Fork(tall(n - 1), null);
}
fun tallRead(): Int { return weight(tall(60)); }
// A borrowed field stays on the operand stack across both calls.
fun combine(p: Path?, n: Int): Int { return if (p == null) n else n + p.amount; }
fun held(p: Path): Int { return combine(p.before, reducePath(path(5))); }
fun same(f: Fork): Int { return if (f.low == f.high) 1 else 0; }
fun twins(n: Int): Fork {
    return if (n == 0) Fork(null, null) else Fork(twins(n - 1), twins(n - 1));
}
fun identityRead(): Int { return same(twins(2)); }
// A small memo would conceal over eight million allocations. Keep the
// branch reachable by the compiler, but never execute that allocation.
fun enormous(n: Int): Int { return if (n < 0) weight(twins(22)) else n; }
print(pathResult());
print(forkResult());
print(live(9));
print(observed());
print(visits);
print(mutableRead());
print(largeRead());
print(defaultRead(), constructorRead(), visits, decimalRead());
print(joined(true), joined(false), tallRead());
print(held(Path(Path(null, 21), 9)), identityRead(), enormous(1));
FLET
printf '%s\n' -105 84 -67 -1 1 19 -2147483644 '41 11 2 8' '-25 -1 176' '6 0 1' > "$work/expected"
for chunks in 1 4 128; do
    name=shapes$chunks
    cp "$work/shapes.flet" "$work/$name.flet"
    FROG_CHECK_NATIVE_MODULE=1 build "$name" "$chunks"
    "$work/$name" > "$work/out"
    cmp "$work/expected" "$work/out"
    FROGLET_MEMORY_QUOTA=16777216 "$work/$name" > "$work/limited"
    cmp "$work/expected" "$work/limited"
    check_ir "$name" -105 84 -15
done

# Only the producer changes. The literal and both calls in the cached unit
# stay identical. Switching kind checks also changes the artifact and unit.
sed '/^class Fork/,$d' "$work/shapes.flet" > "$work/path.txt"
cat >> "$work/path.txt" <<'FLET'
fun answer(): Int { return reducePath(path(201)); }
print(answer());
FLET
cp "$work/path.txt" "$work/reuse.flet"
build reuse 1
check_ir reuse -40195
test "$("$work/reuse")" = -40195
for setting in FROGLET_MEMORY_QUOTA=2048 FROGLET_FAIL_ALLOC_AT=16; do
    if env "$setting" "$work/reuse" > "$work/failure" 2>&1; then
        echo "Expected allocation failure with $setting" >&2
        exit 1
    fi
    grep -q FLET9030 "$work/failure"
done
sed 's/i \* 2/i * 3/' "$work/path.txt" > "$work/reuse.flet"
build reuse 1
check_ir reuse -60295
test "$("$work/reuse")" = -60295
FROG_CHECK_KINDS=1 build reuse 1
check_ir reuse
test "$("$work/reuse")" = -60295

# Even an observer in a different function rules out allocation removal.
echo 'include std.memory as memory;' > "$work/meter.flet"
cat "$work/path.txt" >> "$work/meter.flet"
echo 'print(memory.bytes() >= 0);' >> "$work/meter.flet"
build meter 128
check_ir meter
test "$("$work/meter")" = $'-40195\ntrue'

# The worker runtime has thread-local allocation controls.
cp "$work/path.txt" "$work/thread.flet"
cat >> "$work/thread.flet" <<'FLET'
fun runOnWorker(n: Int): Int { return answer() + n; }
print(Worker.spawn(runOnWorker, 1).joinBlocking());
FLET
build thread 1
check_ir thread
test "$("$work/thread")" = $'-40195\n-40194'

cat >> "$work/shapes.flet" <<'FLET'
fun fail(n: Int): Path { return Path(null, 9223372036854775807 + n); }
fun caught(): Int { return reducePath(fail(1)); }
try { print(caught()); } catch (e: Error) { print(e.code); }
FLET
echo FLET2003 >> "$work/expected"
build shapes 128
check_ir shapes
"$work/shapes" > "$work/out"
cmp "$work/expected" "$work/out"
echo "ok   temporary graphs, types, constructors, control flow, quotas, checked builds, cache and workers"
