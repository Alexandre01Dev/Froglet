"""Tests of failure_shapes.py on made-up cases.

    py -I -m unittest discover -s Tools/FrogletEvals/scripts -p "test_failure_shapes.py"

No model and no Froglet compiler.
"""

import contextlib
import io
import os
import sys
import tempfile
import unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import failure_shapes  # noqa: E402


def write(folder, files):
    for name, text in files.items():
        path = os.path.join(folder, name)
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "w", encoding="utf-8", newline="\n") as file:
            file.write(text)


def today(line, column):
    return f"error FLET0000: something about 'secretName'.\n  --> candidate.flet:{line}:{column}\n"


class Shape(unittest.TestCase):
    def test_names_and_literals_are_replaced_and_words_kept(self):
        self.assertEqual(failure_shapes.shape('var total: Integer = parseInt("42") + 3.5 // the sum'),
                         "var ID : Integer = parseInt ( STR ) + NUM")
        self.assertEqual(failure_shapes.shape("import math.PI"), "import math . ID")

    def test_the_column_is_marked_before_its_token(self):
        self.assertEqual(failure_shapes.shape("for (i in 0 until count) {", 12), "for ( ID in NUM << until ID ) {")
        self.assertEqual(failure_shapes.shape("for (i in 0 until count) {", 13), "for ( ID in NUM << until ID ) {")
        self.assertEqual(failure_shapes.shape("val x = 1", 1), "<< val ID = NUM")
        self.assertEqual(failure_shapes.shape("val x = 1", 40), "val ID = NUM <<")

    def test_an_unclosed_string_is_still_a_string(self):
        self.assertEqual(failure_shapes.shape('print("half'), "print ( STR")


class Counts(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.cases = self.temp.name
        write(self.cases, {
            "FLET1302-01/failing.flet": "import math.PI\nprint(PI)\n", "FLET1302-01/today.txt": today(1, 1),
            "FLET1302-02/failing.flet": "\nimport math.floor\n", "FLET1302-02/today.txt": today(2, 1),
            "FLET1302-03/failing.flet": "from secretModule import thing\n", "FLET1302-03/today.txt": today(1, 1),
            "FLET1101-01/failing.flet": "fun f() {\n    let mut secretCount = 0\n}\n",
            "FLET1101-01/today.txt": today(2, 9),
            "FLET1101-02/failing.flet": "print(1)\n", "FLET1101-02/today.txt": "error: Compilation failed\n",
            "FLET1101-03/failing.flet": "print(1)\n", "FLET1101-03/today.txt": today(9, 1),
            "cases.tsv": "case\tcondition\n",
        })

    def tearDown(self):
        self.temp.cleanup()

    def test_shapes_are_counted_per_code(self):
        counts, unplaced = failure_shapes.count_shapes(self.cases)
        self.assertEqual(counts, {"FLET1302": {"<< import math . ID": 2, "<< from ID import ID": 1},
                                  "FLET1101": {"let << mut ID = NUM": 1}})
        self.assertEqual(unplaced, 2)

    def test_codes_and_context(self):
        counts, _ = failure_shapes.count_shapes(self.cases, {"FLET1101"}, context=True)
        self.assertEqual(counts, {"FLET1101": {"let << mut ID = NUM   |   fun ID ( ) {": 1}})

    def test_nothing_of_the_answer_is_printed(self):
        printed = io.StringIO()
        with contextlib.redirect_stdout(printed):
            status = failure_shapes.main(["--cases", self.cases])
        self.assertEqual(status, 0)
        self.assertNotIn("secret", printed.getvalue())
        self.assertIn("FLET1302: 3 cases, 2 shapes", printed.getvalue())
        self.assertIn("  2  << import math . ID", printed.getvalue())
        self.assertIn("2 cases with no position in the answer", printed.getvalue())

    def test_a_missing_folder_is_refused(self):
        with self.assertRaises(failure_shapes.Refused):
            failure_shapes.count_shapes(os.path.join(self.cases, "nowhere"))


if __name__ == "__main__":
    unittest.main()
