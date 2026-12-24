"""cases.py <frog> <work folder> [--native] [--vm] [--alone] [pattern...]: the cases of review/ and cases/ with a whole frog, against what Node prints.

A <name>.refused must be refused with a message of TypeScript, and a <name>.expected must be what the program prints. The programs run forty at a
time, each as a file that one program imports, and one that gives something else runs again alone, which has the last word; --alone runs each alone
from the start. A pattern is a part of <folder>/<name>. Exit 0 when every case gave what is asked."""
import glob, os, re, shutil, subprocess, sys
here = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
flags = [x for x in sys.argv[1:] if x.startswith('--')]
given = [x for x in sys.argv[1:] if not x.startswith('--')]
if len(given) < 2:
    sys.exit('usage: cases.py <frog> <work folder> [--native] [--vm] [--alone] [pattern...]')
frog, work, patterns = os.path.abspath(given[0]), os.path.abspath(given[1]), given[2:]
ways = [x for x in flags if x != '--alone']
os.makedirs(work + '/home', exist_ok=True)
env = dict(os.environ, USERPROFILE=work + '/home', FROG_REPO_ROOT=os.path.abspath(here + '/../../../..'), NO_COLOR='1')
env.setdefault('FROG_JOBS', '2')


def call(arguments, folder, limit=900):
    try:
        r = subprocess.run([frog] + arguments, cwd=folder, env=env, stdin=subprocess.DEVNULL, capture_output=True, text=True, errors='replace', timeout=limit)
        return r.returncode, r.stdout, r.stderr
    except subprocess.TimeoutExpired:
        return -1, '', 'not finished after %d seconds' % limit


def alone(path):
    code, out, err = call(['run'] + ways + [path], os.path.dirname(path))
    want = open(path[:-3] + '.expected').read()
    return '' if out.rstrip() == want.rstrip() else 'exit %d\n-- want\n%s\n-- got\n%s\n%s' % (code, want.rstrip()[:900], out.rstrip()[:900], err.strip()[:900])


def together(paths):
    """The cases among `paths` that gave what is asked, in one program that imports them all."""
    folder = work + '/together'
    shutil.rmtree(folder, ignore_errors=True)
    os.makedirs(folder)
    main = ''
    for i, path in enumerate(paths):
        shutil.copy(path, '%s/x%d.ts' % (folder, i))
        open('%s/m%d.ts' % (folder, i), 'w').write('console.log("<<<%d>>>");\n' % i)
        main += 'import "./m%d.ts";\nimport "./x%d.ts";\n' % (i, i)
    open(folder + '/last.ts', 'w').write('console.log("<<<end>>>");\n')
    open(folder + '/main.ts', 'w').write(main + 'import "./last.ts";\n')
    parts = re.split(r'(?m)^<<<(\w+)>>>\n', call(['run'] + ways + ['main.ts'], folder)[1])
    good = []
    for mark, text in list(zip(parts[1::2], parts[2::2])):
        if mark != 'end' and text.rstrip() == open(paths[int(mark)][:-3] + '.expected').read().rstrip():
            good.append(paths[int(mark)])
    return good


name = lambda path: os.path.relpath(path, here)
found = sorted(glob.glob(here + '/review/*/*.ts') + glob.glob(here + '/cases/*/*.ts'))
found = [x for x in found if not patterns or any(p in name(x) for p in patterns)]
wrong = {}
refused = [x for x in found if os.path.exists(x[:-3] + '.refused')]
printed = [x for x in found if os.path.exists(x[:-3] + '.expected')]
for path in refused:
    code, out, err = call(['check', '--no-fix', path], os.path.dirname(path))
    if code == 0:
        wrong[path] = 'accepted, and it must be refused: ' + open(path[:-3] + '.refused').read().strip()[:300]
    elif 'FLET1369' in out + err or not re.search(r'FLET1[0-9]{3}', out + err):
        wrong[path] = 'not refused as it must be:\n' + (out + err).strip()[:900]
good = set()
if '--alone' not in flags:
    # One that imports a file of its own stays in its folder.
    fit = [x for x in printed if not re.search(r'(?m)^\s*(import|export .* from)\b', open(x).read())]
    for i in range(0, len(fit), 40):
        good.update(together(fit[i:i + 40]))
        print('%d of %d' % (min(i + 40, len(fit)), len(fit)), file=sys.stderr, flush=True)
for path in printed:
    if path not in good:
        said = alone(path)
        if said:
            wrong[path] = said
for path in sorted(wrong):
    print('==== %s\n%s' % (name(path), wrong[path]))
print('%d of %d cases gave what is asked' % (len(found) - len(wrong), len(found)))
for path in sorted(wrong):
    print('  ' + name(path))
sys.exit(1 if wrong else 0)
