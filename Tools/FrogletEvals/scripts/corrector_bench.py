"""A trial bench for a small local model that corrects the Froglet answers `frog fix` leaves broken.

    python3 -I corrector_bench.py --stage population
    python3 -I corrector_bench.py --stage correct --model 1.5b --arm diag --mode auto --half train
                                  [--max-seconds 540] [--threads 6] [--limit N] [--only id,id]
    python3 -I corrector_bench.py --stage grade --model 1.5b --arm diag --mode auto --half train
    python3 -I corrector_bench.py --stage report [--markdown <file>]
    python3 -I corrector_bench.py --stage show --model 1.5b --arm diag --mode auto --only <train id>

Population: the `.flet` files of the corpus of stored first answers (`~/evals-out/box-corpus`) that still fail to
compile after `frog fix` (`replay.tsv`, after_clean = no); the input of each is the fixed file of the replay.
`.fletx` screens are left out: `frog check` takes `.flet` files only, a screen is checked by a web build.

Correction, per file, at most --rounds rounds: the prompt (the arm, the mode), the local model's reply (llama.cpp's
`llama-server`, on 127.0.0.1, a free port, started here under `timeout` and stopped by its noted process id), the
candidate spliced into the file, `frog fix` then `frog check --format agent-line` with the Froglet-written frog. It
stops when the candidate checks clean. A candidate is kept only if it checks clean. Nothing a model wrote is run here:
the clean candidates are graded by the task's own tests through box_replay.grade_flet (the evals tool's sandboxed
grader).

Arms: `diag` (the file and the compiler's messages), `diag+table` (the same plus the rows of the table of foreign
forms that match), `intent` (as diag+table, with the failing function shown apart and a first line "Meant: ..." asked
before the rewrite). Modes, what the model returns: `file` (the whole file), `function` (the top-level block holding
the first error), `window` (the lines around the first error), `auto` (function when every error is in one block,
else file).

Per-file records go to `<out>/<model>-<arm>-<mode>/files/<id>/` (result.json, the rounds' prompts, replies and
candidates). The report reads them and prints counts only: no line of an answer is printed for the `test` half, and
`--stage show` refuses a `test` file. Restartable: a file with a result.json is skipped. A call stops starting work
after --max-seconds and exits 3 when work is left. Standard library only.
"""

import argparse
import collections
import fcntl
import json
import math
import os
import re
import shlex
import signal
import socket
import subprocess
import sys
import time
import urllib.error
import urllib.request

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import box_replay  # noqa: E402

MODELS = {"1.5b": "~/models/qwen2.5-coder-1.5b-instruct-q4_k_m.gguf",
          "0.5b": "~/models/qwen2.5-coder-0.5b-instruct-q4_k_m.gguf"}
ARMS = ("diag", "diag+table", "intent")
MODES = ("file", "function", "window", "auto")
DIAG = re.compile(r"^(?P<file>\S+?):(?P<line>\d+):(?P<col>\d+) (?P<code>[A-Z]+\d+) (?P<msg>.*)$")
PLACEHOLDERS = {"s", "t", "xs", "ys", "ws", "m", "st", "n", "x", "c", "k", "o", "p", "f", "a", "b", "i", "v", "e",
                "key", "value", "fn", "it", "acc"}
SYMBOLS = ("?.", "??", "?:", "!!", "::", "=>", "->", "...", "..", "**", "//", "++", "--", "?", "!")
TYPES = ("String", "List", "Map", "Set", "Int", "Float", "Optional", "Event")
KEYWORDS = {"for", "if", "while", "var", "val", "let", "new", "fun", "fn", "def", "return", "match", "in", "print"}

SYSTEM = """You repair Froglet code. Froglet is a statically checked scripting language. Another AI wrote the code with the
habits of other languages and Froglet's compiler rejected it. Rewrite each line a message points at into Froglet:
returning a line unchanged is always wrong. Keep the writer's names, logic and behaviour.
Other languages write (left), Froglet writes (right):
  fn f(a: i32) -> i32 {            fun f(a: Int): Int {
  def f(a): / func f(a int) int {  fun f(a: Int): Int {
  let x = 0 / let mut x / val x    var x = 0
  if x > 0 {                       if (x > 0) {
  while i < n {                    while (i < n) {
  for x in xs {                    for (x in xs) {
  for (int i = 0; i < n; i++) {    for (i in 0..n) {
  c ? a : b                        if (c) a else b
  x => x * 2 / |x| x * 2           (x: Int) -> x * 2
  string, int, bool, boolean       String, Int, Bool
  xs.push(v) / xs.append(v)        xs.add(v)
  m.put(k, v) / m.insert(k, v)     m[k] = v
  m.getOrDefault(k, d)             m.get(k, d)
  "n = " + n  (n an Int)           "n = ${n}"
  class A implements I {           class A : I {
  constructor(a) / __init__(self)  init(a: Int)
  self.x / a bare field name       this.x
Semicolons are optional. T? is a nullable type, null its empty value. str(v) turns a value into text."""


