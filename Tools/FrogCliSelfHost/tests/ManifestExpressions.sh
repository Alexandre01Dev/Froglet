#!/usr/bin/env bash
# Tools/FrogCliSelfHost/tests/ManifestExpressions.sh <native frog> <work folder>
set -euo pipefail
root=$(cd "$(dirname "$0")/../../.." && pwd)
mkdir -p "$2"
python3 -I - "$1" "$2" "$root" <<'PY'
import os, pathlib, shutil, subprocess, sys, tempfile

frog, work, root = (pathlib.Path(arg).resolve() for arg in sys.argv[1:])
base = pathlib.Path(tempfile.mkdtemp(dir=work))
folder = base / "demo"
shutil.copytree(root / "Examples/modular/manifest", folder)
home = base / "home"
home.mkdir()
env = dict(os.environ, HOME=str(home), USERPROFILE=str(home), FROG_CWD=str(folder), PWD=str(folder), MODE="prod")
env.pop("FROG_PAD_ROOT", None)
manifest = folder / "project.pad"
original = manifest.read_text()
policy = folder / "policy.flet"
function = policy.read_text()
secret = "NEVER_PRINT_123456"
checks = 0

def run(*args, expected=None, refusal=None):
    global checks
    p = subprocess.run([frog, *args], cwd=folder, env=env, text=True, capture_output=True, timeout=45)
    assert secret not in p.stdout + p.stderr, args
    if refusal is None:
        assert p.returncode == 0, (args, p)
        if expected is not None:
            assert p.stdout.strip() == expected, (args, p)
    else:
        assert p.returncode != 0 and refusal in p.stderr and not p.stdout.strip(), (args, p)
    checks += 1

def change(body):
    manifest.write_text("project choices {\n    include std\n" + body + "\n}\n")

def refused(body):
    change(body)
    run("run", refusal="FLET1522")

run("run", refusal="FROG_PAD_ROOT")
imported = original.replace('include "', 'import "')
assert imported.count('import "') == 3 and "include std" in imported
manifest.write_text(imported)
run("run", refusal="FROG_PAD_ROOT")
run("config", "set", "version", "0.2.0")
assert all(line in manifest.read_text() for line in imported.splitlines())
manifest.write_text(original)
env["FROG_PAD_ROOT"] = str(base)
run("run", ".", refusal="FROG_PAD_ROOT")
env.pop("FROG_PAD_ROOT")
run("config", "set", "version", "0.3.0")
assert all(line in manifest.read_text() for line in original.splitlines()) and "0.3.0" in manifest.read_text()
manifest.write_text(original)
env["FROG_PAD_ROOT"] = str(folder)
run("run", expected="development")
manifest.write_text(imported)
run("run", expected="development")
manifest.write_text(original)
run("check", "--no-fix", "policy.flet")
data = folder / "settings.env"
data.rename(folder / ".env")
manifest.write_text(original.replace("settings.env", ".env"))
data = folder / ".env"
data.write_text("MODE=prod\nTOKEN=" + secret + "\n")
run("run", ".", expected="production")
manifest.write_text(imported.replace("settings.env", ".env"))
run("run", expected="production")
manifest.write_text(original.replace("settings.env", ".env"))
data.write_text("TOKEN=" + secret + "\n")
run("run", expected="development")
data.write_text("MODE=prod\nTOKEN=" + secret + "\n")
policy.write_text(function.replace('"prod"', '"release"'))
run("run", expected="development")
policy.write_text(function)
build = folder / "build.json"
build.write_text('{"dev":"release.flet","release":"dev.flet"}')
run("run", expected="development")
build.write_text('{"paths":{"release":"release.flet"},"enabled":true}')
inputs = 'include ".env" using interop.env as env\ninclude "build.json" using interop.json as build\n'
change(inputs + 'const mode = env.MODE ?? "dev"\nstartup = if (mode == "prod") build.paths.release else "dev.flet"')
run("run", expected="production")
change(inputs + 'startup = if (build.enabled) "dev.flet" else build.missing.value')
run("run", expected="development")
change('const name = null ?? "release.flet"\nstartup = name')
env.pop("FROG_PAD_ROOT")
run("run", expected="production")
env["FROG_PAD_ROOT"] = str(folder)
print("ok   trust, config edits, input changes, defaults, nested data, lazy choice and policy")

