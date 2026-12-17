"""Builds the corpus of the repair box: every stored first answer of a Froglet suite, failed or passed.

    python3 -I box_corpus.py --runs ~/evals-out --out ~/evals-out/box-corpus
                             [--evals-root <checkout>] [--heldout-cases <cases.tsv>] [--heldout-suite <folder>]

It walks the run folders under --runs (a run folder holds `results.jsonl` and
`attempts/<condition>/<task>/t<trial>-r<round>.flet` or `.fletx`) and takes the first answer (`t1-r1`) of every
task and condition. It skips, without opening them:

- the exam: every run folder of the suite `froglet-exam` (EXAM_RUN_PREFIXES), and any results line whose suite is
  `froglet-exam`;
- the eight tasks of `froglet-wide` close to an exam task (CLOSE_TO_EXAM, from `suites/froglet-wide/README.md`):
  their answers are never opened, whatever the suite;
- Q4's agent runs, the box's own folders, the Python and HTML arms, the `.moss` styles suite, the `reference` model.

Identical files count once: a file's id is the start of the SHA-256 of its bytes, and `origins.tsv` lists every
place it came from. It writes `<out>/files/<id><ext>`, `<out>/index.tsv` (one line per file), `<out>/origins.tsv`,
`<out>/suites.tsv` (the suite folder that grades each grading suite) and the suites it has to build under
`<out>/suites/`. Halves are decided by task (see `half()`), so every answer to one task is on one side.

Stored answers are programs a model wrote: this script copies and counts them and never runs one. It prints counts
only. Standard library only.
"""

import argparse
import collections
import hashlib
import json
import os
import shutil
import subprocess
import sys

# The eight tasks of froglet-wide that ask for much the same program as an exam task
# (suites/froglet-wide/README.md, "Tasks close to an exam task"). Their answers are never opened.
CLOSE_TO_EXAM = (
    "strings-caesar-shift",
    "strings-count-occurrences",
    "strings-run-length",
    "classes-int-stack",
    "lists-rotate",
    "lists-sorted-union",
    "enums-compass",
    "generics-max-by",
)

# Run folders (relative to --runs) that are never entered.
EXAM_RUN_PREFIXES = (
    "20261216-exam",          # 20261216-exam, 20261216-exam-reference and any other 20261216-exam* folder
    "exam-reference-draft",
    "20261217-q1/froglet-exam",
    "20261216-haiku45/exam",
)
OTHER_SKIPPED_PREFIXES = (
    "20261217-q4",            # Q4: agent runs, not first answers to a prompt
    "20261216-box-check",     # replays of the C# repair box
    "box-corpus",             # this script's own output
)
EXAM_SUITE = "froglet-exam"
SKIPPED_SUITES = ("froglet-styles",)   # the model writes a .moss style sheet: frog fix has no MOSS repair
KINDS = (".flet", ".fletx")

# Halves. Tasks whose failures already served to write rules or text lines are train.
TRAIN_GSUITES = ("heldout", "q3", "froglet-screens")
TEST_GSUITES = ("froglet-screens-2",)

INDEX_COLUMNS = ("id", "suite", "task", "model", "condition", "outcome", "code", "kind", "half", "gsuite",
                 "origins", "tasks")
ORIGIN_COLUMNS = ("id", "run", "suite", "gsuite", "task", "model", "condition", "trial", "outcome", "code")


def refuse(message):
    print("box_corpus: " + message, file=sys.stderr)
    sys.exit(2)


def under(rel, prefixes):
    rel = rel.replace(os.sep, "/")
    return any(rel == p or rel.startswith(p + "/") for p in prefixes)


def skipped_folder(rel):
    rel = rel.replace(os.sep, "/")
    if rel == ".":
        return False
    if rel.startswith("20261216-exam"):
        return True
    return under(rel, EXAM_RUN_PREFIXES) or under(rel, OTHER_SKIPPED_PREFIXES)


def find_runs(runs):
    """Yields (relative folder, results path) for every run folder, never entering a skipped one."""
    for folder, dirs, files in os.walk(runs):
        rel = os.path.relpath(folder, runs)
        if skipped_folder(rel):
            dirs[:] = []
            continue
        dirs[:] = sorted(d for d in dirs if d != "attempts" and not skipped_folder(os.path.join(rel, d)))
        if "results.jsonl" in files:
            yield rel.replace(os.sep, "/"), os.path.join(folder, "results.jsonl")


def froglet_suite(suite):
    if not suite or suite == EXAM_SUITE or "exam" in suite:
        return False
    if suite in SKIPPED_SUITES:
        return False
    return suite.startswith("froglet-")


def gsuite_of(run_rel, suite):
    """The suite that grades an answer: the same name may hold different tasks in two trials."""
    if run_rel.startswith("20261217-heldout"):
        return "heldout"
    if suite.startswith("froglet-q3-"):
        return "q3"
    return suite


