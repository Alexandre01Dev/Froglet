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
    assert result.returncode == int(status != "passed"), (path, result)
    expected_error = "" if status == "passed" else (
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
