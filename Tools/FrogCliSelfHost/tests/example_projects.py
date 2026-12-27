"""Disk examples can use their own literal source roots and locked folder packages."""
import json
import os
from pathlib import Path
import subprocess
import sys

frog, work = Path(sys.argv[1]).resolve(), Path(sys.argv[2]).resolve()
work.mkdir(parents=True)
paths = []
expected = []


def case(name, files, error=None):
    root = work / name
    for path, text in files.items():
        target = root / path
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_text(text)
    (root / "expected.txt").write_text("answer\n")
    paths.append(root)
    expected.append(error)
    return root


simple = {"main.flet": 'print("answer");\n'}
case("explicit-std", {**simple, "project.pad": 'project pond { include std; startup = "main.flet" }'})
case("no-std", {**simple, "project.pad": 'project pond { version = "1.0.0"; startup = "main.flet" }'}, "FLET1204")
case("no-grant", {"main.flet": 'include std.fs as fs;\nprint(fs.exists("missing"));\n',
                  "project.pad": "project pond { include std }"}, "FLET4202")
case("unknown-edition", {**simple, "project.pad": 'project pond { include std; edition = 2030 }'}, "FLET1509")
case("script-after-project", simple)
providers = {"main.flet": "import source.{label};\nprint(label());\n",
             "source.flet": 'export fun label(): String { return "original"; }\n',
             "local.flet": 'export fun label(): String { return "answer"; }\n'}
case("replacement", {**providers, "project.pad": "project app { include std; replace { source = local } }"})
for title, setting in [("same", "source = source"), ("duplicate", "source = local; source = source")]:
    case("replacement-" + title, {**providers, "project.pad": "project app { include std; replace { " + setting + " } }"}, "FLET1763")
for title, setting in [("cycle", "source = local; local = source"), ("chain", "source = local; local = other"),
                       ("shared", "source = local; other = local")]:
    # A provider is selected once, even if it is itself a role.
    case("replacement-" + title, {**providers, "other.flet": providers["source.flet"],
                                   "project.pad": "project app { include std; replace { " + setting + " } }"})
for title, setting in [("absent", "source = unknown"), ("string", 'source = "local"'),
                       ("qualified", "source = std.math"), ("entry", "source = main"),
                       ("stdlib", "std = local"), ("partial", "source = local; other = missing")]:
    # Unsafe or incomplete settings are ignored together. With no include
    # the manifest would also remove the implicit std of this script.
    case("replacement-" + title, {**providers, "main.flet": simple["main.flet"],
                                  "project.pad": "project app { replace { " + setting + " } }"})
case("replacement-isolated", {**providers, "source.flet": providers["local.flet"],
                              "local.flet": providers["source.flet"]})
grammar = r'''language sayings {
    forms = module
    start = Line
}
tokens {
    skip space = /[ \t\r\n]+/
    token WORD = /[a-z]+/
}
rules { Line = word:WORD EOF }
lower { Line = "export fun message(): String { return \"{word}\"; }" }
'''
sample = {"project.pad": 'project pond { include std; languages { say = "word.fgram" } }',
          "main.flet": 'include "text.say" as sample;\nprint(sample.message());\n',
          "text.say": "answer", "word.fgram": grammar}
case("module-language", sample)
case("module-invalid", {**sample, "text.say": "42"}, "FLW1002")
case("module-alias", {**sample, "project.pad": sample["project.pad"].replace('say =', 'also = "word.fgram"; say ='),
                      "main.flet": 'include "text.say" as a;\ninclude "more.also" as b;\nprint(a.message() + b.message());\n',
                      "text.say": "ans", "more.also": "wer"})
case("module-toml", {"project.pad": 'project demo { include std; languages { toml = "interop.toml" } }',
                     "main.flet": 'include "data.toml" as data;\nprint(data.label);\n', "data.toml": 'label = "answer"\n'})
case("module-restricted", {**sample, "main.flet": sample["main.flet"].replace('print(sample.message());',
      'include std.fs as fs;\nprint(fs.exists(sample.message()));')}, "FLET4202")
for name, bad in [
    ("include", grammar + 'include "other.fgram"\n'),
    ("extends", grammar.replace("tokens {", 'extends "other.fgram"\ntokens {')),
    ("kernel", grammar.replace("start = Line", 'start = Line\n    kernel = "extend.flet"')),
    ("runtime", grammar.replace("start = Line", 'start = Line\n    runtime = "other.flet"')),
    ("external", grammar + 'operations math { get(value: Expression): Expression = from "other.flet" }\n'),
    ("missing", "no grammar"),
    ("large", grammar.ljust(65537)), ("nul", grammar + "\0"),
]:
    case("grammar-" + name, {**sample, "word.fgram": bad}, "FLET1280")
