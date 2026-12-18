"""Tests of stored_failures_cases.py on a tiny made-up run, with a made-up compiler.

    py -I -m unittest discover -s Tools/FrogletEvals/scripts -p "test_stored_failures_cases.py"

No model and no Froglet compiler: the compiler is a Python file that prints a fixed message for a program that
holds the word `wrong`, and exits 0 otherwise; `run` prints what each `print(...)` line holds.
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
import stored_failures_cases  # noqa: E402

FAKE_FROG = """import re, sys
text = open(sys.argv[2], encoding="utf-8").read()
if sys.argv[1] == "run":
    for line in text.split("\\n"):
        printed = re.match(r'print\\("?(.*?)"?\\)$', line)
        if printed:
            print(printed.group(1))
    sys.exit(0)
if "wrong" in text:
    print("error FLET1214: Unknown type in " + sys.argv[2])
    sys.exit(1)
"""


def write(folder, files):
    for name, text in files.items():
        path = os.path.join(folder, name)
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "w", encoding="utf-8", newline="\n") as file:
            file.write(text)


def read(path):
    with open(path, encoding="utf-8", newline="") as file:
        return file.read()


def row(condition, task, outcome, codes, trial=1):
    return json.dumps({"condition": condition, "task": task, "trial": trial,
                       "rounds": [{"round": 1, "outcome": outcome, "codes": codes}]})


class StoredFailures(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.root = self.temp.name
        self.run = os.path.join(self.root, "run")
        self.suite = os.path.join(self.root, "suite")
        self.out = os.path.join(self.root, "cases")
        fake = os.path.join(self.root, "fake_frog.py")
        write(self.root, {"fake_frog.py": FAKE_FROG})
        self.frog = [sys.executable, "-I", fake]
        write(self.suite, {
            "tasks/a-one/prompt.md": "Print one.\n", "tasks/a-one/solution.flet": "print(1)\n",
            "tasks/b-two/prompt.md": "Give two.\n", "tasks/b-two/solution.flet": "fun two(): Int { return 2 }\n",
            "tasks/b-two/driver.flet": "print(two())\n",
        })
        write(self.run, {
            "results.jsonl": "\n".join([
                row("plain", "b-two", "compileError", ["FLET1214", "FLET1202"]),
                row("plain", "a-one", "compileError", ["FLET1214"]),
                row("plain", "a-one", "passed", [], trial=2),
                row("other", "a-one", "compileError", ["FLET1101"]),
                row("other", "b-two", "compileError", []),
                row("other", "c-gone", "compileError", ["FLET1101"]),
                row("late", "a-one", "compileError", ["FLET1101"]),
                row("fixed", "a-one", "compileError", ["FLET1101"]),
            ]) + "\n",
            "attempts/plain/b-two/t1-r1.flet": "wrong two\n",
            "attempts/plain/a-one/t1-r1.flet": "wrong one\n",
            "attempts/plain/a-one/t2-r1.flet": "print(1)\n",
            "attempts/other/a-one/t1-r1.flet": "wrong other\n",
            "attempts/other/b-two/t1-r1.flet": "wrong no code\n",
            "attempts/other/c-gone/t1-r1.flet": "wrong no task\n",
            "attempts/fixed/a-one/t1-r1.flet": "print(1)\n",
        })

    def tearDown(self):
        self.temp.cleanup()

    def test_cases_are_written_by_code_in_order(self):
        per_code, left_out = stored_failures_cases.write_cases(self.run, self.suite, self.frog, self.out)
        self.assertEqual(per_code, {"FLET1101": 1, "FLET1214": 2})
        self.assertEqual(left_out, {"no stored code": 1, "task not in the suite": 1, "no stored answer": 1,
                                    "compiles now": 1})
        self.assertEqual(sorted(name for name in os.listdir(self.out)),
                         ["FLET1101-01", "FLET1214-01", "FLET1214-02", "cases.tsv"])
        self.assertEqual(read(os.path.join(self.out, "cases.tsv")),
                         "case\tcondition\ttask\ttrial\tcode\n"
                         "FLET1101-01\tother\ta-one\t1\tFLET1101\n"
                         "FLET1214-01\tplain\ta-one\t1\tFLET1214\n"
                         "FLET1214-02\tplain\tb-two\t1\tFLET1214\n")

    def test_a_case_holds_what_q3_suite_reads(self):
        stored_failures_cases.write_cases(self.run, self.suite, self.frog, self.out)
        case = os.path.join(self.out, "FLET1214-02")
        self.assertEqual(read(os.path.join(case, "failing.flet")), "wrong two\n")
        self.assertEqual(read(os.path.join(case, "statement.md")), "Give two.\n")
        self.assertEqual(read(os.path.join(case, "driver.flet")), "print(two())\n")
        self.assertTrue(read(os.path.join(case, "today.txt")).startswith("error FLET1214: Unknown type in candidate.flet"))
        self.assertEqual(read(os.path.join(case, "today.txt")), read(os.path.join(case, "new.txt")))
        self.assertEqual(read(os.path.join(case, "expected.txt")), "two()\n")
        self.assertEqual(read(os.path.join(self.out, "FLET1214-01", "expected.txt")), "1\n")
        self.assertFalse(os.path.exists(os.path.join(self.out, "FLET1214-01", "driver.flet")))
        os.remove(os.path.join(self.out, "cases.tsv"))
        self.assertEqual([case_id for case_id, _, _ in q3_suite.load_cases(self.out)],
                         ["FLET1101-01", "FLET1214-01", "FLET1214-02"])

    def test_an_existing_folder_is_refused(self):
        os.makedirs(self.out)
        with self.assertRaises(stored_failures_cases.Refused):
            stored_failures_cases.write_cases(self.run, self.suite, self.frog, self.out)

    def test_only_codes_and_counts_are_printed(self):
        printed = io.StringIO()
        with contextlib.redirect_stdout(printed):
            status = stored_failures_cases.main(["--run", self.run, "--suite", self.suite, "--out", self.out,
                                                 "--frog", " ".join(f'"{part}"' for part in self.frog)])
        self.assertEqual(status, 0)
        self.assertNotIn("wrong", printed.getvalue())
        self.assertIn("FLET1214\t2", printed.getvalue())
        self.assertIn("3 cases written", printed.getvalue())


if __name__ == "__main__":
    unittest.main()
