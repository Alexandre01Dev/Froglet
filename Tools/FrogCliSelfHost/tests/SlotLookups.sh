#!/usr/bin/env bash
# SlotLookups.sh <native frog> <scratch folder>
set -euo pipefail
frog=$1
d=$(mktemp -d "$2/slot-lookups.XXXXXX")
export HOME="$d" USERPROFILE="$d" NO_COLOR=1 FROG_FLETOBJ=0 FROG_CHECK_NATIVE_MODULE=1
unset FROGLET_MEMORY_QUOTA FROGLET_FAIL_ALLOC_AT FROGLET_FAIL_ALLOC_ONE_IN
cat > "$d/slots.flet" <<'FLET'
fun records(n: Int) {
    List<Int> ids = [];
    SlotMap<Int> pool = SlotMap<Int>();
    Int j = 0;
    Int total = 0;
    try {
        while (j < n) {
            Int id = pool.insert(j + 1);
            ids.add(id);
            Int current = ids[(j * 5) % ids.length];
            if (pool.contains(current)) { total += pool[current]; }
            if (j % 4 == 2) { pool.remove(ids[j - 1]); }
            j += 1;
        }
        print(total, ids.length, pool.length);
    } catch (e: Error) {
        print(e.code, total, ids.length, pool.length);
    }
}
fun guarded(s: SlotMap<Int>, h: Int, x: Int): Int {
    if (s.contains(h)) { x += s[h]; }
    return x;
}
fun renamed(s: SlotMap<Int>, h: Int, other: Int): Int {
    if (s.contains(h)) { h = other; return s[h]; }
    return 0;
}
fun erase(s: SlotMap<Int>, h: Int): Int {
    print("erase", s.remove(h));
    return 100;
}
fun indirect(s: SlotMap<Int>, alias: SlotMap<Int>, h: Int): Int {
    if (s.contains(h)) { return erase(alias, h) + s[h]; }
    return 0;
}
fun moveLast(s: SlotMap<Int>, alias: SlotMap<Int>, h: Int, first: Int): Int {
    if (s.contains(h)) { alias.remove(first); alias.insert(55); return s[h]; }
    return 0;
}
fun trySlots() {
    SlotMap<Int> s = SlotMap<Int>();
    Int first = s.insert(11);
    Int h = s.insert(23);
    print(guarded(s, h, 5), guarded(s, 0, 5), guarded(s, -1, 5));
    print(renamed(s, h, first), moveLast(s, s, h, first));
    print(guarded(s, first, 9));
    try { print(indirect(s, s, h)); } catch (e: Error) { print(e.code); }
    Int replacement = s.insert(88);
    print(guarded(s, h, 0), guarded(s, replacement, 0));
    try { print(guarded(s, replacement, 9223372036854775807)); }
    catch (e: Error) { print(e.code); }
}
fun checkWords() {
    SlotMap<Float> xs = SlotMap<Float>();
    Int head = xs.insert(2.5);
    Int middle = xs.insert(4.5);
    Int end = xs.insert(7.5);
    SlotMap<Float> alias = xs;
    // A miss must leave the iterator valid. A hit moves the last value.
    for (x in xs) {
        print(x, alias.remove(0), alias.remove(-1), alias.remove(9223372036854775807));
    }
    try { for (x in xs) { print(x, alias.remove(middle)); } }
    catch (e: Error) { print(e.code, xs.length, xs[end], xs.handleAt(1) == end); }
    print(xs.remove(middle), xs.remove(end), xs.remove(head), xs.length);
    Int one = alias.insert(1.5);
    Int two = alias.insert(3.5);
    Int three = alias.insert(6.5);
    print(one, two, three, xs[one], xs[two], xs[three]);
    print(alias.remove(head), xs.contains(one));
    alias.clear();
    print(alias.remove(one), xs.length);
}
fun checkReferences() {
    SlotMap<String> xs = SlotMap<String>();
    Int a = xs.insert("start");
    Int b = xs.insert("end");
    print(xs[a], xs.remove(a), xs[b], xs.remove(a));
}
records(0);
records(9);
records(4096);
trySlots();
checkWords();
checkReferences();
FLET
cat > "$d/want" <<'EXPECTED'
0 0 0
22 9 7
6281229 4096 3072
28 5 5
11 23
9
erase true
FLET2509
0 88
FLET2003
2.5 false false false
4.5 false false false
7.5 false false false
2.5 true
FLET2504 2 7.5 true
false true true 0
8589934592 8589934594 8589934593 1.5 3.5 6.5
false true
false 0
start true end false
EXPECTED
for check in 1 0; do
    FROG_CHECK_KINDS=$check "$frog" build --native --release --keep-ir --chunks 128 "$d/slots.flet" -o "$d/slots-$check"
    ir=("$d"/.frog/cache/selfhost-rt/work_slots-*/module.ll)
    grep -Eq 'call i1 @fletllvm_slots_remove\(i64 .*, i32 0,' "${ir[@]}"
    if [ "$check" = 1 ]; then
        if grep -q '^slot_take_' "${ir[@]}"; then exit 1; fi
    else
        grep -q '^slot_take_' "${ir[@]}"
        if grep -Eq 'call i1 @fletllvm_slots_remove\(i64 .*, i32 [12],' "${ir[@]}"; then exit 1; fi
    fi
    FROGLET_LEAK_REPORT=1 "$d/slots-$check" > "$d/out" 2> "$d/err"
    diff -u "$d/want" "$d/out"
    test ! -s "$d/err"
    FROGLET_MEMORY_QUOTA=65536 "$d/slots-$check" > "$d/quota-$check"