for name, setting in [("outside", 'say = "../word.fgram"'), ("device", 'say = "con.fgram"'),
                      ("pattern", '"*.say" = "word.fgram"'), ("reserved", 'say = "word.fgram"; json = "word.fgram"'),
                      ("conflict", 'say = "word.fgram"; say = "word.fgram"')]:
    case("grammar-" + name, {**sample, "project.pad": 'project demo { include std; languages { ' + setting + ' } }'}, "FLET1280")
case("grammar-atomic", {**sample, "project.pad": sample["project.pad"].replace("include std", "include std; capabilities fs")}, "FLET1280")
case("grammar-size", {**sample, "text.say": "x"*65537}, "FLET1280")
case("grammar-maximum", {**sample, **{f"part{i}.flet": "" for i in range(12)}})
case("grammar-excess", {**sample, **{f"part{i}.flet": "" for i in range(13)}}, "FLET1280")
case("grammar-isolated", {**sample, "project.pad": "project pond { include std }"}, "FLET1280")
if os.name == "posix":
    for path in ["text.say", "word.fgram"]:
        for kind in ["link", "pipe"]:
            root = case("grammar-" + kind + "-" + path, {k: v for k, v in sample.items() if k != path}, "FLET1280")
            if kind == "link":
                (root / path).symlink_to(work / "module-language" / path)
            else:
                os.mkfifo(root / path)
    root = case("grammar-unused", {**sample, "main.flet": '// include "ignored.say" as x;\n' + sample["main.flet"]})
    os.mkfifo(root / "ignored.say")
registry = work / "languages" / "installed"
registry.mkdir(parents=True)
(registry / "language.json").write_text(json.dumps({
    "schemaVersion": 1, "id": "installed", "kind": "language", "analyzer": "workbench",
    "match": {"extensions": [".say"]}, "workbench": {"grammar": "word.fgram"}}))
(registry / "word.fgram").write_text(grammar)
for label, setting in (
    ("binding", 'import ".env" using interop.env as env'),
    ("computed", 'startup = if (true) "main.flet" else "other.flet"'),
    ("path", 'startup = "../main.flet"'),
    ("grants", 'capability fs "private"'),
    ("loader", 'extensions = ["external.json"]'),
    ("blackbox-binding", 'blackbox { enabled = if (true) true else false }'),
    ("blackbox-other", 'blackbox { other = true }'),
):
    # Unsupported metadata stays outside the scratch project. In particular
    # it cannot remove the script's implicit std or trigger an external read.
    case("flat-" + label, {**simple, "project.pad": "project demo { " + setting + " }"})
if os.name == "posix":
    root = case("flat-pipe", simple)
    os.mkfifo(root / "project.pad")
    root = case("flat-link", simple)
    (root / "project.pad").symlink_to(work / "no-std/project.pad")

source = {
    "main.flet": "import tools.answer;\nprint(answer());\n",
    "project.pad": 'project demo { include std; sources = "code/src" }\n',
    "code/src/tools.flet": 'export fun answer(): String { return "answer"; }\n',
}
case("source-root", {**source, "tools.flet": "invalid root module"})
case("no-implicit-root", {k: v for k, v in source.items() if k != "project.pad"}, "FLET1302")
case("parent", {**source, "project.pad": source["project.pad"].replace("code/src", "../source-root/code/src")}, "FLET1302")
case("no-extra-rights", {**source, "main.flet": 'import tools.answer;\ninclude std.fs as fs;\nprint(fs.readText(answer()));'}, "FLET4202")

pad = 'project demo { include std; dependencies { pond.tools { path = "lib" } } }\n'
child = 'project pond.tools { version = "1.0.0"; include std; api { modules = ["tools"] } }\n'
lock = json.dumps({"formatVersion": 2, "requires": {"pond.tools": "path:lib"},
                   "packages": {"pond.tools": {"path": "lib", "version": "1.0.0", "dependencies": {}}}})
package = {
    "main.flet": "import pond.tools.answer;\nprint(answer());\n",
    "project.pad": pad, "frog.lock": lock, "lib/project.pad": child,
    "lib/tools.flet": source["code/src/tools.flet"],
}
case("package", package)
case("private-module", {**package, "main.flet": "import pond.tools.extra.answer;\nprint(answer());\n",
                        "lib/tools/extra.flet": package["lib/tools.flet"]}, "FLET1312")
