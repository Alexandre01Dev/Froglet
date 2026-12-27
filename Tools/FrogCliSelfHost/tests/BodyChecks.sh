#!/usr/bin/env bash
# BodyChecks.sh <native frog> <scratch folder> [--bytecode-only]
# Replay must preserve lambda signatures, Any argument checks and field assignments.
set -euo pipefail
frog=$(cd "$(dirname "$1")" && pwd)/$(basename "$1")
d=$(mktemp -d "$2/body-checks.XXXXXX")
cd "$d"
export HOME="$PWD" USERPROFILE="$PWD" FROG_FLETOBJ=0 NO_COLOR=1
unset FROG_NO_CACHE FROG_CHECK_NATIVE_MODULE FROG_CHECK_KINDS

# Give the bytecode probes their own body cache. Stable can be replayed even
# when another module queues a check while compiling a nested closure.
(
    mkdir signatures
    cd signatures
    export HOME="$PWD" USERPROFILE="$PWD"
    cat > Stable.flet <<'FLET'
export fun twice(f: fun(Int): Int, x: Int): Int { return f(f(x)); }
FLET
    cat > main.flet <<'FLET'
import Returned.{make};
import Passed.{apply};
import Nested.{nested};
print(make()(), apply(), nested());
FLET
    sources() {
        cat > Returned.flet <<FLET
export fun make(): fun(): Int {
    var n = 6;
    return $1 { n += 1; return n; };
}
FLET
        cat > Passed.flet <<FLET
import Stable.{twice};
export fun apply(): Int { return twice($2 x * 3, 2); }
FLET
        cat > Nested.flet <<FLET
import Stable.{twice};
export fun nested(): Int {
    var callback = fun(): Int { return twice($2 x + 1, 2); };
    return callback();
}
FLET
    }
    bytecode() {
        local mode=$1 status=0
        shift
        # --warnings bypasses the artifact cache but still replays bodies.
        "$frog" build --bytecode --warnings --verbose "$@" main.flet -o "$mode.fletbc" > "$mode.log" 2>&1 || status=$?
        echo "$status" > "$mode.status"
    }
    sources '() ->' 'x ->'
    bytecode cold
    bytecode warm
    bytecode uncached --no-cache

    # Only the bodies changed. Stable must still be reusable after the edit
    # and on the next build with the same, now valid signatures.
    sources 'fun(): Int' 'fun(x: Int): Int =>'
    bytecode typed
    bytecode typed_warm
    bytecode fresh --no-cache
    for mode in typed typed_warm fresh; do
        if [[ $(cat "$mode.status") != 0 ]]; then
            cat "$mode.log" >&2
            exit 1
        fi
    done
    for mode in typed typed_warm; do
        grep -Eq 'bodies replayed for [1-9]' "$mode.log"
        cmp "$mode.fletbc" fresh.fletbc
    done

    for mode in cold uncached warm; do
        if [[ $(cat "$mode.status") != 1 || -e "$mode.fletbc" ]]; then
            echo "Expected $mode to reject the lambda signatures" >&2
            cat "$mode.log" >&2
            exit 1
        fi
        grep -E '^error FLET|^  --> ' "$mode.log" > "$mode.errors"
    done
    [[ $(grep -c '^error FLET2005:' cold.errors) == 2 ]]
    [[ $(grep -c '^error FLET2006:' cold.errors) == 1 ]]
    for file in Returned Passed Nested; do grep -Fq "$file.flet:" cold.errors; done
    diff -u cold.errors warm.errors
    diff -u cold.errors uncached.errors
    echo 'ok   cold, replayed and uncached bytecode builds agree on lambda signatures'
)
if [[ ${3:-} == --bytecode-only ]]; then exit 0; fi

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
