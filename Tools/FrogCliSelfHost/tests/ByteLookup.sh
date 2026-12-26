#!/usr/bin/env bash
# ByteLookup.sh <native frog> <scratch folder>
# --source prints the probe. --exe FILE IR [CHECKED] tests existing builds.
set -euo pipefail

program() {
cat <<'FLET'
extern "c" fun receive(fd: Int32, data: List<UInt8>): Int as "read"

fun buffer(size: Int): List<UInt8> {
    List<UInt8> data = [];
    data.resize(512, 0);
    receive(-1, data);
    data.clear();
    for (k in 0..size) {
        UInt8 value = (k * 37 + 255) % 256;
        data.add(value);
    }
    return data;
}
fun translate(src: List<UInt8>, dst: List<UInt8>, table: List<Int>, begin: Int, limit: Int) {
    Int i = begin;
    while (i < limit) {
        UInt8 key = src[i];
        i += 1;
        UInt8 value = table[key];
        if (value != 91) {
            dst.add(value);
        } else {
            print(i, key);
            table[36] = 179;
        }
    }
    print(i);
}
fun trial(src: List<UInt8>, dst: List<UInt8>, table: List<Int>, begin: Int, limit: Int) {
    List<UInt8> alias = dst;
    try { translate(src, dst, table, begin, limit); }
    catch (e: Error) { print(e.code, alias.length, e.message); }
    for (v in alias) { print(v); }
}
fun selectHigh(src: List<UInt8>, dst: List<UInt8>, table: List<Int>, limit: Int, cutoff: Int) {
    Int i = 0;
    while (i < limit) {
        UInt8 key = src[i];
        i += 1;
        UInt8 value = table[key];
        if (value >= cutoff) { dst.add(value); }
    }
    print(i, dst.length);
}
fun effects(src: List<UInt8>, dst: List<UInt8>, table: List<Int>, limit: Int) {
    Int i = 0;
    while (i < limit) {
        UInt8 key = src[i];
        i += 1;
        UInt8 value = table[key];
        if (value != 91) {
            dst.add(value);
            table[36] += 1;
        }
    }
    print(table[36], dst.length);
}
fun moving(src: List<UInt8>, dst: List<UInt8>, table: List<Int>, limit: Int) {
    Int i = 0;
    while (i < limit) {
        UInt8 key = src[i];
        i += 1;
        UInt8 value = table[key];
        if (value != i) { dst.add(value); }
    }
    print(i, dst.length);
}
fun probe() {
    List<Int> table = [];
    for (i in 0..256) { table.add((i * 3 + 2) % 256); }
    List<UInt8> src = buffer(300);
    for (n in [0, 1, 4, 5, 6, 27, 154, 300]) {
        trial(src, buffer(2), table, 0, n);
    }
    trial(src, buffer(0), table, -3, 10);
    trial(src, buffer(1), table, 279, 301);
    trial(src, buffer(0), table, 298, 9223372036854775807);
    trial(src, buffer(0), table, 800, -1);
    trial(src, buffer(0), table, 17, 34);
    List<UInt8> growing = [];
    receive(-1, growing);
    trial(src, growing, table, 0, 300);
    List<UInt8> same = buffer(24);
    trial(same, same, table, 0, 17);
    same = buffer(24);
    trial(same, same, table, 0, 32);
    List<UInt8> tagged = [9, 87, 0, 20, 1, 52, 33, 248, 255];
    trial(tagged, buffer(0), table, 0, 9);
    trial(src, tagged, table, 0, 31);
    List<Int> small = [];
    small.resize(160, 81);
    trial(src, buffer(0), small, 1, 15);
    for (bad in [-1, 256, 9223372036854775807]) {
        table[src[13]] = bad;
        trial(src, buffer(3), table, 0, 30);
    }
    table[src[13]] = 5;
    List<UInt8> dst = buffer(1);
    try { for (v in dst) { translate(src, dst, table, 0, 33); } }
    catch (e: Error) { print(e.code, e.message); }
    selectHigh(src, dst, table, 300, 58);
    effects(src, dst, table, 17);
    moving(src, dst, table, 20);

    // Alternate rejects and appends across a retry. The first rejection
    // changes the very next lookup, even when the destination is tagged.
    for (i in 0..256) { table[i] = if (i % 2 == 1) 91 else i; }
    table[36] = 91;
    trial(src, buffer(0), table, 0, 300);
    table[36] = 91;
    table[src[11]] = 256;
    trial(src, tagged, table, 0, 20);
}
probe();
FLET
}

if [ "$1" = --source ]; then program; exit 0; fi
case "$(uname -s)" in
    Darwin|Linux) ;;
    *) echo 'skip  byte lookups need POSIX read'; exit 0 ;;
esac
unset FROGLET_MEMORY_QUOTA FROGLET_FAIL_ALLOC_AT FROGLET_FAIL_ALLOC_ONE_IN FROG_CHECK_KINDS
if [ "$1" = --exe ]; then
    work=$(mktemp -d "${TMPDIR:-/tmp}/lookup.XXXXXX")
else
    work=$(mktemp -d "$2/lookup.XXXXXX")
    export HOME="$work" USERPROFILE="$work"
    program > "$work/lookup.flet"
