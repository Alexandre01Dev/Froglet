#!/usr/bin/env bash
# CarryRanges.sh <native frog> <scratch folder>
set -euo pipefail
frog=$1
d=$(mktemp -d "$2/carry.XXXXXX")
export HOME="$d" USERPROFILE="$d" FROG_CHECK_NATIVE_MODULE=1 FROG_FLETOBJ=0
cat > "$d/words.flet" <<'FLET'
fun scale(a: List<Int>, n: Int, k: Int, start: Int): Int {
    Int c = 0;
    for (i in start..n) {
        Int x = k * a[i] + c;
        a[i] = x % 256;
        c = x / 256;
    }
    return c;
}
fun pair(a: List<Int>, b: List<Int>, n: Int, k: Int): Int {
    Int c = 0;
    Int d = 0;
    for (i in 0..n) {
        Int p = a[i];
        Int q = b[i];
        Int x = (k + 1) * p + q + c;
        Int y = 2 * 4096 - k * q + p + d;
        a[i] = x % 4096;
        b[i] = y % 4096;
        c = x / 4096;
        d = y / 4096 - 2;
    }
    return c * 100 + d;
}
fun later(a: List<Int>, b: List<Int>, n: Int): Int {
    Int c = 0;
    for (i in 0..n) {
        Int x = 3 * a[i] + c;
        a[i] = x % 16;
        c = x / 16 + b[i];
    }
    return c;
}
fun different(a: List<Int>, n: Int): Int {
    Int c = 0;
    for (i in 0..n) {
        Int x = 5 * a[i] + c;
        a[i] = x % 16;
        c = x / 8;
    }
    return c;
}
fun main(): Int {
    List<Int> a = [255, 254, 1, 0];
    print(scale(a, 4, 3, 0), a[0], a[1], a[2], a[3]);
    print(scale(a, 4, 2, 1), a[0], a[1], a[2]);
    print(scale(a, 0, 7, -1), a[3]);
    print(scale(a, 0, 9223372036854775807, 0));
    List<Int> b = [4095, 1, 0, 4095];
    print(pair(b, b, 4, 2), b[0], b[1], b[2], b[3]);
    List<Int> negative = [4095, 4095, 0];
    List<Int> other = [1, 4095, 0];
    print(pair(negative, other, 3, 5), negative[0], negative[1], negative[2], other[0], other[1], other[2]);
    List<Int> signed = [255, -255, 256, 1];
    print(scale(signed, 4, 2, 0), signed[0], signed[1], signed[2], signed[3]);
    print(scale(signed, 3, -3, 0), signed[0], signed[1], signed[2]);
    List<Int> short = [255, 1];
    try { print(scale(short, 3, 2, 0)); } catch (e: Error) { print(e.code, short[0], short[1]); }
    Int high = 9223372036854775807;
    List<Int> product = [255, 255, high, 1];
    try { print(scale(product, 4, 2, 0)); } catch (e: Error) { print(e.code, product[0], product[1], product[2]); }
    List<Int> sum = [255, high / 3, 0];
    try { print(scale(sum, 3, 3, 0)); } catch (e: Error) { print(e.code, sum[0], sum[1]); }
    List<Int> low = [-high - 1];
    print(scale(low, 1, 1, 0), low[0]);
    List<Int> alias = [7, 8];
    print(later(alias, alias, 2), alias[0], alias[1]);
    print(different(alias, 2), alias[0], alias[1]);
    return 0;
}
FLET
cat > "$d/expected" <<'EXPECTED'
0 253 252 5 0
0 253 248 11
0 0
0
299 1 4094 4095 0
-1 4091 4094 6 4090 -4092 4093
0 254 -253 255 3
-2 -250 245 -251
FLET2501 254 3
FLET2003 254 255 9223372036854775807
FLET2003 253 3074457345618258602
-36028797018963968 0
15 5 14
9 9 9
EXPECTED
cat > "$d/site.flet" <<'FLET'
fun put(a: List<Int>, n: Int, k: Int): Int {
    Int c = 0;
    for (i in 0..n) {
        Int x = a[i] * k + c;
        a[i] = x % 1024;
        c = x / 1024;
    }
    return c;
}
fun main(): Int {
    print(put([1023, 9223372036854775807], 2, 2));
    return 0;
}
FLET
for chunks in 1024 1; do
    for check in 0 1; do
        FROG_CHECK_KINDS=$check "$frog" build --native --entry main --chunks "$chunks" --no-cache --keep-ir "$d/words.flet" -o "$d/prog"
        "$d/prog" > "$d/got"
        diff -u "$d/expected" "$d/got"
        if [ "$chunks:$check" = 1024:0 ]; then
            [ "$(grep -c '^carry_words_' "$d"/.frog/cache/selfhost-rt/work_words-*/module.ll)" = 2 ]
        fi
    done
done
rc=0
"$frog" run --entry main --no-cache --chunks 1024 "$d/site.flet" > "$d/err" 2>&1 || rc=$?
[ "$rc" = 2 ]
grep -q FLET2003 "$d/err"
grep -q 'site.flet:4:' "$d/err"
echo "ok   checked carry ranges, signed splits, partial updates and aliases"
