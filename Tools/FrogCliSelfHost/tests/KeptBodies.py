"""python3 -B KeptBodies.py <absolute path to frog>

The function bodies that frog keeps from one run to the next (~/.frog/cache/frontend) are never those of another program. A package's syntax is
lowered in a module whose own text does not change: what the package's code answers does, or its manifest. Each edit is asked in the home that kept
what came before, and in a new one, which is the reference; the two answers are the same, and they are those written here.

  code      the package's code moves the fields of a class: a program built from a kept body would read the former place
  gone      it renames the field that a function reads: an error, not an OK
  manifest  the template of a declarative syntax makes an enum where it made a class: the same
  python    a variable of a Python module becomes a function of the same type: it is no longer read without a call
  c         a struct that a C function made is only read now: a program may no longer make one
  role      the role, the variant or the platform asked for, or a catalogue the project imports, gives a library another module

The last line and the exit code say which: 0 all right, 1 a kept body is wrong, 2 the reference itself is not as written here,
or something ended before its answer, which judges nothing.
"""
import json, os, re, subprocess, sys, tempfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[3]
KEYWORD = lambda word, *more: [{"kind": "keyword", "text": word}, {"kind": "identifier", "capture": "name"}, *more]
FEATURE = lambda syntax: {"schemaVersion": 1, "id": "test.shapes", "version": "1.0.0", "froglet": {"minimumVersion": "0.1"}, "features": [
    {"name": "test.shapes", "permissions": ["declarative", "lowering-code"], "syntaxes": [{"category": "typeDeclaration", "contexts": ["topLevel"], **syntax}]}]}
CODE = FEATURE({"id": "shape", "pattern": KEYWORD("shape", {"kind": "tokens", "capture": "body"}),
                "lowering": {"declarations": [{"kind": "froglet", "module": "lower.flet", "function": "lower"}]}})
NAMED = lambda kind: FEATURE({"id": "shape", "pattern": KEYWORD("shape", {"kind": "punctuation", "text": ";"}),
                              "lowering": {"declarations": [{"kind": kind, "name": {"capture": "name"}, **({"cases": {"capture": "name"}} if kind == "enum" else {})}]}})
PAD = 'project shapes {\n    include std\n    extensions = ["froglet-package.json"]\n    features { test.shapes = [lowering-code] }\n}\n'
MAIN = 'use test.shapes;\nshape Box { a; }\nfun shown(b: Box): Int {\n    return b.count;\n}\nprint(shown(Box()));\n'
LOWER = lambda *fields: 'export fun lower(text: String, file: String): String {\n    return "class Box {\\n%s}\\n";\n}\n' % "".join(f"    {f};\\n" for f in fields)
COUNT, NAME, OTHER = "var count: Int = 2", 'var name: String = \\"nom\\"', "var total: Int = 2"


class Bench:
    def __init__(self, frog, work):
        self.frog, self.work, self.wrong, self.unread = frog, work, [], []
        self.project = work / "p"; self.project.mkdir(); (self.project / "project.pad").write_text(PAD)

    def ask(self, home, *args):
        home.mkdir(exist_ok=True)
        env = {k: v for k, v in os.environ.items() if not k.startswith("FROG")}
        env.update(HOME=str(home), USERPROFILE=str(home), NO_COLOR="1", FROG_REPO_ROOT=os.environ.get("FROG_REPO_ROOT", str(ROOT)))
        p = subprocess.run([self.frog, *args], cwd=self.project, env=env, stdin=subprocess.DEVNULL, capture_output=True, text=True, timeout=3600)
        said = p.stdout + p.stderr
        if args[0] == "build" and p.returncode == 0:
            ran = subprocess.run([self.project / "app"], capture_output=True, text=True, timeout=120); (self.project / "app").unlink()
            return f"built, says {ran.stdout.strip()!r}, code {ran.returncode}"
        codes = re.findall(r"FLET\d+", said)
        return "OK" if p.returncode == 0 else "refused, " + (codes[0] if codes else said[-300:])

    def judge(self, label, files, args, want):
        for name, text in files.items(): (self.project / name).write_text(text)
        kept, new = self.ask(self.work / "home", *args), self.ask(Path(tempfile.mkdtemp(dir=self.work)), *args)
        if new != want: self.unread.append(label)
        elif kept != want: self.wrong.append(label)
        print(f"{'ok   ' if kept == new == want else 'WRONG' if new == want else 'NONE '} {label:42} kept home: {kept} | new home: {new} | wanted: {want}", flush=True)