case("undeclared-access", {**package, "lib/tools.flet": 'include std.fs as fs;\n'
                           'export fun answer(): String { return fs.readText("x"); }\n'}, "FLET1736")
case("unlocked", {k: v for k, v in package.items() if k != "frog.lock"}, "FLET1302")
case("outside-project", {**package, "project.pad": pad.replace('"lib"', '"../package/lib"'),
                         "frog.lock": lock.replace("lib", "../package/lib")}, "FLET1302")
for name, path, text in (
    ("stale", "lib/project.pad", child.replace("1.0.0", "2.0.0")),
    ("transitive", "lib/project.pad", child.replace("include std", 'include std; dependencies { other { path = "../other" } }')),
    ("expression", "project.pad", pad.replace("include std", "include std; const answer = 42")),
    ("binding", "lib/project.pad", child.replace("include std", 'include std; include "env.toml" using interop.toml as env')),
    ("grant", "project.pad", pad.replace("include std", "include std; capabilities fs")),
    ("lock-grant", "frog.lock", lock.replace('"dependencies": {}', '"dependencies": {}, "capabilities": ["fs"]')),
    ("duplicate", "frog.lock", lock.replace('"path": "lib"', '"path": "../other", "path": "lib"')),
    ("outside", "frog.lock", lock.replace('"lib"', '"../lib"')),
    ("overlong", "frog.lock", lock.ljust(65537)),
):
    case(name, {**package, path: text}, "FLET1302")
if os.name == "posix":
    for name in ("project.pad", "frog.lock", "lib/project.pad"):
        root = case("link-" + name.replace("/", "-"), {k: v for k, v in package.items() if k != name}, "FLET1302")
        (root / name).symlink_to(work / "package" / name)
limit = {**package, **{f"item{i}.flet": "" for i in range(11)}}
case("sixteen", limit)
case("seventeen", {**limit, "item11.flet": ""}, "FLET1302")
case("total", {**package, **{f"part{i}.flet": " " * 65500 for i in range(4)}}, "FLET1302")


# Only pond.tools depends on the sibling, even when both ship in the example.
def neighbors(name):
    graph = json.loads(lock)
    graph["packages"]["pond.tools"]["dependencies"][name] = "0.2.0"
    graph["packages"][name] = {"path": "words", "version": "0.2.0", "dependencies": {}}
    edge = 'dependencies { ' + name + ' { path = "../words" } }'
    return {
        **package, "frog.lock": json.dumps(graph),
        "lib/project.pad": child.replace("include std", "include std; " + edge),
        "lib/tools.flet": "import " + name + ".{label};\nexport fun answer(): String { return label(); }\n",
        "words/project.pad": "project " + name + ' { version = "0.2.0"; include std }\n',
        "words/words.flet": 'export fun label(): String { return "answer"; }\n',
    }


for name in ("words", "lily.words"):
    graph = neighbors(name)
    case("neighbors-" + name, graph)
    case("not-yours-" + name, {**graph, "main.flet": "import pond.tools.answer;\nimport " + name +
                               ".{label};\nprint(answer(), label());\n"}, "FLET1734")

chain = neighbors("words")
edge = chain["lib/project.pad"]
leaf = chain["words/project.pad"]
case("leaf-no-grant", {**chain, "words/words.flet": 'include std.fs as fs;\n'
                       'export fun label(): String { return fs.readText("x"); }\n'}, "FLET1736")
case("chain-sixteen", {**chain, **{f"extra{i}.flet": "" for i in range(9)}})
case("chain-seventeen", {**chain, **{f"extra{i}.flet": "" for i in range(10)}}, "FLET1302")
case("chain-unlocked", {k: v for k, v in chain.items() if k != "frog.lock"}, "FLET1302")
case("chain-overlap", {**chain, "project.pad": pad.replace("include std", 'include std; sources = "words"'),
                       "main.flet": "import words.{label};\nprint(label());\n"}, "FLET1302")
