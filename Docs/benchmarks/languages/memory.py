#!/usr/bin/env python3
"""The memory of Froglet's native programs against C, C++ and Rust, in one command:

    python3 -I Docs/benchmarks/languages/memory.py --frog <frog>

It builds the programs of memory/ and prints five tables in Markdown, those of Docs/froglet/native-memory.md:

    shapes   what one of each thing takes: the peak of a million of them, less the empty program's
    work     instructions and peak of programs that make, use and drop things, by one owner and by counted references
    rounds   the same shape made and dropped N and 4N times: what is not given back grows
    phases   what a program still holds after it emptied what it had filled
    depth    how deep a structure can be dropped before the stack runs out

    --frog PATH      the frog to measure (default: frog of the path)
    --only a,b       only those tables         --shapes a,b   only those shapes
    --rounds N       default 10000             --cc, --cxx, --rustc PATH
    --work FOLDER    where the programs are built (default ~/.frog/benchmarks/memory)

A figure is a count of instructions or of bytes, never a time: the machine may be busy. The peak is the footprint on a Mac
and the resident set on Linux (peak.c); the instructions are counted on a Mac only. The answers of a shape must be the same
in every language: one that differs is named.
"""
import argparse
import os
import re
import shutil
import subprocess
from pathlib import Path

HERE = Path(__file__).resolve().parent
COUNT = 1000000
SHAPES = ["ints", "bools", "optionals", "points", "ones", "objects", "flags", "chain", "tree", "records", "enums", "texts",
          "long-texts", "lists", "empty-lists", "closures", "map-int", "map-text", "set-int", "deque", "queue", "sorted-map",
          "slots", "persistent-list", "persistent-map"]
MISSING = {"c": {"sorted-map", "slots", "persistent-list", "persistent-map"}, "cpp": {"slots", "persistent-list", "persistent-map"},
           "rs": {"slots", "persistent-list", "persistent-map"}}
WORK = ["tree", "chain", "walk", "objects", "shared", "map", "parent", "ring", "texts", "queue"]
STEADY = ["nothing", "queue", "cache", "texts", "lists", "closures", "errors", "futures"]
CYCLES = ["object-cycle", "ring", "list-cycle", "map-cycle", "set-cycle", "deque-cycle", "queue-cycle", "sorted-cycle",
          "slots-cycle", "persistent-cycle", "any-cycle", "closure-cycle", "captured-cycle", "listener-cycle", "record-cycle",
          "enum-cycle", "error-cycle", "future-cycle", "page-cycle"]
KEPT = ["catch-return", "catch-break", "catch-continue", "failed-future"]
WORKERS = ["worker", "worker-texts"]
PHASES = ["ints", "objects", "texts", "map", "deque"]
DEPTH = ["objects", "any-objects", "records", "enums", "lists", "closures", "futures", "ring", "maps-of-objects", "maps", "sets",
         "deques", "queues", "sorted-maps", "slots", "persistent-lists", "persistent-maps"]
DEEPEST = 1000000


def build(options, folder):
    """{(program, language): its path}, what did not build being said and left out."""
    built = {}
    for source in sorted((HERE / "memory").iterdir()):
        name, language = source.stem, source.suffix[1:]
        if options.only and name.removesuffix("-of-workers") not in options.only:
            continue
        here = folder / source.name
        shutil.copyfile(source, here)
        exe = folder / f"{name}-{language}"
        command = {"c": [options.cc, "-O2", here, "-o", exe], "cpp": [options.cxx, "-std=c++20", "-O2", here, "-o", exe],
                   "rs": [options.rustc, "-C", "opt-level=3", "-C", "codegen-units=1", here, "-o", exe],
                   "flet": [options.frog, "build", "--native", "-o", exe, here]}.get(language)
        if command is None or command[0] is None:
            continue
        exe.unlink(missing_ok=True)
        done = subprocess.run([str(part) for part in command], capture_output=True, text=True)
        if exe.exists():
            built[name, language] = exe
        else:
            print(f"{source.name} was not built: {(done.stderr + done.stdout).strip()[:300]}\n", flush=True)
    return built


def measure(launcher, exe, *arguments):
    """What the program printed, and its peak, marks (KiB) and instructions; None when it failed."""
    done = subprocess.run([str(launcher), str(exe), *map(str, arguments)], capture_output=True, text=True)
    found = {"exit": done.returncode, "marks": {}}
    lines = []
    for line in done.stdout.split("\n"):
        if match := re.match(r"mark (\S+) (\d+)$", line):
            found["marks"][match.group(1)] = int(match.group(2))
        elif match := re.match(r"(peak|maxrss_kb|instructions) (\d+)$", line):
            found[match.group(1)] = int(match.group(2))
        elif line:
            lines.append(line)
    found["answer"] = " ".join(lines)
    return found


def chosen(options, names):
    return [name for name in names if not options.shapes or name in options.shapes]


def table(title, columns, rows):
    if not rows:
        return
    print(f"## {title}\n\n| {' | '.join(columns)} |\n|---|{'---:|' * (len(columns) - 1)}")
    for row in rows:
        print("| " + " | ".join("–" if cell is None else str(cell) for cell in row) + " |")
    print(flush=True)


