"""Tests of build_pack.py. Run: py -I -m unittest discover -s Tools/FrogletEvals/scripts -p "test_build_pack.py"."""

import io
import os
import sys
import tempfile
import unittest
from contextlib import redirect_stdout

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import build_pack  # noqa: E402

STD_FLETI = """module std;

/// Writes values to the host output separated by spaces.
/// Real-time: safe. Allocation: possible.
native fun print(values?: Any...): Void;

/// Mutable ordered collection.
native type List {

    /// Appends a value to this List.
    /// @param value Value to append.
    /// Real-time: unsafe. Allocation: possible.
    native fun add(value: Any): Void;

    /// Returns the number of values in this List.
    /// Real-time: safe. Allocation: none.
    /// Writable: no.
    native property length: Int;
}
"""

MATH_FLET = """/// The square root of x.
///
///     var r = sqrt(4.0)
export fun sqrt(x: Float): Float { return x; }

/// How a value is rounded.
export enum Rounding { Up, Down }

fun hidden(): Int { return 1; }
"""

CATALOG = '''namespace Froglet.Packages;
public static class FrogDiagnosticCatalog
{
    private static class Families
    {
        public const string Types = "Names and types";
    }

    private const string Header = "var xs = [1];\\n";

    private static IEnumerable<FrogDiagnosticExplanation> Entries()
    {
        yield return Compile("FLET1213", Families.Types,
            "A member is used that the type " +
            "does not have.",
            "Use a member the type has.",
            Header + "xs.push(2);\\n",
            Header + "xs.add(2);\\n");
        yield return Compile("FLET1999", Families.Types, "Built.", "Fix it.", Helper("a"), Helper("b"));
    }
}
'''

CODES = 'internal static class FrogDiagnosticCodes { public static readonly string[] All = [ "FLET1202", "FLET1213", "FLET1999" ]; }\n'

SURFACE = "\t".join(["function", "0", "std.json", "parse", "std.json.parse", "1", "1", "0", "1", "\\N", "0", "None",
                     "1", "Json", "0", "0", "1", "text", "String", "0", "0"]) + "\n"


class BuildPackTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.repo = self.tmp.name
        self.tasks = os.path.join(self.repo, "Tools", "FrogletEvals", "suites", "froglet-usage", "tasks")
        self.out = os.path.join(self.repo, "Tools", "FrogletEvals", "pack")
        self.task("list-add", "Add to a list",
                  "List<Int> xs = [1]\nxs.add(2)\nprint(xs.length, xs[1])\n", None, "2 2",
                  "Not: `xs.push(2)` is refused (FLET1213).\n\nKeywords: append, add, push\n")
        self.task("math-sqrt", "Take a square root",
                  "include std.math as math\n\nfun root(x: Float): Float {\n    return math.sqrt(x)\n}\n",
                  "print(root(4.0))\n", "2",
                  "Keywords: sqrt, square root\n")
        self.task("text-pairs", "Iterate a map's keys and values",
                  "var m = {a: 1}\nfor (k in m) {\n    print(k, m[k])\n}\n", None, "a 1",
                  "Not: `count` is undefined (FLET1202).\n\nKeywords: for (k, v in map), entries\n")
        self.write("Bundled/std.core/project.pad", "project std.core {\n    modules       std\n}\n")
        self.write("Bundled/std.core/interfaces/std.fleti", STD_FLETI)
        self.write("Bundled/std.math/project.pad",
                   'project std.math {\n    description = "Square roots"\n    tiers         vm\n    modules       std.math\n}\n')
        self.write("Bundled/std.math/math.flet", MATH_FLET)
        self.write("Bundled/std.json/project.pad", "project std.json {\n    modules       std.json\n}\n")
        self.write("Froglet.Packages/FrogDiagnosticCatalog.cs", CATALOG)
        self.write("Froglet.Packages/FrogDiagnosticCodes.cs", CODES)
        self.write("Tools/Ccmel/host-surface.txt", SURFACE)

    def tearDown(self):
        self.tmp.cleanup()

    def write(self, relative, text):
        path = os.path.join(self.repo, *relative.split("/"))
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "w", encoding="utf-8", newline="\n") as handle:
            handle.write(text)
        return path

    def task(self, task_id, title, solution, driver, output, tail):
        base = f"Tools/FrogletEvals/suites/froglet-usage/tasks/{task_id}"
        self.write(f"{base}/prompt.md", f"# {title}\n\nWhat it shows.\n\nOutput:\n```text\n{output}\n```\n\n{tail}")
        self.write(f"{base}/solution.flet", solution)
        if driver is not None:
            self.write(f"{base}/driver.flet", driver)

    def run_main(self, *extra):
        buffer = io.StringIO()
        with redirect_stdout(buffer):
            code = build_pack.main(["--repo", self.repo, *extra])
        return code, buffer.getvalue()

    def pack(self):
        return build_pack.build(self.repo, self.tasks, os.path.join(self.repo, "Bundled"), self.out).files

    def section(self, text, heading):
        start = text.index(heading + "\n")
        end = text.find("\n## ", start + 1)
        return text[start:] if end < 0 else text[start:end]

    def test_the_index_by_code_lists_the_example_under_its_code(self):
        files = self.pack()
        entry = self.section(files["by-code.md"], "## FLET1213")
        self.assertIn("`list-add`", entry)
        self.assertIn("Cause: A member is used that the type does not have.", entry)
        self.assertIn("xs.push(2);", entry)
        self.assertIn("xs.add(2);", entry)
        self.assertIn("Froglet.Packages/FrogDiagnosticCatalog.cs", entry)
        self.assertIn("`text-pairs`", self.section(files["by-code.md"], "## FLET1202"))

    def test_a_catalogue_program_built_by_code_is_reported_not_invented(self):
        files = self.pack()
        entry = self.section(files["by-code.md"], "## FLET1999")
        self.assertNotIn("```froglet", entry)
        self.assertIn("frog explain FLET1999", entry)
        self.assertIn("`FLET1999`: built by a C# helper", files["NOT-GENERATED.md"])

    def test_a_type_page_lists_its_members_with_signatures(self):
        page = self.pack()["types/List.md"]
        self.assertIn("Bundled/std.core/interfaces/std.fleti (native type List)", page)
        self.assertIn("- `fun add(value: Any): Void`: Appends a value to this List.", page)
        self.assertIn("- `property length: Int`: Returns the number of values in this List. Read-only.", page)
        self.assertNotIn("Real-time", page)
        self.assertIn("Example `list-add`", page)
        self.assertIn("```text\n2 2\n```", page)

    def test_a_package_page_lists_exports_and_leaves_out_code_in_docs(self):
        files = self.pack()
        page = files["packages/std.math.md"]
        self.assertIn("- `fun sqrt(x: Float): Float`: The square root of x. Examples: `math-sqrt`.", page)
        self.assertIn("- `enum Rounding { Up, Down }`", page)
        self.assertNotIn("hidden", page)
        self.assertNotIn("var r = sqrt", page)
        self.assertIn("`include std.math as math`", page)
        self.assertIn("driver.flet, appended after the solution", page)
        self.assertIn("- `fun parse(text: String): Json`", files["packages/std.json.md"])
        self.assertIn("`std.json`", files["NOT-GENERATED.md"])

    def test_keywords_keep_a_comma_inside_parentheses(self):
        index = self.pack()["by-keyword.md"]
        self.assertIn("## for (k, v in map)\n- `text-pairs`", index)
        self.assertIn("## square root\n- `math-sqrt`: Take a square root", index)

    def test_check_passes_after_a_build_and_fails_after_a_manual_edit(self):
        code, _ = self.run_main()
        self.assertEqual(code, 0)
        code, output = self.run_main("--check")
        self.assertEqual(code, 0, output)
        path = os.path.join(self.out, "types", "List.md")
        with open(path, "a", encoding="utf-8", newline="\n") as handle:
            handle.write("- `fun push(value: Any): Void`\n")
        code, output = self.run_main("--check")
        self.assertEqual(code, 1)
        self.assertIn("differs: types/List.md", output)

    def test_check_names_a_missing_file(self):
        self.run_main()
        os.remove(os.path.join(self.out, "by-code.md"))
        code, output = self.run_main("--check")
        self.assertEqual(code, 1)
        self.assertIn("missing: by-code.md", output)

    def test_files_end_lines_with_lf(self):
        self.run_main()
        for root, _, names in os.walk(self.out):
            for name in names:
                with open(os.path.join(root, name), "rb") as handle:
                    self.assertNotIn(b"\r", handle.read(), name)

    def test_an_example_that_stops_giving_its_output_is_named(self):
        runner = self.write("runner.py", "print('2 2')\n")
        command = f'"{sys.executable.replace(os.sep, "/")}" -I "{runner.replace(os.sep, "/")}"'
        code, output = self.run_main("--verify-with", command, "--work", os.path.join(self.repo, "work"))
        self.assertEqual(code, 1)
        self.assertIn("ok   list-add", output)
        self.assertIn("example no longer gives its output: math-sqrt (packages/std.math.md)", output)

    def test_stats_count_entries(self):
        result = build_pack.stats(self.pack())
        self.assertEqual(result["code_entries"], 3)
        self.assertGreater(result["tokens"], 0)


if __name__ == "__main__":
    unittest.main()
