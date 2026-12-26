#!/usr/bin/env bash
# BoundedRemainders.sh <native frog> <scratch folder>
set -euo pipefail
frog=$1
d=$(mktemp -d "$2/bounded-remainders.XXXXXX")
export HOME="$d" USERPROFILE="$d" NO_COLOR=1 FROG_CHECK_NATIVE_MODULE=1
cat > "$d/residues.flet" <<'FLET'
fun split(x: Int): String { return "${x / 13}:${x % 13}"; }
fun parts(x: Int): String { return split(x % 26); }
fun guarded(x: Int): String {
    if (x < 0) { return "negative"; }
    if (x >= 34) { return "large"; }
    return "${x / 17}:${x % 17}";
}
fun reverse(x: Int): Int {
    if (106 > x) { return x % 53; }
    return x / 53;
}
fun rotate(n: Int, by: Int): Int {
    Int p = 0;
    Int step = by % 19;
    for (i in 0..n) { p = (p + step) % 19; }
    return p;
}
fun tooFar(x: Int): String {
    Int y = (x % 23) + 24;
    return "${y / 23}:${y % 23}";
}
fun widen(n: Int): Int {
    Int p = 0;
    for (i in 0..n) {
        p = (p + 1) % 17;
        if (i == 1) { p = 34; }
    }
    return p;
}
fun edge(x: Int): Int { return ((x % 37) + 37) % 37; }
fun small(x: Int): Int { return x / 43 + x % 43; }
fun limited(x: Int): Int { return small(x % 7); }
fun direct(x: Int): Int { return (x % 82) % 41; }
fun signed(x: Int): Int { return (x % 22) % 11; }
fun varying(x: Int, d: Int): Int { return (x % 14) % d; }
fun failing(x: Int, d: Int): Int { return x % d; }
fun change(a: List<Int>) { a[0] = 60; }
fun alias(x: Int): Int {
    List<Int> a = [x % 29];
    List<Int> b = a;
    change(b);
    return a[0] % 29;
}
fun next(a: List<Int>): Int { a[0] += 1; return a[0] % 31; }
fun fixed(a: List<Int>): Int { a[0] += 1; return 43; }
fun large(x: Int): Int {
    Int r = x % 9223372036854775807;
    return (r + 2) % 9223372036854775807;
}
print(parts(0), parts(12), parts(13), parts(25), parts(26));
print(guarded(-1), guarded(0), guarded(17), guarded(33), guarded(34));
print(reverse(105), reverse(106));
print(rotate(0, 7), rotate(17, 26), rotate(30, 18));
print(tooFar(21), tooFar(22), signed(-17), signed(17));
print(widen(2), widen(3), edge(36), edge(37), limited(20), limited(7), direct(81), direct(82));
print(varying(13, 7), varying(13, 3), varying(13, -4));
try { print(varying(13, 0)); } catch (e: Error) { print(e.code); }
try { print(failing(-9223372036854775807 - 1, -1)); } catch (e: Error) { print(e.code); }
print(alias(5));
List<Int> calls = [29];
print((next(calls) + next(calls)) % 31, calls[0]);
print(next(calls) / fixed(calls), calls[0]);
print(large(9223372036854775805));
try { print(large(9223372036854775806)); } catch (e: Error) { print(e.code); }
FLET
cat > "$d/want" <<'EXPECTED'
0:0 0:12 1:0 1:12 0:0
negative 0:0 1:0 1:16 large
52 2
0 5 8
1:22 2:0 -6 6
34 1 36 0 6 0 40 0
6 1 1
FLET2002
FLET2003
2
30 31
0 33
0
FLET2003
EXPECTED
check() {
    FROG_CHECK_KINDS=$1 "$frog" build --native --release --keep-ir --chunks "$2" "$d/residues.flet" -o "$d/prog"
    "$d/prog" > "$d/got"
    diff -u "$d/want" "$d/got"
    if [ "$2" = 128 ]; then
        ir=("$d"/.frog/cache/selfhost-rt/work_residues-*/module.ll)
        grep -Eq 'urem i64 .*, 23$' "${ir[@]}"
        grep -Eq 'udiv i64 .*, 23$' "${ir[@]}"
        grep -Eq 'urem i64 .*, 82$' "${ir[@]}"
        grep -Eq 'urem i64 .*, 41$' "${ir[@]}"
        grep -Eq 'udiv i64 .*, 53$' "${ir[@]}"
        if [ "$1" = 0 ]; then
            grep -q 'icmp uge i64 %p0.0, 13' "${ir[@]}"
            grep -Eq 'icmp uge i64 .*, 17$' "${ir[@]}"
            grep -Eq 'icmp uge i64 .*, 53$' "${ir[@]}"
            grep -Eq 'icmp uge i64 .*, 19$' "${ir[@]}"
            grep -Eq 'icmp uge i64 .*, 37$' "${ir[@]}"
            if grep -Eq 'u(div|rem) i64 .*, (13|43)$' "${ir[@]}"; then exit 1; fi
        else
            grep -q 'urem i64 %p0.0, 13' "${ir[@]}"
            grep -q 'udiv i64 %p0.0, 13' "${ir[@]}"
        fi
    fi
}
for checked in 1 0; do
    check "$checked" 128
    check "$checked" 1
done
# The new caller widens the dividend of both operations in an unchanged unit.
echo 'print(split(26));' >> "$d/residues.flet"
echo '2:0' >> "$d/want"
check 0 1
echo 'ok   bounded quotients, remainders, loop updates, widening, effects and overflow'
