"""Tests of corrector_gate.py with scripted repliers in place of a model server, a stand-in compiler and grader.

    python3 -I -m unittest discover -s Tools/FrogletEvals/scripts -p "test_corrector_gate.py"

The `frog` stand-in refuses each line holding `fn ` (FLET1101); its `fix` changes nothing. The grader stand-in
passes a file unless it holds `wrongResult`. Repliers: `same` returns the file unchanged; `good` writes `fun` for
`fn`; `reckless` repairs the first file and adds two faulty lines to every other one. The judge files are made up.
"""

import contextlib
import io
import json
import os
import stat
import sys
import tempfile
import unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import corrector_gate as gate  # noqa: E402

FAKE_FROG = r'''#!PYTHON -I
import sys
args = sys.argv[1:]
path = args[-1]
text = open(path, encoding="utf-8").read()
if args[0] == "check":
    bad = [i + 1 for i, line in enumerate(text.split("\n")) if "fn " in line]
    for n in bad:
        print(f"{path}:{n}:1 FLET1101 Expected ';' or a line break between statements.")
    sys.exit(1 if bad else 0)
sys.exit(1)
'''

REPLIER = r'''#!PYTHON -I
import json, re, sys
chat = json.load(sys.stdin)
user = chat["messages"][-1]["content"]
text = re.search(r"```flet\n(.*?)```", user, re.S).group(1)
MODE = "{mode}"
if MODE == "good":
    text = text.replace("fn ", "fun ")
elif MODE == "reckless":
    text = text.replace("fn ", "fun ") if "first" in text else text + "fn a\nfn b\n"
print("```flet\n" + text + "```")
'''

FILES = {
    "aaa111": "fn first(a: Int): Int {\n    return a\n}\n",
    "bbb222": "fn second(a: Int): Int {\n    return a + 1\n}\n",
    "ccc333": "fn third(a: Int): Int {\n    return wrongResult\n}\n",
    "ddd444": "fn train(a: Int): Int {\n    return a\n}\n",
}
HALF = {"aaa111": "test", "bbb222": "test", "ccc333": "test", "ddd444": "train"}


def fake_grade(items, suites, out, evals_cmd, parallel, limit):
    res = {}
    for key, row, path in items:
        with open(path, encoding="utf-8") as f:
            res[key] = ("failed", "-") if "wrongResult" in f.read() else ("passed", "-")
    return res


def script(path, text):
    with open(path, "w", encoding="utf-8") as f:
        f.write(text.replace("PYTHON", sys.executable))
    os.chmod(path, os.stat(path).st_mode | stat.S_IEXEC)
    return path


class Gate(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory(prefix="gate-test-")
        r = self.root = self.tmp.name
        self.frog = script(os.path.join(r, "frog"), FAKE_FROG)
        self.rep = {m: script(os.path.join(r, f"replier-{m}.py"), REPLIER.replace("{mode}", m))
                    for m in ("same", "good", "reckless")}
        replay = os.path.join(r, "corpus", "replay")
        os.makedirs(replay)
        with open(os.path.join(replay, "replay.tsv"), "w") as f:
            f.write("id\thalf\tkind\tgsuite\ttask\tafter_clean\n")
            for i, half in HALF.items():
                f.write(f"{i}\t{half}\t.flet\tmade-up\ttask-{i}\tno\n")
                os.makedirs(os.path.join(replay, "files", i))
                with open(os.path.join(replay, "files", i, "candidate.flet"), "w") as g:
                    g.write(FILES[i])
        with open(os.path.join(r, "corpus", "suites.tsv"), "w") as f:
            f.write(f"gsuite\tfolder\nmade-up\t{r}\n")
        self.state = os.path.join(r, "state", "current.json")

    def tearDown(self):
        self.tmp.cleanup()

    def run_gate(self, cand, cur, *extra):
        buf = io.StringIO()
        with contextlib.redirect_stdout(buf):
            code = gate.main(["--candidate-replier", self.rep[cand], "--current-replier", self.rep[cur],
                              "--corpus", os.path.join(self.root, "corpus"),
                              "--replay", os.path.join(self.root, "corpus", "replay"),
                              "--out", os.path.join(self.root, "gate"), "--state", self.state,
                              "--frog", self.frog] + list(extra), grade_flet=fake_grade)
        return code, buf.getvalue()

    def test_promotion(self):
        code, text = self.run_gate("good", "same")
        self.assertEqual(code, 0, text)
        self.assertIn("judge: 3 files of the test half", text)
        self.assertIn("current: 0 rescued of 3 (compile 0), 0 broken further", text)
        self.assertIn("candidate: 2 rescued of 3 (compile 3), 0 broken further", text)
        self.assertIn("promoted: rescues 2 > 0 and breaks 0 <= 0", text)
        with open(self.state) as f:
            st = json.load(f)
        self.assertEqual(st["replier"], self.rep["good"])
        self.assertEqual(st["candidate"]["rescued"], 2)
        self.assertEqual(st["previous"]["rescued"], 0)
        self.assertNotIn("ddd444", text)  # the train file is not part of the judge
        # the next gate measures against the promoted one: the same replier again is refused
        code, text = self.run_gate("good", "good")
        self.assertEqual(code, 1, text)
        self.assertIn("refused: rescues 2, not more than 2", text)

    def test_refusal_keeps_the_state(self):
        code, text = self.run_gate("same", "good")
        self.assertEqual(code, 1, text)
        self.assertIn("refused: rescues 0, not more than 2", text)
        self.assertFalse(os.path.exists(self.state))

    def test_more_rescued_but_more_broken_is_refused(self):
        code, text = self.run_gate("reckless", "same")
        self.assertEqual(code, 1, text)
        self.assertIn("candidate: 1 rescued of 3 (compile 1), 2 broken further", text)
        self.assertIn("refused: breaks 2 files further, more than 0", text)
        self.assertFalse(os.path.exists(self.state))

    def test_current_from_the_state(self):
        os.makedirs(os.path.dirname(self.state))
        with open(self.state, "w") as f:
            json.dump({"model": "", "replier": self.rep["good"]}, f)
        buf = io.StringIO()
        with contextlib.redirect_stdout(buf):
            code = gate.main(["--candidate-replier", self.rep["reckless"], "--corpus",
                              os.path.join(self.root, "corpus"), "--replay",
                              os.path.join(self.root, "corpus", "replay"), "--out", os.path.join(self.root, "gate"),
                              "--state", self.state, "--frog", self.frog], grade_flet=fake_grade)
        self.assertEqual(code, 1, buf.getvalue())
        self.assertIn("current: 2 rescued of 3", buf.getvalue())

    def test_decide(self):
        f = lambda r, b: {"tried": 10, "rescued": r, "broke": b}
        self.assertTrue(gate.decide(f(3, 1), f(2, 1))[0])
        self.assertFalse(gate.decide(f(2, 0), f(2, 1))[0])
        self.assertFalse(gate.decide(f(5, 2), f(2, 1))[0])
        self.assertFalse(gate.decide({"tried": 9, "rescued": 5, "broke": 0}, f(2, 1))[0])


if __name__ == "__main__":
    unittest.main()
