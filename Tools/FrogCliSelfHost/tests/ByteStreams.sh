#!/usr/bin/env bash
# ByteStreams.sh <absolute path to the native frog> <scratch directory>
set -euo pipefail
case "$(uname -s)" in
    Darwin|Linux) ;;
    *) echo 'skip  byte streams need the POSIX read and bzero entry points'; exit 0 ;;
esac
frog=$1
work=$(mktemp -d "$2/streams.XXXXXX")
export HOME="$work" USERPROFILE="$work" FROG_CHECK_NATIVE_MODULE=1
unset FROGLET_MEMORY_QUOTA FROGLET_FAIL_ALLOC_AT FROGLET_FAIL_ALLOC_ONE_IN FROG_CHECK_KINDS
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
  for check in 0 1; do
    export FROG_CHECK_KINDS=$check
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
        if [ "$check" = 0 ]; then
            test "$(grep -c 'store ptr @fl.bytes.def,' "${ir[@]}")" -eq 2
            grep -q 'load i8, ptr @froglet_oom_catchable' "${ir[@]}"
            grep -q 'call void @fletllvm_call_extern' "${ir[@]}"
        elif grep -q 'store ptr @fl.bytes.def,' "${ir[@]}"; then
            exit 1
        fi
    fi
  done
done
unset FROG_CHECK_KINDS

# Independent full and partial slices, an external write, and aliases across
# calls and a closure. A nonempty literal can reach the same read as a byte list.
cat > "$work/changes.flet" <<'FLET'
extern "c" fun receive(fd: Int32, data: List<UInt8>): Int as "read"
extern "c" fun erase(ref data: List<UInt8>, n: UInt64): Void as "bzero"
fun edit(data: List<UInt8>) {
    data.add(237);
    List<UInt8> back = data[::-1];
    print(data.removeAt(2), back[0], back[-1]);
    var adjust = fun() { data[0] = 128; };
    adjust();
    erase(ref data, 1);
    print(data[0], data[1], data[-1], data.contains(237));
}
fun stream() {
    List<UInt8> values = [];
    values.resize(4, 17);
    List<UInt8> alias = values;
    print(receive(0, values));
    List<UInt8> copy = values[:];
    List<UInt8> part = alias[1:3];
    alias[2] = 20;
    print(copy[2], part[1], values[2]);
    edit(values);
    edit([0, 127, 20, 255]);
    print(alias.length, alias[0], copy[3], part[0]);
}
stream();
FLET
printf '\000\177\200\377' > "$work/input"
cat > "$work/changes.expected" <<'OUT'
4
128 128 20
20 237 0
0 127 237 true
20 237 0
0 127 237 true
4 0 255 127
OUT
for check in 0 1; do
    FROG_CHECK_KINDS=$check "$frog" build --native --release --no-cache --keep-ir "$work/changes.flet" -o "$work/changes"
    "$work/changes" < "$work/input" > "$work/changes.got"
    diff -u "$work/changes.expected" "$work/changes.got"
    if [ "$check" = 0 ]; then
        grep -q 'store ptr @fl.bytes.def,' "$work"/.frog/cache/selfhost-rt/work_changes-*/module.ll
    fi
done

# The byte signature alone never proves that stores through other aliases fit.
cat > "$work/escape.flet" <<'FLET'
extern "c" fun receive(fd: Int32, data: List<UInt8>): Int as "read"
fun attempt(data: Any) { try { print(receive(-1, data)); } catch (e: Error) { print(e.code); } }
fun overwrite(data: List<Int>, n: Int) { data[0] = n; }
fun test(n: Int) {
    List<Int> numbers = [];
    numbers.resize(2, 1);
    List<Int> alias = numbers;
    attempt(numbers);
    overwrite(alias, n);
    attempt(numbers);
    print(alias[0]);
}
test(256);
test(-1);
FLET
printf '%s\n' -1 FLET2005 256 -1 FLET2005 -1 > "$work/escape.expected"
cat > "$work/partial.flet" <<'FLET'
extern "c" fun erase(ref data: List<UInt8>, n: UInt64): Void as "bzero"
fun trial() {
    List<UInt8> data = [];
    data.resize(4, 255);
    erase(ref data, 1);
    try { data.resize(65536, 255); }
    catch (e: Error) { print(e.code, data.length, data[0], data[-1]); }
}
trial();
FLET
for name in memory workers; do
    if [ "$name" = memory ]; then
        echo 'include std.memory as memory;' > "$work/$name.flet"
        cat "$work/partial.flet" >> "$work/$name.flet"
        echo 'print(memory.bytes() > 0);' >> "$work/$name.flet"
    else
        cp "$work/partial.flet" "$work/$name.flet"
        echo 'print(cpuCount() > 0);' >> "$work/$name.flet"
    fi
    echo true > "$work/$name.expected"
done
for name in escape memory workers; do
    "$frog" build --native --release --no-cache --keep-ir "$work/$name.flet" -o "$work/$name"
    "$work/$name" > "$work/$name.got"
    diff -u "$work/$name.expected" "$work/$name.got"
    ir=("$work"/.frog/cache/selfhost-rt/work_"$name"-*/module.ll)
    test -s "${ir[0]}"
    if grep -q 'store ptr @fl.bytes.def,' "${ir[@]}"; then exit 1; fi
done
for check in 0 1; do
    FROG_CHECK_KINDS=$check "$frog" build --native --release --no-cache --keep-ir \
        "$work/partial.flet" -o "$work/partial-$check"
    if [ "$check" = 0 ]; then
        grep -q 'store ptr @fl.bytes.def,' "$work"/.frog/cache/selfhost-rt/work_partial-*/module.ll
    fi
done
caught=0
for ((at=1; at<=96; at++)); do
    if FROGLET_FAIL_ALLOC_AT=$at "$work/partial-1" > "$work/ref" 2> "$work/ref.err" &&
            grep -q '^FLET9030 ' "$work/ref"; then
        FROGLET_FAIL_ALLOC_AT=$at "$work/partial-0" > "$work/actual" 2> "$work/actual.err"
        cmp "$work/ref" "$work/actual"
        cmp "$work/ref.err" "$work/actual.err"
        awk 'NF != 4 || $2 < 4 || $2 >= 65536 || $3 != 0 || $4 != 255 { exit 1 }' "$work/actual"
        caught=$((caught+1))
        if [ "$caught" = 14 ]; then break; fi
    fi
done
test "$caught" = 14
echo 'ok   byte streams, writes, slices, aliases, range errors, workers, quotas and failed growth'
