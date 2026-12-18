"""Tests of box_replay.py and box_report.py on a small corpus made from reference solutions with mistakes injected.

    python3 -I -m unittest discover -s Tools/FrogletEvals/scripts -p "test_box_*.py"

No Froglet compiler, no evals tool, no browser and no model: the hosted `frog` is a Python stand-in that reads the
boot file box_replay.py writes and answers `check` and `fix` the way the Froglet-written `frog` prints them (a file
holding `fn ` fails with FLET1101 and `frog fix` rewrites it to `fun `; a file holding `wrongName` fails with
FLET1202 and has no repair; a file holding `toCheck` has a repair to check; `CRASH` stops the hosted process). The
grader stand-in fails a file that still holds `fn `, `wrongName` or `toCheck` at compile time, and a file holding
`wrongResult` with a wrong output. The native frog stand-in (--native-frog) answers the same, one process per step.
The real commands are run by hand, see HANDOVER-box-corpus.md.
"""

import contextlib
import io
import os
import stat
import sys
import tempfile
import unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import box_replay  # noqa: E402
import box_report  # noqa: E402


class FixLines(unittest.TestCase):
    """The lines of `frog fix`, in the format before the table of foreign forms and in the one that names rules."""

    def test_format_without_categories(self):
        text = "fixed a.flet:3 FLET1101\n  - fn f()\n  + fun f()\na.flet compiles after 1 repair.\nexit 0\n"
        self.assertEqual(box_replay.fix_summary(text), ("compiles", ["FLET1101"], [], ["-/FLET1101"], []))

    def test_format_with_categories(self):
        text = ("fixed /w/a.flet:2 FLET1213 lists list.Add()\n  - xs.Add(4)\n  + xs.add(4)\n"
                "fixed /w/a.flet:5 FLET1218 maps map.put() (instead of hint.FLET1218.map-has-no-method)\n"
                "undone /w/a.flet:7 FLET1101 syntax hint.FLET1101.a-function: it adds FLET1102 at line 7: Expected "
                "an expression, found '->'.\n  + fun f()\n"
                "to check /w/a.flet:9 FLET1216, not applied:\n"
                "/w/a.flet still fails after 2 repairs: 1 error left.\nexit 1\n")
        self.assertEqual(box_replay.fix_summary(text),
                         ("still-fails", ["FLET1213", "FLET1218"], ["FLET1216"],
                          ["lists/list.Add()", "maps/map.put()"], ["syntax/hint.FLET1101.a-function"]))

HERE = os.path.dirname(os.path.abspath(__file__))
CORE = os.path.join(HERE, "..", "suites", "froglet-core", "tasks")

FAKE_FROG = r'''#!/usr/bin/env python3
import re, sys
assert sys.argv[1:] == ["run", "--il", "box_boot.flet"], sys.argv
boot = open("box_boot.flet", encoding="utf-8").read()
def check(path):
    text = open(path, encoding="utf-8").read()
    bad = 0
    for n, line in enumerate(text.split("\n"), 1):
        if "fn " in line:
            print(f"{path}:{n}:1 FLET1101 Expected ';' or a line break between statements.", file=sys.stderr)
            print("  write: " + line.replace("fn ", "fun "), file=sys.stderr); bad += 1
        if "wrongName" in line:
            c = line.index("wrongName") + 1
            print(f"{path}:{n}:{c} FLET1202 Undefined name 'wrongName'.", file=sys.stderr)
            print("  line: " + line.strip(), file=sys.stderr); bad += 1
        if "toCheck" in line:
            print(f"{path}:{n}:1 FLET1216 Argument for parameter 'x' has the wrong type.", file=sys.stderr)
            print("  write: " + line.replace("toCheck", "str(toCheck)"), file=sys.stderr); bad += 1
    if bad:
        print(f"error: Compilation failed: {bad} error(s)", file=sys.stderr)
        return 1
    print(f"OK {path.rsplit('/', 1)[-1]} (1 functions, 9 instructions)")
    return 0
def fix(path):
    text = open(path, encoding="utf-8").read()
    lines = text.split("\n")
    if check.__call__ and all("fn " not in l and "wrongName" not in l and "toCheck" not in l for l in lines):
        print(f"nothing to fix: {path} compiles."); return 0
    count = 0
    for n, line in enumerate(lines, 1):
        if "fn " in line:
            print(f"fixed {path}:{n} FLET1101"); print("  - " + line.strip())
            lines[n - 1] = line.replace("fn ", "fun "); print("  + " + lines[n - 1].strip()); count += 1
        if "toCheck" in line:
            print(f"to check {path}:{n} FLET1216, not applied:"); print("  - " + line.strip())
            print("  + " + line.replace("toCheck", "str(toCheck)").strip())
    if count:
        open(path, "w", encoding="utf-8").write("\n".join(lines))
    left = sum(1 for l in lines if "wrongName" in l or "toCheck" in l)
    if left:
        print(f"{path} still fails after {count} repair: {left} errors left."); return 1
    print(f"{path} compiles after {count} repair."); return 0
for m in re.finditer(r'print\("(=== box [^"]*)"\);|runCli\(\["(check|fix)", "([^"]*)"', boot):
    if m.group(1):
        print(m.group(1), flush=True)
    else:
        path = m.group(3)
        if "CRASH" in open(path, encoding="utf-8").read():
            sys.exit(134)
        code = check(path) if m.group(2) == "check" else fix(path)
        print(f"exit {code}", flush=True)
'''

