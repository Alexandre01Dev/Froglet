#!/usr/bin/env bash
# LocalGraphs.sh <native frog> <scratch folder>
set -euo pipefail
frog=$(cd "$(dirname "$1")" && pwd)/$(basename "$1")
root=$(cd "$(dirname "$0")/../../.." && pwd)
d=$(mktemp -d "$2/graphs.XXXXXX")
export HOME="$d" USERPROFILE="$d" FROG_REPO_ROOT="$root" NO_COLOR=1
export FROG_CHECK_NATIVE_MODULE=1 FROG_CHECK_KINDS=0 FROG_FLETOBJ=0
unset FROGLET_GC_THRESHOLD FROG_RUNTIME_GC_THRESHOLD

build() {
    "$frog" build --native --release --keep-ir --chunks "${3:-128}" "$1" -o "$d/$2"
}

# Require a real fast path and the original allocation path under a quota.
check() {
    python3 - "$d" "$@" <<'PY'
from pathlib import Path
import re,sys
d,name,n=sys.argv[1:]
ir,=Path(d).glob('.frog/cache/selfhost-rt/work_'+name+'-*/module.ll')
t=ir.read_text()
fast=re.findall(r'^define [^\n]*i64 @flcall_flet_fn_\d+\([^\n]*\n(.*?)^}',t,re.M|re.S)
slow=re.findall(r'^define [^\n]*i64 @flcall_\.limited\.flet_fn_\d+\([^\n]*\n(.*?)^}',t,re.M|re.S)
guarded=[s for s in fast if 'label %unlimited' in s]
assert len(guarded)==len(slow)==int(n),(name,len(guarded),len(slow))
for body in guarded:
    assert '@froglet_oom_catchable' in body and '@froglet_world_current()' in body
    assert '@fletllvm_new_object' not in body and '@fl_drop' not in body
for body in slow:
    assert '@fletllvm_new_object' in body
if not int(n): assert 'call i64 @fletllvm_new_object' in t
PY
}

source="$root/Examples/modular/links/demo.links"
"$frog" check --no-fix "$source"
"$frog" lower "$source" > "$d/lowered.flet"
build "$source" links
check links 2
build "$d/lowered.flet" lowered
check lowered 2
printf '42\n31\n' > "$d/want"
for case in links lowered; do
    "$d/$case" > "$d/output"
    cmp "$d/want" "$d/output"
done

cat > "$d/alias.flet" <<'FLET'
class Cell {
    var mark: Int = 6;
    var link: Cell? = null;
    var back: Cell? = null;
}
fun rewired(n: Int, extra: Int): Int {
    var a = Cell();
    var b = Cell();
    a.link = b;
    b.back = a;
    var other = b;
    other.back = null;
    var c = Cell();
    c.mark = n * 3 - extra;
    other.back = c;
    b = a;
    return (((b.link as Cell).back as Cell).mark + b.mark);
}
fun self(n: Int): Int {
    var a = Cell();
    a.mark = n;
    a.link = a;
    return (a.link as Cell).mark;
}
for (i in 0..5) { print(rewired(i, 2), self(i)); }
FLET
printf '4 0\n7 1\n10 2\n13 3\n16 4\n' > "$d/want"
build "$d/alias.flet" alias
check alias 2
FROGLET_GC_THRESHOLD=1 "$d/alias" > "$d/output"
cmp "$d/want" "$d/output"
FROG_CHECK_KINDS=1 build "$d/alias.flet" checked
check alias 0
build "$d/alias.flet" split 1
"$frog" build --native --release --gc reference --chunks 1 "$d/alias.flet" -o "$d/normal"
for case in checked split; do
    "$d/$case" > "$d/output"
    cmp "$d/want" "$d/output"
done
python3 - "$d" <<'PY'
import os,subprocess,sys
from pathlib import Path
def answer(case,env):
    p=subprocess.run([Path(sys.argv[1])/case],env=env,capture_output=True)
    assert p.returncode>=0
    return p.returncode,p.stdout,p.stderr
for name,values in [('FROGLET_FAIL_ALLOC_AT',range(1,33)),
                    ('FROGLET_MEMORY_QUOTA',[32,64,96,128,192,256,512,1024,4096])]:
    failures=0
    for v in values:
        env=dict(os.environ,**{name:str(v)})
        expected=answer('normal',env)
        assert answer('split',env)==expected,(name,v,expected)
        assert answer('alias',env)==expected,(name,v,expected)
        failures+=b'FLET9030' in expected[2]
    assert failures>0,name
PY

