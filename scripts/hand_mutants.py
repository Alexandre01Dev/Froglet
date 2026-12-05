"""The driver the hand-made mutant scripts share (native-link-mutants.py, platform-mutants.py): it copies the
repository to a detached folder (under FROG_BUILD_ROOT, ~/build by default) so the working tree is never touched,
checks the copy builds and passes the selected tests, then applies each mutant alone -- a text that occurs exactly
once in its file, replaced -- rebuilds, reruns the tests and restores the file. A mutant the tests notice is
"killed"; one they do not is a missing test.

Command line, read by run(): [--only N[,N...]] [--keep].
"""

import os
import shutil
import subprocess
import sys
import time


def run(command, directory, timeout):
    """(exit code, output, seconds) of a command; a timeout is exit code -1."""
    started = time.time()
    try:
        result = subprocess.run(command, cwd=directory, capture_output=True, text=True, timeout=timeout)
        return result.returncode, result.stdout + result.stderr, time.time() - started
    except subprocess.TimeoutExpired:
        return -1, "timeout", time.time() - started


def build(suites, copy):
    for project, _ in suites:
        code, output, _ = run(["nice", "-n", "10", "dotnet", "build", project, "-c", "Debug", "-m:2", "-nologo", "-v", "q"],
                              copy, 1800)
        if code != 0:
            return code, output
    return 0, ""


def test(suites, copy):
    for project, selection in suites:
        code, output, _ = run(["nice", "-n", "10", "dotnet", "test", project, "--no-build", "--filter", selection],
                              copy, 900)
        if code != 0:
            return code, output
    return 0, ""


def run_mutants(name, mutants, suites, tests="the tests"):
    """Runs every mutant (file, text, replacement, what it breaks) against the (project, test filter) suites, in a
    copy named `name`. Prints one line per mutant and a summary; answers 1 when a mutant survived or the copy does
    not build, 2 when not started from the repository root."""
    keep = "--keep" in sys.argv
    only = None
    if "--only" in sys.argv:
        only = {int(value) for value in sys.argv[sys.argv.index("--only") + 1].split(",")}
    source = os.getcwd()
    if not os.path.exists(os.path.join(source, "Froglet.sln")):
        print("run from the repository root (Froglet.sln)")
        return 2
    root = os.environ.get("FROG_BUILD_ROOT", os.path.expanduser("~/build"))
    copy = os.path.join(root, name)
    if os.path.exists(copy):
        shutil.rmtree(copy)
    shutil.copytree(source, copy, ignore=shutil.ignore_patterns("bin", "obj", ".git", "node_modules", "TestResults"))

    code, output = build(suites, copy)
    if code != 0:
        print("the copy does not build:\n" + output[-3000:])
        return 1
    code, output = test(suites, copy)
    if code != 0:
        print(f"{tests} fail before any mutant:\n" + output[-3000:])
        return 1

    survived = 0
    for number, (path, text, replacement, what) in enumerate(mutants, start=1):
        if only is not None and number not in only:
            continue
        file = os.path.join(copy, path)
        with open(file, encoding="utf-8") as handle:
            original = handle.read()
        if original.count(text) != 1:
            print(f"{number:2} MISSING  {path}: {what} (the text occurs {original.count(text)} times)")
            survived += 1
            continue
        with open(file, "w", encoding="utf-8") as handle:
            handle.write(original.replace(text, replacement, 1))
        try:
            started = time.time()
            code, output = build(suites, copy)
            if code != 0:
                verdict = "unviable"
            else:
                code, output = test(suites, copy)
                verdict = "killed" if code != 0 else "SURVIVED"
                if code == 0:
                    survived += 1
            print(f"{number:2} {verdict:8} {time.time() - started:5.0f} s  {path.split('/')[-1]}: {what}", flush=True)
        finally:
            with open(file, "w", encoding="utf-8") as handle:
                handle.write(original)
    if not keep:
        shutil.rmtree(copy, ignore_errors=True)
    print(f"{len(mutants) if only is None else len(only)} mutants, {survived} survived")
    return 1 if survived else 0
