"""Tests of pair_factory.py with a stand-in for the compiler and a small corpus written here.

    python3 -I -m unittest discover -s Tools/FrogletEvals/scripts -p "test_pair_factory.py"

The `frog` stand-in refuses a line holding `def ` (FLET1101), ` and ` (FLET1103) or `getOrDefault` (FLET1213); its
`fix` rewrites `def ` to `fun ` and nothing else, so a pair whose only fault is `def` is easy and the others hard.
The corpus has a train-half task, a test-half task and a forbidden task; none of its files comes from an answer.
"""

import contextlib
import io
import json
import os
import stat
import sys
import tempfile
import unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import corrector_bench  # noqa: E402
import pair_factory as pf  # noqa: E402

FAKE_FROG = r'''#!PYTHON -I
import sys
args = sys.argv[1:]
path = args[-1]
text = open(path, encoding="utf-8").read()
codes = {"def ": "FLET1101", " and ": "FLET1103", "getOrDefault": "FLET1213"}
if args[0] == "check":
    bad = [(i + 1, k) for i, line in enumerate(text.split("\n")) for k in codes if k in line]
    for n, k in bad:
        print(f"{path}:{n}:1 {codes[k]} Made-up message about '{k.strip()}'.")
    if not bad:
        print("OK " + path)
    sys.exit(1 if bad else 0)
if args[0] == "fix":
    with open(path, "w", encoding="utf-8") as f:
        f.write(text.replace("def ", "fun "))
    sys.exit(0)
sys.exit(2)
'''

WORKING = """fun twice(a: Int, m: Map<String, Int>): Int {
    if (a > 0 && a < 10) {
        return a * 2 + m.get("k", 0)
    }
    return 0
}
"""
TEST_HALF = "fun secret(): Int {\n    return 42\n}\n"
SOURCE_PY = "def both(a: int, b: int) -> bool:\n    return a > 0 and b > 0\n"
FULL_FLET = "fun both(a: Int, b: Int): Bool {\n    return a > 0 && b > 0\n}\n"


def write(path, text):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w", encoding="utf-8") as f:
        f.write(text)


class Fixture:
    def __init__(self, root):
        self.root = root
        self.frog = os.path.join(root, "frog")
        write(self.frog, FAKE_FROG.replace("PYTHON", sys.executable))
        os.chmod(self.frog, os.stat(self.frog).st_mode | stat.S_IEXEC)
        c = self.corpus = os.path.join(root, "corpus")
        suite = os.path.join(root, "suite")
        write(os.path.join(suite, "tasks", "basics-twice", "solution.flet"), WORKING)
        write(os.path.join(suite, "tasks", "basics-secret", "solution.flet"), TEST_HALF)
        write(os.path.join(suite, "tasks", "lists-rotate", "solution.flet"), TEST_HALF)
        write(os.path.join(c, "suites.tsv"), f"gsuite\tfolder\nmade-up\t{suite}\n")
        write(os.path.join(c, "index.tsv"), "id\tgsuite\ttask\thalf\n"
              "a\tmade-up\tbasics-twice\ttrain\nb\tmade-up\tbasics-secret\ttest\nc\tmade-up\tlists-rotate\ttrain\n")
        write(os.path.join(c, "pairs", "pairs.tsv"), "id\thalf\tsource\tsuite\ttask\tkind\n"
              "p1\ttrain\trounds\tmade-up\tbasics-twice\t.flet\np2\ttest\trounds\tmade-up\tbasics-secret\t.flet\n")
        write(os.path.join(c, "pairs", "p1", "broken.flet"), "// a made-up stored answer\n" + WORKING.replace("fun ", "def "))
        write(os.path.join(c, "pairs", "p1", "fixed.flet"), WORKING)
        write(os.path.join(c, "pairs", "p2", "broken.flet"), TEST_HALF.replace("fun ", "def "))
        write(os.path.join(c, "pairs", "p2", "fixed.flet"), TEST_HALF)
        tr = self.translations = os.path.join(root, "translations")
        d = os.path.join(tr, "files", "made-up", "both")
        write(os.path.join(d, "source.py"), SOURCE_PY)
        write(os.path.join(d, "full.flet"), FULL_FLET)
        write(os.path.join(d, "meta.json"), json.dumps({"used": ["bool-ops", "function"], "graded": "passed"}))
        self.table = os.path.join(root, "table.tsv")
        write(self.table, "kind\ton\tforeign\tfrom\tfroglet\n"
              "member\tMap\tm.getOrDefault(k, d)\tjava\tm.get(k, d)\n"
              "member\tString\ts.toUpperCase()\tjava\ts.toUpper()\n")
        self.out = os.path.join(root, "out")

    def run(self, *extra):
        buf = io.StringIO()
        with contextlib.redirect_stdout(buf):
            code = pf.main(["--out", self.out, "--corpus", self.corpus, "--translations", self.translations,
                            "--table", self.table, "--frog", self.frog, "--jobs", "2", "--per-file", "12"]
                           + list(extra))
        return code, buf.getvalue()


