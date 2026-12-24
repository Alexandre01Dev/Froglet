"""all.py [--build] [--show] pattern...: the cases of the bench in two runs of frog in place of one each, for the shared Mac: a check of every program
written, then one driver that runs them all as modules. bench.py has the last word, one program at a time."""
import subprocess,sys,os,glob,re
H=os.path.expanduser('~/build/frog-wt/typescript-out'); B=H+'/bench-types'; O=B+'/out-tb'; T=os.path.expanduser('~/build/frog-wt/typescript/Tools/FrogCliSelfHost/tests/foreign/')
env=dict(os.environ,PATH='/opt/homebrew/opt/coreutils/libexec/gnubin:/opt/homebrew/bin:/usr/bin:/bin:/usr/sbin:/sbin',CC='/usr/bin/clang',FROGLET_CC='/usr/bin/clang',
 USERPROFILE=H+'/tshome',FROG_REPO_ROOT=os.path.expanduser('~/build/frog-main/snapts'),FROG_JOBS='2',NO_COLOR='1')
frog=os.path.expanduser('~/build/frog-main/frogts'); calm=os.path.expanduser('~/build/froglet-site/.work/outils/calm.sh')
a=sys.argv[1:]; show='--show' in a; pats=[x for x in a if not x.startswith('--')]
def run(cmd,cwd=B,t=1800): return subprocess.run(['nice','-n','10']+cmd,capture_output=True,text=True,errors='replace',env=env,cwd=cwd,stdin=subprocess.DEVNULL,timeout=t)
ERR=r'(?m)^error (\w+): (.*)\n  --> \S*?([\w.-]+\.flet):(\d+):(\d+)\n.*\n\s*\d+ \| (.*)\n'
if '--build' in a:
    subprocess.run([calm,'260','200'],stderr=subprocess.DEVNULL)
    r=run([frog,'build','--native','--dev','--entry','main','-o','tools/tsw','tsall.flet'])
    if r.returncode:
        o=r.stdout+r.stderr; ms=list(re.finditer(ERR,o))
        for m in ms: print('%s:%s %s %s\n      %s'%(m.group(3),m.group(4),m.group(1),m.group(2)[:170],m.group(6).strip()[:190]))
        sys.exit('BUILD FAILED '+('' if ms else o[:1500]))
fs=[f for f in glob.glob(H+'/review/*/*.ts')+glob.glob(H+'/cases/*/*.ts') if os.path.exists(f[:-3]+'.expected') or os.path.exists(f[:-3]+'.refused')]; want={}
for d in sorted(os.listdir(T)):
    c=T+d+'/command'
    if d.startswith('typescript-') and os.path.exists(c):
        l=open(c).read().split('\n')
        if len([x for x in l if x.strip()])==1 and l[0].startswith('run ') and l[0].endswith('.ts') and os.path.exists(T+d+'/expected.txt'):
            f=T+d+'/'+l[0][4:]; fs.append(f); want[f]=T+d+'/expected.txt'
short=lambda f: 'cases/'+f.split('/cases/')[-1] if '/cases/' in f else f.split('/review/')[-1].split('/foreign/')[-1]
fs=sorted((f for f in fs if not pats or any(p in short(f) for p in pats)),key=short)
os.makedirs(O,exist_ok=True)
if not os.path.exists(O+'/jsrt.flet'): os.symlink('../work/runtime/typescript.flet',O+'/jsrt.flet')
for f in glob.glob(O+'/case*')+glob.glob(O+'/mod*')+glob.glob(O+'/drive*'): os.remove(f)
r=run([B+'/tools/tsw','out-tb']+fs)
if r.returncode: print('tswrite stopped',r.returncode,(r.stdout+r.stderr)[-600:])
res={}; todo=[]
for i,f in enumerate(fs):
    o='%s/case%d'%(O,i); n=short(f); refused=os.path.exists(f[:-3]+'.refused')
    if show and os.path.exists(o+'.flet'): print('######',i,n); print(open(o+'.flet').read())
    if not os.path.exists(o+'.flet'):
        s=open(o+'.said').read() if os.path.exists(o+'.said') else 'nothing'
        if refused and 'CRASH' not in s:
            res[i]=('ok','')
            if show: print('ok refused',n,'|',s.split('\n')[0][:220])
        else: res[i]=('REFUSED',s[:700])
    elif refused: res[i]=('ACCEPTED',open(f[:-3]+'.refused').read().strip()[:200])
    else: todo.append(i)
r=run([frog,'check','--no-fix']+['case%d.flet'%i for i in todo],O)
for m in re.finditer(ERR,r.stdout+r.stderr):
    k=re.match(r'case(\d+)\.flet',m.group(3))
    if not k: print('??',m.group(0)); continue
    i=int(k.group(1)); v=res.get(i,('CHECK',''))[1]
    if v.count('\n')<6: res[i]=('CHECK',v+'   :%s %s %s\n        %s\n'%(m.group(4),m.group(1),m.group(2)[:200],m.group(6).strip()[:230]))
print('checked',len(todo),'exit',r.returncode,'' if any(i in res for i in todo) or r.returncode==0 else (r.stdout+r.stderr)[-1500:])
todo=[i for i in todo if i not in res]; turn=0
while todo and turn<120:
    turn+=1
    open(O+'/drive.flet','w').write(''.join('include mod%d as m%d;\n'%(i,i) for i in todo)+'print("==== end");\n')
    for i in todo:
        t=open('%s/mod%d.flet'%(O,i)).read()
        if '==== %d"'%i not in t: open('%s/mod%d.flet'%(O,i),'w').write(t.replace('include std.math as math;\n','include std.math as math;\nfun zzMarkNow(): Bool { print("==== %d"); return true; }\nvar zzMark: Bool = zzMarkNow();\n'%i,1))
    r=run([frog,'run']+([] if '--native' in a else ['--vm'])+['drive.flet'],O); o=r.stdout; bad=set()
    for m in re.finditer(ERR,r.stdout+r.stderr):
        k=re.match(r'mod(\d+)\.flet',m.group(3))
        if k: i=int(k.group(1)); bad.add(i); res[i]=('MODULE',res.get(i,('',''))[1]+'   :%s %s %s\n        %s\n'%(m.group(4),m.group(1),m.group(2)[:200],m.group(6).strip()[:230]))
    if bad: todo=[i for i in todo if i not in bad]; continue
    if '==== ' not in o: print('driver:',(r.stdout+r.stderr)[:1500]); break
    parts=re.split(r'(?m)^==== (\w+)\n?',o); last=None
    for k,t in zip(parts[1::2],parts[2::2]):
        if k=='end': last=None; todo=[]; break
        i=int(k); last=i; f=fs[i]; w=open(want.get(f,f[:-3]+'.expected')).read()
        res[i]=('ok','') if t.rstrip()==w.rstrip() else ('DIFF','-- want\n'+w[:500]+'-- got\n'+t[:500])
    if last is not None:
        if res[last][0]!='ok' or r.returncode: res[last]=(('STOPPED' if res[last][0]!='ok' else 'ok'),res[last][1]+r.stderr[:500])
        todo=todo[todo.index(last)+1:]
for i in sorted(res):
    if res[i][0]!='ok': print(res[i][0],i,short(fs[i])); print(res[i][1].rstrip())
for i in range(len(fs)):
    if i not in res: res[i]=('NOTRUN',''); print('NOTRUN',i,short(fs[i]))
print('ok',sum(1 for v in res.values() if v[0]=='ok'),'of',len(fs)); print('\n'.join(sorted(v[0]+' '+short(fs[i]) for i,v in res.items() if v[0]!='ok')))
