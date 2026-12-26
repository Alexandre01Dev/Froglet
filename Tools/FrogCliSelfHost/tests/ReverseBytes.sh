#!/usr/bin/env bash
# ReverseBytes.sh <native frog> <scratch folder>
# --source prints the probe. --exe FILE IR tests an existing build.
set -euo pipefail

program() {
cat <<'FLET'
extern "c" fun receive(fd: Int32, data: List<UInt8>): Int as "read"

fun buffer(size: Int): List<UInt8> {
    List<UInt8> data = [];
    data.resize(size, 0);
    receive(-1, data);
    for (k in 0..size) {
        UInt8 value = (k * 73 + 255) % 256;
        data[k] = value;
    }
    return data;
}
fun transfer(src: List<UInt8>, dst: List<UInt8>, end: Int, start: Int, limit: Int) {
    Int j = end;
    Int i = start;
    while (i < limit) {
        j -= 1;
        dst[i] = src[j];
        i += 1;
    }
    print(i, j);
}
fun trial(src: List<UInt8>, dst: List<UInt8>, end: Int, start: Int, limit: Int) {
    List<UInt8> alias = dst;
    try { transfer(src, dst, end, start, limit); }
    catch (e: Error) { print(e.code); }
    for (x in alias) { print(x); }
}
fun movingBound(src: List<UInt8>, dst: List<UInt8>) {
    Int j = src.length;
    Int i = 0;
    while (i < j) {
        j -= 1;
        dst[i] = src[j];
        i += 1;
    }
    print(i, j, dst[i - 1], dst[i]);
}
fun groups(src: List<UInt8>, dst: List<UInt8>, width: Int) {
    Int j = src.length;
    Int i = 0;
    while (j > 0) {
        Int count = if (j < width) j else width;
        Int limit = i + count;
        while (i < limit) {
            j -= 1;
            dst[i] = src[j];
            i += 1;
        }
        print(i, j, dst[i - 1]);
    }
}
fun probe() {
    List<UInt8> src = buffer(81);
    for (size in [0, 1, 15, 16, 17, 31, 32, 33, 47, 64, 75]) {
        trial(src, buffer(size + 6), 79, 3, size + 3);
    }
    List<UInt8> same = buffer(48);
    trial(same, same, 41, 5, 43);
    List<UInt8> tagged = [0, 1, 255, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18];
    trial(tagged, buffer(23), 19, 2, 21);
    trial(src, tagged, 29, 0, 19);
    trial(src, buffer(29), 19, -2, 17);
    trial(src, buffer(29), 5, 1, 24);
    trial(src, buffer(17), 80, 2, 26);
    trial(buffer(11), buffer(23), 6, 0, 22);
    trial(src, buffer(5), 82, 0, 21);
    trial(src, buffer(5), -9223372036854775807 - 1, 0, 23);
    trial(src, buffer(5), 81, 0, 9223372036854775807);
    trial(src, buffer(0), -1, 4, 2);
    List<UInt8> dst = buffer(81);
    List<UInt8> alias = dst;
    try { for (x in alias) { transfer(src, dst, 74, 3, 32); } }
    catch (e: Error) { print(e.code); }
    for (x in src) {
        if (x == 255) { transfer(src, dst, 39, 7, 38); }
    }
    movingBound(src, dst);
    groups(src, dst, 23);
}
probe();
FLET
}

if [ "$1" = --source ]; then program; exit 0; fi
case "$(uname -s)" in
    Darwin|Linux) ;;
    *) echo 'skip  reverse byte copies need POSIX read'; exit 0 ;;
esac
unset FROGLET_MEMORY_QUOTA FROGLET_FAIL_ALLOC_AT FROGLET_FAIL_ALLOC_ONE_IN FROG_CHECK_KINDS
if [ "$1" = --exe ]; then
    work=$(mktemp -d "${TMPDIR:-/tmp}/reverse.XXXXXX")
    exe=$2
    ir=$3
else
    work=$(mktemp -d "$2/reverse.XXXXXX")
    export HOME="$work" USERPROFILE="$work"
    program > "$work/reverse.flet"
    exe="$work/reverse"
    "$1" build --native --no-cache --release --keep-ir --chunks 128 "$work/reverse.flet" -o "$exe"
    files=("$work"/.frog/cache/selfhost-rt/work_reverse-*/module.ll)
    ir=${files[0]}
fi

python3 -I - > "$work/expected" <<'PY'
def buffer(size):
    return [(k * 73 + 255) % 256 for k in range(size)]

def trial(src, dst, j, i, limit):
    try:
        while i < limit:
            j -= 1
            if j < -(2**63):
                raise OverflowError
            dst[i] = src[j]
            i += 1
        print(i, j)
    except OverflowError:
        print("FLET2003")
    except IndexError:
        print("FLET2501")
    for x in dst:
        print(x)

src = buffer(81)
for size in [0, 1, 15, 16, 17, 31, 32, 33, 47, 64, 75]:
    trial(src, buffer(size + 6), 79, 3, size + 3)
same = buffer(48)
trial(same, same, 41, 5, 43)
tagged = list(range(19))
tagged[2] = 255
trial(tagged, buffer(23), 19, 2, 21)
trial(src, tagged, 29, 0, 19)
trial(src, buffer(29), 19, -2, 17)
trial(src, buffer(29), 5, 1, 24)
trial(src, buffer(17), 80, 2, 26)
trial(buffer(11), buffer(23), 6, 0, 22)
trial(src, buffer(5), 82, 0, 21)
trial(src, buffer(5), -(2**63), 0, 23)
trial(src, buffer(5), 81, 0, 2**63 - 1)
trial(src, buffer(0), -1, 4, 2)
print(32, 45)
print("FLET2504")
print(38, 8)
print(41, 40, src[40], src[41])
for i in [23, 46, 69, 81]:
    print(i, len(src) - i, src[-i])
PY
"$exe" > "$work/got"
diff -u "$work/expected" "$work/got"
FROGLET_MEMORY_QUOTA=16777216 "$exe" > "$work/quota"
cmp "$work/got" "$work/quota"
FROGLET_FAIL_ALLOC_AT=1000000 "$exe" > "$work/injection"
cmp "$work/got" "$work/injection"
grep -q 'store ptr @fl.bytes.def,' "$ir"
test "$(grep -c '^reverse_bytes_' "$ir")" = 2
echo 'ok   reverse byte copies, bounds, aliasing, tagged lists, quotas, partial writes and iteration versions'
