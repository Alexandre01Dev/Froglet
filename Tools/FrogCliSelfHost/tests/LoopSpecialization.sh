#!/usr/bin/env bash
# LoopSpecialization.sh <native frog> <scratch directory>
set -euo pipefail
frog=$1
d=$(mktemp -d "$2/loops.XXXXXX")
export HOME="$d" USERPROFILE="$d" NO_COLOR=1
cat > "$d/loops.flet" <<'FLET'
var observed = 0;
fun count(n: Int): Int {
    var i = 0;
    var acc = 31;
    while (i < n) {
        acc += i % 23;
        i += 1;
    }
    return acc;
}
fun seen(n: Int): Int {
    var i = 0;
    var acc = 31;
    while (i < n) {
        observed += 1;
        acc += i % 23;
        i += 1;
    }
    return acc;
}
fun next(n: Int): Int {
    observed += 1;
    return n;
}
fun failing(n: Int): Int {
    var i = 0;
    var acc = 0;
    while (i < n) {
        acc += 8 / (100 - i);
        i += 1;
    }
    return acc;
}
fun repeat(n: Int): Int {
    var total = 0;
    for (j in 0..6) { total += failing(n); }
    return total;
}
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
for (n in [0, -2, 1, 63, 64, 65, 64, 65, 65, 67, 65, 67, 68, 69, 70, 71]) {
    print(count(next(n)));
    print(seen(n));
}
print(observed);
for (n in [100, 101, 100, 101]) {
    try { print(repeat(n)); } catch (e: Error) { print(e.code); }
}
for (k in 0..500) {
    print(below(k * 40));
    print(above(k));
}
print(checked(1));
print(checked(9223372036854775807));
FLET
python3 -I - > "$d/want" <<'PY'
sizes = [0,-2,1,63,64,65,64,65,65,67,65,67,68,69,70,71]
for n in sizes:
    for _ in range(2): print(31 + sum(i%23 for i in range(n)))
print(len(sizes) + sum(max(0,n) for n in sizes))
for _ in range(2):
    print(6 * sum(8 // i for i in range(1,101)))
    print("FLET2002")
for k in range(500):
    lo, hi = 7,135
    while lo + 1 < hi:
        m = (lo+hi)//2
        if m*m <= k*40: lo=m
        else: hi=m
    print(lo*1000000+hi*1000+m)
    print(min(72,(k+1)//3))
print("ok","FLET2003",sep="\n")
PY
for chunks in 128 1; do
    FROG_CHECK_NATIVE_MODULE=1 "$frog" build --native --no-cache --chunks "$chunks" "$d/loops.flet" -o "$d/prog"
    "$d/prog" > "$d/got"
    diff -u "$d/want" "$d/got"
    if [ "$chunks" = 128 ]; then
        ir=("$d"/.frog/cache/selfhost-rt/work_loops-*/module.ll)
        grep -q '^bisect' "${ir[@]}"
        if [ "$(uname -s)" = Darwin ]; then grep -q '^reuse' "${ir[@]}"; fi
    fi
done
echo 'ok   exact and uneven intervals, repeated and changing inputs, calls, effects and caught errors'
