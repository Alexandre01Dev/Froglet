#!/usr/bin/env bash
# Tools/FrogCliSelfHost/tests/GrammarDoc.sh <frog> <work folder>
set -euo pipefail
root=$(cd "$(dirname "$0")/../../.." && pwd)
mkdir -p "$2"
python3 -I - "$1" "$2" "$root" <<'PY'
import json, os, pathlib, shutil, subprocess, sys, tempfile

frog, work, root = (pathlib.Path(v).resolve() for v in sys.argv[1:])
folder = pathlib.Path(tempfile.mkdtemp(dir=work))
example = root / "Examples/modular/grammar-doc"
grammar = example / "tally.fgram"

def invoke(*args):
    return subprocess.run([frog, *args], cwd=folder, env=dict(os.environ, PWD=str(folder), FROG_CWD=str(folder)),
                            capture_output=True, text=True, timeout=90)

def run(*args, fail=None):
    result = invoke(*args)
    if fail is None:
        assert result.returncode == 0, (args, result.stdout, result.stderr)
    else:
        assert result.returncode != 0 and fail in result.stderr and not result.stdout, (args, result)
    return result.stdout

def by_name(entries):
    return {item["name"]: item for item in entries}

# Direct reads must use the source tree, even when frog embeds a different revision.
bundled = root / "Tools/FletSelfHost/Bundled/froglet.grammar"
assert {p.stem for p in bundled.glob("*.fgram")} == {"core", "froglet", "fletx", "moss"}
for language, sample in [("froglet", "froglet/statements/flet-if.fgram"),
                         ("fletx", "fletx/markup/flet-markup.fgram"),
                         ("moss", "moss/values/moss-function.fgram")]:
    disk = json.loads(run("doc", bundled / (language + ".fgram"), "--json"))
    assert sample in disk["pieces"] and all((bundled / path).is_file() for path in disk["pieces"])
print("ok   direct reads of the bundled grammar tree")

summary = "0 examples compiled, 0 outputs checked statically, 1 example checked for syntax only"
for name in ("fletx", "moss"):
    path = bundled / (name + ".fgram")
    assert summary in run("doc", path, "--check")
    assert summary + ". No example was run." in run("doc", path)

# Mutate only copies. Keep the relative includes so the examples exercise the grammar on disk.
copies = folder / "grammars"
shutil.copytree(bundled, copies)
for name, old, new, error in [
    ("fletx", "{count}</p>", "{count}</span>", "FLET1914"),
    ("fletx", "{count}", "{count + }", "FLW1002"),
    ("fletx", "state count = 2;", 'include "missing.flet" as lib;', "only self-contained"),
    ("moss", "///     padding: space.m", "///     padding space.m", "FLW1002"),
    ("moss", ":hover", ":hovre", "FLW1002"),
]:
    path = copies / (name + ".fgram")
    source = (bundled / path.name).read_text()
    assert source.count(old) == 1
    line = source[:source.index(old)].count("\n") + 1
    path.write_text(source.replace(old, new))
    run("doc", path, "--json", "-o", "failed.json", fail=f"{path.name}:{line}: example: {error}")
    assert not (folder / "failed.json").exists()
# Even if a local grammar accepts the misspelling, the sheet reader must reject it.
(copies / "moss.fgram").write_text((bundled / "moss.fgram").read_text().replace(":hover", ":hovre"))
state = copies / "moss/selectors/moss-state.fgram"
state.write_text(state.read_text().replace('"hover"', '"hovre"'))
run("doc", copies / "moss.fgram", fail="moss.fgram:9: example: LF1014")
state.write_bytes((bundled / "moss/selectors/moss-state.fgram").read_bytes())
for name in ("fletx", "moss"):
    path = copies / (name + ".fgram")
    source = (bundled / path.name).read_text()
    path.write_text(source.replace("/// ```\nlanguage", "/// ```\n/// ```output\n/// 42\n/// ```\nlanguage"))
    run("doc", path, fail="a syntax-only example cannot have an output block")
print("ok   screen and sheet syntax, broken examples, dependencies and forbidden output blocks")

