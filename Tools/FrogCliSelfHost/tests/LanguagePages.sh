#!/usr/bin/env bash
# A library's guide, language reference and translated examples in frogdoc/0.
set -euo pipefail
root=$(cd "$(dirname "$0")/../../.." && pwd)
python3 - "$1" "$root" "${2:-${TMPDIR:-/tmp}}" <<'PY'
import json, pathlib, shutil, subprocess, sys, tempfile
frog, root, parent = map(lambda x: pathlib.Path(x).resolve(), sys.argv[1:])
work = pathlib.Path(tempfile.mkdtemp(dir=parent, prefix="language-pages."))
source = root / "Examples/modular/library-doc"
project = work / "project"
shutil.copytree(source, project, ignore=shutil.ignore_patterns(".frog", "build"))
output = work / "pages"
def run(*args, fail=None):
    p = subprocess.run([frog,*args], cwd=project, text=True, capture_output=True, timeout=90)
    if fail:
        assert p.returncode and fail in p.stdout+p.stderr, (args,p.stdout,p.stderr)
    else:
        assert not p.returncode, (args,p.stdout,p.stderr)
    return p.stdout

def snapshot():
    return {f.relative_to(output).as_posix():f.read_bytes() for f in output.rglob("*") if f.is_file()}

readme = (project / "README.md").read_text()
doc = ("doc", ".", "--frogpkg", "-o", output)
run(*doc)
first = snapshot()
manifest = json.loads(first["frogdoc.json"])
assert manifest["format"] == "frogdoc/0"
listed = [p["path"] for p in manifest["pages"]]
assert listed[0] == "index.md" and set(listed) == {k for k in first if k.endswith(".md")}
assert len(listed) == len(set(listed)) and all(len(first[k]) <= 524288 for k in listed)
for name in ["froglet", "fletx", "moss", "receipt", "fgram"]:
    assert f"languages/{name}.md" in listed
assert b"core.print" in first["languages/fgram.md"]
assert b"### File" in first["languages/receipt.md"]
assert b"### Module" in first["languages/froglet.md"]
for name in ["froglet", "fletx", "moss"]:
    book = first[f"languages/{name}-examples.md"]
    assert book.count(b"\n### ") >= 200 and b"No example or kernel was run." in book
    assert (b"in-memory Froglet bytecode" in book) == (name == "froglet")
assert str(work).encode() not in b"".join(first.values())
translated = "use demo.prices as prices\nshow subtotal of prices with 14 and 3"
page = first["index.md"].decode()
assert "::: tab froglet" in page and "::: tab receipt" in page and translated in page, page
assert readme == (project / "README.md").read_text()
assert run("translate", "README.md", "--from", "froglet", "--to", "receipt.fgram") == page
run(*doc)
assert snapshot() == first
run("doc", ".", "-o", work / "automatic")
assert (work / "automatic/index.md").read_text() == page
assert json.loads(run("doc", ".", "--json")) == json.loads(first["api.json"])
library = first["library/demo.prices.md"]
assert b"**Example**" in library and b"**Returns**" in library

# Public bundles need not be installed or copied into the library.
bundle = work / "separate language"
bundle.mkdir()
declaration = {"id":"display", "analyzer":"workbench", "match":{"extensions":[".display"]},
               "workbench":{"grammar":"display.fgram"}}
(bundle/"language.json").write_text(json.dumps(declaration))
other = (project/"receipt.fgram").read_text().replace("receipt","display").replace('"show"', '"display"')
(bundle/"display.fgram").write_text(other)
(bundle/"private.fgram").write_text("PRIVATE_MARKER")
extra = (*doc, "--language-bundle", bundle)
run(*extra)
extended = snapshot()
assert "languages/display.md" in extended and "languages/display-examples.md" in extended
for p in ("library/demo.prices.md", "index.md"):
    assert b"::: tab display" in extended[p] and b"display subtotal" in extended[p]
assert b"PRIVATE_MARKER" not in b"".join(extended.values())
run(*extra, "--language-bundle", bundle, fail="repeated")
run("doc", ".", "--language-bundle", bundle, fail="--frogpkg")
(bundle/"display.fgram").write_text(other.replace("language display", "language different"))
run(*extra, fail="matching language bundle")
if sys.platform != "win32":
    (bundle/"display.fgram").unlink()
    (bundle/"display.fgram").symlink_to(project/"receipt.fgram")
    run(*extra, fail="linked grammar")
assert snapshot() == extended
run(*doc)
assert snapshot() == first

# Both the reader and the writer must follow a grammar edit.
grammar = project / "receipt.fgram"
old = grammar.read_text()
grammar.write_text(old.replace('"show"', '"display"'))
run(*doc)
assert "display subtotal" in (output / "index.md").read_text()
assert "show subtotal" not in (output / "index.md").read_text()
grammar.write_text(old)
if sys.platform != "win32":
    secret = work / "outside.fgram"
    secret.write_text("/// PRIVATE_MARKER\nrules { Secret = NUMBER }\n")
    (project / "linked.fgram").symlink_to(secret)
    grammar.write_text(old + '\ninclude "linked.fgram"\n')
    run(*doc, fail="linked.fgram")
    grammar.write_text(old)
    (output / "linked.md").symlink_to(secret)
    run(*doc, fail="symbolic link")
    assert (output / "linked.md").is_symlink() and "PRIVATE_MARKER" in secret.read_text()
    (output / "linked.md").unlink()
docs = project / "docs"
docs.mkdir()
hand = docs / "frogdoc.json"
manifest["pages"] = [dict(path="index.md", title="Basket")]
hand.write_text(json.dumps(manifest))
run(*doc)
added = json.loads((output / "frogdoc.json").read_text())["pages"]
assert added[0]["title"] == "Basket" and [p["path"] for p in added] == listed
assert json.loads(hand.read_text()) == manifest
before = snapshot()
(docs / "languages").mkdir()
(docs / "languages/receipt.md").write_text("# Do not overwrite me\n")
run(*doc, fail="conflicts")
assert snapshot() == before

# Preserve runnable examples, nested demonstrations of Markdown and
# incompatible code. Refuse an entirely untranslatable page without output.
mixed = work / "mixed.md"
literal = "````markdown\n```froglet\nprint(1);\n```\n````"
incompatible = '```froglet\nprint("a string");\n```'
mixed.write_text(f"{literal}\n\n{incompatible}\n\n```froglet run\nprint(2 + 5 * 8);\n```\n")
translate = ("translate", mixed, "--from", "froglet", "--to", root / "Examples/modular/translate/words.fgram")
out = run(*translate)
assert literal in out and incompatible in out and out.count(":::: tabs") == 1
assert "answer is 2 plus begin 5 times 8 end" in out and out.count("froglet run") == 1
mixed.write_text(out)
assert not run(*translate, fail="FLW1202")
mixed.write_text("```receipt\n"+translated+"\n```\n")
back = run("translate", mixed, "--from", "receipt.fgram", "--to", "froglet")
assert "::: tab froglet" in back and "prices.subtotal(14,3)" in back.replace(" ",""), back
print("ok   frogdoc languages, public reference, imports, tabs, adaptation, custom navigation and refusal")
PY
