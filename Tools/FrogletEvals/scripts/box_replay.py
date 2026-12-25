"""Replays the corpus of the repair box through the Froglet-written `frog`: check, fix, check, then the grade.

    python3 -I box_replay.py --corpus ~/evals-out/box-corpus --frog-root <tree> --out <folder>
                             [--stage fix|grade|all] [--batch 40] [--max-seconds 540] [--only id,id]
    python3 -I box_replay.py --corpus ~/evals-out/box-corpus --native-frog <frog executable> --out <folder> [...]

For every file of `<corpus>/index.tsv`, with the Froglet-written `frog` of <tree> (Tools/FletSelfHost,
Tools/FrogCliSelfHost and what they import, exported from the tree's HEAD commit, hosted on the tree's built C#
`frog run --il`, one process for a batch of files):

1. the diagnostics before: `frog check <file> --format agent-line`;
2. `frog fix <file>` (it applies the repairs marked certain, and only those);
3. the diagnostics after: `frog check <file> --format agent-line` on the fixed file.

With --native-frog, the three steps run with that executable instead (a native build of the Froglet-written `frog`):
one process per step, from the file's own folder, HOME and USERPROFILE on a throw-away folder under --work, at most
--step-seconds each (a step past it is recorded as `exit timeout`). --frog-root is then not needed: the grade stage
does not use it. The outputs are the same files and columns as the hosted path's.

Then the grade of the fixed file by its task's grader, never by running it here:

- a `.flet` answer goes through the evals tool's own grader (the sandboxed engine): the fixed files are laid out
  as a run folder (`results.jsonl`, `attempts/box/<task>/t<n>-r1.flet`) and replayed with `frog-evals repair`
  and a rules file that holds no rule, so the box of the C# tool changes nothing and each file is only graded.
  When `frog fix` changed a file, the original is graded too, so a change of grade is the fix's.
- a `.fletx` screen goes through `scripts/screen_grade.py` (headless Chromium, network blocked), the suite's grader.

It writes `<out>/replay.tsv`, one line per file (REPLAY_COLUMNS), and keeps each file's outputs under
`<out>/files/<id>/` (before.txt, fix.txt, after.txt, the fixed file). It is restartable: a file whose outputs exist
is skipped. A call stops starting work after --max-seconds, so each call is a job under ten minutes; call it again
until it prints `replay complete`. Standard library only.
"""

import argparse
import collections
import json
import os
import re
import shlex
import shutil
import subprocess
import sys
import tarfile
import io
import time

REPLAY_COLUMNS = ("id", "half", "kind", "gsuite", "task", "outcome", "code",
                  "before_codes", "fix_result", "applied", "applied_codes", "tocheck", "tocheck_codes",
                  "changed", "after_clean", "after_codes", "grade_after", "grade_after_code", "grade_before",
                  "applied_rules", "undone", "undone_rules")
SEP = "=== box "
EMPTY_RULES = {"language": "Froglet", "rules": []}
DIAG = re.compile(r"^(?P<file>[^\s:]+):(?P<line>\d+):(?P<col>\d+) (?P<code>[A-Z]+\d+) (?P<msg>.*)$")
SCREEN_EXIT = {0: "passed", 1: "wrongOutput", 2: "compileError", 3: "runtimeError", 4: "budgetExceeded"}


def log(msg):
    print(msg, flush=True)


def read_tsv(path):
    with open(path, encoding="utf-8") as f:
        head = f.readline().rstrip("\n").split("\t")
        return [dict(zip(head, l.rstrip("\n").split("\t"))) for l in f if l.strip()]


# ---------------------------------------------------------------- the hosted frog

def export_tree(root, dest):
    """Exports the hosted CLI's assembly inputs at the tree's HEAD; returns the commit."""
    commit = subprocess.run(["git", "-C", root, "rev-parse", "HEAD"], check=True, capture_output=True,
                            text=True).stdout.strip()
    data = subprocess.run(["git", "-C", root, "archive", "--format=tar", commit, "Tools/FletSelfHost",
                           "Tools/FrogCliSelfHost", "Tools/Ccmel", "Tools/FletLlvm", "Tools/FletVm",
                           "Tools/FletJvm", "Froglet/Native"], check=True,
                          capture_output=True).stdout
    with tarfile.open(fileobj=io.BytesIO(data)) as t:
        t.extractall(dest, filter="data")
    return commit


