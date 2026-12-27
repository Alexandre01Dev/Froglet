"""Disk modules, isolation of virtual command lines and input checks."""
import json
import os
from pathlib import Path
import subprocess
import sys

frog, work = Path(sys.argv[1]).resolve(), Path(sys.argv[2]).resolve()
work.mkdir(parents=True)
temp = work / "temp ' & $(echo marker)"
old = temp / "frog-examples"
old.mkdir(parents=True)
(old / "keep").write_text("unchanged")
env = dict(os.environ, TEMP=str(temp), TMPDIR=str(temp), NO_COLOR="1")


def create(label, code, output="ok\n"):
    root = work / label
    root.mkdir()
    (root / "main.flet").write_text(code)
    (root / "expected.txt").write_text(output)
    return root


def check(path, status, reason=""):
    command = [frog, "examples", "check", path, "--json"]
    result = subprocess.run(command, capture_output=True, text=True, timeout=30, env=env)
    assert list(temp.iterdir()) == [old] and (old / "keep").read_text() == "unchanged"
    assert result.returncode == int(status not in ("passed", "compiled")), (path, result)
    expected_error = "" if status in ("passed", "compiled") else (
        "error: 1 example check failed of 1\n"
        "  → Fix the example, or what it must give (expected.txt, expectExit, expectCodes).\n"
    )
    assert result.stderr == expected_error, result.stderr
    row, = json.loads(result.stdout)["examples"]
    assert row["status"] == status and reason in row.get("detail", ""), (path, row)
    if status == "invalid":
        assert "result" not in row
    return row.get("result")


plain = 'print("ok");\n'
example = create("module ' $(echo injected)", "import pond.fish.label;\nprint(label());\n")
pond = example / "pond"
pond.mkdir()
(pond / "fish.native.flet").write_text('export fun label(): String { return "ok"; }\n')
(pond / "fish.web.flet").write_text('export fun label(): String { return "wrong"; }\n')
(pond / "project.pad").write_text("deliberately invalid")
(pond / "node_modules").mkdir()
(pond / "node_modules/bad-name.flet").write_text("ignored")
assert check(example, "passed")["stdout"] == "ok\n"
deep = create("depth", plain)
leaf = deep
for _ in range(8):
    leaf = leaf / "nested"
    leaf.mkdir()
(leaf / "item.flet").write_text("")
check(deep, "passed")
(leaf / "extra").mkdir()
check(deep, "invalid", "8 levels")
many = create("folders", plain)
for i in range(32):
    (many / f"dir{i}").mkdir()
check(many, "passed")
(many / "more").mkdir()
check(many, "invalid", "32 module folders")
files = create("files", plain) / "lib"
files.mkdir()
for i in range(15):
    (files / f"s{i}.flet").write_text("")
check(files.parent, "passed")
(files / "s15.flet").write_text("")
check(files.parent, "invalid", "at most 16")
bad = create("limits", plain) / "lib"
bad.mkdir()
item = bad / "helper.flet"
item.write_text(" " * 65537)
check(bad.parent, "invalid", "65536")
item.write_bytes(b" " * 196612)
check(bad.parent, "invalid", "Cannot check module file")
if os.name == "posix":
    item.unlink()
    item.symlink_to(example / "main.flet")
    check(bad.parent, "invalid", "Cannot check module file")
    item.unlink()
    os.mkfifo(item)
    check(bad.parent, "invalid", "Cannot check module file")
    root = create("top-link", plain)
    (root / "helper.flet").symlink_to(example / "main.flet")
    check(root, "invalid", "Cannot check module file")
    for label, target in (("outside", pond), ("inside", example)):
        base = create(label, plain)
        (base / "link").symlink_to(base if label == "inside" else target, target_is_directory=True)
        check(base, "invalid", "Cannot check module folder")

