"""Tests of the Rust grader, suites/rust-core/grade.py: each exit code, each "code:" line, a candidate with its own
`main`, warnings, the temporary folder, and plausible wrong answers to drawn tasks of the Rust twins.

    python3 -I -m unittest discover -s Tools/FrogletEvals/scripts -p "test_rust_grade.py"

Needs `rustc` on the PATH (skipped otherwise). No model.
"""

import contextlib
import importlib.util
import io
import os
import shutil
import sys
import tempfile
import unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import draw_suite  # noqa: E402

GRADER = os.path.join(draw_suite.SUITES, "rust-core", "grade.py")
FAMILIES = os.path.join(os.path.dirname(draw_suite.SCRIPTS), "blind", "families")
HAS_RUSTC = shutil.which("rustc") is not None


def load_grader():
    spec = importlib.util.spec_from_file_location("rust_core_grade", GRADER)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def write(path, text):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w", encoding="utf-8", newline="\n") as file:
        file.write(text)


SOLUTION = """fn twice(values: &[i64]) -> Vec<i64> {
    values.iter().map(|v| v * 2).collect()
}
"""

DRIVER = """fn main() {
    let values: Vec<i64> = vec![1, -2, 30];
    println!("{:?}", twice(&values));
    println!("{:?}", values);
}
"""


@unittest.skipUnless(HAS_RUSTC, "rustc is not on the PATH")
class GraderTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.grade = load_grader()
        cls.grade.TIME_LIMIT_SECONDS = 2

    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.task = os.path.join(self.temp.name, "task")
        write(os.path.join(self.task, "solution.rs"), SOLUTION)
        write(os.path.join(self.task, "driver.rs"), DRIVER)
        self.scratch = os.path.join(self.temp.name, "scratch")
        os.makedirs(self.scratch)
        self.saved_tempdir = tempfile.tempdir
        tempfile.tempdir = self.scratch

    def tearDown(self):
        tempfile.tempdir = self.saved_tempdir
        self.temp.cleanup()

    def judge(self, candidate, task=None):
        path = os.path.join(self.temp.name, "candidate.rs")
        write(path, candidate)
        out = io.StringIO()
        with contextlib.redirect_stdout(out):
            code = self.grade.main([path, task or self.task])
        self.assertEqual(os.listdir(self.scratch), [], "the temporary folder is left behind")
        return code, out.getvalue()

    def test_reference_passes(self):
        self.assertEqual(self.judge(SOLUTION), (0, ""))

    def test_candidate_with_its_own_main_passes_and_its_prints_are_not_compared(self):
        code, out = self.judge(SOLUTION + '\nfn main() {\n    println!("{:?}", twice(&[4]));\n}\n')
        self.assertEqual((code, out), (0, ""))
        code, out = self.judge(SOLUTION + "\npub fn main() {}\n")
        self.assertEqual((code, out), (0, ""))

    def test_warnings_do_not_fail(self):
        candidate = "use std::collections::HashMap;\n\nfn twice(values: &[i64]) -> Vec<i64> {\n" \
                    "    let mut unused = 3;\n    values.iter().map(|v| v * 2).collect()\n}\n\nfn helper() {}\n"
        self.assertEqual(self.judge(candidate), (0, ""))

    def test_borrow_error_gives_its_rustc_code_and_line(self):
        candidate = "fn twice(values: &[i64]) -> Vec<i64> {\n    let out: Vec<i64> = values.iter().map(|v| v * 2).collect();\n" \
                    "    let moved = out;\n    println!(\"{}\", out.len());\n    moved\n}\n"
        code, out = self.judge(candidate)
        self.assertEqual(code, 2)
        self.assertIn("code: E0382", out)
        self.assertIn("at line 4", out)
        self.assertNotIn(self.scratch, out)

    def test_syntax_error_has_no_rustc_code(self):
        code, out = self.judge("fn twice(values: &[i64]) -> Vec<i64> {\n    values.iter().map(|v| v * 2).collect(\n}\n")
        self.assertEqual(code, 2)
        self.assertIn("code: CompileError", out)

    def test_wrong_signature_fails_in_the_checks(self):
        code, out = self.judge("fn twice(values: Vec<i64>) -> Vec<i64> {\n    values.iter().map(|v| v * 2).collect()\n}\n")
        self.assertEqual(code, 2)
        self.assertIn("code: E0308", out)
        self.assertIn("in the code that checks your file", out)
        code, out = self.judge("fn double(values: &[i64]) -> Vec<i64> {\n    values.to_vec()\n}\n")
        self.assertEqual(code, 2)
        self.assertIn("code: E0425", out)

    def test_panic_is_code_panic_with_the_line(self):
        code, out = self.judge("fn twice(values: &[i64]) -> Vec<i64> {\n    let _ = values[10];\n    vec![]\n}\n")
        self.assertEqual(code, 3)
        self.assertIn("code: Panic", out)
        self.assertIn("at line 2", out)
        code, out = self.judge("fn twice(values: &[i64]) -> Vec<i64> {\n    values.iter().map(|v| v * i64::MAX).collect()\n}\n")
        self.assertEqual(code, 3, "overflow panics: the build keeps overflow checks")
        self.assertIn("code: Panic", out)

    def test_stack_overflow(self):
        candidate = "fn deep(n: u64) -> u64 {\n    let pad = [n; 64];\n    deep(n + 1) + pad[(n % 64) as usize]\n}\n\n" \
                    "fn twice(values: &[i64]) -> Vec<i64> {\n    deep(1);\n    values.to_vec()\n}\n"
        code, out = self.judge(candidate)
        self.assertEqual(code, 3)
        self.assertIn("code: StackOverflow", out)

    def test_loop_that_does_not_end(self):
        code, out = self.judge("fn twice(values: &[i64]) -> Vec<i64> {\n    loop {}\n}\n")
        self.assertEqual(code, 4)
        self.assertIn("stopped after", out)

    def test_wrong_result_names_the_check(self):
        code, out = self.judge("fn twice(values: &[i64]) -> Vec<i64> {\n    values.iter().map(|v| v + v + 1).collect()\n}\n")
        self.assertEqual(code, 1)
        self.assertIn("check 1 of 2", out)
        self.assertIn("expected: [2, -4, 60]", out)
        self.assertIn("got:      [3, -3, 61]", out)

    def test_main_that_exits_before_the_checks_is_a_wrong_result(self):
        code, _ = self.judge(SOLUTION + "\nfn main() {\n    std::process::exit(0);\n}\n")
        self.assertEqual(code, 1)

    def test_whole_program_without_driver(self):
        os.remove(os.path.join(self.task, "driver.rs"))
        write(os.path.join(self.task, "solution.rs"), 'fn main() {\n    println!("7");\n}\n')
        self.assertEqual(self.judge('fn main() {\n    let n = 3 + 4;\n    println!("{n}");\n}\n')[0], 0)
        self.assertEqual(self.judge('fn main() {\n    println!("8");\n}\n')[0], 1)

    def test_broken_reference_is_exit_70(self):
        write(os.path.join(self.task, "solution.rs"), "fn twice(\n")
        self.assertEqual(self.judge(SOLUTION)[0], 70)

    def test_line_numbers_are_the_candidates(self):
        program, lines = self.grade.compose("fn main() {}\nfn twice() {}\n", DRIVER)
        self.assertEqual(lines, 2)
        self.assertEqual(program.split("\n")[:2], ["fn frog_evals_candidate_main() {}", "fn twice() {}"])
        self.assertIn("fn frog_evals_checks() {", program)
        self.assertEqual(program.count("fn main("), 1)