def shapes(run, options, built):
    languages = [l for l in ("c", "cpp", "rs", "flet") if ("shapes", l) in built]
    empty = {l: run(built["shapes", l], "empty")["peak"] for l in languages}
    rows = [["the empty program, KiB", *(empty[l] for l in languages)]]
    for shape in chosen(options, SHAPES):
        cells = []
        for language in languages:
            got = None if shape in MISSING.get(language, ()) else run(built["shapes", language], shape)
            cells.append(None if got is None else "failed" if got["exit"] else round((got["peak"] - empty[language]) * 1024 / COUNT))
        rows.append([shape, *cells])
    table("Bytes for each of a million", ["shape", *(NAMES[l] for l in languages)], rows)


def work(run, options, built):
    columns = [("c", ""), ("cpp", ""), ("cpp", "-counted"), ("rs", ""), ("rs", "-counted"), ("flet", "")]
    columns = [(l, kind) for l, kind in columns if ("work", l) in built]
    titles = [NAMES[l] + {"": "", "-counted": ", counted"}[kind] for l, kind in columns]
    instructions, peaks = [], []
    for shape in chosen(options, WORK):
        got = [run(built["work", l], shape + kind) for l, kind in columns]
        answers = {g["answer"] for g in got if g["answer"] != "0"}
        if len(answers) > 1:
            print(f"{shape}: the answers differ: {answers}\n")
        said = [g["answer"] != "0" or got[-1]["answer"] == "0" for g in got]
        instructions.append([shape, *(f"{g['instructions'] / 1e6:.0f}" if ok and "instructions" in g else None
                                      for g, ok in zip(got, said))])
        peaks.append([shape, *(f"{g['peak'] / 1024:.1f}" if ok else None for g, ok in zip(got, said))])
    table("Millions of instructions for about a million things", ["work", *titles], instructions)
    table("Peak of the same programs, MiB", ["work", *titles], peaks)


def rounds(run, options, built):
    few, many = options.rounds, options.rounds * 4
    for title, names, program, scale in (("A steady state", STEADY, "rounds", 1), ("Cycles", CYCLES, "rounds", 1),
                                         ("Not given back", KEPT, "rounds", 1), ("Workers", WORKERS, "rounds-of-workers", 50)):
        if (program, "flet") not in built:
            continue
        rows = []
        for shape in chosen(options, names):
            less, more = (run(built[program, "flet"], shape, n // scale) for n in (few, many))
            turns = (many - few) // scale
            grown = (more["peak"] - less["peak"]) * 1024 / turns
            cost = (more["instructions"] - less["instructions"]) // turns if "instructions" in more else None
            rows.append([shape, less["peak"], more["peak"], f"{grown:.0f}" if grown >= 20 else "0", cost])
        table(title, ["shape", f"peak after {few // scale}, KiB", f"after {many // scale}, KiB", "bytes kept a round",
                      "instructions a round"], rows)


def phases(run, options, built):
    steps = ["full", "removed", "cleared", "refilled", "dropped", "other", "end"]
    rows = []
    for shape in chosen(options, PHASES):
        for language in ("c", "flet"):
            if ("phases", language) in built:
                marks = run(built["phases", language], shape)["marks"]
                if "nothing" not in marks:
                    rows.append([f"{shape}, {NAMES[language]}", *(f"{marks[s] / 1024:.1f}" if s in marks else None for s in steps)])
    table("What is held at each step, MiB", ["shape", *steps], rows)


def depth(run, options, built):
    rows = []
    for shape in chosen(options, DEPTH):
        low, high = 1000, DEEPEST
        if run(built["depth", "flet"], shape, high)["exit"] == 0:
            rows.append([shape, f"more than {DEEPEST}"])
            continue
        while high - low > low // 50:
            middle = (low + high) // 2
            low, high = (middle, high) if run(built["depth", "flet"], shape, middle)["exit"] == 0 else (low, middle)
        rows.append([shape, low])
    table("Levels that can be dropped at once", ["structure", "levels"], rows)


NAMES = {"c": "C", "cpp": "C++", "rs": "Rust", "flet": "Froglet"}
TABLES = {"shapes": shapes, "work": work, "rounds": rounds, "phases": phases, "depth": depth}


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--frog", default=shutil.which("frog"))
    parser.add_argument("--only", type=lambda text: text.split(","))
    parser.add_argument("--shapes", type=lambda text: text.split(","))
    parser.add_argument("--rounds", type=int, default=10000)
    parser.add_argument("--work", type=Path, default=Path.home() / ".frog" / "benchmarks" / "memory")
    parser.add_argument("--cc", default=shutil.which("clang") or shutil.which("cc"))
    parser.add_argument("--cxx", default=shutil.which("clang++") or shutil.which("c++"))
    parser.add_argument("--rustc", default=shutil.which("rustc"))
    options = parser.parse_args()
    if not options.frog or os.name == "nt":
        parser.error("a frog (--frog PATH) and a Mac or a Linux are needed")
    folder = options.work.resolve()
    folder.mkdir(parents=True, exist_ok=True)
    launcher = folder / "peak"
    subprocess.run([options.cc, "-O2", str(HERE / "peak.c"), "-o", str(launcher)], check=True)
    built = build(options, folder)
    for name, show in TABLES.items():
        if (not options.only or name in options.only) and any(program == name for program, _ in built):
            show(lambda exe, *arguments: measure(launcher, exe, *arguments), options, built)


if __name__ == "__main__":
    main()
