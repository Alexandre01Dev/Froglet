"""Tests of sort_answers.py (step P1.1). They need no model and no network.

Run from the repository root:
    py -I -m unittest discover -s Tools/FrogletEvals/scripts -p "test_sort_answers.py"
"""

import json
import os
import sys
import tempfile
import unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import sort_answers  # noqa: E402
from sort_answers import classify, first_diagnostic, kind_of  # noqa: E402


class KindOfCode(unittest.TestCase):
    """One case per kind that section 4 and appendix A of DESIGN-AI-FIRST.md name by a code."""

    def test_pass(self):
        self.assertEqual(kind_of(None, True), "pass")
        self.assertEqual(kind_of("FLET1101", True), "pass")

    def test_no_diagnostic_is_its_own_kind(self):
        # An empty answer, a timeout, a crash of the grader: no code at all.
        self.assertEqual(kind_of(None, False), "none")
        self.assertEqual(kind_of("", False), "none")
        self.assertEqual(kind_of(None, False, "timeout"), "none")
        self.assertEqual(kind_of(None, False, "graderError"), "none")

    def test_wrong_result_needs_a_reader(self):
        # A wrong result has no code: a trap (C) or the model's mistake (I), decided by reading.
        self.assertEqual(kind_of(None, False, "wrongOutput"), "unclear")

    def test_a_spelling_field_default(self):
        self.assertEqual(kind_of("FLET1405", False), "A")  # T8

    def test_c_trap_substring(self):
        self.assertEqual(kind_of("FLET3002", False), "C")  # T3

    def test_d_own_construct(self):
        self.assertEqual(kind_of("FLET1258", False), "D")  # Result<T, E>

    def test_f_late_failures(self):
        for code in ("FLET2503", "FLET2502", "FLET2001", "FLET2005", "FLET2006"):  # T1, T5, T6, T7
            self.assertEqual(kind_of(code, False), "F", code)

    def test_code_that_depends_on_its_message_is_unclear(self):
        self.assertEqual(kind_of("FLET1213", False), "unclear")
        self.assertEqual(kind_of("FLET1202", False), "unclear")
        self.assertEqual(kind_of("FLET9999", False), "unclear")


class ClassifyWithMessage(unittest.TestCase):

    def test_a_from_message(self):
        self.assertEqual(classify("FLET1214", "Unknown type 'Boolean'.", False), "A")
        self.assertEqual(classify("FLET1213", "Undefined native property 'size'.", False), "A")
        self.assertEqual(classify("FLET1213", "Undefined native method 'toLowerCase'.", False), "A")
        self.assertEqual(classify("FLET1215", "Cannot assign a value of type 'List<Any>' to variable 'xs' "
                                              "of type 'List<Int>'.", False), "A")  # T8
        self.assertEqual(classify("FLET1103", "Expected IdentifierToken, found OpenParenthesisToken.", False), "A")

    def test_b_gap(self):
        self.assertEqual(classify("FLET1213", "Undefined native method 'split'.", False), "B")
        self.assertEqual(classify("FLET1224", "Operator '<' requires numeric operands, but found 'String' "
                                              "and 'String'.", False), "B")

    def test_d_own_construct_from_message(self):
        self.assertEqual(classify("FLET1217", "Function 'f' returns 'Future<Int>', but this expression is "
                                              "'Int'.", False), "D")
        self.assertEqual(classify("FLET1101", "'var' is a keyword and cannot name a record field.", False), "D")

    def test_message_does_not_override_code_rule(self):
        self.assertEqual(classify("FLET2503", "Type 'String' does not support indexing.", False), "F")

    def test_unknown_message_stays_unclear(self):
        self.assertEqual(classify("FLET1213", "Undefined native method 'frobnicate'.", False), "unclear")
        self.assertEqual(classify("FLET1214", "Unknown type 'Widget'.", False), "unclear")

    def test_error_in_the_checking_code_is_unclear(self):
        self.assertEqual(classify("FLET1204", "Undefined function 'streamOf'.", False, "compileError",
                                  in_driver=True), "unclear")

    def test_no_diagnostic(self):
        self.assertEqual(classify(None, None, False, "notAnswered"), "none")
        self.assertEqual(classify(None, None, True, "passed"), "pass")


class FirstDiagnostic(unittest.TestCase):

    def test_compile_error(self):
        text = ("The file does not compile (2 errors).\n\n"
                "FLET1214 at line 3, column 9: Unknown type 'Boolean'.\n    fun f(): Boolean {\n\n"
                "FLET1202 at line 5, column 1: Undefined name 'x'.\n")
        self.assertEqual(first_diagnostic(text), ("FLET1214", "Unknown type 'Boolean'.", 3, False))

    def test_run_time_error(self):
        text = ("The file compiles but fails when it runs: FLET2503 at line 21: "
                "Type 'String' does not support indexing.\n    if (text[0] == \"-\") {\n")
        self.assertEqual(first_diagnostic(text), ("FLET2503", "Type 'String' does not support indexing.", 21, False))

    def test_error_in_the_checking_code(self):
        text = ("The file does not compile (9 errors).\n\n"
                "FLET1204 in the code that checks your file: Undefined function 'streamOf'.\n")
        self.assertEqual(first_diagnostic(text), ("FLET1204", "Undefined function 'streamOf'.", None, True))

    def test_wrong_result_and_empty(self):
        self.assertEqual(first_diagnostic("The file compiles and runs, but line 1 of what it prints is wrong.\n"),
                         (None, None, None, False))
        self.assertEqual(first_diagnostic(""), (None, None, None, False))
        self.assertEqual(first_diagnostic(None), (None, None, None, False))


