#!/usr/bin/env bash
# Tools/FrogCliSelfHost/tests/GrammarCatalogue.sh <frog> <work folder>
set -euo pipefail
root=$(cd "$(dirname "$0")/../../.." && pwd)
mkdir -p "$2"
python3 -I - "$1" "$2" "$root" <<'PY'
import json, os, pathlib, re, shutil, subprocess, sys, tempfile

frog, work, root = (pathlib.Path(v).resolve() for v in sys.argv[1:])
folder = pathlib.Path(tempfile.mkdtemp(dir=work))
bundled = root / "Tools/FletSelfHost/Bundled/froglet.grammar"
modular = root / "Examples/modular"

def run(*args, fail=None):
    p = subprocess.run([frog, "doc", *args], cwd=folder, env=dict(os.environ, PWD=str(folder), FROG_CWD=str(folder)),
                       capture_output=True, text=True, timeout=60)
    if fail:
        assert p.returncode and fail in p.stderr and not p.stdout, (args, p)
    else:
        assert not p.returncode, (args, p.stderr, p.stdout[:300])
    return p.stdout

def examples(path, *args):
    data = json.loads(run(path, "--examples", "--json", *args))
    assert data["format"] == "frog-grammar-examples/1" and data["executed"] is False
    items = data["examples"]
    assert len(items) == data["count"] <= 512
    assert len({x["code"] for x in items}) == len(items)
    for x in items:
        assert x["forms"] and x["title"] and x["need"] and 0 < len(x["code"]) <= 1024
        assert x["origin"] in ("documented", "generated") and isinstance(x["operations"], list)
    return items

for language, check, feature in [("froglet", "compiled", "For"), ("moss", "sheet", "MossAttribute"),
                                  ("fletx", "screen", "MarkupFor")]:
    path = bundled / (language + ".fgram")
    items = examples(path)
    assert all(x["validation"] == check for x in items)
    assert any(feature in x["forms"] for x in items)
    assert any(x["origin"] == "documented" for x in items)
    assert len({x["need"] for x in items}) >= 8
    shapes = {re.sub(r"\d+", "#", x["code"]) for x in items}
    assert len(shapes) >= 200, (language, len(items), len(shapes))
    print("ok  ", language, len(items), check, len(shapes), "distinct after removing numbers")

still = root / "Tools/FletSelfHost/tests/froglet_grammar/languages/still.fgram"
items = examples(still)
assert any("Unless" in x["forms"] and "unless" in x["code"] for x in items)
assert all("While" not in x["forms"] and x["validation"] == "compiled" for x in items)
print("ok   newly added and removed statements in a Froglet derivative")

path = modular / "grammar-doc/tally.fgram"
items = examples(path)
assert items and all(x["code"].startswith("total ") and x["validation"] == "compiled" for x in items)
assert all("Total" in x["forms"] and "arithmetic.answer" in x["operations"] and "core.print" in x["operations"] for x in items)
assert any("times" in x["code"] and "core.multiply" in x["operations"] for x in items)
for text in ["core.MULTIPLY", "total", "precedence", "no such operation"]:
    assert examples(path, "--filter", text) == [
        x for x in items if any(text.lower() in v.lower() for v in [x["title"], x["need"], *x["forms"], *x["operations"]])
    ]
run(path, "--examples", "-o", "book")
assert json.loads((folder/"book/grammar.json").read_text())["examples"] == items
page = (folder/"book/index.md").read_text()
assert "No example or kernel was run" in page and all("```tally\n" + x["code"] + "\n```" in page for x in items)
run(path, "--examples", "-o", "book", fail="Choose a folder")
run(path, "--examples", "--check", fail="cannot be combined")
run(path, "--examples", "--declarations", fail="cannot be combined")
assert "examples" not in json.loads(run(path, "--json"))
print("ok   bindings, transitive calls, filters, Markdown, folder output and conflicts")

