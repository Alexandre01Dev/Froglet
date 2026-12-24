"""bench.py <bench folder> [--build] [--native] [--show] [pattern...]: writes each case's Froglet with <bench>/tswrite and runs it with frog's
virtual machine (--native: machine code), against Node's <name>.expected; a <name>.refused must be refused. --build makes tswrite again first;
--show prints the Froglet written. A pattern is a part of <reader>/<case>; without one, every case of ../review and the tests of the repository that one .ts makes."""
import os,sys,glob,subprocess,fcntl,concurrent.futures as cf
H=os.path.expanduser('~/build/frog-wt/typescript-out'); B=os.path.abspath(sys.argv[1]); a=sys.argv[2:]
flags={x for x in a if x.startswith('--')}; pats=[x for x in a if not x.startswith('--')]
frog=os.path.expanduser('~/build/frog-main/frogts')
env=dict(os.environ,PATH='/opt/homebrew/opt/coreutils/libexec/gnubin:/opt/homebrew/bin:/usr/bin:/bin:/usr/sbin:/sbin',CC='/usr/bin/clang',FROGLET_CC='/usr/bin/clang',
 USERPROFILE=H+'/tshome',FROG_REPO_ROOT=os.path.expanduser('~/build/frog-main/snapts'),FROG_JOBS='2',NO_COLOR='1')
def run(cmd,t=280,cwd=B): return subprocess.run(['nice','-n','10']+cmd,capture_output=True,text=True,errors='replace',timeout=t,env=env,cwd=cwd,stdin=subprocess.DEVNULL)
# The Mac stopped by itself under its load: one run of this bench at a time over all bench folders, and the heavy ones wait for a calm moment.
if flags&{'--build','--native'} or not pats:
    calm=os.path.expanduser('~/build/froglet-site/.work/outils/calm.sh')
    if os.path.exists(calm): subprocess.run([calm,'40','300'])
lock=open(H+'/one.lock','w')
try: fcntl.flock(lock,fcntl.LOCK_EX|fcntl.LOCK_NB)
except OSError: print('another run of the bench is going on: waiting for it',file=sys.stderr,flush=True); fcntl.flock(lock,fcntl.LOCK_EX)
if '--build' in flags:
    r=run([frog,'build','--native','--dev','--entry','main','-o','tswrite','tswrite.flet'],900)
    if r.returncode: sys.exit('BUILD FAILED\n'+(r.stdout+r.stderr)[:6000])
fs=[f for f in glob.glob(H+'/review/*/*.ts')+glob.glob(H+'/cases/**/*.ts',recursive=True) if os.path.exists(f[:-3]+'.expected') or os.path.exists(f[:-3]+'.refused')]
T=os.path.expanduser('~/build/frog-wt/typescript/Tools/FrogCliSelfHost/tests/foreign/'); want={}
for d in sorted(os.listdir(T)):
    c=T+d+'/command'
    if d.startswith('typescript-') and os.path.exists(c):
        l=open(c).read().split('\n')
        if len([x for x in l if x.strip()])==1 and l[0].startswith('run ') and l[0].endswith('.ts') and os.path.exists(T+d+'/expected.txt'):
            f=T+d+'/'+l[0][4:]; fs.append(f); want[f]=T+d+'/expected.txt'
short=lambda f: f.split('/review/')[-1].split('/foreign/')[-1].split('/cases/')[-1]
fs=sorted(f for f in fs if not pats or any(p in short(f) for p in pats))
os.makedirs(B+'/out',exist_ok=True)
for f in glob.glob(B+'/out/case*'): os.remove(f)
r=run(['./tswrite','out']+fs,120)
if r.returncode: print('tswrite stopped:',r.returncode,(r.stdout+r.stderr)[-600:])
def one(i):
    f=fs[i]; o=f'{B}/out/case{i}'
    if '--show' in flags and os.path.exists(o+'.flet'): print('######',f,'\n'+open(o+'.flet').read())
    refused=os.path.exists(f[:-3]+'.refused')
    if not os.path.exists(o+'.flet'):
        s=open(o+'.said').read() if os.path.exists(o+'.said') else 'nothing written'
        return ('ok' if refused and 'CRASH' not in s else 'REFUSED'),(open(f[:-3]+'.refused').read() if refused else ''),s
    if refused: return 'ACCEPTED',open(f[:-3]+'.refused').read(),''
    w=open(want.get(f,f[:-3]+'.expected')).read()
    try: r=run([frog,'run']+([] if '--native' in flags else ['--vm'])+[o+'.flet'],280,os.path.dirname(f))
    except subprocess.TimeoutExpired: return 'TIMEOUT',w,''
    got=r.stdout+r.stderr if f in want else r.stdout
    if got.rstrip()==w.rstrip(): return 'ok','',''
    return ('DIFF' if r.returncode==0 else 'FAILED %d'%r.returncode),w,r.stdout+('\n--err--\n'+r.stderr if r.stderr else '')
n=0; bad=[]
with cf.ThreadPoolExecutor(1) as ex:
    for i,(v,w,g) in enumerate(ex.map(one,range(len(fs)))):
        if v=='ok': n+=1; continue
        name=short(fs[i]); bad.append(v.split()[0]+' '+name)
        print('==== %s %s\n-- want\n%s\n-- got\n%s'%(v,name,w.rstrip()[:700],g.rstrip()[:900]),flush=True)
print('ok',n,'of',len(fs)); print('\n'.join(sorted(bad)) if len(bad)>3 else '')
