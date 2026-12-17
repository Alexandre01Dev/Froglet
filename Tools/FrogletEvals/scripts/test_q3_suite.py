"""Tests of q3_suite.py: the suites of trial Q3 written from a tiny made-up case folder.

    py -I -m unittest discover -s Tools/FrogletEvals/scripts -p "test_q3_suite.py"

No model and no Froglet compiler: `--check` is run on the agents machine (trials/q3/README.md).
"""

import contextlib
import io
import json
import os
import sys
import tempfile
import unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import q3_suite  # noqa: E402


def write(folder, files):
    for name, text in files.items():
        path = os.path.join(folder, name)
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "w", encoding="utf-8", newline="\n") as file:
            file.write(text)


def read(path):
    with open(path, encoding="utf-8", newline="") as file:
        return file.read()


TODAY = "error FLET1213: Undefined native method 'toUpperCase'.\n  --> candidate.flet:1:7\n"
NEW = "error FLET1213: String has no method 'toUpperCase'; Froglet's is 'toUpper()'.\n  --> candidate.flet:1:7\n"


def toy_cases(root):
    """Two cases: one whole program, one function with a driver."""
    cases = os.path.join(root, "cases")
    write(os.path.join(cases, "FLET1213-01"), {
        "statement.md": "Print `ADA`.\n",
        "solution.flet": "print(\"ada\".toUpper())\n",
        "failing.flet": "print(\"ada\".toUpperCase())\n",
        "today.txt": TODAY,
        "new.txt": NEW,
        "expected.txt": "ADA\n",
    })
    write(os.path.join(cases, "FLET1101-01"), {
        "statement.md": "Write `two()`, which returns 2.\n",
        "solution.flet": "fun two(): Int {\n    return 2\n}\n",
        "failing.flet": "fun two(): Int {\n    let mut n = 2\n    return n\n}\n",
        "driver.flet": "print(two())\n",
        "today.txt": "error FLET1101: Expected ';' or a line break between statements.\n",
        "new.txt": "error FLET1101: Froglet has no 'let mut': write 'var'.\n",
        "expected.txt": "2\n",
    })
    return cases


def quiet(function, *args):
    with contextlib.redirect_stdout(io.StringIO()), contextlib.redirect_stderr(io.StringIO()):
        return function(*args)


def files_of(folder):
    """{relative path: bytes} of every file under folder."""
    found = {}
    for here, _, names in os.walk(folder):
        for name in names:
            path = os.path.join(here, name)
            with open(path, "rb") as file:
                found[os.path.relpath(path, folder).replace(os.sep, "/")] = file.read()
    return found


