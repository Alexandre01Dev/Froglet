"""Checks a suite graded by screen_grade.py with no model: each reference solution passes, each wrong-* answer fails
with a wrong result or a page error, and each broken-* answer does not compile.

    check_screen_suites.py [--repeat N] [--tasks a,b] [--fill-prompts] <suite folder>...

It also checks that each prompt.md prints every file of the task's given/ folder in full (its name, then a fenced
block); --fill-prompts first replaces a line @@GIVEN@@ of a prompt.md by those blocks. --repeat 0 checks the
prompts only.

frog-evals verify counts a wrong* answer that does not compile as a problem ("it proves nothing about the checks"),
so the answers that must not compile are named broken-* and checked here. --repeat grades every file N times and
fails a file whose verdict changes (a flaky check). Prints one line per file, "ok" or "FAIL", with its exit codes
and the slowest grade, then a count; exits with the number of failures. The environment (FROG_SCREEN_FROG, the
browser) is screen_grade.py's.
"""

import json
import os
import subprocess
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
GRADER = os.path.join(HERE, "screen_grade.py")


def expected(name):
    """The exit codes a file of a task folder may give."""
    if name.startswith("solution."):
        return {0}
    if name.startswith("broken"):
        return {2}
    return {1, 3}


def grade(path, task, options):
    started = time.monotonic()
    done = subprocess.run([sys.executable, "-I", GRADER, *options, path, task], capture_output=True, text=True,
                          encoding="utf-8", errors="replace", timeout=120)
    return done.returncode, time.monotonic() - started, (done.stdout + done.stderr).strip()


FENCES = {".moss": "moss", ".fletx": "fletx", ".css": "css", ".html": "html"}
MARKER = "@@GIVEN@@"


def given_block(task):
    """Each given file, printed in full as a prompt shows it: its name, then a fenced block."""
    root = os.path.join(task, "given")
    blocks = []
    for name in sorted(os.listdir(root)):
        with open(os.path.join(root, name), encoding="utf-8") as f:
            text = f.read().replace("\r\n", "\n")
        fence = FENCES.get(os.path.splitext(name)[1], "")
        blocks.append(f"`{name}`:\n\n```{fence}\n{text.rstrip()}\n```")
    return "\n\n".join(blocks)


def check_prompt(task, fill):
    """None when prompt.md prints every given file in full; with `fill`, first replaces the marker by them."""
    path = os.path.join(task, "prompt.md")
    with open(path, encoding="utf-8") as f:
        prompt = f.read().replace("\r\n", "\n")
    block = given_block(task)
    if fill and MARKER in prompt:
        prompt = prompt.replace(MARKER, block)
        with open(path, "w", encoding="utf-8", newline="\n") as f:
            f.write(prompt)
    if MARKER in prompt:
        return f"prompt.md still holds {MARKER} (run with --fill-prompts)"
    if block not in prompt:
        return "prompt.md does not print the given files exactly as they are"
    return None


def check_suite(suite, repeat, only, fill=False):
    with open(os.path.join(suite, "suite.json"), encoding="utf-8") as f:
        settings = json.load(f)
    extension = settings["extension"]
    # The grader's own options, as the suite passes them (--build none for html-screens).
    command = settings.get("graderCommand", [])
    options = []
    if "--build" in command and command.index("--build") + 1 < len(command):
        options = ["--build", command[command.index("--build") + 1]]
    tasks_dir = os.path.join(suite, "tasks")
    failures = 0
    total = 0
    for task_id in sorted(os.listdir(tasks_dir)):
        if only and task_id not in only:
            continue
        task = os.path.join(tasks_dir, task_id)
        problem = check_prompt(task, fill)
        total += 1
        if problem:
            print(f"FAIL {os.path.basename(suite)}/{task_id}/prompt.md: {problem}")
            failures += 1
        else:
            print(f"ok   {os.path.basename(suite)}/{task_id}/prompt.md prints the given files")
        if repeat == 0:
            continue
        names = sorted(n for n in os.listdir(task) if n.endswith(extension)
                       and (n.startswith(("solution.", "wrong", "broken"))))
        if not any(n.startswith("solution.") for n in names):
            print(f"FAIL {task_id}: no solution{extension}")
            failures += 1
            continue
        for name in names:
            total += 1
            codes = []
            slowest = 0.0
            last = ""
            for _ in range(repeat):
                code, took, last = grade(os.path.join(task, name), task, options)
                codes.append(code)
                slowest = max(slowest, took)
            good = len(set(codes)) == 1 and codes[0] in expected(name)
            status = "ok  " if good else "FAIL"
            print(f"{status} {os.path.basename(suite)}/{task_id}/{name}: exit {','.join(map(str, codes))}"
                  f" (slowest {slowest:.1f} s)", flush=True)
            if not good:
                failures += 1
                print("     " + last.replace("\n", "\n     ")[:1500], flush=True)
    return failures, total


def main(arguments):
    repeat = 1
    only = set()
    suites = []
    fill = False
    while arguments:
        if arguments[0] == "--fill-prompts":
            fill = True
            arguments = arguments[1:]
        elif arguments[0] == "--repeat" and len(arguments) > 1:
            repeat = int(arguments[1])
            arguments = arguments[2:]
        elif arguments[0] == "--tasks" and len(arguments) > 1:
            only = set(arguments[1].split(","))
            arguments = arguments[2:]
        else:
            suites.append(arguments[0])
            arguments = arguments[1:]
    if not suites:
        print("usage: check_screen_suites.py [--repeat N] [--tasks a,b] [--fill-prompts] <suite folder>...")
        return 64
    failures = 0
    total = 0
    for suite in suites:
        f, t = check_suite(suite, repeat, only, fill)
        failures += f
        total += t
    print(f"{total - failures} of {total} files as expected (prompts, then answers graded {repeat} time(s) each)")
    return failures


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
