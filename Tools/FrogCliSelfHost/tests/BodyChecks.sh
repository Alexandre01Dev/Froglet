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
fun indirect(f: fun(Int): Int, x: Any) {
    try { print(f(x)); } catch (e: Error) { print(e.code); }
}
fun invoke(f: Any) { print(f()); }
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
fun main() {
    probe("text", 300, 42);
    indirect(fun(x: Int): Int => x, "text");
    invoke(fun(): Int => 77);
}
FLET
build() {
    "$frog" build --native --release --verbose --keep-ir --chunks "$1" --entry main main.flet -o "run$1" > "$1.log"
    "./run$1" > "$1.out"
}
build 128
printf '%s\n' FLET2005 FLET2005 FLET2005 FLET2005 FLET2403 '9 42 42' FLET2005 77 > expected
diff -u expected 128.out
FROG_CHECK_KINDS=1 build 1
grep -Eq 'bodies replayed for [1-9]' 1.log
diff -u expected 1.out
build 2
grep -Eq 'bodies replayed for [1-9]' 2.log
diff -u expected 2.out
chunks=2
for damage in version odd duplicate offset opcode argument field indirect nullary; do
python3 -B - "$damage" <<'PY'
from pathlib import Path
from struct import iter_unpack
import sys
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
# Keep the checksum valid so each structural guard is tested on its own.
damage=sys.argv[1]
lines=data[:-25].splitlines(keepends=True)
if damage=='version':
    lines[0]=lines[0].replace('frog-bodies 4','frog-bodies 3',1)
else:
    count=2 if damage in ('indirect','nullary') else 14
    records=[]
    for i,line in enumerate(lines):
        fields=line.rstrip('\n').split('\t')
        if len(fields)!=count+2 or fields[0]!=str(count) or fields[-1]!='0':
            continue
        if not all(x.isdigit() for x in fields): continue
        if count==2:
            start=i-1
            while start>=0 and len(lines[start].split('\t'))==8:
                start-=1
            assert start>=0 and int(lines[start])==i-start-1
            site=lines[start+1+int(fields[1])].split('\t')
            assert site[0]=='64' and fields[2]=='1'
            if int(site[3])!=int(damage=='indirect'): continue
        records.append((i,fields))
    (i,fields),=records
    if damage=='odd': fields[0]='13'
    if damage=='duplicate': fields[3]=fields[1]
    if damage=='offset': fields[-3]='1000000'
    if damage=='opcode': fields[1]='0'
    if damage=='argument': fields[2]='2'
    if damage=='field': fields[10]='2'
    if damage in ('indirect','nullary'): fields[2]='2'
    lines[i]='\t'.join(fields)+'\n'
previous=''.join(lines)
assert previous!=data[:-25]
p.write_bytes((previous+checksum(previous)).encode())
PY
    # Vary unit size so no final executable cache can bypass the front end.
    chunks=$((chunks + 1))
    build "$chunks"
    grep -q 'bodies replayed for 0 ' "$chunks.log"
    diff -u expected "$chunks.out"
done
echo 'ok   cold, replayed, obsolete and malformed body records preserve dynamic type checks'
