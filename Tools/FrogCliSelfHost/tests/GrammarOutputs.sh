#!/usr/bin/env bash
# Tools/FrogCliSelfHost/tests/GrammarOutputs.sh <frog> <work folder>
set -euo pipefail
root=$(cd "$(dirname "$0")/../../.." && pwd)
mkdir -p "$2"
python3 -I - "$1" "$2" "$root" <<'PY'
import json, os, pathlib, subprocess, sys, tempfile

frog, work, root = (pathlib.Path(v).resolve() for v in sys.argv[1:])
folder = pathlib.Path(tempfile.mkdtemp(dir=work))
examples = root / "Examples/modular"
mode = "--run-outputs"

def doc(*args, fail=None):
    p = subprocess.run([frog, "doc", *args], cwd=folder, env=dict(os.environ, PWD=str(folder), FROG_CWD=str(folder)),
                       capture_output=True, text=True, timeout=60)
    if fail:
        assert p.returncode in (1, 64) and fail in p.stderr and not p.stdout, (args, p)
        assert not (folder / "bad").exists() and not (folder / "touched").exists()
    else:
        assert p.returncode == 0 and not p.stderr, (args, p)
    return p.stdout

tally = examples / "grammar-doc/tally.fgram"
assert "1 output checked statically" in doc(tally, "--check")
assert "No example was run." in doc(tally)
assert json.loads(doc(tally, "--json")) == json.loads(doc(mode, tally, "--json"))

count = folder / "count.fgram"
grammar = (examples / "countdown/count.fgram").read_text()
comments = """/// ```count
/// let n = 3;
/// while n > 0 { show n; set n = n - 1; }
/// ```
/// ```output
/// 3
/// 2
/// 1
/// ```
/// ```count
/// let n = 21; add 21 to n; show n;
/// ```
/// ```output
/// 42
/// ```
"""
count.write_text((comments + grammar).replace("\n", "\r\n"))
for flags in [(), ("--check",)]:
    doc(count, *flags, "-o", "bad", fail="cannot verify output without execution")
assert json.loads(doc(count, "--declarations", "--json"))["examplesCompiled"] == 0
for flags in [("--check",), ("--declarations",), ("--examples",), ("--frogpkg",), ("--allow-capability", "fs")]:
    doc(count, mode, *flags, "-o", "bad", fail="--run-outputs")
doc(count, mode, "-o", "book")
page = (folder / "book/index.md").read_text()
assert "2 outputs checked in the VM" in page and "No example was run" not in page
data = json.loads((folder / "book/grammar.json").read_text())
assert data["format"] == "frog-grammar-doc/1" and data["examplesCompiled"] == data["outputsChecked"] == 2
count.write_text(comments.replace("/// 42", "/// 43") + grammar)
for flags in [(), ("--json",)]:
    doc(count, mode, *flags, "-o", "bad", fail='count.fgram:11: example: output mismatch: expected "43\\n", got "42\\n"')
print("ok   explicit mode, static defaults, independent examples, exact output and no partial reference")

path = folder / "sample.fgram"
def sample(program, expected="42"):
    output = "" if expected is None else "/// ```output\n" + "".join("/// " + s + "\n" for s in expected.splitlines()) + "/// ```\n"
    return '''/// ```sample
/// go
/// ```
''' + output + '''language sample { start = File }
tokens { keywords "go" }
rules { File = "go" EOF }
lower { File = ''' + json.dumps(program) + ' }\n'

for code, expected in [('throw "compile only";', None), ("var x = 1;", ""),
                       ("fun answer(): Int { return 42; }\nprint(answer());", "42"),
                       ("fun twice(x: Int): Int { return x + x; }\n"
                        "fun answer(n: Int): Int { var v = twice(n); if (v > 0) { return v; }\nreturn 0; }\n"
                        "print(answer(21)); print(answer(-1));", "42\n0"),
                       ('fun echo(x: String) { print(x); }\necho("hello");', "hello"),
                       ("fun first(n: Int): Bool { return second(n); }\n"
                        "fun second(n: Int): Bool { return n > 0; }\nprint(first(1));", "true"),
                       ('var x = 40; print("sum"); print(x + 2); print(x > 0);', "sum\n42\ntrue")]:
    path.write_text(sample(code, expected))
    result = json.loads(doc(path, mode, "--json"))
    assert result["examplesCompiled"] == 1 and result["outputsChecked"] == int(expected is not None)

for code, problem in [
    ('include std.fs as fs; fs.writeText("touched", "x");', "only self-contained"),
    ('extern "c" fun abs(x: Int32): Int32;', "only self-contained"),
    ('var enabled = false; if (enabled) { now(); }\nprint(42);', "only print"),
    ('var text = "first"; print(text.length);', "not allowed"),
    ('var xs = [42]; print(xs);', "not allowed"),
    ('fun bad(): Int { return bad(); }\nprint(42);', "recursive"),
    ('fun a(): Int { return b(); }\nfun b(): Int { return a(); }\nprint(a());', "recursive"),
    ('fun idle() { now(); }\nprint(42);', "only print"),
    ('fun fail(n: Int): Int { return 42 / n; }\nprint(fail(0));', "FLET2002"),
    ('fun spin() { while (true) { } }\nspin();', "FLET5001"),
    ('fun text(x: String): String { return x + x; }\nprint(text("a"));', "string literals"),
    ('fun show(x: Any) { print(x); }\nshow(42);', "value parameters"),
    ('fun show(x: Int) { print(x); }\nvar f = show; f(42);', "not allowed"),
    ('fun large() { ' + ' '.join(f'var n{i} = {i};' for i in range(17)) + ' }\nlarge();', "16 local slots"),
    ('\n'.join(f'fun f{i}(): Int {{ return {i}; }}' for i in range(9)) + '\nprint(f0());', "8 functions"),
    ('var x = "a"; while (true) { x = x + x; }', "string literals"),
    ('print(42); var n = 0; print(42 / n);', "FLET2002"),
    ('while (true) { }', "FLET5001"),
    ('while (true) { print("0123456789"); }', "FLET5002"),
    (" ".join(f"var x{i} = {i};" for i in range(17)), "FLET5002"),
]:
    path.write_text(sample(code))
    doc(path, mode, "-o", "bad", fail=problem)
path.write_text(sample("print(42);", "x" * 4097))
doc(path, mode, "-o", "bad", fail="expected output exceeds")
print("ok   compile-only and empty output, host and extern refusals, runtime errors and resource limits")

base = sample("print(42);")
for source, problem in [
    (base.replace("start = File", 'start = File kernel = "absent.flet"'), "cannot use a kernel"),
    (base.replace("start = File", 'start = File runtime = "absent.flet"'), "cannot use a runtime"),
    (base + 'operations other { double(x: Expression): Expression = from "absent.flet" }\n', "cannot load an operation"),
]:
    path.write_text(source)
    doc(path, mode, "-o", "bad", fail=problem)
print("ok   no kernel, runtime or library lookup even for unused declarations")
PY
