#!/usr/bin/env bash
# RecordLifetimes.sh <native frog> <scratch folder>
set -euo pipefail
frog=$1
work=$(mktemp -d "$2/record-lifetimes.XXXXXX")
export HOME="$work" USERPROFILE="$work" FROG_CHECK_KINDS=0
cat > "$work/lifetimes.flet" <<'FLET'
include std.memory as memory;
record Link { next: Link? }
record Other { n: Int }
record Fork { left: Fork?, right: Fork? }
class Box {
    var item: Any;
    init(v: Any) { this.item = v; }
}
fun unpack(b: Box): Link { return b.item as Link; }
fun parent(b: Box): Link {
    // The slot holds two different record types. Its tag may be marked.
    Link child = unpack(b);
    return Link(next: child);
}
fun extend(b: Box, n: Int): Link {
    // This self call can return a marked value from the base case.
    if (n <= 0) { return unpack(b); }
    Link child = extend(b, n - 1);
    return Link(next: child);
}
fun length(s: Link?): Int {
    if (s == null) { return 0; }
    return 1 + length(s.next);
}
fun copies(t: Fork?): Int {
    if (t == null) { return 0; }
    return 1 + copies(t.left) + copies(t.right);
}
fun grow(n: Int): Link {
    if (n <= 0) { return Link(next: null); }
    Link child = grow(n - 1);
    return Link(next: child);
}
fun replace(n: Int): Link {
    Link h = Link(next: null);
    for (i in 0..n) { h = Link(next: h); }
    return h;
}
fun twice(n: Int): Fork {
    Fork f = Fork(left: null, right: null);
    for (i in 0..n) { f = Fork(right: f, left: f); }
    return f;
}
fun mayFail(n: Int): Link {
    Link h = Link(next: null);
    try {
        for (i in 0..n) { h = Link(next: h); }
    } catch (e: Error) {
        // The old head still owns the entire prefix if allocation failed.
        print(e.code, length(h));
    }
    return h;
}
fun retained(h: Link, n: Int): Int {
    Link cursor = h;
    Link saved = h;
    for (i in 0..n) {
        if (i == 2) { saved = cursor; }
        cursor = Link(next: cursor);
    }
    return 100 * length(h) + 10 * length(saved) + length(cursor);
}
fun exercise(n: Int): Int {
    Box b = Box(grow(1));
    Box other = Box(Other(n: n));
    Link top = parent(b);
    Link extra = extend(b, 2);
    b.item = grow(2);
    Link saved = unpack(b);
    // A replacement may borrow another local but must not consume it.
    Link cursor = grow(0);
    cursor = Link(next: saved);
    b.item = other.item;
    return length(top) + length(extra) + length(cursor) + length(saved) + (other.item as Other).n;
}
fun batch() {
    for (i in 0..16) { exercise(i); retained(replace(1), i); twice(3); }
    memory.collect();
}
fun main(): Int {
    print(length(mayFail(12)));
    print(length(null), length(replace(0)), length(replace(7)), copies(twice(4)));
    print(retained(grow(0), 5), exercise(9));
    // Warm every size class before comparing the two batches.
    batch();
    Int before = memory.bytes();
    batch();
    print(memory.bytes() == before);
    return 0;
}
FLET
cat > "$work/expected" <<'EXPECTED'
13
0 1 8 31
136 23
true
EXPECTED
for chunks in 1 4; do
    FROG_CHECK_NATIVE_MODULE=1 "$frog" build --native --release --no-cache --keep-ir --entry main --chunks "$chunks" "$work/lifetimes.flet" -o "$work/program"
    FROGLET_GC_THRESHOLD=1 FROGLET_POOL_CAPACITY=1 FROGLET_LEAK_REPORT=1 "$work/program" > "$work/got" 2> "$work/err"
    diff -u "$work/expected" "$work/got"
    if test -s "$work/err"; then cat "$work/err" >&2; exit 1; fi
    if [ "$chunks" = 1 ]; then
        # Find an injected failure inside the loop without assuming how
        # many allocations the loader needs. Check the surviving prefix.
        caught=0
        for ((at=1; at<=80; at++)); do
            if FROGLET_POOL_CAPACITY=1 FROGLET_LEAK_REPORT=1 FROGLET_FAIL_ALLOC_AT=$at \
                    "$work/program" > "$work/got" 2> "$work/err"; then
                if grep -q '^FLET9030 ' "$work/got"; then
                    test ! -s "$work/err"
                    awk 'NR == 1 { n = $2 } NR == 2 { if ($1 != n || n < 1 || n > 12) exit 1 }
                         END { if (NR != 5 || $1 != "true") exit 1 }' "$work/got"
                    caught=$((caught+1))
                    if [ "$caught" = 3 ]; then break; fi
                fi
            fi
        done
        test "$caught" = 3
        # A plain recursive constructor has no keep. A dynamic source
        # keeps its original tag on the marked path, even after a cast.
        awk '
            /^define / { makes = keeps = guarded = marks = 0 }
            /call i64 @fletllvm_new_record/ { makes++ }
            /call void @fl_keep/ { keeps++ }
            /icmp eq i64 %[^,]+, 4$/ { marks++ }
            marks && /call void @fl_keep_some/ { guarded++ }
            /^}/ && makes == 1 && guarded && keeps == 1 { cast++ }
            /^}/ && makes == 2 && !guarded && keeps == 1 { loop++ }
            /^}/ && makes == 2 && !guarded && keeps == 2 { shared++ }
            /^}/ && makes == 2 && !keeps { plain++ }
            END { if (cast != 2 || !loop || !shared || !plain) exit 1 }
        ' "$work"/.frog/cache/selfhost-rt/work_lifetimes-*/*.ll
    fi
done
echo "ok   record replacements, dynamic tags and surviving aliases"
