"""Compiler reports in expected.txt and manifests, with stdout and stderr kept separate."""
import json
from pathlib import Path
import subprocess
import sys

frog, work = sys.argv[1], Path(sys.argv[2])
folder = work / "counter"
folder.mkdir(parents=True)
source = """class Counter {
    var count: Int = 0
    fun click() {
        count += 1
    }
}
"""
expected = """error FLET1202: Undefined name 'count'.
  --> main.flet:4:9
  |
4 |         count += 1
  |         ^^^^^
  = help: 'count' is a field of Counter: a method reaches it as this.count.
  = write: this.count += 1

error: Compilation failed: 1 error(s)
fix: `frog fix main.flet` applies the certain `write:` lines above to main.flet (or `frog check`, which applies them, then checks); frog run never changes a file.
help: Froglet's rules in one page: frog brief
"""
meta = {"expectExit": 1, "expectCodes": ["FLET1202"]}
(folder / "main.flet").write_text(source)
(folder / "example.json").write_text(json.dumps(meta))
(folder / "expected.txt").write_bytes(expected.replace("\n", "\r\n").encode())

two = """error FLET1202: Undefined name 'missing'.
  --> main.flet:1:7
  |
1 | print(missing);
  |       ^^^^^^^

error FLET1206: Cannot assign to constant 'x'.
  --> main.flet:3:1
  |
3 | x = 2;
  | ^

error: Compilation failed: 2 error(s)
help: Froglet's rules in one page: frog brief
"""
first, second = two.split("error FLET1206:")
repeated = first + first.replace(":1:7", ":2:7").replace("1 |", "2 |") + second.split("\n\n")[1]
missing = """error FLET1302: Unable to read imported module 'absent.flet'.
  --> main.flet:1:1
  |
1 | import absent.{show};
  | ^^^^^^^^^^^^^^^^^^^^

error: Compilation failed: 1 error(s)
help: Froglet's rules in one page: frog brief
"""
both = {"files": {"main.flet": "print(missing);\nconst x = 1;\nx = 2;\n"}, "expected": two, "expectExit": 1}
starter = {**meta, "files": {"main.flet": source}, "expected": expected}
cases = [
    {**starter, "id": "compile-only", "run": False},
    {**starter, "id": "empty-stdout", "expected": ""},
    {**both, "id": "two", "expectCodes": ["FLET1202", "FLET1206"]},
    {"id": "two-places", "files": {"main.flet": "print(missing);\n" * 2},
     "expected": repeated, "expectCodes": ["FLET1202"]},
    {"id": "runtime", "files": {"main.flet": 'print("before"); List<Int> xs = []; print(xs[3]);'},
     "expected": "before\n", "expectExit": 2},
    {"id": "import", "files": {"main.flet": "import absent.{show};\n"}, "expectExit": 1, "expected": missing},
    {**starter, "id": "wrong-code", "expectCodes": ["FLET1206"]},
    {**starter, "id": "wrong-exit", "expectExit": 2},
    {**both, "id": "extra-code", "expectCodes": ["FLET1202"]},
    {**starter, "id": "duplicate-code", "expectCodes": ["FLET1202", "FLET1202"]},
    {**starter, "id": "compiled-instead", "files": {"main.flet": "print(1);"}, "run": False},
    {**starter, "id": "wrong-stdout", "expected": "before\n"},
]
mutations = [
    ("header", "FLET1202:", "FLET1206:"),
    ("message", "Undefined", "Unknown"),
    ("line", ":4:9", ":3:9"),
    ("column", ":4:9", ":4:8"),
    ("path", "main.flet:4", "other.flet:4"),
    ("source", "4 |         count", "4 |        count"),
    ("span", "^^^^^", "^^^^"),
    ("help", "a field", "a property"),
    ("write", "= write: this.", "= write: "),
    ("count", "1 error(s)", "2 error(s)"),
    ("fix", "frog fix main.flet", "frog fix other.flet"),
    ("brief", "frog brief\n", "frog brief"),
    ("duplicate", "error: Compilation failed:", "error FLET1202: Undefined name 'count'.\nerror: Compilation failed:"),
    ("trailing-space", "name 'count'.\n", "name 'count'. \n"),
]
for name, old, new in mutations:
    assert expected.count(old) == 1
    cases.append({**starter, "id": name, "expected": expected.replace(old, new)})

manifest = work / "coderun-examples.json"
manifest.write_text(json.dumps({"format": "coderun-examples/1", "examples": cases}))
single = subprocess.run([frog, "examples", "check", folder, "--json"], capture_output=True, text=True)
assert single.returncode == 0 and not single.stderr, (single.stdout, single.stderr)
assert json.loads(single.stdout)["examples"][0]["result"]["stderr"] == expected
result = subprocess.run([frog, "examples", "check", folder, manifest, "--json"], capture_output=True, text=True)
assert result.returncode == 1 and "error FLET" not in result.stderr, result.stderr
report = json.loads(result.stdout)
rows = report["examples"]
passing = {"counter", "compile-only", "empty-stdout", "two", "two-places", "runtime", "import"}
assert len(rows) == len(cases) + 1 and report["passed"] == len(passing) and report["failed"] == len(rows) - len(passing), [
    (r["id"], r["status"]) for r in rows
]
by_id = {r["id"]: r for r in rows}
assert set(by_id) == {"counter", *(case["id"] for case in cases)}
for key, row in by_id.items():
    status = "compiled" if key == "compile-only" else "passed" if key in passing else "failed"
    assert row["status"] == status, row
assert by_id["counter"]["result"]["stdout"] == "" and by_id["counter"]["result"]["stderr"] == expected
assert by_id["compile-only"]["result"]["stderr"] == expected
assert by_id["two"]["result"]["stderr"] == two and by_id["import"]["result"]["stderr"] == missing
assert by_id["two-places"]["result"]["stderr"] == repeated
assert by_id["runtime"]["result"]["stdout"] == "before\n"
assert "FLET1206" in by_id["wrong-code"]["detail"] and "exits with 1" in by_id["wrong-exit"]["detail"]
assert "FLET1206" in by_id["extra-code"]["detail"] and "reported none" in by_id["compiled-instead"]["detail"]
for name, _, _ in mutations:
    row = by_id[name]
    assert row["result"]["stderr"] == expected and "from line" in row["detail"], row
assert (folder / "main.flet").read_text() == source
print(f"ok   exact compiler reports, stdout on failure and {report['failed']} rejected mismatches")