def _record(suite, model, condition, task, outcome, codes, input_tokens=1000, output_tokens=100):
    return {"suite": suite, "model": model, "condition": condition, "task": task, "category": task.split("-")[0],
            "trial": 1, "rounds": [{"round": 1, "outcome": outcome, "codes": codes,
                                     "inputTokens": input_tokens, "outputTokens": output_tokens}]}


class WholeRun(unittest.TestCase):
    """A small evals-out folder: every answer found is counted once, none dropped."""

    def setUp(self):
        self.dir = tempfile.TemporaryDirectory()
        root = self.dir.name
        run = os.path.join(root, "20261216-test", "froglet")
        records = [
            _record("froglet-core", "m", "bare", "basics-a", "compileError", ["FLET1101"], 1000),
            _record("froglet-core", "m", "bare", "basics-b", "compileError", ["FLET1101"], 1010),
            _record("froglet-core", "m", "skill", "basics-a", "passed", [], 2400),
            _record("froglet-core", "m", "skill", "basics-b", "runtimeError", ["FLET2503"], 2410),
            _record("froglet-core", "m", "kotlin-diff", "basics-a", "compileError", ["FLET1214"], 1550),
            _record("froglet-core", "m", "kotlin-diff", "basics-b", "wrongOutput", [], 1560),
            _record("froglet-core", "m", "skill-check", "basics-a", "notAnswered", [], 0, 0),
            _record("froglet-core", "reference", "skill", "basics-a", "passed", []),
            _record("python-core", "m", "bare", "basics-a", "passed", []),
        ]
        records[6]["rounds"] = []  # no round stored at all: an attempt nobody answered
        os.makedirs(run)
        with open(os.path.join(run, "results.jsonl"), "w", encoding="utf-8") as out:
            for record in records:
                out.write(json.dumps(record) + "\n")
        self._feedback(run, "skill", "basics-b",
                       "The file compiles but fails when it runs: FLET2503 at line 2: "
                       "Type 'String' does not support indexing.\n")
        self._feedback(run, "kotlin-diff", "basics-a",
                       "The file does not compile (1 error).\n\nFLET1214 at line 1, column 10: Unknown type 'Boolean'.\n")
        self._feedback(run, "kotlin-diff", "basics-b",
                       "The file compiles and runs, but line 1 of what it prints is wrong.\n")
        exam = os.path.join(root, "20261216-exam", "m")
        os.makedirs(exam)
        with open(os.path.join(exam, "results.jsonl"), "w", encoding="utf-8") as out:
            out.write(json.dumps(_record("froglet-exam", "m", "skill", "x-y", "runtimeError", ["FLET2503"])) + "\n")
            out.write(json.dumps(_record("froglet-exam", "m", "skill", "x-z", "passed", [])) + "\n")
        self.root = root

    def tearDown(self):
        self.dir.cleanup()

    @staticmethod
    def _feedback(run, condition, task, text):
        folder = os.path.join(run, "attempts", condition, task)
        os.makedirs(folder, exist_ok=True)
        with open(os.path.join(folder, "t1-r1.feedback.txt"), "w", encoding="utf-8") as out:
            out.write(text)

    def test_counts_add_up(self):
        result = sort_answers.sort_run_folders(self.root, manual={})
        answers = result["answers"]
        self.assertEqual(len(answers), 7)  # reference and Python left out, exam apart
        self.assertEqual(len(result["exam"]), 2)
        kinds = {(a["condition"], a["task"]): a["kind"] for a in answers}
        self.assertEqual(kinds[("skill", "basics-a")], "pass")
        self.assertEqual(kinds[("skill", "basics-b")], "F")
        self.assertEqual(kinds[("kotlin-diff", "basics-a")], "A")
        self.assertEqual(kinds[("kotlin-diff", "basics-b")], "unclear")
        self.assertEqual(kinds[("skill-check", "basics-a")], "none")
        self.assertEqual(sum(1 for a in answers if a["condition"] == "bare"), 2)
        self.assertEqual([a["kind"] for a in result["exam"]], ["F", "pass"])

    def test_manual_decision_applies(self):
        key = "20261216-test/froglet|kotlin-diff|basics-b|1"
        result = sort_answers.sort_run_folders(self.root, manual={key: ("C", "0..n excludes n")})
        kinds = {(a["condition"], a["task"]): (a["kind"], a["sorted_by"]) for a in result["answers"]}
        self.assertEqual(kinds[("kotlin-diff", "basics-b")], ("C", "hand"))

    def test_exclude_suite(self):
        result = sort_answers.sort_run_folders(self.root, manual={}, exclude_suites={"froglet-exam"})
        self.assertEqual(result["exam"], [])

    def test_text_tokens_from_bare(self):
        result = sort_answers.sort_run_folders(self.root, manual={})
        texts = sort_answers.estimate_text_tokens(result["answers"], result["python"])
        self.assertEqual(texts[("m", "skill")], 1400)
        self.assertEqual(texts[("m", "kotlin-diff")], 550)
        self.assertEqual(texts[("m", "bare")], 0)

    def test_report_shows_the_sum(self):
        result = sort_answers.sort_run_folders(self.root, manual={})
        with tempfile.TemporaryDirectory() as out:
            report = os.path.join(out, "r.md")
            unclear = os.path.join(out, "u.jsonl")
            sort_answers.write_outputs(result, report, unclear)
            with open(report, encoding="utf-8") as f:
                text = f.read()
            self.assertIn("Answers found: 7", text)
            with open(unclear, encoding="utf-8") as f:
                lines = [json.loads(line) for line in f]
            self.assertEqual([(u["condition"], u["task"]) for u in lines], [("kotlin-diff", "basics-b")])


if __name__ == "__main__":
    unittest.main()
