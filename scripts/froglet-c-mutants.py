#!/usr/bin/env python3
"""Mutation testing of the Froglet native runtime's C (CONSIGNES §5), bounded in time.

The memory tests keep their native programs when run with FROGLET_MEMORY_TEST_KEEP=<folder>
(Tests/Froglet.Tests/CMemoryTests.cs): each folder holds the generated unit, its main, the compile command and every
run (argument, environment, output). This script mutates one runtime file — by default the world, allocator and
collector sections of Froglet/Native/froglet-rt.c — one small change at a time, rebuilds every kept program on the
mutant, reruns its recorded runs and compares the outputs. A mutant is *killed* when a program no longer builds, fails,
crashes, trips a sanitizer or prints something else; it *survives* otherwise. Survivors are listed with their line.

    python3 -I scripts/froglet-c-mutants.py --kept ~/build/froglet-memory/kept --minutes 10 --seed 1

Nothing in the repository is modified: mutants are written under --work (a temporary folder by default).
"""

import argparse
import os
import random
import re
import shutil
import subprocess
import sys
import tempfile
import time

OPERATORS = [
    (r"<=", "<"), (r"(?<![<>=!])<(?![<=])", "<="), (r">=", ">"), (r"(?<![<>=\-])>(?![>=])", ">="),
    (r"==", "!="), (r"!=", "=="), (r"&&", "||"), (r"\|\|", "&&"),
    (r"\breturn true;", "return false;"), (r"\breturn false;", "return true;"),
    (r"\+\+", "--"), (r"(?<!-)--(?!-)", "++"), (r"\+= ", "-= "), (r"-= ", "+= "),
    (r"\b1u\b", "0u"), (r"\b0u\b", "1u"),
]


def mutable_lines(lines, sections):
    """Indices of lines inside the named sections that are code, not comments or preprocessor."""
    chosen = []
    inside = False
    for index, line in enumerate(lines):
        if any(marker in line for marker in sections["start"]):
            inside = True
        if any(marker in line for marker in sections["stop"]):
            inside = False
        stripped = line.strip()
        if not inside or not stripped or stripped.startswith(("/*", "*", "//", "#")):
            continue
        chosen.append(index)
    return chosen


def function_lines(lines, names):
    """Indices of the code lines inside the bodies of the named functions (definitions, not declarations)."""
    chosen = []
    # A definition starts a line, or is a `static` one indented inside a macro (the checked arithmetic's).
    pattern = re.compile(r"^(?:[A-Za-z]|\s+static\b).*\b(" + "|".join(map(re.escape, names)) + r")\(")
    index = 0
    while index < len(lines):
        if pattern.match(lines[index]) and not lines[index].rstrip().endswith(";"):
            depth, opened = 0, False
            while index < len(lines):
                line = lines[index]
                stripped = line.strip()
                if opened and stripped and not stripped.startswith(("/*", "*", "//", "#")):
                    chosen.append(index)
                depth += line.count("{") - line.count("}")
                opened = opened or "{" in line
                index += 1
                if opened and depth <= 0:
                    break
            continue
        index += 1
    return chosen


def trapped(lines, names):
    """The source with __builtin_trap() at the top of every named function's body: a program that crashes on it reaches
    one of them, which is what --reaching selects."""
    probed = list(lines)
    body = function_lines(lines, names)
    # The first code line of each definition: a name can have several (a macro's signed and unsigned ones).
    pattern = re.compile(r"^(?:[A-Za-z]|\s+static\b).*\b(" + "|".join(map(re.escape, names)) + r")\(")
    for start, line in enumerate(lines):
        if pattern.match(line) and not line.rstrip().endswith(";"):
            first = next((index for index in body if index > start), None)
            if first is not None:
                probed[first] = "__builtin_trap(); " + probed[first]
    return probed


