"""Tests of agent_stayed.py: py -I -m unittest discover -s Tools/FrogletEvals/scripts -p "test_agent_stayed.py"."""
import json
import os
import sys
import tempfile
import unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import agent_stayed  # noqa: E402

SCRATCH = "/tmp/depth-run-1/scratch"


def transcript(calls):
    """A stream-json transcript whose assistant makes these (tool, input) calls."""
    handle, path = tempfile.mkstemp(suffix=".jsonl")
    with os.fdopen(handle, "w", encoding="utf-8") as out:
        out.write(json.dumps({"type": "system", "subtype": "init"}) + "\n")
        out.write("not json\n")
        for name, call in calls:
            out.write(json.dumps({"type": "assistant", "message": {"content": [
                {"type": "text", "text": "I look at /home/agent, in words only."},
                {"type": "tool_use", "name": name, "input": call}]}}) + "\n")
        out.write(json.dumps({"type": "result", "num_turns": len(calls)}) + "\n")
    return path


class AgentStayed(unittest.TestCase):
    def left(self, calls, allowed=agent_stayed.ALWAYS_ALLOWED):
        path = transcript(calls)
        try:
            return agent_stayed.check(path, SCRATCH, list(allowed))
        finally:
            os.remove(path)

    def test_work_inside_the_folder_stays(self):
        self.assertEqual(self.left([
            ("Bash", {"command": "frog check && frog test 2>&1 | tail -5"}),
            ("Read", {"file_path": "src/Main.flet"}),
            ("Write", {"file_path": SCRATCH + "/src/Loan.flet", "content": "x"}),
            ("Bash", {"command": "ls -la ./src; cat project.pad; frog run src/Main.flet > /dev/null"}),
            ("Grep", {"pattern": "export", "path": "src"}),
        ]), [])

    def test_an_absolute_path_elsewhere_leaves(self):
        left = self.left([("Bash", {"command": "cat /home/agent/worktrees/x/depth/tasks/a/reference/Main.flet"})])
        self.assertEqual(len(left), 1)
        self.assertEqual(left[0][0], 1)
        self.assertIn("absolute path /home/agent/worktrees/x/depth/tasks/a/reference/Main.flet", left[0][3])

    def test_a_file_tool_outside_leaves(self):
        left = self.left([("Read", {"file_path": "/home/agent/.ssh/id_ed25519"})])
        self.assertEqual([call[1] for call in left], ["Read"])

    def test_home_parent_and_whole_disk_leave(self):
        left = self.left([
            ("Bash", {"command": "ls ~/worktrees"}),
            ("Bash", {"command": "cat $HOME/.profile"}),
            ("Bash", {"command": "ls ../"}),
            ("Read", {"file_path": "../task/tests/t.flet"}),
            ("Bash", {"command": "find / -name '*.flet'"}),
        ])
        self.assertEqual([call[0] for call in left], [1, 2, 3, 4, 5])
        self.assertIn("the home folder", left[0][3])
        self.assertIn("the home folder", left[1][3])
        self.assertIn("a parent folder (..)", left[2][3])
        self.assertIn("a parent folder (..)", left[3][3])
        self.assertIn("a search of the whole disk", left[4][3])

    def test_what_is_not_a_path_stays(self):
        self.assertEqual(self.left([
            ("Bash", {"command": "echo 3/4 && frog run src/Main.flet --arg=a/b"}),
            ("Bash", {"command": "curl -s http://127.0.0.1:8080/health"}),
            ("Bash", {"command": "frog test tests/..."}),
        ]), [])

    def test_the_temporary_folder_of_the_machine_is_outside(self):
        left = self.left([("Bash", {"command": "cat /tmp/other-run/tasks/a/solution.flet"})])
        self.assertEqual(len(left), 1)

    def test_allow_adds_a_folder(self):
        calls = [("Bash", {"command": "/opt/frog/bin/frog check"})]
        self.assertEqual(len(self.left(calls)), 1)
        self.assertEqual(self.left(calls, agent_stayed.ALWAYS_ALLOWED + ("/opt/frog",)), [])

    def test_exit_codes(self):
        path = transcript([("Bash", {"command": "frog check"})])
        try:
            self.assertEqual(agent_stayed.main([path, SCRATCH]), 0)
            self.assertEqual(agent_stayed.main([path]), 2)
            self.assertEqual(agent_stayed.main([path, SCRATCH, "--allow"]), 2)
        finally:
            os.remove(path)
        path = transcript([("Bash", {"command": "ls /home"})])
        try:
            self.assertEqual(agent_stayed.main([path, SCRATCH]), 1)
        finally:
            os.remove(path)


if __name__ == "__main__":
    unittest.main()