done
grep -q '^FLET9030 ' "$d/quota-1"
cmp "$d/quota-1" "$d/quota-0"
# Skip failures before entering the handler. Compare the partial state too.
caught=0
for ((at=1; at<=96; at++)); do
    if FROGLET_FAIL_ALLOC_AT=$at "$d/slots-1" > "$d/ref" 2> "$d/ref.err" && grep -q '^FLET9030 ' "$d/ref"; then
        FROGLET_FAIL_ALLOC_AT=$at "$d/slots-0" > "$d/out" 2> "$d/err"
        cmp "$d/ref" "$d/out"
        cmp "$d/ref.err" "$d/err"
        caught=$((caught+1))
        if [ "$caught" = 3 ]; then break; fi
    fi
done
test "$caught" = 3
echo 'ok   slot lookups, stale handles, aliasing, side effects, quotas and allocation failures'

# Long test: reach the last generation through the public API. The old
# handle must stay dead after the free list is populated a second time.
if [ "${FROG_LONG_TESTS:-0}" = 1 ]; then
    cat > "$d/retire.flet" <<'FLET'
fun retire() {
    SlotMap<Int> pool = SlotMap<Int>();
    Int handle = pool.insert(0);
    Int first = handle;
    Int i = 1;
    while (i < 2147483647) {
        if (!pool.remove(handle)) { print("early miss", i); return; }
        handle = pool.insert(i);
        i += 1;
    }
    Int second = pool.insert(777);
    print(handle, pool[handle], pool.contains(first));
    print(pool.remove(handle), pool.contains(handle), pool[second], pool.handleAt(0));
    Int third = pool.insert(42);
    print(third, pool.remove(second), pool.insert(3), pool.remove(handle), pool[third]);
}
retire();
FLET
    cat > "$d/retired" <<'EXPECTED'
9223372032559808512 2147483646 false
true false 777 4294967297
4294967298 true 8589934593 false 42
EXPECTED
    FROG_CHECK_KINDS=0 "$frog" build --native --release --no-cache --keep-ir --chunks 128 "$d/retire.flet" -o "$d/retire"
    grep -q '^slot_retire_' "$d"/.frog/cache/selfhost-rt/work_retire-*/module.ll
    "$d/retire" > "$d/out"
    diff -u "$d/retired" "$d/out"
    echo 'ok   retirement at generation 2147483647, moved handle and free list'
fi
