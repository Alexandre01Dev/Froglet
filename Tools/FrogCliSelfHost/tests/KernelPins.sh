#!/usr/bin/env bash
# KernelPins.sh <self-hosted frog> <scratch folder>
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
PYTHONPATH="$here" python3 -B - "$1" "$2" "$here" <<'PY'
from pathlib import Path
import hashlib, os, re, subprocess, sys, tempfile
from lsp_client import Program, server_env

frog, work, here = (Path(arg).resolve() for arg in sys.argv[1:])
work = Path(tempfile.mkdtemp(dir=work))
root = work / "cases" / "pins"
root.mkdir(parents=True)
examples = here.parents[2] / "Examples/modular"
env = dict(os.environ, HOME=str(work), USERPROFILE=str(work), PWD=str(root), FROG_CWD=str(root))
for name in ("FROG_KERNEL_PINS", "FROG_NO_CACHE"):
    env.pop(name, None)

def install(name):
    files = {f.name: f.read_text() for f in (examples / name).iterdir() if f.is_file() and f.suffix != ".md"}
    for key, text in files.items():
        (root / key).write_text(text)
    return files

def run(pins, *args, fail=None):
    settings = env if pins is None else dict(env, FROG_KERNEL_PINS=pins)
    p = subprocess.run([frog, *args], cwd=root, env=settings, text=True, capture_output=True, timeout=60)
    if fail:
        assert p.returncode and fail in p.stderr, (args, fail, p)
        if args[0] == "lower":
            assert not p.stdout, p
        return p.stderr
    assert not p.returncode, (args, p)
    return p.stdout

def review():
    msg = run("review", "lower", source, fail="execution refused")
    return re.search(r"kernel review: sha256:([a-f0-9]{64}) ", msg)[1]

source, grammar, kernel = "totals.calc", "calc.fgram", "extend.flet"
files = install("kernel-extension")
files[grammar], operations = files[grammar].split("operations calc {")
body, lower = operations.split("lower {")
files[grammar] += 'include "ops.fgram"\nlower {' + lower
files["ops.fgram"] = "// 🐸\noperations calc {" + body
for name, text in files.items():
    (root / name).write_text(text)
pin = review()
fields = ["frog-kernel-vm/1", "calc", "2.0.0", "extend", str(root / "project.pad"), files["project.pad"],
          str(root / grammar), files[grammar], kernel, str(root / kernel), files[kernel], "", "", files[kernel],
          "file", str(root / "ops.fgram"), files["ops.fgram"]]
packed = "".join(f"{len(s.encode('utf-16-le')) // 2}:{s}" for s in fields).encode()
assert pin == hashlib.sha256(packed).hexdigest(), (pin, fields)
assert run(pin, "lower", source) == run(None, "lower", source)
wrong = "0" * 64
assert "6 * 7" in run(wrong + "," + pin, "lower", source)
for bad in ("", "review,", pin[:-1], pin + ",", pin + "," + "X"*64, ",".join([pin]*65)):
    run(bad, "lower", source, fail="FROG_KERNEL_PINS expects")
for name in (grammar, kernel, "project.pad", "ops.fgram"):
    (root / name).write_text(files[name] + "\n")
    run(pin, "lower", source, fail="not approved")
    assert review() != pin
    (root / name).write_text(files[name])
assert review() == pin
print("ok   independent digest, boundaries, assembly, changes and restoration")

build = ("build", "--bytecode", "--verbose", source, "-o", "test.fletbc")
run(None, *build)
run(None, *build)
original = (root / "test.fletbc").read_bytes()
(root / "test.fletbc").unlink()
run(wrong, *build, fail="not approved")
assert not (root / "test.fletbc").exists()
run(pin, *build)
assert (root / "test.fletbc").read_bytes() == original
run("review", *build, fail="execution refused")
run(wrong, "check", "--no-fix", source, fail="not approved")
run(pin, "check", "--no-fix", source)
run(pin, "doc", grammar, fail="FLET1750")
run("review", "doc", grammar, "--declarations")
for f in work.rglob("record"):
    assert pin.encode() not in f.read_bytes()
print("ok   prior build, checks, bytecode, declarations and pin privacy")

files = install("kernel-self")
pin = review()
assert "6 * 7" in run(pin, "lower", source)
(root / "extend.calc").write_text("choose product   \n")
run(pin, "lower", source, fail="not approved")
(root / "extend.calc").write_text(files["extend.calc"])
project = Program(str(frog), str(work), "pins", files, env=dict(server_env(str(work)), FROG_KERNEL_PINS=pin))
try:
    def diagnostics(mark):
        return project.client.diagnostics(project.uri(grammar), mark, 10)
    assert not diagnostics(project.open(grammar))
    notes = diagnostics(project.edit(grammar, files[grammar] + "\n"))
    assert any("not approved" in note["message"] for note in notes), notes
    assert not diagnostics(project.edit(grammar, files[grammar]))
finally:
    project.client.stop()
print("ok   own language, source before lowering, editor buffers and restoration")
PY
