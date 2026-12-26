#!/usr/bin/env bash
# AffineSums.sh <native frog> <scratch folder>
# --source writes just the probe; --exe FILE checks an already built probe.
set -euo pipefail

program() {
cat <<'FROGLET'
import std.cli as cli;

fun affine(n: Int, a: Int, b: Int, seed: Int): Int {
    Int sum = seed;
    for (i in 0..n) { sum += a * i + b; }
    return sum;
}

fun triangle(n: Int): Int {
    var sum = 0;
    for (i in 0..n) { sum += i; }
    return sum;
}

fun reverse(n: Int, a: Int, b: Int): Int {
    Int sum = 7;
    for (i in 0..n) { sum += i * a - b; }
    return sum;
}

fun literals(n: Int): Int {
    Int sum = 9;
    for (i in 0..n) { sum += 3 * i + 5; }
    return sum;
}

fun alias(n: Int): Int {
    Int sum = 0;
    for (i in 0..n) { sum += sum * i + 1; }
    return sum;
}

fun effect(n: Int, a: Int): Int {
    Int sum = 1;
    for (i in 0..n) { sum += a * i + 1; a += 1; }
    return sum;
}

fun otherTree(n: Int, a: Int, b: Int, seed: Int): Int {
    Int sum = seed;
    for (i in 0..n) { sum = sum + a * i + b; }
    return sum;
}

fun trapped(n: Int, seed: Int): Int {
    Int sum = seed;
    try { for (i in 0..n) { sum += i; } }
    catch (e: Error) { return sum; }
    return -1;
}

fun increment(ref k: Int) { k += 1; }
fun address(n: Int): Int {
    Int sum = 0;
    increment(ref sum);
    for (i in 0..n) { sum += i; }
    return sum;
}

fun closure(n: Int): Int {
    Int sum = 3;
    var read = fun(): Int => sum;
    for (i in 0..n) { sum += i; }
    return read();
}

fun narrow(n: Int): Int {
    Int8 sum = 0;
    for (i in 0..n) { sum = sum + i; }
    return sum;
}

fun floating(n: Int): Float {
    Float sum = 0.5;
    for (i in 0..n) { sum += i; }
    return sum;
}

fun shifted(n: Int): Int {
    Int sum = 0;
    for (i in 1..n) { sum += i; }
    return sum;
}

fun stepped(n: Int): Int {
    Int sum = 0;
    for (i in 0..n step 2) { sum += i; }
    return sum;
}

fun reference(n: Int, a: Int, b: Int, seed: Int): Int {
    Int sum = seed;
    var i = 0;
    while (i < n) { sum += a * i + b; i += 1; }
    return sum;
}

fun number(s: String): Int {
    Bool negative = s.startsWith("-");
    Int x = 0;
    var k = if (negative) 1 else 0;
    while (k < s.length) {
        x = x * 10 - "0123456789".indexOf(s.substring(k, 1));
        k += 1;
    }
    return if (negative) x else -x;
}

fun observed(fast: Bool, n: Int, a: Int, b: Int, seed: Int): String {
    try {
        return str(if (fast) affine(n, a, b, seed) else reference(n, a, b, seed));
    } catch (e: Error) {
        if (e.code != "FLET2003" || e.message != "Integer arithmetic overflow.") { throw e; }
        return e.code;
    }
}

fun compare(high: Int, low: Int) {
    Int errors = 0;
    Int total = 0;
    for (n in [low, -1, 0, 1, 2, 63, 64, 65, 66, 79, 127, 128, 257]) {
        for (a in [low, -9, -3, -2, -1, 0, 1, 2, 3, 9, high / 63, high]) {
            for (b in [low, -101, -64, -63, -32, -3, -1, 0, 1, 3, 32, 63, 64, 101, high]) {
                for (seed in [low, low + 1023, low + 1024, -1, 0, 1, high - 1024, high - 1023, high]) {
                    String got = observed(true, n, a, b, seed);
                    String want = observed(false, n, a, b, seed);
                    if (got != want) { throw Error("Mismatch", "${n} ${a} ${b} ${seed}: ${got} vs ${want}"); }
                    total += 1;
                    if (got == "FLET2003") { errors += 1; }
                }
            }
        }
    }
    print("checked ${total} errors ${errors}");
}

List<String> args = cli.args();
Int n = number(args[1]);
Int a = number(args[2]);
Int b = number(args[3]);
Int seed = number(args[4]);
if (args[0] == "one") {
    print(observed(true, n, a, b, seed));
} else if (args[0] == "raw") {
    print(affine(n, a, b, seed));
} else if (args[0] == "triangle") {
    print(triangle(n));
} else if (args[0] == "compare") {
    compare(a, b);
} else if (args[0] == "batch") {
    Int calls = number(args[5]);
    var checksum = 0;
    Duration start = now();
    for (k in 0..calls) {
        checksum += affine(n - k % 16, a, b, seed) % 1000003;
    }
    Any elapsed = now() - start;
    Float seconds = elapsed;
    print("${checksum} ${Int(seconds * 1000000000.0 + 0.5)}");
} else {
    print(triangle(n), reverse(n, 2, 7), literals(n));
    print(effect(n, 1), trapped(n, a - 6), address(n), closure(n));
    print(shifted(n), stepped(n), floating(n));
    try { print(alias(n)); } catch (e: Error) { print(e.code); }
    try { print(narrow(n)); } catch (e: Error) { print("width"); }
    try { print(otherTree(n, 2, -63, a)); } catch (e: Error) { print(e.code); }
    try { print(reverse(n, 0, b)); } catch (e: Error) { print(e.code); }
}
FROGLET
}