def mutants(lines, indices):
    """Every (line, description, new text) a single operator or a deleted statement makes."""
    found = []
    for index in indices:
        line = lines[index]
        for pattern, replacement in OPERATORS:
            for match in re.finditer(pattern, line):
                new = line[:match.start()] + replacement + line[match.end():]
                found.append((index, f"{match.group(0)!r} -> {replacement!r}", new))
        stripped = line.strip().rstrip("\\").strip()
        if stripped.endswith(";") and not stripped.startswith(("return", "case", "default", "break", "continue")) \
                and "=" not in stripped.split("(")[0] or re.match(r"^\s*[\w>.\-\[\]]+\s*(\+\+|--|[+\-]?=)", line):
            # A line of a macro keeps its continuation.
            deleted = re.sub(r"\S.*", "/* deleted */;", line, count=1) + (" \\" if line.rstrip().endswith("\\") else "")
            found.append((index, "statement deleted", deleted))
    return found


def load_programs(kept):
    programs = []
    for name in sorted(os.listdir(kept)):
        folder = os.path.join(kept, name)
        arguments_file = os.path.join(folder, "compile.args")
        if not os.path.isfile(arguments_file):
            continue
        with open(arguments_file) as handle:
            arguments = [line.rstrip("\n") for line in handle if line.strip()]
        runs = []
        index = 0
        while os.path.isfile(os.path.join(folder, f"run{index}.out")):
            with open(os.path.join(folder, f"run{index}.arg")) as handle:
                argument = handle.read().strip()
            environment = {}
            with open(os.path.join(folder, f"run{index}.env")) as handle:
                for line in handle:
                    if "=" in line:
                        key, value = line.rstrip("\n").split("=", 1)
                        environment[key] = value
            with open(os.path.join(folder, f"run{index}.out")) as handle:
                expected = handle.read()
            runs.append((argument, environment, expected))
            index += 1
        if runs:
            programs.append((folder, arguments, runs))
    return programs


def strip_volatile(text):
    """Timings and addresses are not part of the answer; the pages mimalloc holds (heap_committed) vary by a few
    hundred bytes from run to run, so only their order of magnitude is."""
    text = re.sub(r"collector=\d+", "collector=?", text)
    return re.sub(r"heap_committed=(\d+)", lambda match: f"heap_committed=~{len(match.group(1).lstrip('0'))}", text)


SOURCES = ("unit.c", "froglet-rt.c", "main.c")


def split_command(arguments):
    """The compiler, the flags shared by every unit, and the extra inputs (mimalloc's object)."""
    compiler = arguments[0]
    flags, inputs = [], []
    skip = False
    for position, argument in enumerate(arguments[1:], start=1):
        if skip:
            skip = False
            continue
        if argument == "-o":
            skip = True
            continue
        if argument in SOURCES:
            continue
        if argument.endswith(".o"):
            inputs.append(argument)
            continue
        flags.append(argument)
    return compiler, flags, inputs


