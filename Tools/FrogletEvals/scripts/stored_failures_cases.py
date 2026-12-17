"""Lays the stored first answers of a run that did not compile out as cases for q3_suite.py.

    stored_failures_cases.py --run <folder> --suite <folder> --frog "<command>" --out <new folder>

The fair test of the compiler's messages (DESIGN-AI-FIRST.md, P3.4): the messages are judged on failures nobody
looked at while writing them. `--run` is what `frog-evals run --out` wrote for one suite: `results.jsonl` and
`attempts/<condition>/<task>/t<trial>-r1.flet`. `--suite` is the suite that run used (`tasks/<task>/prompt.md`,
`solution.flet`, `driver.flet` when the task has one).

Every first answer whose outcome is `compileError` becomes a case `<out>/<code>-<nn>/`, where the code is the
first one the harness stored for that answer and `nn` counts the cases of that code, in the order of
(condition, task, trial):

    statement.md   the task's prompt.md
    solution.flet  the task's reference solution, and driver.flet when the task has one
    failing.flet   the stored answer
    today.txt      what the compiler named by --frog prints for `check candidate.flet` on that answer
    new.txt        a copy of today.txt: q3_suite.py asks for the file, and that arm is not run in this trial
    expected.txt   what the reference solution prints on that compiler, after the driver's marker when the
                   task has a driver

`<out>/cases.tsv` lists case, condition, task, trial and code. An answer with no stored code, or whose file is
missing, or whose reference does not run, is counted and left out. More than 99 cases of one code are refused: a case name has two digits.

Stored answers are a model's answers to judge tasks. The script copies and counts them and prints codes and
counts only, never a line of an answer or of a message; `--out` belongs outside the repository. No model is
called. Then:

    Tools/FletSelfHost/tests/q3_messages.sh --cases <out> --out <built> --format agent   (the compiler's messages)
    q3_suite.py --cases <out> --out <suites> --built <built>                             (suites today and built)

Standard library only. Exit code 2 when a request is refused (the message says why).
"""

import argparse
import json
import os
import shlex
import shutil
import subprocess
import sys
import tempfile

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import q3_suite  # noqa: E402

CANDIDATE = "candidate.flet"  # the name the harness gives the model's file (FrogletGrader)
PER_CODE = 99


class Refused(Exception):
    """A request that cannot be done; the message says why."""


def read_rows(run):
    path = os.path.join(run, "results.jsonl")
    if not os.path.isfile(path):
        raise Refused(f"'{run}' has no results.jsonl: --run is the folder a run wrote for one suite.")
    with open(path, encoding="utf-8") as file:
        return [json.loads(line) for line in file if line.strip()]


def failures(rows):
    """[(condition, task, trial, code or None)] of the first answers that did not compile, sorted."""
    found = []
    for row in rows:
        rounds = row.get("rounds") or []
        if not rounds or rounds[0].get("outcome") != "compileError":
            continue
        codes = rounds[0].get("codes") or []
        found.append((row["condition"], row["task"], int(row.get("trial", 1)), codes[0] if codes else None))
    return sorted(found, key=lambda item: (item[0], item[1], item[2]))


def compiler_message(frog, answer):
    """What `<frog> check candidate.flet` prints for the answer, run in a folder of its own."""
    scratch = tempfile.mkdtemp(prefix="stored-failure-")
    try:
        shutil.copyfile(answer, os.path.join(scratch, CANDIDATE))
        done = subprocess.run(frog + ["check", CANDIDATE], cwd=scratch, stdout=subprocess.PIPE,
                              stderr=subprocess.STDOUT, timeout=300)
        return done.returncode, done.stdout.decode("utf-8", errors="replace")
    finally:
        shutil.rmtree(scratch, ignore_errors=True)