page = run("doc", grammar)
assert page.startswith("# tally\n")
assert 'Total = "total" value:Calculation' in page and '"show"' not in page
assert page.index('left "times"') < page.index('left "+"')
assert "A note to the end of the line." in page and "Writes a value and a line break." in page
assert "arithmetic.answer(value: Expression): Statements" in page
assert "```output\n42\n```" in page and "expected a whole number" in page
assert "1 example compiled, 1 output checked statically" in run("doc", "--check", grammar)
model = json.loads(run("doc", grammar, "--json"))
assert model["language"] == "tally" and model["extensions"] == [".tally"]
assert model["examplesCompiled"] == model["outputsChecked"] == 1
assert model["examplesSyntaxChecked"] == 0
assert "arithmetic.fgram" in model["pieces"] and model["undocumented"] == []
assert [(op["priority"], op["fixity"], op["shape"]) for op in model["operators"]] == [(2, "left", '"times"'), (1, "left", '"+"')]
assert model["operators"][0]["calls"] == ["core.multiply"]
words = by_name(model["words"])
assert "show" not in words and words["total"]["use"] == "keyword"
assert words["note"]["use"] == "comment" and words["NUMBER"]["doc"] == "A non-negative whole number."
forms = by_name(model["forms"])
assert forms["Total"]["origins"][0].startswith("arithmetic.fgram:")
assert forms["Total"]["example"] == (example / "answer.tally").read_text().strip()
assert forms["Total"]["calls"] == ["arithmetic.answer"]
ops = by_name(model["operations"])
assert ops["arithmetic.answer"]["calls"] == ["core.print"] and "core.loop" not in ops
assert ops["core.print"]["doc"] == "Writes a value and a line break."
run("doc", grammar, "-o", "book")
assert (folder / "book/index.md").read_text() == page
assert json.loads((folder / "book/grammar.json").read_text()) == model
run("doc", grammar, "-o", "book", fail="without index.md or grammar.json")
run("doc", grammar, "--json", "--output", "model.json")
assert json.loads((folder / "model.json").read_text()) == model
run("doc", grammar, "--output", "tally.md")
assert (folder / "tally.md").read_text() == page
run("doc", grammar, "--json", "--output", "tally.md", fail="new documentation file")
assert (folder / "tally.md").read_text() == page
print("ok   fields, inherited comments, effective spellings, priority, operation signatures, Markdown and JSON")

# Exercise the same source spans through both commands. The skipped note includes a UTF-16 surrogate pair.
units = root / "Examples/modular/units"
sample = folder / "units"
sample.mkdir()
(sample / "project.pad").write_bytes((units / "project.pad").read_bytes())
spec = (units / "units.fgram").read_text().replace("tokens {", "tokens {\n    skip NOTE = /#[^#]*#/")
(sample / "units.fgram").write_text(spec.replace("checks {", "checks {\n    count File.lines at most 2"))
bad = sample / "bad.units"
bad.write_bytes("show 12s + 3s\r\nwalk 2m + 3m + #🐸# 15s\r\nshow 1s\r\n".encode())
for command in [("check", "--no-fix", "--no-cache"), ("lower",)]:
    result = invoke(*command, "--format", "agent", bad)
    assert result.returncode == 1, (command, result)
    assert "bad.units:2:21 FLINT1009 " in result.stderr and "expected Length, found Time" in result.stderr, result
    assert "bad.units:3:1 FLINT1008 File.lines: expected at most 2" in result.stderr, result
unit_book = json.loads(run("doc", sample / "units.fgram", "--json"))
assert "FLINT1008 · count File.lines at most 2" in unit_book["checks"]
assert 'FLINT1009 · type Sum "+" = same(left, right)' in unit_book["checks"]
for code, example_text in [("FLINT1008", "count Scene.lines"), ("FLINT1009", "same(left, right)")]:
    text = run("explain", code)
    entry = json.loads(run("explain", code.lower(), "--json"))
    assert entry["code"] == code and ".fgram" in entry["reason"] and example_text in entry["help"], entry
    assert code in text and entry["reason"] in text and entry["help"] in text, text
print("ok   Flint checks: grammar reference, check and lower positions, explain in text and JSON")

def write(name, text):
    (folder / name).write_text(text)
    return folder / name

base = (example / "arithmetic.fgram").read_text()
source = grammar.read_text()
write("arithmetic.fgram", base)
# An id alone never opts a custom grammar out of compilation.
for name in ("fletx", "moss"):
    custom = write(name + ".fgram", source.replace("tally", name))
    result = json.loads(run("doc", custom, "--json"))
    assert result["examplesCompiled"] == result["outputsChecked"] == 1 and result["examplesSyntaxChecked"] == 0
