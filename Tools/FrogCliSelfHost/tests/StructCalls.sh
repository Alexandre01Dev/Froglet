#!/usr/bin/env bash
# StructCalls.sh <native frog> <scratch folder>
set -euo pipefail
frog=$1
d=$(mktemp -d "$2/struct-calls.XXXXXX")
export HOME="$d" USERPROFILE="$d" NO_COLOR=1 FROG_FLETOBJ=0 FROG_CHECK_NATIVE_MODULE=1
unset FROGLET_MEMORY_QUOTA FROGLET_FAIL_ALLOC_AT FROGLET_FAIL_ALLOC_ONE_IN
cat > "$d/calls.flet" <<'FLET'
struct Dial {
    Int reading = 7;
    fun add(amount: Int): Void { this.reading += amount; }
}
fun nextDial(d: Dial): Dial { d.add(3); return d; }
fun score(n: Int): Int {
    Dial current = Dial();
    Int sum = 0;
    Int i = 0;
    while (i < n) {
        Dial previous = current;
        current = nextDial(current);
        current.add(i % 5);
        if (current.reading > 29) { current.reading -= 26; }
        sum += previous.reading + current.reading;
        i += 1;
    }
    return sum;
}
fun repeatScore(n: Int, span: Int): Int {
    Int sum = 0;
    for (j in 0..10) { sum += score(n + j % span); }
    return sum;
}
fun grow(n: Int): Int {
    Dial d = Dial();
    d.add(9223372036854775752);
    Int i = 0;
    while (i < n) { d.add(1); i += 1; }
    return d.reading % 97;
}
fun batches(n: Int): Int {
    Int sum = 0;
    for (j in 0..8) {
        Int batch = j / 3;
        sum += grow(n + batch % 3);
    }
    return sum;
}
print(repeatScore(-1, 3), repeatScore(31, 2), repeatScore(32, 1));
print(repeatScore(72, 2), repeatScore(72, 3), repeatScore(72, 4));
try { print(repeatScore(72, 0)); } catch (e: Error) { print(e.code); }
print(batches(46));
// A new argument overflows inside the method after two successful batches.
try { print(batches(47)); } catch (e: Error) { print(e.code); }
Int total = 0;
for (j in 0..7) { total += score(80 + j % 3); }
print(total);
FLET
cat > "$d/calls.want" <<'OUT'
51 9110 9170
23465 23544 23649
FLET2002
615
FLET2003
18170
OUT
cat > "$d/visible.flet" <<'FLET'
Int ticks = 0;
fun tick(): Int { ticks += 1; return 1; }
struct Meter {
    Int count = 0;
    fun record(): Void { this.count += tick(); }
}
fun observed(n: Int): Int {
    Meter m = Meter();
    Int i = 0;
    while (i < n) { m.record(); i += 1; }
    return m.count;
}
// Taking an address must not weaken the facts about Meter above.
struct Slot { Int count = 0; }
fun change(ref a: Int) { a += 2; }
fun indirect(n: Int): Int {
    Slot m = Slot();
    Int i = 0;
    while (i < n) { change(ref m.count); m.count = m.count % 11; i += 1; }
    return m.count;
}
class Cell { Int hits = 0; }
Cell shared = Cell();
struct Observer {
    var target: Cell;
    init(target: Cell) { this.target = target; }
    fun pulse(): Void { this.target.hits += 1; }
}
fun aliased(n: Int): Int {
    Observer first = Observer(shared);
    Observer second = first;
    Int i = 0;
    while (i < n) { second.pulse(); i += 1; }
    return first.target.hits;
}
fun short(n: Int): Int {
    Meter m = Meter();
    Int i = 0;
    while (i < n) {
        if (i > 2) { return m.count; }
        m.count += 2;
        i += 1;
    }
    return m.count;
}
// Copies too wide for frame storage must still allocate on every call.
struct Wide {
    Int count = 0;
    Int a = 1; Int b = 2; Int c = 3; Int d = 4;
    Int e = 5; Int f = 6; Int g = 7; Int h = 8;
}
fun copies(n: Int): Int {
    Wide state = Wide();
    Int i = 0;
    while (i < n) {
        Wide other = state;
        other.count += other.a;
        state = other;
        i += 1;
    }
    return state.count;
}
fun effects(n: Int): Int {
    Int sum = 0;
    for (j in 0..5) { sum += observed(n); }
    return sum;
}
fun refs(n: Int): Int {
    Int sum = 0;
    for (j in 0..5) { sum += indirect(n); }
    return sum;
}
fun aliases(n: Int): Int {
    Int sum = 0;
    for (j in 0..5) { sum += aliased(n); }
    return sum;
}
fun exits(n: Int): Int {
    Int sum = 0;
    for (j in 0..5) { sum += short(n); }
    return sum;
}
fun allocations(n: Int): Int {
    Int sum = 0;
    for (j in 0..5) { sum += copies(n); }
    return sum;
}
// A dead closure can cause the prologue to allocate before the return.
fun hiddenCell(n: Int): Int {
    Int sum = 0;
    Int i = 0;
    while (i < n) { sum += i; i += 1; }
    return sum;
    var later = fun(): Int => sum;
}
fun capture(n: Int): Int {
    Int sum = 0;
    for (j in 0..5) { sum += hiddenCell(n); }
    return sum;
}
print(effects(41), ticks, refs(41), exits(41), aliases(41), shared.hits);
try { print(allocations(200)); } catch (e: Error) { print(e.code); }
print(capture(41));
FLET
cat > "$d/visible.want" <<'OUT'
205 205 25 30 615 205
1000
4100
OUT
for name in calls visible; do
    for check in 0 1; do
        FROG_CHECK_KINDS=$check "$frog" build --native --release --no-cache --keep-ir --chunks 128 "$d/$name.flet" -o "$d/prog"
        for limit in FROGLET_GC_THRESHOLD=1 FROGLET_MEMORY_QUOTA=16777216; do
            env "$limit" FROGLET_LEAK_REPORT=1 "$d/prog" > "$d/got" 2> "$d/err"
            diff -u "$d/$name.want" "$d/got"
            if test -s "$d/err"; then cat "$d/err" >&2; exit 1; fi
        done
        ir=("$d"/.frog/cache/selfhost-rt/work_"$name"-*/module.ll)
        if [[ $name == calls && $check == 0 && ( $(uname -s) == Darwin || $(uname -s) == Linux ) ]]; then
            test "$(grep -c '^reuse_' "${ir[@]}")" = 3
            test "$(grep -c '^ordinary:' "${ir[@]}")" = 2
        elif grep -q '^reuse_' "${ir[@]}"; then
            echo "Unexpected reuse in $name (check=$check)" >&2; exit 1
        fi
        if [[ $name == visible ]]; then
            # Well into the repeated calls, past one complete traversal.
            FROGLET_POOL_CAPACITY=0 FROGLET_FAIL_ALLOC_AT=900 FROGLET_LEAK_REPORT=1 "$d/prog" > "$d/got" 2> "$d/err"
            sed 's/^1000$/FLET9030/' "$d/visible.want" | diff -u - "$d/got"
            test ! -s "$d/err"
            if FROGLET_MEMORY_QUOTA=1 "$d/prog" > "$d/limited" 2>&1; then exit 1; fi
            grep -q FLET9030 "$d/limited"
        fi
    done
done
echo "ok   local struct copies, repeated calls, checked failures, effects, aliases and allocation injection"
