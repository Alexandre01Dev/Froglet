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
        # A replacement transfers only its own previous count. The keep
        # and drop for a marked value must use the same guarded tag.
        awk '
            /^define / {
                header = $0
                makes = keeps = guarded = paired = cold = drops = parent = borrowed = 0
                test = tag = ""
            }
            /call i64 @fletllvm_new_record/ { makes++; parent = 1 }
            /call void @fl_keep/ { keeps++ }
            parent && /call void @fl_keep\(/ { borrowed++ }
            /icmp eq i64 %[^,]+, 4$/ { test = $1 ","; old = $6; sub(/,$/, "", old) }
            /select i1 / && $5 == test && $7 == "0," && $9 == old { tag = $1 ")" }
            /call void @fl_keep_some/ && $NF == tag { guarded++; bits = $4 }
            /call void @fl_drop_some/ && guarded && $4 == bits && $NF == tag { paired++ }
            /^(fail|at)_[0-9]+:/ { cold = 1 }
            !cold && /call void @fl_drop_some/ { drops++; parent = 0 }
            /^}/ && header ~ /@flcall_flet_f_(parent|extend)\(/ && makes == 1 && guarded == 1 && keeps == 1 { cast++ }
            /^}/ && header ~ /@flcall_flet_f_(replace|mayFail|twice)\(/ {
                if (makes != 2 || guarded != 1 || paired != 1 || drops != 1) exit 1
                if (keeps != (header ~ /_twice\(/ ? 2 : 1)) exit 1
                loops++
            }
            /^}/ && header ~ /@flcall_flet_f_grow\(/ && makes == 2 && !keeps && !drops { plain++ }
            /^}/ && header ~ /@flcall_flet_f_exercise\(/ && makes == 1 && !guarded && borrowed == 1 { distinct++ }
            END { if (cast != 2 || loops != 3 || !plain || !distinct) exit 1 }
        ' "$work"/.frog/cache/selfhost-rt/work_lifetimes-*/*.ll
    fi
done
echo "ok   record replacements, dynamic tags and surviving aliases"
