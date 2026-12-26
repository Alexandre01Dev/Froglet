#!/usr/bin/env bash
# BodyChecks.sh <native frog> <scratch folder>
# A replayed function must still check Any arguments and field assignments.
set -euo pipefail
frog=$(cd "$(dirname "$1")" && pwd)/$(basename "$1")
d=$(mktemp -d "$2/body-checks.XXXXXX")
cd "$d"
export HOME="$PWD" USERPROFILE="$PWD" FROG_FLETOBJ=0 NO_COLOR=1
unset FROG_NO_CACHE FROG_CHECK_NATIVE_MODULE FROG_CHECK_KINDS
cat > main.flet <<'FLET'
class Box {
    var value: Int = 9;
    var real: Float = 0.5;
    fun take(unused: Int): Int { return this.value; }
}
fun narrow(a: Int8): Int { return a; }
fun first(a: Int, b: Int): Int { return a; }
fun last(a: Int, b: Int): Int { return b; }
fun probe(wrong: Any, wide: Any, good: Any) {
    Box b = Box();
    try { print(narrow(wide)); } catch (e: Error) { print(e.code); }
    try { print(first(7, wrong)); } catch (e: Error) { print(e.code); }
    try { print(last(wrong, good)); } catch (e: Error) { print(e.code); }
    try { print(b.take(wrong)); } catch (e: Error) { print(e.code); }
    try { b.value = wrong; } catch (e: Error) { print(e.code); }
    b.real = good;
    print(b.value, b.real, first(good, good));
}
fun main() { probe("text", 300, 42); }
FLET
build() {
    "$frog" build --native --release --verbose --keep-ir --chunks "$1" --entry main main.flet -o "run$1" > "$1.log"
    "./run$1" > "$1.out"
}
build 128
printf '%s\n' FLET2005 FLET2005 FLET2005 FLET2005 FLET2403 '9 42 42' > expected
diff -u expected 128.out
FROG_CHECK_KINDS=1 build 1
grep -Eq 'bodies replayed for [1-9]' 1.log
diff -u expected 1.out
build 2
grep -Eq 'bodies replayed for [1-9]' 2.log
diff -u expected 2.out
python3 -B - <<'PY'
from pathlib import Path
from struct import iter_unpack
def checksum(text):
    a=b=c=0
    for (v,) in iter_unpack('<H',text.encode('utf-16le')):
        a=(a*131+v+1)%2147483629
        b=(b*65599+v+1)%2147483587
        c=(c*1000003+v+1)%2147483549
    return f'{a:08x}{b:08x}{c:08x}\n'
files=list(Path('.frog/cache/frontend').rglob('*.bodies'))
assert len(files)==1, files
p=files[0]
data=p.read_bytes().decode()
assert data.startswith('frog-bodies 4') and checksum(data[:-25])==data[-25:]
# Keep the checksum valid so the version guard itself has to reject this.
previous=data[:-25].replace('frog-bodies 4','frog-bodies 3',1)
p.write_bytes((previous+checksum(previous)).encode())
PY
build 3
grep -q 'bodies replayed for 0 ' 3.log
diff -u expected 3.out
echo 'ok   cold, replayed and obsolete body records preserve dynamic type checks'
