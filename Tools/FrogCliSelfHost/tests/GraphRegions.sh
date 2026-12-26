#!/usr/bin/env bash
# GraphRegions.sh <native frog> <scratch folder>
set -euo pipefail
frog=$(cd "$(dirname "$1")" && pwd)/$(basename "$1")
root=$(cd "$(dirname "$0")/../../.." && pwd)
d=$(mktemp -d "$2/regions.XXXXXX")
export HOME="$d" USERPROFILE="$d" FROG_REPO_ROOT="$root" NO_COLOR=1
export FROG_CHECK_NATIVE_MODULE=1 FROG_CHECK_KINDS=0 FROG_FLETOBJ=0
unset FROGLET_GC_THRESHOLD FROG_RUNTIME_GC_THRESHOLD
unset FROGLET_MEMORY_QUOTA FROGLET_FAIL_ALLOC_AT FROGLET_FAIL_ALLOC_ONE_IN FROGLET_FAIL_ALLOC_SEED
python3 - "$frog" "$root" "$d" <<'PY'
from pathlib import Path
import os,re,subprocess,sys
frog,repo,d=map(Path,sys.argv[1:])
def module(name):
    ll,=d.glob('.frog/cache/selfhost-rt/work_'+name+'-*/module.ll')
    return ll
def build(name,src,mode='auto',checked=False):
    p=d/(name+'.flet')
    p.write_text(src)
    exe=d/(name+'-'+mode+('-checked' if checked else ''))
    subprocess.run([frog,'build','--native','--release','--gc',mode,'--keep-ir','--chunks','128',p,'-o',exe],
                   env=dict(os.environ,FROG_CHECK_KINDS=str(int(checked))),check=True)
    return exe,module(name).read_text()
def run(exe,**options):
    p=subprocess.run([exe],env=dict(os.environ,**options),capture_output=True,timeout=30)
    assert p.returncode>=0,(exe,p)
    return p.returncode,p.stdout,p.stderr
def check_path(name,ir,result,fallback):
    # A correct result alone cannot detect an unconditional slow path.
    # Relink a diagnostic copy with an unmistakable exit from each slow body.
    # Keep the original module and all cached objects untouched.
    if os.name!='posix':return
    test,count=re.subn(r'^(define [^\n]*@flcall_\.limited\.[^\n]*\{)\n.*?^\}',
                       r'\1\n  call void @exit(i32 79)\n  unreachable\n}',ir,flags=re.M|re.S)
    assert count>0,name
    probe=d/(name+'-probe.ll')
    probe.write_text(test+'\ndeclare void @exit(i32) noreturn\n')
    paths=[Path(line.strip('"')) for line in module(name).with_name('link.rsp').read_text().splitlines()]
    rt=[o for o in paths if o.name!='module.o']
    assert len(rt)==2 and len(paths)==3,paths
    exe=d/(name+'-probe')
    subprocess.run(['clang','-O2','-Wno-override-module',probe,*rt,'-lm','-ldl','-lpthread','-o',exe],check=True)
    got=run(exe)
    assert got==((79,b'',b'') if fallback else result),(name,fallback,got)
def compare(name,src,fast,expected=None,error=None,fallback=None):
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
    if fallback is not None:check_path(name,ir,result,fallback)
    return ref,opt
shared=(repo/'Docs/benchmarks/graphs/shared.flet').read_text()
compare('shared',shared,True,b'35314902551300\n',fallback=False)
assert '%region.base = load' in module('shared').read_text()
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
    ref,opt=compare('batch'+str(n),src,True,want,fallback=False)
    if n==3:
        chk,ir=build('checked',src,checked=True)
        assert '%region.field.' not in ir and run(chk)==run(ref)
        for key,vals in [('FROGLET_MEMORY_QUOTA',[32,64,96,128,256,512,1024,4096]),
                         ('FROGLET_FAIL_ALLOC_AT',range(1,33)),
                         ('FROGLET_FAIL_ALLOC_ONE_IN',[2,3,7,17,29,53,101])]:
            failures=0
            for v in vals:
                options={key:str(v)}
                expected=run(ref,**options)
                assert run(opt,**options)==expected,(key,v,expected)
                failures+=b'FLET9030' in expected[2]
            assert failures>0,key
