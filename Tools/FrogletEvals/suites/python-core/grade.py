"""Grades a Python candidate for frog-evals (the suite's "graderCommand").

    grade.py <candidate.py> <task folder>

The candidate, then a marker line, then the task's hidden driver.py are written to one file and run in a child
Python under a time limit; what the driver prints after the marker must equal what it prints after the task's
solution.py. Without a driver.py, everything the program prints is compared.

Exit codes, as CommandGrader reads them: 0 passes, 2 does not compile, 3 fails when run, 4 does not end, 1 gives
a wrong result. Each "code: X" line names what went wrong (the exception class) for the report's histogram.

This runs model-written code with the rights of whoever runs frog-evals: run real models in a VM or a container.
Standard library only.
"""

import os
import subprocess
import sys
import tempfile

MARKER = "==== checks ===="
TIME_LIMIT_SECONDS = 10
SHOWN_TRACEBACK_LINES = 6


def read(path):
    with open(path, encoding="utf-8") as file:
        return file.read().replace("\r\n", "\n")


def compose(candidate, driver):
    body = candidate.rstrip() + "\n"
    lines = body.count("\n")
    if driver is None:
        return body, lines
    return f"{body}\nprint({MARKER!r})\n{driver}", lines


def checks(output, has_driver):
    lines = [line.rstrip() for line in output.replace("\r\n", "\n").split("\n")]
    if has_driver:
        if MARKER not in lines:
            return []
        lines = lines[len(lines) - lines[::-1].index(MARKER):]
    while lines and not lines[-1]:
        lines.pop()
    return lines


def run(program, folder):
    """Runs a program in a child Python: (exit code or None on timeout, stdout, stderr, path)."""
    path = os.path.join(folder, "program.py")
    with open(path, "w", encoding="utf-8") as file:
        file.write(program)
    environment = dict(os.environ, PYTHONIOENCODING="utf-8", PYTHONDONTWRITEBYTECODE="1")
    try:
        done = subprocess.run([sys.executable, "-I", path], cwd=folder, capture_output=True, text=True,
                              encoding="utf-8", timeout=TIME_LIMIT_SECONDS, env=environment)
    except subprocess.TimeoutExpired:
        return None, "", "", path
    return done.returncode, done.stdout, done.stderr, path


def where(line, candidate_lines):
    return f"at line {line}" if line <= candidate_lines else "in the code that checks your file"


def report_failure(stderr, path, candidate_lines):
    """The traceback's last lines, with the candidate's own line numbers; returns the exception's name."""
    lines = [line for line in stderr.replace("\r\n", "\n").split("\n") if line.strip()]
    last = lines[-1] if lines else "unknown error"
    name = last.split(":", 1)[0].strip() or "Error"
    location = ""
    marker = f'File "{path}", line '
    for line in lines:
        start = line.find(marker)
        if start >= 0:
            number = line[start + len(marker):].split(",", 1)[0]
            if number.isdigit():
                location = where(int(number), candidate_lines)
    def relabel(line):
        start = line.find(marker)
        if start < 0:
            return line
        number = line[start + len(marker):].split(",", 1)[0]
        if number.isdigit() and int(number) > candidate_lines:
            return line[:start] + "The checks" + line[start + len(marker) + len(number):]
        return line.replace(path, "your file")

    shown = [relabel(line) for line in lines[-SHOWN_TRACEBACK_LINES:]]
    print(f"code: {name}")
    print(f"It fails {location}: {last}" if location else f"It fails: {last}")
    print("\n".join(shown))
    return name


def main(arguments):
    if len(arguments) != 2:
        print("usage: grade.py <candidate.py> <task folder>")
        return 64
    candidate_path, task = arguments
    candidate = read(candidate_path)
    driver_path = os.path.join(task, "driver.py")
    driver = read(driver_path) if os.path.exists(driver_path) else None

    try:
        compile(candidate, "your file", "exec")
    except SyntaxError as error:
        print(f"code: {type(error).__name__}")
        print(f"{type(error).__name__} at line {error.lineno}: {error.msg}")
        if error.text:
            print("    " + error.text.strip())
        return 2

    with tempfile.TemporaryDirectory(prefix="frog-evals-py-") as folder:
        expected_program, _ = compose(read(os.path.join(task, "solution.py")), driver)
        code, out, err, _ = run(expected_program, folder)
        if code != 0:
            print("The reference solution does not run: " + err.strip()[-400:])
            return 70
        expected = checks(out, driver is not None)

        program, candidate_lines = compose(candidate, driver)
        code, out, err, path = run(program, folder)
        if code is None:
            print(f"The run was stopped after {TIME_LIMIT_SECONDS} s: a loop does not end, or the work is far too slow.")
            return 4
        if code != 0:
            report_failure(err, path, candidate_lines)
            return 3

    actual = checks(out, driver is not None)
    if actual == expected:
        return 0
    index = next((i for i, (a, b) in enumerate(zip(expected, actual)) if a != b), min(len(expected), len(actual)))
    wanted = expected[index] if index < len(expected) else "(nothing more)"
    got = actual[index] if index < len(actual) else "(nothing)"
    if driver is None:
        print(f"The file runs, but line {index + 1} of what it prints is wrong.")
    else:
        print(f"The file runs, but check {index + 1} of {len(expected)} gives a different result.")
    print(f"  expected: {wanted}")
    print(f"  got:      {got}")
    return 1


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