case ${1:-} in
    --source) program; exit ;;
    --exe) exe=$2 ;;
    *)
        work=$(mktemp -d "$2/affine.XXXXXXXX")
        export HOME="$work" USERPROFILE="$work"
        program >"$work/probe.flet"
        exe=$work/probe
        FROG_CHECK_NATIVE_MODULE=1 "$1" build --native --chunks 128 "$work/probe.flet" -o "$exe"
        ;;
esac
check() {
    local expected=$1 actual
    shift
    actual=$("$exe" "$@")
    if [[ $actual != "$expected" ]]; then
        echo "$*: got '$actual', expected '$expected'" >&2
        exit 1
    fi
}
H=9223372036854775807
L=-9223372036854775808
check 42 one "$L" "$L" "$H" 42
check 1953 one 63 1 0 0
check 2016 one 64 1 0 0
check 2080 one 65 1 0 0
check FLET2003 one 64 2 -63 -9223372036854774785
check -9223372036854774784 one 64 2 -63 -9223372036854774784
check FLET2003 one 64 -2 63 9223372036854774784
check 9223372036854774783 one 64 -2 63 9223372036854774783
check 9223372036854775744 one 64 0 288230376151711743 "$L"
check -9223372036854775745 one 64 0 -288230376151711743 "$H"
check 9223372036854775776 one 64 1 288230376151711712 "$L"
check -9223372036854775777 one 64 -1 -288230376151711712 "$H"
check FLET2003 one 64 "$H" "-$H" 0
check FLET2003 one 64 1 "$H" 0
check FLET2003 one 64 1 0 "$H"
check $'2016 3591 6377\n87425 9223372036854775807 2017 2019\n2016 992 2016.5\nFLET2003\nwidth\nFLET2003\nFLET2003' shapes 64 "$H" "$L" 0
check "checked 21060 errors 8368" compare 0 "$H" "$L" 0
# A missed optimization must not hang this test for a 63-bit bound.
if [[ ${AFFINE_SMALL_ONLY:-0} != 1 ]]; then
    (
        ulimit -t 5
        check -1 one "$H" 0 1 "$L"
        check 9223372036854775806 one "$H" 0 2 "$L"
        check -9223372036854775807 one "$H" 0 -2 "$H"
        check "$H" one 6148914691236517205 0 3 "$L"
        check "$L" one 6148914691236517205 0 -3 "$H"
        check 9223372034707292160 triangle 4294967296 0 0 0
        check -2147483648 one 8589934592 1 -4294967296 2147483648
        check 2147483647 one 8589934592 -1 4294967296 -2147483649
    )
fi
echo "affine OK (21060 comparisons, 8368 overflows)"
