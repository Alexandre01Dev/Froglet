"""The gate of the local corrector: a candidate model replaces the current one only when it does better on the judge.

    python3 -I corrector_gate.py --candidate <model.gguf | name> [--current <model>] [--limit N]
                                 [--state ~/evals-out/corrector/current.json] [--out ~/evals-out/corrector/gate]
    python3 -I corrector_gate.py --candidate-replier <program> --current-replier <program> ...   (no server)

The judge is the test half of the corpus: the stored answers that `frog fix` leaves broken (corrector_bench.py's
population, `.flet` files of the test half). Both models go through corrector_bench.py's stages, the same prompt
(the `diag` arm, whole file, prompt v3, three rounds) and its sandboxed grader. The candidate is promoted only when
it rescues strictly more files (they compile and pass their task's tests) and breaks no more files than the
current one (a file is broken further when the model's last candidate has more errors than the file it was given).

Promotion writes `--state` (the model path, both models' figures, the date, the previous model) and appends the
same line to `history.jsonl` beside it. It never deletes or moves a model. Without a state file the current model
is `--current` (default: the base model `1.5b` of corrector_bench.py).

`--candidate-replier` and `--current-replier` name programs that answer in place of a model server: each call
gets `{"messages": [...], "max_tokens": n}` as JSON on its standard input and writes the reply on its standard
output. That is how the gate is tested without a model. With a real model, one llama-server at a time is started
on 127.0.0.1 under `timeout` and stopped by its noted process id (corrector_bench.py's Server, its lock), at most
6 threads, and only when the load is under 9 and more than 6000 MB are available.

Figures are printed as numbers only: the files of the test half are read to count results, nothing else.
Exit code 0: promoted; 1: refused (the current model stays); 3: a stage did not finish in its time (run again, it
resumes); 4: another bench holds the server lock; 5: the machine is busy (load or memory); 2: a usage error.
"""

import argparse
import datetime
import hashlib
import json
import os
import shlex
import subprocess
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

import corrector_bench as cb  # noqa: E402

MAX_LOAD = 9.0
MIN_AVAILABLE_MB = 6000


def log(msg):
    print(msg, flush=True)


def machine_ok():
    """(ok, load, available MB): the limits under which a model server may start."""
    load = os.getloadavg()[0]
    avail = 0
    try:
        with open("/proc/meminfo") as f:
            for line in f:
                if line.startswith("MemAvailable:"):
                    avail = int(line.split()[1]) // 1024
    except OSError:
        pass
    return load < MAX_LOAD and avail > MIN_AVAILABLE_MB, load, avail


class Replier:
    """Stands in for the model server: a program that reads the chat on stdin and writes the reply on stdout."""

    def __init__(self, program):
        self.program = program
        self.hwm_kb = 0

    def wait_ready(self):
        return None

    def ask(self, system, user, max_tokens):
        lead = system if isinstance(system, list) else [{"role": "system", "content": system}]
        body = json.dumps({"messages": lead + [{"role": "user", "content": user}], "max_tokens": max_tokens})
        t0 = time.time()
        p = subprocess.run(shlex.split(self.program), input=body, capture_output=True, text=True, timeout=120)
        return p.stdout, time.time() - t0, len(body) // 4, len(p.stdout) // 4

    def stop(self):
        return None


def identity(model=None, replier=None):
    """A short key for a model file (path, size, date) or a replier program (its text): the run folder's name."""
    if replier:
        prog = shlex.split(replier)[-1]
        with open(prog, "rb") as f:
            digest = hashlib.sha1(f.read()).hexdigest()[:10]
        return f"replier-{os.path.basename(prog)}-{digest}"
    path = os.path.expanduser(cb.MODELS.get(model, model))
    st = os.stat(path)
    digest = hashlib.sha1(f"{os.path.abspath(path)}|{st.st_size}|{int(st.st_mtime)}".encode()).hexdigest()[:10]
    return f"{os.path.basename(path)}-{digest}"


def bench_args(a, model):
    """The options corrector_bench.py's stages read, as its own command line would set them."""
    return argparse.Namespace(
        model=model, arm="diag", mode="file", prompt="v3", table="", lock=a.lock, server=a.server,
        threads=a.threads, ctx=a.ctx, rounds=a.rounds, frog=a.frog, corpus=a.corpus, evals=a.evals,
        parallel=a.parallel, halves=("test",))


