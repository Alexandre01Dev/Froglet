"""Tests of harvest_logs.py. Run: py -I -m unittest discover -s Tools/FrogletEvals/scripts -p "test_harvest_logs.py".

The sessions under fixtures/harvest are synthetic, written by hand in the structure of Claude Code and Codex
session files. Every invented identifier holds the word "zebra", so a test can tell that none reaches the report.
"""

import json
import os
import shutil
import sys
import tempfile
import time
import unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import harvest_logs as h  # noqa: E402

FIXTURES = os.path.join(os.path.dirname(os.path.abspath(__file__)), "fixtures", "harvest")


def fresh_state():
    return {"frog_vars": set(), "launchers": set(), "stored": set()}


class ShapeTests(unittest.TestCase):
    def test_quoted_names_become_holes(self):
        self.assertEqual(h.shape_of("Unknown property 'zebraSize' on 'ZebraWidget'."),
                         "Unknown property <…> on <…>.")

    def test_operators_stay(self):
        self.assertEqual(h.shape_of("The left side of '??' must be optional, but found 'ZebraRange'."),
                         "The left side of '??' must be optional, but found <…>.")

    def test_paths_numbers_and_identifiers_become_holes(self):
        shape = h.shape_of("cannot read module C:/zebra/app/mod.flet at line 12 near zebraThing")
        self.assertNotIn("zebra", shape.lower())
        self.assertNotIn("12", shape)
        self.assertTrue(shape.startswith("cannot read module <…>"))

    def test_standard_types_stay(self):
        self.assertEqual(h.shape_of("expected String but found Int"), "expected String but found Int")

    def test_backticks_and_capitalised_user_names(self):
        shape = h.shape_of("unknown style property `text-zebra` use a property from the Zebra registry")
        self.assertNotIn("zebra", shape.lower())

    def test_error_lines_name_their_file(self):
        text = "error FLET1213: Unknown property 'a' on 'B'.\n  --> src/zebra.flet:3:5\nerror LF1101: bad `x`"
        found = list(h.error_lines(text))
        self.assertEqual([(c, f) for c, _, f in found], [("FLET1213", "src/zebra.flet"), ("LF1101", None)])

    def test_escaped_newlines_end_a_message(self):
        found = list(h.error_lines("error FLET1101: Expected ')'.\\r\\nmore text"))
        self.assertEqual(found[0][1], "Expected ')'.")


class CommandTests(unittest.TestCase):
    def classify(self, command, state=None):
        return h.classify_command(command, state or fresh_state())

    def test_frog_verbs(self):
        for command in ("frog build", "cd /x && frog check t.flet", "/c/zebra/frog.exe run main.flet",
                        "& \"C:\\zebra\\frog.exe\" --quiet test", "dotnet /z/frog.dll run a.flet",
                        "F=/z/frog.exe; $F check t.flet", "timeout 60 frog run p.flet"):
            self.assertEqual(self.classify(command)[0], "froglet", command)

    def test_file_named(self):
        self.assertEqual(self.classify("frog check src/zebra.flet")[1], ["src/zebra.flet"])

    def test_not_a_compile(self):
        for command in ("frog install zebra", "rg \"frog build\" docs", "git status", "echo frog run",
                        "dotnet build Froglet.csproj", "$x = Get-Content zebra.txt", "froglet-jit run"):
            self.assertNotEqual(self.classify(command)[0], "froglet", command)

    def test_unclassified(self):
        self.assertEqual(self.classify("./tools/zebra.sh")[0], "unclassified")
        self.assertEqual(self.classify("await eval(load('zebrabuild'))")[0], "unclassified")

    def test_variables(self):
        self.assertEqual(self.classify("$F run --plain zebra.flet")[:2], ("froglet", ["zebra.flet"]))
        for command in ("$SSH 'bash -s'", "$v -eq 2", "foreach ($v in $all) { $v }"):
            self.assertEqual(self.classify(command)[0], "other", command)

    def test_launcher_written_by_the_agent(self):
        state = fresh_state()
        state["launchers"].add("r.sh")
        self.assertEqual(self.classify("./r.sh v1", state)[0], "froglet")

    def test_codex_stored_script(self):
        state = fresh_state()
        state["stored"].add("zb")
        self.assertEqual(self.classify("await eval(load('run'))(load('zb'))", state)[0], "froglet")


class PackTests(unittest.TestCase):
    def test_reading_the_pack_counts(self):
        self.assertTrue(h.opens_pack("Read", {"file_path": "/z/Tools/FrogletEvals/pack/a.md"}, None))
        self.assertTrue(h.opens_pack("Bash", None, "cd /z && rg zebra Tools/FrogletEvals/pack/"))

    def test_writing_about_the_pack_does_not(self):
        self.assertFalse(h.opens_pack("Write", {"file_path": "/z/plan.md",
                                                "content": "Tools/FrogletEvals/pack/ holds"}, None))
        self.assertFalse(h.opens_pack("Bash", None, "mkdir -p Tools/FrogletEvals/pack/zebra"))