# The native frog: one process per step, called with the file's bare name from the file's own folder, HOME and
# USERPROFILE on a throw-away folder; it prints absolute paths. `HANG` makes `fix` run until it is stopped.
FAKE_NATIVE_FROG = r'''#!/usr/bin/env python3
import os, sys
args = sys.argv[1:]
assert args[2:] in ([], ["--format", "agent-line"]) and args[0] in ("check", "fix"), args
assert "/" not in args[1] and os.path.isfile(args[1]), args
home = os.environ["HOME"]
assert home == os.environ["USERPROFILE"] and os.path.isdir(home), home
assert os.path.basename(home) == os.path.basename(os.getcwd()), (home, os.getcwd())
''' + FAKE_FROG[FAKE_FROG.index("def check"):FAKE_FROG.index("for m in re.finditer")] + r'''
path = os.path.abspath(args[1])
text = open(path, encoding="utf-8").read()
if "CRASH" in text:
    sys.exit(134)
if "HANG" in text and args[0] == "fix":
    while True:
        pass
sys.exit(check(path) if args[0] == "check" else fix(path))
'''

FAKE_EVALS = r'''import json, os, sys
a = sys.argv[1:]
assert a[0] == "repair"
opt = dict(zip(a[1::2], a[2::2]))
rules = json.load(open(opt["--rules"]))
assert rules["rules"] == [], "the grade must use no rule"
os.makedirs(opt["--out"])
with open(os.path.join(opt["--out"], "repair.jsonl"), "w") as out:
    for line in open(os.path.join(opt["--run"], "results.jsonl")):
        r = json.loads(line)
        text = open(os.path.join(opt["--run"], "attempts", r["condition"], r["task"], f"t{r['trial']}-r1.flet")).read()
        if "fn " in text or "wrongName" in text or "toCheck" in text:
            g, rem = "compileError", {"code": "FLET1101", "line": 1, "message": "x"}
        elif "wrongResult" in text:
            g, rem = "wrongOutput", {"code": "WrongOutput", "line": None, "message": "x"}
        else:
            g, rem = "passed", None
        out.write(json.dumps({"model": "box", "condition": "box", "task": r["task"], "trial": r["trial"],
                              "before": g, "after": g, "remaining": rem}) + "\n")
'''

FAKE_SCREEN = r'''import sys
text = open(sys.argv[1], encoding="utf-8").read()
if "fn " in text:
    print("code: FLET1101"); sys.exit(2)
sys.exit(0)
'''


def solution(task):
    with open(os.path.join(CORE, task, "solution.flet"), encoding="utf-8") as f:
        return f.read()


def write(path, text, mode=None):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w", encoding="utf-8") as f:
        f.write(text)
    if mode:
        os.chmod(path, mode)


