#!/usr/bin/env bash
# ListAppendRows.sh <native frog> <scratch folder>
# --source prints the probe. --exe FILE IR checks an existing build.
set -euo pipefail

program() {
cat <<'FLET'
record Pair { key: Int, weight: Float }
record Label { text: String }
fun appendInts(dst: List<Int>, src: List<Int>) {
    for (x in src) { dst.add(x); }
}
fun appendFloats(dst: List<Float>, src: List<Float>) {
    for (x in src) { dst.add(x); }
}
fun appendBools(dst: List<Bool>, src: List<Bool>) {
    for (x in src) { dst.add(x); }
}
fun appendPairs(dst: List<Pair>, src: List<Pair>) {
    for (x in src) { dst.add(x); }
}
fun appendLabels(dst: List<Label>, src: List<Label>) {
    for (x in src) { dst.add(x); }
}
fun adjusted(dst: List<Int>, src: List<Int>) {
    for (x in src) { dst.add(x + 1); }
}
fun run() {
    List<Int> src = [5, 6, 7];
    List<Int> dst = [];
    dst.resize(20, 0);
    dst.clear();
    List<Int> alias = dst;
    appendInts(dst, []);
    appendInts(dst, [4]);
    appendInts(alias, src);
    print(dst.length, dst[0], dst[1], dst[2], dst[-1]);
    try { appendInts(alias, dst); }
    catch (e: Error) { print(e.code, dst.length, dst[-1]); }
    try { for (x in dst) { appendInts(alias, src); } }
    catch (e: Error) { print(e.code, dst.length, dst[-1]); }
    try { adjusted(dst, [1, 9223372036854775807]); }
    catch (e: Error) { print(e.code, dst.length, dst[-1]); }
    List<Float> weights = [0.0, 0.0, 0.0];
    weights.clear();
    appendFloats(weights, [1.25, 2.5, 3.75]);
    List<Bool> flags = [false, false, false, false];
    flags.clear();
    appendBools(flags, [true, false, true]);
    print(weights[0], weights[-1], flags[0], flags[1], flags[2]);
    List<Pair> pairs = [];
    for (i in 0..10) { pairs.add(Pair(key: i, weight: 0.0)); }
    pairs.clear();
    List<Pair> batch = [Pair(key: 19, weight: 1.5), Pair(key: 23, weight: 3.5)];
    for (i in 0..3) { appendPairs(pairs, batch); }
    batch.clear();
    print(pairs.length, pairs[4].key, pairs[5].weight);
    List<Label> names = [];
    List<Label> labels = [Label(text: "first"), Label(text: "last")];
    appendLabels(names, labels);
    labels.clear();
    print(names[0].text, names[1].text);
    // The source fits the test quota, but the next destination growth does not.
    List<Int> many = [];
    many.resize(32768, 11);
    try { appendInts(dst, many); print(dst.length, dst[0], dst[-1]); }
    catch (e: Error) { print(e.code, dst.length, dst[0], dst[-1]); }
}
run();
FLET
}

if [ "$1" = --source ]; then program; exit 0; fi
if [ "$1" = --exe ]; then
    work=$(mktemp -d "${TMPDIR:-/tmp}/append-rows.XXXXXX")
    exe=$2
    ir=$3
else
    work=$(mktemp -d "$2/append-rows.XXXXXX")
    export HOME="$work" USERPROFILE="$work" FROG_CHECK_NATIVE_MODULE=1 FROG_FLETOBJ=0
    program > "$work/append.flet"
    exe="$work/append"
    FROG_CHECK_KINDS=0 "$1" build --native --no-cache --keep-ir --release --chunks 128 "$work/append.flet" -o "$exe"
    files=("$work"/.frog/cache/selfhost-rt/work_append-*/module.ll)
    ir=${files[0]}
fi
cat > "$work/expected" <<'EXPECTED'
4 4 5 6 7
FLET2504 5 4
FLET2504 8 7
FLET2003 9 2
1.25 3.75 true false true
6 19 3.5
first last
32777 4 11
EXPECTED
FROGLET_GC_THRESHOLD=1 FROGLET_POOL_CAPACITY=1 FROGLET_LEAK_REPORT=1 "$exe" > "$work/got" 2> "$work/err"
diff -u "$work/expected" "$work/got"
if test -s "$work/err"; then cat "$work/err" >&2; exit 1; fi
test "$(grep -c '^append_rows_' "$ir")" = 4
test "$(grep -c 'call void @llvm.memcpy.p0.p0.i64' "$ir")" = 4
FROGLET_MEMORY_QUOTA=491520 "$exe" > "$work/limited"
head -n 7 "$work/expected" > "$work/prefix"
head -n 7 "$work/limited" | diff -u "$work/prefix" -
awk 'END { if (NR != 8 || $1 != "FLET9030" || $2 <= 9 || $2 >= 32777 || $3 != 4 || $4 != 11) exit 1 }' "$work/limited"
echo 'ok   packed list appends, watched aliases, record ownership, overflow and partial growth'
