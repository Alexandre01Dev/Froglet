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
        expected=answer('split',env)
        assert answer('alias',env)==expected,(name,v,expected)
        failures+=b'FLET9030' in expected[2]
    assert failures>0,name
PY

# These sites all stay on the ordinary path. In particular neither an
# escaped cycle nor a null dereference may be treated as a local scalar.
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
check outside 0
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
echo 'ok   local graphs, grammar lowering, aliases, escape, checked arithmetic, observers, limits and errors'
