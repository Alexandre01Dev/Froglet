"""Assembles and checks trial Q3 of DESIGN-AI-FIRST.md: today's compiler message against a proposed one.

    q3_suite.py --out <new folder> [--cases <folder>] [--built <folder>]
    q3_suite.py --check --frog "<command>" [--cases <folder>]

A case is a folder `trials/q3/cases/<code>-<nn>/` (see `trials/q3/README.md`): `statement.md`, `solution.flet`,
`driver.flet` when the statement asks for a function, `failing.flet` (a plausible wrong answer whose first
diagnostic is the case's code), `today.txt` (what `frog check` prints for it, the file named `candidate.flet`),
`new.txt` (the proposed message, three lines at most) and `expected.txt` (what the solution prints, after the
driver's marker when there is a driver).

`--out` writes two suites the harness reads with `--suite`: `<out>/today` and `<out>/new`. Each holds the cases as
tasks, the `suite.json` of `suites/froglet-core` (renamed) and its `bare` condition. A task's prompt is the
statement, the failing program, the compiler's message of that arm and one line asking for the corrected program;
the two suites differ in that message only. `<out>` must not exist. Nothing is run and no model is called.

`--built <folder>` adds a third suite, `<out>/built`: the same tasks with the message a compiler really printed,
read from `<folder>/<task id>.txt` (one file per case, such as `trials/q3/built/flet1101-01.txt`, written by
`Tools/FletSelfHost/tests/q3_messages.sh` of branch feat/p3-messages). Every case must have its file.

`--check` runs the compiler named by `--frog` (for instance "dotnet .../frog.dll") on every case: the first
diagnostic of `failing.flet` must be the case's code and `today.txt` must be byte for byte what the compiler prints
now; `solution.flet`, with its driver appended as the harness appends it, must run and print `expected.txt`. It
prints one line per case that fails, then a total. Exit code: the number of failing cases (at most 255).

Standard library only. Exit code 2 when a request is refused (the message says why).
"""

import argparse
import json
import os
import re
import shlex
import shutil
import subprocess
import sys
import tempfile

SCRIPTS = os.path.dirname(os.path.abspath(__file__))
EVALS = os.path.dirname(SCRIPTS)
CASES = os.path.join(EVALS, "trials", "q3", "cases")
CORE = os.path.join(EVALS, "suites", "froglet-core")
ARMS = (("today", "today.txt"), ("new", "new.txt"))
BUILT_ARM = "built"  # the optional third arm: what the Froglet-written compiler prints (step P3.4)
CASE_ID = re.compile(r"^(FLET\d{4})-(\d{2})$")
FIRST_CODE = re.compile(r"^\s*(?:error|Error)\s+(FLET\d+)\b", re.MULTILINE)
MARKER = "==== checks ===="  # the line the harness prints between the candidate and its driver (FrogletGrader)
CANDIDATE = "candidate.flet"  # the name the harness gives the model's file (FrogletGrader)
NEW_LINES = 3


class Refused(Exception):
    """A request that cannot be done; the message says why."""


def read_text(path):
    with open(path, encoding="utf-8", newline="") as file:
        return file.read()


def write_text(path, text):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w", encoding="utf-8", newline="\n") as file:
        file.write(text)


def lf(text):
    return text.replace("\r\n", "\n")


# ---------------------------------------------------------------------------------------------------- cases


def load_cases(folder):
    """[(case id, code, folder)] sorted by id; refuses a folder that is not a case."""
    if not os.path.isdir(folder):
        raise Refused(f"'{folder}' is not a folder of cases.")
    cases = []
    for name in sorted(os.listdir(folder)):
        path = os.path.join(folder, name)
        if not os.path.isdir(path) or name == "__pycache__":
            continue
        match = CASE_ID.match(name)
        if not match:
            raise Refused(f"'{name}' is not a case name: <code>-<nn>, such as FLET1213-04.")
        for needed in ("statement.md", "solution.flet", "failing.flet", "today.txt", "new.txt"):
            if not os.path.isfile(os.path.join(path, needed)):
                raise Refused(f"Case '{name}' has no {needed}.")
        cases.append((name, match.group(1), path))
    if not cases:
        raise Refused(f"'{folder}' holds no case.")
    return cases


