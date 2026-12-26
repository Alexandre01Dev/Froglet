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

# A report captured in a project can omit the CLI's final environment hint.
# The guided format instead gives the most specific available next command.
project = expected.removesuffix("help: Froglet's rules in one page: frog brief\n")
guided = two.split("\n\nerror: Compilation failed:")[0] + (
    "\nerror: Compilation failed: 2 errors\n"
    "  → frog explain FLET1202 shows why, with an example and its fix.\n")
arithmetic = """error FLET1224: Operator '<' requires numeric operands, but found 'String' and 'Int'.
  --> main.flet:1:7
  |
1 | print("a" < 1);
  |       ^^^^^^^
error: Compilation failed: 1 error
  → frog check lists every problem of the project without running it.
"""
formats = [
    {**starter, "id": "project", "expected": project},
    {**both, "id": "guided", "expected": guided},
    {"files": {"main.flet": 'print("a" < 1);\n'}, "id": "fallback", "expected": arithmetic, "expectExit": 1},
    {**both, "id": "compiled-guided", "expected": guided, "run": False},
]
for name, old, new in [
    ("wrong-summary", "2 errors", "1 error"), ("plural", "2 errors", "2 error"),
    ("wrong-command", "explain FLET1202", "explain FLET1206"),
    ("wrong-source", "1 | print", "1 |  print"), ("wrong-line", ":1:7", ":2:7"),
    ("wrong-span", "^^^^^^^", "^^^^^^"), ("wrong-spacing", "\nerror:", "\n\nerror:"),
    ("wrong-end", "fix.\n", "fix."), ("missing-advice", guided.splitlines()[-1] + "\n", ""),
]:
    assert guided.count(old) == 1
    formats.append({**both, "id": name, "expected": guided.replace(old, new)})
formats.extend([
    {**both, "id": "incorrect-codes", "expected": guided, "expectCodes": ["FLET1202"]},
    {**both, "id": "incorrect-exit", "expected": guided, "expectExit": 2},
    {**starter, "id": "missing-repair", "expected": project.split("fix: `")[0]},
    {**starter, "id": "partial-hint", "expected": project + "help:\n"},
    {**formats[2], "id": "unknown-advice", "expected": arithmetic.replace("frog check", "frog fix")},
])
manifest.write_text(json.dumps({"format": "coderun-examples/1", "examples": formats}))
result = subprocess.run([frog, "examples", "check", manifest, "--json"], capture_output=True, text=True, timeout=30)
assert result.returncode == 1, result
rows = json.loads(result.stdout)["examples"]
assert [row["id"] for row in rows] == [entry["id"] for entry in formats]
for i, row in enumerate(rows):
    assert row["status"] == ("passed" if i < 3 else "compiled" if i == 3 else "failed"), row
    if i < 4:
        assert row["result"]["compilerTranscript"] == ("project" if i == 0 else "guided"), row
    assert row["result"]["stdout"] == ""
assert rows[0]["result"]["stderr"] == expected
assert rows[1]["result"]["stderr"] == rows[3]["result"]["stderr"] == two
print(f"ok   project and guided reports, unchanged stderr and {len(formats)-4} rejected mismatches")

# Crossing line 10 changes the source margin but only CLI and guided
# locations move with it. An arrow in the source line is ordinary text.
wide_source = "\n" * 8 + "print(missing);\nprint(missing); //   --> literal\n"
wide = first.replace(":1:7", ":9:7").replace("1 |", "9 |") + """error FLET1202: Undefined name 'missing'.
   --> main.flet:10:7
   |
10 | print(missing); //   --> literal
   |       ^^^^^^^

error: Compilation failed: 2 error(s)
help: Froglet's rules in one page: frog brief
"""
site = wide.replace("\n   --> main", "\n  --> main")
site_project = site.split("help: Froglet")[0]
wide_guided = wide.split("\n\nerror: Compilation")[0] + "\nerror: Compilation" + guided.split("\nerror: Compilation")[1]
layouts = {
    "aligned": wide, "fixed": site, "fixed-project": site_project, "guided": wide_guided,
    "changed-source": site.replace("//   -->", "//  -->"),
    "changed-margin": site.replace("\n   |", "\n  |"),
    "changed-column": site.replace(":10:7", ":10:8"),
    "shifted-guide": wide_guided.replace("\n   -->", "\n  -->"),
    "changed-end": site_project.rstrip("\n"),
    "shifted-first": site.replace("\n  --> main.flet:9", "\n   --> main.flet:9"),
}
records = [{**meta, "id": name, "files": {"main.flet": wide_source}, "expected": text}
           for name, text in layouts.items()]
