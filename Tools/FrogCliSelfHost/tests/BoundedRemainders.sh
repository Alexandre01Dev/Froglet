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
fun pair(a: Int, b: Int): String { return "${a + b}:${a * b}"; }
fun fold(a: Int, b: Int): String { return pair(a % 31, b % 1009); }
fun nearly(x: Int): Int { return (x % 4611686018427387904) + 4611686018427387904; }
fun square(x: Int): Int {
    Int y = x % 3037000501;
    return y * y;
}
fun widenPair(x: Int, b: Bool): Int {
    Int p = x % 31;
    if (b) { p = x; }
    return p + 1;
}
fun signedProduct(n: Int): Int { return (n % 79) * 11; }
fun throughNull(n: Int?): Int { return ((n ?? 1) % 31) + 1; }
fun scale(n: Int): Int { return (n % 97) * 157 + 83; }
fun shifted(n: Int): Int { return 73 + (n % 67) * 103; }
fun justFits(n: Int): Int { return (n % 1024819115206086201) * 9 + 7; }
fun past(n: Int): Int { return (n % 1024819115206086201) * 9 + 8; }
fun choose(n: Int, high: Bool): Int {
    return (if (high) n else (n % 97) * 157) + 83;
}
fun offset(n: Int, extra: Int): Int { return (n % 97) * 157 + extra; }
fun intercept(n: Int): Int {
    Int answer = 0;
    try { answer = past(n); } catch (e: Error) { print(e.code); answer = scale(n); }
    return answer;
}
print(scale(96), shifted(66), justFits(1024819115206086200));
print(choose(97, false), offset(2, 1));
print(intercept(1024819115206086200));
try { print(choose(9223372036854775807, true)); } catch (e: Error) { print(e.code); }
try { print(offset(1, 9223372036854775807)); } catch (e: Error) { print(e.code); }
print(fold(30, 1008), fold(62, 2017), nearly(4611686018427387903));
print(signedProduct(-55), throughNull(null), throughNull(61), throughNull(-30));
print(widenPair(32, false), widenPair(32, true), square(3037000499));
try { print(widenPair(9223372036854775807, true)); } catch (e: Error) { print(e.code); }
try { print(square(3037000500)); } catch (e: Error) { print(e.code); }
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
15155 6871 9223372036854775807
83 315
FLET2003
8090
FLET2003
FLET2003
1038:30240 1008:0 9223372036854775807
-605 2 31 -29
2 33 9223372030926249001
FLET2003
FLET2003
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
            grep -Eq 'add nuw nsw i64 %t[0-9]+, 83$' "${ir[@]}"
            grep -Eq 'add nuw nsw i64 73, %t[0-9]+$' "${ir[@]}"
            grep -Eq 'sadd.with.overflow.i64\(i64 %t[0-9]+, i64 8\)' "${ir[@]}"
            grep -q 'add nuw nsw i64 %p0.0, %p1.0' "${ir[@]}"
            grep -q 'mul nuw nsw i64 %p0.0, %p1.0' "${ir[@]}"
            grep -q 'icmp uge i64 %p0.0, 13' "${ir[@]}"
            grep -Eq 'icmp uge i64 .*, 17$' "${ir[@]}"
            grep -Eq 'icmp uge i64 .*, 53$' "${ir[@]}"
            grep -Eq 'icmp uge i64 .*, 19$' "${ir[@]}"
            grep -Eq 'icmp uge i64 .*, 37$' "${ir[@]}"
            if grep -Eq 'u(div|rem) i64 .*, (13|43)$' "${ir[@]}"; then exit 1; fi
        else
            if grep -Eq '(add|mul) nuw nsw i64 %p0.0, %p1.0' "${ir[@]}"; then exit 1; fi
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
echo 'print(scale(-96), shifted(-66));' >> "$d/residues.flet"
echo '-14989 -6725' >> "$d/want"
echo 'try { print(pair(9223372036854775807, 1)); } catch (e: Error) { print(e.code); }' >> "$d/residues.flet"
echo 'try { print(pair(4611686018427387904, 2)); } catch (e: Error) { print(e.code); }' >> "$d/residues.flet"
printf 'FLET2003\nFLET2003\n' >> "$d/want"
check 0 1
# Exact widths: a remainder always fits when its modulus equals the
# first excluded positive value. One more must keep the original check.
cat > "$d/narrow.flet" <<'FLET'
fun narrow(n: Int) {
    UInt8 a = n % 256;
    Int8 b = n % 128;
    UInt16 c = n % 65536;
    Int16 d = n % 32768;
    UInt32 e = n % 4294967296;
    Int32 f = n % 2147483648;
    Byte g = n % 256;
    print(a, b, c, d, e, f, g);
}
narrow(0);
narrow(4294967295);
FLET
for checked in 1 0; do
    FROG_CHECK_KINDS=$checked "$frog" build --native --release --keep-ir --chunks 128 "$d/narrow.flet" -o "$d/prog"
    "$d/prog" > "$d/got"
    printf '0 0 0 0 0 0 0\n255 127 65535 32767 4294967295 2147483647 255\n' > "$d/want"
    diff -u "$d/want" "$d/got"
    calls=$(grep -h 'call void @fletllvm_check_width(' "$d"/.frog/cache/selfhost-rt/work_narrow-*/module.ll || true)
    if [ "$checked" = 1 ]; then test -n "$calls"; else test -z "$calls"; fi