class WriteSuites(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.root = self.temp.name
        self.cases = toy_cases(self.root)
        self.out = os.path.join(self.root, "out")
        self.assertEqual(quiet(q3_suite.main, ["--cases", self.cases, "--out", self.out]), 0)

    def tearDown(self):
        self.temp.cleanup()

    def test_two_suites_with_every_case(self):
        for arm in ("today", "new"):
            suite = os.path.join(self.out, arm)
            settings = json.loads(read(os.path.join(suite, "suite.json")))
            self.assertEqual(settings["name"], f"froglet-q3-{arm}")
            self.assertEqual(settings["grader"], "froglet")
            self.assertEqual(os.listdir(os.path.join(suite, "conditions")), ["bare.json"])
            self.assertEqual(sorted(os.listdir(os.path.join(suite, "tasks"))), ["flet1101-01", "flet1213-01"])

    def test_prompt_layout(self):
        prompt = read(os.path.join(self.out, "today", "tasks", "flet1213-01", "prompt.md"))
        statement = prompt.index("Print `ADA`.")
        program = prompt.index("```froglet\nprint(\"ada\".toUpperCase())\n```")
        message = prompt.index("```\n" + TODAY + "```")
        self.assertLess(statement, program)
        self.assertLess(program, message)
        self.assertTrue(prompt.endswith("Write the corrected program, whole.\n"))
        self.assertNotIn("toUpper()", prompt)

    def test_arms_differ_by_the_message_only(self):
        for task in ("flet1213-01", "flet1101-01"):
            case = "FLET1213-01" if task == "flet1213-01" else "FLET1101-01"
            today = read(os.path.join(self.out, "today", "tasks", task, "prompt.md"))
            new = read(os.path.join(self.out, "new", "tasks", task, "prompt.md"))
            today_message = read(os.path.join(self.cases, case, "today.txt"))
            new_message = read(os.path.join(self.cases, case, "new.txt"))
            self.assertIn(today_message, today)
            self.assertIn(new_message, new)
            self.assertEqual(today.replace(today_message, "<message>"), new.replace(new_message, "<message>"))
        today = files_of(os.path.join(self.out, "today"))
        new = files_of(os.path.join(self.out, "new"))
        self.assertEqual(sorted(today), sorted(new))
        differing = sorted(name for name in today if today[name] != new[name])
        self.assertEqual(differing, ["suite.json", "tasks/flet1101-01/prompt.md", "tasks/flet1213-01/prompt.md"])

    def test_solution_and_driver_copied(self):
        task = os.path.join(self.out, "new", "tasks", "flet1101-01")
        self.assertEqual(read(os.path.join(task, "solution.flet")), "fun two(): Int {\n    return 2\n}\n")
        self.assertEqual(read(os.path.join(task, "driver.flet")), "print(two())\n")
        self.assertFalse(os.path.exists(os.path.join(self.out, "new", "tasks", "flet1213-01", "driver.flet")))
        self.assertFalse(os.path.exists(os.path.join(task, "failing.flet")))

    def test_built_arm(self):
        built = os.path.join(self.root, "built")
        write(built, {"flet1213-01.txt": "candidate.flet:1:7 FLET1213 String has no method 'toUpperCase'.\n"
                                         "  write: print(\"ada\".toUpper())\n",
                      "flet1101-01.txt": "candidate.flet:2:9 FLET1101 Froglet has no 'let mut'.\n"})
        out = os.path.join(self.root, "out3")
        self.assertEqual(quiet(q3_suite.main, ["--cases", self.cases, "--out", out, "--built", built]), 0)
        self.assertEqual(json.loads(read(os.path.join(out, "q3.json")))["arms"], ["today", "new", "built"])
        prompt = read(os.path.join(out, "built", "tasks", "flet1213-01", "prompt.md"))
        self.assertIn("  write: print(\"ada\".toUpper())\n", prompt)
        self.assertNotIn("Undefined native method", prompt)
        self.assertEqual(files_of(os.path.join(out, "today")), files_of(os.path.join(self.out, "today")))
        self.assertEqual(sorted(os.listdir(os.path.join(out, "built", "tasks"))), ["flet1101-01", "flet1213-01"])

    def test_built_arm_needs_every_case(self):
        built = os.path.join(self.root, "built")
        write(built, {"flet1213-01.txt": "candidate.flet:1:7 FLET1213 x\n"})
        out = os.path.join(self.root, "out3")
        error = io.StringIO()
        with contextlib.redirect_stdout(io.StringIO()), contextlib.redirect_stderr(error):
            status = q3_suite.main(["--cases", self.cases, "--out", out, "--built", built])
        self.assertEqual(status, 2)
        self.assertIn("flet1101-01.txt", error.getvalue())
        self.assertFalse(os.path.exists(out))

    def test_existing_out_refused(self):
        before = files_of(self.out)
        error = io.StringIO()
        with contextlib.redirect_stdout(io.StringIO()), contextlib.redirect_stderr(error):
            status = q3_suite.main(["--cases", self.cases, "--out", self.out])
        self.assertEqual(status, 2)
        self.assertIn("already exists", error.getvalue())
        self.assertEqual(files_of(self.out), before)

    def test_deterministic(self):
        again = os.path.join(self.root, "again")
        self.assertEqual(quiet(q3_suite.main, ["--cases", self.cases, "--out", again]), 0)
        self.assertEqual(files_of(self.out), files_of(again))

    def test_lf_only(self):
        for name, data in files_of(self.out).items():
            self.assertNotIn(b"\r", data, name)


class Refusals(unittest.TestCase):
    def test_bad_case_name(self):
        with tempfile.TemporaryDirectory() as root:
            write(os.path.join(root, "cases", "toupper"), {"statement.md": "x\n"})
            with self.assertRaises(q3_suite.Refused):
                q3_suite.load_cases(os.path.join(root, "cases"))

    def test_missing_file(self):
        with tempfile.TemporaryDirectory() as root:
            cases = toy_cases(root)
            os.remove(os.path.join(cases, "FLET1213-01", "new.txt"))
            with self.assertRaises(q3_suite.Refused):
                q3_suite.load_cases(cases)

    def test_out_and_check_exclusive(self):
        self.assertEqual(quiet(q3_suite.main, ["--check", "--frog", "frog", "--out", "x"]), 2)
        self.assertEqual(quiet(q3_suite.main, []), 2)
        self.assertEqual(quiet(q3_suite.main, ["--check"]), 2)


class Helpers(unittest.TestCase):
    def test_composed_like_the_harness(self):
        self.assertEqual(q3_suite.composed("a\r\n\n", None), "a\n")
        self.assertEqual(q3_suite.composed("a\n", "print(1)\n"), "a\n\nprint(\"==== checks ====\")\nprint(1)\n")

    def test_checked_lines(self):
        self.assertEqual(q3_suite.checked_lines("x\n==== checks ====\n1 \n2\n\n", True), ["1", "2"])
        self.assertIsNone(q3_suite.checked_lines("x\n", True))
        self.assertEqual(q3_suite.checked_lines("1\n2\n", False), ["1", "2"])


if __name__ == "__main__":
    unittest.main()