records.append({**starter, "id": "missing-repair", "expected": project.split("fix: `")[0]})
manifest.write_text(json.dumps({"format": "coderun-examples/1", "examples": records}))
for options, accepted in [([], {"aligned", "guided"}), (["--transcripts", "cli"], {"aligned", "guided"}),
                          (["--transcripts=site"], {"fixed", "fixed-project", "guided"})]:
    result = subprocess.run([frog, "examples", "check", manifest, "--json", *options],
                            capture_output=True, text=True, timeout=30)
    assert result.returncode == 1, result
    rows = json.loads(result.stdout)["examples"]
    assert len(rows) == len(records) and {r["id"] for r in rows if r["status"] == "passed"} == accepted, rows
    for row in rows:
        assert row["result"]["stderr"] == (expected if row["id"] == "missing-repair" else wide), row
        if row["id"] == "fixed" and "fixed" in accepted:
            assert row["result"]["compilerTranscript"] == "site"
bad = subprocess.run([frog, "examples", "check", manifest, "--transcripts", "both"],
                     capture_output=True, text=True, timeout=30)
assert bad.returncode == 64 and "--transcripts takes cli or site" in bad.stderr, bad
print("ok   strict CLI and site locations, unchanged source, guided reports and console repairs")

# A runtime transcript includes the program output in front of the error.
# Keep the two streams separate in the report, including on mismatch.
runtime = work / "runtime"
runtime.mkdir()
manifest = runtime / "coderun-examples.json"
code = 'print("before")\nFloat zero = 0.0\nprint(1.0 / zero)\n'
short = "before\nFLET2002: Division by zero.\n"
long = """before
error FLET2002: Division by zero.
  --> main.flet:3:7
  |
3 | print(1.0 / zero)
  |       ^^^^^^^^^^
error: Runtime error
"""
common = {"files": {"main.flet": code}, "expectExit": 2, "expectCodes": ["FLET2002"]}
good = {"short": short, "located": long, "plain": "before\n"}
bad = {"code": short.replace("FLET2002", "FLET2003"), "message": short.replace("zero", "one"),
       "prefix": short.replace("before", "after"), "space": short.replace("zero.", "zero. "),
       "truncated": short[:-1], "repeated": short + short, "line": long.replace(":3:", ":2:"),
       "column": long.replace(":7", ":8"), "source": long.replace("1.0", "1.1"),
       "span": long.replace("^^^^", "^^"), "summary": long.replace("Runtime", "Other")}
cases = [dict(common, id=name, expected=text) for name, text in {**good, **bad}.items()]
cases += [dict(common, id="duplicate", expected=short, expectCodes=["FLET2002"] * 2),
          dict(common, id="wrong-exit", expected=long, expectExit=1),
          dict(common, id="stderr", expected=short, files={"main.flet":
               'include std.cli as cli;\ncli.eprint("extra");\n' + code})]
manifest.write_text(json.dumps({"format": "coderun-examples/1", "examples": cases}))
result = subprocess.run([frog, "examples", "check", manifest, "--json"], capture_output=True, text=True)
assert result.returncode == 1, result
assert result.stderr == (f"error: {len(cases)-len(good)} example checks failed of {len(cases)}\n"
                         "  → Fix the example, or what it must give (expected.txt, expectExit, expectCodes).\n"), result.stderr
rows = json.loads(result.stdout)["examples"]
assert len(rows) == len(cases)
for row in rows:
    assert row["status"] == ("passed" if row["id"] in good else "failed"), row
    assert row["result"]["stdout"] == "before\n", row
    assert row["result"]["exitCode"] == 2, row
    if row["id"] == "located":
        assert row["result"]["stderr"] == long[len("before\n"):]
    if row["id"] == "short":
        assert row["result"]["stderr"] == "error FLET2002: Division by zero.\n"
print(f"ok   exact runtime reports, {len(good)} formats and {len(cases)-len(good)} mismatches")