def task_hash_half(task):
    return "train" if hashlib.sha256(("box-half:" + task).encode()).digest()[0] % 2 == 0 else "test"


def half(gsuite, task, forced_train):
    if gsuite in TRAIN_GSUITES or task in forced_train:
        return "train"
    if gsuite in TEST_GSUITES:
        return "test"
    return task_hash_half(task)


def read_heldout_map(path):
    """J1 tasks whose stored failures are the held-out cases: their failures served to write rules."""
    tasks = set()
    if not path or not os.path.isfile(path):
        return tasks
    with open(path, encoding="utf-8") as f:
        head = f.readline().rstrip("\n").split("\t")
        if "task" not in head:
            refuse(f"{path}: no 'task' column")
        i = head.index("task")
        for line in f:
            cols = line.rstrip("\n").split("\t")
            if len(cols) > i:
                tasks.add(cols[i])
    return tasks


def collect(runs):
    """Returns (origins, counters). An origin: dict with the columns of ORIGIN_COLUMNS plus 'path' and 'kind'."""
    origins = []
    skipped = collections.Counter()
    for rel, results in find_runs(runs):
        folder = os.path.dirname(results)
        with open(results, encoding="utf-8") as f:
            lines = [l for l in f if l.strip()]
        for line in lines:
            try:
                row = json.loads(line)
            except ValueError:
                skipped["unreadable line"] += 1
                continue
            suite = row.get("suite") or ""
            task = row.get("task") or ""
            if suite == EXAM_SUITE:
                skipped["exam line"] += 1
                continue
            if task in CLOSE_TO_EXAM:
                skipped["close to the exam"] += 1
                continue
            if not froglet_suite(suite):
                skipped["not a Froglet suite"] += 1
                continue
            if row.get("model") == "reference":
                skipped["reference model"] += 1
                continue
            if int(row.get("trial") or 1) != 1:
                skipped["trial other than 1"] += 1
                continue
            rounds = row.get("rounds") or []
            first = rounds[0] if rounds else {}
            condition = row.get("condition") or ""
            base = os.path.join(folder, "attempts", condition, task, "t1-r1")
            path = next((base + k for k in KINDS if os.path.isfile(base + k)), None)
            if path is None:
                skipped["no stored file (" + (first.get("outcome") or "?") + ")"] += 1
                continue
            codes = first.get("codes") or []
            origins.append({
                "run": rel, "suite": suite, "gsuite": gsuite_of(rel, suite), "task": task,
                "model": row.get("model") or "", "condition": condition, "trial": "1",
                "outcome": first.get("outcome") or "", "code": codes[0] if codes else "-",
                "path": path, "kind": os.path.splitext(path)[1],
            })
    return origins, skipped


def build_suites(out, evals_root, gsuites, heldout_suite):
    """Writes suites.tsv: grading suite -> folder. Builds the ones that are not in the repository."""
    suites_dir = os.path.join(out, "suites")
    os.makedirs(suites_dir, exist_ok=True)
    root = os.path.join(evals_root, "Tools", "FrogletEvals")
    scripts = os.path.join(root, "scripts")
    table = {}
    for g in sorted(gsuites):
        if g == "q3":
            target = os.path.join(suites_dir, "q3")
            if not os.path.isdir(target):
                subprocess.run([sys.executable, "-I", os.path.join(scripts, "q3_suite.py"), "--out", target,
                                "--cases", os.path.join(root, "trials", "q3", "cases")],
                               check=True, stdout=subprocess.DEVNULL)
            table[g] = os.path.join(target, "today")
        elif g == "heldout":
            target = os.path.join(suites_dir, "heldout")
            if not os.path.isdir(target):
                if not heldout_suite or not os.path.isdir(heldout_suite):
                    print(f"warning: no held-out suite at {heldout_suite}: its answers cannot be graded")
                    continue
                shutil.copytree(heldout_suite, target)
            table[g] = target
        elif g.startswith("froglet-blind-"):
            seed = g.rsplit("-", 1)[1]
            target = os.path.join(suites_dir, g)
            if not os.path.isdir(target):
                subprocess.run([sys.executable, "-I", os.path.join(scripts, "draw_suite.py"), "--families",
                                os.path.join(root, "blind", "families"), "--seed", seed, "--per-family", "10",
                                "--out", target], check=True, stdout=subprocess.DEVNULL)
            table[g] = target
        else:
            target = os.path.join(root, "suites", g)
            if g == EXAM_SUITE or not os.path.isdir(target):
                print(f"warning: no suite folder for {g}")
                continue
            table[g] = target
    with open(os.path.join(out, "suites.tsv"), "w", encoding="utf-8") as f:
        f.write("gsuite\tfolder\n")
        for g, folder in sorted(table.items()):
            f.write(f"{g}\t{os.path.abspath(folder)}\n")
    return table


