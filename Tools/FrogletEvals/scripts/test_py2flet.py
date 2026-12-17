"""Tests of py2flet.py on small Python files written here (no stored answer, no model).

    python3 -I -m unittest discover -s Tools/FrogletEvals/scripts -p "test_py2flet.py"

The translations are compared with the expected Froglet text. When the Froglet-written frog is on the machine
(`FROG`, default /tmp/natfrog/frog-2ccbf159) each full translation must also pass `frog check`, and each
half-translation must fail it; without it those checks are skipped.
"""

import os
import subprocess
import sys
import tempfile
import unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import py2flet  # noqa: E402

FROG = os.environ.get("FROG", "/tmp/natfrog/frog-2ccbf159")

TYPED = '''def gcd(a: int, b: int) -> int:
    while b != 0:
        a, b = b, a % b
    return a


def shout(words: list[str], loud: bool) -> str:
    out = []
    for w in words:
        if loud and len(w) > 0:
            out.append(w.upper())
        else:
            out.append(w)
    return " ".join(out)
'''

UNTYPED = '''def keep(values):
    return [v for v in values if v > 2]


def first(text):
    return text[:1] + text[-1]
'''
UNTYPED_DRIVER = '''print(keep([1, 2, 3, 4]))
print(first("frog"))
'''

CLASS = '''class Account:
    def __init__(self, owner):
        self.owner = owner
        self.balance = 0

    def deposit(self, amount):
        self.balance += amount
        return self.balance
'''
CLASS_DRIVER = '''a = Account("Ada")
print(a.deposit(5))
'''


def check(text):
    """(exit code, output) of frog check on the text, or None without a frog."""
    if not os.path.isfile(FROG):
        return None
    with tempfile.TemporaryDirectory(prefix="py2flet-test-") as d:
        p = os.path.join(d, "t.flet")
        with open(p, "w", encoding="utf-8") as f:
            f.write(text)
        r = subprocess.run([FROG, "check", "--format", "agent-line", "t.flet"], cwd=d, capture_output=True,
                           text=True, env=dict(os.environ, HOME=d), timeout=60)
        return r.returncode, r.stdout + r.stderr


def observed(src, driver):
    with tempfile.TemporaryDirectory(prefix="py2flet-test-") as d:
        s, dr = os.path.join(d, "s.py"), os.path.join(d, "d.py")
        with open(s, "w") as f:
            f.write(src)
        with open(dr, "w") as f:
            f.write(driver)
        return py2flet.observe(s, dr)


class Translate(unittest.TestCase):
    def test_annotated_source(self):
        text, refused, used = py2flet.translate(TYPED)
        self.assertEqual(refused, [])
        self.assertIn("fun gcd(a: Int, b: Int): Int {", text)
        self.assertIn("    while (b != 0) {", text)
        self.assertIn("        var pyT1 = b", text)
        self.assertIn("        var pyT2 = pyMod(a, b)", text)
        self.assertIn("fun pyMod(a: Int, b: Int): Int {", text)
        self.assertIn("    List<String> out = []", text)
        self.assertIn("        if (loud && w.length > 0) {", text)
        self.assertIn("            out.add(w.toUpper())", text)
        self.assertIn('    return out.join(" ")', text)
        self.assertTrue({"function", "tuple-assign", "bool-ops", "len", "str-method", "join"} <= used)
        r = check(text)
        if r is not None:
            self.assertEqual(r[0], 0, r[1])

    def test_types_by_observation(self):
        obs = observed(UNTYPED, UNTYPED_DRIVER)
        self.assertEqual(obs["codes"]["keep@1"]["args"]["values"], ("List", ("Int",)))
        text, refused, _ = py2flet.translate(UNTYPED, obs)
        self.assertEqual(refused, [])
        self.assertIn("fun keep(values: List<Int>): List<Int> {", text)
        self.assertIn("    List<Int> pyList1 = []", text)
        self.assertIn("    for (v in values) {", text)
        self.assertIn("    return pySlice(text, 0, 1) + pyCharAt(text, -1)", text)
        r = check(text)
        if r is not None:
            self.assertEqual(r[0], 0, r[1])

    def test_untyped_without_driver_is_refused(self):
        text, refused, _ = py2flet.translate(UNTYPED)
        self.assertIsNone(text)
        self.assertIn(("untyped-parameter", 1), refused)

    def test_class(self):
        text, refused, _ = py2flet.translate(CLASS, observed(CLASS, CLASS_DRIVER))
        self.assertEqual(refused, [])
        self.assertIn("class Account {\n    var owner: String\n    var balance: Int\n", text)
        self.assertIn("    init(owner: String) {\n        this.owner = owner", text)
        self.assertIn("        this.balance += amount", text)
        r = check(text)
        if r is not None:
            self.assertEqual(r[0], 0, r[1])

    def test_unknown_construct_is_refused_by_name_and_line(self):
        src = "def f(xs: list[int]) -> int:\n    with open('x') as h:\n        pass\n    return 0\n"
        text, refused, _ = py2flet.translate(src)
        self.assertIsNone(text)
        self.assertEqual(refused[0], ("statement-with", 2))

    def test_without_leaves_the_python_form(self):
        full, _, used = py2flet.translate(TYPED)
        for rule, form in (("bool-ops", "if (loud and w.length > 0) {"), ("function", "def gcd(a: Int, b: Int) -> Int {"),
                           ("len", "len(w) > 0"), ("str-method", "w.upper()"), ("join", '" ".join(out)'),
                           ("block", "while b != 0 {"), ("typed-decl", "var out = []")):
            half, refused, _ = py2flet.translate(TYPED, without=[rule])
            self.assertEqual(refused, [])
            self.assertIn(form, half, rule)
            self.assertNotEqual(half, full, rule)
            r = check(half)
            if r is not None and rule not in ("len", "typed-decl"):  # frog accepts these: no pair
                self.assertNotEqual(r[0], 0, rule)

    def test_unknown_rule_is_an_error(self):
        with self.assertRaises(ValueError):
            py2flet.translate(TYPED, without=["no-such-rule"])

    def test_every_rule_is_described(self):
        self.assertGreaterEqual(len(py2flet.RULES), 30)
        for name, text in py2flet.RULES.items():
            self.assertRegex(name, r"^[a-z-]+$")
            self.assertTrue(text)


if __name__ == "__main__":
    unittest.main()