changed = write("other.fgram", source.replace("tally", "other").replace("total", "emit")
                .replace("times", "by").replace("2 + 5 by 8", "1 + 3 by 4").replace("42", "13"))
other = json.loads(run("doc", changed, "--json"))
assert by_name(other["forms"])["Total"]["shape"] == '"emit" value:Calculation'
assert other["operators"][0]["shape"] == '"by"' and other["outputsChecked"] == 1
write("arithmetic.fgram", base.replace("/// Write the answer", "// Write the answer"))
assert "Total" in json.loads(run("doc", changed, "--json"))["undocumented"]
run("doc", changed, "--check", fail="missing /// for: Total")
write("arithmetic.fgram", base.replace("/// Add", "// Add"))
run("doc", changed, "--check", fail='missing /// for: Calculation "+"')
write("arithmetic.fgram", base.replace("core.multiply", "core.add"))
run("doc", changed, fail="output mismatch")
write("arithmetic.fgram", base.replace("/// Display", "/// ```other\n    /// emit 1 +\n    /// ```\n    /// Display"))
run("doc", changed, fail="arithmetic.fgram:28: example: FLW1002")
write("arithmetic.fgram", base)
no_output = source.replace("    /// ```output\n    /// 42\n    /// ```\n", "")
compile_only = write("static.fgram", no_output.replace("core.module(item)", '"throw \\"do not run this\\";"'))
checked = json.loads(run("doc", compile_only, "--json"))
assert checked["examplesCompiled"] == 1 and checked["outputsChecked"] == 0
for old, new, error in [
    ("/// 42", "/// 43", "output mismatch"),
    ("/// total", "/// show", "FLW1001"),
    ("/// total 2 + 5 times 8", "/// total 2 +", "FLW1002"),
    ("/// ```\n    File", "/// unfinished\n    File", "unclosed output"),
    ("core.module(item)", "core.absent(item)", "absent"),
    ("core.module(item)", '"var value: Int = \\"text\\";"', "FLET1215"),
    ("core.module(item)", '"print(unknown);"', "FLET1202"),
    ("core.module(item)", '"include std.fs as fs; fs.writeText(\\"touched\\", \\"x\\");"', "self-contained"),
    ("core.module(item)", '"var result = 42; print(result);"', "cannot verify output"),
    ("core.module(item)", '"print(1000001 - 999959);"', "cannot verify output"),
    ("/// total 2 + 5 times 8", "/// " + "1" * 4097, "4096"),
    ('"arithmetic.fgram"', '"../outside.fgram"', "outside the folder"),
]:
    assert old in source
    mutant = write("mutant.fgram", source.replace(old, new))
    run("doc", mutant, "-o", "bad", fail=error)
    assert not (folder / "bad").exists() and not (folder / "touched").exists()
print("ok   changed words and numbers, missing text, broken examples, bad signatures, imports and file boundaries")

write("language.json", json.dumps({"id":"tally", "analyzer":"workbench", "match":{"extensions":[".sum"]},
                                   "workbench":{"grammar":"registered.fgram"}}))
registered = write("registered.fgram", source.replace("core.module(item)", '"print(\\"yes\\"); print(-2);"')
                   .replace("/// 42", "/// yes\n    /// -2").replace("\n", "\r\n"))
assert json.loads(run("doc", registered, "--json"))["extensions"] == [".sum"]
write("project.pad", 'project safety {\n    languages {\n        sum = "registered.fgram"\n    }\n    syntax.deny = [sum]\n}\n')
run("doc", registered, fail="FLET1759")
write("project.pad", 'project safety {\n}\n')
added = write("added.fgram", source + '''
tokens { keywords "-" }
operators Calculation /= {
    /// Subtract.
    like "+" left "-" = core.subtract(left, right)
}
''')
extra = json.loads(run("doc", added, "--json"))
assert by_name(extra["words"])["-"]["use"] == "operator"
assert [(op["priority"], op["shape"]) for op in extra["operators"]] == [(2, '"times"'), (1, '"-"'), (1, '"+"')]
print("ok   CRLF, constant strings, registry, project denial and an added operator at equal priority")

