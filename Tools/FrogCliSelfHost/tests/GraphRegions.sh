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
def build(name,src,mode='auto',checked=False,folder=d):
    p=folder/(name+'.flet')
    p.write_text(src)
    exe=d/(name+'-'+mode+('-checked' if checked else ''))
    policy=[] if mode=='auto' else ['--gc',mode]
    subprocess.run([frog,'build','--native','--release','--clang',*policy,'--keep-ir','--chunks','128',p,'-o',exe],
                   env=dict(os.environ,FROG_CHECK_KINDS=str(int(checked))),check=True)
    return exe,module(name).read_text()
def run(exe,**options):
    p=subprocess.run([exe],env=dict(os.environ,**options),capture_output=True,timeout=30)
    assert p.returncode>=0,(exe,p)
    return p.returncode,p.stdout,p.stderr
def check_path(name,ir,result,fallback,limited_only=False):
    # A correct result alone cannot detect an unconditional slow path.
    # Relink a diagnostic copy with an unmistakable exit from each slow body.
    # Keep the original module and all cached objects untouched.
    if os.name!='posix':return
    target='limited' if limited_only else '(?:ordinary|limited)'
    test,count=re.subn(r'^(define [^\n]*@flcall_\.'+target+r'\.[^\n]*\{)\n.*?^\}',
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
def check_failures(ref,opt):
    for key,values in [('FROGLET_FAIL_ALLOC_AT',range(1,33)),('FROGLET_MEMORY_QUOTA',[32,128,512,1024,4096])]:
        failed=0
        for value in values:
            result=run(ref,**{key:str(value)})
            assert result==run(opt,**{key:str(value)}),(key,value,result)
            failed+=b'FLET9030' in result[2]
        assert failed>0,(ref,key)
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
assert 'store i8 -1,' not in module('shared').read_text()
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
compare('negative',src.replace('3, 0, 1, 2','3, -1, 1, 2'),True,fallback=False)
compare('negativeFirst',src.replace('3, 0, 1, 2','3, -3, -2, -1'),True,fallback=False)
compare('tooNegative',src.replace('3, 0, 1, 2','3, -4, 1, 2'),True,fallback=True)
compare('maxIndex',src.replace('3, 0, 1, 2','3, 9223372036854775807, 1, 2'),True,fallback=True)
compare('negativeRemainder',src.replace('table[x]', 'table[(x - 5) % 3]'),True,fallback=False)
compare('lateNegative',src.replace('table[x]', 'table[x - t]'),True,fallback=False)
compare('bounds',src.replace('3, 0, 1, 2','3, 3, 1, 2'),True,fallback=True)
compare('partialWrite',src.replace('0..3) {\n            var item','0..2) {\n            var item'),True,
        error=b'FLET2012',fallback=True)
compare('permutedWrite',src.replace('var item = table[i]', 'var item = table[0]'),True,
        error=b'FLET2012',fallback=True)
compare('newReceiver',src.replace('item.sibling =', 'item = table[0] as Point; item.sibling ='),True,
        error=b'FLET2012',fallback=True)
compare('earlyRead',src.replace('item.sibling =', 'sum += (item.sibling as Point).mark; item.sibling ='),
        True,error=b'FLET2012',fallback=True)
for caseName in ['partialWrite','permutedWrite','newReceiver','earlyRead']:
    assert 'store i8 -1,' in module(caseName).read_text(),caseName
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

# Drive each branch independently. The diagnostic body exits before it
# could store a global or print, so even a silent fallback is observable.
fork='''class Vertex { var mark: Int = 11; var edge: Vertex? = null; }
Vertex? kept = null;
fun choose(n: Int, limit: Int): Int {
    var a = Vertex(); var b = Vertex();
    a.edge = b; b.edge = a; a.mark = n;
    var alias = b;
    if (n > limit) { alias.mark = n + 4; } else { a.edge = a; }
    return (a.edge as Vertex).mark;
}
'''
def branch(name,program,labels,expected=None,fallback=None,error=None):
    ref,slow=build(name,program,'reference')
    opt,ir=build(name,program)
    bodies=re.findall(r'^define [^\n]*i64 @flcall_flet_fn_\d+\([^\n]*\n(.*?)^}',ir,re.M|re.S)
    assert len(bodies)==1,name
    for label in ('yes','no'):
        marker='graph.'+label+':'
        assert marker not in slow and (marker in bodies[0])==(label in labels),name
    if labels:assert 'call i64 @fletllvm_new_object(' not in bodies[0]
    result=run(ref)
    assert result==run(opt),(name,result,run(opt))
    if expected is not None:assert result==(0,expected,b''),(name,result)
    if error is not None:assert result[0] and error in result[2],result
    if fallback is not None:check_path(name,ir,result,fallback)
    return ref,opt
both=('yes','no')
for k,operator in enumerate(('>','<','==','!=','>=','<=')):
    program=fork.replace('n > limit','n '+operator+' limit')
    want=''
    for n in range(-4,5):
        for limit in range(-2,3):
            take=(n>limit,n<limit,n==limit,n!=limit,n>=limit,n<=limit)[k]
            program+=f'print(choose({n}, {limit}));\n'
            want+=str(n+4 if take else n)+'\n'
    branch('arms'+str(k),program,both,want.encode(),False)
publish=fork.replace('alias.mark = n + 4;', 'kept = alias;')
later='print(((kept as Vertex).edge as Vertex).mark);'
branch('localOnly',publish+'print(choose(-4, 0));',('no',),b'-4\n',False)
ref,opt=branch('publish',publish+'print(choose(3, 0), choose(-4, 0));'+later,('no',),b'11 -4\n3\n',True)
ordinary=module('publish').read_text()
assert '@flcall_.ordinary.' in ordinary and 'graph.check:' in ordinary
assert '@flcall_.limited.' not in ordinary
check_failures(ref,opt)
branch('otherArm',fork.replace('a.edge = a;', 'kept = alias;')+'print(choose(8, 0));',('yes',),b'12\n',False)
branch('printOnce',fork.replace('a.edge = a;', 'print(n);')+'print(choose(-4, 0));',('yes',),b'-4\n11\n',True)
branch('partialNull',fork.replace('a.edge = a;', 'a.edge = null;')+'print(choose(-4, 0));',
       ('yes',),fallback=True,error=b'FLET2012')
branch('twoExits',fork.replace('alias.mark = n + 4;', 'return alias.mark;')+
       'print(choose(7, 0), choose(-4, 0));',both,b'11 -4\n',False)
huge='9223372036854775807'
# Supply both outcomes: with a single constant caller Kinds can prune
# one arm before the region proof sees it.
exercise='print(choose(2, 1), choose(-1, 0));'
branch('deadOverflow',fork+exercise+f'print(choose({huge}, {huge}));',both,('6 -1\n'+huge+'\n').encode(),False)
branch('liveOverflow',fork+exercise+f'print(choose({huge}, 0));',both,error=b'FLET2003')
branch('prefixOverflow',fork.replace('a.mark = n;', 'a.mark = n + 1;')+exercise+f'print(choose({huge}, {huge}));',
       both,error=b'FLET2003')
branch('beforeEffect',fork.replace('var alias = b;', 'print(n); var alias = b;')+
       'print(choose(7, 0));',(),b'7\n11\n')
branch('computedTest',fork.replace('n > limit','n + 1 > limit')+f'print(choose({huge}, 0));',(),error=b'FLET2003')
# The only short path through a while may be the zero-trip exit. Preserve
# the normal loop optimizations rather than routing iterations to a cold body.
whileCase='''class N { var v: Int = 0; var next: N? = null; }
fun work(n: Int): Int {
    var a = N(); a.next = a; a.v = 7;
    Int sum = 0; var i = 0;
    while (i < n) {
        for (j in 0..n) { sum = sum + (j * 3 + 1); }
        i = i + 1;
    }
    return sum + a.v;
}
print(work(0), work(10));
'''
branch('whileExit',whileCase,(),b'7 1457\n')
assert 'graph.check:' not in module('whileExit').read_text()
# A factory read on the publishing arm can itself be projected. Its
# fallback must retain both allocations if a quota makes them observable.
factory=publish.replace('kept = alias;', 'kept = alias; alias.mark = make(n).mark;')+'''
fun make(x: Int): Vertex {
    var a = Vertex(); a.edge = a; a.mark = x;
    return a;
}
print(choose(3, 0), choose(-4, 0));
'''+later
ref,opt=branch('ordinaryRead',factory,('no',),b'3 -4\n3\n',True)
ir=module('ordinaryRead').read_text()
normal,=re.findall(r'^define [^\n]*@flcall_\.ordinary\.[^\n]*\n(.*?)^}',ir,re.M|re.S)
assert '@flcall_.limited..ordinary.' in normal and 'label %unlimited' in normal
assert 'call { i64, i64 } @flcall_flet_fn_' not in normal
check_path('ordinaryRead',ir,run(ref),False,limited_only=True)
check_failures(ref,opt)
print('ok   conditional graphs: branch-local stores, shared tails, escapes, aliasing and errors')

def loop(name, program, enabled, expected=None, error=None, folder=d):
    ref,slow=build(name,program,'reference',folder=folder)
    opt,ir=build(name,program,folder=folder)
    assert 'shape.test:' not in slow and ('shape.test:' in ir)==enabled,name
    result=run(ref)
    assert result==run(opt),(name,result,run(opt))
    if expected is not None:assert result==(0,expected,b''),(name,result)
    if error is not None:assert result[0] and error in result[2],result
    if enabled:
        body,=re.findall(r'^define [^\n]*i64 @flcall_flet_fn_\d+\([^\n]*\n(.*?)^}',ir,re.M|re.S)
        assert '%shape.index = phi i64' in body
        assert all(s not in body for s in ('@fletllvm_new_object(', '@fl_drop(', '@fl_keep(', '@froglet_collect'))
        check_path(name,ir,result,False)
    return ref,opt
ring=(repo/'Docs/benchmarks/graphs/rotate.flet').read_text()
loop('rotate',ring,True,b'102030 3010 11000 1010089698\n')
prefix=ring.split('print(rotate')[0]
calls=[]
answers=[]
for n in range(-2,101):
    a,b,c=10,20,30
    for i in range(n):a,b,c=i,c,a
    calls.append(f'print(rotate({n}));\n')
    answers.append(f'{10000*a+100*b+c}\n')
loop('rotateMany',prefix+''.join(calls),True,''.join(answers).encode())
alias=prefix.replace('for (i', 'var saved = b; for (i').replace('return a.value *','return saved.value *')
loop('savedOld',alias+'print(rotate(2));',False,b'201000\n')
loop('publishingLoop',prefix.replace('fun rotate','Vertex? saved = null;\nfun rotate').replace('c = old;', 'c = old; saved = old;')+
     'print(rotate(2), (saved as Vertex).value);',False,b'11000 0\n')
cycle='''class N { var v: Int = 0; var next: N? = null; }
fun change(n: Int): Int {
    var a = N(); var b = N();
    a.next = b; b.next = a;
    for (i in 0..n) { a.v = a.v + 1; }
    return b.v;
}
'''
sampleCalls='print(change(0), change(1), change(9));'
ref,opt=loop('sharedDefault',cycle+sampleCalls,True,b'0 0 0\n')
check_failures(ref,opt)
loop('splitAlias',cycle.replace('var b = N();','var b = a;').replace('a.v + 1;',
     'a.v + 1; b = N(); b.next = b; b.v = a.v;').replace('return b.v;', 'b.v = 7; return a.v;')+
     sampleCalls,False,b'7 1 9\n')
loop('mergeAlias',cycle.replace('a.v + 1;', 'a.v + 1; b = a;')+sampleCalls,False,b'0 1 9\n')
loop('dropEdge',cycle.replace('a.v + 1;', 'a.v + 1; a.next = null;')+sampleCalls,False,b'0 0 0\n')
loop('ringBreak',cycle.replace('a.v + 1;', 'a.v + 1; if (i > 0) { break; }')+sampleCalls,False,b'0 0 0\n')
loop('ringEffect',cycle.replace('a.v + 1;', 'a.v + 1; print(i);')+'print(change(2));',False,b'0\n1\n0\n')
loop('ringObserver','import std.memory as memory;\n'+cycle+sampleCalls+'print(memory.collect());',False)
loop('savedBound',cycle.replace('for (i in 0..n)', 'var end = n + 1; for (i in 0..end)').replace(
     'a.v + 1;', 'a.v + 1; end = 0;').replace('return b.v;', 'return a.v;')+sampleCalls,True,b'1 2 10\n')
over=cycle.replace('for (i',f'a.v = {huge} - 1; for (i')
loop('ringNoOverflow',over+'print(change(0), change(1));',True,b'0 0\n')
loop('ringOverflow',over+'print(change(2));',True,error=b'FLET2003')

# Exercise the shipped grammar with the source-level for/while ban intact.
def counting(name,program,enabled,expected=None,error=None):
    source=repo/'Examples/modular/counting'
    folder=d/name
    folder.mkdir()
    for file in ('froglet-package.json','repeat.fgram'):
        (folder/file).write_bytes((source/file).read_bytes())
    # module(name) finds the IR by project name.
    (folder/'project.pad').write_text((source/'project.pad').read_text().replace('project counting','project '+name))
    return loop(name,program,enabled,expected,error,folder)
repeat=prefix.replace('for (i in 0..turns)', 'Int i = 0; repeat turns').replace(
    'fresh.value = i;', 'fresh.value = i; i = i + 1;')
repeat+='print(rotate(-1), rotate(0), rotate(1), rotate(2), rotate(100000));'
ref,opt=counting('repeat_rotate',repeat,True,b'102030 102030 3010 11000 1010089698\n')
exe,ir=build('repeat_rotate',repeat,'static',folder=d/'repeat_rotate')
assert 'shape.test:' in ir and run(exe)==run(ref)
increment=cycle.replace('return b.v;', 'return a.v;')
counted=increment.replace('for (i in 0..n)', 'repeat n')
ref,opt=counting('repeat_saved',counted.replace('repeat n','a.v = n; repeat a.v + 1')+sampleCalls,True,b'1 3 19\n')
check_failures(ref,opt)
counting('repeat_effect',counted.replace('a.v + 1;', 'a.v + 1; print(a.v);')+'print(change(2));',False,b'1\n2\n2\n')
counting('repeat_continue',counted.replace('a.v + 1;', 'a.v + 1; if (a.v == 1) { continue; }; a.v = a.v + 10;')+
         'print(change(3));',False,b'23\n')
counting('repeat_bound_overflow',counted.replace('repeat n','repeat n + 1')+f'print(change({huge}));',True,error=b'FLET2003')
counting('repeat_body_overflow',counted.replace('a.v + 1;',f'{huge} + n; a.v = 0;')+'print(change(1));',True,error=b'FLET2003')
down=increment.replace('for (i in 0..n) {','Int left = n; while (left > 0) { left = left - 1;')
for name,old,new,want in [('liveBound','left > 0','left > a.v',3), ('nonzeroBound','left > 0','left > 1',4),
                         ('doubleStep','left - 1','left - 2',3), ('readCounter','a.v + 1','a.v + left',10),
                         ('writeCounter','a.v + 1;', 'a.v + 1; left = 0;',1),
                         ('exitCounter','return a.v;', 'return left;',0)]:
    loop(name,down.replace(old,new)+'print(change(5));',False,f'{want}\n'.encode())
loop('stepOverflow',down.replace('left - 1','left + 1')+f'print(change({huge}));',False,error=b'FLET2003')

swap=cycle.replace('for (i','a.v = 17; b.v = 39; for (i').replace(
    'a.v = a.v + 1;', 'Int tmp = a.v; a.v = b.v; b.v = tmp;').replace('return b.v;', 'return a.v * 100 + b.v;')
loop('swap',swap+'print(change(0), change(1), change(2), change(33));',True,b'1739 3917 1739 3917\n')
assert '%shape.next.1 = add i64 %shape.value.2, 0' in module('swap').read_text()
assert '%shape.next.2 = add i64 %shape.value.1, 0' in module('swap').read_text()
untyped=swap.replace('Int tmp','var tmp')
ref,opt=loop('inferredSwap',untyped+'print(change(0), change(1), change(2), change(33));',
             True,b'1739 3917 1739 3917\n')
ir=module('inferredSwap').read_text()
assert '%shape.next.1 = add i64 %shape.value.2, 0' in ir
assert '%shape.next.2 = add i64 %shape.value.1, 0' in ir
assert 'call void @fletllvm_check_stored(' in ir.split('define internal i64 @flcall_.limited.')[1]
check_failures(ref,opt)
loop('badInferred',untyped.replace('var tmp = a.v;', 'var tmp = a.next;')+'print(change(1));',
     False,error=b'FLET2403')
loop('badDynamic',untyped.replace('var tmp = a.v;', 'Any tmp = "x";')+'print(change(1));',
     False,error=b'FLET2403')
loop('markedLink',cycle.replace('a.v = a.v + 1;', 'var t = a.next; a.next = t;')+sampleCalls,
     False,b'0 0 0\n')
assert 'call void @fletllvm_check_stored(' in module('markedLink').read_text()
loop('markedCall',cycle.replace('a.v = a.v + 1;', 'Any t = "x"; b.v = scalar(t);')+
     'fun scalar(x: Int): Int { return x; }\nprint(change(1));',False,error=b'FLET2005')
for count in (32,33):
    # Two stable nodes plus consecutive fresh nodes in one temporary slot.
    code=cycle.replace('a.v = a.v + 1;', 'var t = N();'+'t = N();'*(count-3)+'a.v = t.v;')
    loop('nodes'+str(count),code+sampleCalls,count==32,b'0 0 0\n')
for count in (64,65):
    # Nine nodes with seven Ints each, the parameter and optionally a local.
    code=cycle.replace('var next:', ''.join(f'var f{k}: Int = 0; ' for k in range(6))+'var next:')
    code=code.replace('for (i', ''.join(f'var t{k} = N(); ' for k in range(7))+
                      ('var extra = n; ' if count==65 else '')+'for (i')
    if count==65:code=code.replace('return b.v;', 'return b.v + extra - n;')
    loop('places'+str(count),code+sampleCalls,count==64,b'0 0 0\n')
    if count==64:assert len(re.findall(r'%shape.value\.\d+ = phi i64',module('places64').read_text()))==64
for name in ('rotate','arms0','inferredSwap'):
    src=(d/(name+'.flet')).read_text()
    exe,ir=build(name,src,'static')
    assert ('graph.yes:' if name=='arms0' else 'shape.test:') in ir
    assert run(exe)==run(d/(name+'-reference'))
for name in ('publish','ordinaryRead','savedOld','markedLink','markedCall','badInferred','badDynamic',
             'liveBound','writeCounter','stepOverflow'):
    source=d/(name+'.flet')
    failed=subprocess.run([frog,'build','--native','--release','--clang','--gc','static',source,'-o',d/'refused'],
                          capture_output=True)
    assert failed.returncode>0 and b'--gc static' in failed.stderr,(name,failed)
split=d/'split.flet'
split.write_text(prefix+fork.replace('Vertex','Point')+'print(rotate(2), choose(3, 0), choose(-4, 0));')
subprocess.run([frog,'build','--native','--release','--clang','--gc','static','--chunks','1','--keep-ir',split,'-o',d/'split'],check=True)
units=list(d.glob('.frog/cache/selfhost-rt/work_split-*/*.ll'))
assert len(units)>1,units
for tag in ('shape.test:', 'graph.yes:', 'graph.no:'):
    assert sum(unit.read_text().count(tag) for unit in units)==1,tag
assert run(d/'split')==(0,b'11000 7 -4\n',b'')
print('ok   loop graphs: rotating roots, distinct scalar slots, saved bounds, escapes, quotas and checked arithmetic')

# Clearing a variable must not revoke another alias. An explicit collection
# cannot reclaim a reachable cycle, and should reclaim it after the last use.
aliasCycle='''import std.memory as memory;
class Entry { var value: Int = 0; var link: Entry? = null; }
fun held(): Int {
    Entry? x = Entry();
    var y = x as Entry;
    var peer = Entry();
    y.link = peer;
    peer.link = y;
    y.value = 42;
    x = null;
    print(memory.collect());
    return ((y.link as Entry).link as Entry).value;
}
print(held());
print(memory.collect());
'''
compare('aliasCycle',aliasCycle,False,b'0\n42\n2\n')
assert 'shape.test:' not in module('aliasCycle').read_text()

def trees(name,program,enabled,expected=None):
    ref,slow=build(name,program,'reference')
    opt,ir=build(name,program)
    assert '@fl_tree_make(' not in slow
    assert ('@fl_tree_make(' in ir)==enabled,name
    result=run(ref)
    assert run(opt)==result,(name,result,run(opt))
    if expected is not None:assert result==(0,expected,b''),(name,result)
    if enabled:
        assert ir.count('define internal fastcc i32 @fl_tree_make(')==1
        assert 'call void @froglet_mem_free(' in ir
        check_path(name,ir,result,False)
    return ref,opt
tree=(repo/'Docs/benchmarks/graphs/temporary.flet').read_text()
ref,opt=trees('weightedTree',tree,True,b'40957\n')
for key,values in [('FROGLET_FAIL_ALLOC_AT',range(1,33)),
                   ('FROGLET_MEMORY_QUOTA',[32,128,512,1024,4096,32768,65536,1048576]),
                   ('FROGLET_FAIL_ALLOC_ONE_IN',[3,13,31,63,511,8192])]:
    failed=0
    for v in values:
        result=run(ref,**{key:str(v)})
        assert result==run(opt,**{key:str(v)}),(key,v,result)
        failed+=b'FLET9030' in result[2]
    assert failed>0,key
if os.name=='posix':
    # Simulate refusal of the contiguous allocation alone. The regular
    # constructor must still get a chance to allocate individual records.
    code=module('weightedTree').read_text()
    assert code.count('declare ptr @froglet_mem_alloc(i64)')==1
    fake=code.replace('@froglet_mem_alloc(', '@refuse_region(').replace(
        'declare ptr @refuse_region(i64)','define internal ptr @refuse_region(i64 %bytes) { ret ptr null }')
    check_path('weightedTree',fake,run(ref),True)
    probe=d/'refusal.ll'
    probe.write_text(fake)
    paths=module('weightedTree').with_name('link.rsp').read_text().splitlines()
    exe=d/'refusal'
    subprocess.run(['clang','-O2','-Wno-override-module',probe,
                    *[s.strip('"') for s in paths if not s.strip('"').endswith('module.o')],
                    '-lm','-ldl','-lpthread','-o',exe],check=True)
    assert run(exe)==run(ref)
    # Test the actual emitted builder and reader independently. A table
    # of answers or an implicit child index would miss a redirected link.
    functions=re.findall(r'^define internal fastcc [^\n]*@fl_tree_[^\n]*\n.*?^}',code,re.M|re.S)
    assert len(functions)==2
    probe.write_text('\n'.join(functions)+'''
define i32 @construct(ptr %rows, i32 %cursor, i32 %depth) {
  %id = call fastcc i32 @fl_tree_make(ptr %rows, i32 %cursor, i32 %depth)
  ret i32 %id
}
define i64 @inspect(ptr %rows, i32 %id) {
  %v = call fastcc i64 @fl_tree_read_3_2(ptr %rows, i32 %id)
  ret i64 %v
}
''')
    import ctypes as ct
    lib=d/'rows.so'
    subprocess.run(['clang','-O2','-Wno-override-module','-fPIC','-shared',probe,'-o',lib],check=True)
    calls=ct.CDLL(str(lib))
    row=ct.c_uint64
    calls.construct.argtypes=(ct.POINTER(row),ct.c_uint32,ct.c_uint32)
    calls.construct.restype=ct.c_uint32
    calls.inspect.argtypes=(ct.POINTER(row),ct.c_uint32)
    calls.inspect.restype=row
    for level in range(11):
        cursor=9
        rows=(row*(cursor+(2<<level)+1))()
        ct.memset(rows,0xa5,ct.sizeof(rows))
        end=calls.construct(rows,cursor,level)
        expected=[0xa5a5a5a5a5a5a5a5]*(cursor+1)
        def append(n):
            left=append(n-1) if n else 0
            right=append(n-1) if n else 0
            expected.append(left+(right<<32))
            return len(expected)-1
        assert end==append(level) and list(rows)==expected+[expected[0]]
        assert calls.inspect(rows,end)==5*(2<<level)-3
        if level>=2:
            rows[end]=(rows[end]&0xffffffff)|((cursor+1)<<32)
            assert calls.inspect(rows,end)==3+(5*(1<<level)-3)+7
for weight,empty in [(1,0),(7,3),(2147483647,2147483647)]:
    program=tree.replace('return 2;',f'return {empty};').replace('return 3 +',f'return {weight} +')
    depths=[0,1,2,4,7,10,14]
    program=program.replace('print(evaluate(12));','\n'.join(f'print(evaluate({n}));' for n in depths))
    want=''.join(f'{weight*((2<<n)-1)+empty*(2<<n)}\n' for n in depths).encode()
    trees('weight'+str(weight),program,True,want)
trees('retainedTree',tree.replace('print(evaluate(12));',
    'Branch kept = expand(3); print(evaluate(5)); print(score(kept));'),True,b'317\n77\n')
trees('oneChild',tree.replace('high: b','high: null'),False)
trees('sameChild',tree.replace('high: b','high: a'),False)
trees('repeatedRead',tree.replace('score(branch.high)','score(branch.low)'),False)
trees('differentDepth',tree.replace('Branch b = expand(level - 1);','Branch b = expand(0);'),False)
trees('withEffect',tree.replace('return score(tree);','print(level); return score(tree);'),False)
trees('differentOp',tree.replace('3 + score','3 - score'),False)
trees('memoryTree','import std.memory as memory;\n'+tree+'print(memory.collect());',False)
checked,ir=build('checkedTree',tree,checked=True)
assert '@fl_tree_make(' not in ir and run(checked)==run(ref)
print('ok   tree regions: weights, recursion, escape, refusal, quotas, checked and effectful calls')
PY