def assemble(root, work):
    """The CLI's sources as Tools/FletSelfHost/tests/hints_fix.sh assembles them. Returns (src, commit)."""
    src = os.path.join(work, "src")
    stamp = os.path.join(work, "commit.txt")
    if os.path.isfile(stamp) and os.path.isdir(src):
        return src, open(stamp).read().strip()
    tree = os.path.join(work, "tree")
    shutil.rmtree(tree, ignore_errors=True)
    shutil.rmtree(src, ignore_errors=True)
    commit = export_tree(root, tree)
    t = os.path.join(tree, "Tools")
    hosted = os.path.join(t, "FrogCliSelfHost", "tests", "hosted_sources.sh")
    if os.path.isfile(hosted):
        subprocess.run(["bash", hosted, src], check=True)
    else:
        assemble_legacy(t, src)
    shutil.rmtree(tree, ignore_errors=True)
    with open(stamp, "w") as f:
        f.write(commit + "\n")
    return src, commit


def assemble_legacy(t, src):
    """Replay commits that predate the shared assembly script."""
    for d in ("Ccmel", "Llvm/Bytecode", "Llvm/Ir"):
        os.makedirs(os.path.join(src, d), exist_ok=True)
    fsh = os.path.join(t, "FletSelfHost")
    for name in sorted(os.listdir(fsh)):
        full = os.path.join(fsh, name)
        if os.path.isdir(full) and name not in ("build", "bin", "obj", "tests"):
            shutil.copytree(full, os.path.join(src, name), dirs_exist_ok=True)
    for name in ("CompileDriver.flet", "Driver.flet"):
        shutil.copy(os.path.join(fsh, name), src)
    for name in ("ByteSink.flet", "BytecodeWriter.flet"):
        shutil.copy(os.path.join(t, "Ccmel", "src", "Ccmel", name), os.path.join(src, "Ccmel"))
    os.makedirs(os.path.join(src, "Host"), exist_ok=True)
    shutil.copy(os.path.join(t, "Ccmel", "src", "Host", "Numbers.flet"), os.path.join(src, "Host"))
    for f in ("Bytecode/ByteSource.flet", "Bytecode/Module.flet", "Bytecode/OpCode.flet", "Ir/FullEmitter.flet"):
        text = open(os.path.join(t, "FletLlvm", f), encoding="utf-8").read()
        text = text.replace("import Bytecode.", "import Llvm.Bytecode.").replace("import Ir.", "import Llvm.Ir.")
        with open(os.path.join(src, "Llvm", f), "w", encoding="utf-8") as out:
            out.write(text)
    shutil.copytree(os.path.join(t, "FrogCliSelfHost", "src"), src, dirs_exist_ok=True)
    bench = os.path.join(src, "Bench.flet")
    if os.path.exists(bench):
        os.remove(bench)
    pad = os.path.join(src, "project.pad")
    lines = []
    for line in open(pad, encoding="utf-8").read().split("\n"):
        lines.append(line)
        if line.startswith("    capability process "):
            lines.append("    capability env CC, CCMEL_CWD, FROG_CWD, FROGLET_CC, FROG_REPO_ROOT, HOME, INCLUDE, PWD, "
                         "USERPROFILE, WINDIR")
            lines.append('    capability fs "/"')
    with open(pad, "w", encoding="utf-8") as f:
        f.write("\n".join(lines))


def flet_string(s):
    return '"' + s.replace("\\", "\\\\").replace('"', '\\"').replace("$", "\\$") + '"'


def prepare_case(row, corpus, suites, case_dir):
    """Lays out one file: the candidate (and a screen's given files). Returns the candidate's path."""
    os.makedirs(case_dir, exist_ok=True)
    kind = row["kind"]
    name = "app.fletx" if kind == ".fletx" else "candidate.flet"
    if kind == ".fletx":
        given = os.path.join(suites.get(row["gsuite"], ""), "tasks", row["task"], "given")
        if os.path.isdir(given):
            for g in os.listdir(given):
                if g != name:
                    shutil.copy(os.path.join(given, g), case_dir)
    src = os.path.join(corpus, "files", row["id"] + kind)
    shutil.copy(src, os.path.join(case_dir, "original" + kind))
    shutil.copy(src, os.path.join(case_dir, name))
    return os.path.join(case_dir, name)