class ReplayTest(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        t = self.tmp.name
        self.corpus = os.path.join(t, "corpus")
        gcd, pad = solution("basics-gcd"), solution("basics-pad-left")
        # id, outcome, code, kind, half, task, text
        files = [
            ("a1", "compileError", "FLET1101", ".flet", "train", "basics-gcd", gcd.replace("fun ", "fn ", 1)),
            ("a2", "compileError", "FLET1202", ".flet", "train", "basics-pad-left", pad + "\nprint(wrongName)\n"),
            ("a3", "passed", "-", ".flet", "test", "basics-gcd", gcd),
            ("a4", "compileError", "FLET1101", ".flet", "test", "basics-pad-left",
             pad.replace("fun ", "fn ", 1) + "\n// wrongResult\n"),
            ("a5", "compileError", "FLET1216", ".flet", "train", "basics-gcd", gcd + "\nprint(toCheck)\n"),
            ("a6", "passed", "-", ".flet", "train", "basics-pad-left", pad + "\n// CRASH\n"),
            ("a7", "runtimeError", "PageError", ".fletx", "train", "state-like-button", "fn App() {}\n"),
        ]
        rows = ["id\tsuite\ttask\tmodel\tcondition\toutcome\tcode\tkind\thalf\tgsuite\torigins\ttasks"]
        for i, outcome, code, kind, half, task, text in files:
            g = "froglet-screens" if kind == ".fletx" else "froglet-core"
            rows.append(f"{i}\t{g}\t{task}\tm\tc\t{outcome}\t{code}\t{kind}\t{half}\t{g}\t1\t1")
            write(os.path.join(self.corpus, "files", i + kind), text)
        write(os.path.join(self.corpus, "index.tsv"), "\n".join(rows) + "\n")
        screens = os.path.join(t, "screens")
        os.makedirs(os.path.join(screens, "tasks", "state-like-button", "given"))
        write(os.path.join(screens, "tasks", "state-like-button", "given", "app.moss"), "style\n")
        write(os.path.join(self.corpus, "suites.tsv"),
              f"gsuite\tfolder\nfroglet-core\t{os.path.abspath(os.path.join(CORE, '..'))}\nfroglet-screens\t{screens}\n")
        self.work = os.path.join(t, "work")
        os.makedirs(os.path.join(self.work, "src"))
        write(os.path.join(self.work, "commit.txt"), "0123456789abcdef\n")
        self.frog = os.path.join(t, "frog")
        write(self.frog, FAKE_FROG, stat.S_IRWXU)
        self.evals = os.path.join(t, "evals.py")
        write(self.evals, FAKE_EVALS)
        self.screen = os.path.join(t, "screen.py")
        write(self.screen, FAKE_SCREEN)
        self.out = os.path.join(t, "replay")

    def tearDown(self):
        self.tmp.cleanup()

    def replay(self, *extra):
        buf = io.StringIO()
        with contextlib.redirect_stdout(buf):
            code = box_replay.main(["--corpus", self.corpus, "--frog-root", self.tmp.name, "--out", self.out,
                                    "--work", self.work, "--frog", self.frog,
                                    "--evals", f"{sys.executable} -I {self.evals}",
                                    "--screen-grader", self.screen, "--batch", "10", *extra])
        return code, buf.getvalue()

    def rows(self):
        return {r["id"]: r for r in box_report.read_tsv(os.path.join(self.out, "replay.tsv"))}

    def test_replay_and_restart(self):
        code, printed = self.replay()
        self.assertEqual(code, 0, printed)
        self.assertIn("replay complete", printed)
        self.assertIn("recorded as a crash", printed)
        r = self.rows()
        self.assertEqual(len(r), 7)
        self.assertEqual((r["a1"]["fix_result"], r["a1"]["applied_codes"], r["a1"]["changed"], r["a1"]["after_clean"],
                          r["a1"]["grade_after"], r["a1"]["grade_before"]),
                         ("compiles", "FLET1101", "yes", "yes", "passed", "compileError"))
        self.assertEqual(r["a1"]["before_codes"], "FLET1101")
        self.assertEqual((r["a2"]["fix_result"], r["a2"]["changed"], r["a2"]["after_codes"], r["a2"]["grade_after"]),
                         ("still-fails", "no", "FLET1202", "compileError"))
        self.assertEqual((r["a3"]["fix_result"], r["a3"]["changed"], r["a3"]["grade_after"]),
                         ("compiles-already", "no", "passed"))
        self.assertEqual((r["a4"]["grade_after"], r["a4"]["after_clean"]), ("wrongOutput", "yes"))
        self.assertEqual((r["a5"]["tocheck"], r["a5"]["tocheck_codes"], r["a5"]["changed"]), ("1", "FLET1216", "no"))
        self.assertEqual(r["a6"]["fix_result"], "other")
        self.assertEqual((r["a7"]["fix_result"], r["a7"]["grade_after"]), ("compiles", "passed"))
        with open(os.path.join(self.out, "files", "a7", "app.moss"), encoding="utf-8") as f:
            self.assertEqual(f.read(), "style\n")
        with open(os.path.join(self.out, "files", "a1", "fix.txt"), encoding="utf-8") as f:
            self.assertTrue(f.read().startswith("fixed candidate.flet:"))
        # Restartable: a second call does nothing again.
        code, printed = self.replay()
        self.assertIn("fix: 0 files left", printed)
        self.assertIn("grade: 0 files to grade", printed)

    def test_report(self):
        self.replay()
        md = os.path.join(self.tmp.name, "board.md")
        with contextlib.redirect_stdout(io.StringIO()):
            box_report.main(["--corpus", self.corpus, "--replay", self.out, "--out", md, "--show-lines"])
        with open(md, encoding="utf-8") as f:
            text = f.read()
        self.assertIn("at `01234567`", text)
        # train .flet: a1, a2, a5 failed; a1 clean and passes; a6 passed and untouched.
        self.assertIn("| train | `.flet` | 3 | 1 | 1 | 1 | 0 | 0 | 0 |", text)
        self.assertIn("| test | `.flet` | 1 | 1 | 0 | 1 | 0 | 0 | 1 |", text)
        self.assertIn("| train | `.fletx` | 1 | 1 | 1 | 0 | 0 | 0 | 0 |", text)
        self.assertIn("`a4` test `.flet` froglet-core/basics-pad-left: now wrongOutput", text)
        # The feed: the FLET1202 shape with its train line, the FLET1216 one with a write line to check.
        self.assertIn("| FLET1202 | Undefined name <…> | `print ( ID )` | 1 | 0 | none 1 | `print(wrongName)` |", text)
        self.assertIn("to check 1", text)
        # No line of the test half: a4's file is never quoted.
        self.assertNotIn("wrongResult", text)


class NativeReplayTest(unittest.TestCase):
    """The same corpus through --native-frog: same files and columns, no --frog-root, a step that runs too long."""
    setUp = ReplayTest.setUp
    tearDown = ReplayTest.tearDown
    rows = ReplayTest.rows

    def native(self, *extra):
        frog = os.path.join(self.tmp.name, "bin", "frog-0123abc")
        write(frog, FAKE_NATIVE_FROG, stat.S_IRWXU)
        buf = io.StringIO()
        with contextlib.redirect_stdout(buf):
            code = box_replay.main(["--corpus", self.corpus, "--native-frog", frog, "--out", self.out,
                                    "--work", self.work, "--evals", f"{sys.executable} -I {self.evals}",
                                    "--screen-grader", self.screen, *extra])
        return code, buf.getvalue()

    def test_native_replay_and_restart(self):
        with open(os.path.join(self.corpus, "index.tsv"), "a", encoding="utf-8") as f:
            f.write("a8\tfroglet-core\tbasics-gcd\tm\tc\tpassed\t-\t.flet\ttrain\tfroglet-core\t1\t1\n")
        write(os.path.join(self.corpus, "files", "a8.flet"), solution("basics-gcd") + "\n// HANG\n")
        code, printed = self.native("--step-seconds", "1")
        self.assertEqual(code, 0, printed)
        self.assertIn("replay complete", printed)
        self.assertIn("fix: 8 of 8", printed)
        self.assertIn("fix: a8 timed out at fix", printed)
        r = self.rows()
        self.assertEqual(len(r), 8)
        self.assertEqual((r["a1"]["fix_result"], r["a1"]["applied_codes"], r["a1"]["changed"], r["a1"]["after_clean"],
                          r["a1"]["grade_after"], r["a1"]["grade_before"], r["a1"]["before_codes"]),
                         ("compiles", "FLET1101", "yes", "yes", "passed", "compileError", "FLET1101"))
        self.assertEqual((r["a2"]["fix_result"], r["a2"]["changed"], r["a2"]["after_codes"], r["a2"]["grade_after"]),
                         ("still-fails", "no", "FLET1202", "compileError"))
        self.assertEqual((r["a3"]["fix_result"], r["a3"]["changed"], r["a3"]["grade_after"]),
                         ("compiles-already", "no", "passed"))
        self.assertEqual((r["a4"]["grade_after"], r["a4"]["after_clean"]), ("wrongOutput", "yes"))
        self.assertEqual((r["a5"]["tocheck"], r["a5"]["tocheck_codes"], r["a5"]["changed"]), ("1", "FLET1216", "no"))
        self.assertEqual((r["a6"]["fix_result"], r["a6"]["after_clean"]), ("other", "no"))
        self.assertEqual((r["a7"]["fix_result"], r["a7"]["grade_after"]), ("compiles", "passed"))
        self.assertEqual((r["a8"]["fix_result"], r["a8"]["changed"], r["a8"]["after_clean"], r["a8"]["grade_after"]),
                         ("other", "no", "yes", "passed"))
        f = lambda i, n: open(os.path.join(self.out, "files", i, n), encoding="utf-8").read()
        self.assertTrue(f("a1", "fix.txt").startswith("fixed candidate.flet:"))
        self.assertTrue(f("a1", "fix.txt").endswith("compiles after 1 repair.\nexit 0\n"))
        self.assertTrue(f("a1", "before.txt").startswith("candidate.flet:"))
        self.assertNotIn(self.out, f("a1", "before.txt") + f("a1", "fix.txt"))
        self.assertEqual(f("a1", "after.txt"), "OK candidate.flet (1 functions, 9 instructions)\nexit 0\n")
        self.assertEqual(f("a6", "fix.txt"), "exit 134\n")
        self.assertEqual(f("a8", "fix.txt"), "exit timeout\n")
        self.assertEqual(f("a7", "app.moss"), "style\n")
        self.assertEqual(open(os.path.join(self.out, "commit.txt")).read(), "0123abc\n")
        self.assertEqual(open(os.path.join(self.out, "logs", "timeouts.tsv")).read(), "a8\tfix\n")
        self.assertEqual(os.listdir(os.path.join(self.work, "home")), [])
        # Restartable: a second call does nothing again.
        code, printed = self.native()
        self.assertIn("fix: 0 files left", printed)
        self.assertIn("grade: 0 files to grade", printed)
        self.assertIn("replay complete", printed)

    def test_native_stages_and_report(self):
        code, printed = self.native("--stage", "fix")
        self.assertEqual(code, 0, printed)
        self.assertNotIn("grade:", printed)
        code, printed = self.native("--stage", "grade")
        self.assertEqual(code, 0, printed)
        self.assertIn("replay.tsv: 7 of 7 files", printed)
        md = os.path.join(self.tmp.name, "board.md")
        with contextlib.redirect_stdout(io.StringIO()):
            box_report.main(["--corpus", self.corpus, "--replay", self.out, "--out", md])
        with open(md, encoding="utf-8") as f:
            text = f.read()
        self.assertIn("at `0123abc`", text)
        self.assertIn("| train | `.flet` | 3 | 1 | 1 | 1 | 0 | 0 | 0 |", text)
        self.assertIn("| test | `.flet` | 1 | 1 | 0 | 1 | 0 | 0 | 1 |", text)

    def test_one_frog_is_required_for_the_fix(self):
        with contextlib.redirect_stderr(io.StringIO()), self.assertRaises(SystemExit):
            box_replay.main(["--corpus", self.corpus, "--out", self.out, "--work", self.work])


class ShapeTest(unittest.TestCase):
    def test_shapes(self):
        self.assertEqual(box_report.message_shape("Undefined name 'totl'. Nearest names: total."),
                         "Undefined name <…>")
        self.assertEqual(box_report.context_shape('x\n    val n = count(items, 3)\n', 2, 9)[0],
                         "val ID = ID (")
        d = box_report.first_diag("c.flet:3:5 FLET1202 Undefined name 'a'.\n  write: var a = 1\nerror: x\n")
        self.assertEqual(d, (3, 5, "FLET1202", "Undefined name 'a'.", "var a = 1"))


if __name__ == "__main__":
    unittest.main()