# A grammar with no built-in recipe. Keep the comment stale after rebinding.
custom = folder / "route.fgram"
source = r'''/// ```route
/// visit AB-12
/// ```
language route { start = Trip }
tokens {
    skip SPACE = /[ \t\r\n]+/
    keywords "visit" "avoid" "via" "direct"
    token STATION = /[A-Z]{2}-[0-9]{2}/
}
rules {
    Trip = (Visit / Avoid) EOF
    Visit = "visit" STATION ("via" STATION)?
    Avoid = "avoid" STATION
}
'''
custom.write_text(source)
items = examples(custom)
assert any(x["origin"] == "documented" for x in items)
assert any("via" in x["code"] for x in items) and any("Avoid" in x["forms"] for x in items)
assert all(x["validation"] == "syntax" for x in items)
custom.write_text(source.replace('"visit"', '"reach"').replace("Visit / Avoid", "Visit / Direct")
                  .replace('Avoid = "avoid" STATION', 'Direct = "direct" STATION'))
changed = examples(custom)
assert all(x["code"].startswith(("reach ", "direct ")) and x["origin"] == "generated" for x in changed)
assert any("Direct" in x["forms"] for x in changed) and any("reach " in x["code"] for x in changed)
print("ok   custom pattern, optional clauses, stale examples, changed words and alternatives")

# Change count checks and then a binding and an operation in a local piece.
limits = folder / "limits.fgram"
limits.write_text(r'''language limits { start = File }
tokens {
    skip SPACE = /\s+/
    keywords "tap"
}
rules { File = steps:Step+ EOF
    Step = "tap"
}
checks { count File.steps at least 3 }
''')
items = examples(limits)
assert items and all(x["code"].split() == ["tap"] * 3 for x in items)
limits.write_text(limits.read_text().replace("at least 3", "at most 1"))
assert [x["code"] for x in examples(limits)] == ["tap"]
shutil.copy(path.parent / "arithmetic.fgram", folder)
copy = folder / "tally.fgram"
copy.write_text(path.read_text().replace('"times"', '"by"').replace('"total"', '"report"'))
piece = folder / "arithmetic.fgram"
piece.write_text(piece.read_text().replace("core.multiply", "core.subtract"))
items = examples(copy)
assert items and all(x["code"].startswith("report ") and "times" not in x["code"] for x in items)
assert any(" by " in x["code"] and "core.subtract" in x["operations"] for x in items)
assert not examples(copy, "--filter", "core.multiply")
print("ok   count constraints and changed operation in an included piece")

unsafe = folder / "standalone.fgram"
unsafe.write_text(r'''language standalone { start = File }
tokens { keywords "good" "bad" "read" "```" }
rules {
    File = (Good / Bad / Read / Ticks) EOF
    Good = "good"
    Bad = "bad"
    Read = "read"
    Ticks = "```"
}
lower {
    Good = "print(2);"
    Bad = "print(unknownName);"
    Read = "include \"other.flet\" as lib;"
    Ticks = "print(3);"
}
''')
items = examples(unsafe)
assert {x["code"] for x in items} == {"good", "```"} and all(x["validation"] == "compiled" for x in items)
assert "````standalone\n```\n````" in run(unsafe, "--examples")
print("ok   only successful isolated compilations, safe code fences")

# With no kernel file present the only possible check is the grammar itself.
kernel = folder / "calc.fgram"
shutil.copy(modular / "kernel-self/calc.fgram", kernel)
items = examples(kernel)
assert items and all(x["validation"] == "syntax" for x in items)
assert any("calc.combine" in x["operations"] for x in items)
(folder / "extend.calc").write_text("choose missing")
assert examples(kernel) == items
items = examples(modular / "units/units.fgram")
assert items and all(x["validation"] == "compiled" and not re.search(r"walk .*s", x["code"]) for x in items)
print("ok   absent and broken kernel ignored, domain checks honored")
PY
