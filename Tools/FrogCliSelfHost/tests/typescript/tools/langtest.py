"""langtest.py [--build]: TsLanguage.flet asked as the compiler asks it (langtest.flet), over the folders of the repository's tests and more."""
import os,sys,shutil,subprocess,fcntl
H=os.path.expanduser('~/build/frog-wt/typescript-out'); S=H+'/tools-syntax/src'; W=H+'/tools-syntax/host'
T=os.path.expanduser('~/build/frog-wt/typescript/Tools/FrogCliSelfHost/tests/foreign/typescript-')
env=dict(os.environ,PATH='/opt/homebrew/opt/coreutils/libexec/gnubin:/opt/homebrew/bin:/usr/bin:/bin:/usr/sbin:/sbin',CC='/usr/bin/clang',FROGLET_CC='/usr/bin/clang',USERPROFILE=H+'/tshome',
 FROG_REPO_ROOT=os.path.expanduser('~/build/frog-main/snapts'),NO_COLOR='1',FROG_JOBS='2')
run=lambda c,**k: subprocess.run(['nice','-n','10']+c,cwd=S,env=env,stdout=subprocess.PIPE,stderr=subprocess.STDOUT,text=True,errors='replace',stdin=subprocess.DEVNULL,**k)
lock=open(H+'/one.lock','w'); fcntl.flock(lock,fcntl.LOCK_EX)
if '--build' in sys.argv:
    subprocess.run(['bash',os.path.expanduser('~/build/froglet-site/.work/outils/calm.sh'),'60','120'])
    run(['bash',os.path.expanduser('~/build/frog-wt/typescript/Tools/FrogCliSelfHost/assemble.sh'),S])
    shutil.copy(H+'/tools-syntax/langtest.flet',S+'/langtest.flet')
    r=run([os.path.expanduser('~/build/frog-main/frogts'),'build','--native','--dev','--entry','main','-o','langtest','langtest.flet'])
    print(r.stdout[-3000:])
    if r.returncode: sys.exit('BUILD FAILED')
cases=[('shared','-','left.ts alone.ts right.ts'),('shared','-','money.ts cart.ts'),('shared','-','cart.ts money.ts'),
 ('shared','-','=app.ts alone.ts'),('said-once','-','cart.ts money.ts'),('said-once','-','money.ts cart.ts'),
 ('files','-','=app.ts'),('files','-','left.ts all.ts right.ts food/cart.ts even.ts'),('refused','-','=refused.ts cart.ts'),('project','-','src/lib/index.ts src/lib/models.ts src/app.ts')]
lines=[]
for n,p,f in cases:
    d=W+'/'+n; shutil.rmtree(d,ignore_errors=True); shutil.copytree(T+n,d); lines.append(' '.join([d,p,f]))
open(W+'/cases','w').write('\n'.join(lines)+'\n')
r=run([S+'/langtest',W+'/cases'],timeout=200); print(r.returncode); print(r.stdout)
