#!/usr/bin/env bash
# Recurrence.sh <native frog> <scratch folder>
set -euo pipefail
frog=$1
work=$(mktemp -d "$2/recurrence.XXXXXX")
export HOME="$work" USERPROFILE="$work"
cat > "$work/series.flet" <<'FLET'
fun adjacent(n: Int): Int {
    if (n < 2) { return n; }
    return adjacent(n - 1) + adjacent(n - 2);
}
fun spaced(n: Int): Int {
    if (n <= 5) { return 3; }
    return spaced(n - 1) + spaced(n - 3);
}
fun reversed(n: Int): Int {
    if (n < 0) { return n; }
    return reversed(n - 4) - reversed(n - 1);
}
fun squared(n: Int): Int {
    if (n < 1) { return 2; }
    return squared(n - 1) * squared(n - 1);
}
fun wide(n: Int): Int {
    if (n <= 8) { return n; }
    return wide(n - 8) + wide(n - 1);
}
fun ordered(n: Int): Int {
    if (n < 5) { return n; }
    return ordered(n - 1) - ordered(n - 5);
}
fun uneven(n: Int): Int {
    if (n < 1) { return n; }
    return uneven(n - 6) + uneven(n - 1);
}
fun last(n: Int): Int {
    if (n < 9223372036854775807) { return 7; }
    return last(n - 7) + last(n - 1);
}
fun distant(n: Int): Int {
    if (n < 9) { return n; }
    return distant(n - 9) + distant(n - 1);
}
fun floating(n: Int): Float {
    if (n < 2) { return n; }
    return floating(n - 1) + floating(n - 2);
}
fun skip(n: Int): Int {
    if (n < 3) { return n; }
    return skip(n - 2) - skip(n - 3);
}
Int visits = 0;
fun seen(n: Int): Int {
    if (n < 2) { visits += 1; return n; }
    return seen(n - 1) + seen(n - 2);
}
fun other(n: Int): Int {
    if (n < 2) { return n; }
    return other(n - 1) + seen(n - 2);
}
for (i in 0..21) {
    Int n = i - 4;
    print(adjacent(n));
    print(spaced(n));
    print(reversed(n));
    print(wide(n));
    print(ordered(n));
    print(uneven(n));
    print(distant(n));
    print(skip(n));
}
print(last(9223372036854775807));
print(floating(12) == 144.0);
print(squared(5));
try { print(squared(6)); }
catch (e: Error) { print(e.code); }
print(other(6));
print(visits);
FLET
python3 - > "$work/want" <<'PY'
def adjacent(n): return n if n < 2 else adjacent(n-1) + adjacent(n-2)
def spaced(n): return 3 if n <= 5 else spaced(n-1) + spaced(n-3)
def reversed_lag(n): return n if n < 0 else reversed_lag(n-4) - reversed_lag(n-1)
def wide(n): return n if n <= 8 else wide(n-8) + wide(n-1)
def ordered(n): return n if n < 5 else ordered(n-1) - ordered(n-5)
def uneven(n): return n if n < 1 else uneven(n-6) + uneven(n-1)
def distant(n): return n if n < 9 else distant(n-9) + distant(n-1)
def skip(n): return n if n < 3 else skip(n-2) - skip(n-3)
for n in range(-4, 17):
    for fn in (adjacent, spaced, reversed_lag, wide, ordered, uneven, distant, skip):
        print(fn(n))
print(14, 'true', sep='\n')
print(2**32, 'FLET2003', 8, 12, sep='\n')
PY
for chunks in 1 4; do
    FROG_CHECK_NATIVE_MODULE=1 "$frog" build --native --no-cache --chunks "$chunks" "$work/series.flet" -o "$work/program"
    "$work/program" > "$work/got"
    diff -u "$work/want" "$work/got"
    if [ "$chunks" = 1 ]; then
        # A silent fallback would return the same values. Require all eight
        # eligible bodies and no replacement of the other five functions.
        n=$(awk '/^recurrence:$/ { count++ } END { print count+0 }' "$work"/.frog/cache/selfhost-rt/work_series-*/*.ll)
        if [ "$n" != 8 ]; then echo "expected 8 loops, got $n" >&2; exit 1; fi
    fi
done
cat > "$work/overflow.flet" <<'FLET'
fun squared(n: Int): Int {
    if (n < 1) { return 2; }
    return squared(n - 1) * squared(n - 1);
}
print(squared(6));
FLET
if NO_COLOR=1 "$frog" run --no-cache --chunks 2 "$work/overflow.flet" > "$work/error" 2>&1; then
    echo "expected an uncaught arithmetic error" >&2
    exit 1
fi
grep -F 'FLET2003' "$work/error"
grep -F 'overflow.flet:3:12' "$work/error"
echo "ok   checked integer recurrences, operand order, effects, overflow and shared compilation"
