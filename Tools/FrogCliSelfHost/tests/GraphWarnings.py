"""Check graph policies and warning replay on both standalone CLI paths."""
from pathlib import Path
import os
import re
import subprocess
import sys
import tempfile


ROOT = Path(__file__).resolve().parents[3]
WARNING = b"note: some objects of this program may point at each other in a loop"
MAKER = """class Item { var number: Int = 0; var next: Item? = null; }
fun make(x: Int): Item {
    var a = Item(); a.next = a; a.number = x; return a;
}
fun read(x: Int): Int { return make(x).number; }
"""
KEEP = MAKER + "var kept = make(7); print(kept.number, read(4));\n"
DROP = MAKER + "print(read(7), read(4));\n"
CAPTURE = """class Box { var next: Box? = null; var number: Int = 7; }
fun getter(): fun(): Int {
    var box = Box(); box.next = box;
    return fun(): Int => (box.next as Box).number;
}
var read = getter(); print(read(), 4);
"""


def test(frog, folder):
    env = dict(os.environ, HOME=str(folder), USERPROFILE=str(folder), FROG_REPO_ROOT=str(ROOT),
               FROG_CHECK_KINDS="0", FROG_CHECK_NATIVE_MODULE="0", FROG_FLETOBJ="0", NO_COLOR="1")
    for key in list(env):
        if key.startswith("FROGLET_") or key in ("FROG_NO_CACHE", "FROG_RUNTIME_GC_THRESHOLD"):
            del env[key]
    source = folder / "test.flet"
    exe = folder / ("test.exe" if os.name == "nt" else "test")

    def invoke(cmd, *extra, warn=False, reject=False, reused=False):
        flags = ["--native", "-o", exe] if cmd == "build" else []
        if exe.exists():
            exe.unlink()
        p = subprocess.run([frog, cmd, "--clang", "--chunks", "1", *flags, *extra, source],
                           capture_output=True, env=env, cwd=folder, timeout=90)
        if reject:
            match = b"--gc" if reject is True else reject
            assert p.returncode > 0 and match in p.stderr and not exe.exists() and b"7 4" not in p.stdout, p
            if extra == ("--gc", "static"):
                assert re.search(rb"at instruction \d+ \([^)]+\)", p.stderr), p.stderr
                assert re.search(rb"(?m)^  at .+test\.flet:[1-9]\d*:[1-9]\d*\r?$", p.stderr), p.stderr
            return
        assert p.returncode == 0 and p.stderr.count(WARNING) == int(bool(warn)), p
        if warn:
            detail = b"in a loop (" if warn is True else warn
            assert detail in p.stderr and p.stderr.count(b"\n") == 1, p
        if cmd == "build":
            if reused:
                assert b"(reused)" in p.stdout, p
            out = subprocess.run([exe], capture_output=True, env=env, cwd=folder, timeout=10)
            assert out.returncode == 0 and not out.stderr, out
            p = out
        assert p.stdout == b"7 4\n", p

    for cmd in ("build", "run"):
        source.write_text(KEEP)
        invoke(cmd, "--quiet")
        # A quiet build must save the warning too. Check the cached
        # artifact itself to distinguish a hit from a second compilation.
        mode = "native" if cmd == "build" else "run"
        key, = folder.glob(f".frog/cache/**/builds/v2-test-{mode}-*/key")
        assert b"Item in make" in key.read_bytes().split(b"\n")[0]
        stamp = key.stat().st_mtime_ns
        invoke(cmd, warn=True, reused=True)
        invoke(cmd, "--gc-warning", "off", reused=True)
        invoke(cmd, "--gc-warning=on", warn=True, reused=True)
        invoke(cmd, "--quiet")
        assert key.stat().st_mtime_ns == stamp
        invoke(cmd, "--gc", "reference")
        invoke(cmd, "--gc", "auto", warn=True)
        invoke(cmd, "--gc", "static", reject=True)
        invoke(cmd, "--gc", "off", reject=True)
        invoke(cmd, "--gc", "auto", "--gc", "reference", reject=True)
        invoke(cmd, "--gc-warning", "none", reject=True)
        invoke(cmd, "--gc-warning", "off", "--gc-warning", "on", reject=True)
        invoke(cmd, "--gc-preallocate", "off", reject=True)
        invoke(cmd, "--gc-preallocate=auto", "--gc-preallocate=on", reject=True)
        pad = folder / "project.pad"
        def settings(*lines):
            pad.write_text("project test {\n    include std\n    " + "\n    ".join(lines) + "\n}\n")
        settings("gc-warning = off", "gc-preallocate = on")
        invoke(cmd)
        invoke(cmd, "--gc-warning", "on", warn=True, reused=True)
        invoke(cmd, "--gc", "static", reject=True)
        settings("gc-warning = on", "gc-preallocate = auto")
        invoke(cmd, warn=True)
        invoke(cmd, "--gc-warning", "off", reused=True)
        for name, good, bad, code in (("gc-warning", "on", "never", b"FLET1534"),
                                      ("gc-preallocate", "auto", "off", b"FLET1535")):
            settings(f"{name} = {bad}")
            invoke(cmd, "--" + name, good, reject=code)
            settings(f"{name} = {good}", f"{name} = {good}")
            invoke(cmd, reject=code)
        pad.unlink()
        source.write_text(DROP)
        invoke(cmd)
        invoke(cmd, "--gc", "static")
        source.write_text("List<Int> numbers = [7, 4]; print(numbers[0], numbers[1]);\n")
        invoke(cmd)
        # A native producer has no corresponding list construction in
        # bytecode. The first unverified operation must survive a cache hit.
        source.write_text("fun count(): Int { Set<Int> v = Set<Int>();\n"
                          "    for (i in range(0, 7)) { v.add(i); }\n"
                          "    return v.length; }\nprint(count(), 4);\n")
        note = b"in a loop. It is not a mistake"
        invoke(cmd, "--quiet")
        invoke(cmd, warn=note, reused=True)
        invoke(cmd, "--gc-warning=off", reused=True)
        invoke(cmd, "--gc", "static", reject=True)
        settings("gc-warning = off")
        invoke(cmd)
        invoke(cmd, "--gc-warning=on", warn=note, reused=True)
        pad.unlink()
        source.write_text("print(7, 4);\n")
        invoke(cmd)
        invoke(cmd, reused=True)
        source.write_text(CAPTURE)
        invoke(cmd, warn=True)
        invoke(cmd, warn=True, reused=True)
        invoke(cmd, "--gc", "static", reject=True)
        invoke(cmd, "--gc", "reference")
        print(f"ok   {cmd}: graph policies, warning replay, quiet, edits, capture and list")
    invoke("run", "--gc", "auto", "--target", "jvm", reject=True)
    invoke("run", "--gc", "auto", "--compare", reject=True)
    for code, name in (("1533", "parallel"), ("1534", "gc-warning"), ("1535", "gc-preallocate")):
        p = subprocess.run([frog, "explain", code], capture_output=True, env=env, cwd=folder, timeout=30)
        assert not p.returncode and name.encode() + b" = " in p.stdout and b"project.pad" in p.stdout, p
    for flags in (["--bytecode"], ["--native", "--lib"], ["--target", "web"]):
        for option in ("--gc-warning=off", "--gc-preallocate=on"):
            p = subprocess.run([frog, "build", *flags, option, source], capture_output=True,
                               env=env, cwd=folder, timeout=30)
            assert p.returncode > 0 and b"--gc" in p.stderr, p
    source.write_text("target jvm\nprint(7, 4);\n")
    for cmd in ("build", "run"):
        for option in ("--gc-warning=off", "--gc-preallocate=on"):
            p = subprocess.run([frog, cmd, option, source], capture_output=True, env=env, cwd=folder, timeout=30)
            assert p.returncode > 0 and b"--gc" in p.stderr, p
    print("ok   project settings, CLI overrides, malformed settings and JVM header")


