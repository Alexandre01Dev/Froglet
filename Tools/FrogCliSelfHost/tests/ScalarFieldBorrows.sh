#!/usr/bin/env bash
# ScalarFieldBorrows.sh <native frog> <scratch folder>
set -euo pipefail
frog=$1
work=$(mktemp -d "$2/field-borrows.XXXXXX")
export HOME="$work" USERPROFILE="$work" FROG_CHECK_NATIVE_MODULE=1 FROG_FLETOBJ=0
cat > "$work/fields.flet" <<'FLET'
include std.math as math;
class Meter {
    var n: Int;
    init(n: Int) { this.n = n; }
}
class Box {
    var item: Meter?;
    init(item: Meter?) { this.item = item; }
}
class Link {
    var next: Link?;
    var n: Int = 0;
    init() { this.next = null; }
}
fun adjust(xs: List<Meter>, ys: List<Meter>, i: Int, delta: Int): Int {
    Meter a = xs[0];
    Meter b = ys[i];
    a.n += delta;
    Int value = (b.n += a.n);
    return a.n + value;
}
fun walk(xs: List<Meter>): Int {
    Int sum = 0;
    for (x in xs) {
        x.n += 1;
        sum += x.n;
    }
    return sum;
}
fun root(xs: List<Meter>, scale: Float): Float {
    Meter m = xs[0];
    Float factor = math.sqrt(scale);
    m.n += 2;
    return m.n * factor;
}
fun plus(n: Int): Int { return n + 1; }
fun pinned(xs: List<Meter>, delta: Int): Int {
    Meter m = xs[0];
    // The target stays on the operand stack across a call.
    m.n += plus(delta);
    return m.n;
}
fun take(xs: List<Meter>): Meter {
    Meter m = xs[0];
    m.n += 1;
    return m;
}
fun erase(a: Box, b: Box): Int {
    Meter? m = a.item;
    if (m != null) {
        m.n += 1;
        // Null has no count but the field's old value does.
        b.item = null;
        return m.n;
    }
    return -1;
}
fun replace(xs: List<Meter>, ys: List<Meter>): Int {
    Meter m = xs[0];
    m.n += 2;
    ys[0] = ys[1];
    return m.n;
}
fun reset(ref item: Meter?, n: Int): Int {
    item = null;
    return n + 1;
}
fun indirect(a: Box, b: Box): Int {
    Meter? m = a.item;
    if (m != null) {
        m.n += reset(ref b.item, m.n);
        return m.n;
    }
    return -1;
}
fun captured(xs: List<Meter>): Int {
    Meter m = xs[0];
    fun read(): Int { return m.n; }
    m.n += 3;
    xs[0] = xs[1];
    return read();
}
fun caught(xs: List<Meter>, i: Int): Int {
    Meter m = xs[0];
    try { m.n += xs[i].n; }
    catch (e: Error) { xs[0] = xs[1]; print(e.code); }
    return m.n;
}
fun cycle(xs: List<Link>): Int {
    Link m = xs[0];
    m.n += 1;
    return m.n;
}
fun moved(): Int {
    List<Meter> xs = [Meter(7), Meter(2)];
    return adjust(xs, xs, 0, 3);
}
fun main(): Int {
    List<Meter> xs = [Meter(3), Meter(5)];
    print(adjust(xs, xs, 0, 1), adjust(xs, xs, 1, 2), walk(xs));
    print(root(xs, 9.0) == 39.0, pinned(xs, 2));
    try { print(pinned(xs, 9223372036854775807)); } catch (e: Error) { print(e.code, xs[0].n); }
    List<Meter> large = [Meter(2), Meter(9223372036854775807)];
    try { print(adjust(large, large, 1, 3)); } catch (e: Error) { print(e.code, large[0].n); }
    print(take([Meter(40)]).n);
    Box b = Box(Meter(20));
    print(erase(b, b), b.item == null);
    Box c = Box(Meter(12));
    print(indirect(c, c), c.item == null);
    print(replace(xs, xs), xs[0].n);
    print(captured([Meter(8), Meter(1)]));
    print(caught([Meter(9), Meter(1)], 3));
    Link link = Link();
    link.next = link;
    print(cycle([link]));
    link.next = null;
    var worker = Worker.spawn(moved);
    print(worker.joinBlocking());
    return 0;
}
FLET
cat > "$work/expected" <<'EXPECTED'
16 25 27
true 16
FLET2003 16
FLET2003 5
41
21 true
25 true
18 16
11
FLET2501
9
1
40
EXPECTED
for chunks in 1 4 1024; do
    "$frog" build --native --no-cache --keep-ir --entry main --chunks "$chunks" "$work/fields.flet" -o "$work/program"
    for limit in FROGLET_GC_THRESHOLD=1 FROGLET_MEMORY_QUOTA=16777216; do
        env "$limit" FROGLET_POOL_CAPACITY=1 FROGLET_LEAK_REPORT=1 "$work/program" > "$work/got" 2> "$work/err"
        diff -u "$work/expected" "$work/got"
        if test -s "$work/err"; then cat "$work/err" >&2; exit 1; fi
    done
    if FROGLET_MEMORY_QUOTA=1024 "$work/program" > "$work/limited" 2>&1; then exit 1; fi
    grep -q FLET9030 "$work/limited"
    if [ "$chunks" = 1 ]; then
        # A pin still owns the target across the call and its failure edge.
        awk '
            /^define / { keeps = drops = failures = 0; header = $0 }
            /call void @fl_keep/ { keeps++ }
            /call void @fl_drop/ { drops++ }
            /call void @fletllvm_drop/ { failures++ }
            /^}/ && header ~ /@flcall_flet_f_(adjust|walk|root)\(/ {
                if (keeps || drops || failures) { print "unexpected counts:", header; exit 1 }
                borrowed++
            }
            /^}/ && header ~ /@flcall_flet_f_pinned\(/ {
                if (keeps != 1 || drops != 1 || failures != 2) { print "lost pin or cleanup:", header; exit 1 }
                pinned++
            }
            /^}/ && header ~ /@flcall_flet_f_(take|erase|replace|indirect|captured|caught|cycle)\(/ {
                if (!keeps) { print "missing counts:", header; exit 1 }
                kept++
            }
            END { if (borrowed != 3 || pinned != 1 || kept != 7) exit 1 }
        ' "$work"/.frog/cache/selfhost-rt/work_fields-*/*.ll
    fi
done
echo "ok   scalar field borrows, shared owners, pins, returns, errors, cycles and workers"
