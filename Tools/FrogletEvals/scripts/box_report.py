"""Writes the scoreboard of the repair box from a replay: what `frog fix` saves today, and what it does not.

    python3 -I box_report.py --corpus ~/evals-out/box-corpus --replay <replay folder> --out <file.md>
                             [--pairs <corpus>/pairs] [--commit <id>]

Reads `<corpus>/index.tsv`, `<replay>/replay.tsv` and each file's outputs under `<replay>/files/<id>/`. Writes:

1. three figures, for `train` and `test`, `.flet` and `.fletx` apart: (a) failed first answers that check clean after
   `frog fix` and that pass their task; (b) passed first answers that `frog fix` changes, and that no longer pass;
   (c) failed answers that compile after the fix and still fail, with the one changed line when there is one;
2. the feed: per diagnostic code, failing and rescued answers in each half; the 40 most frequent shapes not rescued
   in `train` (count in train, count in test, one real line from train, and whether the diagnostic carries a
   `write:` line);
3. with --pairs, the table of the real repair pairs (box_pairs.py).

Lines of code are shown from the `train` half only; the `test` half gives counts and ids. Standard library only.
"""

import argparse
import collections
import difflib
import os
import re
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import box_pairs  # noqa: E402

DIAG = re.compile(r"^(?P<file>[^\s:]+):(?P<line>\d+):(?P<col>\d+) (?P<code>[A-Z]+\d+) (?P<msg>.*)$")
QUOTED = re.compile(r"'[^']*'|`[^`]*`|\"[^\"]*\"")
NUMBER = re.compile(r"\b\d+\b")
HALVES = ("train", "test")
KINDS = (".flet", ".fletx")
WINDOW = 3


def read_tsv(path):
    with open(path, encoding="utf-8") as f:
        head = f.readline().rstrip("\n").split("\t")
        return [dict(zip(head, l.rstrip("\n").split("\t"))) for l in f if l.strip()]


def read(path):
    if not os.path.isfile(path):
        return ""
    with open(path, encoding="utf-8", errors="replace") as f:
        return f.read()


def first_diag(text):
    """The first diagnostic of an agent-line output: (line, col, code, message, write line or None)."""
    lines = text.split("\n")
    for i, l in enumerate(lines):
        m = DIAG.match(l)
        if m:
            write = None
            for nxt in lines[i + 1:]:
                if DIAG.match(nxt) or not nxt.startswith("  "):
                    break
                if nxt.startswith("  write: "):
                    write = nxt[len("  write: "):]
            return int(m.group("line")), int(m.group("col")), m.group("code"), m.group("msg"), write
    return None


def message_shape(msg):
    msg = msg.split(". ")[0]
    return NUMBER.sub("N", QUOTED.sub("<…>", msg)).strip().rstrip(".")


def context_shape(source, line, col):
    lines = source.split("\n")
    if not (1 <= line <= len(lines)):
        return "", ""
    text = lines[line - 1]
    # Tokens with their start column, the window around the error position.
    toks, pos = [], 0
    for t in box_pairs.tokens(text):
        start = text.find(t, pos)
        toks.append((start + 1, t))
        pos = start + len(t)
    at = next((i for i, (c, _) in enumerate(toks) if c + len(_) > col - 1), len(toks) - 1) if toks else 0
    window = toks[max(0, at - WINDOW):at + WINDOW + 1]
    return " ".join(box_pairs.shape_tokens([t for _, t in window])), text.strip()[:120]


def pct(k, n):
    return f"{k} of {n}" if n else "0 of 0"


def one_line_diff(a, b):
    a, b = a.split("\n"), b.split("\n")
    ops = [o for o in difflib.SequenceMatcher(None, a, b, autojunk=False).get_opcodes() if o[0] != "equal"]
    if len(ops) == 1 and ops[0][0] == "replace" and ops[0][2] - ops[0][1] == 1 and ops[0][4] - ops[0][3] == 1:
        return a[ops[0][1]].strip(), b[ops[0][3]].strip()
    return None


