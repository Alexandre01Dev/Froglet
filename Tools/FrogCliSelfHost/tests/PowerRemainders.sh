#!/usr/bin/env bash
# PowerRemainders.sh <native frog> <scratch folder>
set -euo pipefail
frog=$1
d=$(mktemp -d "$2/power.XXXXXX")
export HOME="$d" USERPROFILE="$d" NO_COLOR=1 FROG_CHECK_NATIVE_MODULE=1
cat > "$d/remainders.flet" <<'FLET'
fun bucket(x: Int, radix: Int): Int { return x % radix; }
fun choose(radix: Int): Int {
    if (radix == 1) { return 7; }
    return 9223372036854775807 % radix;
}
fun sign(x: Int, radix: Int): Int { return x % radix; }
fun mixed(x: Int, radix: Int): Int { return x % radix; }
fun repeat(n: Int): Int {
    Int answer = 0;
    Int radix = 8;
    for (i in 0..n) { answer += 127 % radix; radix += 1; }
    return answer;
}
print(bucket(99, 1));
print(bucket(65, 16));
print(bucket(488, 256));
print(bucket(9223372036854775807, 4611686018427387904));
print(choose(1), choose(2), choose(1024));
print(sign(-17, 16), sign(9, 8));
print(mixed(31, 8), mixed(31, 7), mixed(31, -8));
try { print(mixed(31, 0)); } catch (e: Error) { print(e.code); }
print(repeat(4));
FLET
cat > "$d/want" <<'EXPECTED'
0
1
232
4611686018427387903
7 1 1023
-1 1
7 3 7
FLET2002
21
EXPECTED
check() {
    FROG_CHECK_KINDS="$1" "$frog" build --native --release --keep-ir --chunks "$2" "$d/remainders.flet" -o "$d/prog"
    "$d/prog" > "$d/got"
    diff -u "$d/want" "$d/got"
    if [ "$2" = 128 ]; then
        ir=("$d"/.frog/cache/selfhost-rt/work_remainders-*/module.ll)
        if [ "$1" = 0 ]; then
            grep -Eq 'and i64 %p0\.0, %t[0-9]+' "${ir[@]}"
        else
            grep -q 'urem i64 %p0.0, %p1.0' "${ir[@]}"
        fi
    fi
}
for checked in 1 0; do
    check "$checked" 128
    check "$checked" 1
done
# The unit's body stays the same, but the new caller invalidates the proof.
echo 'print(bucket(100, 11));' >> "$d/remainders.flet"
echo 1 >> "$d/want"
check 0 1
echo 'ok   merged power-of-two divisors, signed inputs, zero, loop changes and cache invalidation'