def main(argv=None):
    p = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    p.add_argument("--runs", required=True)
    p.add_argument("--out", required=True)
    p.add_argument("--evals-root", default=os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", "..")),
                   help="checkout holding Tools/FrogletEvals (suites, blind families, q3 cases)")
    p.add_argument("--heldout-cases", default="/tmp/heldout/cases-x/cases.tsv")
    p.add_argument("--heldout-suite", default="/tmp/heldout/suites/today")
    p.add_argument("--no-suites", action="store_true", help="do not write suites.tsv (tests)")
    a = p.parse_args(argv)
    if not CLOSE_TO_EXAM or len(CLOSE_TO_EXAM) != 8 or not EXAM_RUN_PREFIXES:
        refuse("the exclusion of the exam is empty or incomplete: refusing to run")
    runs = os.path.abspath(os.path.expanduser(a.runs))
    out = os.path.abspath(os.path.expanduser(a.out))
    if not os.path.isdir(runs):
        refuse(f"no folder {runs}")
    os.makedirs(os.path.join(out, "files"), exist_ok=True)

    # The held-out map: keep a copy beside the corpus, so a rerun after /tmp is cleared decides the same halves.
    kept_map = os.path.join(out, "heldout-cases.tsv")
    if a.heldout_cases and os.path.isfile(a.heldout_cases):
        shutil.copyfile(a.heldout_cases, kept_map)
    forced_train = read_heldout_map(kept_map)

    origins, skipped = collect(runs)
    by_id = collections.OrderedDict()
    for o in sorted(origins, key=lambda o: (o["run"], o["suite"], o["condition"], o["task"])):
        with open(o["path"], "rb") as f:
            data = f.read()
        fid = hashlib.sha256(data).hexdigest()[:12]
        o["id"] = fid
        if fid not in by_id:
            by_id[fid] = [o]
            target = os.path.join(out, "files", fid + o["kind"])
            if not os.path.isfile(target):
                with open(target, "wb") as f:
                    f.write(data)
        else:
            by_id[fid].append(o)

    rows = []
    for fid, os_ in by_id.items():
        first = os_[0]
        tasks = sorted({(o["gsuite"], o["task"]) for o in os_})
        rows.append({
            "id": fid, "suite": first["suite"], "task": first["task"], "model": first["model"],
            "condition": first["condition"], "outcome": first["outcome"], "code": first["code"],
            "kind": first["kind"], "half": half(first["gsuite"], first["task"], forced_train),
            "gsuite": first["gsuite"], "origins": str(len(os_)), "tasks": str(len(tasks)),
        })
    with open(os.path.join(out, "index.tsv"), "w", encoding="utf-8") as f:
        f.write("\t".join(INDEX_COLUMNS) + "\n")
        for r in rows:
            f.write("\t".join(r[c] for c in INDEX_COLUMNS) + "\n")
    with open(os.path.join(out, "origins.tsv"), "w", encoding="utf-8") as f:
        f.write("\t".join(ORIGIN_COLUMNS) + "\n")
        for fid, os_ in by_id.items():
            for o in os_:
                f.write("\t".join(o[c] for c in ORIGIN_COLUMNS) + "\n")
    if not a.no_suites:
        build_suites(out, os.path.abspath(os.path.expanduser(a.evals_root)), {r["gsuite"] for r in rows},
                     a.heldout_suite)

    # Counts only.
    print(f"answers read: {len(origins)}; distinct files: {len(rows)}; in more than one place: "
          f"{sum(1 for r in rows if r['origins'] != '1')}; answering more than one task: "
          f"{sum(1 for r in rows if r['tasks'] != '1')}")
    for k, v in sorted(skipped.items()):
        print(f"skipped, {k}: {v}")
    for title, key in (("suite", "suite"), ("outcome", "outcome"), ("half", "half"), ("kind", "kind")):
        c = collections.Counter(r[key] for r in rows)
        print(f"per {title}: " + ", ".join(f"{k} {v}" for k, v in sorted(c.items())))
    c = collections.Counter((r["half"], r["kind"], "passed" if r["outcome"] == "passed" else "failed") for r in rows)
    print("per half, kind and first outcome: " + ", ".join(f"{h} {k} {o} {v}" for (h, k, o), v in sorted(c.items())))
    tasks = collections.Counter(r["half"] for r in {(r["gsuite"], r["task"]): r for r in rows}.values())
    print("tasks per half: " + ", ".join(f"{k} {v}" for k, v in sorted(tasks.items())))
    return 0


if __name__ == "__main__":
    sys.exit(main())