def run_batch(rows, corpus, suites, out, src, frog, home, limit):
    """One hosted frog process for a batch: before, fix, after for each file. Returns the ids completed."""
    lines = ["import Cli.Commands.{runCli};"]
    calls = []
    for n, row in enumerate(rows, 1):
        case = os.path.join(out, "files", row["id"])
        if os.path.isdir(case):
            shutil.rmtree(case)
        path = prepare_case(row, corpus, suites, case)
        p = flet_string(path)
        i = row["id"]
        lines.append(f"fun c{n}() {{")
        lines.append(f'    print("{SEP}{i} before");')
        lines.append(f'    print("exit ${{runCli(["check", {p}, "--format", "agent-line"])}}");')
        lines.append(f'    print("{SEP}{i} fix");')
        lines.append(f'    print("exit ${{runCli(["fix", {p}])}}");')
        lines.append(f'    print("{SEP}{i} after");')
        lines.append(f'    print("exit ${{runCli(["check", {p}, "--format", "agent-line"])}}");')
        lines.append(f'    print("{SEP}{i} done");')
        lines.append("}")
        calls.append(f"c{n}();")
    lines += calls + [f'print("{SEP}end");']
    boot = os.path.join(src, "box_boot.flet")
    with open(boot, "w", encoding="utf-8") as f:
        f.write("\n".join(lines) + "\n")
    env = dict(os.environ, HOME=home, USERPROFILE=home)
    t0 = time.time()
    try:
        proc = subprocess.run([frog, "run", "--il", "box_boot.flet"], cwd=src, env=env, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                              text=True, errors="replace", timeout=limit)
        text = proc.stdout
    except subprocess.TimeoutExpired as e:
        text = (e.stdout or b"").decode("utf-8", "replace") if isinstance(e.stdout, bytes) else (e.stdout or "")
    seconds = time.time() - t0
    with open(os.path.join(out, "logs", f"batch-{int(t0)}.log"), "w", encoding="utf-8") as f:
        f.write(text)
    # Split the log into segments.
    segs = collections.defaultdict(list)
    seen = set()
    cur = None
    for line in text.split("\n"):
        if line.startswith(SEP):
            parts = line[len(SEP):].split(" ")
            cur = tuple(parts) if len(parts) == 2 else None
            seen.add(cur)
            continue
        if cur:
            segs[cur].append(line)
    done = []
    for row in rows:
        i = row["id"]
        case = os.path.join(out, "files", i)
        if (i, "done") in seen:
            for part in ("before", "fix", "after"):
                with open(os.path.join(case, part + ".txt"), "w", encoding="utf-8") as f:
                    body = "\n".join(segs.get((i, part), [])).replace(case + "/", "")
                    f.write(body.rstrip("\n") + "\n")
            done.append(i)
    return done, seconds


# ---------------------------------------------------------------- the native frog

NATIVE_STEPS = (("before", ["check", None, "--format", "agent-line"]), ("fix", ["fix", None]),
                ("after", ["check", None, "--format", "agent-line"]))