# A made-up one-shot example (written for this trial, not taken from any answer), with the messages the
# Froglet-written frog gives on it. Prompt v3 sends it as a first exchange before the real file.
SHOT_IN = """fn total(xs: Vec<i32>, label: &str) -> String {
    let mut sum = 0;
    for x in xs {
        if x > 0 {
            sum += x;
        }
    }
    return label.to_string() + ": " + sum;
}
"""
SHOT_DIAGS = """shot.flet:1:31 FLET1001 Unexpected character '&'.
shot.flet:1:4 FLET1101 Expected ';' or a line break between statements.
shot.flet:1:37 FLET1102 Expected an expression, found '->'.
shot.flet:2:9 FLET1101 Expected ';' or a line break between statements.
shot.flet:3:9 FLET1103 Expected '(', found a name.
shot.flet:3:17 FLET1103 Expected ')', found '{'.
shot.flet:4:12 FLET1103 Expected '(', found a name.
shot.flet:4:18 FLET1103 Expected ')', found '{'.
"""
SHOT_OUT = """```flet
fun total(xs: List<Int>, label: String): String {
    var sum = 0
    for (x in xs) {
        if (x > 0) {
            sum += x
        }
    }
    return "${label}: ${sum}"
}
```"""
PROMPTS = ("v2", "v3")


def system_for(version):
    """The messages that come before the file's prompt: the system text, and for v3 the made-up exchange."""
    if version == "v2":
        return SYSTEM
    shot = build_prompt("diag", None, SHOT_IN, parse_diags(SHOT_DIAGS), [])
    return [{"role": "system", "content": SYSTEM}, {"role": "user", "content": shot},
            {"role": "assistant", "content": SHOT_OUT}]


def log(msg):
    print(msg, flush=True)


def read_tsv(path):
    return box_replay.read_tsv(path)


# ---------------------------------------------------------------- the population

def population(replay, kinds=(".flet",)):
    rows = [r for r in read_tsv(os.path.join(replay, "replay.tsv"))
            if r["after_clean"] == "no" and r["kind"] in kinds]
    for r in rows:
        r["input"] = os.path.join(replay, "files", r["id"], "candidate.flet")
    return rows


# ---------------------------------------------------------------- the compiler

def run_frog(frog, args, path, limit=60):
    """Runs the Froglet-written frog on a file, from the file's folder. Returns (exit code, output)."""
    try:
        p = subprocess.run(shlex.split(frog) + args + [os.path.basename(path)], cwd=os.path.dirname(path),
                           capture_output=True, text=True, errors="replace", timeout=limit)
        return p.returncode, (p.stdout + p.stderr)
    except subprocess.TimeoutExpired:
        return 124, "timeout\n"


def parse_diags(text):
    """agent-line output -> list of {line, col, code, msg, extra}; continuation lines go to the diagnostic above."""
    out = []
    for raw in text.split("\n"):
        m = DIAG.match(raw)
        if m:
            out.append({"line": int(m.group("line")), "col": int(m.group("col")), "code": m.group("code"),
                        "msg": m.group("msg"), "extra": []})
        elif raw.startswith("  ") and out and not raw.strip().startswith("line:"):
            out[-1]["extra"].append(raw.strip())
    return out


def check(frog, path):
    code, text = run_frog(frog, ["check", "--format", "agent-line"], path)
    diags = parse_diags(text)
    return {"clean": code == 0 and not diags, "exit": code, "diags": diags, "text": text}


def fix(frog, path):
    return run_frog(frog, ["fix"], path)


# ---------------------------------------------------------------- the table of foreign forms

def unescape(cell):
    return cell.replace("\\n", "\n").replace("\\t", "\t").replace("\\\\", "\\")


def load_table(path):
    if not path:
        return []
    rows = []
    for r in read_tsv(path):
        r = {k: unescape(v or "") for k, v in r.items()}
        r["tokens"] = row_tokens(r["foreign"])
        rows.append(r)
    df = collections.Counter(t for r in rows for t in set(r["tokens"]))
    for r in rows:
        r["weights"] = {t: math.log((1 + len(rows)) / (1 + df[t])) + 0.1 for t in r["tokens"]}
    return rows


