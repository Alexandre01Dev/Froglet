#!/usr/bin/env bash
# Tools/FrogCliSelfHost/tests/Bench.sh <frog> <work folder>
set -eu
root=$(cd "$(dirname "$0")/../../.." && pwd)
mkdir -p "$2"
export FROG_REPO_ROOT="$root"
python3 -I - "$1" "$2" <<'PY'
import json, os, pathlib, shutil, statistics, subprocess, sys, tempfile

frog, work = [pathlib.Path(x).resolve() for x in sys.argv[1:]]
folder = pathlib.Path(tempfile.mkdtemp(prefix="bench ", dir=work))
env = dict(os.environ, PWD=str(folder), FROG_CWD=str(folder))

def run(*words, code=0):
    p = subprocess.run([frog, "bench", *words], cwd=folder, env=env, text=True,
                       capture_output=True, timeout=180)
    assert p.returncode == code, (words, p.returncode, p.stdout, p.stderr)
    if code:
        assert not p.stdout, p.stdout
        return p.stderr
    return p.stdout

def executable(name, body):
    path = folder / name
    path.write_text("#!/bin/sh\nset -eu\n" + body + "\n")
    path.chmod(0o700)
    return path

assert "--memory" in run("--help")
assert "--gc" in run("--help")
for words in [["--gc=off"], ["--gc=static", "--exe", "/bin/sh"], ["--gc=auto", "--gc=auto", "x.flet"]]:
    assert "--gc" in run(*words, code=64)
for words in [[], ["--runs", "0"], ["--runs=1001"], ["--warmup", "-1"],
              ["--warmup=101"], ["--runs=abc"], ["--runs", "9"*40],
              ["--dry-run"], ["a.unknown"], ["missing.flet"], ["--exe", "."],
              ["--exe", "/bin/sh", "--runs=1", "--runs=2"]]:
    assert "bench" in run(*words, code=64)

one = executable("one runner", 'echo a >> order\nprintf "%s\\n" "$1"')
two = executable("two", 'echo b >> order\nprintf "%s\\n" "$1"')
arg = "hello $HOME; touch unwanted"
data = json.loads(run("--exe", one, "--exe", two, "--json", "--runs=2", "--", arg))
assert data["format"] == "frog-bench/1" and data["warmup"] == 1 and data["runs"] == 2
assert (folder / "order").read_text().split() == list("abbaab")
assert not (folder / "unwanted").exists()
assert [p["path"] for p in data["programs"]] == [str(one), str(two)]
for p in data["programs"]:
    assert len(p["samplesUs"]) == 2 and "peakRssBytes" not in p and p["buildUs"] == 0
    assert p["medianUs"] == int(statistics.median(p["samplesUs"])) > 0
    assert abs(p["relativeTime"] - p["medianUs"]/data["programs"][0]["medianUs"]) <= .00051
other = executable("other", 'printf "%s" "$1"')
assert "stdout differs" in run("--exe", one, "--exe", other, "--json", "--", arg, code=1)
unstable = executable("unstable", 'if test -f mark; then echo changed; else touch mark; echo original; fi')
assert "run 1" in run("--exe", unstable, "--json", code=1)
failed = executable("fails", 'echo broken >&2\nexit 3')
assert "fails" in run("--exe", failed, "--json", code=1)
assert "Median" in run("--exe", one, "--warmup", "0", "--runs", "1", "--", arg)

(folder / "hello.flet").write_text('include std.cli as cli;\nprint(cli.args()[0]);\n')
sources = [
    ("cc", "C", "other name.c", '#include <stdio.h>\nint main(int n, char **args){ puts(args[1]); }\n'),
    ("c++", "C++", "hello.cpp", '#include <stdio.h>\nint main(int n, char **args){ puts(args[1]); }\n'),
    ("rustc", "Rust", "other name.rs", 'fn main(){println!("{}",std::env::args().nth(1).unwrap());}\n'),
    ("go", "Go", "hello.go", 'package main\nimport ("fmt"; "os")\nfunc main(){fmt.Println(os.Args[1])}\n'),
]
words, languages = ["hello.flet"], ["Froglet"]
for tool, language, name, source in sources:
    if shutil.which(tool):
        (folder / name).write_text(source)
        words.extend(["--vs", name])
        languages.append(language)
memory = ["--memory"] if pathlib.Path("/usr/bin/time").is_file() else []
data = json.loads(run(*words, "--exe", one, "--json", "--runs", "3", *memory, "--", arg))
assert [p["language"] for p in data["programs"]] == languages + ["executable"]
for row in data["programs"]:
    assert row["medianUs"] == statistics.median(row["samplesUs"]) > 0
    if memory:
        assert row["peakRssBytes"] > 0
    if row["language"] != "executable":
        assert row["buildUs"] > 0
assert not (folder / "unwanted").exists()
print("bench: arguments, failures, warm-ups, order, medians, reports and matching outputs:", *languages)
(folder / "entry.flet").write_text('include std.cli as cli;\nfun main(): Int { print(cli.args()[0]); return 0; }\n')
assert "All outputs matched" in run("entry.flet", "--entry", "main", "--exe", one, "--runs", "1", "--", arg)
(folder / "static.flet").write_text("print(17);\n")
data = json.loads(run("static.flet", "--gc", "reference", "--gc", "static", "--runs=2", "--json"))
assert [(p["language"], p["gc"]) for p in data["programs"]] == [("Froglet", "reference"), ("Froglet", "static")]
PY
