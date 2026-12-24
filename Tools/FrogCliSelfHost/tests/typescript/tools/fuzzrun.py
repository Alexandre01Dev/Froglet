"""fuzzrun.py <seed> <count>: writes a random program, takes out the tests that frog refuses (their messages are counted), runs the rest and compares."""
import os,sys,re,subprocess,collections,shutil
TOP='top' in sys.argv; sys.argv=[x for x in sys.argv if x!='top']; seed,count=sys.argv[1],sys.argv[2]; here=os.path.dirname(os.path.abspath(__file__)); H=os.path.expanduser('~/build/frog-wt/typescript-out'); d='%s/fuzz/s%s'%(here,seed)
env=dict(os.environ,PATH='/opt/homebrew/opt/coreutils/libexec/gnubin:/opt/homebrew/bin:/usr/bin:/bin:/usr/sbin:/sbin',CC='/usr/bin/clang',FROGLET_CC='/usr/bin/clang',
 USERPROFILE=H+'/tshome',FROG_REPO_ROOT=os.path.expanduser('~/build/frog-main/snapts'),FROG_JOBS='2',NO_COLOR='1')
shutil.rmtree(d,ignore_errors=True); os.makedirs(d); os.symlink(here+'/stage/work/runtime/typescript.flet',d+'/jsrt.flet')
ts=d+'/f.ts'; subprocess.run([sys.executable,'-I',here+'/fuzz.py',seed,count,ts]+(['top'] if TOP else []),check=True)
said=collections.Counter(); where={}
def drop(bad):
    if TOP:
        parts=re.split(r'(?m)^(?=// t\d+$)',open(ts).read())
        open(ts,'w').write(''.join(x for x in parts if not any(x.startswith('// %s\n'%b) for b in bad))); return
    L=open(ts).read().split('\n'); out=[]; skip=False
    for i,l in enumerate(L):
        m=re.match(r'function (t\d+)\(',l)
        if m: skip=m[1] in bad
        if skip or any('"%s"'%b[1:]+', ' in l and l.startswith('trace = ""') for b in bad):
            if l=='}': skip=False
            continue
        out.append(l)
    open(ts,'w').write('\n'.join(out))
def owner(n):
    for l in reversed(open(ts).read().split('\n')[:n]):
        m=re.match(r'// (t\d+)$' if TOP else r'function (t\d+)\(',l)
        if m: return m[1]
while True:
    for f in os.listdir(d):
        if f.startswith('case'): os.remove(d+'/'+f)
    subprocess.run(['nice','-n','10',here+'/tsw',d,ts])
    if os.path.exists(d+'/case0.flet'): break
    if not os.path.exists(d+'/case0.said'): sys.exit('nothing written')
    t=open(d+'/case0.said').read(); bad=set()
    for m in re.finditer(r'error \w+: (.*)\n\s+--> \S*?:(\d+):(\d+)\n(.*)',t):
        o=owner(int(m[2])); bad.add(o); said[m[1]]+=1; where.setdefault(m[1],'%s:%s %s'%(m[2],m[3],m[4].strip()[:160]))
    if not bad or None in bad: sys.exit(t[:2000])
    drop(bad)
for k,v in said.most_common(): print('refused %3d %s   | %s'%(v,k,where[k]))
want=subprocess.run(['node','--experimental-strip-types',ts],capture_output=True,text=True,env=env).stdout.split('\n')
g={}; stopped={}; whole=open(d+'/case0.flet').read()
while True:
    r=subprocess.run(['nice','-n','10',os.path.expanduser('~/build/frog-main/frogts'),'run',*(sys.argv[3:] or ['--vm']),d+'/case0.flet'],capture_output=True,text=True,errors='replace',env=env,stdin=subprocess.DEVNULL)
    if 'Compilation failed' in r.stdout+r.stderr: print((r.stdout+r.stderr)[:6000]); break
    got=[l for l in r.stdout.split('\n') if l]; g.update({l.split(' ')[0]:l for l in got})
    if r.returncode==0 or len(stopped)>12: break
    todo=[l.split(' ')[0] for l in want if l and l.split(' ')[0] not in g]
    if not todo: break
    g[todo[0]]='stopped: '+r.stderr.strip()[:200]; stopped[todo[0]]=1
    # What has run is taken out: only the lines that call the tests go.
    f=open(d+'/case0.flet').read().split('\n'); done=set(g)
    k=[i for i,l in enumerate(f) if l=='trace = "";' or l.startswith('trace = "";')]
    out=[]; i=0
    while i<len(f):
        if i in k:
            j=next((x for x in k if x>i),len(f)); part=f[i:j]
            m=re.search(r'"(\d+)"',"\n".join(part)); fn=next((x for x,l in enumerate(part) if l.startswith('fun t')),len(part))
            if m and m[1] in done: out+=part[fn:]
            else: out+=part
            i=j
        else: out.append(f[i]); i+=1
    open(d+'/case0.flet','w').write('\n'.join(out))
open(d+'/case0.flet','w').write(whole); bad=0
for l in want:
    k=l.split(' ')[0]
    if l and g.get(k)!=l: bad+=1; print('DIFF t%s\n  node %s\n  frog %s'%(k,l[:400],(g.get(k) or '-')[:400]))
print(seed,len(want)-1-bad,'of',len(want)-1)
