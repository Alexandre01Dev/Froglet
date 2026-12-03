#!/usr/bin/env python3
"""Hand-made mutants for the Froglet packages of this folder.

Froglet has no mutation tool, so this one changes one operator, one constant or one error return at a time in the
named functions of a source file, runs the package's tests against each mutant, and reports the mutants the tests
did not notice.

    python3 -I Packages/tools/mutants.py --frog /path/to/frog --jobs 4 --report report.md

It first publishes the packages to a private folder registry (Packages/run-tests.sh with KEEP=1), then works in
copies of that tree, one per job. Nothing outside the temporary folder is written, apart from the report.
"""
import argparse
import concurrent.futures
import os
import re
import shutil
import subprocess
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
PACKAGES = os.path.dirname(HERE)

# What to mutate: (package, source file, test file, functions). A function is mutated from its `fun` line to the
# closing brace at the same indentation.
TARGETS = [
    ("lz4_block", "lz4_block.flet", "lz4_block_test.flet", ["decompress"]),
    ("append_log", "append_log.flet", "append_log_test.flet",
     ["parse", "loadBlock", "blockOf", "seekKey", "scanSegment", "fetch", "fetchKey"]),
]

RELATIONAL = {"<": "<=", "<=": "<", ">": ">=", ">=": ">", "==": "!=", "!=": "=="}
LOGICAL = {"&&": "||", "||": "&&"}
ARITHMETIC = {"+": "-", "-": "+", "*": "/", "/": "*", "%": "*"}


def function_ranges(lines, names):
    ranges = []
    for index, line in enumerate(lines):
        match = re.match(r"^(\s*)(?:export )?fun (\w+)\(", line)
        if not match or match.group(2) not in names:
            continue
        indent = match.group(1)
        end = index + 1
        while end < len(lines) and lines[end].rstrip("\n") != indent + "}":
            end += 1
        ranges.append((index + 1, end, match.group(2)))
    return ranges


def mutations_of(line):
    """Yields (column, original, replacement, kind) for one source line."""
    code = line.split("//")[0]
    if code.strip().startswith("///") or not code.strip():
        return
    for match in re.finditer(r" (<=|>=|==|!=|<|>) ", code):
        yield match.start(1), match.group(1), RELATIONAL[match.group(1)], "relational"
    for match in re.finditer(r" (&&|\|\|)(?= |$)", code):
        yield match.start(1), match.group(1), LOGICAL[match.group(1)], "logical"
    for match in re.finditer(r" ([+\-*/%]) ", code):
        yield match.start(1), match.group(1), ARITHMETIC[match.group(1)], "arithmetic"
    for match in re.finditer(r"(?<![\w.])(\d+)(?![\w.])", code):
        value = int(match.group(1))
        yield match.start(1), match.group(1), str(value + 1), "constant"
    match = re.match(r"^(\s*)return (-\d+);", code)
    if match:
        yield len(match.group(1)) + 7, match.group(2), "0", "error return"
    if re.match(r"^\s*if \(.*\) \{\s*$", code):
        start = code.index("if (") + 4
        end = code.rindex(") {")
        yield start, code[start:end], "false", "condition off"


def run_tests(frog, folder, test_file, timeout):
    try:
        result = subprocess.run([frog, "test", test_file, "--plain"], cwd=folder, stdout=subprocess.DEVNULL,
                                stderr=subprocess.DEVNULL, timeout=timeout)
        return result.returncode
    except subprocess.TimeoutExpired:
        return "timeout"


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--frog", required=True)
    parser.add_argument("--jobs", type=int, default=4)
    parser.add_argument("--report", required=True)
    parser.add_argument("--only", default="", help="a package name, to mutate that package only")
    parser.add_argument("--limit", type=int, default=0, help="at most this many mutants per target (0: all)")
    args = parser.parse_args()

    environment = dict(os.environ, FROG=args.frog, KEEP="1", TEST_ARGS="no_such_test.flet")
    prepared = subprocess.run([os.path.join(PACKAGES, "run-tests.sh"), "none"], env=environment,
                              capture_output=True, text=True)
    kept = re.search(r"^kept: (.+)$", prepared.stdout, re.M)
    if prepared.returncode != 0 or not kept:
        sys.stderr.write(prepared.stdout + prepared.stderr)
        sys.exit("could not prepare the packages")
    base = kept.group(1)
    os.environ["FROG_HOME"] = os.path.join(base, "home")

    report = ["# Mutation pass", "", time.strftime("Run of %Y-%m-%d %H:%M."), ""]
    survivors_total = 0
    try:
        for package, source_name, test_name, functions in TARGETS:
            if args.only and args.only != package:
                continue
            source_path = os.path.join(base, package, source_name)
            with open(source_path) as handle:
                original = handle.readlines()
            started = time.time()
            if run_tests(args.frog, os.path.join(base, package), test_name, 600) != 0:
                sys.exit(f"the tests of {package} fail before any mutation")
            baseline = time.time() - started
            mutants = []
            for first, last, name in function_ranges(original, functions):
                for number in range(first, last):
                    for column, old, new, kind in mutations_of(original[number]):
                        mutants.append((number, column, old, new, kind, name))
            if args.limit:
                mutants = mutants[:: max(1, len(mutants) // args.limit)]
            workers = []
            for job in range(args.jobs):
                folder = os.path.join(base, f"mutant-{package}-{job}")
                shutil.copytree(os.path.join(base, package), folder)
                workers.append(folder)

            def attempt(indexed):
                index, (number, column, old, new, kind, name) = indexed
                folder = workers[index % len(workers)]
                return indexed, folder

            results = {}

            def work(job):
                folder = workers[job]
                for index in range(job, len(mutants), len(workers)):
                    number, column, old, new, kind, name = mutants[index]
                    lines = list(original)
                    line = lines[number]
                    lines[number] = line[:column] + new + line[column + len(old):]
                    with open(os.path.join(folder, source_name), "w") as handle:
                        handle.writelines(lines)
                    results[index] = run_tests(args.frog, folder, test_name, baseline * 4 + 30)

            with concurrent.futures.ThreadPoolExecutor(args.jobs) as pool:
                list(pool.map(work, range(len(workers))))

            killed = sum(1 for outcome in results.values() if outcome != 0)
            survivors = [mutants[index] for index in sorted(results) if results[index] == 0]
            survivors_total += len(survivors)
            report.append(f"## {package}/{source_name}: {', '.join(functions)}")
            report.append("")
            report.append(f"{len(mutants)} mutants, {killed} killed, {len(survivors)} survived "
                          f"(tests: {baseline:.0f} s per run).")
            report.append("")
            for number, column, old, new, kind, name in survivors:
                text = original[number].strip()
                report.append(f"- `{name}`, line {number + 1}, {kind}: `{old}` -> `{new}` in `{text}`")
            report.append("")
            print(report[-len(survivors) - 4], flush=True)
            print(report[-len(survivors) - 2], flush=True)
    finally:
        shutil.rmtree(base, ignore_errors=True)
    with open(args.report, "w") as handle:
        handle.write("\n".join(report) + "\n")
    print(f"{survivors_total} survivors; report in {args.report}")


if __name__ == "__main__":
    main()
