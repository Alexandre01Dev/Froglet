"""Check exercise metadata and per-platform files in folders and manifests."""
import json
from pathlib import Path
import subprocess
import sys

frog, work = sys.argv[1], Path(sys.argv[2])
folder = work / "starter"
folder.mkdir(parents=True)
exercise = {"prints": "finished", "add": 'checkAnswer();\nprint("finished");'}
(folder / "example.json").write_text(json.dumps({"id": "starter", "exercise": exercise}))
(folder / "main.flet").write_text("import label.{name};\nprint(name());\n")
(folder / "label.native.flet").write_text('export fun name(): String { return "start"; }\n')
(folder / "label.web.flet").write_text('export fun name(): String { return "web"; }\n')
(folder / "expected.txt").write_text("start\n")

files = {"main.flet": 'print("finished");'}
platforms = "windows macos linux android ios web desktop mobile apple unix native".split()
variants = {"a" * 64 + "." + platform + ".flet": "" for platform in platforms}
entries = [
    json.dumps({"id": "variants", "files": {**files, **variants}, "expected": "finished"}),
    # The answer to the exercise must never replace the starter's expected output.
    json.dumps({"id": "mismatch", "files": files, "exercise": exercise, "expected": "start"}),
    json.dumps({"id": "diagnostic", "files": {"main.flet": "print(noSuchName);"},
                "exercise": exercise, "expectExit": 1, "expectCodes": ["FLET1202"]}),
]
refusals = []


def refuse(fields, reason):
    entries.append('{"files":' + json.dumps(files) + ',' + fields + '}')
    refusals.append(reason)


for wrong in (None, False, [], "code", {}, {"add": "x"}, {"prints": "x"},
              {**exercise, "add": 1}, {**exercise, "add": "  "}, {**exercise, "prints": None},
              {**exercise, "prints": ["x"]}, {**exercise, "extra": True}):
    refuse('"exercise":' + json.dumps(wrong), "exercise")
refuse('"exercise":{"add":"x","add":"y","prints":"z"}', 'Duplicate field "exercise.add"')
refuse('"exercise":{"add":"x","prints":"y","prints":"z"}', 'Duplicate field "exercise.prints"')
refuse('"exercise":' + json.dumps(exercise) + ',"exercise":' + json.dumps(exercise), 'Duplicate field "exercise"')
refuse('"exercise":' + json.dumps(exercise) + ',"answer":"x"', 'Unknown field "answer"')
refuse('"exercise":' + json.dumps(exercise) + ',"budget":100000001', "at most 100000000")

for name in ("x.jvm.flet", "x.mac.flet", "x.UNKNOWN.flet", "x..flet", "x.web.ios.flet",
             "x.web.fletx", "x.web.flet/", ".web.flet", "x.web.FLET", "bad-name.web.flet",
             "1x.web.flet", "x/y.web.flet", "../x.web.flet", "x\\y.web.flet", "A.web.flet",
             "con.flet", "prn.web.flet", "aux.mobile.flet", "nul.ios.flet", "lpt0.apple.flet",
             "com9.windows.flet", "a" * 65 + ".unix.flet"):
    entries.append(json.dumps({"files": {**files, name: ""}}))
    refusals.append("is not a file name")
entries.extend([
    '{"files":{"main.web.flet":""}}',
    '{"files":{"main.flet":"","x.web.flet":false}}',
    '{"files":{"main.flet":"","x.web.flet":"","x.web.flet":""}}',
    json.dumps({"files": {**files, **{f"x{i}.web.flet": "" for i in range(16)}}}),
    json.dumps({"files": {**files, "x.unix.flet": " " * 65537}}),
])
refusals.extend(["no 'main.flet'", "has no text", "two files named", "at most 16", "longer than 65536"])
manifest = work / "coderun-examples.json"
manifest.write_text('{"format":"coderun-examples/1","examples":[' + ",".join(entries) + "]}")
run = subprocess.run([frog, "examples", "check", folder, manifest, "--json"], capture_output=True, text=True)
assert run.returncode == 1, (run.returncode, run.stderr)
report = json.loads(run.stdout)
rows = report["examples"]
assert len(rows) == 4 + len(refusals), report
assert [(r["id"], r["status"]) for r in rows[:4]] == [
    ("starter", "passed"), ("variants", "passed"), ("mismatch", "failed"), ("diagnostic", "passed")
], rows[:4]
assert rows[0]["result"]["stdout"] == "start\n"
assert "expected: start" in rows[2]["detail"] and rows[2]["result"]["stdout"] == "finished\n"
assert rows[3]["result"]["exitCode"] == 1
for row, reason in zip(rows[4:], refusals):
    assert row["status"] == "invalid" and reason in row["detail"] and "result" not in row, (row, reason)
assert report["passed"] == 3 and report["failed"] == 1 + len(refusals) and report["skipped"] == 0
print(f"ok   exercises and platform variants: 3 passed, 1 output mismatch, {len(refusals)} invalid")
