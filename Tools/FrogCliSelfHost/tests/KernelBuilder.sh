#!/usr/bin/env bash
# KernelBuilder.sh <self-hosted frog> <scratch folder>
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
PYTHONPATH="$here" python3 -B - "$1" "$2" "$here" <<'PY'
from pathlib import Path
import json, os, shutil, subprocess, sys, tempfile
from lsp_client import Program

frog, work, here = (Path(arg).resolve() for arg in sys.argv[1:])
example = here.parents[2] / "Examples/modular/kernel-builder"
folder = Path(tempfile.mkdtemp(dir=work))
shutil.copytree(example, folder, dirs_exist_ok=True)
grammar, source, kernel, pad = "score.fgram", "example.score", "extend.flet", "project.pad"
files = {p.name: p.read_text() for p in example.iterdir() if p.is_file()}

def run(*args, fail=None):
    p = subprocess.run([frog, *args], cwd=folder, capture_output=True, text=True, timeout=90,
                       env=dict(os.environ, PWD=str(folder), FROG_CWD=str(folder), FROG_NO_CACHE="1"))
    if fail:
        assert p.returncode and fail in p.stderr and not p.stdout, (args, fail, p)
    else:
        assert not p.returncode, (args, p)
    return p.stdout

def body(answer):
    return 'export fun extend(language: String, version: String): String {\n    return ' + json.dumps(answer) + ';\n}\n'

def web(expected):
    run("build", "--target", "web", source, "-o", "web")
    js = list((folder / "web").glob("*.js"))
    script, = [file for file in js if file.name != "froglet-vm.js"]
    result = subprocess.check_output(["node", here.parents[1] / "FletSelfHost/tests/shortcuts_web.mjs", script],
                                     text=True, timeout=20)
    assert result.strip() == expected, (expected, result)

run("doc", grammar, fail="FLET1750")
assert json.loads(run("doc", grammar, "--json", "--declarations"))["kernel"]["executed"] is False
run("check", "--no-fix", source)
web("42")
(folder / source).write_text("bonus 50\n")
web("50")
for answer, expected in [
    ("bonus=inc\ninc=builder1 Int input int:-1 add return", "49"),
    ("bonus=builder1 Int int:-2147483648 return", "-2147483648"),
    ("bonus=builder1 Bool input int:51 less return", "true"),
    ("bonus=builder1 Bool input int:50 lessOrEqual return", "true"),
    ("bonus=builder1 Bool input int:50 greater return", "false"),
    ("bonus=builder1 Bool input int:50 greaterOrEqual return", "true"),
    ("bonus=builder1 Bool input int:49 equal not return", "true"),
    ("bonus=builder1 Bool input int:50 equal false equal return", "false"),
    ("bonus=builder1 Bool input int:50 greaterOrEqual branch:low true false equal not return mark:low false return", "true"),
    ("bonus=builder1 Bool input int:50 greater branch:low true return mark:low input int:50 lessOrEqual return", "true"),
    ("bonus=builder1 Int Int:x input store:x load:x load:x add return", "100"),
    ("bonus=builder1 Int int:8 input subtract int:-2 multiply return", "84"),
    ("bonus=builder1 Int try input int:8 subtract int:2 multiply return catch return end", "84"),
    ("bonus=builder1 Int try input throw catch int:2 add return end", "52"),
    ("bonus=builder1 Int Int:x input store:x mark:L load:x int:52 less branch:done load:x int:1 add store:x jump:L mark:done load:x return", "52"),
]:
    (folder / kernel).write_text(body(answer))
    web(expected)
print("ok   Builder branches, forward alias, Bool, locals, handler and loop")

typed = "bonus=builder1 Int args:Int,Bool,Int arg:1 branch:skip input arg:2 add return mark:skip input return"
(folder / kernel).write_text(body(typed))
multi = files[grammar].replace("score.bonus(core.number(value))", "score.bonus(core.number(value), core.true, 7)")
(folder / grammar).write_text(multi)
web("57")
(folder / grammar).write_text(multi.replace("core.true", "core.false"))
web("50")
(folder / grammar).write_text(files[grammar])
print("ok   mixed argument types and branches")

nullary = "bonus=builder1 Bool args:() true not return"
(folder / kernel).write_text(body(nullary))
run("lower", source, fail="it takes no argument")
constant = files[grammar].replace("score.bonus(core.number(value))", "score.bonus")
(folder / grammar).write_text(constant)
web("false")
(folder / kernel).write_text(body("bonus=base\nbase=builder1 Int args:() int:42 return"))
web("42")
(folder / grammar).write_text(files[grammar])
print("ok   explicit zero arguments, alias and arity check")