class Program:
    """One kept program: its unit and main compiled once, linked again with each mutant's runtime object."""

    def __init__(self, folder, arguments, runs, cache):
        self.folder, self.runs = folder, runs
        self.compiler, self.flags, self.inputs = split_command(arguments)
        # Objects the test kept beside the program (mimalloc's) are named relative to its folder.
        self.inputs = [path if os.path.isabs(path) else os.path.join(folder, path) for path in self.inputs]
        self.work = os.path.join(cache, os.path.basename(folder))
        os.makedirs(self.work, exist_ok=True)
        for name in ("unit.c", "main.c", "froglet-rt.h"):
            shutil.copy(os.path.join(folder, name), self.work)
        compile_flags = [flag for flag in self.flags if flag not in ("-lm",)]
        for name in ("unit", "main"):
            subprocess.run([self.compiler, *compile_flags, "-c", name + ".c", "-o", name + ".o"], cwd=self.work,
                           check=True, capture_output=True)
        self.key = (self.compiler, tuple(compile_flags))

    def rebuild(self, header):
        """--header: the unit and main compiled again against a (mutated) assembled header. False if they do not
        compile, which kills the mutant."""
        with open(os.path.join(self.work, "froglet-rt.h"), "w") as handle:
            handle.write(header)
        compile_flags = [flag for flag in self.flags if flag not in ("-lm",)]
        for name in ("unit", "main"):
            built = subprocess.run([self.compiler, *compile_flags, "-c", name + ".c", "-o", name + ".o"], cwd=self.work,
                                   capture_output=True)
            if built.returncode != 0:
                return False
        return True

    def behaves(self, runtime_object, timeout, explain=False):
        binary = os.path.join(self.work, "program")
        if os.path.exists(binary):
            os.remove(binary)
        linked = subprocess.run([self.compiler, *self.flags, "unit.o", "main.o", runtime_object, *self.inputs,
                                 "-o", "program", "-lm"], cwd=self.work, capture_output=True, text=True)
        if linked.returncode != 0:
            return False
        for argument, environment, expected in self.runs:
            variables = dict(os.environ)
            variables.update(environment)
            try:
                ran = subprocess.run([binary, argument], cwd=self.work, env=variables, capture_output=True,
                                     text=True, timeout=timeout)
            except subprocess.TimeoutExpired:
                if explain:
                    print(f"    timed out: {argument} {environment}")
                return False
            if ran.returncode != 0 or strip_volatile(ran.stdout) != strip_volatile(expected):
                if explain:
                    print(f"    {argument} {environment}: status {ran.returncode}")
                    print("    expected: " + strip_volatile(expected)[:400].replace("\n", " | "))
                    print("    printed:  " + strip_volatile(ran.stdout)[:400].replace("\n", " | ") + " " + ran.stderr[:200])
                return False
        return True


def runtime_objects(programs, source, work):
    """The runtime compiled once per set of flags the programs use; None for a set it does not compile with."""
    objects = {}
    path = os.path.join(work, "froglet-rt.c")
    with open(path, "w") as handle:
        handle.write(source)
    for program in programs:
        if program.key in objects:
            continue
        shutil.copy(os.path.join(program.work, "froglet-rt.h"), work)
        target = os.path.join(work, f"rt{len(objects)}.o")
        compiled = subprocess.run([program.compiler, *program.key[1], "-c", "froglet-rt.c", "-o", target], cwd=work,
                                  capture_output=True)
        objects[program.key] = target if compiled.returncode == 0 else None
    return objects


