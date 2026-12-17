"""Tests of corrector_bench.py with stand-ins for the compiler, the model server and the grader.

    python3 -I -m unittest discover -s Tools/FrogletEvals/scripts -p "test_corrector_bench.py"

No Froglet compiler, no model and no evals tool: the `frog` stand-in fails a file holding `fn ` (FLET1101) or
`toUpperCase` (FLET1213, with the type String in the message) or `wrongName` (FLET1202), and its `fix` changes
nothing; the model stand-in rewrites `fn ` to `fun ` and `toUpperCase` to `toUpper` in what it is asked to return;
the server stand-in is a small HTTP server started the way llama-server is (under `timeout`, stopped by its id); the
grader stand-in fails a file holding `wrongResult`. The files are made up here, not taken from any answer.
"""

import contextlib
import io
import json
import os
import re
import stat
import sys
import tempfile
import unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import corrector_bench as cb  # noqa: E402

FAKE_FROG = r'''#!/usr/bin/env python3
import sys
args = sys.argv[1:]
path = args[-1]
text = open(path, encoding="utf-8").read()
if args[0] == "fix":
    print(f"{path} still fails after 0 repairs.")
    sys.exit(1)
bad = 0
for n, line in enumerate(text.split("\n"), 1):
    if "fn " in line:
        print(f"{path}:{n}:1 FLET1101 Expected ';' or a line break between statements.")
        print("  line: " + line); bad += 1
    if "toUpperCase" in line:
        print(f"{path}:{n}:5 FLET1213 Undefined native method 'toUpperCase'. String has no method 'toUpperCase'.")
        bad += 1
    if "wrongName" in line:
        print(f"{path}:{n}:5 FLET1202 Undefined name 'wrongName'.")
        print("  help: declare it first"); bad += 1
if bad:
    print(f"error: Compilation failed: {bad} error(s)")
    sys.exit(1)
print(f"OK {path}")
'''

FAKE_SERVER = r'''#!/usr/bin/env python3
import json, re, sys
from http.server import BaseHTTPRequestHandler, HTTPServer
port = int(sys.argv[sys.argv.index("--port") + 1])
assert sys.argv[sys.argv.index("--host") + 1] == "127.0.0.1"
class H(BaseHTTPRequestHandler):
    def log_message(self, *a): pass
    def do_GET(self):
        self.send_response(200); self.end_headers(); self.wfile.write(b"{}")
    def do_POST(self):
        body = json.loads(self.rfile.read(int(self.headers["Content-Length"])))
        user = body["messages"][1]["content"]
        out = {"choices": [{"message": {"content": "```flet\nfun ok() {}\n```"}}],
               "usage": {"prompt_tokens": len(user) // 4, "completion_tokens": 7}}
        data = json.dumps(out).encode()
        self.send_response(200); self.send_header("Content-Type", "application/json"); self.end_headers()
        self.wfile.write(data)
HTTPServer(("127.0.0.1", port), H).serve_forever()
'''


def fake_ask(system, user, max_tokens):
    """The model stand-in: the file of the prompt, or the asked lines of it, with `fn ` and `toUpperCase` fixed."""
    text = re.search(r"```flet\n(.*?)\n```", user, re.S).group(1)
    lines = text.split("\n")
    m = re.search(r"Return the lines (\d+) to (\d+)", user)
    part = "\n".join(lines[int(m.group(1)) - 1:int(m.group(2))]) if m else text
    part = part.replace("fn ", "fun ").replace("toUpperCase", "toUpper")
    meant = "Meant: it shouts the name.\n" if "Meant:" in user else ""
    return meant + "```flet\n" + part + "\n```", 0.25, len(user) // 4, len(part) // 4


class FakeServer:
    hwm_kb = 1024

    def wait_ready(self):
        pass

    def ask(self, system, user, max_tokens):
        return fake_ask(system, user, max_tokens)

    def stop(self):
        pass