def task_id(case_id):
    """The harness groups a report by the part of a task id before its first '-': here, the code."""
    return case_id.lower()


def prompt_of(statement, failing, message):
    return (lf(statement).strip() + "\n\n"
            "A first answer to this task was the following program:\n\n"
            "```froglet\n" + lf(failing).rstrip() + "\n```\n\n"
            "The Froglet compiler answered:\n\n"
            "```\n" + lf(message).rstrip() + "\n```\n\n"
            "Write the corrected program, whole.\n")


# ---------------------------------------------------------------------------------------------------- --out


def copy_settings(target, name):
    """suite.json of froglet-core, renamed, and its `bare` condition (no context: the prompt is the whole help)."""
    settings = json.loads(read_text(os.path.join(CORE, "suite.json")))
    settings["name"] = name
    write_text(os.path.join(target, "suite.json"), json.dumps(settings, indent=2, ensure_ascii=False) + "\n")
    write_text(os.path.join(target, "conditions", "bare.json"), lf(read_text(os.path.join(CORE, "conditions", "bare.json"))))


def built_messages(built, cases):
    """{case id: message} read from <built>/<task id>.txt; refuses a folder that lacks a case."""
    if not os.path.isdir(built):
        raise Refused(f"'{built}' is not a folder of built messages.")
    messages = {}
    for case_id, _, _ in cases:
        path = os.path.join(built, task_id(case_id) + ".txt")
        if not os.path.isfile(path):
            raise Refused(f"'{built}' has no {task_id(case_id)}.txt: --built needs one message per case.")
        messages[case_id] = read_text(path)
    return messages


def write_suites(cases_folder, out, built=None):
    """Writes <out>/today and <out>/new, and <out>/built when given; returns the number of tasks in each."""
    if os.path.exists(out):
        raise Refused(f"'{out}' already exists: the suites are written to a new folder only.")
    cases = load_cases(cases_folder)
    built_of = built_messages(built, cases) if built else None
    arms = list(ARMS) + ([(BUILT_ARM, None)] if built else [])
    for arm, message_file in arms:
        suite = os.path.join(out, arm)
        copy_settings(suite, f"froglet-q3-{arm}")
        for case_id, code, folder in cases:
            task = os.path.join(suite, "tasks", task_id(case_id))
            message = built_of[case_id] if message_file is None else read_text(os.path.join(folder, message_file))
            prompt = prompt_of(read_text(os.path.join(folder, "statement.md")),
                               read_text(os.path.join(folder, "failing.flet")), message)
            write_text(os.path.join(task, "prompt.md"), prompt)
            write_text(os.path.join(task, "solution.flet"), lf(read_text(os.path.join(folder, "solution.flet"))))
            driver = os.path.join(folder, "driver.flet")
            if os.path.isfile(driver):
                write_text(os.path.join(task, "driver.flet"), lf(read_text(driver)))
    manifest = {"trial": "q3", "arms": [arm for arm, _ in arms],
                "tasks": [{"id": task_id(case_id), "case": case_id, "code": code} for case_id, code, _ in cases]}
    write_text(os.path.join(out, "q3.json"), json.dumps(manifest, indent=2) + "\n")
    return len(cases)


# ---------------------------------------------------------------------------------------------------- --check


def run(command, arguments, folder):
    done = subprocess.run(command + arguments, cwd=folder, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                          timeout=300)
    return done.returncode, done.stdout.decode("utf-8", errors="replace")


def composed(solution, driver):
    """The program the harness grades: the answer, then the marker and the driver (FrogletGrader.Compose)."""
    body = lf(solution).replace("\r", "\n").rstrip() + "\n"
    return body if driver is None else body + "\nprint(\"" + MARKER + "\")\n" + lf(driver)


def checked_lines(output, after_marker):
    lines = [line.rstrip() for line in lf(output).split("\n")]
    if after_marker:
        if MARKER not in lines:
            return None
        lines = lines[len(lines) - lines[::-1].index(MARKER):]
    while lines and not lines[-1]:
        lines.pop()
    return lines


