#!/usr/bin/env bash
# LocalRows.sh <native frog> <scratch folder>
set -euo pipefail
frog=$1
work=$(mktemp -d "$2/rows.XXXXXX")
export HOME="$work" USERPROFILE="$work" FROG_CHECK_NATIVE_MODULE=1
cat > "$work/columns.flet" <<'FLET'
class Sample {
    var low: Int;
    var high: Int;
    var bias: Int;
    init(low: Int, high: Int, bias: Int) { this.low = low; this.high = high; this.bias = bias; }
}
fun snapshot(n: Int): Int {
    Int offset = n;
    var result = 0;
    List<Sample> values = [];
    for (i in 0..7) { values.add(Sample(offset, i, 2)); }
    for (s in values) {
        offset += 1;
        result += s.bias + s.low + s.high;
    }
    return result;
}
fun checked(): Int {
    var sum = 0;
    try {
        List<Sample> samples = [];
        for (i in 0..9) { samples.add(Sample(i, 3, 12)); }
        for (s in samples) { sum += s.bias / (s.high - s.low); }
    } catch (e: Error) { print(e.code); }
    return sum;
}
print(snapshot(11));
print(checked());
FLET
"$frog" build --native --no-cache --chunks 1 "$work/columns.flet" -o "$work/columns"
"$work/columns" > "$work/got"
diff -u - "$work/got" <<'EXPECTED'
112
FLET2002
22
EXPECTED
ir=("$work"/.frog/cache/selfhost-rt/work_columns-*/*.ll)
grep -q 'define ' "${ir[@]}"
FROGLET_MEMORY_QUOTA=16777216 "$work/columns" > "$work/limited"
cmp "$work/got" "$work/limited"
# The fast bodies must read just the input words. Their cold counterparts
# retain all calls, including allocation errors under a quota.
if grep -q '@froglet_oom_catchable' "${ir[@]}"; then
    awk '
        /^define / { limited = /@flcall_\.limited\./ }
        /load i8, ptr @froglet_oom_catchable/ { guards++ }
        /call i64 @fletllvm_new_(object|list)\(/ {
            if (limited) kept++; else unexpected++
        }
        END { if (guards != 2 || kept != 4 || unexpected) exit 1 }
    ' "${ir[@]}"
elif [ "$(uname -s)" = Darwin ]; then
    echo "missing guarded projection of integer fields" >&2
    exit 1
fi

cat > "$work/quota.flet" <<'FLET'
class Row {
    var value: Int;
    init(value: Int) { this.value = value; }
}
fun sum(): Int {
    var result = 0;
    List<Row> rows = [];
    for (i in 0..4096) { rows.add(Row(i)); }
    for (row in rows) { result += row.value; }
    return result;
}
try { print(sum()); } catch (e: Error) { print(e.code); }
FLET
"$frog" build --native --no-cache --chunks 2 "$work/quota.flet" -o "$work/quota"
test "$("$work/quota")" = 8386560
test "$(FROGLET_MEMORY_QUOTA=49152 "$work/quota")" = FLET9030

cat > "$work/kept.flet" <<'FLET'
class Point {
    var x: Int;
    init(x: Int) { this.x = x; }
}
var calls = 0;
class Logged {
    var x: Int;
    init(x: Int) { calls += 1; this.x = x; }
}
fun checkedArgument(n: Int): Int {
    var offset = n;
    var total = 0;
    List<Point> values = [];
    for (i in 0..7) { values.add(Point(offset)); }
    for (p in values) { offset += 1; total += p.x; }
    return total;
}
fun effects(): Int {
    var sum = 0;
    List<Logged> values = [];
    for (i in 0..12) { values.add(Logged(i)); }
    for (v in values) { sum += 10 / (v.x - 1); }
    return sum;
}
fun kept(): List<Point> {
    List<Point> saved = [];
    List<Point> values = [];
    for (i in 0..8) { values.add(Point(i)); }
    for (p in values) { saved.add(p); saved.add(p); }
    return saved;
}
fun captures(): Int {
    List<fun(): Int> reads = [];
    List<Point> values = [];
    for (i in 0..6) { values.add(Point(i)); }
    for (p in values) { reads.add(fun(): Int => p.x); }
    return reads[1]() * 10 + reads[4]();
}
try { print(effects()); } catch (e: Error) { print(e.code); }
print(calls);
print(checkedArgument(11));
List<Point> points = kept();
points[0].x = 99;
print(points[1].x);
print(points[2].x);
print(captures());
FLET
"$frog" build --native --no-cache --chunks 1 "$work/kept.flet" -o "$work/kept"
"$work/kept" > "$work/got"
diff -u - "$work/got" <<'EXPECTED'
FLET2002
12
77
99
1
14
EXPECTED
grep -q 'call void @fletllvm_check_given(' "$work"/.frog/cache/selfhost-rt/work_kept-*/*.ll
echo "ok   local rows, snapshots, checked reads, effects, identity and captures"
