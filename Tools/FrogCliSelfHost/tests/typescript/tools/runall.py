"""runall.py <out> [--native]: as runs.py, but all the cases in one program, which is much lighter: each between two marks."""
import os,sys,subprocess,re,shutil
out=os.path.abspath(sys.argv[1]); H=os.path.expanduser('~/build/frog-wt/typescript-out'); native='--native' in sys.argv
env=dict(os.environ,PATH='/opt/homebrew/opt/coreutils/libexec/gnubin:/opt/homebrew/bin:/usr/bin:/bin:/usr/sbin:/sbin',CC='/usr/bin/clang',FROGLET_CC='/usr/bin/clang',
 USERPROFILE=H+'/tshome',FROG_REPO_ROOT=os.path.expanduser('~/build/frog-main/snapts'),FROG_JOBS='2',NO_COLOR='1')
frog=lambda *a: subprocess.run(['nice','-n','10',os.path.expanduser('~/build/frog-main/frogts')]+list(a),capture_output=True,text=True,errors='replace',env=env,stdin=subprocess.DEVNULL,timeout=6000)
files=[f for f in open(out+'/files').read().split('\n') if f]; ok=0; todo={}
name=lambda f:'/'.join(f.split('/')[-2:])
for i,f in enumerate(files):
    b=f[:-3]; o='%s/case%d'%(out,i); want=b+'.expected'
    if not os.path.exists(o+'.flet'):
        s=open(o+'.said').read() if os.path.exists(o+'.said') else 'nothing written'
        if os.path.exists(want) or 'CRASH' in s or s=='nothing written': print('== REFUSED',name(f),'\n'+s[:900])
        else: ok+=1; print('-- refused',name(f),'|',' // '.join(x for x in s.split('\n') if x.startswith('error'))[:300])
    elif not os.path.exists(want): print('== ACCEPTED',name(f),o)
    else: todo[i]=f
d=out+'/all'; shutil.rmtree(d,ignore_errors=True); os.makedirs(d); said={}
alone=[i for i in todo if re.search(r'^\s*(import|export .* from)\b',open(todo[i]).read(),re.M)]
rest=[i for i in todo if i not in alone]
for i in rest:
    shutil.copy(todo[i],'%s/x%d.ts'%(d,i)); open('%s/m%d.ts'%(d,i),'w').write('console.log("<<<%d>>>");\n'%i); open('%s/e%d.ts'%(d,i),'w').write('console.log("<<<end>>>");\n')
def main(ids):
    """One program of TypeScript that imports them all, written by the front end as one file of Froglet."""
    open(d+'/main.ts','w').write(''.join('import "./m%d.ts";\nimport "./x%d.ts";\nimport "./e%d.ts";\n'%(i,i,i) for i in ids)+'console.log("done");\n')
    here=os.path.dirname(os.path.abspath(__file__)); os.makedirs(d+'/w',exist_ok=True)
    if not os.path.exists(d+'/w/jsrt.flet'): os.symlink(here+'/stage/work/runtime/typescript.flet',d+'/w/jsrt.flet')
    for x in ('flet','said'):
        if os.path.exists(d+'/w/case0.'+x): os.remove(d+'/w/case0.'+x)
    r=subprocess.run(['nice','-n','10',here+'/tsw',d+'/w',d+'/main.ts'],capture_output=True,text=True)
    if not os.path.exists(d+'/w/case0.flet'):
        s=open(d+'/w/case0.said').read() if os.path.exists(d+'/w/case0.said') else r.stdout+r.stderr
        return s,None
    return '',d+'/w/case0.flet'
def where(text,at):
    k=0
    for n,l in enumerate(text.split('\n')[:at],1):
        m=re.match(r'// x(\d+)\.ts',l); k=int(m[1]) if m else k
    return k
got={}; ways=['run']+([] if native else ['--vm']); fresh=True
while rest:
    # What does not compile is taken out, and what stops the program ends what is run at once: the others run again.
    s,p=main(rest); bad={}
    if p is None:
        print('TOGETHER REFUSED',s[:1500])
        for m in re.finditer(r'/x(\d+)\.ts',s): bad[int(m[1])]=[s[:900]]
        if not bad: break
        said.update(bad); rest=[i for i in rest if i not in bad]; continue
    r=frog(*(ways+[p])); t=r.stderr
    if 'Compilation failed' in t+r.stdout:
        text=open(p).read()
        for q in re.split(r'\n(?=error )',r.stdout+t):
            m=re.search(r'--> \S*case0\.flet:(\d+)',q)
            if m and q.lstrip().startswith('error'): bad.setdefault(where(text,int(m[1])),[]).append(q)
        if not bad: print('CHECK SAYS',(r.stdout+t)[:3000]); break
        said.update(bad); rest=[i for i in rest if i not in bad]; continue
    last=None; parts=re.split(r'<<<(\d+|end)>>>\n',r.stdout)
    for a,b in zip(parts[1::2],parts[2::2]):
        if a!='end': last=int(a); got[last]=[b,False]
        elif last is not None: got[last][1]=True
    if r.returncode==0: break
    if last is None: print('RUN SAYS',r.returncode,r.stdout[-500:],r.stderr[:3000]); break
    got[last]=[got[last][0]+'<stopped> '+r.stderr[:900],True]; rest=rest[rest.index(last)+1:]
for i,p in sorted(said.items()): print('== WRONG',name(todo.get(i,'?')),'%s/case%d'%(out,i),'\n'+'\n'.join(p)[:1400])
for i in alone:
    r=frog(*(ways+['%s/case%d.flet'%(out,i)])); got[i]=[r.stdout+(r.stderr[:900] if r.returncode else ''),True]
for i,f in todo.items():
    if i in said: continue
    w=open(f[:-3]+'.expected').read().rstrip().split('\n'); g=got.get(i,['<not run>'])[0].rstrip().split('\n')
    if w==g: ok+=1; print('ok',name(f)); continue
    l=['%d want %s\n     got  %s'%(k+1,w[k] if k<len(w) else '<end>',g[k] if k<len(g) else '<end>') for k in range(max(len(w),len(g))) if (w[k] if k<len(w) else None)!=(g[k] if k<len(g) else None)]
    print('== DIFF',name(f),'%s/case%d'%(out,i),'\n'+'\n'.join(l[:8]))
print(ok,'of',len(files))