def survives(programs, source, work, timeout, header=None):
    if header is not None:
        # The header is compiled into every unit and into the runtime: each is rebuilt on the mutant.
        for program in programs:
            if not program.rebuild(header):
                return False
    objects = runtime_objects(programs, source, work)
    for program in programs:
        runtime = objects[program.key]
        if runtime is None or not program.behaves(runtime, timeout):
            return False
    return True


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--kept", required=True, help="the folder FROGLET_MEMORY_TEST_KEEP named")
    parser.add_argument("--runtime", default=os.path.join(os.path.dirname(__file__), "..", "Froglet", "Native",
                                                          "froglet-rt.c"))
    parser.add_argument("--minutes", type=float, default=10)
    parser.add_argument("--seed", type=int, default=1)
    parser.add_argument("--programs", type=int, default=12, help="how many kept programs each mutant is checked on")
    parser.add_argument("--timeout", type=float, default=60)
    parser.add_argument("--functions", default="",
                        help="comma-separated function names: mutate only their bodies (default: the memory sections)")
    parser.add_argument("--header", action="store_true",
                        help="mutate the kept programs' assembled froglet-rt.h (the inline runtime: collections, "
                             "arithmetic) instead of froglet-rt.c; --functions then names functions of the header")
    parser.add_argument("--select", default="",
                        help="a regular expression the kept programs' folder names must match")
    parser.add_argument("--uses", default="",
                        help="only the kept programs whose generated unit contains this text (a runtime call)")
    parser.add_argument("--reaching", action="store_true",
                        help="with --functions: check each mutant only on kept programs that run one of those "
                             "functions, found by building every candidate once with a trap at the top of each body")
    options = parser.parse_args()
    if options.reaching and not options.functions:
        sys.exit("--reaching needs --functions")

    with open(options.runtime) as handle:
        runtime_source = handle.read()
    kept = load_programs(options.kept)
    if options.select:
        kept = [entry for entry in kept if re.search(options.select, os.path.basename(entry[0]))]
    if options.uses:
        def uses(entry):
            with open(os.path.join(entry[0], "unit.c")) as handle:
                return options.uses in handle.read()
        kept = [entry for entry in kept if uses(entry)]
    if not kept:
        sys.exit("no kept program in " + options.kept)
    if options.header:
        with open(os.path.join(kept[0][0], "froglet-rt.h")) as handle:
            original = handle.read()
        # Only programs assembled with the same header: another one would not be the code the mutant changed.
        def same_header(entry):
            with open(os.path.join(entry[0], "froglet-rt.h")) as handle:
                return handle.read() == original
        kept = [entry for entry in kept if same_header(entry)]
    else:
        original = runtime_source
    lines = original.split("\n")
    sections = {
        "start": ["/* ==== worlds:", "/* ---- releasing a dead cell", "/* ---- the root buffer", "/* ---- trial deletion"],
        "stop": ["/* ==== end native-objects"],
    }
    if options.functions:
        names = [name.strip() for name in options.functions.split(",") if name.strip()]
        candidates = mutants(lines, function_lines(lines, names))
    else:
        candidates = mutants(lines, mutable_lines(lines, sections))
    rng = random.Random(options.seed)
    rng.shuffle(candidates)
    work = tempfile.mkdtemp(prefix="froglet-mutants-")
    try:
        if options.reaching:
            probed = "\n".join(trapped(lines, names))
            reaching = []
            for entry in kept:
                probe = Program(*entry, os.path.join(work, "probe"))
                if not survives([probe], runtime_source if options.header else probed, work, options.timeout,
                                probed if options.header else None):
                    reaching.append(entry)
            print(f"{len(reaching)} of {len(kept)} kept programs reach {', '.join(names)}")
            if not reaching:
                sys.exit("no kept program reaches the mutated functions")
            kept = reaching
        chosen = rng.sample(kept, min(options.programs, len(kept)))
        programs = [Program(folder, arguments, runs, os.path.join(work, "programs")) for folder, arguments, runs in chosen]
        # The unmutated runtime must reproduce every recorded run: otherwise a "kill" would mean nothing.
        header = original if options.header else None
        if not survives(programs, runtime_source, work, options.timeout, header):
            objects = runtime_objects(programs, runtime_source, work)
            for program in programs:
                if objects[program.key] is None or not program.behaves(objects[program.key], options.timeout, explain=True):
                    print("  does not reproduce: " + os.path.basename(program.folder))
            sys.exit("the unmutated runtime does not reproduce the kept runs")
        deadline = time.time() + options.minutes * 60
        killed, survived = 0, []
        for index, description, new in candidates:
            if time.time() > deadline:
                break
            mutated = "\n".join(lines[:index] + [new] + lines[index + 1:])
            if survives(programs, runtime_source if options.header else mutated, work, options.timeout,
                        mutated if options.header else None):
                survived.append((index + 1, description, lines[index].strip()))
            else:
                killed += 1
        total = killed + len(survived)
        print(f"{total} mutants of {len(candidates)} tried in {options.minutes:g} min on {len(programs)} programs "
              f"({sum(len(p.runs) for p in programs)} runs): {killed} killed, {len(survived)} survived "
              f"({100.0 * killed / max(total, 1):.0f} % killed)")
        for line, description, text in survived:
            print(f"  survived: {'froglet-rt.h (assembled)' if options.header else 'froglet-rt.c'}:{line}: "
                  f"{description}: {text}")
    finally:
        shutil.rmtree(work, ignore_errors=True)


if __name__ == "__main__":
    main()
