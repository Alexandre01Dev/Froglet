#!/usr/bin/env bash
# ListTransfers.sh <native frog> <scratch folder>
# --source prints the probe. --exe FILE IR tests an existing build.
set -euo pipefail

program() {
cat <<'FLET'
fun transfer(dst: List<Int>, src: List<Int>, start: Int, stop: Int) {
    for (i in start..stop) { dst[i] = src[i]; }
}
fun mirror(xs: List<Int>, left: Int, right: Int): Int {
    Int lo = left;
    Int hi = right;
    while (lo < hi) {
        Int saved = xs[lo];
        xs[lo] = xs[hi];
        xs[hi] = saved;
        lo += 1;
        hi -= 1;
    }
    return 100 * lo + hi;
}
fun digits(xs: List<Int>): Int {
    Int value = 0;
    for (i in 0..xs.length) { value = value * 10 + xs[i]; }
    return value;
}
fun copies(size: Int, start: Int, stop: Int, same: Bool) {
    List<Int> src = [1, 2, 3, 4, 5, 6, 7, 8, 9];
    List<Int> dst = [];
    for (k in 0..size) { dst.add(if (same) k + 1 else 0); }
    List<Int> alias = dst;
    try {
        if (same) { transfer(dst, dst, start, stop); }
        else { transfer(dst, src, start, stop); }
        print("ok");
    } catch (e: Error) { print(e.code); }
    print(digits(alias));
    print(digits(src));
}
fun reversals(left: Int, right: Int) {
    List<Int> xs = [1, 2, 3, 4, 5, 6, 7, 8, 9];
    List<Int> alias = xs;
    try { print(mirror(xs, left, right)); }
    catch (e: Error) { print(e.code); }
    print(digits(alias));
}
fun watched() {
    List<Int> xs = [1, 2, 3, 4];
    List<Int> ys = [5, 6, 7, 8];
    List<Int> alias = xs;
    for (x in xs) {
        for (i in 0..4) { alias[i] = ys[i]; }
    }
}
fun selfTransfer(dst: List<Int>, src: List<Int>, stop: Int) {
    for (i in 0..stop) { dst[i] = src[i]; }
}
fun watchedSelf() {
    List<Int> values = [5, 4, 3, 2, 1];
    List<Int> alias = values;
    for (x in values) {
        selfTransfer(alias, values, 5);
    }
}
fun watchedReverse() {
    List<Int> values = [1, 2, 3, 4];
    List<Int> alias = values;
    for (x in values) {
        Int lo = 0;
        Int hi = 3;
        while (lo < hi) {
            Int saved = alias[lo];
            alias[lo] = alias[hi];
            alias[hi] = saved;
            lo += 1;
            hi -= 1;
        }
    }
}
fun overflow(xs: List<Int>, ys: List<Int>) {
    for (i in 1..4 step 9223372036854775807) { xs[i] = ys[i]; }
}
fun otherLoops() {
    List<Int> xs = [1, 2, 3, 4];
    List<Int> ys = [5, 6, 7, 8];
    for (i in 0..4 step 2) { xs[i] = ys[i]; }
    print(digits(xs));
    try { overflow(xs, ys); } catch (e: Error) { print(e.code); print(digits(xs)); }
    for (i in 0..3) { xs[i + 1] = xs[i]; }
    print(digits(xs));
    Int lo = 0;
    Int hi = 3;
    while (lo < hi) {
        Int saved = ys[lo];
        ys[lo] = ys[hi];
        xs[hi] = saved;
        lo += 1;
        hi -= 1;
    }
    print(digits(xs));
    print(digits(ys));
    try { for (i in 0..5) { xs[i] = ys[i]; } }
    catch (e: Error) { print(e.code); print(digits(xs)); }
}
for (size in [0, 3, 9, 10]) {
    for (start in [-4, -1, 0, 1, 3]) {
        for (stop in [-2, 0, 1, 4, 9, 10, 9223372036854775807]) {
            copies(size, start, stop, false);
        }
    }
}
copies(9, 0, 9, true);
copies(3, 0, 4, true);
copies(3, -4, -1, true);
copies(0, 0, 1, true);
copies(0, 0, 0, true);
copies(4, 1, 3, true);
for (stop in 1..10) { copies(9, 1, stop, false); }
for (a in -10..11) {
    for (b in -10..11) { reversals(a, b); }
}
try { watched(); } catch (e: Error) { print(e.code); }
try { watchedSelf(); } catch (e: Error) { print(e.code); }
try { watchedReverse(); } catch (e: Error) { print(e.code); }
otherLoops();
FLET
}

if [ "$1" = --source ]; then program; exit 0; fi
if [ "$1" = --exe ]; then
    exe=$2
    ir=$3
    work=$(mktemp -d "${TMPDIR:-/tmp}/transfers.XXXXXX")
else
    work=$(mktemp -d "$2/transfers.XXXXXX")
    export HOME="$work" USERPROFILE="$work" FROG_JOBS="${FROG_JOBS:-4}"
    export FROG_REPO_ROOT="${FROG_REPO_ROOT:-$(cd "$(dirname "$0")/../../.." && pwd)}"
    program > "$work/transfers.flet"
    exe="$work/transfers"
    "$1" build --native --no-cache --release --chunks 128 "$work/transfers.flet" -o "$exe"
    files=("$work"/.frog/cache/selfhost-rt/work_transfers-*/module.ll)
    ir=${files[0]}
fi

python3 -I - > "$work/expected" <<'PY'
def digits(xs):
    print(int("0" + "".join(map(str, xs))))

for size in [0, 3, 9, 10]:
    for start in [-4, -1, 0, 1, 3]:
        for stop in [-2, 0, 1, 4, 9, 10, 2**63 - 1]:
            src, dst = list(range(1, 10)), [0] * size
            try:
                for i in range(start, stop):
                    dst[i] = src[i]
                print("ok")
            except IndexError:
                print("FLET2501")
            digits(dst)
            digits(src)
print("ok", 123456789, 123456789, sep="\n")
for status, dst in [("FLET2501", 123), ("FLET2501", 123), ("FLET2501", 0), ("ok", 0), ("ok", 1234)]:
    print(status, dst, 123456789, sep="\n")
for stop in range(1, 10):
    print("ok")
    digits([0] + list(range(2, stop + 1)) + [0] * (9 - stop))
    print(123456789)
for a in range(-10, 11):
    for b in range(-10, 11):
        xs, lo, hi = list(range(1, 10)), a, b
        try:
            while lo < hi:
                saved = xs[lo]
                xs[lo] = xs[hi]
                xs[hi] = saved
                lo += 1
                hi -= 1
            print(100 * lo + hi)
        except IndexError:
            print("FLET2501")
        digits(xs)
print("FLET2504", "FLET2504", "FLET2504", 5274, "FLET2003", 5674, 5555, 5565, 8778, "FLET2501", 8778, sep="\n")
PY
"$exe" > "$work/result"
diff -u "$work/expected" "$work/result"
FROGLET_MEMORY_QUOTA=16777216 "$exe" > "$work/quota"
cmp "$work/result" "$work/quota"
case "$(uname -s)" in
    Darwin|Linux)
        test "$(grep -c '^copy_ints_' "$ir")" = 1
        test "$(grep -c '^copy_one_' "$ir")" = 1
        test "$(grep -c '^copy_distinct_' "$ir")" = 1
        test "$(grep -c '^reverse_ints_' "$ir")" = 1
        ;;
esac
echo 'ok   packed Int copy and reversal, aliasing, negative indices, partial writes and iteration errors'
