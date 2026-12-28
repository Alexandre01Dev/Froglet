"""Functional checks using a disposable local kit report, without Docker or HTTP."""
from pathlib import Path
import json
import subprocess
import tempfile
import unittest
from unittest.mock import patch

import monitor


class MonitorTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.release = self.root / "kit"
        self.release.mkdir()
        (self.root / "frogpkg-state").mkdir()
        self.copy = dict(available=True, verified=True, recent=True, age_seconds=26 * 3600)
        self.report = dict(scope="release_compose_latest_snapshot", passed=True, checks={"fixture": True},
                           snapshot=self.copy, ignored="fixture text")
        self.output = self.root / "status.json"

    def read(self, reserve=1, code=0):
        child = subprocess.CompletedProcess([], code, json.dumps(self.report).encode())
        with patch.object(monitor.subprocess, "run", return_value=child) as run:
            result = monitor.status(self.release, reserve)
            self.assertEqual(run.call_args.args[0], [str(self.release.resolve() / "frogpkg"), "report"])
        return result

    def test_age_limit(self):
        self.assertTrue(self.read()["passed"])
        for age in [-1, 26 * 3600 + 1, None]:
            self.copy["age_seconds"] = age
            self.assertFalse(self.read()["passed"])

    def test_missing_space_or_failed_kit(self):
        self.assertFalse(self.read(10**18)["passed"])
        self.assertFalse(self.read(code=1)["passed"])
        self.report["checks"]["fixture"] = False
        self.assertFalse(self.read()["passed"])

    def test_missing_or_unverified_copy(self):
        self.copy["verified"] = False
        self.assertFalse(self.read()["passed"])
        del self.report["snapshot"]
        self.assertFalse(self.read()["passed"])

    def test_private_replacement_and_no_child_output(self):
        monitor.save(self.output, self.read())
        self.assertEqual(self.output.stat().st_mode & 0o777, 0o600)
        self.assertNotIn("fixture", self.output.read_text())
        with patch.object(monitor.subprocess, "run", side_effect=subprocess.TimeoutExpired("fixture", 300)):
            monitor.save(self.output, monitor.status(self.release, 1))
        self.assertFalse(json.loads(self.output.read_text())["passed"])
        self.assertNotIn("fixture", self.output.read_text())


if __name__ == "__main__":
    unittest.main()
