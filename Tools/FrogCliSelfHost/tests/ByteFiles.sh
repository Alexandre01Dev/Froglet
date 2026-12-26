#!/usr/bin/env bash
# ByteFiles.sh <native frog> <scratch folder>
set -euo pipefail
frog=$(cd "$(dirname "$1")" && pwd)/$(basename "$1")
d=$(mktemp -d "$2/byte-files.XXXXXX")
cd "$d"
export HOME="$PWD" USERPROFILE="$PWD" NO_COLOR=1 FROG_CHECK_KINDS=0 FROG_FLETOBJ=0
unset FROGLET_MEMORY_QUOTA FROGLET_FAIL_ALLOC_AT FROGLET_FAIL_ALLOC_ONE_IN
python3 -B - <<'PY'
from pathlib import Path
Path("empty").write_bytes(b"")
Path("café 🐸.bin").write_bytes(bytes(range(256))*256)
Path("text").write_bytes("aé🐸".encode())
PY
cat > main.flet <<'FLET'
include std.fs as fs;
fun path(): String { print("once"); return "café 🐸.bin"; }
fun examine() {
    try {
        List<UInt8> a = fs.readBytes(path());
        List<UInt8> alias = a;
        fs.writeBytes("copy", a);
        List<UInt8> slice = a[1:4];
        List<UInt8> back = a[::-1];
        alias[1] = 128;
        a.add(254);
        print(a.length, alias[0], a[1], a[-1], back[0], back[-1], slice[0], slice[-1]);
        try { print(a[a.length]); } catch (e: Error) { print(e.code); }
        try { for (value in a) { alias[0] = 255; } } catch (e: Error) { print(e.code); }
        print(a[0]);
    } catch (e: Error) { print("file", e.code, e.message); }
}
examine();
print(fs.readBytes("empty").length, fromUtf8(fs.readBytes("text")));
try { print(fs.readBytes("missing").length); }
catch (e: Error) { print("missing", e.code, e.message); }
FLET
build() {
    "$frog" build --native --release --no-cache --keep-ir --chunks "$2" "$1.flet" -o "$1"
}
direct() {
    local ir=(.frog/cache/selfhost-rt/work_"$1"-*/*.ll)
    test -s "${ir[0]}" || exit 1
    grep -Fq 'call [2 x i64] @froglet_std_fs_read_bytes(' "${ir[@]}"
}
cp main.flet checked.flet
FROG_CHECK_KINDS=1 build checked 128
./checked > ref
cmp "café 🐸.bin" copy
head -5 ref > got
diff -u - got <<'OUT'
once
65537 0 128 254 255 0 1 3
FLET2501
FLET2504
255
OUT
grep -q '^0 aé🐸$' ref
grep -q '^missing FLET' ref
if direct checked; then exit 1; fi
build main 128
if [ "$(uname -sm)" = 'Darwin arm64' ]; then
    direct main
    grep -Fq 'load i8, ptr @froglet_oom_catchable' .frog/cache/selfhost-rt/work_main-*/*.ll
fi
mv copy saved
./main > got
cmp ref got
cmp "café 🐸.bin" copy
for mode in split workers memory; do
    cp main.flet "$mode.flet"
    case "$mode" in
        split) build split 1 ;;
        workers) echo 'cpuCount();' >> workers.flet; build workers 128 ;;
        memory)
            { echo 'include std.memory as memory;'; cat main.flet; echo 'memory.bytes();'; } > memory.flet
            build memory 128 ;;
    esac
    if direct "$mode"; then exit 1; fi
    "./$mode" > got
    cmp ref got
done
for quota in 131072 16777216; do
    FROGLET_MEMORY_QUOTA=$quota ./checked > ref
    FROGLET_MEMORY_QUOTA=$quota ./main > got
    cmp ref got
    if [ "$quota" = 131072 ]; then grep -q '^file FLET9030 ' got; fi
done
caught=0
for ((at=1; at<=96; at++)); do
    if FROGLET_FAIL_ALLOC_AT=$at ./checked > ref 2> ref.err && grep -q '^file FLET9030 ' ref; then
        FROGLET_FAIL_ALLOC_AT=$at ./main > got 2> got.err
        cmp ref got
        cmp ref.err got.err
        caught=$((caught+1))
        if [ "$caught" = 3 ]; then break; fi
    fi
done
test "$caught" = 3
cat > escape.flet <<'FLET'
include std.fs as fs;
fun change(data: Any, value: Int) { data[0] = value; }
fun probe() {
    List<UInt8> data = fs.readBytes("text");
    Any other = data;
    for (x in [-1, 256]) {
        change(other, x);
        print(other[0]);
        try { fs.writeBytes("bad", data); } catch (e: Error) { print(e.code); }
    }
}
probe();
FLET
build escape 128
if direct escape; then exit 1; fi
./escape > got
printf '%s\n' -1 FLET3002 256 FLET3002 > ref
cmp ref got
test ! -e bad
cat > project.pad <<'PAD'
project grant {
    include std
    capability fs-read "allowed"
}
PAD
mkdir allowed
cp text allowed/text
cat > grant.flet <<'FLET'
include std.fs as fs;
print(fs.readBytes("allowed/text").length);
try { print(fs.readBytes("text").length); }
catch (e: Error) { print(e.code, e.message); }
FLET
build grant 128
if direct grant; then exit 1; fi
./grant > got
grep -qx '7' got
grep -q '^FLET3006 .*text.*outside the folders granted to read.*capability fs-read.*project.pad' got
echo 'ok   file bytes, slices, mutations, errors, grants, quotas and failure injection'