def code_tokens(text):
    """Identifiers and the operator symbols of SYMBOLS in a piece of code."""
    toks = set(re.findall(r"[A-Za-z_][A-Za-z_0-9]*", text))
    rest = re.sub(r'"[^"]*"', '""', text)
    for s in SYMBOLS:
        if s in rest:
            toks.add(s)
            rest = rest.replace(s, " ")
    return toks


def row_tokens(foreign):
    return sorted(t for t in code_tokens(foreign) if t not in PLACEHOLDERS)


def receiver_type(msg):
    m = re.search(r"Type '(\w+)", msg) or re.search(r"\b(" + "|".join(TYPES) + r") has no\b", msg)
    return m.group(1) if m and m.group(1) in TYPES else ""


def row_key(foreign):
    """The name a row is about: the first member after a '.' (`s.toUpperCase()` -> toUpperCase), else the first
    called name (`len(s)` -> len), else the first word that is not a placeholder."""
    for m in re.finditer(r"\.([A-Za-z_][A-Za-z_0-9]*)|\b([A-Za-z_][A-Za-z_0-9]*)\s*\(", foreign):
        key = m.group(1) or m.group(2)
        if key not in KEYWORDS:
            return key
    return ""


def match_rows(table, diags, lines, limit=4):
    """The rows of the table that match the diagnostics. A row is a candidate for a diagnostic when its key (the
    member or function it is about, row_key) is used in the failing line as `.key` or `key(`, or is a name the
    message quotes; a row the compiler accepts today (`today` = accepted) cannot be the cause of an error and is
    left out (the quoted names are those after "method", "property", "function" or "name"); when the message names the receiver's type, it must be the row's `on`. Score: 3 when the message
    quotes the key, 1 when `on` is the message's type, 0.5 when the row's `today` code is the diagnostic's code,
    plus the rarity of the row's other words found in the line. At most `limit` rows, best first."""
    best = {}
    for d in diags:
        src = lines[d["line"] - 1] if 0 < d["line"] <= len(lines) else ""
        quoted = set(re.findall(r"(?:method|property|function|name) '([A-Za-z_][A-Za-z_0-9]*)'", d["msg"]))
        toks = code_tokens(src)
        recv = receiver_type(d["msg"])
        for i, r in enumerate(table):
            key = r.get("key")
            if key is None:
                key = r["key"] = row_key(r["foreign"])
            if not key or (r.get("today") or "").startswith("accepted"):
                continue
            used = re.search(r"\." + re.escape(key) + r"\b", src) or re.search(r"\b" + re.escape(key) + r"\s*\(", src)
            if not used and key not in quoted:
                continue
            if recv and r.get("on") and r["on"] != recv:
                continue
            score = 3.0 if key in quoted else 1.0
            if recv and r.get("on") == recv:
                score += 1
            if (r.get("today") or "").split(" ")[0] == d["code"]:
                score += 0.5
            score += sum(r["weights"][t] for t in r["tokens"] if t != key and t in toks) * 0.2
            if score > best.get(i, (0,))[0]:
                best[i] = (score, i)
    ranked = sorted(best.values(), key=lambda x: (-x[0], x[1]))
    return [table[i] for _, i in ranked[:limit]]


def show_row(r):
    head = f"{r['on']}: " if r.get("on") else ""
    froglet = r["froglet"] if r.get("froglet") else "(no Froglet form)"
    note = f"  ({r['note']})" if r.get("note") else ""
    return f"- {head}{r['foreign']}  ->  {froglet}{note}"


# ---------------------------------------------------------------- regions of the file

def block_of(lines, n):
    """The top-level block (1-based, inclusive) holding line n: from the nearest line above that starts at column 0
    and is not a closing brace, to where its braces close."""
    start = n
    while start > 1 and not (lines[start - 1][:1].strip() and not lines[start - 1].startswith("}")):
        start -= 1
    depth, seen, end = 0, False, start
    for j in range(start, len(lines) + 1):
        body = re.sub(r'"([^"\\]|\\.)*"', '""', lines[j - 1]).split("//")[0]
        depth += body.count("{") - body.count("}")
        seen = seen or "{" in body
        end = j
        if seen and depth <= 0:
            break
        if not seen and j > start and lines[j - 1][:1].strip():
            end = j - 1
            break
    return start, max(end, n)


def window_of(lines, n, around=3):
    return max(1, n - around), min(len(lines), n + around)


def regions(lines, diags):
    return sorted({block_of(lines, d["line"]) for d in diags if 0 < d["line"] <= len(lines)})


