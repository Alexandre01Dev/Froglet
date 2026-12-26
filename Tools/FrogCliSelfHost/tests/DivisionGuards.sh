#!/usr/bin/env bash
# DivisionGuards.sh <native frog> <scratch folder>
set -euo pipefail
frog=$1
d=$(mktemp -d "$2/division.XXXXXX")
export HOME="$d" USERPROFILE="$d" NO_COLOR=1 FROG_CHECK_NATIVE_MODULE=1
cat > "$d/divisions.flet" <<'FLET'
fun left(x: Int, y: Int): String {
    try { return "${x / y},${x % y}"; } catch (e: Error) { return e.code; }
}
fun right(x: Int, y: Int): String {
    try { return "${x % y},${x / y}"; } catch (e: Error) { return e.code; }
}
fun widened(x: Int, y: Int): String {
    var dividend = 7;
    var text = "";
    for (i in 0..2) {
        try { text += "${dividend % y},"; }
        catch (e: Error) { text += e.code; }
        dividend = x;
    }
    return text;
}
fun least(x: Int): Int { return -x * 2147483648 * 2; }
Int low = least(2147483648);
print(left(7, -4));
print(left(11, 0));
print(right(-7, 4));
print(right(low, 1));
print(right(-1, 0));
print(widened(low, -1));
print(widened(-7, 4));
FLET
cat > "$d/expected" <<'EXPECTED'
-1,3
FLET2002
-3,-1
0,-9223372036854775808
FLET2002
0,FLET2003
3,-3,
EXPECTED
build() {
    FROG_CHECK_KINDS=$1 "$frog" build --native --chunks "$2" "$d/divisions.flet" -o "$d/prog" > "$d/log" 2>&1 ||
        { cat "$d/log"; exit 1; }
    grep -q 'give the same IR' "$d/log"
    "$d/prog" > "$d/got"
    diff -u "$d/expected" "$d/got"
}
for checked in 0 1; do
    build "$checked" 128
    build "$checked" 1
done
# The bodies remain unchanged. The new callers invalidate both one-sided proofs.
cat >> "$d/divisions.flet" <<'FLET'
print(left(low, -1));
print(right(low, -1));
FLET
printf 'FLET2003\nFLET2003\n' >> "$d/expected"
build 1 1
build 0 1
echo 'ok   signed division, remainder, lost sign proofs and checked worker shares'
