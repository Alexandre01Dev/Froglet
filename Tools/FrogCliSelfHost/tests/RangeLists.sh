#!/usr/bin/env bash
# RangeLists.sh <native frog> <scratch folder> [--reference]
set -euo pipefail
frog=$1
d=$(mktemp -d "$2/range-lists.XXXXXX")
export HOME="$d" USERPROFILE="$d" NO_COLOR=1 FROG_CHECK_KINDS=0 FROG_FLETOBJ=0
cat > "$d/sample.flet" <<'FLET'
fun consecutive(a: Int, b: Int): List<Int> { return range(a, b); }
fun stepped(a: Int, b: Int, s: Int): List<Int> { return range(a, b, s); }
fun mark(n: Int): Int { print(n); return n; }
try {
    List<Int> big = consecutive(0, 65536);
    print(big.length, big[255], big[-1]);
} catch (e: Error) { print(e.code); }
print(consecutive(-2, 2), consecutive(1, 0), consecutive(3, 3));
print(stepped(mark(-3), mark(6), mark(2)));
print(stepped(8, -4, -3), stepped(1, 2, -2), stepped(1, 1, -1));
try { print(stepped(mark(4), mark(4), mark(0))); }
catch (e: Error) { print(e.code, e.message); }
Int high = 9223372036854775807;
Int low = -high - 1;
print(consecutive(high - 2, high), stepped(low + 2, low, -1));
print(stepped(high, 0, low), stepped(low, low + 2, 2));
// The product of count and step overflows, but the native increments fit.
print(stepped(-high, 1, high), stepped(high, -1, -high));
List<Int> xs = stepped(9, -1, -2);
List<Int> alias = xs;
alias[0] = 17;
try { for (x in xs) { print(x); alias.add(42); } }
catch (e: Error) { print(e.code, xs); }
// This range must still hold tagged values.
Any mixed = range(0, 3);
mixed.add("tail");
print(mixed.length, mixed[3]);
FLET
cat > "$d/expected" <<'EXPECTED'
65536 255 65535
[-2, -1, 0, 1] [] []
-3
6
2
[-3, -1, 1, 3, 5]
[8, 5, 2, -1] [] []
4
4
0
FLET2505 A range step cannot be zero.
[9223372036854775805, 9223372036854775806] [-9223372036854775806, -9223372036854775807]
[9223372036854775807] [-9223372036854775808]
[-9223372036854775807, 0] [9223372036854775807, 0]
17
FLET2504 [17, 7, 5, 3, 1, 42]
4 tail
EXPECTED
build() {
    "$frog" build --native --release --no-cache --keep-ir --chunks "$2" "$d/$1.flet" -o "$d/$1"
}
build sample 128
ir=("$d"/.frog/cache/selfhost-rt/work_sample-*/module.ll)
test "$(grep -c 'call void @fletllvm_native_std_range(' "${ir[@]}")" = 3
test "$(grep -c 'call void @fletllvm_list_as(ptr %mod, ptr %tmp, i32 1,' "${ir[@]}")" = 2
if [ "${3:-}" != --reference ]; then
    test "$(grep -c '^range_fill_' "${ir[@]}")" = 2
    test "$(grep -c 'call i64 @fletllvm_new_list(ptr %mod, i32 1,' "${ir[@]}")" = 2
    test "$(grep -c 'load i8, ptr @froglet_oom_catchable' "${ir[@]}")" = 2
    test "$(grep -c 'call ptr @froglet_world_current()' "${ir[@]}")" = 2
    # Never run the native loop with an overflowing increment.
    grep -q 'call { i64, i1 } @llvm.smul.with.overflow.i64' "${ir[@]}"
    grep -q 'call { i64, i1 } @llvm.sadd.with.overflow.i64' "${ir[@]}"
fi
FROGLET_LEAK_REPORT=1 "$d/sample" > "$d/out" 2> "$d/err"
diff -u "$d/expected" "$d/out"
test ! -s "$d/err"
# Enough for the compact list alone. Preserve the original growth failure.
sed '1s/.*/FLET9030/' "$d/expected" > "$d/failed"
FROGLET_MEMORY_QUOTA=786432 "$d/sample" > "$d/quota"
diff -u "$d/failed" "$d/quota"
for mode in checked split memory workers; do
    cp "$d/sample.flet" "$d/$mode.flet"
    case $mode in
        checked) FROG_CHECK_KINDS=1 build checked 128 ;;
        split) build split 1 ;;
        memory)
            { echo 'include std.memory as memory;'; cat "$d/sample.flet"; echo 'memory.collect();'; } > "$d/memory.flet"
            build memory 128 ;;
        workers)
            echo 'cpuCount();' >> "$d/workers.flet"
            build workers 128 ;;
    esac
    if grep -q '^range_fill_' "$d"/.frog/cache/selfhost-rt/work_"$mode"-*/*.ll; then exit 1; fi
    "$d/$mode" > "$d/out"
    diff -u "$d/expected" "$d/out"
done
# Skip failures before the handler is installed. Exercise several allocations
# during the original list's growth, not just its first allocation.
caught=0
for ((at=1; at<=96; at++)); do
    if FROGLET_FAIL_ALLOC_AT=$at "$d/checked" > "$d/ref" 2> "$d/ref-err" && cmp -s "$d/failed" "$d/ref"; then
        FROGLET_FAIL_ALLOC_AT=$at "$d/sample" > "$d/out" 2> "$d/err"
        cmp "$d/ref" "$d/out"
        cmp "$d/ref-err" "$d/err"
        caught=$((caught+1))
        if [ "$caught" = 3 ]; then break; fi
    fi
done
test "$caught" = 3
echo 'ok   packed ranges, bounds, order, iteration, quotas, failure injection and native fallback'
