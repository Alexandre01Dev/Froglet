"""Offline regression checks. Pass the absolute path to the native frog built from this tree."""
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest


class RuntimeContracts(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name).resolve()
        self.home = self.root / "home"
        self.home.mkdir()
        self.env = dict(os.environ, HOME=str(self.home), USERPROFILE=str(self.home),
                        FROG_REPO_ROOT=str(Path(__file__).resolve().parents[3]))
        for key in ["FROG_NO_CACHE", "FROG_CWD", "CCMEL_CWD"]:
            self.env.pop(key, None)

    def cli(self, *args, success=True):
        result = subprocess.run([str(frog), *args], cwd=self.root, env=self.env,
                                text=True, capture_output=True, timeout=100)
        self.assertEqual(result.returncode == 0, success, result.stdout + result.stderr)
        return result

    def test_artifacts_never_replace_metadata(self):
        for name in ("index", "key", "record"):
            source = self.root / (name + ".flet")
            source.write_text('print("ok");\n')
            def run():
                self.assertEqual(self.cli("run", source.name, "--plain").stdout.strip(), "ok")
            run()
            slots = list(self.home.rglob("v2-" + name + "-run-*"))
            self.assertEqual(len(slots), 1)
            slot = slots[0]
            artifact = slot / "bin" / (name + (".exe" if os.name == "nt" else ""))
            self.assertTrue(artifact.is_file())
            files = [artifact, *(slot / key for key in ("index", "key", "record"))]
            before = [f.stat().st_mtime_ns for f in files]
            run()
            self.assertEqual([f.stat().st_mtime_ns for f in files], before)

    def test_unavailable_modes_are_refused(self):
        (self.root / "entry.flet").write_text('print("RAN");\n')
        for flags in [("--vm",), ("--il",), ("--max-instructions", "10")]:
            result = self.cli("run", "entry.flet", *flags, success=False)
            self.assertNotIn("RAN", result.stdout)

    def test_skipped_examples_are_not_successes(self):
        folder = self.root / "example"
        folder.mkdir()
        (folder / "main.flet").write_text('print(1);\n')
        (folder / "example.json").write_text('{"tiers":["il"]}')
        command = ["examples", "check", "example", "--tiers", "il"]
        shown = self.cli(*command)
        self.assertIn("0 example checks passed, 1 skipped", shown.stdout + shown.stderr)
        report = json.loads(self.cli(*command, "--json").stdout)
        self.assertEqual((report["passed"], report["skipped"], report["failed"]), (0, 1, 0))
        denied = self.cli(*command, "--output", "example", success=False)
        self.assertIn("Cannot write the example report", denied.stdout + denied.stderr)

    def test_overload_order_does_not_change_the_contract(self):
        (self.root / "project.pad").write_text('project {\n include std\n startup = "main.flet"\n platforms mobile, desktop\n}\n')
        (self.root / "main.flet").write_text("include greeting;\nprint(word(1));\n")
        number = 'export fun word(n: Int): Int { return n; }\n'
        text = 'export fun word(n: String): String { return n; }\n'
        (self.root / "greeting.flet").write_text(number + text)
        platform = self.root / "greeting.android.flet"
        platform.write_text(text + number)
        self.cli("check", "--no-fix", "main.flet")
        platform.write_text(number)
        result = self.cli("check", "--no-fix", "main.flet", success=False)
        self.assertIn("FLET4120", result.stdout + result.stderr)


if __name__ == "__main__":
    frog = Path(sys.argv.pop(1)).resolve(strict=True)
    unittest.main()
