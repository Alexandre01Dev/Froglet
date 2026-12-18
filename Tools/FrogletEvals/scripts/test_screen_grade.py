"""Tests of screen_grade.py with no frog and no browser: the parsing of checks.json, the composing of the project,
the refusals and the reading of the build's diagnostics.

Run: python3 -I -m unittest discover -s Tools/FrogletEvals/scripts -p "test_screen_grade.py"
"""

import io
import json
import os
import sys
import tempfile
import unittest
from contextlib import redirect_stdout

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import screen_grade  # noqa: E402
from screen_grade import Refused  # noqa: E402


class ParseChecksTests(unittest.TestCase):
    def test_a_list_of_every_kind(self):
        file_name, build, steps = screen_grade.parse_checks([
            {"click": "#more"}, {"input": "#name", "text": "Ada"}, {"key": "Enter"}, {"hover": "#tab"},
            {"text": "#count", "equals": "3"}, {"text": "#echo", "contains": "HE"},
            {"count": "li", "equals": 2}, {"exists": "#panel"}, {"visible": "#panel", "equals": False},
            {"style": "#card", "property": "display", "equals": "flex", "limit": 300}])
        self.assertIsNone(file_name)
        self.assertIsNone(build)
        self.assertEqual([s["kind"] for s in steps], ["click", "input", "key", "hover", "text", "text", "count",
                                                      "exists", "visible", "style"])

    def test_the_text_of_an_input_is_not_an_expectation(self):
        _, _, steps = screen_grade.parse_checks([{"input": "#field", "text": "hello"}])
        self.assertEqual(steps[0]["kind"], "input")

    def test_an_object_names_the_file_and_the_build(self):
        file_name, build, steps = screen_grade.parse_checks(
            {"file": "Badge.fletx", "build": "none", "checks": [{"exists": "#x"}]})
        self.assertEqual((file_name, build, len(steps)), ("Badge.fletx", "none", 1))

    def test_refusals(self):
        wrong = [
            [],
            {"checks": []},
            [{"click": "#a", "text": "#b", "equals": "c"}],
            [{"key": "Space"}],
            [{"input": "#a"}],
            [{"text": "#a"}],
            [{"text": "#a", "equals": "x", "contains": "y"}],
            [{"count": "li", "equals": "2"}],
            [{"count": "li", "equals": True}],
            [{"visible": "#a", "equals": "yes"}],
            [{"style": "#a", "equals": "flex"}],
            [{"exists": "#a", "limit": -1}],
            [{"nothing": "#a"}],
            {"file": "../app.fletx", "checks": [{"exists": "#a"}]},
            {"build": "make", "checks": [{"exists": "#a"}]},
        ]
        for data in wrong:
            with self.subTest(data=data):
                with self.assertRaises(Refused) as caught:
                    screen_grade.parse_checks(data)
                self.assertEqual(caught.exception.code, 64)

    def test_describe_says_what_is_expected(self):
        _, _, steps = screen_grade.parse_checks([{"text": "#likes", "equals": "Likes: 0"},
                                                  {"style": "#tab-1", "property": "font-weight", "equals": "700"}])
        self.assertEqual(screen_grade.describe(steps[0]), 'the text of #likes should equal "Likes: 0"')
        self.assertEqual(screen_grade.describe(steps[1]), 'the computed font-weight of #tab-1 should be "700"')

    def test_verdict_codes(self):
        text = {"kind": "text", "text": "#a", "equals": "x"}
        self.assertEqual(screen_grade.verdict(text, None), ("MissingElement", "no element matches #a"))
        self.assertEqual(screen_grade.verdict(text, "y"), ("WrongText", '"y"'))
        style = {"kind": "style", "style": "#a", "property": "color", "equals": "red"}
        self.assertEqual(screen_grade.verdict(style, "blue")[0], "WrongStyle")
        self.assertEqual(screen_grade.verdict({"kind": "count", "count": "li", "equals": 2}, 3)[0], "WrongCount")
        self.assertEqual(screen_grade.verdict({"kind": "visible", "visible": "#a", "equals": True}, False),
                         ("WrongVisibility", "hidden"))
        self.assertEqual(screen_grade.verdict({"kind": "exists", "exists": "#a"}, None)[0], "MissingElement")


class ComposeTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.task = os.path.join(self.tmp.name, "task")
        os.makedirs(os.path.join(self.task, "given", "parts"))
        self.write(os.path.join(self.task, "given", "app.moss"), "style card { padding: 4px }\n")
        self.write(os.path.join(self.task, "given", "parts", "Row.fletx"), "include std.dom;\n")
        self.project = os.path.join(self.tmp.name, "project")
        os.makedirs(self.project)

    def tearDown(self):
        self.tmp.cleanup()

    @staticmethod
    def write(path, text):
        with open(path, "w", encoding="utf-8") as f:
            f.write(text)

    def test_the_given_files_and_the_candidate(self):
        screen_grade.compose(self.task, 'include std.dom;\ninclude "app.moss" as s;\n', "app.fletx", self.project)
        found = sorted(os.path.relpath(os.path.join(d, n), self.project).replace(os.sep, "/")
                       for d, _, names in os.walk(self.project) for n in names)
        self.assertEqual(found, ["app.fletx", "app.moss", "parts/Row.fletx"])
        with open(os.path.join(self.project, "app.fletx"), encoding="utf-8") as f:
            self.assertIn('include "app.moss" as s;', f.read())

    def test_an_empty_candidate_is_refused(self):
        for text in ("", "  \n\t\n"):
            with self.assertRaises(Refused) as caught:
                screen_grade.compose(self.task, text, "app.fletx", self.project)
            self.assertEqual(caught.exception.code, 2)
            self.assertIn("empty", str(caught.exception))
        self.assertEqual(os.listdir(self.project), [])

    def test_a_file_outside_the_project_is_refused(self):
        outside = ['include "../secret.moss" as s;', 'include "/etc/passwd" as p;', "include '~/x.moss' as s;",
                   'include "other.moss" as s;', 'import "C:/x.fletx";']
        for line in outside:
            with self.subTest(line=line):
                with self.assertRaises(Refused) as caught:
                    screen_grade.compose(self.task, "include std.dom;\n" + line + "\n", "app.fletx", self.project)
                self.assertEqual(caught.exception.code, 2)
                self.assertIn("outside its project", str(caught.exception))
        self.assertEqual(os.listdir(self.project), [])

    def test_a_file_of_the_project_is_accepted(self):
        candidate = 'include "./app.moss" as s;\ninclude "parts/Row.fletx" as r;\ninclude std.dom;\n'
        self.assertEqual(screen_grade.outside_files(candidate, {"app.moss", "parts/Row.fletx", "app.fletx"}), [])

    def test_a_page_links_only_its_project(self):
        known = {"app.css", "app.html"}
        page = '<link rel="stylesheet" href="app.css"><a href="#top">top</a><img src="data:image/png;base64,AA">'
        self.assertEqual(screen_grade.outside_files(page, known, linked=True), [])
        page = ('<link rel="stylesheet" href="https://cdn.example.com/x.css"><script src="../x.js"></script>'
                '<div style="background: url(/etc/x.png)"></div>')
        self.assertEqual(screen_grade.outside_files(page, known, linked=True),
                         ["https://cdn.example.com/x.css", "../x.js", "/etc/x.png"])

    def test_a_moss_import_is_checked_too(self):
        self.assertEqual(screen_grade.outside_files('@import "../../base.moss"\n', {"app.moss"}),
                         ["../../base.moss"])


class DiagnosticsTests(unittest.TestCase):
    def test_codes_in_order_and_the_folder_removed(self):
        project = "/tmp/screen-grade-abc/project"
        output = (f"error FLET1922: The type of an attribute is not known here.\n   --> {project}/app.fletx:10:34\n"
                  "error FLET1202: Undefined name 's'.\n   --> app.fletx:10:34\n"
                  "error FLET1922: again\nerror LF1101: unknown property 'border-radius'\n"
                  "error FLETJS007: Function '$lambda:1': the member 'length'...\n"
                  "error: The web build failed: 4 errors\n")
        text, codes = screen_grade.diagnostics(output, project)
        self.assertEqual(codes, ["FLET1922", "FLET1202", "LF1101", "FLETJS007"])
        self.assertNotIn(project, text)
        self.assertIn("--> app.fletx:10:34", text)


class GradeRefusalTests(unittest.TestCase):
    """grade() refuses before it needs a frog or a browser."""

    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.task = os.path.join(self.tmp.name, "task")
        os.makedirs(os.path.join(self.task, "given"))
        with open(os.path.join(self.task, "given", "app.moss"), "w", encoding="utf-8") as f:
            f.write("style card { padding: 4px }\n")
        with open(os.path.join(self.task, "checks.json"), "w", encoding="utf-8") as f:
            json.dump([{"exists": "#x"}], f)
        self.candidate = os.path.join(self.tmp.name, "candidate.fletx")

    def tearDown(self):
        self.tmp.cleanup()

    def grade(self, text):
        with open(self.candidate, "w", encoding="utf-8") as f:
            f.write(text)
        before = set(os.listdir(tempfile.gettempdir()))
        out = io.StringIO()
        with redirect_stdout(out):
            code = screen_grade.main([self.candidate, self.task])
        left = {n for n in set(os.listdir(tempfile.gettempdir())) - before if n.startswith("screen-grade-")}
        self.assertEqual(left, set(), "the temporary folder is removed")
        return code, out.getvalue()

    def test_empty(self):
        code, out = self.grade("\n")
        self.assertEqual(code, 2)
        self.assertIn("code: Refused", out)
        self.assertIn("The file is empty", out)

    def test_outside(self):
        code, out = self.grade('include std.dom;\ninclude "../../../etc/app.moss" as s;\n')
        self.assertEqual(code, 2)
        self.assertIn("outside its project", out)

    def test_wrong_arguments(self):
        with redirect_stdout(io.StringIO()):
            self.assertEqual(screen_grade.main([self.candidate]), 64)
            self.assertEqual(screen_grade.main(["--build", "make", self.candidate, self.task]), 64)


if __name__ == "__main__":
    unittest.main()