def reference_lines(frog, task_folder):
    """The lines the task's solution prints, as the harness compares them; None when it does not run."""
    driver_path = os.path.join(task_folder, "driver.flet")
    driver = q3_suite.read_text(driver_path) if os.path.isfile(driver_path) else None
    scratch = tempfile.mkdtemp(prefix="stored-failure-")
    try:
        q3_suite.write_text(os.path.join(scratch, "solution.flet"),
                            q3_suite.composed(q3_suite.read_text(os.path.join(task_folder, "solution.flet")), driver))
        status, output = q3_suite.run(frog, ["run", "solution.flet"], scratch)
    finally:
        shutil.rmtree(scratch, ignore_errors=True)
    return q3_suite.checked_lines(output, driver is not None) if status == 0 else None


def write_cases(run, suite, frog, out):
    """Writes the cases and cases.tsv; returns ({code: count}, {reason: count of answers left out})."""
    if os.path.exists(out):
        raise Refused(f"'{out}' already exists: the cases are written to a new folder only.")
    tasks = os.path.join(suite, "tasks")
    if not os.path.isdir(tasks):
        raise Refused(f"'{suite}' has no tasks folder: --suite is the suite the run used.")
    per_code, left_out, lines, references = {}, {}, [], {}
    for condition, task, trial, code in failures(read_rows(run)):
        answer = os.path.join(run, "attempts", condition, task, f"t{trial}-r1.flet")
        task_folder = os.path.join(tasks, task)
        reason = ("no stored code" if code is None else
                  "no stored answer" if not os.path.isfile(answer) else
                  "task not in the suite" if not os.path.isfile(os.path.join(task_folder, "prompt.md")) else None)
        if reason is None:
            status, message = compiler_message(frog, answer)
            if status == 0:
                reason = "compiles now"
        if reason is None:
            if task not in references:
                references[task] = reference_lines(frog, task_folder)
            if not references[task]:
                reason = "reference does not run"
        if reason is not None:
            left_out[reason] = left_out.get(reason, 0) + 1
            continue
        per_code[code] = per_code.get(code, 0) + 1
        if per_code[code] > PER_CODE:
            raise Refused(f"More than {PER_CODE} answers stop on {code}: a case name has two digits.")
        case = f"{code}-{per_code[code]:02d}"
        folder = os.path.join(out, case)
        os.makedirs(folder)
        shutil.copyfile(os.path.join(task_folder, "prompt.md"), os.path.join(folder, "statement.md"))
        shutil.copyfile(os.path.join(task_folder, "solution.flet"), os.path.join(folder, "solution.flet"))
        if os.path.isfile(os.path.join(task_folder, "driver.flet")):
            shutil.copyfile(os.path.join(task_folder, "driver.flet"), os.path.join(folder, "driver.flet"))
        shutil.copyfile(answer, os.path.join(folder, "failing.flet"))
        for name in ("today.txt", "new.txt"):
            with open(os.path.join(folder, name), "w", encoding="utf-8", newline="") as file:
                file.write(message)
        with open(os.path.join(folder, "expected.txt"), "w", encoding="utf-8", newline="\n") as file:
            file.write("\n".join(references[task]) + "\n")
        lines.append("\t".join((case, condition, task, str(trial), code)))
    if not lines:
        raise Refused("No stored answer became a case.")
    with open(os.path.join(out, "cases.tsv"), "w", encoding="utf-8", newline="\n") as file:
        file.write("case\tcondition\ttask\ttrial\tcode\n" + "\n".join(lines) + "\n")
    return per_code, left_out


def main(argv=None):
    parser = argparse.ArgumentParser(description="Stored answers that did not compile, as cases for q3_suite.py.")
    parser.add_argument("--run", required=True)
    parser.add_argument("--suite", required=True)
    parser.add_argument("--frog", required=True, help='the compiler\'s command, such as "dotnet .../frog.dll"')
    parser.add_argument("--out", required=True)
    options = parser.parse_args(argv)
    try:
        per_code, left_out = write_cases(options.run, options.suite, shlex.split(options.frog), options.out)
    except Refused as refused:
        print(f"stored_failures_cases: {refused}", file=sys.stderr)
        return 2
    for code in sorted(per_code, key=lambda item: (-per_code[item], item)):
        print(f"{code}\t{per_code[code]}")
    for reason in sorted(left_out):
        print(f"left out, {reason}\t{left_out[reason]}")
    print(f"{sum(per_code.values())} cases written to {options.out}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