fi

python3 -I - > "$work/expected" <<'PY'
def buffer(size):
    return [(k * 37 + 255) % 256 for k in range(size)]

def translate(src, dst, table, i, limit):
    try:
        while i < limit:
            key = src[i]
            i += 1
            value = table[key]
            if not 0 <= value <= 255:
                print("FLET2005", len(dst), "Expected a value of type 'UInt8', found 'Int'.")
                return
            if value != 91:
                dst.append(value)
            else:
                print(i, key)
                table[36] = 179
        print(i)
    except IndexError:
        print("FLET2501", len(dst), "List index must be an Int within bounds.")

def trial(src, dst, table, i, limit):
    translate(src, dst, table, i, limit)
    for v in dst:
        print(v)

table = [(i * 3 + 2) % 256 for i in range(256)]
src = buffer(300)
for n in [0, 1, 4, 5, 6, 27, 154, 300]:
    trial(src, buffer(2), table, 0, n)
trial(src, [], table, -3, 10)
trial(src, buffer(1), table, 279, 301)
trial(src, [], table, 298, 2**63 - 1)
trial(src, [], table, 800, -1)
trial(src, [], table, 17, 34)
trial(src, [], table, 0, 300)
same = buffer(24)
trial(same, same, table, 0, 17)
same = buffer(24)
trial(same, same, table, 0, 32)
tagged = [9, 87, 0, 20, 1, 52, 33, 248, 255]
trial(tagged, [], table, 0, 9)
trial(src, tagged, table, 0, 31)
trial(src, [], [81] * 160, 1, 15)
for bad in [-1, 256, 2**63 - 1]:
    table[src[13]] = bad
    trial(src, buffer(3), table, 0, 30)
table[src[13]] = 5
dst = buffer(1)
translate(src, dst, table, 0, 33)
print("FLET2504 A collection cannot be modified while it is being iterated.")
dst.extend(table[k] for k in src if table[k] >= 58)
print(300, len(dst))
for k in src[:17]:
    if table[k] != 91:
        dst.append(table[k])
        table[36] += 1
print(table[36], len(dst))
dst.extend(table[k] for i, k in enumerate(src[:20], 1) if table[k] != i)
print(20, len(dst))
table = [91 if i % 2 else i for i in range(256)]
table[36] = 91
trial(src, [], table, 0, 300)
table[36] = 91
table[src[11]] = 256
trial(src, tagged, table, 0, 20)
PY

check() {
    "$1" > "$work/got"
    diff -u "$work/expected" "$work/got"
    FROGLET_MEMORY_QUOTA=16777216 "$1" > "$work/quota"
    cmp "$work/got" "$work/quota"
    FROGLET_FAIL_ALLOC_AT=1000000 "$1" > "$work/injection"
    cmp "$work/got" "$work/injection"
    test "$(grep -c '^lookup_bytes_' "$2")" = 2
    grep -Eq 'icmp eq ptr %[^,]+, @fl\.bytes\.def' "$2"
}

failures() {
    # Catch growth failures after at least one successful append and compare
    # every byte written before the error with the checked implementation.
    ulimit -c 0
    caught=0
    for ((at=1; at<=256; at++)); do
        if { FROGLET_FAIL_ALLOC_AT=$at "$2" > "$work/ref"; } 2> "$work/ref.err" &&
                grep -q '^FLET9030 [1-9]' "$work/ref"; then
            FROGLET_FAIL_ALLOC_AT=$at "$1" > "$work/out" 2> "$work/out.err"
            cmp "$work/ref" "$work/out"
            cmp "$work/ref.err" "$work/out.err"
            caught=$((caught+1))
            if [ "$caught" = 3 ]; then break; fi
        fi
    done
    test "$caught" = 3
}

if [ "$1" = --exe ]; then
    check "$2" "$3"
    if [ "$#" = 4 ]; then failures "$2" "$4"; fi
else
    for mode in normal checked split workers; do
        chunks=128
        cp "$work/lookup.flet" "$work/$mode.flet"
        export FROG_CHECK_KINDS=0
        case "$mode" in
            checked) export FROG_CHECK_KINDS=1 ;;
            split) chunks=1 ;;
            workers) echo 'cpuCount();' >> "$work/$mode.flet" ;;
        esac
        "$1" build --native --no-cache --release --keep-ir --chunks "$chunks" "$work/$mode.flet" -o "$work/$mode"
        files=("$work"/.frog/cache/selfhost-rt/work_"$mode"-*/*.ll)
        if [ "$mode" = normal ]; then
            check "$work/$mode" "$work"/.frog/cache/selfhost-rt/work_normal-*/module.ll
        else
            test -s "${files[0]}"
            if grep -Eq '^lookup_bytes_|icmp eq ptr %[^,]+, @fl\.bytes\.def' "${files[@]}"; then exit 1; fi
            "$work/$mode" > "$work/got"
            diff -u "$work/expected" "$work/got"
        fi
    done
    failures "$work/normal" "$work/checked"
fi
echo 'ok   byte lookup runs, effects, rejected values, aliases, iteration versions and partial failures'
