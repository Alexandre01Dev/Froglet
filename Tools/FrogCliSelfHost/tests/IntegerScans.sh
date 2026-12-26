#!/usr/bin/env bash
# IntegerScans.sh <native frog> <scratch folder> | --source
set -euo pipefail

program() {
cat <<'FLET'
fun below(xs: List<Int>, x: Int, start: Int): Int {
    Int i = start;
    while (xs[i] < x) { i += 1; }
    return i;
}
fun through(xs: List<Int>, x: Int, start: Int): Int {
    var i = start;
    while (x >= xs[i]) { i += 1; }
    return i;
}
fun above(xs: List<Int>, x: Int, start: Int): Int {
    Int i = start;
    while (xs[i] > x) { i += 1; }
    return i;
}
fun downTo(xs: List<Int>, x: Int, start: Int): Int {
    Int i = start;
    while (x <= xs[i]) { i = i + 1; }
    return i;
}
fun same(xs: List<Int>, x: Int, start: Int): Int {
    Int i = start;
    while (xs[i] == x) { i += 1; }
    return i;
}
fun different(xs: List<Int>, x: Int, start: Int): Int {
    Int i = start;
    while (x != xs[i]) { i += 1; }
    return i;
}
fun literal(xs: List<Int>): Int {
    Int i = 0;
    while (xs[i] < 7) { i += 1; }
    return i;
}
fun exercise(xs: List<Int>, start: Int, x: Int) {
    try { print(below(xs, x, start)); } catch (e: Error) { print(e.code); }
    try { print(through(xs, x, start)); } catch (e: Error) { print(e.code); }
    try { print(above(xs, x, start)); } catch (e: Error) { print(e.code); }
    try { print(downTo(xs, x, start)); } catch (e: Error) { print(e.code); }
    try { print(same(xs, x, start)); } catch (e: Error) { print(e.code); }
    try { print(different(xs, x, start)); } catch (e: Error) { print(e.code); }
}
fun otherLoops(xs: List<Int>, x: Int) {
    Int self = 0;
    while (self < xs[self]) { self += 1; }
    Int captured = 0;
    var observe = fun(): Int => captured;
    captured = 0;
    while (x > xs[captured]) { captured += 1; }
    Int step = 0;
    while (x > xs[step]) { step += 2; }
    Int effect = 0;
    Int calls = 0;
    while (x > xs[effect]) { effect += 1; calls += 1; }
    print(self, observe(), step, effect, calls);
    Int held = 0;
    try {
        held = 0;
        while (xs[held] != 99) { held += 1; }
    } catch (e: Error) { print(e.code, held); }
}
fun watched() {
    List<Int> values = [5, 1, 2, 4, 9, 0];
    List<Int> alias = values;
    otherLoops(alias, 7);
    for (item in values) { print(item, literal(alias)); }
    alias[1] = 8;
    print(literal(values));
}
Int high = 9223372036854775807;
Int low = -high - 1;
List<Int> input = [2, 2, 2, 2, 2, -3, high, low, 4, 0, 3];
List<Int> xs = [];
for (n in 0..12) {
    if (n > 0) { xs.add(input[n - 1]); }
    for (start in [-n - 1, -n, -1, 0, 1, 2, n, low, high]) {
        for (x in [low, -3, 0, 2, 3, high]) { exercise(xs, start, x); }
    }
}
watched();
FLET
}

if [[ $1 == --source ]]; then program; exit 0; fi
frog=$1
d=$(mktemp -d "$2/scans.XXXXXX")
export HOME="$d" USERPROFILE="$d" TMPDIR="$d" NO_COLOR=1 FROG_JOBS="${FROG_JOBS:-4}"
program > "$d/scans.flet"
python3 -I - > "$d/want" <<'PY'
import operator as op
low, high = -(1 << 63), (1 << 63) - 1
data = [2, 2, 2, 2, 2, -3, high, low, 4, 0, 3]
for n in range(len(data) + 1):
    xs = data[:n]
    for start in [-n-1, -n, -1, 0, 1, 2, n, low, high]:
        for x in [low, -3, 0, 2, 3, high]:
            for more in (op.lt, op.le, op.gt, op.ge, op.eq, op.ne):
                i = start
                try:
                    while more(xs[i], x):
                        i += 1
                    print(i)
                except IndexError:
                    print("FLET2501")
print("1 4 4 4 4", "FLET2501 6", sep="\n")
for item in [5, 1, 2, 4, 9, 0]:
    print(item, 4)
print(1)
PY

build() {
    FROG_CHECK_NATIVE_MODULE=1 FROG_CHECK_KINDS=$3 "$frog" build --native --release --no-cache --keep-ir \
        --chunks "$2" "$d/$1.flet" -o "$d/probe"
}
scalar() {
    awk '/^scan_prefix_/ { exit 1 }' "$@"
}
rt="$d/.frog/cache/selfhost-rt"
for chunks in 1 128; do
    build scans "$chunks" 0
    "$d/probe" > "$d/out"
    diff -u "$d/want" "$d/out"
    FROGLET_MEMORY_QUOTA=16777216 "$d/probe" > "$d/quota"
    cmp "$d/want" "$d/quota"
    if [[ $chunks == 1 ]]; then
        scalar "$rt"/work_scans-*/unit_*.ll
    elif [[ $(uname -s) == Darwin || $(uname -s) == Linux ]]; then
        test "$(grep -hc '^scan_prefix_' "$rt"/work_scans-*/module.ll)" = 7
    fi
done
build scans 128 1
"$d/probe" > "$d/checked"
cmp "$d/want" "$d/checked"
scalar "$rt"/work_scans-*/module.ll

cat > "$d/worker.flet" <<'FLET'
fun find(x: Int): Int {
    List<Int> xs = [4, 2, 6, 8, 1];
    Int i = 0;
    while (xs[i] < x) { i += 1; }
    return i;
}
print(find(5), Worker.spawn(find, 7).joinBlocking());
FLET
build worker 128 0
test "$("$d/probe")" = '2 3'
scalar "$rt"/work_worker-*/module.ll

# After four successful comparisons the next read must fail at the original
# subscript. A native executable only carries source positions under frog run.
cat > "$d/miss.flet" <<'FLET'
fun seek(xs: List<Int>, x: Int): Int {
    Int i = 0;
    while (xs[i] < x) { i += 1; }
    return i;
}
print(seek([3, 0, 5, 1], 6));
FLET
rc=0
"$frog" run --no-cache --chunks 128 "$d/miss.flet" > "$d/error" 2>&1 || rc=$?
test "$rc" = 2
grep -q 'FLET2501' "$d/error"
grep -q 'miss.flet:3:' "$d/error"
echo 'ok   integer scans: predicates, aliases, first mismatch, bounds, effects, quotas, checked builds and workers'