def check_case(frog, case_id, code, folder):
    """The problems of one case, as short phrases (empty when the case holds)."""
    problems = []
    scratch = tempfile.mkdtemp(prefix="q3-check-")
    try:
        shutil.copyfile(os.path.join(folder, "failing.flet"), os.path.join(scratch, CANDIDATE))
        status, output = run(frog, ["check", CANDIDATE], scratch)
        first = FIRST_CODE.search(output)
        if status == 0 or first is None:
            problems.append("failing.flet compiles" if status == 0 else "failing.flet gives no diagnostic code")
        elif first.group(1) != code:
            problems.append(f"failing.flet's first diagnostic is {first.group(1)}, not {code}")
        if output != read_text(os.path.join(folder, "today.txt")):
            problems.append("today.txt differs from what the compiler prints now")

        new = read_text(os.path.join(folder, "new.txt"))
        new_lines = new.rstrip("\n").split("\n")
        if not new.strip() or len(new_lines) > NEW_LINES:
            problems.append(f"new.txt must hold 1 to {NEW_LINES} lines")
        elif not new_lines[0].startswith(f"error {code}: "):
            problems.append(f"new.txt does not start with 'error {code}: '")

        driver_path = os.path.join(folder, "driver.flet")
        driver = read_text(driver_path) if os.path.isfile(driver_path) else None
        write_text(os.path.join(scratch, "solution.flet"), composed(read_text(os.path.join(folder, "solution.flet")), driver))
        status, output = run(frog, ["run", "solution.flet"], scratch)
        if status != 0:
            problems.append(f"solution.flet fails (exit code {status})")
        else:
            lines = checked_lines(output, driver is not None)
            expected_path = os.path.join(folder, "expected.txt")
            if lines is None:
                problems.append("solution.flet with its driver never printed the marker")
            elif not lines:
                problems.append("solution.flet prints nothing to compare")
            elif os.path.isfile(expected_path) and lines != checked_lines(read_text(expected_path), False):
                problems.append("solution.flet does not print expected.txt")
    except subprocess.TimeoutExpired:
        problems.append("the compiler took more than 300 s")
    finally:
        shutil.rmtree(scratch, ignore_errors=True)
    return problems


def check_cases(cases_folder, frog_command, stream):
    frog = shlex.split(frog_command)
    if not frog:
        raise Refused("--frog needs a command, such as \"dotnet path/to/frog.dll\".")
    cases = load_cases(cases_folder)
    failures = 0
    for case_id, code, folder in cases:
        problems = check_case(frog, case_id, code, folder)
        if problems:
            failures += 1
            print(f"{case_id}: {'; '.join(problems)}", file=stream, flush=True)
    print(f"{len(cases)} cases checked, {failures} failing", file=stream)
    return failures


def main(argv=None):
    parser = argparse.ArgumentParser(description="Assembles or checks the suites of trial Q3 (compiler messages).")
    parser.add_argument("--cases", default=CASES, help="folder of cases (default: trials/q3/cases)")
    parser.add_argument("--out", help="write <out>/today and <out>/new; <out> must not exist")
    parser.add_argument("--built", help="with --out: a folder of <task id>.txt messages, written as <out>/built")
    parser.add_argument("--check", action="store_true", help="check every case with the compiler given by --frog")
    parser.add_argument("--frog", help="the command that runs frog, such as \"dotnet .../frog.dll\"")
    args = parser.parse_args(argv)
    try:
        if args.check == bool(args.out):
            raise Refused("give either --out <folder> or --check --frog \"<command>\".")
        if args.check:
            if not args.frog:
                raise Refused("--check needs --frog \"<command>\".")
            return min(check_cases(args.cases, args.frog, sys.stdout), 255)
        count = write_suites(args.cases, args.out, args.built)
    except Refused as error:
        print(f"q3_suite: {error}", file=sys.stderr)
        return 2
    third = f", and {os.path.join(args.out, BUILT_ARM)}" if args.built else ""
    print(f"wrote {os.path.join(args.out, 'today')} and {os.path.join(args.out, 'new')}{third}: {count} tasks each, "
          f"condition bare")
    return 0


if __name__ == "__main__":
    sys.exit(main())