cli = create("virtual-args", """include std.cli as cli;
var words = cli.args();
print(words.length);
words.add("local");
print(words.length, cli.args().length);
cli.eprint("private");
""", "0\n1 0\n")
assert check(cli, "passed")["stderr"] == "private\n"
cli = create("streams", 'include std.cli as cli;\ncli.eprint("ok");\n')
assert check(cli, "failed", "it prints something else")["stderr"] == "ok\n"
long = create("bounded-errors", 'include std.cli as cli;\nfor (i in 0..17000) { cli.eprint("abc"); }\nprint("ok");\n')
report = check(long, "passed")
assert report["stderr"] == "abc\n" * 16384 and report["stderrTruncated"] and not report["stdoutTruncated"]
total = create("total", plain)
for i in range(4):
    (total / f"part{i}.flet").write_text(" " * 65536)
check(total, "invalid", "262144")
blocked = create("isolated", 'include std.fs as fs;\nprint(fs.readText("main.flet"));')
check(blocked, "failed", "FLETVM02")
if os.name == "posix":
    result = subprocess.run([frog, "examples", "check", example, "--json"], cwd=work, capture_output=True,
                            text=True, timeout=15, env=dict(env, TMPDIR=str(work / "absent")))
    assert result.returncode == 1 and "Cannot create a temporary folder" in result.stderr, result
    assert not (work / "e0").exists()
print("ok   example subfolders, limits, virtual arguments and separate standard error")

meta = create("metadata & [1]", plain)
for name in ("expected.txt", "example.json", "stdin.txt"):
    path = meta / name
    path.write_text("x" * 65537)
    check(meta, "invalid", "Cannot read '" + name + "'")
    path.write_bytes(b"x" * 196612)
    check(meta, "invalid", "Cannot read '" + name + "'")
    path.unlink()
    if os.name == "posix":
        for target in (example / "main.flet", work / "absent"):
            path.symlink_to(target)
            check(meta, "invalid", "Cannot read '" + name + "'")
            path.unlink()
        os.mkfifo(path)
        check(meta, "invalid", "Cannot read '" + name + "'")
        path.unlink()
    if name == "expected.txt":
        path.write_text("ok" + " " * 65534)
        check(meta, "passed")
(meta / "expected.txt").write_text("ok\n")
check(meta, "passed")
if os.name == "posix":
    collection = work / "collection"
    collection.mkdir()
    (collection / "cycle").symlink_to(collection, target_is_directory=True)
    (collection / "other").symlink_to(example, target_is_directory=True)
    (collection / "guide.md").write_text("```froglet run\nprint(42);\n```\n```output\n42\n```\n")
    assert check(collection, "passed")["stdout"] == "42\n"
    for leaf in ("info.md", "coderun-examples.json"):
        path = collection / leaf
        path.symlink_to(collection / "guide.md")
        check(path, "invalid", "regular file")
        path.unlink()
        os.mkfifo(path)
        check(path, "invalid", "regular file")
        path.unlink()
    program = create("command", plain)
    (program / "example.json").write_text('{"run":false,"command":"check main.flet"}')
    (program / "future").symlink_to(example, target_is_directory=True)
    check(program, "invalid", "Cannot check command input")
    (program / "future").unlink()
    os.mkfifo(program / "input.txt")
    check(program, "invalid", "Cannot check command input")
print("ok   bounded metadata, regular documents and no traversal of linked child folders")

assets = create("assets", """include std.dom;
include "theme.moss" as theme;
include "page.html" as page;
include "app.css" as css;
import view.answer;
print(answer());
""", "42\n")
(assets / "theme.moss").write_text("style card { color: #123 }\n")
(assets / "page.html").write_text('<div id="card">Hello</div>\n')
(assets / "app.css").write_text(".card { color: red; }\n")
(assets / "view.fletx").write_text("export fun answer(): Int { return 42; }\n")
(assets / "Badge.mobile.fletx").write_text("not selected")
(assets / "example.json").write_text('{"run":false}')
assert check(assets, "compiled")["exitCode"] == 0
for name in ("theme.moss", "page.html", "app.css", "view.fletx"):
    path = assets / name
    data = path.read_bytes()
    path.unlink()
    check(assets, "failed", "FLET1302")
    if os.name == "posix":
        path.symlink_to(example / "main.flet")
        check(assets, "invalid", "Cannot check module file")
        path.unlink()
    path.write_bytes(data)