bad = [
    ("Int input true multiply return", "BuilderType"),
    ("Int false input subtract return", "BuilderType"),
    ("Int input subtract return", "BuilderStack"),
    ("Int args:Int,Bool arg:1 return", "BuilderType"),
    ("Int args:Int,String input return", "BuilderType"),
    ("Int args: input return", "BuilderArgument"),
    ("Bool args:() input return", "BuilderArgument"),
    ("Bool args:() arg:0 return", "BuilderArgument"),
    ("Bool input true equal return", "BuilderType"),
    ("Bool true input equal return", "BuilderType"),
    ("Bool true true greater return", "BuilderType"),
    ("Bool false input lessOrEqual return", "BuilderType"),
    ("Bool input false greaterOrEqual return", "BuilderType"),
    ("Bool input not return", "BuilderType"),
    ("Bool equal return", "BuilderStack"),
    ("Bool not return", "BuilderStack"),
    ("Int args:Int, input return", "BuilderArgument"),
    ("Int args:Int,Bool arg:2 return", "BuilderArgument"),
    ("Int args:Int,Int,Int,Int,Int,Int,Int,Int,Int input return", "BuilderLimit"),
    ("Int args:Int arg:-1 return", "BuilderArgument"),
    ("Int args:Int " + "input " * 64 + "return", "BuilderLimit"),
    ("Int input", "BuilderFlow"), ("Int true return", "BuilderType"),
    ("Int return", "BuilderStack"), ("Int input input return", "BuilderStack"),
    ("Int mark:x jump:x", "BuilderFlow"), ("Int jump:x", "BuilderLabel"),
    ("Int input return input return", "BuilderFlow"),
    ("Int true branch:x input mark:x int:1 return", "BuilderJoin"),
    ("Int input jump:x try mark:x return catch return end", "BuilderRegion"),
    ("Int catch", "BuilderHandler"), ("Int load:x return", "BuilderLocal"),
    ("Int int:2147483648 return", "BuilderLimit"), ("Int int:01 return", "BuilderArgument"),
    ("Int int:-2147483649 return", "BuilderLimit"), ("Int int:-0 return", "BuilderArgument"),
    ("Int " + "input " * 64 + "return", "BuilderLimit"),
    ("Int input CallNative return", "BuilderStep"), ("Int call:foo return", "BuilderStep"),
    ("Int input import return", "BuilderStep"), ("Int input return;", "BuilderStep"),
    ("String input return", "BuilderLimit"),
]
for steps, why in bad:
    (folder / kernel).write_text(body("bonus=builder1 Int input return\nunused=builder1 " + steps))
    run("lower", source, fail=why)
for answer, why in [
    ("bonus=builder1 Int input return\nbonus=builder1 Int input return", "duplicate alias"),
    ("core.bonus=builder1 Int input return", "two unqualified names"),
    ("bonus=builder1 Int input return\nother=missing", "unknown local operation"),
    ("bonus=builder2 Int input return", "two unqualified names"),
]:
    (folder / kernel).write_text(body(answer))
    run("lower", source, fail=why)
(folder / kernel).write_text(files[kernel])
(folder / pad).write_text(files[pad].replace("lowering-code", "declarative"))
run("lower", source, fail="FLET1750")
print("ok   invalid graphs, unavailable calls, conflicts, grant and atomicity")

project = Program(str(frog), str(work), "verified", files)
try:
    for name in (grammar, source):
        mark = project.open(name)
        notes = project.client.diagnostics(project.uri(name), mark, 10)
        assert not notes, (name, notes)
    for name, needle in ((grammar, "score.bonus"), (source, "bonus")):
        hover = project.hover(name, needle, delta=len(needle)-2)
        assert "score.bonus(" in hover and "Int -> Int" in hover, (name, hover)
        hits = project.places("definition", name, needle, delta=len(needle)-2)
        assert hits == [(kernel, 2, "extend")], (name, hits)
    offered = project.ask("completion", grammar, "score.bonus", delta=6, context={"triggerKind":1})
    assert "bonus" in [item["label"] for item in offered["items"]], offered
    project.open(kernel)
    mark = project.edit(kernel, body("bonus=builder1 Int input return\nextra=builder1 Int true return"))
    for name in (grammar, source):
        notes = project.client.diagnostics(project.uri(name), mark, 10)
        assert len(notes) == 1 and "BuilderType" in notes[0]["message"], (name, notes)
    assert not project.places("definition", grammar, "score.bonus", delta=8)
    print("ok   Builder hover, definition, completion and invalidation on unsaved error")
finally:
    project.client.stop()

project = Program(str(frog), str(work), "nullary", dict(files, **{grammar:constant, kernel:body(nullary)}))
try:
    for name, needle in ((grammar, "score.bonus"), (source, "bonus")):
        mark = project.open(name)
        notes = project.client.diagnostics(project.uri(name), mark, 10)
        assert not notes, (name, notes)
        hover = project.hover(name, needle, delta=len(needle)-2)
        assert "() -> Bool" in hover and "score.bonus" in hover, hover
    print("ok   nullary signature in both hovers")
finally:
    project.client.stop()

project = Program(str(frog), str(work), "multi", dict(files, **{grammar:multi, kernel:body(typed)}))
try:
    for name in (grammar, source):
        mark = project.open(name)
        notes = project.client.diagnostics(project.uri(name), mark, 10)
        assert not notes, (name, notes)
    for name, needle in ((grammar, "score.bonus"), (source, "bonus")):
        hover = project.hover(name, needle, delta=len(needle)-2)
        assert "Int, Bool, Int -> Int" in hover, hover
    print("ok   typed signature in grammar and program hovers")
    mark = project.open(kernel)
    project.client.diagnostics(project.uri(kernel), mark, 10)
    mark = project.edit(kernel, body("bonus=scoreValue\n" + typed.replace("bonus=", "scoreValue=")))
    for name, needle in ((grammar, "score.bonus"), (source, "bonus")):
        notes = project.client.diagnostics(project.uri(name), mark, 10)
        assert not notes, (name, notes)
        hover = project.hover(name, needle, delta=len(needle)-2)
        assert "score.scoreValue(" in hover and "Int, Bool, Int -> Int" in hover, hover
    print("ok   alias hovers retain the verified signature after an edit")
finally:
    project.client.stop()
PY