def choose_region(mode, lines, diags):
    """(start, end) of the lines the model returns, or None for the whole file."""
    first = min((d["line"] for d in diags if 0 < d["line"] <= len(lines)), default=1)
    if mode == "file":
        return None
    if mode == "window":
        return window_of(lines, first)
    if mode == "function":
        return block_of(lines, first)
    rs = regions(lines, diags)
    return rs[0] if len(rs) == 1 else None


# ---------------------------------------------------------------- the prompt and the reply

def show_diags(diags, lines, limit=12):
    out, seen = [], set()
    for d in diags:
        key = (d["line"], d["code"], d["msg"])
        if key in seen:
            continue
        seen.add(key)
        src = lines[d["line"] - 1].strip() if 0 < d["line"] <= len(lines) else ""
        out.append(f"line {d['line']}: {d['code']} {d['msg']}" + "".join("\n    " + e for e in d["extra"]))
        if src:
            out.append(f"    | {src}")
        if len(seen) >= limit:
            break
    return "\n".join(out)


def build_prompt(arm, region, text, diags, rows):
    lines = text.split("\n")
    parts = ["This Froglet file was written by another AI that brought habits from other languages, and it does not "
             "compile.", "File:", "```flet", text.rstrip("\n"), "```", "Compiler messages:", show_diags(diags, lines)]
    if arm in ("diag+table", "intent") and rows:
        parts += ["Rows of the table of foreign forms that match (the other language's form -> the Froglet form; "
                  "s is a String, xs a List, m a Map, st a Set, n an Int):"] + [show_row(r) for r in rows]
    if arm == "intent":
        first = min((d["line"] for d in diags if 0 < d["line"] <= len(lines)), default=1)
        fa, fb = region or block_of(lines, first)
        parts += [f"The failing code, lines {fa} to {fb}:", "```flet", "\n".join(lines[fa - 1:fb]), "```"]
    if region:
        a, b = region
        ask = (f"Return the lines {a} to {b} (from `{lines[a - 1].strip()}` to `{lines[b - 1].strip()}`) "
               f"corrected, in one ```flet block, nothing else.")
    else:
        ask = "Return the whole corrected file in one ```flet block, nothing else."
    if arm == "intent":
        ask = ("First write one line that starts with 'Meant:' and says in plain words what the writer meant that "
               "code to do. Then " + ask[0].lower() + ask[1:].replace(", nothing else", ""))
    parts.append(ask)
    return "\n".join(parts)


def extract(reply):
    """(meant, code) from a reply: the first fenced block, else the reply less a 'Meant:' line."""
    meant = ""
    m = re.search(r"^\s*Meant:\s*(.*)$", reply, re.M)
    if m:
        meant = m.group(1).strip()
    f = re.search(r"```[A-Za-z]*\n(.*?)(?:```|\Z)", reply, re.S)
    if f:
        code = f.group(1)
    else:
        code = "\n".join(l for l in reply.split("\n") if not l.strip().startswith("Meant:"))
    code = code.strip("\n")
    return meant, (code if code.strip() else None)


def splice(text, region, code):
    if region is None:
        return code.rstrip("\n") + "\n"
    lines = text.split("\n")
    a, b = region
    return "\n".join(lines[:a - 1] + code.split("\n") + lines[b:]).rstrip("\n") + "\n"


def max_tokens_for(text, region):
    lines = text.split("\n")
    part = text if region is None else "\n".join(lines[region[0] - 1:region[1]])
    return int(len(part) / 2.5) + 120


# ---------------------------------------------------------------- the local server

def free_port():
    with socket.socket() as s:
        s.bind(("127.0.0.1", 0))
        return s.getsockname()[1]