for name in ("CON.fletx", "prn.css", "LPT1.html", "NUL.moss", "x.jvm.fletx", "x.web.ios.fletx"):
    if os.name == "nt" and name.split(".")[0] != "x":
        continue
    path = assets / name
    path.write_text("")
    check(assets, "invalid", "is not a file name")
    path.unlink()
web = create("web", "export fun title(): String { return \"pond\"; }\n", "")
(web / "example.json").write_text('{"run":false,"expectExit":1,"expectCodes":["FLET1202"]}')
(web / "main.fletx").write_text("import main.title;\nprint(unknown);\n")
assert "FLET1202" in check(web, "compiled")["stderr"]
isolated = subprocess.run([frog, "examples", "check", web, example, "--json"],
                          capture_output=True, text=True, timeout=30, env=env)
assert [r["status"] for r in json.loads(isolated.stdout)["examples"]] == ["compiled", "passed"]
(web / "main.flet").write_text("const item = 1;\nitem = 2;\n")
check(web, "failed", "FLET1206")
print("ok   disk screens, styles and pages, companion diagnostics and original entry priority")

def pages(paths, failed=0):
    p = subprocess.run([frog, "examples", "check", *paths, "--pages", "--json"],
                       capture_output=True, text=True, timeout=30, env=env)
    assert p.returncode == int(failed != 0), p
    data = json.loads(p.stdout)
    assert data["failed"] == failed and list(temp.iterdir()) == [old], data
    assert all(row["tier"] == "web" for row in data["examples"]), data
    return data["examples"]


# Even the same error in the console cannot satisfy the page expectation.
(web / "main.flet").write_text("print(unknown);\n")
row, = pages([web], 1)
assert "main.flet did not compile" in row["detail"], row
(web / "main.flet").write_text('export fun title(): String { return "pond"; }\n')
row, = pages([web])
assert row["status"] == "compiled" and row["result"]["exitCode"] == 1, row
(web / "example.json").write_text('{"run":false,"expectExit":1,"expectCodes":["FLET1206"]}')
row, = pages([web], 1)
assert "FLET1202" in row["detail"], row
(web / "main.fletx").write_text("print(1);\n")
row, = pages([web], 1)
assert row["result"]["exitCode"] == 0, row
(web / "example.json").write_text('{"run":true}')
(web / "main.flet").write_text('print("console");\n')
(web / "expected.txt").write_text("console\n")
(web / "main.fletx").write_text('import calc.twice;\nprint(twice(2));\n')
(web / "calc.dew").write_text("export fun twice(x: Int): Int { return x + x }\n")
command_page = create("web-command", "print(unknown);\n")
(command_page / "main.fletx").write_text("print(unknown);\n")
(command_page / "example.json").write_text('{"command":"check main.flet"}')
row, = pages([web, example, command_page])
assert row["status"] == "compiled" and not row["result"]["stdout"], row
(web / "calc.dew").write_text("export fun twice(x: Int): Int { return missing }\n")
row, = pages([web], 1)
assert "calc.dew" in row["result"]["stderr"], row
assert check(web, "passed")["stdout"] == "console\n"
bad = subprocess.run([frog, "examples", "check", web, "--tiers", "vm", "--pages"],
                     capture_output=True, text=True, timeout=30, env=env)