class SessionTests(unittest.TestCase):
    def scan(self, *parts):
        return h.scan_file(os.path.join(FIXTURES, *parts))

    def test_rounds_episodes_closed_and_unclosed(self):
        s = self.scan("claude", "-home-dev-alpha", "s1.jsonl")
        self.assertEqual(s["kind"], "application")
        self.assertEqual([(e["rounds"], e["closed"]) for e in s["episodes"]], [(2, True), (1, False)])
        self.assertEqual(s["episodes"][0]["area"], "pool")
        self.assertEqual(s["episodes"][0]["codes"], {"FLET1213": 2, "FLET1101": 1})

    def test_api_request_blobs_are_not_counted(self):
        s = self.scan("claude", "-home-dev-alpha", "s1.jsonl")
        self.assertEqual(s["groups"].get("FLET1204\tUnknown function <…>."), 1)

    def test_throwaway_and_pack(self):
        s1 = self.scan("claude", "-home-dev-alpha", "s1.jsonl")
        self.assertEqual(s1["throwaway"], {"pool": 1})
        self.assertEqual(s1["pack_opened"], 1)
        s2 = self.scan("claude", "-home-dev-alpha", "s2.jsonl")
        self.assertEqual(s2["throwaway"], {})
        self.assertEqual(s2["pack_opened"], 0)

    def test_background_command(self):
        s = self.scan("claude", "-home-dev-alpha", "s2.jsonl")
        self.assertEqual([(e["rounds"], e["closed"]) for e in s["episodes"]], [(1, True)])

    def test_subagent_screen_and_unclassified(self):
        s = self.scan("claude", "-home-dev-alpha", "s1", "subagents", "agent-a1.jsonl")
        self.assertEqual(s["episodes"][0]["area"], "fletx screen")
        self.assertEqual(s["commands"]["unclassified"], 1)
        self.assertEqual(s["commands"]["other"], 1)

    def test_compiler_work(self):
        s = self.scan("claude", "-home-dev-beta", "s4.jsonl")
        self.assertEqual(s["kind"], "compiler")

    def test_codex_wait_and_stored_script(self):
        s = self.scan("codex", "2026", "12", "05",
                      "rollout-2026-12-05T10-00-00-00000000-0000-0000-0000-000000000005.jsonl")
        self.assertEqual(s["family"], "codex")
        self.assertEqual([(e["rounds"], e["closed"]) for e in s["episodes"]], [(1, True)])


class HarvestTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.mkdtemp()
        self.logs = os.path.join(self.tmp, "logs")
        shutil.copytree(FIXTURES, self.logs)
        self.cache = os.path.join(self.tmp, "cache")
        self.out = os.path.join(self.tmp, "out")
        os.makedirs(self.out)
        self.report = os.path.join(self.out, "report.md")

    def tearDown(self):
        shutil.rmtree(self.tmp, ignore_errors=True)

    def run_main(self, *extra):
        return h.main([self.logs, "--cache", self.cache, "--report", self.report] + list(extra))

    def test_resumable_in_slices(self):
        read, listing = h.harvest([self.logs], self.cache, limit=2)
        self.assertEqual((read, len(listing)), (2, 5))
        read, _ = h.harvest([self.logs], self.cache, limit=2)
        self.assertEqual(read, 2)
        read, _ = h.harvest([self.logs], self.cache)
        self.assertEqual(read, 1)
        read, _ = h.harvest([self.logs], self.cache)
        self.assertEqual(read, 0)
        grown = os.path.join(self.logs, "claude", "-home-dev-beta", "s4.jsonl")
        with open(grown, "a", encoding="utf-8") as f:
            f.write("{}\n")
        os.utime(grown, (time.time() + 5, time.time() + 5))
        read, _ = h.harvest([self.logs], self.cache)
        self.assertEqual(read, 1)

    def test_report_queue_and_privacy(self):
        self.assertEqual(self.run_main(), 0)
        with open(self.report, encoding="utf-8") as f:
            report = f.read()
        with open(os.path.join(self.out, "harvest.json"), encoding="utf-8") as f:
            machine = json.load(f)
        self.assertIn("Stop rule: fewer than 100 episodes", report)
        self.assertIn("5 of 5 files", report)
        queue = machine["queue"]
        self.assertEqual([(g["code"], g["shape"], g["sessions"]) for g in queue],
                         [("FLET1213", "Unknown property <…> on <…>.", 4)])
        everything = report + json.dumps(machine, ensure_ascii=False)
        for secret in ("zebra", "ZEBRA", "Zebra", "/home/dev", "alpha", "gamma", "beta"):
            self.assertNotIn(secret, everything)
        self.assertEqual(machine["totals"]["kinds"], {"application": 4, "compiler": 1, "none": 0})

    def test_since_removes_groups_already_seen(self):
        self.run_main()
        previous = os.path.join(self.tmp, "previous.json")
        shutil.copy(os.path.join(self.out, "harvest.json"), previous)
        self.run_main("--since", previous)
        with open(os.path.join(self.out, "harvest.json"), encoding="utf-8") as f:
            self.assertEqual(json.load(f)["queue"], [])

    def test_episodes_selected_for_reading_stay_in_the_cache(self):
        self.run_main()
        listing = h.load_json(os.path.join(self.cache, "r7-episodes.json"), [])
        self.assertEqual(len(listing), 4)
        self.assertTrue(all(os.path.exists(os.path.join(self.cache, "r7", e["id"] + ".txt")) for e in listing))
        kinds = {listing[0]["id"]: {"kind": "A", "line": "a member under another name"}}
        h.save_json(os.path.join(self.cache, "r7-kinds.json"), kinds)
        self.run_main()
        with open(self.report, encoding="utf-8") as f:
            self.assertIn("| A. Spelling | 1 |", f.read())

    def test_cache_inside_a_checkout_is_refused(self):
        repo = os.path.join(self.tmp, "repo")
        os.makedirs(os.path.join(repo, ".git"))
        code = h.main([self.logs, "--cache", os.path.join(repo, "cache"), "--report", self.report])
        self.assertEqual(code, 2)


if __name__ == "__main__":
    unittest.main()