@unittest.skipUnless(HAS_RUSTC, "rustc is not on the PATH")
class DrawnWrongAnswerTests(unittest.TestCase):
    """Plausible Rust mistakes against drawn twins: each fails for its reason, as wrong-*.rs files would."""

    @classmethod
    def setUpClass(cls):
        cls.grade = load_grader()
        cls.families = {family.id: family for family in draw_suite.load_families(FAMILIES) if family.rust_twin}

    def instance(self, family_id, **ids):
        family = self.families[family_id]
        params = next(p for p in family.combinations() if all(p[k]["id"] == v for k, v in ids.items()))
        folder = tempfile.mkdtemp(prefix="rust-twin-", dir=self.temp.name)
        for name, text in family.render(params)["rust"].items():
            write(os.path.join(folder, name), text)
        return folder

    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()

    def tearDown(self):
        self.temp.cleanup()

    def judge(self, candidate, task):
        path = os.path.join(self.temp.name, "candidate.rs")
        write(path, candidate)
        out = io.StringIO()
        with contextlib.redirect_stdout(out):
            code = self.grade.main([path, task])
        return code, out.getvalue()

    def test_euclidean_remainder_is_a_wrong_result(self):
        task = self.instance("values-arith", op="remainder", post="itself")
        self.assertEqual(self.judge("fn combine(a: i64, b: i64) -> i64 {\n    a.rem_euclid(b)\n}\n", task)[0], 1)

    def test_select_taking_the_vector_by_value_does_not_compile(self):
        task = self.instance("collections-select", keep="even", order="as-given")
        code, out = self.judge("fn select(values: Vec<i64>) -> Vec<i64> {\n"
                               "    values.into_iter().filter(|v| v % 2 == 0).collect()\n}\n", task)
        self.assertEqual(code, 2)
        self.assertIn("code: E0308", out)

    def test_select_sorting_the_input_is_refused_by_the_type(self):
        task = self.instance("collections-select", keep="even", order="ascending")
        code, out = self.judge("fn select(values: &[i64]) -> Vec<i64> {\n    values.sort();\n"
                               "    values.iter().cloned().filter(|v| v % 2 == 0).collect()\n}\n", task)
        self.assertEqual(code, 2)
        self.assertIn("code: E0596", out)

    def test_reshape_on_whitespace_runs_but_capitalize_by_bytes_is_wrong(self):
        task = self.instance("strings-words", op="capitalize", unit="each-word")
        candidate = ("fn reshape(text: &str) -> String {\n"
                     "    text.split(' ').map(|w| w[..1].to_uppercase() + &w[1..]).collect::<Vec<_>>().join(\" \")\n}\n")
        self.assertEqual(self.judge(candidate, task)[0], 1, "the rest of the word is not lowered")


if __name__ == "__main__":
    unittest.main()