assert bad.returncode == 64 and "--pages cannot be combined" in bad.stderr, bad
help_text = subprocess.check_output([frog, "help", "examples"], text=True, timeout=30, env=env)
assert "--pages" in help_text
assert "--transcripts" in help_text
page_host = create("web-host", "print(42);\n", "")
(page_host / "example.json").write_text('{"run":false,"expectExit":1,"expectCodes":["FLET1725"]}')
(page_host / "main.fletx").write_text('include std.fs as fs;\nprint(fs.readText("no"));\n')
for flags in [[], ["--pages"]]:
    for profile, code in [("cli", "FLET4123"), ("site", "FLET1725")]:
        p = subprocess.run([frog, "examples", "check", page_host, "--json", "--transcripts", profile, *flags],
                           capture_output=True, text=True, timeout=30, env=env)
        row, = json.loads(p.stdout)["examples"]
        assert p.returncode == int(profile == "cli") and code in row["result"]["stderr"], row
        assert row["result"]["exitCode"] == 1 and not row["result"]["stdout"], row
print("ok   companion pages, no execution, console precedence, expected rejections and isolated Web imports")

native_system = {"darwin": "macos", "win32": "windows", "linux": "linux"}.get(sys.platform, "linux")
platform = create("platform", """include std.platform as platform;
import choice.{label};
const selected = when platform { web => "page", _ => "machine" };
print(platform.name(), platform.target(), platform.isWeb(), label, selected, platform.form());
""", native_system + " native false common machine desktop\n")
(platform / "choice.flet").write_text('export const label = "common";\n')
(platform / "choice.web.flet").write_text('export const label = "browser";\n')
assert check(platform, "passed")["stdout"].startswith(native_system + " native ")
(platform / "expected.txt").write_text("web web true browser page desktop\n")
result = subprocess.run([frog, "examples", "check", "--target", "web", platform, command_page, "--json"],
                        capture_output=True, text=True, timeout=30, env=env)
assert result.returncode == 0, result
ran, skipped = json.loads(result.stdout)["examples"]
assert ran["tier"] == "vm" and ran["status"] == "passed" and ran["result"]["stdout"] == "web web true browser page desktop\n", ran
assert skipped["tier"] == "frog" and skipped["status"] == "skipped", skipped
for flags in [["--target", "web", "--pages"], ["--target", "unknown"]]:
    result = subprocess.run([frog, "examples", "check", platform, *flags], capture_output=True, text=True, timeout=30, env=env)
    assert result.returncode == 64 and "--target" in result.stderr, result
result = subprocess.run([frog, "examples", "check", blocked, "--target", "web", "--json"],
                        capture_output=True, text=True, timeout=30, env=env)
blocked_row, = json.loads(result.stdout)["examples"]
assert result.returncode == 1 and "FLET1725" in blocked_row["result"]["stderr"] and not blocked_row["result"]["stdout"], result
print("ok   VM platform constants, Web variants, platform branches and host restrictions")

# A standalone file that is explicitly compile-only may ask for names in
# installed standard libraries. It cannot grant that ability to its neighbor.
def signatures(label, source, compile_only=True):
    root = create("signatures-" + label, source + '\nprint("must not run");\n', "")
    if compile_only:
        (root / "example.json").write_text('{"run":false}')
    return root


