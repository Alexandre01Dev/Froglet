#!/usr/bin/env bash
# RecursiveReturns.sh <native frog> <scratch folder>
set -euo pipefail
frog=$1
work=$(mktemp -d "$2/recursive.XXXXXX")
cat > "$work/recursive.flet" <<'FLET'
fun paths(n: Int): Int {
    if (n < 2) { return n; }
    return paths(n - 1) + paths(n - 2);
}
fun up(n: Int): Int {
    if (n >= 0) { return 7; }
    return up(n + 1) + 1;
}
fun overflow(n: Int): Int {
    if (n <= 0) { return 9223372036854775807; }
    return overflow(n - 1) + 1;
}
fun recover(n: Int): Int {
    if (n > 0) { return n; }
    try { return recover(n + 1) + 9223372036854775807; }
    catch (e: Error) {
        if (n == -4) { return 0; }
        throw e;
    }
}
Int visits = 0;
fun count(n: Int): Int {
    if (n < 1) { visits += 1; return 5; }
    return count(n - 1) + count(n - 1);
}
fun next(n: Int): Int { visits += 1; return n - 1; }
fun step(n: Int): Int {
    if (n <= 0) { return 3; }
    return step(next(n)) + 1;
}
fun adjusted(n: Int): Int {
    if (n <= 0) { return n; }
    n -= 1;
    return adjusted(n) + 1;
}
fun widened(n: Int): Float {
    if (n < 2) { return n; }
    return widened(n - 1) + 0.5;
}
fun checked(n: Int): Int {
    if (n < 2) { return 9223372036854775807 + n; }
    return checked(n - 1);
}
print(paths(17));
print(paths(-10));
print(up(-11));
try { print(overflow(128)); }
catch (e: Error) { print(e.code); }
print(recover(-4));
print(count(3));
print(visits);
print(step(10));
print(visits);
print(adjusted(11));
print(widened(6) == 3.5);
try { print(checked(12)); }
catch (e: Error) { print(e.code); }
FLET
cat > "$work/expected" <<'EXPECTED'
1597
-10
18
FLET2003
0
40
8
13
18
11
true
FLET2003
EXPECTED
for chunks in 1 2; do
    FROG_CHECK_NATIVE_MODULE=1 "$frog" build --native --no-cache --chunks "$chunks" "$work/recursive.flet" -o "$work/program$chunks"
    "$work/program$chunks" > "$work/result"
    diff -u "$work/expected" "$work/result"
done
echo "ok   recursive returns, side effects, nested handlers and deep overflow"