def run_model(a, label, model, replier, rows, left, grade_flet):
    """Correct and grade the judge population with one model. -> (figures, exit code)."""
    key = identity(model, replier)
    rundir = os.path.join(a.out, f"{key}-n{len(rows)}")
    os.makedirs(os.path.join(rundir, "files"), exist_ok=True)
    ba = bench_args(a, model if not replier else key)
    pending = [r for r in rows if not os.path.isfile(os.path.join(rundir, "files", r["id"], "result.json"))]
    if pending and not replier:
        ok, load, avail = machine_ok()
        if not ok:
            log(f"{label}: the machine is busy (load {load:.1f}, {avail} MB available); not starting a server")
            return None, 5
    try:
        code = cb.stage_correct(ba, rows, rundir, left, (lambda: Replier(replier)) if replier else None)
    except (OSError, RuntimeError, subprocess.SubprocessError) as e:  # a request timed out, the server died
        log(f"{label}: the correction stopped ({type(e).__name__}: {e}) at load {os.getloadavg()[0]:.1f}; "
            f"the files done are kept, run again to resume")
        return None, 3
    if code:
        return None, code
    code = cb.stage_grade(ba, rundir, left, grade_flet)
    if code:
        return None, code
    s = cb.summarize(rundir, "test")
    figures = {"model": os.path.expanduser(cb.MODELS.get(model, model)) if model else replier, "run": rundir,
               "tried": s["tried"], "rescued": s["passed"], "compile": s["clean"], "broke": s["worse"],
               "median_s": round(s["median_file_s"], 2)}
    log(f"{label}: {figures['rescued']} rescued of {figures['tried']} (compile {figures['compile']}), "
        f"{figures['broke']} broken further, median {figures['median_s']} s a file")
    return figures, 0


def decide(cand, cur):
    """Promote only with strictly more files rescued and no more files broken further."""
    if cand["tried"] != cur["tried"]:
        return False, "the two runs did not see the same files"
    if cand["rescued"] <= cur["rescued"]:
        return False, f"rescues {cand['rescued']}, not more than {cur['rescued']}"
    if cand["broke"] > cur["broke"]:
        return False, f"breaks {cand['broke']} files further, more than {cur['broke']}"
    return True, f"rescues {cand['rescued']} > {cur['rescued']} and breaks {cand['broke']} <= {cur['broke']}"


def main(argv=None, grade_flet=None):
    p = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    p.add_argument("--candidate", default="")
    p.add_argument("--candidate-replier", default="")
    p.add_argument("--current", default="")
    p.add_argument("--current-replier", default="")
    p.add_argument("--state", default="~/evals-out/corrector/current.json")
    p.add_argument("--out", default="~/evals-out/corrector/gate")
    p.add_argument("--corpus", default="~/evals-out/box-corpus")
    p.add_argument("--replay", default="~/evals-out/box-corpus/replay")
    p.add_argument("--frog", default="/tmp/natfrog/frog-2ccbf159")
    p.add_argument("--server", default="~/models/bin/llama-server")
    p.add_argument("--lock", default="/tmp/corrector-bench.lock")
    p.add_argument("--threads", type=int, default=6)
    p.add_argument("--ctx", type=int, default=4096)
    p.add_argument("--rounds", type=int, default=3)
    p.add_argument("--limit", type=int, default=0, help="only the first N files of the judge (a sample)")
    p.add_argument("--parallel", type=int, default=4)
    p.add_argument("--max-seconds", type=int, default=600)
    p.add_argument("--evals", default="dotnet " + os.path.expanduser(
        "~/worktrees/froglet-evals/Tools/FrogletEvals/bin/Debug/net10.0/Froglet.Evals.dll"))
    a = p.parse_args(argv)
    if a.threads > 6:
        p.error("at most 6 threads")
    if not (a.candidate or a.candidate_replier):
        p.error("--candidate or --candidate-replier is needed")
    for k in ("state", "out", "corpus", "replay"):
        setattr(a, k, os.path.abspath(os.path.expanduser(getattr(a, k))))
    os.makedirs(a.out, exist_ok=True)
    t0 = time.time()
    left = lambda: a.max_seconds - (time.time() - t0)

    state = None
    if os.path.isfile(a.state):
        with open(a.state, encoding="utf-8") as f:
            state = json.load(f)
    current, current_replier = a.current, a.current_replier
    if not current and not current_replier:
        if state and state.get("replier"):
            current_replier = state["replier"]
        else:
            current = state["model"] if state else "1.5b"

    rows = [r for r in cb.population(a.replay) if r["half"] == "test"]
    if a.limit:
        rows = rows[:a.limit]
    log(f"judge: {len(rows)} files of the test half that frog fix leaves broken")
    if not rows:
        log("judge: empty population; nothing decided")
        return 1

    cur, code = run_model(a, "current", current, current_replier, rows, left, grade_flet)
    if code:
        return code
    cand, code = run_model(a, "candidate", a.candidate, a.candidate_replier, rows, left, grade_flet)
    if code:
        return code
    ok, why = decide(cand, cur)
    log(("promoted: " if ok else "refused: ") + why)
    if not ok:
        return 1
    record = {"model": cand["model"] if a.candidate else "", "replier": a.candidate_replier,
              "date": datetime.datetime.now().isoformat(timespec="seconds"), "judge_files": len(rows),
              "candidate": cand, "previous": cur}
    os.makedirs(os.path.dirname(a.state), exist_ok=True)
    tmp = a.state + ".tmp"
    with open(tmp, "w", encoding="utf-8") as f:
        json.dump(record, f, indent=1)
    os.replace(tmp, a.state)
    with open(os.path.join(os.path.dirname(a.state), "history.jsonl"), "a", encoding="utf-8") as f:
        f.write(json.dumps(record) + "\n")
    log(f"state: {a.state} names {record['model'] or record['replier']}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