refused = [
    signatures("path", 'import python "../outside" as m;'),
    signatures("empty", 'import python "a..b" as m;'),
    signatures("absolute", 'import python "/outside" as m;'),
    signatures("file", 'import python "thing.py" as m;'),
    signatures("rust", 'import rust "local" as m;'),
    signatures("header", 'import c "stdlib.h" as m;'),
    signatures("java-path", 'import java "java.lang../Test" as m;'),
    signatures("java-file", 'import java "java.lang.Test.java" as m;'),
    signatures("class", 'import java "other.Test" as m;'),
    signatures("assembly", 'import csharp "Custom.Type" as m;'),
    signatures("long", 'import python "' + 'a' * 129 + '" as m;'),
    signatures("run", 'import python "math";', False),
    signatures("project", 'import python "math";'),
    signatures("multiple", 'import python "math";'),
]
(refused[-2] / "project.pad").write_text("project pond { include std }")
(refused[-1] / "side.flet").write_text("export const value = 2;\n")
positive = [
    signatures("python", 'import python "math";\nprint(math.sqrt(9));'),
    signatures("java", 'import java "java.lang.Math" as math;\nprint(math.sqrt(9.0));'),
    signatures("dotnet", 'import csharp "System.IO.Path" as path;\nprint(path.Combine("a", "b"));'),
]
absent = [
    signatures("missing-python", 'import python "froglet_missing_module_9821";'),
    signatures("missing-java", 'import java "java.lang.MissingFrogletType9821";'),
    signatures("missing-type", 'import csharp "System.MissingFrogletType9821";'),
]
inputs = positive + refused + absent
checked = subprocess.run([frog, "examples", "check", *inputs, "--json"],
                         capture_output=True, text=True, timeout=60,
                         env=dict(env, FROG_PYTHON=str(work / "not-an-installation")))
assert checked.returncode == 1, checked
rows = json.loads(checked.stdout)["examples"]
assert len(rows) == len(inputs)
for root, row in zip(inputs, rows):
    answer = row["result"]
    assert Path(row["origin"]) == root and not answer["stdout"], row
    if root in refused:
        assert row["status"] == "failed" and "FLET1872" in answer["stderr"], row
    elif root in absent:
        assert row["status"] == "failed" and any(code in answer["stderr"] for code in ("FLET1392", "FLET1302", "FLET1395")), row
        assert "not-an-installation" not in answer["stderr"], row
        assert "froglet/python.flet" not in answer["stderr"], row
    elif row["status"] != "compiled":
        # A machine without the appropriate SDK still reports a real error.
        missing = "FLET1395" if sys.platform == "win32" and root == positive[0] else "FLET1392"
        assert row["status"] == "failed" and missing in answer["stderr"], row
    else:
        assert answer["ok"] and not answer["stderr"], row
for index, statement in enumerate(["include froglet.python;", "import froglet.python.{PyObject};"]):
    direct = signatures("direct-" + str(index), 'import python "math";\n' + statement)
    assert "froglet/python.flet" in check(direct, "failed")["stderr"]
print("ok   named standard signatures only in single-file compile-only examples")

trace = create("trace", """include std.trace as trace;
fun label(): String { print("label"); return "phase"; }
trace.mark(label(), "enter");
trace.frame();
trace.frame("tick");
trace.plot("size", 1.0);
trace.measure("outer", fun() {
    trace.measure("inner", fun() { print("inner"); return; });
    print("outer");
});
print(trace.report("example"));
""", "label\ninner\nouter\nfalse\n")
assert check(trace, "passed")["stdout"] == "label\ninner\nouter\nfalse\n"
assert not list(trace.glob("*.json"))
trace_failure = create("trace-failure", """include std.trace as trace;
try {
    trace.measure("body", fun() { throw "failure"; });
} catch (e: Error) { print(e.message); }
""", "failure\n")
check(trace_failure, "passed")
trace_loop = create("trace-loop", """include std.trace as trace;
trace.measure("loop", fun() { while (true) { trace.mark("again"); } });
""")
(trace_loop / "example.json").write_text('{"budget":1000}')
check(trace_loop, "failed", "FLET5001")
print("ok   unrecorded trace calls, nested bodies, failures and instruction limits")