for fmt, text in [
    ("ini", "[paths]\nrelease-file=release.flet\n"),
    ("toml", '[paths]\nrelease-file = "release.flet"\n'),
    ("yaml", "paths:\n  release-file: release.flet\n"),
]:
    path = folder / ("settings." + fmt)
    path.write_text(text)
    binding = f'import "{path.name}" using interop.{fmt} as settings\n'
    change(binding + 'startup = settings.paths["release-file"]')
    run("run", expected="production")
    path.write_text(text.replace("release.flet", "dev.flet"))
    run("run", expected="development")
    path.write_text(text + text.splitlines(keepends=True)[1])
    refused(binding + 'startup = settings.paths["release-file"]')
for text in ['paths = {a = 1, a = 2}', 'paths.a = 1\npaths.a = 2',
             'paths = ' + '{a = ' * 65 + '1' + '}' * 65]:
    (folder / "settings.toml").write_text(text)
    refused('import "settings.toml" using interop.toml as settings\nstartup = "dev.flet"')
build.write_text('{"entry-points":[{"file":"dev.flet"},{"file":"release.flet"}]}')
change(inputs + 'startup = build["entry-points"][1].file')
run("run", expected="production")
change(inputs + 'startup = build["entry-points"][3] ?? "dev.flet"')
run("run", expected="development")
for access in ['build[0]', 'build["entry-points"]["0"]', 'build["entry-points"][-1]',
               'build["entry-points"][1.5]', 'build["entry-points"][env.MODE]', 'env["TOKEN"]']:
    refused(inputs + 'startup = ' + access)
data.write_text("MODE=prod\nENTRY=release.flet\nTOKEN=" + secret + "\n")
refused('import ".env" using interop.ini as settings\nstartup = settings.ENTRY')
# One logical input stays private through every data alias, even a later env declaration.
(folder / "shared.cfg").write_text("ENTRY=release.flet\nTOKEN=" + secret + "\n")
ini = 'include "shared.cfg" using interop.ini as cfg\n'
private = 'import "shared.cfg" using interop.env as vars\n'
for body in [private + ini + 'startup = cfg.ENTRY', ini + 'startup = cfg.ENTRY\n' + private]:
    change(body)
    run("check", "--no-fix", "--no-cache", refusal="FLET1522")
change(ini + private + 'startup = if (cfg.ENTRY == "release.flet") "dev.flet" else "release.flet"')
run("check", "--no-fix", "--no-cache")
change(ini + 'startup = cfg.ENTRY')
run("check", "--no-fix", "--no-cache")
build.write_text('{"paths":{"release":"release.flet"},"enabled":true}')
print("ok   INI, TOML, YAML, quoted keys, list indices and private data")

for text in ['const x = "dev.flet"\nconst x = "release.flet"', 'const x = y', 'const x = x',
             'import "../outside" using interop.env as env', 'import ".env" using interop.exe as env',
             'import ".env" using interop.env as env\ninclude "policy.flet" as env',
             'import ".env" using interop.env as env\nstartup = env.TOKEN',
             'import "policy.flet" as p\nstartup = p.other()',
             'startup = if ("false") "dev.flet" else "release.flet"',
             'startup = ' + '(' * 36 + '"dev.flet"' + ')' * 36,
             'startup = ("../escape.flet")', 'startup = ("/outside.flet")', 'startup = ("C:/outside.flet")',
             'include "../outside" using interop.env as env', 'include ".env" using interop.exe as env',
             'include "missing" using interop.env as env', 'include "policy.flet" as p\nstartup = p.entry("one")',
             'include "policy.flet" as p\nstartup = p.other()', 'include ".env" using interop.env as env\nstartup = env.TOKEN',
             'include ".env" using interop.env as env\nconst token = env.TOKEN\nstartup = token',
             'include "policy.flet" as p\ninclude ".env" using interop.env as env\nstartup = p.entry("prod", "dev.flet", env.TOKEN)',
             'include "build.json" using interop.json as build\nstartup = build.enabled',
             'include "build.json" using interop.json as build\nstartup = build.noSuchPath']:
    refused(text)
