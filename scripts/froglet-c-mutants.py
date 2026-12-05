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


PROBE = ("#ifndef FROGLET_PROBE_DEFINED\n#define FROGLET_PROBE_DEFINED\n#include <stdio.h>\n"
         "__attribute__((unused)) static void froglet_probe(int point) {\n"
         "    static unsigned char seen[4096];\n"
         "    if (point >= 0 && point < 4096 && !seen[point]) { seen[point] = 1; fprintf(stderr, \"FROGLET-PROBE %d\\n\", point); }\n"
         "}\n#endif")


def probed(lines, names):
    """The source with a froglet_probe(n) call at the top of every named function's body and of every block inside
    it, and the line each probe stands on. A program's run prints the probes it passes on stderr, which is what
    --reaching chooses programs by: reaching a function is not reaching its failure branch."""
    body = function_lines(lines, names)
    pattern = re.compile(r"^(?:[A-Za-z]|\s+static\b).*\b(" + "|".join(map(re.escape, names)) + r")\(")
    points = set()
    # The first code line of each definition: a name can have several (a macro's signed and unsigned ones).
    for start, line in enumerate(lines):
        if pattern.match(line) and not line.rstrip().endswith(";"):
            first = next((index for index in body if index > start), None)
            if first is not None:
                points.add(first)

    def code(index):
        return re.sub(r"/\*.*?\*/|//.*$", "", lines[index]).rstrip().rstrip("\\").rstrip()

    # The first statement of every block: the line after one that opens a brace (not an initialiser's), after a
    # case label, or the one statement of an if, else, for or while written without braces (wrapped in some).
    wrapped = set()
    for position in range(1, len(body)):
        if body[position] != body[position - 1] + 1:
            continue
        opener, line = code(body[position - 1]), code(body[position]).strip()
        if line.startswith(("case ", "default", "}", "else")) or not line:
            continue
        if opener.endswith("{") and not opener.endswith("= {"):
            points.add(body[position])
        elif re.match(r"^\s*(case\b.*|default\s*):$", opener):
            points.add(body[position])
        elif (re.match(r"^\s*(\}\s*)?(if|else if|for|while)\s*\(.*\)$", opener) or re.match(r"^\s*(\}\s*)?else$", opener)) \
                and line.endswith(";") and opener.count("(") == opener.count(")"):
            points.add(body[position])
            wrapped.add(body[position])
    ordered = sorted(points)
    result = list(lines)
    for number, index in enumerate(ordered):
        if index in wrapped:
            text = result[index].rstrip()
            continued = text.endswith("\\")
            text = text[:-1].rstrip() if continued else text
            indent = len(text) - len(text.lstrip())
            result[index] = text[:indent] + f"{{ froglet_probe({number}); " + text[indent:] + " }" + (" \\" if continued else "")
        else:
            result[index] = f"froglet_probe({number}); " + result[index]
    return [PROBE] + result, ordered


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

    def reached(self, runtime_object, timeout):
        """The probes the program's runs print, built with a probed runtime; None if it does not link."""
        binary = os.path.join(self.work, "program")
        if os.path.exists(binary):
            os.remove(binary)
        linked = subprocess.run([self.compiler, *self.flags, "unit.o", "main.o", runtime_object, *self.inputs,
                                 "-o", "program", "-lm"], cwd=self.work, capture_output=True, text=True)
        if linked.returncode != 0:
            return None
        points = set()
        for argument, environment, _ in self.runs:
            variables = dict(os.environ)
            variables.update(environment)
            try:
                ran = subprocess.run([binary, argument], cwd=self.work, env=variables, capture_output=True,
                                     text=True, timeout=timeout)
            except subprocess.TimeoutExpired:
                continue
            points.update(int(point) for point in re.findall(r"FROGLET-PROBE (\d+)", ran.stderr))
        return points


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
                        help="with --functions: build every kept program once with a probe at the top of each block "
                             "of those functions, check each mutant on the programs that pass the most probes, and "
                             "list the blocks no kept program reaches")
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
            source, points = probed(lines, names)
            source = "\n".join(source)
            reaches = []
            for entry in kept:
                probe = Program(*entry, os.path.join(work, "probe"))
                if options.header and not probe.rebuild(source):
                    continue
                objects = runtime_objects([probe], runtime_source if options.header else source, work)
                hit = probe.reached(objects[probe.key], options.timeout) if objects[probe.key] else None
                if hit:
                    reaches.append((entry, hit))
            # The programs that pass the most probes not yet passed, until every probe a kept program passes is.
            covered, chosen = set(), []
            while len(chosen) < options.programs and reaches:
                # Between equals, a build with the sanitizers: it sees a read past the end that the others do not.
                best = max(reaches, key=lambda pair: (len(pair[1] - covered),
                                                      any("-fsanitize" in flag for flag in pair[0][1]), rng.random()))
                if not best[1] - covered:
                    break
                chosen.append(best[0])
                covered |= best[1]
                reaches.remove(best)
            rest = [pair[0] for pair in reaches]
            chosen += rng.sample(rest, min(options.programs - len(chosen), len(rest)))
            print(f"{len(chosen)} programs chosen of {len(kept)} kept; they pass {len(covered)} of {len(points)} probes")
            for number, index in enumerate(points):
                if number not in covered:
                    print(f"  no kept program reaches {'froglet-rt.h (assembled)' if options.header else 'froglet-rt.c'}:"
                          f"{index + 1}: {lines[index].strip()[:100]}")
            if not chosen:
                sys.exit("no kept program reaches the mutated functions")
        else:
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