# Only the last function has two closed paths. The escaped cycle,
# captured graph and dynamic type check must use the ordinary path.
cat > "$d/outside.flet" <<'FLET'
class Item { var n: Int = 0; var next: Item? = null; }
fun escape(n: Int): Item {
    var a = Item(); var b = Item();
    a.n = n; a.next = b; b.next = a;
    return b;
}
fun capture(n: Int): fun(): Int {
    var a = Item(); a.next = a; a.n = n;
    return fun(): Int => (a.next as Item).n;
}
fun dynamic(n: Any): Int {
    var a = Item(); a.next = a; a.n = n;
    return (a.next as Item).n;
}
fun conditional(n: Int): Int {
    var a = Item(); a.next = a;
    if (n > 0) { a.n = n; }
    return (a.next as Item).n;
}
var kept = escape(17);
var read = capture(23);
print((kept.next as Item).n, read(), dynamic(7), conditional(5), conditional(0));
FLET
build "$d/outside.flet" outside
check outside 1
test "$(FROGLET_GC_THRESHOLD=1 "$d/outside")" = '17 23 7 5 0'

{ echo 'import std.memory as memory;'; cat "$d/lowered.flet"; echo 'print(memory.collect() > 0);'; } > "$d/observed.flet"
build "$d/observed.flet" observed
check observed 0
test "$("$d/observed")" = $'42\n31\ntrue'

cat > "$d/error.flet" <<'FLET'
class Item { var n: Int = 0; var next: Item? = null; }
fun hidden(n: Int): Int {
    var a = Item(); a.next = a;
    a.n = n + 1; a.n = 3;
    return (a.next as Item).n;
}
print(hidden(9223372036854775807));
FLET
build "$d/error.flet" error
check error 1
if "$d/error" > "$d/out" 2> "$d/err"; then exit 1; fi
test ! -s "$d/out"
grep -q FLET2003 "$d/err"
sed '/^print(hidden/d' "$d/error.flet" > "$d/handled.flet"
cat >> "$d/handled.flet" <<'FLET'
fun cleared(n: Int): Int {
    var a = Item(); a.next = a; a.next = null;
    return (a.next as Item).n;
}
try { print(hidden(9223372036854775807)); } catch (e: Error) { print(e.code); } finally { print("finally"); }
try { print(cleared(9)); } catch (e: Error) { print(e.code); }
FLET
build "$d/handled.flet" handled
check handled 0
test "$("$d/handled")" = $'FLET2003\nfinally\nFLET2012'

# The runtime interprets a name like Number before class-name equality.
cat > "$d/cast.flet" <<'FLET'
class Number { var peer: Number? = null; }
fun probe(): Int {
    var a = Number();
    var temp = 0;
    temp = a;
    var b = temp as Number;
    a.peer = b;
    return 17;
}
print(probe());
FLET
cat > "$d/typed.flet" <<'FLET'
class Number { var peer: Number? = null; }
fun probe(x: Int): Int {
    Number a = Number();
    a.peer = a;
    return x + 1;
}
print(probe(9223372036854775807));
FLET
for case in cast typed; do
    build "$d/$case.flet" "$case"
    check "$case" 0
    if "$d/$case" > "$d/out" 2> "$d/err"; then exit 1; fi
    test ! -s "$d/out"
    if [ "$case" = cast ]; then grep -q FLET2012 "$d/err"; else grep -q FLET2005 "$d/err"; fi
done

# Reference and static must not share a build cache entry. Both produce
# the same values. A retained result at even one other site defeats proof.
graphs="$root/Docs/benchmarks/graphs"
cp "$graphs/local.flet" "$d/pair.flet"
for case in reference static; do
    "$frog" build --native --gc "$case" --release --keep-ir "$d/pair.flet" -o "$d/$case"
    test "$("$d/$case")" = '1074203578281370'
    python3 - "$d" "$case" <<'PY'
from pathlib import Path
import re,sys
ir,=Path(sys.argv[1]).glob('.frog/cache/selfhost-rt/work_pair-*/module.ll')
t=ir.read_text()
fast=re.search(r'^define [^\n]*i64 @flcall_flet_fn_1\([^\n]*\n(.*?)^}',t,re.M|re.S)[1]
assert ('@flcall_flet_fn_0(' in fast)==(sys.argv[2]=='reference')
assert ('label %unlimited' in fast)==(sys.argv[2]=='static')
PY
done
# Two separate reads in one expression share the quota guard.
sed '/^fun run(/,$d' "$d/pair.flet" > "$d/twice.flet"
cat >> "$d/twice.flet" <<'FLET'
fun twice(n: Int): Int {
    return pair(n, 6).value + (pair(n + 1, 7).next as Vertex).value;
}
print(twice(27));
FLET
for mode in static reference; do
    "$frog" build --native --gc "$mode" --release --keep-ir "$d/twice.flet" -o "$d/twice-$mode"
    test "$("$d/twice-$mode")" = 34
done
python3 - "$d" <<'PY'
import os,subprocess,sys
from pathlib import Path
def answer(mode,v):
    p=subprocess.run([Path(sys.argv[1])/('twice-'+mode)],env=dict(os.environ,FROGLET_FAIL_ALLOC_AT=str(v)),capture_output=True)
    assert p.returncode>=0
    return p.returncode,p.stdout,p.stderr
failures=0
for i in range(1,33):
    ref=answer('reference',i)
    assert ref==answer('static',i),i
    failures+=b'FLET9030' in ref[2]
