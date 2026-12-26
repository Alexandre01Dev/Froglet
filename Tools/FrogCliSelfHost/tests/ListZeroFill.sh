#!/usr/bin/env bash
# ListZeroFill.sh <native frog> <scratch folder>
set -euo pipefail
frog=$1
d=$(mktemp -d "$2/zero-fill.XXXXXX")
export HOME="$d" USERPROFILE="$d" NO_COLOR=1 FROG_CHECK_NATIVE_MODULE=1
cat > "$d/refill.flet" <<'FLET'
Int calls = 0;
fun length(n: Int): Int { calls += 1; return n; }
fun extend(xs: List<Int>, n: Int) { xs.resize(length(n), 0); }
fun test(xs: List<Int>) {
    List<Int> alias = xs;
    xs.resize(513, 7);
    for (n in [0, 1, 2, 15, 16, 17, 256, 511, 512, 513]) {
        xs.resize(1, 7);
        xs[0] = 9;
        extend(alias, n);
        Int sum = 0;
        for (x in xs) { sum += x; }
        print(xs.length, sum);
        xs.resize(513, 7);
    }
    try { extend(alias, -1); } catch (e: Error) { print(e.code, xs.length); }
    xs.clear();
    extend(alias, 512);
    xs[3] = 41;
    extend(alias, 512);
    print(xs[0], xs[3], xs[511]);
    // Same size leaves the iteration version alone.
    Int read = 0;
    for (x in xs) { extend(alias, 512); read += x; }
    print(read);
    xs.resize(3, 8);
    try { for (x in xs) { extend(alias, 511); } }
    catch (e: Error) { print(e.code, xs.length, xs[3]); }
    print(calls);
    // The slow path can grow several times before hitting a quota.
    try { extend(alias, 131072); print(xs.length, xs[-1]); }
    catch (e: Error) { print(e.code, xs.length, xs[-1]); }
}
List<Int> values = [];
test(values);
List<Float> floats = [1.5];
floats.resize(4, 2.5);
print(floats[0], floats[3]);
FLET
python3 -I - > "$d/expected" <<'PY'
for n in (0, 1, 2, 15, 16, 17, 256, 511, 512, 513):
    print(n, 9 if n else 0)
print("FLET3002 513", "0 41 0", "41", "FLET2504 511 0", "526", "131072 0", "1.5 2.5", sep="\n")
PY
for chunks in 128 1; do
    for check in 0 1; do
        FROG_CHECK_KINDS=$check "$frog" build --native --release --no-cache --keep-ir \
            --chunks "$chunks" "$d/refill.flet" -o "$d/prog"
        "$d/prog" > "$d/out"
        diff -u "$d/expected" "$d/out"
        FROGLET_MEMORY_QUOTA=131072 "$d/prog" > "$d/quota-$check"
        grep -Eq '^FLET9030 [0-9]+ 0$' "$d/quota-$check"
        if [ "$chunks" = 128 ]; then
            ir=("$d"/.frog/cache/selfhost-rt/work_refill-*/module.ll)
            if [ "$check" = 0 ]; then
                test "$(grep -c '^zero_suffix_' "${ir[@]}")" = 1
                grep -q 'call void @fletllvm_method_resize(' "${ir[@]}"
            elif grep -q '^zero_suffix_' "${ir[@]}"; then exit 1; fi
        fi
    done
    cmp "$d/quota-0" "$d/quota-1"
done
echo 'ok   packed Int zero fill, suffix, aliases, iteration versions, effects, size errors and partial allocation'