def fake_grade(items, suites, out, evals_cmd, parallel, limit):
    res = {}
    for key, row, path in items:
        res[key] = ("wrongOutput", "-") if "wrongResult" in open(path).read() else ("passed", "-")
    return res


FILES = {
    # id: (half, text)
    "a1": ("train", "fn shout(name: String): String {\n    return name.toUpperCase()\n}\n"),
    "a2": ("train", "fun f(): Int {\n    return wrongName\n}\n"),
    "a3": ("train", "fn g(): Int {\n    var wrongResult = 1\n    return wrongResult\n}\n"),
    "b1": ("test", "fun h(): Int {\n    return 1\n}\n\nfn k(): Int {\n    return 2\n}\n"),
}

TABLE = ("kind\ton\tforeign\tfrom\tfroglet\tsame\tlevel\ttoday\tnote\n"
         "member\tString\ts.toUpperCase()\tjava,js\ts.toUpper()\talways\tcertain\tFLET1213 write-certain\t\n"
         "member\tList\txs.toUpperCase()\tjs\txs.map(...)\tdiffers\tnever\tFLET1213 help-only\tmade up\n"
         "member\tString\ts.length()\tjava\ts.length\talways\tcertain\tFLET1213 write-certain\t\n")


def make_world(tmp):
    replay = os.path.join(tmp, "replay")
    os.makedirs(os.path.join(replay, "files"))
    head = ["id", "half", "kind", "gsuite", "task", "after_clean", "after_codes"]
    with open(os.path.join(replay, "replay.tsv"), "w") as f:
        f.write("\t".join(head) + "\n")
        for i, (half, text) in FILES.items():
            os.makedirs(os.path.join(replay, "files", i))
            with open(os.path.join(replay, "files", i, "candidate.flet"), "w") as g:
                g.write(text)
            f.write("\t".join([i, half, ".flet", "core", "t-" + i, "no", "FLET1101"]) + "\n")
        f.write("\t".join(["z9", "train", ".flet", "core", "t-z", "yes", "-"]) + "\n")
        f.write("\t".join(["s1", "train", ".fletx", "screens", "t-s", "no", "FLET1202"]) + "\n")
    corpus = os.path.join(tmp, "corpus")
    os.makedirs(corpus)
    with open(os.path.join(corpus, "suites.tsv"), "w") as f:
        f.write("gsuite\tfolder\ncore\t/nowhere\n")
    frog = os.path.join(tmp, "frog")
    with open(frog, "w") as f:
        f.write(FAKE_FROG)
    os.chmod(frog, os.stat(frog).st_mode | stat.S_IEXEC)
    table = os.path.join(tmp, "table.tsv")
    with open(table, "w") as f:
        f.write(TABLE)
    return replay, corpus, frog, table


def run(argv, **kw):
    buf = io.StringIO()
    with contextlib.redirect_stdout(buf):
        code = cb.main(argv, **kw)
    return code, buf.getvalue()


