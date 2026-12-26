"""Run std.json in the examples VM, including the complete reader, member and codec answers from Json.sh."""
import json
from pathlib import Path
import subprocess
import sys

frog, work = sys.argv[1], Path(sys.argv[2])
work.mkdir(parents=True, exist_ok=True)
suite = Path(__file__).with_name("Json.sh").read_text()


def fixture(name, suffix, marker):
    head = f'cat > "$work/{name}.{suffix}" <<\'{marker}\'\n'
    assert suite.count(head) == 1
    body, end, _ = suite.split(head)[1].partition(f"\n{marker}\n")
    assert end and body
    return body + "\n"


cases = []
errors = {}


def case(name, source, expected, code=None, message=None, **options):
    if code:
        options.update(expectExit=2, expectCodes=[code])
        errors[name] = f"error {code}: {message}\n"
    cases.append(dict(id=name, files={"main.flet": source}, expected=expected, **options))


for name in ("reads", "members", "types"):
    case(name, fixture(name, "flet", "END") + "main();\n", fixture(name, "expected", "SAID"))

header = "include std.json as json;\n"
case("handles", header + r'''
fun keep(): Json { return json.parse("[{\"a\":1}]").items()[0]; }
Any value = keep();
Any same = value;
Map<Any, String> labels = {};
labels[value] = "held";
print(value, typeOf(value), same == value, labels[same], labels.containsKey(keep()));
var keys = value.keys();
keys.clear();
print(value.keys(), value.get("a").int, value.get("a") == value.get("a"));
''', """<Json #2> Json true held false
[a] 1 false
""")
case("depth", header + '''
print(json.tryParse("[".repeat(256) + "]".repeat(256)) != null);
print(json.tryParse("[".repeat(257) + "]".repeat(257)) == null);
''', "true\ntrue\n")
case("arguments", header + '''
Any j = json.parse("[1]");
Any key = Set<String>();
try { json.tryParse(j); } catch (e) { print(e.code, e.message); }
try { j.at(key); } catch (e) { print(e.code, e.message); }
try { j.get("x", 1); } catch (e) { print(e.code, e.message); }
''', """FLET3001 Native function 'std.json.tryParse' failed: Expected String, found NativeObject.
FLET3001 Native member 'std.json.Json.at' failed: Expected Integer, found Set.
FLET9015 Native member 'std.json.Json.get' received an invalid argument count.
""")
case("error", header + 'print("before"); json.parse("[1,]");', "before\n", "FLET3303",
     "Not JSON: The JSON array contains a trailing comma at the end which is not supported in this mode. "
     "Change the reader options. LineNumber: 0 | BytePositionInLine: 3.")
case("budget", header + 'while (true) { json.parse("1"); }', "", "FLET5001",
     "Instruction budget of 100 was exceeded.", budget=100)
case("isolated", header + 'include std.env as env;\nprint(json.quote(env.get("HOME") ?? ""));', "",
     "FLETVM02", "Native function 'std.env.get' is not available in this virtual machine.")
case("fresh", header + 'print(json.parse("null"));', "<Json #1>\n")
case("virtual-cli", header + 'include std.cli as cli;\ncli.eprint(json.quote("err")); print(json.parse("3").int, cli.args().length);', "3 0\n")
errors["virtual-cli"] = '"err"\n'
case("wrong-output", header + 'print(json.parse("1").text);', "2\n")
case("wrong-code", header + 'json.parse("!");', "", expectCodes=["FLET2010"], expectExit=2)

manifest = work / "coderun-examples.json"
manifest.write_text(json.dumps({"format": "coderun-examples/1", "examples": cases}, ensure_ascii=False))
run = subprocess.run([frog, "examples", "check", str(manifest), "--json"], capture_output=True, text=True, timeout=60)
assert run.returncode == 1, (run.returncode, run.stdout, run.stderr)
report = json.loads(run.stdout)
rows = report["examples"]
assert [row["id"] for row in rows] == [example["id"] for example in cases]
for row, example in zip(rows[:-2], cases[:-2]):
    assert row["status"] == "passed", row
    assert row["result"] == dict(ok="expectExit" not in example, exitCode=example.get("expectExit", 0),
                                 stdout=example["expected"], stderr=errors.get(example["id"], ""),
                                 stdoutTruncated=False), row
assert rows[-2]["status"] == "failed" and rows[-2]["result"]["stdout"] == "1\n", rows[-2]
assert rows[-1]["status"] == "failed" and "reported FLET3303" in rows[-1]["detail"], rows[-1]
assert report["failed"] == 2 and report["passed"] == len(cases) - 2 and report["skipped"] == 0
print("ok   std.json in examples: reader, Any, identity, codecs, errors, budget and isolation")
