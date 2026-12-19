"""The qwen compiler audit, step 3: compares what every engine did with every program (run_engines.sh's job folders)
against the C# reference (`frog run --vm`) and lists the disagreements.

    python3 -I compare.py <jobs folder> [--md <file>] [--tsv <file>]

A program is "valid" when the C# frog ran it (exit 0, or a run-time error it reports with a FLET code). For each other
engine a cell is: same, differs (first differing line), refused <code>, crashes, or skipped. A program the C# frog
refused at compile time is compared with the Froglet-written frog's `check`: both refusing is the model's mistake
(not a finding); one refusing and the other accepting is a candidate finding.
"""
import argparse
import os
import re
import sys

ENGINES = ["fletvm", "llvm", "web", "jvm"]


def read(path, default=""):
    try:
        with open(path, encoding="utf-8", errors="replace") as f:
            return f.read()
    except OSError:
        return default


def first_diff(a, b):
    la, lb = a.splitlines(), b.splitlines()
    for i in range(max(len(la), len(lb))):
        x = la[i] if i < len(la) else "<none>"
        y = lb[i] if i < len(lb) else "<none>"
        if x != y:
            return f"line {i + 1}: < {x[:80]} | > {y[:80]}"
    return ""


def tag(job, engine, ref):
    """A hint for triage: the cause a known finding or a documented gap gives this engine's difference."""
    err = read(os.path.join(job, engine + ".d", "stderr"))
    got = read(os.path.join(job, engine + ".txt"))
    if engine == "jvm" and "FLETJVM1001" in read(os.path.join(job, "jvm.cell")):
        return "known: FletJvm does not translate this yet (FLETJVM1001)"
    if engine == "web":
        if "not in the page written by this frog yet" in err or "not in the web build yet" in err:
            return "known: web runtime says not yet (FLET3301/FLETJS005)"
        if ref.replace("[exit 2]", "[exit 1]") == got:
            return "known: harness, node ends an uncaught Froglet error with status 1 (a page has no status)"
        if "found String and Null" in err or "reading 'n')" in err:
            return "W-error-fields? (Error code/message read null, or print of an Error)"
        for a, b in zip(ref.splitlines(), got.splitlines()):
            if a != b:
                if " null" in b and ("FLET" in a or "null" not in a):
                    return "W-error-fields? (null where the reference has a value)"
                break
    return ""


def first_diagnostic(path):
    """The first error of a compiler's output: its code and line:column."""
    text = read(path)
    code = re.search(r"^error (FLET[A-Z]*\d+)", text, re.M)
    where = re.search(r"-->\s*\S*?main\.flet:(\d+:\d+)", text)
    return (code.group(1) if code else "", where.group(1) if where else "")


def classify(job):
    ref_cell = read(os.path.join(job, "csvm.cell")).strip()
    ref = read(os.path.join(job, "csvm.txt"))
    check = read(os.path.join(job, "check.txt"))
    check_exit = read(os.path.join(job, "check.cell")).strip()
    row = {"csvm": ref_cell}
    if ref_cell.startswith("refused"):
        row["kind"] = "refused-by-csharp"
        row["check"] = check_exit
        row["diag"] = (first_diagnostic(os.path.join(job, "csvm.d", "stderr")),
                       first_diagnostic(os.path.join(job, "check.d", "stderr")))
        for e in ENGINES:
            c = read(os.path.join(job, e + ".cell")).strip()
            row[e] = c.split(":")[0] if c else "skipped"
        return row
    if ref_cell.startswith("crashes"):
        row["kind"] = "csharp-crash"
    else:
        row["kind"] = "valid"
    row["check"] = check_exit
    for e in ENGINES:
        c = read(os.path.join(job, e + ".cell")).strip()
        if not c:
            row[e] = "skipped"
        elif c == "ran":
            got = read(os.path.join(job, e + ".txt"))
            row[e] = "same" if got == ref else "differs: " + first_diff(ref, got)
        else:
            row[e] = c
        if row[e] != "same":
            row[e + "-tag"] = tag(job, e, ref)
    return row


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("jobs")
    ap.add_argument("--md")
    ap.add_argument("--tsv")
    ap.add_argument("--all", action="store_true", help="also print the differences a known gap explains")
    a = ap.parse_args()
    rows = []
    for name in sorted(os.listdir(a.jobs)):
        job = os.path.join(a.jobs, name)
        if os.path.isfile(os.path.join(job, "csvm.cell")):
            r = classify(job)
            r["program"] = name
            rows.append(r)
    lines = ["| program | C# vm | check | " + " | ".join(ENGINES) + " |", "|---" * (3 + len(ENGINES)) + "|"]
    tsv = []
    for r in rows:
        cells = [r["program"], r["csvm"], r.get("check", "")] + [r.get(e, "") for e in ENGINES]
        lines.append("| " + " | ".join(c.replace("|", "/") for c in cells) + " |")
        tsv.append("\t".join([r["kind"]] + cells))
    summary = {}
    for r in rows:
        summary[r["kind"]] = summary.get(r["kind"], 0) + 1
    out = "\n".join(lines) + "\n\n" + ", ".join(f"{k} {v}" for k, v in sorted(summary.items())) + "\n"
    if a.md:
        with open(a.md, "w", encoding="utf-8") as f:
            f.write(out)
    if a.tsv:
        with open(a.tsv, "w", encoding="utf-8") as f:
            f.write("\n".join(tsv) + "\n")
    # On standard output: only the rows worth a look.
    for r in rows:
        bad = [e for e in ENGINES if r.get(e) and r[e] != "same" and r[e] != "skipped"]
        if r["kind"] == "refused-by-csharp":
            accepted = r.get("check") == "exit 0"
            if accepted:
                print(f"{r['program']}: C# refuses ({r['csvm']}), Froglet-written check accepts")
            elif r["diag"][0] != r["diag"][1]:
                print(f"{r['program']}: first diagnostic differs: C# {r['diag'][0]}, Froglet-written check {r['diag'][1]}")
            continue
        if r.get("check") not in ("exit 0", "") and r["kind"] == "valid":
            print(f"{r['program']}: C# runs it, Froglet-written check says {r['check']}")
        for e in bad:
            hint = r.get(e + "-tag", "")
            if a.all or not hint.startswith("known"):
                print(f"{r['program']}: {e}: {r[e]}{'  [' + hint + ']' if hint else ''}")
    print(", ".join(f"{k} {v}" for k, v in sorted(summary.items())))
    return 0


if __name__ == "__main__":
    sys.exit(main())
