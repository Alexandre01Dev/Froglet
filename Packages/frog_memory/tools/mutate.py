#!/usr/bin/env python3
"""Mutation pass of the frog_memory package: the Froglet module and the C adapter (csrc/ffm.c).

    python3 -I Packages/frog_memory/tools/mutate.py --frog /path/to/frog --jobs 4 --report report.md

It reuses the mutations of Packages/tools/mutants.py (one relational, logical or arithmetic operator, one constant,
one error return or one `if` condition at a time) on the named Froglet functions and on every line of csrc/ffm.c,
then runs frog_memory_test.flet against each mutant; for csrc/ffm.c, frog install rebuilds the native library first.
A mutant is killed when the tests fail (or the build does). frog-memory's own C sources (csrc/fm/) are mutated in
the frog-memory repository (its tools/mutants.py), not here.
"""
import argparse
import concurrent.futures
import os
import shutil
import subprocess
import sys
import tempfile
import time

HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, os.path.join(os.path.dirname(HERE), "tools"))
from mutants import function_ranges, mutations_of  # noqa: E402  (Packages/tools/mutants.py)

FUNCTIONS = ["check", "levelCode", "levelOf", "kindOf", "live", "node", "account", "govern", "runJobs", "waiting",
             "tick", "events", "droppedJobs", "dispose", "child", "setStop", "clearStop", "destroy", "add", "set", "tryAdd",
             "setReleaser", "clearReleaser", "stats", "checkTag", "mine", "root", "sub", "usage", "setBudget",
             "setTimeouts", "setPressureSettings", "setLimits", "signalPressure", "pressure", "watchSystem",
             "stopWatching", "droppedEvents", "processMemory", "statusText", "currentThread"]
SKIP_C = ("#include", "#define", "#if", "#else", "#endif", "typedef", "/*", "*", "static FFM_TLS", "FFM_EXPORT")


def run(cmd, folder, timeout):
    try:
        return subprocess.run(cmd, cwd=folder, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                              timeout=timeout).returncode
    except subprocess.TimeoutExpired:
        return "timeout"


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--frog", required=True)
    parser.add_argument("--jobs", type=int, default=4)
    parser.add_argument("--report", required=True)
    parser.add_argument("--only", choices=["flet", "c"], default=None)
    parser.add_argument("--match", default="", help="only mutate lines containing this text")
    args = parser.parse_args()
    frog = os.path.abspath(args.frog)
    base = tempfile.mkdtemp(prefix="frog-memory-mutants.")
    os.environ["FROG_HOME"] = os.path.join(base, "home")
    install = [frog, "install", "--plain", "--allow-capability", "ffi"]
    test = [frog, "test", "frog_memory_test.flet", "--plain"]
    report = ["# Mutation pass of frog_memory", "", time.strftime("Run of %Y-%m-%d %H:%M."), ""]
    try:
        seed = os.path.join(base, "seed")
        shutil.copytree(HERE, seed, ignore=shutil.ignore_patterns(".frog", "frog.lock"))
        if run(install, seed, 600) != 0:
            sys.exit("frog install fails before any mutation")
        started = time.time()
        if run(test, seed, 600) != 0:
            sys.exit("the tests fail before any mutation")
        baseline = time.time() - started
        workers = []
        for job in range(args.jobs):
            folder = os.path.join(base, f"job-{job}")
            shutil.copytree(seed, folder, symlinks=True)
            workers.append(folder)

        targets = []
        if args.only in (None, "flet"):
            targets.append(("frog_memory.flet", False))
        if args.only in (None, "c"):
            targets.append(("csrc/ffm.c", True))
        for source, native in targets:
            original = open(os.path.join(seed, source)).readlines()
            mutants = []
            if native:
                for number, line in enumerate(original):
                    if line.strip().startswith(SKIP_C) or args.match not in line:
                        continue
                    # A trailing /* comment */ is text, not code: only what comes before it is mutated.
                    for column, old, new, kind in mutations_of(line.split("/*")[0]):
                        mutants.append((number, column, old, new, kind, "ffm.c"))
            else:
                for first, last, name in function_ranges(original, FUNCTIONS):
                    for number in range(first, last):
                        if args.match not in original[number]:
                            continue
                        for column, old, new, kind in mutations_of(original[number]):
                            mutants.append((number, column, old, new, kind, name))
            results = {}

            def work(job):
                folder = workers[job]
                for index in range(job, len(mutants), len(workers)):
                    number, column, old, new, kind, name = mutants[index]
                    lines = list(original)
                    line = lines[number]
                    lines[number] = line[:column] + new + line[column + len(old):]
                    with open(os.path.join(folder, source), "w") as handle:
                        handle.writelines(lines)
                    if native and run(install, folder, 600) != 0:
                        results[index] = "build"
                        continue
                    results[index] = run(test, folder, baseline * 4 + 30)
                with open(os.path.join(folder, source), "w") as handle:
                    handle.writelines(original)
                if native:
                    run(install, folder, 600)

            with concurrent.futures.ThreadPoolExecutor(args.jobs) as pool:
                list(pool.map(work, range(len(workers))))
            built = [i for i in results if results[i] != "build"]
            killed = sum(1 for i in built if results[i] != 0)
            survivors = [mutants[i] for i in sorted(built) if results[i] == 0]
            report.append(f"## {source}")
            report.append("")
            report.append(f"{len(mutants)} mutants, {len(mutants) - len(built)} not built, {killed} killed, "
                          f"{len(survivors)} survived ({100.0 * killed / max(1, len(built)):.1f} % of those built; "
                          f"tests: {baseline:.1f} s per run).")
            report.append("")
            for number, column, old, new, kind, name in survivors:
                mutated = original[number][:column] + new + original[number][column + len(old):]
                report.append(f"- `{name}`, line {number + 1}, {kind}: `{old}` -> `{new}`: `{mutated.strip()}`")
            report.append("")
            print("\n".join(report[-len(survivors) - 3:-len(survivors) - 1]), flush=True)
    finally:
        shutil.rmtree(base, ignore_errors=True)
    with open(args.report, "w") as handle:
        handle.write("\n".join(report) + "\n")
    print(f"report in {args.report}")


if __name__ == "__main__":
    main()