def rows_of(out):
    return pf.read_tsv(os.path.join(out, "pairs.tsv"))


class Mutators(unittest.TestCase):
    def test_table_row_backwards(self):
        ms = pf.table_mutators([
            {"kind": "member", "on": "Map", "foreign": "m.getOrDefault(k, d)", "froglet": "m.get(k, d)"},
            {"kind": "member", "on": "String", "foreign": "s.toUpperCase()", "froglet": "s.toUpper()"}])
        self.assertEqual([m.name for m in ms], ["table/member/Map/m.getOrDefault(k, d)",
                                                "table/member/String/s.toUpperCase()"])
        text = 'var n = counts.get(word, 0) + label.toUpper().length\nprint("a.toUpper()")\n'
        a, b, new = ms[0].sites(text)[0]
        self.assertEqual(new, "counts.getOrDefault(word, 0)")
        self.assertEqual(len(ms[1].sites(text)), 1)  # not inside the string literal

    def test_syntax_rules(self):
        by = {m.name: m for m in pf.SYNTAX}
        text = "fun f(a: Int): Int {\n    if (a > 0 && a < 3) {\n        return a\n    }\n    return 0\n}\n"
        self.assertEqual(by["syntax/fun-to-def"].sites(text)[0][2], "def f(")
        self.assertEqual(by["syntax/and-to-word"].sites(text)[0][2], " and ")
        self.assertEqual(by["syntax/if-without-brackets"].sites(text)[0][2], "    if a > 0 && a < 3 {")
        self.assertEqual(by["syntax/return-type-arrow"].sites(text)[0][2], "fun f(a: Int) -> Int {")

    def test_mutation_is_reproducible(self):
        import random
        a = pf.mutate(WORKING, pf.SYNTAX, random.Random("7/x/0"), 3)
        b = pf.mutate(WORKING, pf.SYNTAX, random.Random("7/x/0"), 3)
        self.assertEqual(a, b)
        self.assertTrue(1 <= len(a[1]) <= 3)


class Factory(unittest.TestCase):
    def test_end_to_end(self):
        with tempfile.TemporaryDirectory(prefix="pf-test-") as root:
            fx = Fixture(root)
            code, text = fx.run()
            self.assertEqual(code, 0, text)
            self.assertIn("left out: {'test-half': 1, 'forbidden': 1}", text)
            rows = rows_of(fx.out)
            origins = {r["origin"] for r in rows}
            self.assertEqual(origins, {"mutation", "half", "real"})
            for r in rows:
                d = os.path.join(fx.out, "files", r["id"])
                broken = open(os.path.join(d, "broken.flet")).read()
                fixed = open(os.path.join(d, "fixed.flet")).read()
                self.assertNotIn("secret", broken + fixed)  # nothing from the test half or the forbidden task
                faults = [k for k in ("def ", " and ", "getOrDefault") if k in broken]
                self.assertTrue(faults, r)
                self.assertEqual(r["label"], "easy" if faults == ["def "] else "hard", r)
            real = [r for r in rows if r["origin"] == "real"]
            self.assertEqual([r["source"] for r in real], ["box/p1"])
            half = [r for r in rows if r["origin"] == "half"]
            self.assertEqual(sorted(r["mutators"] for r in half), ["py2flet/without-bool-ops", "py2flet/without-bool-ops ;; py2flet/without-function", "py2flet/without-function"])
            self.assertEqual({r["first_code"] for r in half}, {"FLET1101", "FLET1103"})
            self.assertTrue(any("table/member/Map/m.getOrDefault(k, d)" in r["mutators"] for r in rows))
            self.assertEqual(len({r["id"] for r in rows}), len(rows))
            # the training file asks exactly what corrector_bench's diag arm asks
            lines = open(os.path.join(fx.out, "train.jsonl")).read().strip().split("\n")
            self.assertEqual(len(lines), len(rows))
            ex = json.loads(lines[0])
            lead = corrector_bench.system_for("v3")
            self.assertEqual(ex["messages"][:3], lead)
            d = os.path.join(fx.out, "files", ex["id"])
            broken = open(os.path.join(d, "broken.flet")).read()
            diags = corrector_bench.parse_diags(open(os.path.join(d, "diagnostic.txt")).read())
            self.assertEqual(ex["messages"][3]["content"], corrector_bench.build_prompt("diag", None, broken, diags, []))
            self.assertEqual(ex["messages"][4]["content"],
                             "```flet\n" + open(os.path.join(d, "fixed.flet")).read().rstrip("\n") + "\n```")
            # a second run gives the same pairs
            first = sorted(r["id"] for r in rows)
            fx.run()
            self.assertEqual(sorted(r["id"] for r in rows_of(fx.out)), first)


if __name__ == "__main__":
    unittest.main()
