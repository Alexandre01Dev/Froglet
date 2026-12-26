#!/usr/bin/env bash
# Tools/FrogCliSelfHost/tests/LanguageSelectors.sh <native frog> <work folder>
set -euo pipefail
root=$(cd "$(dirname "$0")/../../.." && pwd)
mkdir -p "$2"
python3 -I - "$1" "$2" "$root" <<'PY'
import json, os, pathlib, subprocess, sys, tempfile

frog, work, root = (pathlib.Path(arg).resolve() for arg in sys.argv[1:])
folder = pathlib.Path(tempfile.mkdtemp(dir=work))
home = folder / "home"
home.mkdir()
env = dict(os.environ, PWD=str(folder), FROG_CWD=str(folder), HOME=str(home), USERPROFILE=str(home))
checks = 0

def run(*args, error=None):
    global checks
    result = subprocess.run([frog, *args], cwd=folder, env=env, text=True, capture_output=True, timeout=90)
    if error is None:
        assert result.returncode == 0, (args, result)
    else:
        assert result.returncode != 0 and error in result.stderr, (args, error, result)
    checks += 1
    return result.stdout.strip()

def write(path, text):
    target = folder / path
    target.parent.mkdir(parents=True, exist_ok=True)
    target.write_text(text, encoding="utf-8")

def manifest(lines, extra=""):
    write("project.pad", 'project weather {\n    include std\n    languages {\n' + "\n".join(lines)
          + '\n    }\n' + extra + '\n}\n')

source = (root / "Examples/modular/temperatures/temperatures.fgram").read_text()
for word in ("show", "old", "direct", "deep", "exact"):
    write(word + ".fgram", source.replace("language temp ", "language " + word + " ").replace('"show"', '"' + word + '"'))
rules = [
    '"*.TEMP", degrees = "show.fgram", other = "show.fgram"',
    '"legacy/**/*.temp" = "old.fgram"',
    '"legacy/*.temp" = "direct.fgram"',
    '"legacy/current/**/*.temp" = "deep.fgram"',
    '"legacy/report.temp", "legacy/current/report.TEMP", "report.temp" = "exact.fgram"',
    '"private/one.only", "private/two.only" = "exact.fgram"',
]
samples = {
    "a.temp": "show", "other/a.TEMP": "show", "legacy2/a.temp": "show",
    "a.degrees": "show", "a.other": "show", "report.temp": "exact",
    "else/report.temp": "show", "legacy/a.temp": "direct", "legacy/report.temp": "exact",
    "legacy/sub/a.temp": "old", "legacy/current/a.temp": "deep", "legacy/current/sub/a.temp": "deep",
    "legacy/current/report.temp": "exact", "private/one.only": "exact", "private/two.only": "exact",
}
for path, word in samples.items():
    write(path, word + " -5-3\n")
write("outside.only", "exact -5-3\n")
write("main.flet", "print(1);\n")
for order in (rules, rules[::-1]):
    manifest(order)
    for path in samples:
        assert "-5" in run("lower", path), path
    run("lower", "outside.only", error="No workbench language")
    run("check", "--no-fix", "--no-cache", "main.flet")
print("ok   grouped settings, sibling prefixes, exact paths, direct and recursive folders, either order")

for path in ("a.temp", "a.degrees", "legacy/report.temp", "legacy/current/sub/a.temp"):
    assert run("run", path) == "-8", path
book = json.loads(run("doc", "exact.fgram", "--json"))
assert set(book["extensions"]) == {".temp", ".only"} and len(book["extensions"]) == 2, book
assert set(book["selectors"]) == {"private/one.only", "private/two.only", "legacy/report.temp",
                                  "legacy/current/report.temp", "report.temp"}, book
assert "legacy/report.temp" in run("doc", "exact.fgram")
print("ok   entry points, grammar documentation and extension normalization")

example = root / "Examples/modular/file-languages/grammars/reports/report.fgram"
report = json.loads(run("doc", example, "--check", "--json"))
assert report["selectors"] == ["legacy/report.temp"] and report["outputsChecked"] == 1
assert "../weather/pieces/numbers.fgram" in report["pieces"]
print("ok   nested grammars share a piece across folders inside the project")

write("data/preferences.cfg", '{"port": 9001}\n')
write("data/values.cfg", "MODE=dev\n")
write("settings.flet", 'include preferences as prefs;\ninclude "data/values.cfg" as values;\nprint(prefs.port);\nprint(values.MODE);\n')
manifest(['"data/*.cfg" = "interop.json"', '"data/values.cfg" = "interop.env"'],
         'datasets { preferences = "data/preferences.cfg" }')
assert run("run", "settings.flet") == "9001\ndev"
print("ok   two data readers for one suffix, including a dataset")