class Server:
    """llama-server on 127.0.0.1, started under `timeout` so it always ends, stopped by its noted process id."""

    def __init__(self, binary, model, threads, ctx, life, logpath):
        self.port = free_port()
        self.log = open(logpath, "a")
        cmd = ["timeout", str(life), binary, "-m", model, "--host", "127.0.0.1", "--port", str(self.port),
               "-t", str(threads), "-tb", str(threads), "-c", str(ctx), "-np", "1", "--no-webui"]
        self.proc = subprocess.Popen(cmd, stdout=self.log, stderr=subprocess.STDOUT)
        self.pid = self.proc.pid
        self.hwm_kb = 0
        log(f"server: timeout process {self.pid}, port {self.port}, {threads} threads, model {os.path.basename(model)}")

    def child(self):
        try:
            with open(f"/proc/{self.pid}/task/{self.pid}/children") as f:
                kids = f.read().split()
            return int(kids[0]) if kids else None
        except OSError:
            return None

    def sample_memory(self):
        c = self.child()
        if not c:
            return
        try:
            for line in slurp(f"/proc/{c}/status").split("\n"):
                if line.startswith("VmHWM:"):
                    self.hwm_kb = max(self.hwm_kb, int(line.split()[1]))
        except OSError:
            pass

    def wait_ready(self, limit=180):
        end = time.time() + limit
        while time.time() < end:
            if self.proc.poll() is not None:
                raise RuntimeError(f"server ended with {self.proc.returncode}")
            try:
                with urllib.request.urlopen(f"http://127.0.0.1:{self.port}/health", timeout=5) as r:
                    if r.status == 200:
                        return
            except (urllib.error.URLError, OSError):
                pass
            time.sleep(0.5)
        raise RuntimeError("server not ready")

    def ask(self, system, user, max_tokens):
        lead = system if isinstance(system, list) else [{"role": "system", "content": system}]
        body = json.dumps({"messages": lead + [{"role": "user", "content": user}],
                           "temperature": 0, "max_tokens": max_tokens, "cache_prompt": False}).encode()
        req = urllib.request.Request(f"http://127.0.0.1:{self.port}/v1/chat/completions", body,
                                     {"Content-Type": "application/json"})
        t0 = time.time()
        with urllib.request.urlopen(req, timeout=300) as r:
            reply = json.load(r)
        secs = time.time() - t0
        usage = reply.get("usage", {})
        self.sample_memory()
        return (reply["choices"][0]["message"]["content"] or "", secs,
                usage.get("prompt_tokens", 0), usage.get("completion_tokens", 0))

    def stop(self):
        self.sample_memory()
        if self.proc.poll() is None:
            os.kill(self.pid, signal.SIGTERM)
            try:
                self.proc.wait(timeout=20)
            except subprocess.TimeoutExpired:
                os.kill(self.pid, signal.SIGKILL)
                self.proc.wait()
        self.log.close()
        log(f"server: stopped process {self.pid}, peak resident memory {self.hwm_kb / 1024:.0f} MB")


# ---------------------------------------------------------------- one file

def slurp(path):
    with open(path, encoding="utf-8") as f:
        return f.read()


def write(path, text):
    with open(path, "w", encoding="utf-8") as f:
        f.write(text)


def correct_file(row, case, ask, frog, table, arm, mode, rounds, prompt_version="v3"):
    """The rounds of one file. `ask(system, user, max_tokens)` -> (reply, secs, tokens in, tokens out)."""
    os.makedirs(case, exist_ok=True)
    text = slurp(row["input"])
    write(os.path.join(case, "input.flet"), text)
    state = check(frog, os.path.join(case, "input.flet"))
    result = {"id": row["id"], "half": row["half"], "kind": row["kind"], "gsuite": row["gsuite"],
              "task": row["task"], "codes_in": [d["code"] for d in state["diags"]],
              "input_clean": state["clean"], "rounds": [], "clean": False, "rows": [], "meant": []}
    if state["clean"]:
        result["note"] = "input already checks clean with this frog"
    for n in range(1, rounds + 1):
        if state["clean"]:
            break
        lines = text.split("\n")
        rows = match_rows(table, state["diags"], lines) if arm in ("diag+table", "intent") else []
        region = choose_region(mode, lines, state["diags"])
        prompt = build_prompt(arm, region, text, state["diags"], rows)
        lead = system_for(prompt_version)
        shown = lead if isinstance(lead, str) else "\n\n".join(m["content"] for m in lead)
        write(os.path.join(case, f"r{n}.prompt.txt"), shown + "\n\n" + prompt)
        reply, secs, tin, tout = ask(lead, prompt, max_tokens_for(text, region))
        write(os.path.join(case, f"r{n}.reply.txt"), reply)
        meant, code = extract(reply)
        rec = {"round": n, "secs": round(secs, 3), "tin": tin, "tout": tout, "region": list(region or []),
               "rows": [f"{r['kind']}/{r.get('on') or '-'}" for r in rows], "errors_before": len(state["diags"])}
        if rows:
            result["rows"] += [{"kind": r["kind"], "on": r.get("on") or "-", "foreign": r["foreign"]} for r in rows]
        if meant:
            result["meant"].append(meant)
        if code is None:
            rec["outcome"] = "no-code"
            result["rounds"].append(rec)
            break
        cand_path = os.path.join(case, f"r{n}.candidate.flet")
        write(cand_path, splice(text, region, code))
        fcode, ftext = fix(frog, cand_path)
        write(os.path.join(case, f"r{n}.fix.txt"), ftext)
        after = check(frog, cand_path)
        write(os.path.join(case, f"r{n}.check.txt"), after["text"])
        rec["errors_after"] = len(after["diags"])
        rec["codes_after"] = [d["code"] for d in after["diags"]]
        rec["unchanged"] = slurp(cand_path) == text
        if after["clean"]:
            rec["outcome"] = "clean"
            result["rounds"].append(rec)
            result["clean"] = True
            write(os.path.join(case, "final.flet"), slurp(cand_path))
            break
        rec["outcome"] = "fails"
        result["rounds"].append(rec)
        if rec["unchanged"] or len(after["diags"]) > len(state["diags"]):
            break  # temperature 0: the same prompt gives the same reply; a worse file is not followed
        text, state = slurp(cand_path), after
    result["final_codes"] = [] if result["clean"] else result["rounds"][-1].get("codes_after", result["codes_in"]) \
        if result["rounds"] else result["codes_in"]
    write(os.path.join(case, "result.json"), json.dumps(result, indent=1))
    return result