# What nothing that runs can close in a loop: nothing is said.
QUIET = {
    "a JSON read and asked": """include std.json as json;
var page = json.parse("{\\"name\\": \\"Ada\\", \\"likes\\": [1, 2]}");
print((page.get("name") as Json).text);
""",
    "words counted in a map": """Map<String, Int> counts = {};
for (word in ["a", "b", "a"]) { counts[word] = (counts.get(word) ?? 0) + 1; }
print(counts["a"]);
""",
    "numbers sorted, changed and added": """var numbers = [3, 1, 2];
numbers.sort(); numbers[0] = 7; numbers.add(4);
print(numbers.length, numbers.contains(7));
""",
    "the lengths of texts": """print(["a", "bb"].map((word) -> word.length).length);
""",
    "a class of numbers, changed": """class Point { var x: Int = 0; }
var p = Point(); p.x = 3; print(p.x);
""",
    "an error that is caught": """fun half(x: Int): Int {
    if (x % 2 != 0) { throw Error("odd"); }
    return x / 2;
}
try { print(half(4)); print(half(3)); } catch (e: Error) { print(e.message); }
""",
}
# What could, by its types or for all that is known: it is said, once.
SAID = {
    "a list that holds itself": """List<Any> things = [1];
things.add(things); print(things.length);
""",
    "a collection of anything, made by map, then written into": """var things = [1, 2].map(fun(x: Int): Any { return x; });
things.add(things); print(things.length);
""",
    "an object that names itself": MAKER + "print(read(1));\nvar kept = make(7); print(kept.number);\n",
}


def notes(frog, folder):
    env = dict(os.environ, HOME=str(folder), USERPROFILE=str(folder), FROG_REPO_ROOT=str(ROOT), NO_COLOR="1")
    source = folder / "note.flet"
    for said, programs in ((False, QUIET), (True, SAID)):
        for name, text in programs.items():
            source.write_text(text)
            p = subprocess.run([frog, "run", source], capture_output=True, env=env, cwd=folder, timeout=90)
            assert p.returncode == 0 and p.stdout and p.stderr.count(WARNING) == int(said), (name, p)
            assert b"instruction" not in p.stderr and p.stderr.count(b"\n") == int(said), (name, p)
    print(f"ok   {len(QUIET)} programs that close no loop say nothing, {len(SAID)} that could say it once, in plain words")


if __name__ == "__main__":
    with tempfile.TemporaryDirectory(dir=sys.argv[2], prefix="graph-warnings.") as scratch:
        test(Path(sys.argv[1]).resolve(), Path(scratch).resolve())
        notes(Path(sys.argv[1]).resolve(), Path(scratch).resolve())
