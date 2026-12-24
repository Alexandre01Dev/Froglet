"""messages.py <bench>: for each .refused of cases/syntax and review/syntax, what was asked and what tswrite said, when they differ."""
import glob,os,re,sys
H=os.path.expanduser('~/build/frog-wt/typescript-out/'); B=H+sys.argv[1]+'/out/'
said={}
for f in glob.glob(B+'case*.said'):
    t=open(f,encoding='utf-8',errors='replace').read()
    m=re.search(r'(?:error )?(\w+): (.*)\n\s*--> (.*?):(\d+):(\d+)',t)
    if m: said.setdefault(m[3],(m[2],m[4]+':'+m[5],t.count('--> ')))
    else: print('??',f,t[:200])
n=0
for f in sorted(glob.glob(H+'cases/syntax/**/*.refused',recursive=True)+glob.glob(H+'review/syntax/*.refused')):
    want=open(f,encoding='utf-8').read().strip(); src=f[:-8]+'.ts'
    got=said.get(src)
    if got is None: print('NOT SAID',f.split('/typescript-out/')[1],'|',want); continue
    line='%s (%s)'%(got[0],got[1])
    if line!=want or got[2]!=1: print(f.split('/typescript-out/')[1],'\n   want',want,'\n   got ',line,'x%d'%got[2])
    else: n+=1
print(n,'as said')