def run_native(row, corpus, suites, out, frog, work, step_seconds):
    """Before, fix, after for one file with a native frog, one process per step. Returns the steps that timed out."""
    i = row["id"]
    case = os.path.join(out, "files", i)
    if os.path.isdir(case):
        shutil.rmtree(case)
    path = prepare_case(row, corpus, suites, case)
    name = os.path.basename(path)
    home = os.path.join(work, "home", i)
    os.makedirs(home, exist_ok=True)
    env = dict(os.environ, HOME=home, USERPROFILE=home)
    prefixes = sorted({case + "/", os.path.realpath(case) + "/"}, key=len, reverse=True)
    texts, late = {}, []
    for part, args in NATIVE_STEPS:
        argv = [frog] + [name if x is None else x for x in args]
        try:
            p = subprocess.run(argv, cwd=case, env=env, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                               text=True, errors="replace", timeout=step_seconds)
            text, code = p.stdout, (str(p.returncode) if p.returncode >= 0 else "crash")
        except subprocess.TimeoutExpired as e:
            text = e.stdout.decode("utf-8", "replace") if isinstance(e.stdout, bytes) else (e.stdout or "")
            code = "timeout"
            late.append(part)
        for pre in prefixes:
            text = text.replace(pre, "")
        texts[part] = text.rstrip("\n") + ("\n" if text.strip() else "") + f"exit {code}\n"
    for part, _ in NATIVE_STEPS:
        with open(os.path.join(case, part + ".txt"), "w", encoding="utf-8") as f:
            f.write(texts[part])
    shutil.rmtree(home, ignore_errors=True)
    return late


# ---------------------------------------------------------------- reading the outputs

def diag_codes(text):
    out = []
    for line in text.split("\n"):
        m = DIAG.match(line)
        if m:
            out.append(m.group("code"))
    return out


def exit_of(text):
    ex = [l for l in text.split("\n") if l.startswith("exit ")]
    return ex[-1].split(" ", 1)[1].strip() if ex else "?"


# A repair `frog fix` made. Before the table of foreign forms: `fixed <file>:<line> <code>`. Since it is wired in:
# `fixed <file>:<line> <code> <category> <rule>`, with ` (instead of <rule>)` after it when a proved form replaced a
# hint's write. A repair it took back: `undone <file>:<line> <code> <category> <rule>: <reason>`.
FIXED = re.compile(r"^fixed \S+:\d+ (?P<code>[A-Z]+\d+)(?: (?P<cat>\S+) (?P<rule>.+?))?(?: \(instead of [^)]*\))?$",
                   re.M)
UNDONE = re.compile(r"^undone \S+:\d+ (?P<code>[A-Z]+\d+) (?P<cat>\S+) (?P<rule>.+?): ", re.M)


def rule_name(m):
    """`<category>/<rule>` of a fixed or undone line; `-/<code>` for a line of the format without categories."""
    return f"{m.group('cat')}/{m.group('rule')}" if m.group("cat") else f"-/{m.group('code')}"


def fix_summary(text):
    fixed = list(FIXED.finditer(text))
    applied = [m.group("code") for m in fixed]
    tocheck = re.findall(r"^to check \S+:\d+ (\S+), not applied:$", text, re.M)
    if re.search(r"^refused: ", text, re.M):
        result = "refused"
    elif re.search(r"^nothing to fix", text, re.M):
        result = "compiles-already"
    elif re.search(r" compiles after \d+", text, re.M):
        result = "compiles"
    elif re.search(r" still fails after ", text, re.M):
        result = "still-fails"
    else:
        result = "other"
    return result, applied, tocheck, [rule_name(m) for m in fixed], [rule_name(m) for m in UNDONE.finditer(text)]


def summarize(row, out):
    case = os.path.join(out, "files", row["id"])
    read = lambda n: open(os.path.join(case, n), encoding="utf-8", errors="replace").read() \
        if os.path.isfile(os.path.join(case, n)) else ""
    before, fix, after = read("before.txt"), read("fix.txt"), read("after.txt")
    result, applied, tocheck, rules, undone = fix_summary(fix)
    name = "app.fletx" if row["kind"] == ".fletx" else "candidate.flet"
    a = open(os.path.join(case, "original" + row["kind"]), "rb").read()
    b = open(os.path.join(case, name), "rb").read()
    after_codes = diag_codes(after)
    return {
        "before_codes": ",".join(diag_codes(before)) or "-",
        "fix_result": result, "applied": str(len(applied)), "applied_codes": ",".join(applied) or "-",
        "tocheck": str(len(tocheck)), "tocheck_codes": ",".join(tocheck) or "-",
        "changed": "yes" if a != b else "no",
        "after_clean": "yes" if exit_of(after) == "0" and not after_codes else "no",
        "after_codes": ",".join(after_codes) or "-",
        "applied_rules": "|".join(rules) or "-", "undone": str(len(undone)), "undone_rules": "|".join(undone) or "-",
    }