src=base.replace('SIZE','3')+'print(visit(3, 0, 1, 2));\n'
compare('negative',src.replace('3, 0, 1, 2','3, -1, 1, 2'),True,fallback=True)
compare('bounds',src.replace('3, 0, 1, 2','3, 3, 1, 2'),True,fallback=True)
compare('nullLink',src.replace('a.sibling = b;', 'a.sibling = null;'),True,error=b'FLET2012')
compare('overflow',src.replace('i + t * 10','i + 9223372036854775807'),True,error=b'FLET2003')
compare('permute',src.replace('a.sibling = b;', 'table[0] = b; a.sibling = b;'),False)
compare('afterClear',src.replace('c.mark = 51;', 'c.mark = (table[0] as Point).mark;'),False,error=b'FLET2012')
compare('partial',src.replace('0..3) { table[i] = null;', '0..2) { table[i] = null;'),False)
compare('prior',src.replace('Int sum = 0;', 'Int sum = 0; Point? prior = null;').replace(
    'a.sibling = b;', 'a.sibling = b; prior = a;').replace('return sum;', 'return sum + (prior as Point).mark;'),False)
compare('effects',src.replace('fresh.mark =','print(i); fresh.mark ='),False)
compare('observer','import std.memory as memory;\n'+src+'print(memory.collect());',False)
small='''class Cell {
    var mark: Int = 13;
    var link: Cell? = null;
}
fun readAt(turns: Int, x: Int, seed: Int): Int {
    List<Cell?> table = [];
    for (i in 0..SIZE) { table.add(null); }
    Int result = 0;
    Int start = seed;
    for (t in 0..turns) {
        for (i in 0..SIZE) {
            var fresh = Cell();
            fresh.mark = start + i;
            table[i] = fresh;
        }
        start = 100;
        var a = table[0] as Cell;
        a.link = table[x];
        for (i in 0..SIZE) { table[i] = null; }
        result = (a.link as Cell).mark;
    }
    return result;
}
'''
def sample(n,turns=1,seed=30):
    return small.replace('SIZE',str(n))+f'print(readAt({turns}, {n-1}, {seed}));\n'
for n in (1,127,128,129,256):
    name='edge'+str(n)
    program=sample(n)
    if n%2:program=program.replace('start + i','i + start')
    compare(name,program,True,f'{n+29}\n'.encode(),fallback=False)
    ir=module(name).read_text()
    w='i8' if n<=128 else 'i16'
    assert '%region.field.0' not in ir and '%region.base = load' in ir
    assert 'sext '+w+' ' in ir and 'trunc i64 ' in ir
    if n in (128,129):
        compare(name+'Null',program.replace('a.link = table[x];','a.link = null;'),True,
                error=b'FLET2012',fallback=True)
compare('overLimit',sample(257),False,b'286\n')
compare('lastValid',sample(3,seed=2**63-3),True,b'9223372036854775807\n',fallback=False)
compare('neverRead',sample(3,seed=2**63-2).replace('result = (a.link as Cell).mark;','result = 41;'),
        True,error=b'FLET2003',fallback=True)
compare('noBatch',sample(3,turns=0,seed=2**63-1),True,b'0\n',fallback=False)
compare('laterBatch',sample(3,turns=2),True,b'102\n',fallback=False)
compare('written',sample(3).replace('a.link = table[x];','a.link = table[x]; (a.link as Cell).mark = 9;'),
        True,b'9\n',fallback=False)
assert '%region.base' not in module('written').read_text()
compare('defaultAgain',sample(2,2).replace('fresh.mark = start + i;', '').replace(
    'a.link = table[x];','var other = table[t] as Cell; other.mark = 99;').replace(
    'result = (a.link as Cell).mark;', 'result += a.mark;'),True,b'112\n',fallback=False)
compare('linkAgain',sample(2,2).replace('a.link = table[x];','var other = table[t] as Cell; other.link = other;'),
        True,error=b'FLET2012')
compare('outside',sample(3,0).replace('Int result = 0;', 'Int result = 0; var other = null;').replace(
    'return result;', 'return (other as Cell).mark;'),True,error=b'FLET2012')
assert '%region.base' not in module('outside').read_text()
print('ok   graph regions: fast and slow paths, packed links, indexed fields, generations, errors, quotas and escapes')
PY
