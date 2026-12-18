"""Tests of lookup_prompts.py: py -I -m unittest discover -s Tools/FrogletEvals/scripts -p "test_lookup_prompts.py"."""
import os
import shutil
import sys
import tempfile
import unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import lookup_prompts  # noqa: E402

INDEX = """# Froglet by keyword

One entry per word.

## !!
- `null-require`: Turn a nullable value into a non-null one

## list
- `list-basics`: Make a list and read it

## split
- `text-split`: Split a string on a separator

## split once
- `text-key-value`: Split "key=value" text at the first separator
- `text-split`: Split a string on a separator

## of
- `noise`: A two-letter word

## missing example
- `not-on-disk`: An example whose folder is absent
"""


class LookupPrompts(unittest.TestCase):
    def setUp(self):
        self.root = tempfile.mkdtemp()
        self.pack = os.path.join(self.root, "pack")
        self.usage = os.path.join(self.root, "usage")
        self.suite = os.path.join(self.root, "trial", "suite")
        os.makedirs(self.pack)
        with open(os.path.join(self.pack, "by-keyword.md"), "w", encoding="utf-8") as out:
            out.write(INDEX)
        for example, code in (("text-split", 'print("a b".words());'), ("text-key-value", "print(1);"),
                              ("list-basics", "print([1]);\r\n"), ("null-require", "print(2);"),
                              ("noise", "print(3);")):
            os.makedirs(os.path.join(self.usage, "tasks", example))
            with open(os.path.join(self.usage, "tasks", example, "solution.flet"), "w", encoding="utf-8",
                      newline="") as out:
                out.write(code)
        self.task("a", "Split once the line of text, then make a list.\n")
        self.task("b", "Add two numbers!! Nothing of note, no splitting.\n")
        self.task("c", "A missing example is named here.\n")

    def tearDown(self):
        shutil.rmtree(self.root)

    def task(self, name, statement):
        os.makedirs(os.path.join(self.suite, "tasks", name))
        with open(os.path.join(self.suite, "tasks", name, "prompt.md"), "w", encoding="utf-8", newline="") as out:
            out.write(statement)

    def prompt(self, name):
        with open(os.path.join(self.suite, "tasks", name, "prompt.md"), encoding="utf-8", newline="") as source:
            return source.read()

    def run_script(self, *more):
        return lookup_prompts.main(["--suite", self.suite, "--pack", self.pack, "--usage", self.usage, *more])

    def test_keywords_are_whole_words_with_a_letter_and_three_characters(self):
        keywords = lookup_prompts.read_keywords(os.path.join(self.pack, "by-keyword.md"))
        self.assertEqual(lookup_prompts.matched_keywords("Split once the line, then make a list.", keywords),
                         ["split once", "split", "list"])
        self.assertEqual(lookup_prompts.matched_keywords("Add two numbers!! Nothing of note, no splitting.",
                                                         keywords), [])

    def test_the_example_named_by_more_keywords_comes_first(self):
        keywords = lookup_prompts.read_keywords(os.path.join(self.pack, "by-keyword.md"))
        picked = lookup_prompts.pick_examples("Split once the line, then make a list.", keywords, 2)
        self.assertEqual([e for e, _, _ in picked], ["text-split", "text-key-value"])
        self.assertEqual(picked[0][2], ["split once", "split"])

    def test_examples_are_appended_once_with_their_code(self):
        self.assertEqual(self.run_script(), 0)
        a = self.prompt("a")
        self.assertTrue(a.startswith("Split once the line of text, then make a list.\n\n## Examples from the lookup"))
        self.assertIn('### text-split: Split a string on a separator\n\n```froglet\nprint("a b".words());\n```', a)
        self.assertIn("### list-basics: Make a list and read it\n\n```froglet\nprint([1]);\n```", a)
        self.assertNotIn("\r", a)
        self.assertEqual(self.prompt("b"), "Add two numbers!! Nothing of note, no splitting.\n")
        self.assertEqual(self.prompt("c"), "A missing example is named here.\n")
        self.assertEqual(self.run_script(), 2)  # a second pass would add them twice

    def test_limits(self):
        self.assertEqual(self.run_script("--max-examples", "1"), 0)
        self.assertEqual(self.prompt("a").count("### "), 1)

    def test_max_chars_keeps_the_first_example_that_fits(self):
        self.assertEqual(self.run_script("--max-chars", "260"), 0)
        self.assertEqual(self.prompt("a").count("### "), 1)

    def test_dry_run_writes_nothing(self):
        self.assertEqual(self.run_script("--dry-run"), 0)
        self.assertEqual(self.prompt("a"), "Split once the line of text, then make a list.\n")

    def test_a_suite_of_the_repository_is_refused(self):
        inside = os.path.join(self.root, "suites", "froglet-core")
        shutil.copytree(self.suite, inside)
        self.assertEqual(lookup_prompts.main(["--suite", inside, "--pack", self.pack, "--usage", self.usage]), 2)
        self.assertEqual(lookup_prompts.main(["--suite", self.suite, "--pack", self.root, "--usage", self.usage]), 2)


if __name__ == "__main__":
    unittest.main()
