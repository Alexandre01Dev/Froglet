"""Grades a Rust candidate for frog-evals (the suite's "graderCommand").

    grade.py <candidate.rs> <task folder>

The candidate and the task's hidden driver.rs are put in one file and compiled by `rustc` (edition 2021, no
cargo, no crate, no network) in a temporary folder that is always removed, then run under a time limit; what the
driver prints after a marker line must equal what it prints after the task's solution.rs. Without a driver.rs,
everything the program prints is compared.

How the file is put together, so that line N of the candidate stays line N of the compiled file:

- the candidate, unchanged, except that a `fn main(` that starts a line (with or without `pub`) is renamed
  `fn frog_evals_candidate_main(`;
- the driver, whose own `fn main(` is renamed `fn frog_evals_checks(`;
- a `fn main` that calls the candidate's renamed `main` when it had one (as Python runs a candidate's top-level
  code before its checks), prints the marker, then calls the checks.

A candidate that defines its own `main` therefore passes when the rest is right: whatever its `main` prints comes
before the marker and is not compared, as for Python. Compiler warnings never fail an answer.

Exit codes, as CommandGrader reads them: 0 passes, 2 does not compile, 3 fails when run, 4 does not end (compile
or run), 1 gives a wrong result. Each "code: X" line names what went wrong for the report's histogram: the rustc
error code (`E0382`, ...) of the first error, `CompileError` for an error without a code (a syntax error),
`Panic` for a panic, `StackOverflow`, or `Exit<n>` / `Signal<n>` for any other end.

This runs model-written code with the rights of whoever runs frog-evals: run real models in a VM or a container.
Standard library only.
"""

import json
import os
import re
import shutil
import subprocess
import sys
import tempfile

MARKER = "==== checks ===="
COMPILE_TIME_LIMIT_SECONDS = 60
TIME_LIMIT_SECONDS = 10
SHOWN_ERROR_LINES = 12
CANDIDATE_MAIN = "frog_evals_candidate_main"
CHECKS = "frog_evals_checks"
MAIN = re.compile(r"^((?:pub(?:\([^)]*\))?\s+)?fn\s+)main(\s*\()", re.MULTILINE)


def read(path):
    with open(path, encoding="utf-8") as file:
        return file.read().replace("\r\n", "\n")


def compose(candidate, driver):
    """The program to compile and the number of the candidate's lines in it."""
    body = candidate.rstrip() + "\n"
    lines = body.count("\n")
    if driver is None:
        return body, lines
    body, renamed = MAIN.subn(lambda m: m.group(1) + CANDIDATE_MAIN + m.group(2), body)
    checks = MAIN.sub(lambda m: m.group(1) + CHECKS + m.group(2), driver.rstrip() + "\n", count=1)
    first = f"    {CANDIDATE_MAIN}();\n" if renamed else ""
    program = (f"{body}\n{checks}\n#[allow(unreachable_code)]\nfn main() {{\n{first}"
               f"    println!({json.dumps(MARKER)});\n    {CHECKS}();\n}}\n")
    return program, lines


def checks(output, has_driver):
    lines = [line.rstrip() for line in output.replace("\r\n", "\n").split("\n")]
    if has_driver:
        if MARKER not in lines:
            return []
        lines = lines[len(lines) - lines[::-1].index(MARKER):]
    while lines and not lines[-1]:
        lines.pop()
    return lines


def where(line, candidate_lines):
    return f"at line {line}" if line <= candidate_lines else "in the code that checks your file"


def build(program, folder, name):
    """Compiles a program: (None, binary) when it compiles, ("timeout", None), or (diagnostics, None)."""
    source = os.path.join(folder, name + ".rs")
    binary = os.path.join(folder, name + (".exe" if os.name == "nt" else ""))
    with open(source, "w", encoding="utf-8", newline="\n") as file:
        file.write(program)
    command = ["rustc", "--edition", "2021", "--crate-name", "candidate", "--crate-type", "bin",
               "-C", "opt-level=0", "-C", "debuginfo=0", "--error-format", "json", "-o", binary, source]
    try:
        done = subprocess.run(command, cwd=folder, capture_output=True, text=True, encoding="utf-8",
                              timeout=COMPILE_TIME_LIMIT_SECONDS, stdin=subprocess.DEVNULL)
    except subprocess.TimeoutExpired:
        return "timeout", None
    if done.returncode == 0 and os.path.isfile(binary):
        return None, binary
    errors = []
    for line in done.stderr.splitlines():
        try:
            diagnostic = json.loads(line)
        except json.JSONDecodeError:
            continue
        if isinstance(diagnostic, dict) and diagnostic.get("level") == "error":
            errors.append(diagnostic)
    if not errors:
        errors.append({"message": done.stderr.strip()[-400:] or "rustc failed", "code": None, "spans": [],
                       "rendered": done.stderr.strip()[-400:]})
    return errors, None