# ---------------------------------------------------------------- grading

def grade_flet(items, suites, out, evals_cmd, parallel, limit):
    """items: list of (key, row, path). Grades each path with the evals tool. Returns key -> (outcome, code)."""
    results = {}
    by_suite = collections.defaultdict(list)
    for key, row, path in items:
        by_suite[row["gsuite"]].append((key, row, path))
    rules = os.path.join(out, "grade", "no-rules.json")
    os.makedirs(os.path.dirname(rules), exist_ok=True)
    with open(rules, "w") as f:
        json.dump(EMPTY_RULES, f)
    for g, its in sorted(by_suite.items()):
        if g not in suites:
            for key, _, _ in its:
                results[key] = ("no-suite", "-")
            continue
        stamp = f"{g}-{int(time.time() * 1000)}"
        run = os.path.join(out, "grade", stamp, "run")
        target = os.path.join(out, "grade", stamp, "graded")
        os.makedirs(run)
        trial_of = {}
        counter = collections.Counter()
        with open(os.path.join(run, "results.jsonl"), "w", encoding="utf-8") as f:
            for key, row, path in its:
                counter[row["task"]] += 1
                n = counter[row["task"]]
                trial_of[(row["task"], n)] = key
                d = os.path.join(run, "attempts", "box", row["task"])
                os.makedirs(d, exist_ok=True)
                shutil.copy(path, os.path.join(d, f"t{n}-r1.flet"))
                f.write(json.dumps({"suite": g, "model": "box", "condition": "box", "task": row["task"],
                                    "category": "box", "trial": n,
                                    "rounds": [{"round": 1, "outcome": "compileError", "codes": []}]}) + "\n")
        try:
            subprocess.run(evals_cmd + ["repair", "--run", run, "--suite", suites[g], "--rules", rules,
                            "--out", target, "--parallel", str(parallel)], check=True, capture_output=True,
                           text=True, timeout=limit)
        except (subprocess.CalledProcessError, subprocess.TimeoutExpired) as e:
            log(f"grading {g} failed: {(getattr(e, 'stdout', '') or '')[-300:]} {(getattr(e, 'stderr', '') or '')[-300:]}")
            continue
        with open(os.path.join(target, "repair.jsonl"), encoding="utf-8") as f:
            for line in f:
                r = json.loads(line)
                key = trial_of.get((r["task"], r["trial"]))
                if key is None:
                    continue
                rem = r.get("remaining") or {}
                results[key] = (r.get("before") or "?", rem.get("code") or "-")
        shutil.rmtree(os.path.join(out, "grade", stamp), ignore_errors=True)
    return results


def grade_screen(row, path, suites, screen_frog, grader, limit):
    task = os.path.join(suites.get(row["gsuite"], ""), "tasks", row["task"])
    if not os.path.isdir(task):
        return ("no-suite", "-")
    env = dict(os.environ, FROG_SCREEN_FROG=screen_frog)
    try:
        p = subprocess.run([sys.executable, "-I", grader, path, task], env=env,
                           capture_output=True, text=True, errors="replace", timeout=limit)
    except subprocess.TimeoutExpired:
        return ("budgetExceeded", "Timeout")
    codes = re.findall(r"code: (\S+)", p.stdout + p.stderr)
    return (SCREEN_EXIT.get(p.returncode, f"exit{p.returncode}"), codes[0] if codes else "-")


# ---------------------------------------------------------------- main