class Pieces(unittest.TestCase):
    def test_parse_diags_keeps_help_drops_line(self):
        d = cb.parse_diags("x.flet:3:8 FLET1103 Expected '('.\n  line: if a {\n  help: brackets\nerror: 1\n")
        self.assertEqual(len(d), 1)
        self.assertEqual((d[0]["line"], d[0]["code"], d[0]["extra"]), (3, "FLET1103", ["help: brackets"]))

    def test_block_of_finds_the_function(self):
        lines = "fun a() {\n    x\n}\n\nclass B {\n    fun c() {\n        y\n    }\n}\nprint(1)".split("\n")
        self.assertEqual(cb.block_of(lines, 2), (1, 3))
        self.assertEqual(cb.block_of(lines, 7), (5, 9))
        self.assertEqual(cb.block_of(lines, 10), (10, 10))
        self.assertEqual(cb.regions(lines, [{"line": 2}, {"line": 3}]), [(1, 3)])

    def test_choose_region_auto(self):
        lines = FILES["b1"][1].split("\n")
        one = [{"line": 5}]
        two = [{"line": 1}, {"line": 5}]
        self.assertEqual(cb.choose_region("auto", lines, one), (5, 7))
        self.assertIsNone(cb.choose_region("auto", lines, two))
        self.assertIsNone(cb.choose_region("file", lines, one))
        self.assertEqual(cb.choose_region("window", lines, one), (2, 8))

    def test_match_rows_uses_words_and_receiver(self):
        with tempfile.TemporaryDirectory() as tmp:
            _, _, _, table = make_world(tmp)
            rows = cb.load_table(table)
        diags = [{"line": 2, "code": "FLET1213",
                  "msg": "Undefined native method 'toUpperCase'. String has no method 'toUpperCase'."}]
        lines = FILES["a1"][1].split("\n")
        got = cb.match_rows(rows, diags, lines)
        self.assertEqual([r["froglet"] for r in got], ["s.toUpper()"])
        self.assertEqual(cb.match_rows(rows, [{"line": 1, "code": "FLET1101", "msg": "x"}], lines), [])

    def test_row_key_and_accepted_rows(self):
        self.assertEqual(cb.row_key("s.toUpperCase()"), "toUpperCase")
        self.assertEqual(cb.row_key("len(s)"), "len")
        self.assertEqual(cb.row_key("var e = new Map()"), "Map")
        self.assertEqual(cb.row_key("var zs = [0] * 3"), "")
        rows = [{"kind": "member", "on": "String", "foreign": "s.length", "froglet": "s.length",
                 "today": "accepted", "tokens": ["length"], "weights": {"length": 1.0}}]
        diags = [{"line": 1, "code": "FLET1101", "msg": "Expected ';'."}]
        self.assertEqual(cb.match_rows(rows, diags, ["var n = s.length x"]), [])

    def test_extract_and_splice(self):
        meant, code = cb.extract("Meant: adds them.\n```flet\nfun a() {}\n```\nmore")
        self.assertEqual((meant, code), ("adds them.", "fun a() {}"))
        self.assertEqual(cb.extract("sorry")[1], "sorry")
        self.assertIsNone(cb.extract("```flet\n```")[1])
        self.assertEqual(cb.splice("a\nb\nc\n", (2, 2), "B1\nB2"), "a\nB1\nB2\nc\n")
        self.assertEqual(cb.splice("a\n", None, "z"), "z\n")

    def test_prompts_of_the_arms(self):
        text = FILES["a1"][1]
        diags = cb.parse_diags("x:2:5 FLET1213 Undefined native method 'toUpperCase'.")
        rows = [{"kind": "member", "on": "String", "foreign": "s.toUpperCase()", "froglet": "s.toUpper()",
                 "note": ""}]
        p1 = cb.build_prompt("diag", (1, 3), text, diags, rows)
        p2 = cb.build_prompt("diag+table", None, text, diags, rows)
        p3 = cb.build_prompt("intent", (1, 3), text, diags, rows)
        self.assertNotIn("s.toUpper()", p1)
        self.assertIn("String: s.toUpperCase()  ->  s.toUpper()", p2)
        self.assertIn("whole corrected file", p2)
        self.assertIn("Return the lines 1 to 3", p1)
        self.assertIn("Meant:", p3)
        self.assertIn("The failing code, lines 1 to 3", p3)