unreachable = json.loads(chain["frog.lock"])
unreachable["packages"]["pond.tools"]["dependencies"] = {}
case("chain-orphan", {**chain, "lib/project.pad": child, "frog.lock": json.dumps(unreachable)}, "FLET1302")
for name, path, text in (
    ("stale", "words/project.pad", leaf.replace("0.2.0", "0.3.0")),
    ("name", "words/project.pad", leaf.replace("words", "other")),
    ("sources", "words/project.pad", leaf.replace("include std", 'sources = "../lib"')),
    ("grant", "words/project.pad", leaf.replace("include std", "capabilities fs")),
    ("binding", "words/project.pad", leaf.replace("include std", 'import ".env" using interop.env as env')),
    ("large", "words/project.pad", leaf.ljust(65537)),
    ("nul", "words/project.pad", leaf + "\0"),
    ("undeclared-edge", "lib/project.pad", child),
    ("registry", "lib/project.pad", edge.replace('{ path = "../words" }', '= "0.2.0"')),
    ("extra-option", "lib/project.pad", edge.replace('"../words"', '"../words"; features = [derive]')),
    ("missing-edge", "frog.lock", chain["frog.lock"].replace('{"words": "0.2.0"}', '{}')),
    ("wrong-version", "frog.lock", chain["frog.lock"].replace('"words": "0.2.0"', '"words": "0.3.0"')),
    ("lock-grant", "frog.lock", chain["frog.lock"].replace('"path": "words"', '"path": "words", "capabilities": ["fs"]')),
    ("lock-path", "frog.lock", chain["frog.lock"].replace('"path": "words"', '"path": "../words"')),
):
    case("chain-" + name, {**chain, path: text}, "FLET1302")
for i, bad in enumerate(["../../words", "../words/../words", "..//words", "/words", r"..\\words", "../lib"]):
    case(f"chain-path-{i}", {**chain, "lib/project.pad": edge.replace("../words", bad)}, "FLET1302")
cycle = json.loads(chain["frog.lock"])
cycle["packages"]["words"]["dependencies"]["pond.tools"] = "1.0.0"
case("chain-cycle", {**chain, "frog.lock": json.dumps(cycle),
                     "words/project.pad": leaf.replace("include std", 'dependencies { pond.tools { path = "../lib" } }')}, "FLET1302")
shared = json.loads(chain["frog.lock"])
shared["requires"]["words"] = "path:words"
both = {**chain, "frog.lock": json.dumps(shared),
        "project.pad": pad.replace("pond.tools", 'words { path = "words" }; pond.tools'),
        "main.flet": "import pond.tools.answer;\nimport words.{label};\nprint(label());\n"}
case("shared", both)
case("shared-conflict", {**both, "lib/project.pad": edge.replace("../words", "../wrong")}, "FLET1302")
if os.name == "posix":
    for kind in ("link", "pipe"):
        root = case("chain-" + kind, {k: v for k, v in chain.items() if k != "words/project.pad"}, "FLET1302")
        if kind == "link":
            (root / "words/project.pad").symlink_to(work / "neighbors-words/words/project.pad")
        else:
            os.mkfifo(root / "words/project.pad")

result = subprocess.run([frog, "examples", "check", *paths, "--json"], capture_output=True,
                        text=True, timeout=60, env=dict(os.environ, NO_COLOR="1", FROGLET_LANGUAGES=str(registry.parent)))
assert result.returncode == 1, result
rows = json.loads(result.stdout)["examples"]
assert len(rows) == len(paths), rows
for root, row, error in zip(paths, rows, expected):
    assert Path(row["origin"]) == root, row
    if error is None:
        assert row["status"] == "passed" and row["result"]["stdout"] == "answer\n", row
    else:
        assert row["status"] == "failed" and error in row["result"]["stderr"], row
        assert not row["result"]["stdout"], row
        message = row["result"]["stderr"]
        if error == "FLET1302" and (root.name.startswith("chain-") or root.name == "shared-conflict"):
            # Reject the entire graph, even if the invalid entry is a leaf.
            assert message.startswith("main.flet:1:1: error FLET1302:"), row
        if error == "FLET1734":
            assert row["result"]["exitCode"] == 1, row
            assert message.startswith("main.flet:2:1: error FLET1734:") and message.count("error FLET") == 1, row
    assert not (root / ".frog").exists()
assert not (work / "unlocked/frog.lock").exists()
assert not (work / "chain-unlocked/frog.lock").exists()

# Check errors in literal settings without activating a project, opening
# bindings, following a startup path or granting a capability.
negative = []
def rejection(name, settings, code, transcript=None):
    root = work / name
    root.mkdir()
    (root / "main.flet").write_text('print("must not run");\n')
    (root / "project.pad").write_text("project pond {\n    " + settings + "\n}\n")
    (root / "example.json").write_text(json.dumps({"expectExit": 1, "expectCodes": [code]}))
    if transcript is not None:
        (root / "expected.txt").write_text(transcript)
    negative.append(root)
    return root


