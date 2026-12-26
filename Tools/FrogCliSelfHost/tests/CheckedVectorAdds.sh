#!/usr/bin/env bash
# CheckedVectorAdds.sh <native frog> <scratch folder>
set -euo pipefail
frog=$1
work=$(mktemp -d "$2/vector.XXXXXX")
export HOME="$work" USERPROFILE="$work" NO_COLOR=1
cat > "$work/add.flet" <<'FLET'
fun shift(count: Int, n: Int, delta: Int, read: Int): Int {
    List<Int> xs = [];
    var j = 0;
    while (j < count) { xs.add(j); j += 1; }
    var i = 0;
    while (i < n) {
        xs[i] += delta;
        i += 1;
    }
    return xs[read];
}
fun alias(n: Int, delta: Int): Int {
    List<Int> xs = [];
    var j = 0;
    while (j < n) { xs.add(j); j += 1; }
    var other = xs;
    var i = 0;
    while (i < n) { xs[i] += delta; i += 1; }
    return other[1];
}
fun effect(n: Int, delta: Int): Int {
    List<Int> xs = [];
    var j = 0;
    while (j < n) { xs.add(j); j += 1; }
    var i = 0;
    while (i < n) { xs[i] += delta; delta += 1; i += 1; }
    return xs[1];
}
print(alias(97, 7));
print(effect(97, 7));
for (i in 0..98) {
    print(shift(98, 97, 7, i));
    print(shift(98, 96, -8, i));
    print(shift(98, i, 9, 63));
    try { print(shift(98, 98, 9223372036854775807 - i, 0)); }
    catch (e: Error) { print(e.code); }
}
print(shift(97, -1, 2, 0));
try { print(shift(97, 98, 5, 0)); } catch (e: Error) { print(e.code); }
try { print(shift(97, 98, 9223372036854775807, 0)); } catch (e: Error) { print(e.code); }
print(shift(97, 97, 9223372036854775775, 0));
FLET
python3 -I - > "$work/expected" <<'PY'
print(8, 9, sep="\n")
for i in range(98):
    print(i + 7 if i < 97 else i, i - 8 if i < 96 else i,
          72 if i > 63 else 63, "FLET2003" if i < 97 else 2**63 - 98, sep="\n")
print(0, "FLET2501", "FLET2003", sep="\n")
PY
for chunks in 1 128; do
    "$frog" build --native --no-cache --chunks "$chunks" "$work/add.flet" -o "$work/program"
    if [ "$chunks" = 128 ] && [ "$(uname -sm)" = "Darwin arm64" ]; then
        ir=("$work"/.frog/cache/selfhost-rt/work_add-*/module.ll)
        test "$(grep -c 'call i64 @flet_checked_prefix' "${ir[@]}")" = 1
        grep -Fq 'icmp slt i64 %n, 64' "${ir[@]}"
    fi
    for mode in normal quota injection; do
        args=(NO_COLOR=1)
        case "$mode" in
            quota) args=(FROGLET_MEMORY_QUOTA=16777216);;
            injection) args=(FROGLET_FAIL_ALLOC_AT=1000000);;
        esac
        if env "${args[@]}" "$work/program" > "$work/out" 2> "$work/err"; then
            echo 'expected an uncaught overflow' >&2
            exit 1
        fi
        diff -u "$work/expected" "$work/out"
        grep -Fq FLET2003 "$work/err"
        if [ ! -f "$work/scalar" ]; then cp "$work/err" "$work/scalar"; fi
        cmp "$work/scalar" "$work/err"
    done
    # frog run also records source positions, unlike a standalone executable.
    if "$frog" run --no-cache --chunks "$chunks" "$work/add.flet" > "$work/run-$chunks" 2>&1; then
        exit 1
    fi
    grep -F 'FLET2003:' "$work/run-$chunks"
    grep -F 'add.flet:7:' "$work/run-$chunks" > "$work/place-$chunks"
done
cmp "$work/place-1" "$work/place-128"
echo 'ok   vector add, tails, alias, side effects, bounds, overflow order and source positions'