class EndToEnd(unittest.TestCase):
    def test_correct_grade_report_show(self):
        with tempfile.TemporaryDirectory() as tmp:
            replay, corpus, frog, table = make_world(tmp)
            out = os.path.join(tmp, "out")
            common = ["--replay", replay, "--corpus", corpus, "--out", out, "--frog", frog, "--table", table,
                      "--model", "fake", "--arm", "intent", "--mode", "auto"]
            code, text = run(["--stage", "correct", "--half", "both"] + common, make_server=FakeServer)
            self.assertEqual(code, 0, text)
            self.assertIn("a1 train: clean after 1 round(s)", text)
            self.assertIn("a2 train: fails", text)
            self.assertNotIn("b1", text)  # a test file's id is not printed
            rundir = os.path.join(out, "fake-intent-auto-v3")
            r1 = json.load(open(os.path.join(rundir, "files", "a1", "result.json")))
            self.assertTrue(r1["clean"])
            self.assertEqual(r1["meant"], ["it shouts the name."])
            self.assertEqual(r1["rows"][0]["on"], "String")
            final = open(os.path.join(rundir, "files", "a1", "final.flet")).read()
            self.assertIn("fun shout", final)
            self.assertIn("toUpper()", final)
            r2 = json.load(open(os.path.join(rundir, "files", "a2", "result.json")))
            self.assertFalse(r2["clean"])
            self.assertTrue(r2["rounds"][0]["unchanged"])
            self.assertEqual(len(r2["rounds"]), 1)
            self.assertFalse(os.path.exists(os.path.join(rundir, "files", "a2", "final.flet")))
            rb = json.load(open(os.path.join(rundir, "files", "b1", "result.json")))
            self.assertTrue(rb["clean"])
            self.assertEqual(rb["rounds"][0]["region"], [5, 7])  # one block: only it is asked back
            self.assertFalse(os.path.exists(os.path.join(rundir, "files", "s1")))  # a screen is left out
            # restartable: nothing left
            code, text = run(["--stage", "correct", "--half", "both"] + common, make_server=FakeServer)
            self.assertIn("0 files left", text)
            code, text = run(["--stage", "grade", "--half", "both"] + common, grade_flet=fake_grade)
            self.assertEqual(code, 0)
            self.assertIn("3 graded, 2 pass", text)
            code, text = run(["--stage", "report"] + common)
            self.assertIn("| fake-intent-auto-v3 | test | 1 | 1 | 1 | 0 |", text)
            self.assertIn("| fake-intent-auto-v3 | train | 3 | 2 | 1 | 1 |", text)
            self.assertIn("FLET1101 1", text)
            code, text = run(["--stage", "show", "--only", "b1,a1"] + common)
            self.assertIn("b1: refused", text)
            self.assertIn("r1.reply.txt", text)

    def test_max_seconds_leaves_work(self):
        with tempfile.TemporaryDirectory() as tmp:
            replay, corpus, frog, table = make_world(tmp)
            out = os.path.join(tmp, "out")
            code, text = run(["--stage", "correct", "--replay", replay, "--corpus", corpus, "--out", out,
                              "--frog", frog, "--model", "fake", "--max-seconds", "10"], make_server=FakeServer)
            self.assertEqual(code, 3)
            self.assertIn("3 left", text)

    def test_server_under_timeout_stopped_by_its_id(self):
        with tempfile.TemporaryDirectory() as tmp:
            binary = os.path.join(tmp, "llama-server")
            with open(binary, "w") as f:
                f.write(FAKE_SERVER)
            os.chmod(binary, os.stat(binary).st_mode | stat.S_IEXEC)
            buf = io.StringIO()
            with contextlib.redirect_stdout(buf):
                srv = cb.Server(binary, "model.gguf", 2, 512, 60, os.path.join(tmp, "server.log"))
                try:
                    srv.wait_ready(30)
                    reply, secs, tin, tout = srv.ask("sys", "user text", 20)
                finally:
                    srv.stop()
            self.assertIn("fun ok", reply)
            self.assertEqual(tout, 7)
            self.assertIsNotNone(srv.proc.returncode)
            self.assertGreater(srv.hwm_kb, 0)
            self.assertIn(f"stopped process {srv.pid}", buf.getvalue())


if __name__ == "__main__":
    unittest.main()