# ---------------------------------------------------------------- stages

def run_name(model, arm, mode, prompt="v3"):
    return f"{model}-{arm.replace('+', '-')}-{mode}-{prompt}"


def load_results(rundir):
    out = []
    files = os.path.join(rundir, "files")
    if not os.path.isdir(files):
        return out
    for i in sorted(os.listdir(files)):
        p = os.path.join(files, i, "result.json")
        if os.path.isfile(p):
            out.append(json.loads(slurp(p)))
    return out


def load_grades(rundir):
    p = os.path.join(rundir, "grades.tsv")
    return {r["id"]: (r["outcome"], r["code"]) for r in read_tsv(p)} if os.path.isfile(p) else {}


def stage_correct(a, rows, rundir, left, make_server=None):
    pending = [r for r in rows if not os.path.isfile(os.path.join(rundir, "files", r["id"], "result.json"))]
    log(f"correct: {len(pending)} files left of {len(rows)} ({run_name(a.model, a.arm, a.mode, a.prompt)})")
    if not pending:
        return 0
    table = load_table(a.table) if a.arm != "diag" else []
    model = os.path.expanduser(MODELS.get(a.model, a.model))
    if make_server is None:
        # One server at a time on the machine: a second bench waits for nothing, it stops.
        lock = open(a.lock, "w")
        try:
            fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
        except OSError:
            log(f"correct: another bench holds {a.lock} (one server at a time); try again later")
            return 4
        a._lock = lock
    life = int(max(60, left())) + 120
    make = make_server or (lambda: Server(os.path.expanduser(a.server), model, a.threads, a.ctx, life,
                                          os.path.join(rundir, "server.log")))
    srv = make()
    load0 = os.getloadavg()[0]
    done = 0
    try:
        srv.wait_ready()
        for r in pending:
            if left() < 45:
                break
            res = correct_file(r, os.path.join(rundir, "files", r["id"]), srv.ask, a.frog, table, a.arm,
                               a.mode, a.rounds, a.prompt)
            done += 1
            if r["half"] != "test":
                log(f"  {r['id']} {r['half']}: {'clean' if res['clean'] else 'fails'} after "
                    f"{len(res['rounds'])} round(s)")
    finally:
        srv.stop()
        with open(os.path.join(rundir, "server.tsv"), "a") as f:
            f.write(f"{time.strftime('%Y-%m-%dT%H:%M:%S')}\t{a.threads}\t{srv.hwm_kb}\t{load0:.1f}\t"
                    f"{os.getloadavg()[0]:.1f}\t{done}\n")
    left_n = len(pending) - done
    log(f"correct: {done} done, {left_n} left; load {load0:.1f} -> {os.getloadavg()[0]:.1f}")
    return 3 if left_n else 0


def stage_grade(a, rundir, left, grade_flet=None):
    grade_flet = grade_flet or box_replay.grade_flet
    grades = load_grades(rundir)
    suites = {r["gsuite"]: r["folder"] for r in read_tsv(os.path.join(a.corpus, "suites.tsv"))}
    todo = [(r["id"], r, os.path.join(rundir, "files", r["id"], "final.flet"))
            for r in load_results(rundir) if r["clean"] and r["id"] not in grades and r["half"] in a.halves]
    log(f"grade: {len(todo)} clean candidates to grade")
    new = {}
    for i in range(0, len(todo), 150):
        if left() < 60:
            break
        new.update(grade_flet(todo[i:i + 150], suites, rundir, shlex.split(a.evals), a.parallel,
                              max(60, int(left()))))
    grades.update(new)
    with open(os.path.join(rundir, "grades.tsv"), "w", encoding="utf-8") as f:
        f.write("id\toutcome\tcode\n")
        for i, (o, c) in sorted(grades.items()):
            f.write(f"{i}\t{o}\t{c}\n")
    log(f"grade: {len(new)} graded, {sum(1 for o, _ in new.values() if o == 'passed')} pass")
    return 3 if len(new) < len(todo) else 0