logic = root / "Examples/modular/language-logic"
calc = json.loads(run("doc", logic / "calc.fgram", "--json"))
assert by_name(calc["forms"])["Define"]["calls"] == ["core.export", "core.function", "core.Int", "core.return"]
assert "core.Int: Type" in calc["types"]
robot = json.loads(run("doc", logic / "robot.fgram", "--json"))
assert 'robot.raise from "runtime/robot.flet"' in robot["imports"]
assert 'robot.double from "runtime/double.calc"' in robot["imports"]
own = write("own.fgram", '''language own { }
extends "froglet.fgram" { "if" = "when" }
''')
book = json.loads(run("doc", own, "--json"))
assert "flet-if.fgram" in book["pieces"] and book["layout"] == "source"
assert by_name(book["forms"])["If"]["shape"].startswith('"when" test:Condition ^ ')
assert "if" not in by_name(book["words"]) and "when" in by_name(book["words"])
assert by_name(book["words"])["match"]["use"] == "contextual"
print("ok   nested and external operations, types and shipped pieces")

write("slots.fgram", '''rules {
    /// Extra items a language may supply.
    open Slot
}
''')
slots = write("container.fgram", '''language container { start = File }
include "slots.fgram" { Slot = Extra }
tokens { token A = "a" }
rules {
    /// A single item with an optional extension.
    File = A Extra? EOF
}
''')
extra = by_name(json.loads(run("doc", slots, "--json", "--check"))["forms"])["Extra"]
assert extra["shape"] == "(open)" and extra["origins"] == ["slots.fgram:3"] and "may supply" in extra["doc"], extra
write("slots.fgram", "rules {\n    open Slot\n}\n")
run("doc", slots, "--check", fail="missing /// for: Extra")
print("ok   a renamed open rule keeps its origin and needs its own documentation")

write("omitted.fgram", 'rules { Item /= Unknown }\n')
write("base.fgram", r'''language base { start = File layout = source }
include "omitted.fgram"
tokens {
    keywords "new" "read"
    token ID = /[a-z]+/
    token NL = /\n/
}
rules {
    File = Item* EOF
    /// A definition.
    Item = Define
    Define = "new" name:ID NL @define(entry, name, unique)
    /// This text is overridden.
    Read = "read" ID NL
    recover Item until NL
}
''')
extended = write("extended.fgram", '''language extended { }
extends "base.fgram" without "omitted.fgram"
rules {
    /// A use of a name.
    Item /= Read
    /// Look up the entry.
    Read = "read" name:ID NL @ref(entry, name)
}
''')
combined = json.loads(run("doc", extended, "--json"))
assert combined["pieces"] == ["base.fgram"]
merged = by_name(combined["forms"])
assert merged["Item"]["doc"] == "A use of a name.\n\nA definition." and merged["Item"]["shape"] == "Read / Define"
assert merged["Read"]["doc"] == "Look up the entry."
messages = "\n".join(combined["checks"])
assert "recover Item until NL" in messages and "FLW1101" in messages and "FLW1102" in messages
print("ok   omitted pieces, added alternatives, overrides, binding diagnostics and recovery")

bundled = root / "Tools/FletSelfHost/Bundled/froglet.grammar"
for name in ("froglet", "fletx", "moss"):
    page = json.loads(run("doc", bundled / (name + ".fgram"), "--json", "--check"))
    assert page["language"] == name and page["doc"] and not page["undocumented"], name
    for group in ("forms", "operators"):
        assert page[group] and all(item["doc"].strip() for item in page[group]), (name, group)
    if name == "froglet":
        assert page["examplesCompiled"] >= 3 and page["outputsChecked"] >= 1 and page["examplesSyntaxChecked"] == 0
    else:
        assert page["examplesSyntaxChecked"] == 1 and page["examplesCompiled"] == page["outputsChecked"] == 0
        forms = by_name(page["forms"])
        if name == "fletx":
            assert forms["State"]["example"] == "state count = 2"
            assert forms["Element"]["example"] == "<p>Items: {count}</p>"
        else:
            assert forms["MossTokens"]["example"] == "tokens { space.m: 12px }"
            assert forms["MossState"]["example"] == ":hover { color: #246 }"
print("ok   Froglet, Fletx and Moss document every form and operator")
PY
