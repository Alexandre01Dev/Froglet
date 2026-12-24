"""Assembles frog's sources into tools-syntax/src and checks them with the frog at hand (no build): one at a time with the benches, at low priority."""
import os,subprocess,fcntl,sys,time
H=os.path.expanduser('~/build/frog-wt/typescript-out'); S=H+'/tools-syntax/src'
env=dict(os.environ,PATH='/opt/homebrew/opt/coreutils/libexec/gnubin:/opt/homebrew/bin:/usr/bin:/bin:/usr/sbin:/sbin',USERPROFILE=H+'/tshome',
 FROG_REPO_ROOT=os.path.expanduser('~/build/frog-main/snapts'),NO_COLOR='1',FROG_JOBS='2')
subprocess.run(['bash',os.path.expanduser('~/build/froglet-site/.work/outils/calm.sh'),'70','60'])
lock=open(H+'/one.lock','w'); fcntl.flock(lock,fcntl.LOCK_EX)
subprocess.run(['nice','-n','10','bash',os.path.expanduser('~/build/frog-wt/typescript/Tools/FrogCliSelfHost/assemble.sh'),S],env=env,stdout=subprocess.DEVNULL)
t=time.time()
r=subprocess.run(['nice','-n','10',os.path.expanduser('~/build/frog-main/frogts'),'check','--no-fix','--format','agent','main.flet'],cwd=S,env=env,capture_output=True,text=True,errors='replace',stdin=subprocess.DEVNULL)
print('exit',r.returncode,'%.0f s'%(time.time()-t)); print((r.stdout+r.stderr)[:20000])
