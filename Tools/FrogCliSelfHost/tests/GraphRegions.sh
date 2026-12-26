#!/usr/bin/env bash
# GraphRegions.sh <native frog> <scratch folder>
set -euo pipefail
frog=$(cd "$(dirname "$1")" && pwd)/$(basename "$1")
root=$(cd "$(dirname "$0")/../../.." && pwd)
d=$(mktemp -d "$2/regions.XXXXXX")
export HOME="$d" USERPROFILE="$d" FROG_REPO_ROOT="$root" NO_COLOR=1
export FROG_CHECK_NATIVE_MODULE=1 FROG_CHECK_KINDS=0 FROG_FLETOBJ=0
unset FROGLET_GC_THRESHOLD FROG_RUNTIME_GC_THRESHOLD
python3 - "$frog" "$root" "$d" <<'PY'
from pathlib import Path
import os,subprocess,sys
frog,repo,d=map(Path,sys.argv[1:])
def build(name,src,mode='auto',checked=False):
    p=d/(name+'.flet')
    p.write_text(src)
    exe=d/(name+'-'+mode+('-checked' if checked else ''))
    subprocess.run([frog,'build','--native','--release','--gc',mode,'--keep-ir','--chunks','128',p,'-o',exe],
                   env=dict(os.environ,FROG_CHECK_KINDS=str(int(checked))),check=True)
    ll,=d.glob('.frog/cache/selfhost-rt/work_'+name+'-*/module.ll')
    return exe,ll.read_text()
def run(exe,**options):
    p=subprocess.run([exe],env=dict(os.environ,**options),capture_output=True,timeout=30)
    assert p.returncode>=0,(exe,p)
    return p.returncode,p.stdout,p.stderr
def compare(name,src,fast,expected=None,error=None):
    ref,slow=build(name,src,'reference')
    opt,ir=build(name,src)
    assert '%region.field.' not in slow
    assert ('%region.field.' in ir)==fast,name
    if fast:
        assert '@flcall_.limited.' in ir and 'label %limited' in ir
    result=run(ref)
    assert result==run(opt),(name,result,run(opt))
    if expected is not None:assert result==(0,expected,b''),(name,result)
    if error is not None:assert result[0] and error in result[2],result
    return ref,opt
shared=(repo/'Docs/benchmarks/graphs/shared.flet').read_text()
compare('shared',shared,True,b'35314902551300\n')
base='''class Point {
    var mark: Int = 13;
    var sibling: Point? = null;
    var parent: Point? = null;
}
fun visit(turns: Int, x: Int, y: Int, z: Int): Int {
    List<Point?> table = [];
    for (i in 0..SIZE) { table.add(null); }
    Int sum = 0;
    for (t in 0..turns) {
        for (i in 0..SIZE) {
            var fresh = Point();
            fresh.mark = i + t * 10;
            table[i] = fresh;
        }
        for (i in 0..SIZE) {
            var item = table[i] as Point;
            item.sibling = table[(i + 1) % SIZE];
            item.parent = table[i];
        }
        var a = table[x] as Point;
        var b = table[y] as Point;
        var c = table[z] as Point;
        a.sibling = b;
        b.sibling = c;
        for (i in 0..SIZE) { table[i] = null; }
        sum += (a.sibling as Point).mark;
        c.mark = 51;
        a.sibling = a;
        sum += ((b.sibling as Point).parent as Point).mark;
    }
    return sum;
}
'''
def case(n):
    calls=[]; out=[]
    for turns in (0,1,3):
        for x in range(n):
            for y in range(n):
                for z in range(n):
                    calls.append(f'print(visit({turns}, {x}, {y}, {z}));')
                    total=0
                    for t in range(turns):
                        marks=[10*t+i for i in range(n)]
                        edges=[(i+1)%n for i in range(n)]
                        edges[x]=y;edges[y]=z
                        total+=marks[edges[x]]
                        marks[z]=51;edges[x]=x
                        total+=marks[edges[y]]
                    out.append(f'{total}\n')
    return base.replace('SIZE',str(n))+'\n'.join(calls),''.join(out).encode()
for n in [1,2,3,5]:
    src,want=case(n)
    ref,opt=compare('batch'+str(n),src,True,want)
    if n==3:
        chk,ir=build('checked',src,checked=True)
        assert '%region.field.' not in ir and run(chk)==run(ref)
        for key,vals in [('FROGLET_MEMORY_QUOTA',[32,64,96,128,256,512,1024,4096]),
                         ('FROGLET_FAIL_ALLOC_AT',range(1,33))]:
            failures=0
            for v in vals:
                options={key:str(v)}
                expected=run(ref,**options)
                assert run(opt,**options)==expected,(key,v,expected)
                failures+=b'FLET9030' in expected[2]
            assert failures>0,key
src=base.replace('SIZE','3')+'print(visit(3, 0, 1, 2));\n'
compare('negative',src.replace('3, 0, 1, 2','3, -1, 1, 2'),True)
compare('bounds',src.replace('3, 0, 1, 2','3, 3, 1, 2'),True)
compare('nullLink',src.replace('a.sibling = b;', 'a.sibling = null;'),True,error=b'FLET2012')
compare('overflow',src.replace('i + t * 10','i + 9223372036854775807'),True,error=b'FLET2003')
compare('permute',src.replace('a.sibling = b;', 'table[0] = b; a.sibling = b;'),False)
compare('afterClear',src.replace('c.mark = 51;', 'c.mark = (table[0] as Point).mark;'),False,error=b'FLET2012')
compare('partial',src.replace('0..3) { table[i] = null;', '0..2) { table[i] = null;'),False)
compare('prior',src.replace('Int sum = 0;', 'Int sum = 0; Point? prior = null;').replace(
    'a.sibling = b;', 'a.sibling = b; prior = a;').replace('return sum;', 'return sum + (prior as Point).mark;'),False)
compare('effects',src.replace('fresh.mark =','print(i); fresh.mark ='),False)
compare('observer','import std.memory as memory;\n'+src+'print(memory.collect());',False)
print('ok   graph regions: aliases, generations, bounds, null, overflow, quotas, observers and escapes')
PY