def main(argv=None):
    here = os.path.dirname(os.path.abspath(__file__))
    p = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    p.add_argument("--corpus", required=True)
    p.add_argument("--frog-root", help="tree holding the Froglet-written frog and a built C# frog (the hosted path)")
    p.add_argument("--native-frog", help="a native frog executable: run it directly, one process per step")
    p.add_argument("--step-seconds", type=int, default=60, help="time limit of one step of the native frog")
    p.add_argument("--commit", default="", help="commit recorded in commit.txt with --native-frog "
                   "(default: the hex after `frog-` in its file name, else the file name)")
    p.add_argument("--out", required=True)
    p.add_argument("--work", default="/tmp/boxc/replay", help="where the CLI's sources are assembled (RAM)")
    p.add_argument("--frog", help="C# frog that hosts it (default: <frog-root>/Tools/FrogCli/bin/Debug/net10.0/frog)")
    p.add_argument("--screen-frog", default=os.path.expanduser("~/worktrees/p3-lookup/Tools/FrogCli/bin/Debug/net10.0/frog"))
    p.add_argument("--evals", default="dotnet " + os.path.expanduser(
        "~/worktrees/froglet-evals/Tools/FrogletEvals/bin/Debug/net10.0/Froglet.Evals.dll"),
        help="the command of the evals tool (its grader grades the .flet files)")
    p.add_argument("--screen-grader", default=os.path.join(here, "screen_grade.py"))
    p.add_argument("--stage", choices=("fix", "grade", "all"), default="all")
    p.add_argument("--batch", type=int, default=40)
    p.add_argument("--max-seconds", type=int, default=540)
    p.add_argument("--parallel", type=int, default=4)
    p.add_argument("--only", default="")
    a = p.parse_args(argv)
    native = os.path.abspath(os.path.expanduser(a.native_frog)) if a.native_frog else None
    if not native and not a.frog_root and a.stage != "grade":
        p.error("--frog-root is required without --native-frog")
    t_start = time.time()
    corpus = os.path.abspath(os.path.expanduser(a.corpus))
    out = os.path.abspath(os.path.expanduser(a.out))
    root = os.path.abspath(os.path.expanduser(a.frog_root)) if a.frog_root else ""
    frog = a.frog or os.path.join(root, "Tools", "FrogCli", "bin", "Debug", "net10.0", "frog")
    for d in ("files", "logs"):
        os.makedirs(os.path.join(out, d), exist_ok=True)
    rows = read_tsv(os.path.join(corpus, "index.tsv"))
    if a.only:
        keep = set(a.only.split(","))
        rows = [r for r in rows if r["id"] in keep]
    suites = {r["gsuite"]: r["folder"] for r in read_tsv(os.path.join(corpus, "suites.tsv"))} \
        if os.path.isfile(os.path.join(corpus, "suites.tsv")) else {}
    left = lambda: a.max_seconds - (time.time() - t_start)

    if a.stage in ("fix", "all") and native:
        work = os.path.abspath(os.path.expanduser(a.work))
        os.makedirs(work, exist_ok=True)
        m = re.search(r"frog-([0-9a-f]{7,40})$", os.path.basename(native))
        commit = a.commit or (m.group(1) if m else os.path.basename(native))
        with open(os.path.join(out, "commit.txt"), "w") as f:
            f.write(commit + "\n")
        pending = [r for r in rows if not os.path.isfile(os.path.join(out, "files", r["id"], "after.txt"))]
        log(f"fix: {len(pending)} files left, native frog {native}, commit {commit[:8]}")
        done = 0
        with open(os.path.join(out, "logs", "timeouts.tsv"), "a", encoding="utf-8") as late_log:
            for r in pending:
                if left() < a.step_seconds * 3 + 5:
                    break
                late = run_native(r, corpus, suites, out, native, work, a.step_seconds)
                if late:
                    late_log.write(f"{r['id']}\t{','.join(late)}\n")
                    late_log.flush()
                    log(f"fix: {r['id']} timed out at {','.join(late)}")
                done += 1
                if done % 50 == 0 or done == len(pending):
                    log(f"fix: {done} of {len(pending)} in {time.time() - t_start:.0f} s")
        if done < len(pending):
            log(f"fix: {len(pending) - done} files left for the next call")
            return 3

    if a.stage in ("fix", "all") and not native:
        work = os.path.abspath(os.path.expanduser(a.work))
        os.makedirs(work, exist_ok=True)
        src, commit = assemble(root, work)
        with open(os.path.join(out, "commit.txt"), "w") as f:
            f.write(commit + "\n")
        home = os.path.join(work, "home")
        os.makedirs(home, exist_ok=True)
        pending = [r for r in rows if not os.path.isfile(os.path.join(out, "files", r["id"], "after.txt"))]
        failed_once = set()
        log(f"fix: {len(pending)} files left, commit {commit[:8]}")
        while pending and left() > 60:
            batch = pending[:a.batch]
            done, secs = run_batch(batch, corpus, suites, out, src, frog, home, max(60, int(left()) - 10))
            log(f"fix batch: {len(done)} of {len(batch)} in {secs:.0f} s")
            if not done:
                # The first file of the batch stops the hosted run: record it as a crash and go on.
                bad = batch[0]["id"]
                if bad in failed_once:
                    case = os.path.join(out, "files", bad)
                    for part in ("before", "fix", "after"):
                        with open(os.path.join(case, part + ".txt"), "w") as f:
                            f.write("exit crash\n")
                    log(f"fix: {bad} stops the hosted frog, recorded as a crash")
                failed_once.add(bad)
                a.batch = 1
            pending = [r for r in pending if r["id"] not in done and
                       not os.path.isfile(os.path.join(out, "files", r["id"], "after.txt"))]
        if pending:
            log(f"fix: {len(pending)} files left for the next call")
            return 3

    if a.stage in ("grade", "all"):
        gpath = os.path.join(out, "grades.tsv")
        grades = {}
        if os.path.isfile(gpath):
            for r in read_tsv(gpath):
                grades[(r["id"], r["which"])] = (r["outcome"], r["code"])
        todo = []
        for r in rows:
            case = os.path.join(out, "files", r["id"])
            if not os.path.isfile(os.path.join(case, "after.txt")):
                continue
            s = summarize(r, out)
            name = "app.fletx" if r["kind"] == ".fletx" else "candidate.flet"
            if (r["id"], "after") not in grades:
                todo.append(((r["id"], "after"), r, os.path.join(case, name)))
            if s["changed"] == "yes" and (r["id"], "before") not in grades:
                todo.append(((r["id"], "before"), r, os.path.join(case, "original" + r["kind"])))
        log(f"grade: {len(todo)} files to grade")
        new = {}
        flets = [t for t in todo if t[1]["kind"] == ".flet"]
        for i in range(0, len(flets), 150):
            if left() < 60:
                break
            new.update(grade_flet(flets[i:i + 150], suites, out, shlex.split(a.evals), a.parallel,
                                  max(60, int(left()))))
            log(f"grade: {len(new)} graded")
        for key, r, path in [t for t in todo if t[1]["kind"] == ".fletx"]:
            if left() < 30:
                break
            new[key] = grade_screen(r, path, suites, os.path.expanduser(a.screen_frog), a.screen_grader, 90)
        grades.update(new)
        with open(gpath, "w", encoding="utf-8") as f:
            f.write("id\twhich\toutcome\tcode\n")
            for (i, w), (o, c) in sorted(grades.items()):
                f.write(f"{i}\t{w}\t{o}\t{c}\n")
        if len(new) < len(todo):
            log(f"grade: {len(todo) - len(new)} left for the next call")
            return 3

    # replay.tsv from whatever is complete.
    grades = {}
    gpath = os.path.join(out, "grades.tsv")
    if os.path.isfile(gpath):
        for r in read_tsv(gpath):
            grades[(r["id"], r["which"])] = (r["outcome"], r["code"])
    n = 0
    with open(os.path.join(out, "replay.tsv"), "w", encoding="utf-8") as f:
        f.write("\t".join(REPLAY_COLUMNS) + "\n")
        for r in rows:
            if not os.path.isfile(os.path.join(out, "files", r["id"], "after.txt")):
                continue
            s = summarize(r, out)
            ga = grades.get((r["id"], "after"), ("-", "-"))
            gb = grades.get((r["id"], "before"), ("-", "-"))[0] if s["changed"] == "yes" else ga[0]
            vals = dict(r, **s, grade_after=ga[0], grade_after_code=ga[1], grade_before=gb)
            f.write("\t".join(vals.get(c, "-") for c in REPLAY_COLUMNS) + "\n")
            n += 1
    log(f"replay.tsv: {n} of {len(rows)} files")
    if n == len(rows) and a.stage == "all":
        log("replay complete")
    return 0


if __name__ == "__main__":
    sys.exit(main())