done
cat >> "$d/narrow.flet" <<'FLET'
fun high(n: Int) {
    try { UInt8 a = n % 257; print(a); } catch (e: Error) { print(e.code); }
    try { Int8 b = n % 129; print(b); } catch (e: Error) { print(e.code); }
    try { UInt16 c = n % 65537; print(c); } catch (e: Error) { print(e.code); }
    try { Int16 d = n % 32769; print(d); } catch (e: Error) { print(e.code); }
    try { UInt32 e = n % 4294967297; print(e); } catch (err: Error) { print(err.code); }
    try { Int32 f = n % 2147483649; print(f); } catch (e: Error) { print(e.code); }
    try { Byte g = n % 257; print(g); } catch (e: Error) { print(e.code); }
}
high(4294967296);
high(2147483648);
high(65536);
high(32768);
high(256);
high(128);
try { narrow(-1); } catch (e: Error) { print(e.code); }
FLET
for n in 4294967296 2147483648 65536 32768 256 128; do
    for limit in 256 128 65536 32768 4294967296 2147483648 256; do
        value=$((n % (limit + 1)))
        if [ "$value" -eq "$limit" ]; then echo FLET2005; else echo "$value"; fi
    done
done >> "$d/want"
echo FLET2005 >> "$d/want"
for chunks in 128 1; do
    FROG_CHECK_KINDS=0 "$frog" build --native --release --chunks "$chunks" "$d/narrow.flet" -o "$d/prog"
    "$d/prog" > "$d/got"
    diff -u "$d/want" "$d/got"
done
# For a literal d = 2^k - 1, fold a bounded product only when its high
# word is strictly below d. Also exercise the first excluded high word,
# signed inputs, an unrelated literal, zero, a join and a failing multiply.
python3 - "$d" <<'PY'
from pathlib import Path
import sys
d=Path(sys.argv[1])
with (d/'products.flet').open('w') as src,(d/'answers').open('w') as out:
    for k in (17,19,23,29,30,31,32,33,40,47,52,61,62):
        mask=(1<<k)-1
        factor=min(mask, ((1<<63)-1)//(mask-1))
        print(f'fun product{k}(x: Int): Int {{ return ((x % {mask}) * {factor}) % {mask}; }}',file=src)
        print(f'fun below{k}(x: Int): Int {{ return ((x % {mask}) * {factor-1}) % {mask}; }}',file=src)
        for x in (0,1,2,mask//2,mask-2,mask-1,mask,mask+1,2**63-1):
            print(f'print(product{k}({x}), below{k}({x}));',file=src)
            print(x*factor%mask,x*(factor-1)%mask,file=out)
    print('''fun boundary(x: Int): Int { return ((x % 131072) * 131072) % 131071; }
fun negative(x: Int): Int { return ((x % 524287) * 32101) % 524287; }
fun wide(x: Int): Int { return ((x % 4294967295) * 4294967294) % 4294967295; }
fun different(x: Int): Int { return ((x % 1048575) * 17001) % 1048573; }
fun choice(x: Int, which: Bool): Int {
    return (if (which) (x % 524287) * 32101 else x) % 524287;
}
fun zero(x: Int): Int { return ((x % 9223372036854775807) * 0) % 9223372036854775807; }
print(boundary(131071), negative(-191917), different(1048574), zero(9223372036854775807));
print(choice(9223372036854775807, false), choice(1089390, true));
try { print(wide(4294967294)); } catch (e: Error) { print(e.code); }''',file=src)
    print(0,-(191917*32101%524287),1048574*17001%1048573,0,file=out)
    print((2**63-1)%524287,1089390*32101%524287,file=out)
    print('FLET2003',file=out)
PY
for checked in 1 0; do
    for chunks in 128 1; do
        FROG_CHECK_KINDS=$checked "$frog" build --native --release --keep-ir --chunks "$chunks" "$d/products.flet" -o "$d/prog"
        "$d/prog" > "$d/got"
        diff -u "$d/answers" "$d/got"
        if [ "$chunks" = 128 ]; then
            ir=("$d"/.frog/cache/selfhost-rt/work_products-*/module.ll)
            if [ "$checked" = 0 ]; then
                grep -Eq 'lshr i64 .*, 31$' "${ir[@]}"
                grep -Eq 'lshr i64 .*, 17$' "${ir[@]}"
            elif grep -Eq 'lshr i64 .*, (17|31)$' "${ir[@]}"; then exit 1; fi
            grep -Eq 'srem i64 .*, 524287$' "${ir[@]}"
            grep -Eq 'urem i64 .*, 1048573$' "${ir[@]}"
        fi
    done
done
echo 'ok   bounded quotients, folded products, remainders, loop updates, widening, effects and overflow'