report = """error FLET1501: Unknown setting 'shade' in the project block (Docs/MANIFEST.md lists every setting).
  --> project.pad:2:5
  |
2 |     shade = green
  |     ^^^^^

error: Compilation failed: 1 error(s)
"""
rejection("unregistered", "include std, absent", "FLET1504")
rejection("bad-start", 'startup { file = "../other/main.flet", function = main }', "FLET1505")
rejection("contradiction", 'capability fs "notes"; forbid fs', "FLET1526")
rejection("unknown", "shade = green", "FLET1501", report)
rejection("wrong-column", "shade = green", "FLET1501", report.replace(":2:5", ":2:6"))
rejection("wrong-code", "shade = green", "FLET1505", report)
rejection("wrong-text", "shade = green", "FLET1501", report.replace("green", "blue"))
rejection("wrong-mark", "shade = green", "FLET1501", report.replace("^^^^^", "^^^^"))
rejection("valid-metadata", 'capability fs "notes"', "FLET1501")
bound = rejection("no-evaluation", 'import ".env" using interop.env as env; shade = green', "FLET1501")
if os.name == "posix":
    os.mkfifo(bound / ".env")
p = subprocess.run([frog, "examples", "check", *negative, "--json"], capture_output=True,
                   text=True, timeout=30, env=dict(os.environ, NO_COLOR="1"))
rows = json.loads(p.stdout)["examples"]
assert p.returncode == 1 and len(rows) == len(negative), p
for i, row in enumerate(rows):
    assert row["status"] == ("passed" if i < 4 else "failed"), row
    if i < 8:
        assert row["result"]["exitCode"] == 1 and not row["result"]["stdout"], row
        assert "project.pad" in row["result"]["stderr"], row
    else:
        assert row["result"]["exitCode"] == 0, row
    assert not (negative[i] / ".frog").exists()
print("ok   in-memory project diagnostics, exact excerpts, no binding reads or grants")

# The compiler may issue warnings and still produce a program. Only the
# warnings of this compilation can match an expected code on a successful run.
warn = work / "warning"
warn.mkdir()
(warn / "expected.txt").write_text("ran\n")
(warn / "main.flet").write_text('print("ran");\n')
for enabled, code, exit_code, success in [
    ("maybe", "FLET1521", None, True), ("true", "FLET1521", None, False),
    ("maybe", "FLET1521", 0, True), ("maybe", "FLET1501", 0, False),
    ("maybe", "FLET1521", 1, False), ("maybe", "FLET1521", 2, False),
]:
    (warn / "project.pad").write_text("project pond {\n    include std\n    blackbox { enabled = " + enabled + " }\n}\n")
    meta = {"expectCodes": [code]}
    if exit_code is not None:
        meta["expectExit"] = exit_code
    (warn / "example.json").write_text(json.dumps(meta))
    result = subprocess.run([frog, "examples", "check", warn, "--json"], capture_output=True,
                            text=True, timeout=30, env=dict(os.environ, NO_COLOR="1"))
    row, = json.loads(result.stdout)["examples"]
    assert result.returncode == int(not success) and row["status"] == ("passed" if success else "failed"), row
    actual = row["result"]
    assert actual["exitCode"] == 0 and actual["stdout"] == "ran\n" and not actual["stderr"], row
    if success:
        assert actual["warningCodes"] == ["FLET1521"], row
    if enabled == "true":
        assert "warningCodes" not in actual, row
print("ok   successful runs can document real warnings without masking errors")

if os.name == "posix":
    # A failure to write a source file must not satisfy an expected compiler
    # rejection. The size limit applies only to the child; its output is piped.
    import resource
    import signal
    def limit_child():
        signal.signal(signal.SIGXFSZ, signal.SIG_IGN)
        resource.setrlimit(resource.RLIMIT_FSIZE, (1, 1))
    for mode in ("vm", "command"):
        root = work / ("write-" + mode)
        root.mkdir()
        (root / "main.flet").write_text("print(unknown);\n")
        metadata = {"expectExit": 1}
        if mode == "command":
            metadata["command"] = "check main.flet"
        (root / "example.json").write_text(json.dumps(metadata))
        p = subprocess.run([frog, "examples", "check", root, "--json"], capture_output=True,
                           text=True, timeout=30, preexec_fn=limit_child)
        assert p.returncode == 1, p
        row, = json.loads(p.stdout)["examples"]
        assert row["status"] == "failed" and "Cannot prepare" in row["detail"], row
print("ok   example source roots, package API and capability checks, rejected metadata and file limits")
