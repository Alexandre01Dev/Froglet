#!/usr/bin/env bash
# BoundedIndices.sh <native frog> <scratch folder>
set -euo pipefail
frog=$1
d=$(mktemp -d "$2/indices.XXXXXX")
export HOME="$d" USERPROFILE="$d" NO_COLOR=1 FROG_FLETOBJ=0

cat > "$d/indices.flet" <<'FLET'
fun update(src: List<Int>, dst: List<Int>, start: Int, stop: Int, step: Int, width: Int): Int {
    Int i = start;
    Int last = 0;
    while (i < stop) {
        last = src[i] % width;
        dst[last] += 2;
        i += step;
    }
    return i * 10 + last;
}
fun gather(src: List<Int>, table: List<Int>, n: Int): Int {
    Int i = 0;
    Int sum = 0;
    while (i < n) {
        sum += table[src[i] % 4];
        i += 1;
    }
    return sum;
}
fun shifted(src: List<Int>, dst: List<Int>, n: Int) {
    Int i = 0;
    while (i < n) {
        Int key = src[i] % 2;
        key += 1;
        dst[key] += 1;
        i += 1;
    }
}
fun shorten(src: List<Int>, dst: List<Int>, n: Int) {
    Int i = 0;
    while (i < n) {
        Int key = src[i] % 2;
        dst[key] += 1;
        src.clear();
        i += 1;
    }
}
fun signed(src: List<Int>, table: List<Int>, n: Int): Int {
    Int i = 0;
    Int total = 0;
    while (i < n) {
        total += table[src[i] % 4];
        i += 1;
    }
    return total;
}
fun run() {
    List<Int> src = [4, 7, 0, 5];
    List<Int> dst = [0, 0, 0, 0];
    print(update(src, dst, 1, 4, 2, 4), dst[1], dst[3]);
    print(gather(src, dst, 4));
    print(update(src, dst, -1, 1, 1, 2), dst[0], dst[1]);
    print(update(src, dst, 4, 4, 1, 4));
    List<Int> same = [1, 0, 0, 2];
    print(update(same, same, 0, 4, 1, 4), same[0], same[1], same[2], same[3]);
    try { for (v in dst) { update(src, dst, 0, 1, 1, 4); } }
    catch (e: Error) { print(e.code, dst[0]); }
    List<Int> short = [0];
    // The full range does not fit, but the first actual subscript does.
    print(update(src, short, 0, 1, 1, 4), short[0]);
    try { update(src, short, 0, 4, 1, 4); } catch (e: Error) { print(e.code, short[0]); }
    List<Int> backwards = [0, 0, 0, 0];
    try { update(src, backwards, 0, 1, -1, 4); } catch (e: Error) { print(e.code, backwards[0]); }
    try { update(src, dst, 3, 5, 1, 4); } catch (e: Error) { print(e.code, dst[1]); }
    try { update(src, dst, 1, 4, 9223372036854775807, 4); } catch (e: Error) { print(e.code, dst[3]); }
    List<Int> full = [0, 9223372036854775807];
    try { update(src, full, 0, 4, 1, 2); } catch (e: Error) { print(e.code, full[0]); }
    List<Int> pair = [0, 0];
    try { shifted(src, pair, 2); } catch (e: Error) { print(e.code, pair[1]); }
    print(signed([-1, -3], [3, 6, 9, 12], 2));
    try { shorten(src, dst, 2); } catch (e: Error) { print(e.code, dst[0], src.length); }
}
run();
FLET
cat > "$d/want" <<'EXPECTED'
51 2 2
4
10 2 4
40
42 1 2 6 2
FLET2504 4
10 2
FLET2501 4
FLET2501 6
FLET2501 6
FLET2003 4
FLET2003 2
FLET2501 1
18
FLET2501 5 0
EXPECTED

for checked in 1 0; do
    FROG_CHECK_KINDS=$checked "$frog" build --native --release --keep-ir --chunks 128 "$d/indices.flet" -o "$d/prog"
    "$d/prog" > "$d/got"
    diff -u "$d/want" "$d/got"
    ir=("$d"/.frog/cache/selfhost-rt/work_indices-*/module.ll)
    test -s "${ir[0]}"
    if [ "$checked" = 1 ]; then
        if grep -q '^bounded_indices_' "${ir[@]}"; then exit 1; fi
    else
        test "$(grep -c '^bounded_indices_' "${ir[@]}")" = 2
        # Both copies keep overflow handling; only the fallback needs index failures.
        grep -q 'call void @fletllvm_fail_index(' "${ir[@]}"
        awk '/^bounded_indices_/ { fast=1 } /^bounded_done_/ { fast=0 }
             fast && /icmp ult i64/ { tests++ }
             fast && /@llvm.sadd.with.overflow/ { adds++ }
             END { exit !(tests == 2 && adds == 2) }' "${ir[@]}"
    fi
done
echo 'ok   bounded indirect accesses, alias order, effects, negative indices and fallback failures'