mini = root / "Examples/modular/mini-c"
write("minic.fgram", (mini / "minic.fgram").read_text())
write("math.monc", (mini / "math.monc").read_text())
write("math.extra", "unrelated\n")
write("consumer.flet", "import math.{increment}\nprint(increment(41));\n")
manifest(['"math.monc", "other/*.extra" = "minic.fgram"'])
assert run("run", "consumer.flet") == "42"
manifest(['"math.monc", "math.extra" = "minic.fgram"'])
run("check", "--no-fix", "--no-cache", "consumer.flet", error="Ambiguous module")
print("ok   named module lookup counts only matching files")

manifest(rules, "syntax.deny = [temp]")
for path in ("other/a.TEMP", "legacy/report.temp"):
    run("check", "--no-fix", "--no-cache", path, error="FLET1759")
    run("lower", path, error="FLET1759")
run("doc", "exact.fgram", "--json", error="FLET1759")
print("ok   syntax.deny on the selected grammar and on mixed-case extensions")

for key in ('"*.flet"', '"a.FLETX"', '"x/*.fleti"', '"dir/**/*.pad"', 'fletproj', '"**.temp"',
            '"a**/*.temp"', '"a/*/*.temp"', '"*.bad-name"', '"a//b.temp"', '"../x.temp"', '"/x.temp"',
            '"a/../x.temp"', '"a/./x.temp"', '"a/?.temp"', '"a/[bc].temp"', '"a/{b,c}.temp"', '"a"',
            '"C:/x.temp"', 'temp, "*.TeMp"', '"**/*.temp", temp', '"a.temp", "a.TEMP"', '""'):
    manifest([key + ' = "show.fgram"'])
    run("check", "--no-cache", "--no-fix", "main.flet", error="FLET1763")
for entry in ('"*.temp" = "../show.fgram"', 'temp = "/a.fgram"', '"a.temp" = "a/../show.fgram"',
              'temp = "show.txt"', 'temp = "show.fgram", "*.TEMP" = "old.fgram"', 'temp, = "show.fgram"'):
    manifest([entry])
    run("check", "--no-cache", "--no-fix", "main.flet", error="FLET1763")
print("ok   invalid patterns, duplicates, reserved suffixes, invalid grammar paths")

# One suffix across installed languages. The extension-only entry comes first on disk.
def install(name, grammar, **match):
    base = ".froglet/languages/" + name + "/"
    write(base + "language.json", json.dumps({
        "schemaVersion": 1, "id": name, "kind": "language", "analyzer": "workbench",
        "match": match, "workbench": {"grammar": name + ".fgram"}}))
    write(base + name + ".fgram", grammar)

manifest([])
for name, word, match in [
    ("base", "show", {"extensions": [".temp"]}),
    ("direct", "direct", {"patterns": ["legacy/*.temp"]}),
    ("exact", "exact", {"patterns": ["legacy/report.TEMP", "private/one.only"]}),
    ("old", "old", {"patterns": ["legacy/**/*.temp"]}),
    ("recent", "deep", {"patterns": ["legacy/current/**/*.temp"]}),
    ("unused", "show", {"patterns": ["../*.only", "private/*/*.only", "*.flet", "private/../*.only"]}),
]:
    install(name, (folder / (word + ".fgram")).read_text(), **match)
for path in ("a.temp", "legacy2/a.temp", "legacy/report.temp", "legacy/a.temp",
             "legacy/sub/a.temp", "legacy/current/sub/a.temp", "private/one.only"):
    assert "-5" in run("lower", path), path
for path in ("outside.only", "private/two.only"):
    run("lower", path, error="No workbench language")
book = json.loads(run("doc", ".froglet/languages/exact/exact.fgram", "--json"))
assert book["selectors"] == ["legacy/report.temp", "private/one.only"], book
assert set(book["extensions"]) == {".temp", ".only"}, book
manifest(['temp = "show.fgram"'])
write("legacy/report.temp", "show 1\n")
assert "1" in run("lower", "legacy/report.temp")
print("ok   installed selectors, specificity, project precedence, isolation and documentation")

manifest([])
install("minic", (mini / "minic.fgram").read_text(), patterns=["math/**/*.mn"])
write("math/nested/ops.mn", (mini / "math.monc").read_text())
write("outside.mn", (mini / "math.monc").read_text())
write("installed.flet", 'include "math/nested/ops.mn" as ops;\nprint(ops.increment(41));\n')
assert run("run", "installed.flet") == "42"
write("installed.flet", 'include "outside.mn" as ops;\nprint(ops.increment(41));\n')
run("check", "--no-fix", "--no-cache", "installed.flet", error="FLET1280")
print("ok   path includes use the same installed selector as lower")
print(f"{checks} invocations passed")
PY