def main():
    if len(sys.argv) != 2: sys.exit(__doc__)
    with tempfile.TemporaryDirectory(prefix="kept-bodies.") as at:
        b = Bench(sys.argv[1], Path(at).resolve()); check, build = ("check", "--no-fix", "main.flet"), ("build", "--native", "main.flet", "-o", "app")
        first = {"froglet-package.json": json.dumps(CODE), "main.flet": MAIN, "lower.flet": LOWER(COUNT, NAME)}
        b.judge("gone: the first program", first, check, "OK")
        b.judge("gone: the field has another name", {"lower.flet": LOWER(OTHER, NAME)}, check, "refused, FLET1403")
        b.judge("gone: the first program again", {"lower.flet": LOWER(COUNT, NAME)}, check, "OK")
        b.judge("code: the first program", {}, build, "built, says '2', code 0")
        b.judge("code: a field before it", {"lower.flet": LOWER(NAME, COUNT)}, build, "built, says '2', code 0")
        b.judge("code: two fields before it", {"lower.flet": LOWER(NAME, OTHER.replace("2", "7"), COUNT)}, build, "built, says '2', code 0")
        named = "use test.shapes;\nshape Kind;\nfun shown(): Any {\n    return Kind();\n}\nprint(shown() != null);\n"
        b.judge("manifest: the syntax makes a class", {"froglet-package.json": json.dumps(NAMED("class")), "main.flet": named}, check, "OK")
        b.judge("manifest: it makes an enum", {"froglet-package.json": json.dumps(NAMED("enum"))}, check, "refused, FLET1204")
        read = "using interop.python;\nimport python \"pond.py\" as pond;\nfun shown(): Int {\n    return pond.count;\n}\nprint(shown());\n"
        b.judge("python: a variable, read", {"main.flet": read, "pond.py": "count: int = 2\n"}, check, "OK")
        b.judge("python: now a function", {"pond.py": "def count() -> int:\n    return 2\n"}, check, "refused, FLET1217")
        made = "using interop.c;\nimport c \"pond.h\" as pond;\nfun shown(): Any {\n    return pond.Pond();\n}\nprint(shown() != null);\n"
        pond = lambda stars: {"pond.h": f"struct Pond;\nint pond_open(struct Pond {stars}p);\nvoid pond_close(struct Pond *p);\n"}
        b.judge("c: a function makes it", {"main.flet": made, **pond("**")}, check, "OK")
        b.judge("c: it is only read", pond("*"), check, "refused, FLET1391")
        kit = "include first as a;\ninclude second as b;\ninclude api as kit;\nfun result(): Int {\n    return kit.value();\n}\nprint(result());\n"
        says = lambda n, name="value": f"export fun {name}(): Int {{\n    return {n};\n}}\n"
        pad = lambda lines: "project kits {\n    include std\n" + "".join(f"    {line}\n" for line in lines) + "}\n"
        binds = lambda red, blue: f"library api {{ red = [{red}]; blue = [{blue}] }}"
        for axis in ("role", "variant", "platform"):
            declared = [f"platform {n} extends {'macos' if sys.platform == 'darwin' else 'linux'}" if axis == "platform" else f"{axis} {n}" for n in ("red", "blue")]
            files = {"main.flet": kit, "first.flet": says(11), "second.flet": says(22), "project.pad": pad([*(["import std.platforms"] if axis == "platform" else []), *declared, binds("first", "second")])}
            b.judge(f"{axis}: red", files, (*build, f"--{axis}", "red"), "built, says '11', code 0")
            b.judge(f"{axis}: blue", {}, (*build, f"--{axis}", "blue"), "built, says '22', code 0")
            b.judge(f"{axis}: red, checked", {"second.flet": says(22, "other")}, (*check, f"--{axis}", "red"), "OK")
            b.judge(f"{axis}: blue has no such function", {}, (*check, f"--{axis}", "blue"), "refused, FLET1204")
        choices = lambda name: {"choices.pad": pad(["role red", f"library api {{ red = [{name}] }}"]).replace("    include std\n", "")}
        b.judge("catalogue: the first module", {"second.flet": says(22), "project.pad": pad(["import choices"]), **choices("first")}, (*build, "--role", "red"), "built, says '11', code 0")
        b.judge("catalogue: the second", choices("second"), (*build, "--role", "red"), "built, says '22', code 0")
    if b.unread: print("KEPT BODIES: NOT JUDGED, the reference is not as written here:", "; ".join(b.unread), "| a kept body is wrong:", "; ".join(b.wrong) or "-"); return 2
    print("KEPT BODIES:", "ok" if not b.wrong else f"WRONG, {len(b.wrong)}: {'; '.join(b.wrong)}")
    return int(bool(b.wrong))


if __name__ == "__main__":
    try: sys.exit(main())
    except (OSError, subprocess.SubprocessError) as e: print(f"KEPT BODIES: NOT JUDGED, {type(e).__name__}: {e}"); sys.exit(2)