dom = create("no-page", """include std.dom;
fun lookup() { print(document.getElementById("missing") == null); }
print("before");
try { lookup(); } catch (e: Error) { print(e.code); }
print("after");
""", "before\nFLET3301\nafter\n")
check(dom, "passed")
dom = create("page-error", """include std.dom;
print("start");
print(document.getElementById("header") == null);
""", "start\nFLET3301: std.dom needs a page: build the logic with frog build --lib (a page host) or frog build --target web.\n")
(dom / "example.json").write_text('{"expectExit":2,"expectCodes":["FLET3301"]}')
assert check(dom, "passed")["stdout"] == "start\n"
(dom / "expected.txt").write_text("start\nFLET3301: bad message\n")
check(dom, "failed")
for name, call in [("system", "pid()"), ("project", "context()"), ("unbound", "poll()")]:
    attached = create("no-" + name, f"""include std.{name} as api;
print(api.available());
try {{ api.{call}; }} catch (e: Error) {{ print(e.code, e.message); }}
""", f"false\nFLET3006 std.{name}: this library is attached to no page host.\n")
    check(attached, "passed")
check(blocked, "failed", "FLETVM02")
print("ok   absent page hosts fail at the call site and do not provide system access")

# Discovery must not read the unrelated examples, documents or command inputs.
group = work / "all-pages"
group.mkdir()
for label in ("b", "a", "c"):
    pair = create("all-pages/" + label, 'print("ok");\n')
    (pair / "example.json").write_text(json.dumps({"id": label}))
    (pair / "main.fletx").write_text('print("page");\n')
rows = pages([group])
assert [r["id"] for r in rows] == ["a", "b", "c"], rows
assert all(r["result"]["stdout"] == "" for r in rows)
assert [r["id"] for r in pages([group / "b/main.fletx"])] == ["b"]
folder_check = subprocess.run([frog, "examples", "check", group, "--json"],
                              capture_output=True, text=True, timeout=30, env=env)
assert folder_check.returncode == 0 and [r["id"] for r in json.loads(folder_check.stdout)["examples"]] == ["a", "b", "c"]
unrelated = create("all-pages/console", plain)
(unrelated / "example.json").write_text("deliberately invalid")
(command_page / "forbidden input").write_text("not a page")
(group / "coderun-examples.json").write_text("deliberately invalid")
if os.name == "posix":
    os.mkfifo(group / "doc.md")
    (group / "alias").symlink_to(group / "a", target_is_directory=True)
    (group / "cycle").symlink_to(group, target_is_directory=True)
assert [r["id"] for r in pages([group, command_page, group / "coderun-examples.json"])] == ["a", "b", "c"]
(group / "b/example.json").write_text("invalid")
assert [r["status"] for r in pages([group], 1)] == ["compiled", "invalid", "compiled"]
print("ok   page discovery, stable order, explicit page, invalid metadata and unrelated files")

local = create("local-inputs", """import calc.twice;
include "data/items.csv" using interop.csv as items;
include "settings.toml" using interop.toml as settings;
print(items.all()[0].label, twice(settings.value));
""", "Leap 42\n")
(local / "calc.dew").write_text("export fun twice(x: Int): Int { return x + x }\n")
(local / "data").mkdir()
(local / "data/items.csv").write_text("id,label\n1,Leap\n")
(local / "settings.toml").write_text("value = 21\n")
assert check(local, "passed")["stdout"] == "Leap 42\n"
(local / "settings.toml").write_text("value = broken\n")
check(local, "failed", "FLW1002")
for suffix in ("dew", "csv", "toml"):
    root = create(f"bad-{suffix}", plain)
    (root / f"part.web.{suffix}").write_text("")
    check(root, "invalid", "is not a file name")
    if os.name == "posix":
        root = create(f"linked-{suffix}", plain)
        (root / f"input.{suffix}").symlink_to(local / "calc.dew")
        check(root, "invalid", "Cannot check module file")
for name in ("Cargo.toml", "PYPROJECT.toml"):
    root = create("manifest-" + name, f'include "{name}" using interop.toml as data;\nprint(data.value);\n')
    (root / name).write_text('value = "ok"\n')
    check(root, "failed", "FLET1302")
print("ok   local DEW, CSV and TOML inputs, bad names, links and foreign manifests")