def report_compile_errors(errors, source_path, candidate_lines):
    """Prints the first error's code and the first errors, with the candidate's own line numbers."""
    real = [error for error in errors if not error["message"].startswith("aborting due to")] or errors
    first = real[0]
    code = (first.get("code") or {}).get("code") or "CompileError"
    line = next((span["line_start"] for span in first.get("spans", []) if span.get("is_primary")), None)
    print(f"code: {code}")
    location = f" {where(line, candidate_lines)}" if line else ""
    print(f"It does not compile{location}: {first['message']}")
    shown = []
    for error in real:
        rendered = (error.get("rendered") or error["message"]).replace(source_path, "your file")
        shown.extend(line for line in rendered.rstrip().split("\n"))
    print("\n".join(shown[:SHOWN_ERROR_LINES]))


def run(binary, folder):
    """Runs a compiled program: (exit code or None on timeout, stdout, stderr)."""
    try:
        done = subprocess.run([binary], cwd=folder, capture_output=True, text=True, encoding="utf-8",
                              errors="replace", timeout=TIME_LIMIT_SECONDS, stdin=subprocess.DEVNULL,
                              env=dict(os.environ, RUST_BACKTRACE="0"))
    except subprocess.TimeoutExpired:
        return None, "", ""
    return done.returncode, done.stdout, done.stderr


def report_failure(code, stderr, source_path, candidate_lines):
    """What ended the run; returns the code's name."""
    lines = [line for line in stderr.replace("\r\n", "\n").split("\n") if line.strip()]
    panic = next((i for i, line in enumerate(lines) if "panicked at" in line), None)
    if panic is not None:
        name = "Panic"
        location = ""
        found = re.search(re.escape(source_path) + r":(\d+):\d+", lines[panic])
        if found:
            location = " " + where(int(found.group(1)), candidate_lines)
        message = lines[panic + 1] if panic + 1 < len(lines) else lines[panic]
        print(f"code: {name}")
        print(f"It panics{location}: {message.strip()}")
    elif any("has overflowed its stack" in line for line in lines):
        name = "StackOverflow"
        print(f"code: {name}")
        print("It fails: the stack overflowed (a recursion that does not end?).")
    else:
        name = f"Signal{-code}" if code < 0 else f"Exit{code}"
        print(f"code: {name}")
        print(f"It fails: the program ended with {'signal ' + str(-code) if code < 0 else 'exit code ' + str(code)}.")
    shown = [line.replace(source_path, "your file") for line in lines[-SHOWN_ERROR_LINES:]]
    if shown:
        print("\n".join(shown))
    return name


def main(arguments):
    if len(arguments) != 2:
        print("usage: grade.py <candidate.rs> <task folder>")
        return 64
    candidate_path, task = arguments
    if shutil.which("rustc") is None:
        print("rustc is not on the PATH: the Rust grader needs it.")
        return 70
    candidate = read(candidate_path)
    driver_path = os.path.join(task, "driver.rs")
    driver = read(driver_path) if os.path.exists(driver_path) else None

    folder = tempfile.mkdtemp(prefix="frog-evals-rs-")
    try:
        expected_program, _ = compose(read(os.path.join(task, "solution.rs")), driver)
        errors, binary = build(expected_program, folder, "reference")
        if binary is None:
            print("The reference solution does not compile: " + json.dumps(errors)[-400:])
            return 70
        code, out, err = run(binary, folder)
        if code != 0:
            print("The reference solution does not run: " + err.strip()[-400:])
            return 70
        expected = checks(out, driver is not None)

        program, candidate_lines = compose(candidate, driver)
        errors, binary = build(program, folder, "program")
        source_path = os.path.join(folder, "program.rs")
        if errors == "timeout":
            print("code: CompileTimeout")
            print(f"The compilation was stopped after {COMPILE_TIME_LIMIT_SECONDS} s.")
            return 4
        if binary is None:
            report_compile_errors(errors, source_path, candidate_lines)
            return 2
        code, out, err = run(binary, folder)
        if code is None:
            print(f"The run was stopped after {TIME_LIMIT_SECONDS} s: a loop does not end, or the work is far too slow.")
            return 4
        if code != 0:
            report_failure(code, err, source_path, candidate_lines)
            return 3
    finally:
        shutil.rmtree(folder, ignore_errors=True)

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
