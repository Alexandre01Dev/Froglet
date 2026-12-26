#!/usr/bin/env bash
# CaughtPeriods.sh <native frog> <scratch folder>
set -euo pipefail
frog=$1
mkdir -p "$2"
d=$(mktemp -d "$2/caught.XXXXXX")
export HOME="$d" USERPROFILE="$d" FROG_FLETOBJ=0 FROG_CHECK_NATIVE_MODULE=1
cat > "$d/periods.flet" <<'FLET'
fun price(x: Int, gain: Int): Int {
    if (x == 2) { throw Error("SKIP", "skip"); }
    if (x > 6) { throw Error("LARGE", "large"); }
    return (x - 3) * gain;
}
fun bill(n: Int, seed: Int, gain: Int): Int {
    Int sum = seed;
    Int i = 0;
    while (i < n) {
        try { sum += price(i % 11, gain); }
        catch (e: Error) { if (e.code != "SKIP") { sum -= 5; } }
        i += 1;
    }
    return sum;
}
fun change(x: Int): Int {
    if (x == 0) { throw Error("STOP", "replace"); }
    return 3;
}
fun balance(n: Int, seed: Int): Int {
    Int sum = seed;
    Int i = 0;
    while (i < n) {
        try { sum += change(i % 4); }
        catch (e: Error) { if (e.message == "replace") { sum -= 2; } }
        i += 1;
    }
    return sum;
}
print(balance(40, 0));
Int high = 9223372036854775807;
Int low = -high - 1;
for (n in [-2, 0, 3, 11, 22, 303, 4201]) {
    print(bill(n, 100, 4), bill(n, -5, -12), balance(n, 31));
}
// First-period overflow, then an overflow in a later period. The handler
// ignores both. A period containing an ignored error need not repeat.
print(balance(80, high), balance(80, high - 24));
// A later handler itself overflows. Preserve the first failure.
try { print(bill(60, low + 30, 2)); } catch (e: Error) { print(e.code); }
// A checked multiplication inside the leaf can fail too.
print(bill(77, 42, high));
FLET
cat > "$d/periods.want" <<'EXPECTED'
70
100 -5 31
100 -5 31
80 55 35
84 -37 49
68 -69 67
-340 -845 560
-6007 -12224 7379
9223372036854775806 9223372036854775806
FLET2003
9223372036854775539
EXPECTED
cat > "$d/effects.flet" <<'FLET'
Int visits = 0;
fun seen(x: Int): Int {
    visits += 1;
    if (x == 1) { throw Error("ODD", "observed"); }
    return x;
}
fun pure(x: Int): Int {
    if (x == 1) { throw Error("ODD", "plain"); }
    return x;
}
fun effects(n: Int): Int {
    Int sum = 0;
    Int i = 0;
    while (i < n) {
        try { sum += seen(i % 3); }
        catch (e: Error) { if (e.code == "ODD") { sum += 2; } }
        i += 1;
    }
    return sum;
}
fun cleanup(n: Int): Int {
    Int sum = 0;
    Int i = 0;
    while (i < n) {
        try { sum += pure(i % 3); }
        catch (e: Error) { if (e.code == "ODD") { sum += 2; } }
        finally { visits += 3; }
        i += 1;
    }
    return sum;
}
fun alias(n: Int): Int {
    Int sum = 0;
    var read = fun(): Int => sum;
    Int i = 0;
    while (i < n) {
        try { sum += pure(i % 3); }
        catch (e: Error) { if (e.code == "ODD") { sum += 2; } }
        i += 1;
    }
    return read();
}
fun dependent(n: Int): Int {
    Int sum = 0;
    Int i = 0;
    while (i < n) {
        try { sum += pure(i % 3); }
        catch (e: Error) { if (e.code == "ODD") { sum += sum + 1; } }
        i += 1;
    }
    return sum;
}
fun changed(n: Int): Int {
    Int sum = 0;
    Int i = 0;
    while (i < n) {
        try { sum += pure(i % 3); }
        catch (e: Error) { if (e.code == "ODD") { sum += 2; sum = 7; } }
        i += 1;
    }
    return sum;
}
fun again(n: Int): Int {
    Int sum = 0;
    Int i = 0;
    while (i < n) {
        try { sum += pure(i % 3); }
        catch (e: Error) { if (i > 6) { throw; } }
        i += 1;
    }
    return sum;
}
print(effects(18), visits);
print(cleanup(18), visits);
print(alias(18), dependent(18), changed(18));
try { print(again(18)); } catch (e: Error) { print(e.code, e.message); }
FLET
cat > "$d/effects.want" <<'EXPECTED'
24 18
24 72
24 189 9
ODD plain
EXPECTED
for name in periods effects; do
    for mode in checked fast split; do
        chunks=128 check=0
        if [ "$mode" = checked ]; then check=1; fi
        if [ "$mode" = split ]; then chunks=1; fi
        FROG_CHECK_KINDS=$check "$frog" build --native --clang --release --no-cache --keep-ir --chunks "$chunks" \
            "$d/$name.flet" -o "$d/$name-$mode"
        "$d/$name-$mode" > "$d/out"
        diff -u "$d/$name.want" "$d/out"
        if [ "$mode" != split ]; then
            ir=("$d"/.frog/cache/selfhost-rt/work_"$name"-*/module.ll)
            if [ "$name-$mode" = periods-fast ]; then
                test "$(grep -c '^caught_period_' "${ir[@]}")" = 2
            elif grep -q '^caught_period_' "${ir[@]}"; then exit 1; fi
        fi
    done
done
for setting in FROGLET_MEMORY_QUOTA=131072 FROGLET_FAIL_ALLOC_AT=1000000; do
    env "$setting" "$d/periods-fast" > "$d/out"
    diff -u "$d/periods.want" "$d/out"
done
# Fail the first construction of the replacement error. The handler ignores
# the allocation error, so the first subtraction is missing exactly once.
found=0
for ((at=1; at<=128; at++)); do
    if FROGLET_FAIL_ALLOC_AT=$at "$d/periods-checked" > "$d/ref" 2> "$d/ref.err" &&
            [ "$(head -1 "$d/ref")" = 72 ]; then
        FROGLET_FAIL_ALLOC_AT=$at "$d/periods-fast" > "$d/out" 2> "$d/err"
        cmp "$d/ref" "$d/out"
        cmp "$d/ref.err" "$d/err"
        found=1
        break
    fi
done
test "$found" = 1
echo 'ok   periodic handlers, overflow, effects, aliases, finally and rethrow'
