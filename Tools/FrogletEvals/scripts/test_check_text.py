"""Tests of check_text.py. Run: py -I -m unittest discover -s Tools/FrogletEvals/scripts -p "test_check_text.py"."""

import io
import os
import sys
import tempfile
import unittest
from contextlib import redirect_stdout

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import check_text  # noqa: E402


class CheckTextTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        root = self.tmp.name
        self.repo = root
        self.tasks = os.path.join(root, "tasks")
        os.makedirs(os.path.join(self.tasks, "text-substring"))
        os.makedirs(os.path.join(self.tasks, "record-with"))
        os.makedirs(os.path.join(root, "Docs", "froglet"))
        with open(os.path.join(root, "Docs", "froglet", "fletx.md"), "w", encoding="utf-8") as f:
            f.write("# fletx\n\n## Styles: MOSS\n\nclass, not className\n")
        self.text = os.path.join(root, "text")
        os.makedirs(self.text)

    def tearDown(self):
        self.tmp.cleanup()

    def write(self, name, body):
        path = os.path.join(self.text, name)
        with open(path, "w", encoding="utf-8") as f:
            f.write(body)
        return path

    def check(self, path):
        return check_text.check_file(path, self.tasks, self.repo)

    def test_tagged_rule_line_naming_a_task_passes(self):
        path = self.write("rules.md", "# Rules\n\n- `substring(start, length)` takes a length. <!-- ex: text-substring -->\n")
        self.assertEqual(self.check(path), [])

    def test_untagged_rule_line_fails_with_file_and_line(self):
        path = self.write("rules.md", "# Rules\n\nProse is free.\n\n- A rule with no tag.\n")
        errors = self.check(path)
        self.assertEqual(len(errors), 1)
        self.assertIn("rules.md:5:", errors[0])
        self.assertIn("no tag", errors[0])

    def test_tag_naming_no_task_fails(self):
        path = self.write("rules.md", "- A rule. <!-- ex: text-no-such-task -->\n")
        errors = self.check(path)
        self.assertEqual(len(errors), 1)
        self.assertIn("rules.md:1:", errors[0])
        self.assertIn("text-no-such-task", errors[0])

    def test_numbered_list_item_is_a_rule_line(self):
        path = self.write("rules.md", "1. A numbered rule.\n")
        self.assertEqual(len(self.check(path)), 1)

    def test_code_block_lines_are_not_rule_lines(self):
        path = self.write("ex.md", "```froglet\n- 1\n```\n")
        self.assertEqual(self.check(path), [])

    def test_lines_naming_another_language_fail(self):
        for word in ["Kotlin", "Python", "JavaScript", "TypeScript", "Swift", "Rust", "Java", "C#", "React", "JSX",
                     "Tailwind", "python"]:
            path = self.write("rules.md", "As in %s.\n" % word)
            errors = self.check(path)
            self.assertEqual(len(errors), 1, word)
            self.assertIn("rules.md:1:", errors[0])

    def test_language_inside_a_code_block_fails_too(self):
        path = self.write("ex.md", "```froglet\n// unlike Kotlin\n```\n")
        self.assertEqual(len(self.check(path)), 1)

    def test_words_that_only_contain_a_language_name_pass(self):
        path = self.write("rules.md", "Trust the rustic javascripty text. <!-- nothing -->\n")
        self.assertEqual(self.check(path), [])

    def test_doc_tag_in_interfaces_passes_when_file_and_heading_exist(self):
        path = self.write("interfaces.md", "- `class`, never `className`. <!-- doc: Docs/froglet/fletx.md#Styles: MOSS -->\n")
        self.assertEqual(self.check(path), [])

    def test_doc_tag_with_a_line_number(self):
        path = self.write("interfaces.md", "- A rule. <!-- doc: Docs/froglet/fletx.md#3 -->\n- B. <!-- doc: Docs/froglet/fletx.md#99 -->\n")
        errors = self.check(path)
        self.assertEqual(len(errors), 1)
        self.assertIn("interfaces.md:2:", errors[0])

    def test_doc_tag_naming_a_missing_file_fails(self):
        path = self.write("interfaces.md", "- A rule. <!-- doc: Docs/froglet/nothing.md -->\n")
        self.assertEqual(len(self.check(path)), 1)

    def test_doc_tag_naming_a_missing_heading_fails(self):
        path = self.write("interfaces.md", "- A rule. <!-- doc: Docs/froglet/fletx.md#No such heading -->\n")
        self.assertEqual(len(self.check(path)), 1)

    def test_doc_tag_outside_interfaces_fails(self):
        path = self.write("rules.md", "- A rule. <!-- doc: Docs/froglet/fletx.md -->\n")
        errors = self.check(path)
        self.assertEqual(len(errors), 1)
        self.assertIn("interfaces.md", errors[0])

    def test_a_text_of_150_lines_or_more_fails(self):
        path = self.write("long.md", "line\n" * 150)
        errors = self.check(path)
        self.assertEqual(len(errors), 1)
        self.assertIn("150", errors[0])

    def test_main_exits_1_on_an_error_and_0_when_clean(self):
        bad = self.write("bad.md", "- untagged\n")
        good = self.write("good.md", "- tagged <!-- ex: record-with -->\n")
        out = io.StringIO()
        with redirect_stdout(out):
            self.assertEqual(check_text.main([bad, "--tasks-dir", self.tasks, "--repo-root", self.repo]), 1)
            self.assertEqual(check_text.main([good, "--tasks-dir", self.tasks, "--repo-root", self.repo]), 0)
        self.assertIn("bad.md:1:", out.getvalue())

    def test_write_contexts_copies_the_two_texts_without_tags(self):
        self.write("froglet-rules.md", "# Rules\n\n- A rule. <!-- ex: record-with -->\n")
        self.write("froglet-examples.md", "- An example. <!-- ex: text-substring -->\n\n```froglet\nprint(1)\n```\n")
        context = os.path.join(self.repo, "context")
        out = io.StringIO()
        with redirect_stdout(out):
            code = check_text.main(["--write-contexts", "--text-dir", self.text, "--context-dir", context,
                                    "--tasks-dir", self.tasks, "--repo-root", self.repo])
        self.assertEqual(code, 0)
        with open(os.path.join(context, "froglet-rules.md"), encoding="utf-8") as f:
            self.assertEqual(f.read(), "# Rules\n\n- A rule.\n")
        with open(os.path.join(context, "froglet-examples.md"), encoding="utf-8") as f:
            self.assertEqual(f.read(), "- An example.\n\n```froglet\nprint(1)\n```\n")

    def test_write_contexts_writes_nothing_when_a_text_fails(self):
        self.write("froglet-rules.md", "- untagged\n")
        self.write("froglet-examples.md", "- An example. <!-- ex: text-substring -->\n")
        context = os.path.join(self.repo, "context")
        with redirect_stdout(io.StringIO()):
            code = check_text.main(["--write-contexts", "--text-dir", self.text, "--context-dir", context,
                                    "--tasks-dir", self.tasks, "--repo-root", self.repo])
        self.assertEqual(code, 1)
        self.assertFalse(os.path.exists(context))


if __name__ == "__main__":
    unittest.main()