def summarize(rundir, half):
    res = [r for r in load_results(rundir) if r["half"] == half]
    grades = load_grades(rundir)
    calls = [x for r in res for x in r["rounds"]]
    clean = [r for r in res if r["clean"]]
    passed = [r for r in clean if grades.get(r["id"], ("-",))[0] == "passed"]
    graded = [r for r in clean if r["id"] in grades]
    hwm = 0
    sp = os.path.join(rundir, "server.tsv")
    loads = []
    if os.path.isfile(sp):
        for line in slurp(sp).strip().split("\n"):
            f = line.rstrip("\n").split("\t")
            hwm = max(hwm, int(f[2]))
            loads += [float(f[3]), float(f[4])]
    rowsn = [len({(x["kind"], x["on"], x["foreign"]) for x in r["rows"]}) for r in res]
    # Broke further: the model's last candidate has more errors than the file it was given (it is not kept).
    worse = [r for r in res if not r["clean"] and r["rounds"]
             and r["rounds"][-1].get("errors_after", 0) > len(r["codes_in"])]
    per_file = sorted(sum(x["secs"] for x in r["rounds"]) for r in res if r["rounds"])
    median_file = per_file[len(per_file) // 2] if len(per_file) % 2 else \
        (sum(per_file[len(per_file) // 2 - 1:len(per_file) // 2 + 1]) / 2 if per_file else 0)
    return {"tried": len(res), "clean": len(clean), "passed": len(passed), "graded": len(graded),
            "worse": len(worse), "median_file_s": median_file,
            "clean_fail": len(graded) - len(passed), "calls": len(calls),
            "mean_s": sum(x["secs"] for x in calls) / len(calls) if calls else 0,
            "worst_s": max((x["secs"] for x in calls), default=0),
            "tin": sum(x["tin"] for x in calls) / len(calls) if calls else 0,
            "tout": sum(x["tout"] for x in calls) / len(calls) if calls else 0,
            "hwm_mb": hwm / 1024, "rows_mean": sum(rowsn) / len(rowsn) if rowsn else 0,
            "load": (min(loads), max(loads)) if loads else (0, 0),
            "already_clean": sum(1 for r in res if r.get("input_clean"))}


def stage_report(a):
    out = []
    runs = sorted(d for d in os.listdir(a.out) if os.path.isdir(os.path.join(a.out, d, "files")))
    out.append("| run | half | tried | compile | pass | compile, fail tests | not graded | broke further | "
               "median s a file | mean s a call | worst s a call | tokens in | tokens out | rows | server MB | load |")
    out.append("|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---|")
    for half in ("test", "train"):
        for run in runs:
            s = summarize(os.path.join(a.out, run), half)
            if not s["tried"]:
                continue
            out.append(f"| {run} | {half} | {s['tried']} | {s['clean']} | {s['passed']} | {s['clean_fail']} | "
                       f"{s['clean'] - s['graded']} | {s['worse']} | {s['median_file_s']:.1f} | "
                       f"{s['mean_s']:.2f} | {s['worst_s']:.2f} | {s['tin']:.0f} | "
                       f"{s['tout']:.0f} | {s['rows_mean']:.1f} | {s['hwm_mb']:.0f} | "
                       f"{s['load'][0]:.0f}-{s['load'][1]:.0f} |")
    out.append("")
    out.append("Rescued (compile and pass), by the first code the file had, and by the table rows shown:")
    out.append("")
    out.append("| run | half | by first code | by table row (kind/on) |")
    out.append("|---|---|---|---|")
    for half in ("test", "train"):
        for run in runs:
            grades = load_grades(os.path.join(a.out, run))
            ok = [r for r in load_results(os.path.join(a.out, run))
                  if r["half"] == half and r["clean"] and grades.get(r["id"], ("-",))[0] == "passed"]
            if not ok:
                continue
            by_code = collections.Counter(r["codes_in"][0] if r["codes_in"] else "-" for r in ok)
            by_row = collections.Counter(f"{x['kind']}/{x['on']}" for r in ok
                                         for x in {(y["kind"], y["on"]): y for y in r["rows"]}.values())
            out.append(f"| {run} | {half} | {', '.join(f'{k} {v}' for k, v in by_code.most_common())} | "
                       f"{', '.join(f'{k} {v}' for k, v in by_row.most_common()) or '-'} |")
    text = "\n".join(out)
    print(text)
    if a.markdown:
        write(a.markdown, text + "\n")
    return 0


def stage_population(a):
    rows = population(a.replay, a.kinds)
    c = collections.Counter((r["half"], r["kind"]) for r in rows)
    allrows = [r for r in read_tsv(os.path.join(a.replay, "replay.tsv")) if r["after_clean"] == "no"]
    ca = collections.Counter((r["half"], r["kind"]) for r in allrows)
    for k in sorted(ca):
        log(f"population: {k[0]} {k[1]} {ca[k]}" + ("" if k in c else " (left out)"))
    first = collections.Counter((r["half"], (r["after_codes"].split(",")[0])) for r in rows)
    for half in ("test", "train"):
        log(f"first code, {half}: " + ", ".join(f"{k[1]} {v}" for k, v in
                                                 sorted(first.items(), key=lambda x: -x[1]) if k[0] == half))
    return 0


def stage_show(a, rundir):
    for i in a.only.split(","):
        p = os.path.join(rundir, "files", i, "result.json")
        r = json.loads(slurp(p))
        if r["half"] != "train":
            log(f"{i}: refused, not a train file")
            continue
        print(json.dumps(r, indent=1))
        for n in range(1, len(r["rounds"]) + 1):
            for part in ("prompt.txt", "reply.txt", "check.txt"):
                q = os.path.join(rundir, "files", i, f"r{n}.{part}")
                if os.path.isfile(q):
                    print(f"===== r{n}.{part}\n" + slurp(q))
    return 0


def main(argv=None, make_server=None, grade_flet=None):
    p = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    p.add_argument("--stage", choices=("population", "correct", "grade", "report", "show"), required=True)
    p.add_argument("--corpus", default="~/evals-out/box-corpus")
    p.add_argument("--replay", default="~/evals-out/box-corpus/replay")
    p.add_argument("--out", default="~/evals-out/corrector-bench")
    p.add_argument("--table", default="", help="foreign-forms.tsv")
    p.add_argument("--frog", default="/tmp/natfrog/frog.sh")
    p.add_argument("--server", default="~/models/bin/llama-server")
    p.add_argument("--model", default="1.5b")
    p.add_argument("--arm", choices=ARMS, default="diag")
    p.add_argument("--mode", choices=MODES, default="file")
    p.add_argument("--prompt", choices=PROMPTS, default="v3")
    p.add_argument("--lock", default="/tmp/corrector-bench.lock", help="held while a server runs")
    p.add_argument("--half", default="train", help="train, test or both")
    p.add_argument("--kinds", default=".flet")
    p.add_argument("--rounds", type=int, default=3)
    p.add_argument("--threads", type=int, default=6)
    p.add_argument("--ctx", type=int, default=4096)
    p.add_argument("--limit", type=int, default=0, help="only the first N files of the population")
    p.add_argument("--only", default="")
    p.add_argument("--max-seconds", type=int, default=540)
    p.add_argument("--parallel", type=int, default=4)
    p.add_argument("--evals", default="dotnet " + os.path.expanduser(
        "~/worktrees/froglet-evals/Tools/FrogletEvals/bin/Debug/net10.0/Froglet.Evals.dll"))
    p.add_argument("--markdown", default="")
    a = p.parse_args(argv)
    t0 = time.time()
    left = lambda: a.max_seconds - (time.time() - t0)
    for k in ("corpus", "replay", "out", "table"):
        if getattr(a, k):
            setattr(a, k, os.path.abspath(os.path.expanduser(getattr(a, k))))
    a.kinds = tuple(a.kinds.split(","))
    a.halves = ("train", "test") if a.half == "both" else (a.half,)
    if a.threads > 6:
        p.error("at most 6 threads")
    if a.arm != "diag" and a.stage == "correct" and not a.table:
        p.error("--table is needed for the arms that show rows of the table")
    os.makedirs(a.out, exist_ok=True)
    rundir = os.path.join(a.out, run_name(a.model, a.arm, a.mode, a.prompt))
    if a.stage == "population":
        return stage_population(a)
    if a.stage == "report":
        return stage_report(a)
    if a.stage == "show":
        return stage_show(a, rundir)
    if a.stage == "grade":
        return stage_grade(a, rundir, left, grade_flet)
    rows = [r for r in population(a.replay, a.kinds) if r["half"] in a.halves]
    if a.only:
        keep = set(a.only.split(","))
        rows = [r for r in rows if r["id"] in keep]
    if a.limit:
        rows = rows[:a.limit]
    os.makedirs(os.path.join(rundir, "files"), exist_ok=True)
    return stage_correct(a, rows, rundir, left, make_server)


if __name__ == "__main__":
    sys.exit(main())
