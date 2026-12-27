#!/usr/bin/env bash
# Utf8Bytes.sh <native frog> <scratch folder>
set -euo pipefail
frog=$(cd "$(dirname "$1")" && pwd)/$(basename "$1")
d=$(mktemp -d "$2/utf8-bytes.XXXXXX")
cd "$d"
export HOME="$PWD" USERPROFILE="$PWD" NO_COLOR=1 FROG_CHECK_KINDS=0 FROG_FLETOBJ=0
unset FROGLET_MEMORY_QUOTA FROGLET_FAIL_ALLOC_AT FROGLET_FAIL_ALLOC_ONE_IN
cat > main.flet <<'FLET'
fun inspect(text: String) {
    List<UInt8> data = toUtf8(text);
    Int sum = 0;
    for (i in 0..data.length) { sum = (sum * 257 + data[i]) % 1000000007; }
    print(data.length, sum);
}
fun all() {
    List<UInt8> zero = [0];
    String face = "🐸";
    String high = face.substring(0, 1);
    String low = face.substring(1);
    for (s in ["", "A", "é", "ÿ", "Ā", "߿", "ࠀ", "퟿", "", "￿", "𐀀", "􏿿", face,
            high, low, high + high + low, low + high, high + "A" + low, "a" + fromUtf8(zero) + "b"]) {
        inspect(s);
        for (n in [15, 16, 17, 71, 72, 73, 255, 256, 65535, 65536, 65537]) { inspect("x".repeat(n) + s); }
    }
}
fun once(): String { print("once"); return "abé🐸"; }
fun mutate() {
    List<UInt8> data = toUtf8(once());
    List<UInt8> alias = data;
    List<UInt8> part = data[1:4];
    List<UInt8> back = data[::-1];
    alias[0] = 255;
    data.add(128);
    print(alias.length, data[0], alias[-1], part[0], part[-1], back[0], back[-1]);
    try { print(data[data.length]); } catch (e: Error) { print(e.code); }
    try { for (value in data) { alias[0] = 0; } } catch (e: Error) { print(e.code); }
    print(data[0]);
}
all();
mutate();
print(fromUtf8(toUtf8("café 🐸")));
FLET
python3 -B - <<'PY' > want
for s in ["", "A", "é", "ÿ", "Ā", "\u07ff", "\u0800", "\ud7ff", "\ue000", "\uffff",
          "\U00010000", "\U0010ffff", "🐸", "�", "�", "�🐸", "��", "�A�", "a\0b"]:
    for n in (0,15,16,17,71,72,73,255,256,65535,65536,65537):
        data=("x"*n+s).encode()
        h=0
        for b in data:
            h=(h*257+b)%1000000007
        print(len(data),h)
print("once\n9 255 128 98 169 184 97\nFLET2501\nFLET2504\n0\ncafé 🐸")
PY
build() {
    "$frog" build --native --release --no-cache --keep-ir --chunks "$2" "$1.flet" -o "$1"
}
direct() {
    local ir=(.frog/cache/selfhost-rt/work_"$1"-*/*.ll)
    test -s "${ir[0]}" || exit 1
    grep -Fq 'call void @fl.encode.utf8(' "${ir[@]}"
}
for mode in checked main workers split memory; do
    if [ "$mode" != main ]; then cp main.flet "$mode.flet"; fi
    case "$mode" in
        checked) FROG_CHECK_KINDS=1 build checked 128 ;;
        main) build main 128 ;;
        workers) echo 'cpuCount();' >> workers.flet; build workers 128 ;;
        split) build split 1 ;;
        memory)
            { echo 'include std.memory as memory;'; cat main.flet; echo 'memory.bytes();'; } > memory.flet
            build memory 128 ;;
    esac
    "./$mode" > got
    diff -u want got
    if [ "$mode" = main ] && [ "$(uname -sm)" = 'Darwin arm64' ]; then
        direct main
        grep -Fq 'load i8, ptr @froglet_oom_catchable' .frog/cache/selfhost-rt/work_main-*/*.ll
    elif direct "$mode"; then exit 1; fi
done
cat > escape.flet <<'FLET'
fun change(data: Any, x: Int) { data[0] = x; }
fun probe() {
    List<UInt8> bytes = toUtf8("ab");
    Any alias = bytes;
    for (value in [-1, 256]) { change(alias, value); print(alias[0]); }
}
fun choose(a: Bool) {
    List<UInt8> x = if (a) toUtf8("A") else toUtf8("B");
    print(x[0]);
}
probe();
choose(true);
choose(false);
FLET
build escape 128
if direct escape; then exit 1; fi
./escape > got
printf '%s\n' -1 256 65 66 > ref
cmp ref got
cat > limited.flet <<'FLET'
fun show(text: String) {
    try {
        List<UInt8> data = toUtf8(text);
        print(data.length, data[0], data[-1]);
    } catch (e: Error) { print("encoding", e.code, e.message); }
}
show("x".repeat(65536));
FLET
cp limited.flet reference.flet
FROG_CHECK_KINDS=1 build reference 128
build limited 128
if [ "$(uname -sm)" = 'Darwin arm64' ]; then direct limited; fi
for quota in 262144 1258291 16777216; do
    FROGLET_MEMORY_QUOTA=$quota ./reference > ref
    FROGLET_MEMORY_QUOTA=$quota ./limited > got
    cmp ref got
    if [ "$quota" = 262144 ]; then grep -q '^encoding FLET9030 ' got; fi
done
caught=0
for ((at=1; at<=96; at++)); do
    if FROGLET_FAIL_ALLOC_AT=$at ./reference > ref 2> ref.err && grep -q '^encoding FLET9030 ' ref; then
        FROGLET_FAIL_ALLOC_AT=$at ./limited > got 2> got.err
        cmp ref got
        cmp ref.err got.err
        caught=$((caught+1))
        if [ "$caught" = 2 ]; then break; fi
    fi
done
test "$caught" = 2
echo 'ok   228 UTF-8 byte sequences, aliases, joined sites, slices, quotas and both allocation failures'