assert failures>0
PY
# Two instances of one factory must get disjoint identities. Rewriting
# through a saved alias must affect all subsequent reads of that object.
sed '/^fun run(/,$d' "$d/pair.flet" > "$d/composed.flet"
cat >> "$d/composed.flet" <<'FLET'
fun combine(n: Int): Int {
    var r = pair(n, 6);
    var saved = r;
    var s = pair(n + 1, 7);
    saved.next = s;
    return ((r.next as Vertex).next as Vertex).value + s.value + saved.value;
}
fun swap(n: Int): Int {
    var a = pair(3, n);
    var old = a;
    a = pair(4, (a.next as Vertex).value);
    old.value = 11;
    return (old.next as Vertex).value + a.value + old.value;
}
for (i in 0..257) { print(combine(i), swap(i)); }
FLET
for mode in reference auto static; do
    "$frog" build --native --gc "$mode" --release --keep-ir "$d/composed.flet" -o "$d/compose-$mode"
    "$d/compose-$mode" > "$d/out-$mode"
done
python3 - "$d" <<'PY'
import os,re,subprocess,sys
from pathlib import Path
d=Path(sys.argv[1])
want=''.join(f'{i+14} 17\n' for i in range(257))
for mode in ('reference','auto','static'):
    assert (d/('out-'+mode)).read_text()==want,mode
ir,=d.glob('.frog/cache/selfhost-rt/work_composed-*/module.ll')
t=ir.read_text()
for i in [1,2]:
    for prefix,count in [('',0),('.limited.',2)]:
        body=re.search(r'^define [^\n]*i64 @flcall_'+re.escape(prefix)+rf'flet_fn_{i}\([^\n]*\n(.*?)^}}',t,re.M|re.S)[1]
        assert body.count('@flcall_flet_fn_0(')==count,(i,prefix,body)
def answer(mode):
    p=subprocess.run([d/('compose-'+mode)],env=env,capture_output=True)
    assert p.returncode>=0
    return p.returncode,p.stdout,p.stderr
for key,values in [('FROGLET_MEMORY_QUOTA',[32,64,96,128,256,512,1024,4096]),
                   ('FROGLET_FAIL_ALLOC_AT',range(1,33))]:
    failed=0
    for value in values:
        env=dict(os.environ,**{key:str(value)})
        expected=answer('reference')
        assert answer('static')==expected,(key,value)
        failed+=b'FLET9030' in expected[2]
    assert failed>0
PY
sed '/^fun swap(/,$d' "$d/composed.flet" > "$d/composed-error.flet"
echo 'print(combine(9223372036854775807));' >> "$d/composed-error.flet"
for mode in reference static; do
    "$frog" build --native --gc "$mode" --release "$d/composed-error.flet" -o "$d/overflow-$mode"
    if "$d/overflow-$mode" > "$d/out-$mode" 2> "$d/err-$mode"; then exit 1; fi
    test ! -s "$d/out-$mode"
    grep -q FLET2003 "$d/err-$mode"
done
cmp "$d/err-reference" "$d/err-static"
"$frog" build --native --gc static "$source" -o "$d/proved"
test "$("$d/proved")" = $'42\n31'
cp "$d/pair.flet" "$d/kept.flet"
echo 'var kept = pair(7, 9); print(kept.value);' >> "$d/kept.flet"
for name in kept outside observed typed cast; do
    if "$frog" build --native --gc static "$d/$name.flet" -o "$d/refused" 2>"$d/problem"; then exit 1; fi
    grep -q -- '--gc static' "$d/problem"
    test ! -f "$d/refused"
done
"$frog" build --native --clang --gc static --chunks 1 "$d/pair.flet" -o "$d/split-pair"
test "$("$d/split-pair")" = '1074203578281370'
if "$frog" build --native --clang --gc static --chunks 1 "$d/kept.flet" -o "$d/refused" 2>"$d/problem"; then exit 1; fi
grep -q -- '--gc static' "$d/problem"
test ! -f "$d/refused"
for args in '--native --gc off' '--native --gc auto --gc static' '--bytecode --gc static'; do
    if "$frog" build $args "$d/pair.flet" -o "$d/refused" 2>"$d/problem"; then exit 1; fi
    grep -q -- '--gc' "$d/problem"
done
"$frog" build --native --gc auto "$d/kept.flet" -o "$d/retained"
test "$("$d/retained")" = $'1074203578281370\n9'
for name in shared single; do
    build "$graphs/$name.flet" "$name"
    test "$("$d/$name")" = '35314902551300'
done
sed '/^class Node/,$d' "$graphs/single.flet" > "$d/withdraw.flet"
cat "$root/Tools/FrogCliSelfHost/tests/graph_withdraw.flet" >> "$d/withdraw.flet"
build "$d/withdraw.flet" withdraw
test "$("$d/withdraw")" = 'ok'
echo 'ok   local graphs, grammar lowering, aliases, escape, checked arithmetic, observers, limits and errors'
