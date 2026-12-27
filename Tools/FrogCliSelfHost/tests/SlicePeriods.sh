#!/usr/bin/env bash
# SlicePeriods.sh <native frog> <scratch folder>
set -euo pipefail

program() {
cat <<'FLET'
fun read(xs: List<Int>, n: Int, seed: Int, offset: Int, width: Int, key: Int): Int {
    Int total = seed;
    Int i = 0;
    while (i < n) {
        Int left = i % 3 + offset;
        List<Int> part = xs[left:left + width];
        total += part[key];
        i += 1;
    }
    return total + i;
}
fun attempt(xs: List<Int>, n: Int, seed: Int, offset: Int, width: Int, key: Int) {
    try { print(read(xs, n, seed, offset, width, key)); }
    catch (e: Error) { print(e.code); }
}
fun lengths(xs: List<Int>, n: Int): Int {
    var total = 1;
    var i = 0;
    while (i < n) {
        var part = xs[i % 5 - 2:];
        total += part.length * 2;
        i += 1;
    }
    return total;
}
fun dynamic(xs: List<Int>, n: Int, stop: Any): Int {
    var total = 0;
    var i = 0;
    while (i < n) {
        var part = xs[i % 3:stop];
        total += part.length;
        i += 1;
    }
    return total;
}
fun alias(xs: List<Int>, ys: List<Int>, n: Int): Int {
    var total = 0;
    var i = 0;
    while (i < n) {
        var part = xs[i % 2:];
        ys[1] += 1;
        total += part[-1];
        i += 1;
    }
    return total;
}
fun escape(xs: List<Int>, n: Int): List<List<Int>> {
    List<List<Int>> saved = [];
    var i = 0;
    while (i < n) {
        var part = xs[i % 2:];
        saved.add(part);
        i += 1;
    }
    return saved;
}
fun log(i: Int): Int { print(i); return -1; }
fun effect(xs: List<Int>, n: Int): Int {
    var total = 0;
    var i = 0;
    while (i < n) {
        var part = xs[i % 2:];
        total += part[log(i)];
        i += 1;
    }
    return total;
}
fun changing(xs: List<Int>, n: Int): Int {
    var total = 0;
    var i = 0;
    while (i < n) {
        var part = xs[i % 2:];
        total += part[0] + i;
        i += 1;
    }
    return total;
}
fun carried(xs: List<Int>, n: Int): Int {
    var total = 0;
    var k = 1;
    var i = 0;
    while (i < n) {
        var part = xs[i % 2:];
        k += 1;
        total += part[0] + k;
        i += 1;
    }
    return total;
}
fun otherTree(xs: List<Int>, n: Int): Int {
    var total = 0;
    var i = 0;
    while (i < n) {
        var part = xs[i % 2:];
        total = (total + part[0]) * 2 + 1;
        i += 1;
    }
    return total;
}
fun differentPeriods(xs: List<Int>, n: Int): Int {
    var total = 0;
    var i = 0;
    while (i < n) {
        var part = xs[i % 2:];
        total += part[i % 3];
        i += 1;
    }
    return total;
}
fun trapped(xs: List<Int>, n: Int): Int {
    var total = 0;
    var i = 0;
    try {
        while (i < n) {
            var part = xs[i % 3:];
            total += part[2];
            i += 1;
        }
    } catch (e: Error) { print(e.code); }
    return total;
}
List<Int> data = [2, 4, -3, 5];
for (n in [-1, 0, 1, 2, 3, 4, 6, 8, 23]) { attempt(data, n, 7, 0, 3, -1); }
attempt(data, 10, 0, -4, 1, 0);
attempt(data, 10, 0, 0, 2, -3);
attempt(data, 10, 0, 0, 7, 2);
attempt(data, 10, 0, 0, 0, 0);
attempt([], 0, 42, 0, 1, 0);
attempt([], 1, 42, 0, 1, 0);
// The final result fits but the second period's first addition overflows.
attempt([12, -10, 0], 6, 9223372036854775794, 0, 1, 0);
attempt([-12, 10, 0], 6, -9223372036854775795, 0, 1, 0);
// A full period's change need not itself fit in Int.
attempt([9223372036854775807, 1, 0], 3, -9223372036854775807, 0, 1, 0);
print(lengths(data, 17));
print(changing(data, 6));
print(carried(data, 6));
print(otherTree(data, 6));
print(differentPeriods(data, 6));
print(trapped(data, 6));
print(effect(data, 5));
List<Int> pair = [1, 7];
print(alias(pair, pair, 5));
var copies = escape(pair, 5);
copies[0][0] = 90;
print(copies[2][0]);
print(pair[0]);
print(dynamic(data, 6, 3));
try { print(dynamic(data, 6, false)); }
catch (e: Error) { print(e.code); }
FLET
}

check() {
    local got
    got=$("$1")
    diff -u - <(printf '%s\n' "$got") <<'END'
7
7
5
11
17
15
27
31
81
21
FLET2501
FLET2501
FLET2501
42
FLET2501
FLET2003
FLET2003
4
79
33
45
399
9
FLET2501
2
0
1
2
3
4
25
45
1
1
12
FLET2501
END
}
case "$1" in
    --source) program; exit ;;
    --exe) check "$2"; exit ;;
esac
frog=$1
work=$(mktemp -d "$2/periods.XXXXXX")
export HOME="$work" USERPROFILE="$work" FROG_CHECK_NATIVE_MODULE=1 FROG_CHECK_KINDS=0
program > "$work/periods.flet"
for chunks in 1 128; do
    "$frog" build --native --clang --no-cache --keep-ir --chunks "$chunks" -o "$work/run" "$work/periods.flet"
    check "$work/run"
done
cache="$work/.frog/cache/selfhost-rt"
if [[ $(uname -s) = Darwin || $(uname -s) = Linux ]]; then
    test "$(grep -hc '^slice_period_' "$cache"/work_periods-*/module.ll)" = 2
    # One period adds 2*(2+1+4+3+2). Only exercise the huge bound on
    # the single-unit path that emits the skip; bound a missing skip.
    program > "$work/huge.flet"
    echo 'print(lengths([2, 4, -3, 5], 1000000000000000));' >> "$work/huge.flet"
    "$frog" build --native --clang --no-cache --keep-ir --chunks 128 -o "$work/huge" "$work/huge.flet"
    python3 -B - "$work/huge" <<'PY'
import subprocess, sys
p = subprocess.run([sys.argv[1]], capture_output=True, timeout=10, check=True)
if p.stderr or p.stdout.splitlines()[-1:] != [b'4800000000000001']:
    raise SystemExit((p.stdout, p.stderr))
PY
fi
cp "$work/periods.flet" "$work/workers.flet"
echo 'cpuCount();' >> "$work/workers.flet"
"$frog" build --native --clang --no-cache --keep-ir --chunks 128 -o "$work/run" "$work/workers.flet"
check "$work/run"
if grep -q '^slice_period_' "$cache"/work_workers-*/module.ll; then
    echo 'A worker program skipped reads of a list.' >&2
    exit 1
fi
