#!/usr/bin/env bash
# ByteStreams.sh <absolute path to the native frog> <scratch directory> [packed]
# The third argument also requires the guarded byte storage prototype.
set -euo pipefail
frog=$1
work=$(mktemp -d "$2/streams.XXXXXX")
export HOME="$work" USERPROFILE="$work" FROG_CHECK_NATIVE_MODULE=1
unset FROGLET_MEMORY_QUOTA FROGLET_FAIL_ALLOC_AT FROGLET_FAIL_ONE_IN
cat > "$work/bytes.flet" <<'FLET'
extern "c" fun zeroPrefix(ref data: List<UInt8>, n: UInt64): Void as "bzero"
extern "c" fun readBlock(fd: Int32, data: List<UInt8>): Int as "read"
extern "c" fun compareArrays(ref a: List<UInt8>, b: List<UInt8>): Int32 as "memcmp"

fun narrow(value: Any) {
    try { UInt8 u = value; print(u); } catch (e: Error) { print(e.code); }
    try { Int8 s = value; print(s); } catch (e: Error) { print(e.code); }
}

fun wipe(data: List<UInt8>) {
    zeroPrefix(ref data, 2);
}

fun invalid(data: Any) {
    try { readBlock(-1, data); } catch (e: Error) { print(e.code); }
}

fun show(data: List<UInt8>, i: Int) {
    try { print(data[i]); } catch (e: Error) { print(e.code); }
    try { data[i] = 4; } catch (e: Error) { print(e.code); }
}

fun checkBytes() {
    List<Any> mixed = [0, 255, -128, -129, 256, "1", false];
    for (x in mixed) { narrow(x); }
    List<UInt8> a = [];
    a.resize(3, 241);
    List<UInt8> alias = a;
    alias.add(255);
    wipe(a);
    print(alias[0], alias[1], alias[2], alias[-1]);
    show(a, alias.length);
    alias[1] = alias[2];
    print(a[1]);
    try {
        for (x in a) { alias[0] = 8; }
    } catch (e: Error) { print(e.code); }
    alias.clear();
    a.add(42);
    zeroPrefix(ref alias, 1);
    print(a.length, a[0]);
    List<UInt8> pair = [];
    pair.resize(4, 255);
    print(compareArrays(ref pair, pair));
    List<Int> wide = [12, 256];
    invalid(wide);
    print(wide[0], wide[1]);
    try {
        List<UInt8> large = [];
        large.resize(32768, 91);
        wipe(large);
        print(large[0], large[32767]);
    } catch (e: Error) { print(e.code); }
}
checkBytes();
FLET
cat > "$work/expected" <<'OUT'
0
0
255
FLET2005
FLET2005
-128
FLET2005
FLET2005
FLET2005
FLET2005
FLET2005
FLET2005
FLET2005
FLET2005
0 0 241 255
FLET2501
FLET2501
241
FLET2504
1 0
0
FLET2005
12 256
0 91
OUT
sed '$s/.*/FLET9030/' "$work/expected" > "$work/tight"
for chunks in 128 1; do
    "$frog" build --native --no-cache --release --keep-ir --chunks "$chunks" "$work/bytes.flet" -o "$work/check"
    "$work/check" > "$work/got"
    diff -u "$work/expected" "$work/got"
    FROGLET_MEMORY_QUOTA=16777216 "$work/check" > "$work/limited"
    cmp "$work/got" "$work/limited"
    FROGLET_FAIL_ALLOC_AT=1000000 "$work/check" > "$work/injection"
    cmp "$work/got" "$work/injection"
    FROGLET_MEMORY_QUOTA=131072 "$work/check" > "$work/tight-got"
    diff -u "$work/tight" "$work/tight-got"
    if [ "$chunks" = 128 ]; then
        ir=("$work"/.frog/cache/selfhost-rt/work_bytes-*/module.ll)
        grep -Eq 'icmp ult i64 %[^,]+, 256' "${ir[@]}"
        if [ "${3:-}" = packed ]; then
            test "$(grep -c 'store ptr @fl.bytes.def,' "${ir[@]}")" -eq 2
            grep -q 'load i8, ptr @froglet_oom_catchable' "${ir[@]}"
            grep -q 'call void @fletllvm_call_extern' "${ir[@]}"
        fi
    fi
done