for bad in ['print("unexpected");', function + '\nprint("unexpected");', function + function,
            function.replace('release else dev', 'entry(mode, dev, release) else dev'),
            function.replace('return if', 'while (true) {} return if')]:
    policy.write_text(bad)
    refused('include "policy.flet" as p\nstartup = p.entry("dev", "dev.flet", "release.flet")')
policy.write_text(function)
for text in ['{"x":1,"x":2}', '[]', '{"x":', '{"path":"../escape.flet"}', '{"path":"dev.flet\\ninclude std"}']:
    build.write_text(text)
    refused('include "build.json" using interop.json as build\nstartup = build.path')
for text in ["MODE=prod\nMODE=" + secret, "MODE=" + "a" * 65536]:
    data.write_text(text)
    refused('include ".env" using interop.env as env\nstartup = if (env.MODE == "prod") "release.flet" else "dev.flet"')
for cache in [home / ".frog", folder / ".frog"]:
    assert not any(secret.encode() in p.read_bytes() for p in cache.rglob("*") if p.is_file()), cache
print("ok   malformed data, paths, policy restrictions, bounds and secret handling")

# A file overrides a valid startup choice, but still belongs to the project. Refuse
# the manifest before file lookup, compilation, a module dump or a fallback to main.
sub = folder / "src"
sub.mkdir()
(sub / "other.flet").write_text('print("explicit");\n')
commands = [("check", "--no-fix"), ("build", "--bytecode", "-o", "refused.fletbc"), ("run",), ("lower",)]
def entry_refused(reason):
    for args in commands:
        for path in ["src/other.flet", "src/absent.flet"]:
            run(*args, path, refusal=reason)
    assert not (folder / "refused.fletbc").exists()

change('const choice = "release.flet"\nstartup = choice\nstartup = choice')
for args in commands:
    run(*args, refusal="FLET1506")
    run(*args, ".", refusal="FLET1506")
entry_refused("FLET1506")
(folder / "main.flet").write_text('print("default entry");\n')
change(" " * 1048576)
run("check", "--no-fix", "--no-cache", "src/absent.flet", refusal="FLET1525")
change('import "build.json" using interop.json as paths\nstartup = paths.entry')
build.write_text('{"entry":"release.flet"}')
env.pop("FROG_PAD_ROOT")
entry_refused("FROG_PAD_ROOT")
run("check", "--replay-check", "src/other.flet", refusal="FROG_PAD_ROOT")
env["FROG_PAD_ROOT"] = str(sub)
run("run", "main.flet", refusal="FROG_PAD_ROOT")
env["FROG_PAD_ROOT"] = str(folder)
run("run", expected="production")
run("run", "src/other.flet", expected="explicit")
run("run", "src/absent.flet", refusal="file not found")
build.write_text('{"entry":false}')
entry_refused("FLET1522")
change('import "missing.flet" as policy\nstartup = policy.entry("dev.flet")')
entry_refused("FLET1522")
# Discovery uses the nearest project. Lowering a workbench document only needs
# its language mapping; it does not select a Froglet program's startup.
child = folder / "child"
shutil.copytree(root / "Examples/modular/translate", child)
(child / "main.flet").write_text('print("child");\n')
run("run", "child/main.flet", expected="child")
pad = child / "project.pad"
pad.write_text(pad.read_text().replace("include std", 'include std\n    import "missing.json" using interop.json as paths\n    startup = paths.entry'))
run("lower", "child/example.sums")
run("run", "child/main.flet", refusal="FROG_PAD_ROOT")
change("")
run("run", expected="default entry")
print("ok   explicit files, failed evaluations, conflicting startup and default entry")
print(checks, "invocations passed")
PY