def main(argv=None):
    p = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    p.add_argument("--corpus", required=True)
    p.add_argument("--replay", required=True)
    p.add_argument("--out", required=True)
    p.add_argument("--pairs")
    p.add_argument("--commit", default="")
    p.add_argument("--top", type=int, default=40)
    p.add_argument("--show-lines", action="store_true",
                   help="quote lines of train answers as examples (the default quotes none: shapes only)")
    a = p.parse_args(argv)
    corpus = os.path.abspath(os.path.expanduser(a.corpus))
    replay = os.path.abspath(os.path.expanduser(a.replay))
    rows = read_tsv(os.path.join(replay, "replay.tsv"))
    index = read_tsv(os.path.join(corpus, "index.tsv"))
    commit = a.commit or read(os.path.join(replay, "commit.txt")).strip()
    files = lambda r, n: os.path.join(replay, "files", r["id"], n)
    fixed_name = lambda r: "app.fletx" if r["kind"] == ".fletx" else "candidate.flet"
    failed = lambda r: r["outcome"] != "passed"
    passes = lambda r: r["grade_after"] == "passed"
    graded = lambda r: r["grade_after"] not in ("-", "no-suite", "")

    md = ["# The repair box: scoreboard", ""]
    md.append(f"Compiler measured: the Froglet-written `frog` of `integrate/ai-first-selfhost` at `{commit[:8]}`, "
              f"hosted on the C# `frog run --il`. Corpus: {len(index)} distinct first answers, {len(rows)} replayed. "
              "Each file: `frog check --format agent-line`, `frog fix` (certain repairs only), `frog check` again, "
              "then the fixed file graded by its task's grader (`.flet`: the evals tool's sandboxed grader; "
              "`.fletx`: `screen_grade.py`). No model was called.")
    md.append("")
    missing = sum(1 for r in rows if not graded(r))
    if missing:
        md.append(f"Not graded: {missing} files (no grade recorded).")
        md.append("")

    # ---- (a), (b) and (c)
    md += ["## The three figures", "",
           "(a) Failed first answers: how many check clean after `frog fix`, how many pass their task after it.",
           "(b) Passed first answers: how many `frog fix` changes, how many no longer pass after it (both must be 0).",
           "(c) Failed answers that compile after the fix (the grader says so) but still fail their task.", "",
           "| Half | Kind | Failed | (a) clean after fix | (a) pass after fix | Passed | (b) changed | (b) no longer pass | (c) compile, still fail |",
           "|---|---|---:|---:|---:|---:|---:|---:|---:|"]
    dangerous, still = [], []
    for h in HALVES:
        for k in KINDS:
            sel = [r for r in rows if r["half"] == h and r["kind"] == k]
            f = [r for r in sel if failed(r)]
            ok = [r for r in sel if not failed(r)]
            clean = sum(1 for r in f if r["after_clean"] == "yes")
            fp = sum(1 for r in f if passes(r))
            ch = [r for r in ok if r["changed"] == "yes"]
            lost = [r for r in ok if graded(r) and not passes(r)]
            c = [r for r in f if graded(r) and r["grade_after"] not in ("passed", "compileError")]
            dangerous += [(r, "changed") for r in ch] + [(r, "lost") for r in lost if r["changed"] == "no"]
            still += c
            md.append(f"| {h} | `{k}` | {len(f)} | {clean} | {fp} | {len(ok)} | {len(ch)} | "
                      f"{sum(1 for r in lost if r['changed'] == 'yes')} | {len(c)} |")
    md.append("")
    md.append("A passed answer that no longer passes although `frog fix` left it unchanged is not the box's doing "
              "(the grade of today differs from the stored one); such files are listed apart below.")
    md.append("")
    md.append("### (b) The passed answers that `frog fix` touched")
    md.append("")
    if not dangerous:
        md.append("None: `frog fix` changed no passed answer, and every passed answer still passes.")
    for r, why in dangerous:
        line = ""
        if a.show_lines and r["half"] == "train" and r["changed"] == "yes":
            d = one_line_diff(read(files(r, "original" + r["kind"])), read(files(r, fixed_name(r))))
            if d:
                line = f" `{d[0]}` became `{d[1]}`"
        what = (f"changed by fix ({r['applied_codes']}), grade after: {r['grade_after']}" if why == "changed"
                else f"unchanged by fix, but graded {r['grade_after']} today")
        md.append(f"- `{r['id']}` {r['half']} {r['gsuite']}/{r['task']}: {what}.{line}")
    md.append("")
    md.append("### (c) Compile after the fix, still fail their task")
    md.append("")
    if not still:
        md.append("None.")
    for r in sorted(still, key=lambda r: (r["half"], r["kind"], r["task"])):
        note = ""
        if r["changed"] == "no":
            note = "unchanged by `frog fix`: the answer was wrong anyway"
        elif r["grade_before"] not in ("compileError", "-"):
            note = (f"the original already compiled ({r['grade_before']}); fix applied {r['applied_codes']}: "
                    "the answer was wrong before the repair")
        else:
            note = f"compiled only after the repair ({r['applied_codes']})"
            if a.show_lines and r["half"] == "train":
                d = one_line_diff(read(files(r, "original" + r["kind"])), read(files(r, fixed_name(r))))
                if d:
                    note += f"; the one changed line: `{d[0]}` became `{d[1]}`"
        md.append(f"- `{r['id']}` {r['half']} `{r['kind']}` {r['gsuite']}/{r['task']}: now {r['grade_after']} "
                  f"({r['grade_after_code']}); {note}.")
    md.append("")

    # ---- What fix did
    md += ["## What `frog fix` did", "",
           "| Half | Kind | Failed answers | compiles after fix | still fails | refused | compiled already | other |",
           "|---|---|---:|---:|---:|---:|---:|---:|"]
    for h in HALVES:
        for k in KINDS:
            f = [r for r in rows if r["half"] == h and r["kind"] == k and failed(r)]
            c = collections.Counter(r["fix_result"] for r in f)
            md.append(f"| {h} | `{k}` | {len(f)} | {c['compiles']} | {c['still-fails']} | {c['refused']} | "
                      f"{c['compiles-already']} | {c['other']} |")
    md.append("")
    app = collections.Counter()
    for r in rows:
        if r["applied_codes"] != "-":
            for code in r["applied_codes"].split(","):
                app[(code, r["half"])] += 1
    if app:
        md.append("Repairs applied, per code (one file may hold several): " + ", ".join(
            f"{c} {app[(c, 'train')]} train / {app[(c, 'test')]} test" for c in sorted({c for c, _ in app})) + ".")
        md.append("")

    # ---- Per category and per rule (a replay of a `frog fix` that names its rules)
    named = [r for r in rows if r.get("applied_rules", "-") != "-" or r.get("undone_rules", "-") != "-"]
    if named:
        cats = collections.defaultdict(lambda: collections.Counter())
        rules = collections.defaultdict(lambda: collections.Counter())
        for r in named:
            kept = [x for x in r.get("applied_rules", "-").split("|") if x != "-"]
            back = [x for x in r.get("undone_rules", "-").split("|") if x != "-"]
            for x in kept:
                rules[x][("kept", r["half"])] += 1
            for x in back:
                rules[x][("undone", r["half"])] += 1
            for cat in sorted({x.split("/", 1)[0] for x in kept}):
                cats[cat][("files", r["half"])] += 1
                if failed(r) and r["grade_after"] == "passed":
                    cats[cat][("rescued", r["half"])] += 1
                if not failed(r) and r["grade_after"] != "passed":
                    cats[cat][("broken", r["half"])] += 1
        md += ["### Per category", "",
               "A file counts under each category that repaired at least one of its lines. Rescued: a failed answer "
               "that passes its task after `frog fix`. Broken: a passed answer that no longer passes.", "",
               "| Category | Files, train | Rescued, train | Broken, train | Files, test | Rescued, test | "
               "Broken, test |", "|---|---:|---:|---:|---:|---:|---:|"]
        for cat in sorted(cats):
            c = cats[cat]
            md.append(f"| {cat} | {c[('files', 'train')]} | {c[('rescued', 'train')]} | {c[('broken', 'train')]} | "
                      f"{c[('files', 'test')]} | {c[('rescued', 'test')]} | {c[('broken', 'test')]} |")
        md += ["", "### Per rule", "",
               "Repairs kept and repairs taken back (`undone`), one line of a file each.", "",
               "| Category | Rule | Kept, train | Undone, train | Kept, test | Undone, test |",
               "|---|---|---:|---:|---:|---:|"]
        for x in sorted(rules, key=lambda x: (-sum(rules[x].values()), x)):
            c = rules[x]
            cat, rule = x.split("/", 1)
            md.append(f"| {cat} | `{rule}` | {c[('kept', 'train')]} | {c[('undone', 'train')]} | "
                      f"{c[('kept', 'test')]} | {c[('undone', 'test')]} |")
        md.append("")

    # ---- The feed: per code
    md += ["## The feed", "", "### Per diagnostic code", "",
           "The first diagnostic of the Froglet-written `frog check` on the failed first answer (before the fix); "
           "rescued: passes its task after `frog fix`. Answers that compile but fail at run time or print a wrong "
           "result count under `(compiles)`.", "",
           "| Code | Failing, train | Rescued, train | Failing, test | Rescued, test |", "|---|---:|---:|---:|---:|"]
    per = collections.defaultdict(lambda: [0, 0, 0, 0])
    for r in rows:
        if not failed(r):
            continue
        codes = r["before_codes"].split(",")
        code = codes[0] if codes and codes[0] != "-" else "(compiles)"
        i = 0 if r["half"] == "train" else 2
        per[code][i] += 1
        per[code][i + 1] += passes(r)
    for code, v in sorted(per.items(), key=lambda kv: (-(kv[1][0] + kv[1][2]), kv[0])):
        md.append(f"| {code} | {v[0]} | {v[1]} | {v[2]} | {v[3]} |")
    md.append("")

    # ---- The feed: shapes
    shapes = collections.OrderedDict()
    for r in rows:
        if not failed(r) or passes(r):
            continue
        after = read(files(r, "after.txt"))
        d = first_diag(after)
        if d is None:
            continue
        line, col, code, msg, write = d
        ctx, example = context_shape(read(files(r, fixed_name(r))), line, col)
        key = (code, message_shape(msg), ctx)
        s = shapes.setdefault(key, {"train": 0, "test": 0, "example": "", "write": collections.Counter(),
                                    "kind": collections.Counter()})
        s[r["half"]] += 1
        s["kind"][r["kind"]] += 1
        if r["half"] == "train":
            if not s["example"]:
                s["example"] = example if a.show_lines else "-"
            if r["fix_result"] == "refused":
                s["write"]["refused"] += 1
            else:
                s["write"]["to check" if write else "none"] += 1
    top = sorted(((k, v) for k, v in shapes.items() if v["train"] > 0), key=lambda kv: (-kv[1]["train"], kv[0]))
    md += [f"### The {min(a.top, len(top))} most frequent shapes not rescued (train)", "",
           "A failed answer is not rescued when it does not pass its task after `frog fix`. Its shape is the first "
           "diagnostic left after the fix: the code, the message with quoted names and numbers replaced, and the "
           f"tokens around the error position ({WINDOW} on each side; identifiers `ID`, strings `STR`, numbers "
           "`NUM`, keywords and common type names kept). `write:` tells whether that diagnostic carries a `write:` "
           "line today: `to check` (the box knows a rewrite and does not dare), `none`, or `refused` (`frog fix` "
           "refused the whole file: more than 5 kinds of repair). Test: the count only.", "",
           f"Distinct shapes not rescued: {len(shapes)} ({len(top)} seen in train). Not rescued failed answers "
           f"with no diagnostic left (they compile and fail at run time or print a wrong result): "
           f"{sum(1 for r in rows if failed(r) and not passes(r) and first_diag(read(files(r, 'after.txt'))) is None)}.",
           "", "| # | Code | Message | Tokens | Train | Test | `write:` | Example (train) |",
           "|---:|---|---|---|---:|---:|---|---|"]
    for n, (k, v) in enumerate(top[:a.top], 1):
        w = ", ".join(f"{x} {c}" for x, c in v["write"].most_common())
        ex = v["example"].replace("|", "\\|").replace("`", "'")
        tok = k[2].replace("|", "\\|").replace("`", "'")
        msg = k[1].replace("|", "\\|")
        md.append(f"| {n} | {k[0]} | {msg} | `{tok}` | {v['train']} | {v['test']} | {w} | `{ex}` |")
    md.append("")

    # ---- Pairs
    if a.pairs and os.path.isfile(os.path.join(a.pairs, "pairs.tsv")):
        pairs = read_tsv(os.path.join(a.pairs, "pairs.tsv"))
        md += ["## Real repair pairs (for a line-level corrector)", "",
               "A pair is a first answer that failed at the compiler and the same model's later answer that passed "
               "(conditions with several rounds, and the held-out arms, whose broken file is the J1 first answer). "
               "Confined: every changed line is within two lines of a position the diagnostic reported.", "",
               "| Half | Pairs | Confined | Spread | No position | Median lines changed |", "|---|---:|---:|---:|---:|---:|"]
        for h in HALVES:
            sel = [r for r in pairs if r["half"] == h]
            c = collections.Counter(r["confined"] for r in sel)
            ls = sorted(int(r["lines_changed"]) for r in sel)
            med = ls[len(ls) // 2] if ls else 0
            md.append(f"| {h} | {len(sel)} | {c['confined']} | {c['spread']} | {c['no-position']} | {med} |")
        md.append("")
        per = collections.Counter((r["code"], r["half"]) for r in pairs)
        conf = collections.Counter(r["code"] for r in pairs if r["confined"] == "confined")
        md += ["| Code | Train | Test | Confined (both) |", "|---|---:|---:|---:|"]
        for code in sorted({c for c, _ in per}, key=lambda c: -(per[(c, 'train')] + per[(c, 'test')])):
            md.append(f"| {code} | {per[(code, 'train')]} | {per[(code, 'test')]} | {conf[code]} |")
        md.append("")
        groups = collections.OrderedDict()
        for r in pairs:
            if r["half"] != "train" or r["shape_before"] == "-":
                continue
            groups.setdefault((r["shape_before"], r["shape_after"]), []).append(r)
        best = sorted(groups.items(), key=lambda kv: -len(kv[1]))[:5]
        md += ["The five most frequent one-line corrections in train (same shape before and after):", ""]
        for (sb, sa), rs in best:
            r = rs[0]
            d = one_line_diff(read(os.path.join(a.pairs, r["id"], "broken" + r["kind"])),
                              read(os.path.join(a.pairs, r["id"], "fixed" + r["kind"])))
            if a.show_lines and d:
                md.append(f"- {len(rs)} × ({r['code']}): `{d[0]}` became `{d[1]}`")
            else:
                md.append(f"- {len(rs)} × ({r['code']}): `{sb}` became `{sa}` (shapes)")
        md.append("")
    with open(a.out, "w", encoding="utf-8") as f:
        f.write("\n".join(md).rstrip("\n") + "\n")
    print(f"written: {a.out}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
