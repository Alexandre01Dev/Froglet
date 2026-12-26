#!/usr/bin/env bash
# IntegerLoops.sh <native frog> <scratch folder>
# Check the optimized and instrumented paths against arbitrary-precision arithmetic.
set -euo pipefail
frog=$1
mkdir -p "$2"
d=$(mktemp -d "$2/loops.XXXXXX")
export HOME="$d" USERPROFILE="$d" NO_COLOR=1
python3 -I - "$d" <<'PY'
from pathlib import Path
import sys
d = Path(sys.argv[1])
src = (d / "loops.flet").open("w")
out = (d / "want").open("w")
print("""
fun below(t: Int): Int {
    var lo = 7;
    var hi = 135;
    var mid = 0;
    while (lo + 1 < hi) {
        mid = (lo + hi) / 2;
        if (mid * mid <= t) { lo = mid; } else { hi = mid; }
    }
    return lo * 1000000 + hi * 1000 + mid;
}
fun above(t: Int): Int {
    var a = 0;
    var b = 72;
    while (a < b) {
        Int mid = a + (b - a) / 2;
        if (mid * 3 + 1 >= t) { b = mid; } else { a = mid + 1; }
    }
    return a;
}
fun checked(d: Int): String {
    try {
        var a = 1;
        var b = 129;
        while (a + 1 < b) {
            Int m = (a + b) / 2;
            if (m * d > 0) { a = m; } else { b = m; }
        }
        return "ok";
    } catch (e: Error) { return e.code; }
}
fun trapped(n: Int, seed: Int) {
    Int sum = seed;
    try {
        while (n != 0) { sum += n % 10; n /= 10; }
    } catch (e: Error) { print(e.code, sum, n); }
}
fun observed(n: Int): Int {
    Int sum = 0;
    var read = fun(): Int => sum;
    while (n > 0) { sum += n % 10; n /= 10; }
    return read();
}
fun positive(n: Int): Int {
    Int sum = 105;
    while (n > 0) { sum += n % 32; n /= 32; }
    return if (n != 0) n else sum;
}
fun different(n: Int): Int {
    Int sum = 0;
    while (n != 0) { sum += n % 9; n /= 10; }
    return sum;
}
""", file=src)
for b in range(2, 33):
    print(f"""fun digits{b}(n: Int, seed: Int): Int {{
    Int sum = seed;
    while (n != 0) {{ sum += n % {b}; n /= {b}; }}
    return sum;
}}""", file=src)
print("""
for (k in 0..500) {
    print(below(k * 40));
    print(above(k));
}
Int high = 9223372036854775807;
Int low = -high - 1;
print(checked(1));
print(checked(high));
trapped(931, high - 4);
trapped(-931, low + 4);
print(observed(321), positive(-11), positive(33), different(76));
for (x in [low, low + 1, high, -1001, -999, -32, -1, 0, 1, 31, 32, 999, 1000, 1024, 1025]) {
    for (seed in [high - 4, low + 4, 0, 107]) {
""", file=src)
for b in range(2, 33):
    print(f"        try {{ print(digits{b}(x, seed)); }} catch (e: Error) {{ print(e.code); }}", file=src)
print("    }\n}", file=src)
for k in range(500):
    lo, hi = 7, 135
    while lo + 1 < hi:
        m = (lo + hi) // 2
        if m*m <= k*40: lo = m
        else: hi = m
    print(lo*1000000 + hi*1000 + m, min(72, (k+1)//3), sep="\n", file=out)
low, high = -(1 << 63), (1 << 63) - 1
print("ok", "FLET2003", f"FLET2003 {high} 9", f"FLET2003 {low} -9", "6 -11 107 11", sep="\n", file=out)
for x in [low, low+1, high, -1001, -999, -32, -1, 0, 1, 31, 32, 999, 1000, 1024, 1025]:
    for seed in [high-4, low+4, 0, 107]:
        for b in range(2, 33):
            n, total = abs(x), seed
            while n:
                n, r = divmod(n, b)
                total += -r if x < 0 else r
            print(total if low <= total <= high else "FLET2003", file=out)
PY
cat > "$d/overflow.flet" <<'FLET'
fun digits(n: Int, seed: Int): Int {
    Int sum = seed;
    while (n != 0) {
        sum += n % 10;
        n /= 10;
    }
    return sum;
}
print(digits(931, 9223372036854775803));
FLET
export FROG_CHECK_NATIVE_MODULE=1
for chunks in 128 1; do
    for check in 0 1; do
        export FROG_CHECK_KINDS=$check
        "$frog" build --native --no-cache --chunks "$chunks" "$d/loops.flet" -o "$d/prog"
        "$d/prog" > "$d/got"
        diff -u "$d/want" "$d/got"
        if [ "$chunks:$check" = 128:0 ]; then
            ir=("$d"/.frog/cache/selfhost-rt/work_loops-*/module.ll)
            grep -q '^bisect' "${ir[@]}"
            [ "$(grep -c '^@\.sums\.' "${ir[@]}")" = 31 ]
        fi
        rc=0
        "$frog" run --no-cache --chunks "$chunks" "$d/overflow.flet" > "$d/err" 2>&1 || rc=$?
        [ "$rc" = 2 ]
        grep -q 'FLET2003' "$d/err"
        grep -q 'overflow.flet:4:' "$d/err"
    done
done
echo "ok   bisection, signed digit sums in bases 2..32, handlers, effects and overflow locations"
