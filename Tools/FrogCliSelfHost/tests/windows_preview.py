"""Run with python windows_preview.py <native frog.exe> on a Windows build host."""
from pathlib import Path
import json
import os
import shutil
import subprocess
import sys
import tempfile

repo = Path(__file__).resolve().parents[3]
frog = Path(sys.argv[1]).resolve()
examples = repo/'Site/examples'
env = dict(os.environ)
env['PATH'] = os.pathsep.join(folder for folder in env['PATH'].split(os.pathsep)
                              if not (Path(folder)/'mktemp.exe').is_file())


def check(cwd, args, expected='', status=0):
    result = subprocess.run([frog, *args.split()], cwd=cwd, env=env, capture_output=True,
                            timeout=200, encoding='utf-8', errors='replace')
    text = result.stdout + result.stderr
    assert "\x1b[" not in text, "unexpected terminal codes in redirected output"
    if result.returncode != status or expected not in text:
        raise AssertionError(f'{args} returned {result.returncode}\n{text[-1600:]}')
    print(f'PASS {cwd.name} {args} ({status})', flush=True)
    return result.stdout


with tempfile.TemporaryDirectory(prefix="frog preview é ") as folder:
    root = Path(folder)
    env['TEMP'] = env['TMP'] = folder
    check(root, 'repositories', 'Package registries')
    env.pop('FROG_REGISTRY', None)
    env['FROG_HOME'] = str(root/'isolated-home')
    assert json.loads(check(root, 'repositories --json'))['active'] == 'https://frogpkg.com'
    check(root, 'setup --only registry --yes --registry https://registry.example.org')
    assert json.loads(check(root, 'repositories --json'))['active'] == 'https://registry.example.org'
    env['FROG_REGISTRY'] = 'https://override.example.org'
    assert json.loads(check(root, 'repositories --json'))['active'] == env['FROG_REGISTRY']
    check(root, 'repositories --registry https://flag.example.org', 'https://flag.example.org')
    env.pop('FROG_REGISTRY')
    env.pop('FROG_HOME')
    check(root, 'unknown-subcommand', '→ Help: frog help', 64)
    check(root, 'new hello')
    hello = root/'hello'
    manifest = hello/'project.pad'
    original = manifest.read_bytes()
    check(root, 'new hello', status=1)
    assert manifest.read_bytes() == original
    check(hello, 'migrate --check')
    check(hello, 'check --no-fix')
    check(hello, 'run --vm', 'Hello, world!')
    check(hello, 'run', 'Hello, world!')
    check(hello, 'test', 'testGreet')
    check(hello, 'test --filter Greet', 'testGreet')
    check(hello, 'build')
    check(hello, 'build --lib greeting.flet -o build/greeting', 'hello_greet')
    check(hello, 'install')
    check(hello, 'install --frozen')
    check(hello, 'ai list')
    check(root, 'new demo.units --template lib')
    message = check(root/'units', 'publish --dry-run', 'Dry run. Nothing published.')
    assert 'Documentation package of demo.units 0.0.1' in message
    assert not list(root.glob('frog-????????????????????????????????'))
    check(root, 'doctor --toolchain', 'frog build --target web')
    check(root, 'new screen --ui')
    check(root/'screen', 'build --target web ui -o out')
    for ext in ['css', 'js', 'html']:
        assert (root/'screen/out'/('app.' + ext)).is_file()
    for case in ['reference/spec-differences/defer-finally', 'reference/types/optional-result/question-cleanup',
                 'std/process/no-capability', 'canon/crypto/agree']:
        project = root/Path(case).name
        shutil.copytree(examples/case, project)
        if case.startswith('canon/'):
            (project/'project.pad').write_text('project demo {\n include std\n native frogsys\n}\n')
            modules = project/'canon'
            modules.mkdir()
            for name in ['crypto', 'sys', 'text']:
                package = repo/'Packages/canon'/name
                shutil.copyfile(package/(name+'.flet'), modules/(name+'.flet'))
                if (package/name).is_dir():
                    shutil.copytree(package/name, modules/name)
            check(project, 'check --no-fix main.flet')
        elif case.startswith('std/'):
            check(project, 'check --no-fix main.flet', 'FLET4202', 1)
        else:
            for suffix in ['', ' --vm']:
                actual = check(project, 'run main.flet'+suffix)
                assert actual.splitlines() == (project/'expected.txt').read_text().splitlines(), actual
    nested = root/'nested'
    nested.mkdir()
    (nested/'main.flet').write_text("""
fun visit(): String {
    defer print("outer");
    try {
        defer print("middle");
        try {
            defer print("inner");
            return "done";
        } finally { print("first"); }
    } finally { print("second"); }
}
print(visit());
""")
    check(nested, 'run main.flet --vm', 'inner\nfirst\nmiddle\nsecond\nouter\ndone')

    # A local project-file command needs both the grant in the lock and the
    # manifest's explicit folders. Its relative paths belong to the caller.
    app = root/'owner'
    tool = root/'tool'
    app.mkdir()
    tool.mkdir()
    (app/'project.pad').write_text("""project owner {
    include std
    capability fs-read "."
    capability fs "generated"
    dependencies { demo.tool { path = "../tool" } }
}
""")
    (tool/'project.pad').write_text("""project demo.tool {
    version = "0.0.1"
    include std
    capabilities fs
    commands { sample { function = main, description = "Read the caller's file" } }
    sandbox { fs = [project] }
}
""")
    (app/'hello.txt').write_text('project file')
    (tool/'tool.flet').write_text("""include std.fs as fs;
export fun main(args: List<String>): Int {
    print(fs.readText("hello.txt"));
    return 0;
}
""")
    check(app, 'install --allow-capability fs')
    check(app, 'x sample', 'project file')
    lock = app/'frog.lock'
    original = lock.read_text()
    lock.write_text(original.replace('"fs"', '"net"'))
    check(app, 'x sample', 'reviewed', 1)
    lock.write_text(original)
    package = tool/'project.pad'
    original = package.read_text()
    package.write_text(original.replace('[project]', '[cwd]'))
    check(app, 'x sample', 'reviewed', 1)
    package.write_text(original)
    owner = app/'project.pad'
    owner.write_text(owner.read_text().replace('"generated"', '"../other"'))
    check(app, 'x sample', 'reviewed', 1)
