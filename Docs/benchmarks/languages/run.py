#!/usr/bin/env python3
"""Froglet against C, C++, Rust and C# on the 39 kernels of Tools/FrogletBenchmarks, in one command:

    python3 -I Docs/benchmarks/languages/run.py --frog <frog>

It builds every kernel with that frog (`frog build --native`), then goes round five times: each round runs
Tools/FrogletBenchmarks, which measures the C#, the C written by hand, the C++ and the Rust of each kernel, then
Froglet's programs with the same protocol (three warm-ups, seven timed passes, their median, inside the process: neither
start-up nor compilation is counted). A ratio is taken inside a round, so its two sides saw nearly the same machine; the
report gives the median of the rounds' ratios and, in brackets, the smallest and the largest. The same runs give the peak
memory of each program (peak.c says how; not on Windows, and not for C#, whose kernels run inside the suite's process).

Two files are written: languages-<date>.md (the machine, the versions, the load, the tables) and languages-<date>.tsv
(every round's medians and peaks). Everything else goes under the work folder (--work, default ~/.frog/benchmarks/languages).

    --frog PATH      the frog to measure (default: frog of the path)
    --before PATH    another frog, measured as a column of its own
    --rounds N       default 5            --kernels a,b   only those
    --report PATH    the Markdown file    --cc, --cxx, --rustc PATH   as Tools/FrogletBenchmarks takes them
    --skip LIST      of cpp,rust: columns to leave out

Froglet's result of each kernel must be the one in results.tsv (the C# frog's: its iterations, its result), and
Tools/FrogletBenchmarks holds the other languages to C#'s; one that differs is named in the report and left out.
"""
import argparse
import datetime
import math
import os
import platform
import re
import shutil
import statistics
import struct
import subprocess
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
REPO = HERE.parents[2]
SUITE = REPO / "Tools" / "FrogletBenchmarks"
WARMUPS, PASSES = 3, 7
# The kernels whose Froglet source is a text of RuntimeComparisonBenchmark.cs, not a file of Suite/Kernels.
IN_CSHARP = {"integer": "FrogletSource", "record": "RecordFrogletSource", "state": "StateFrogletSource",
             "step": "StepFrogletSource", "allocation": "AllocationFrogletSource", "list": "ListFrogletSource",
             "particles": "ParticlesFrogletSource"}
RUST, WRAPS, CPP = "Rust", "Rust, unchecked", "C++"
COLUMNS = {"C#": "C#", "C++ (STL)": CPP, "Rust (overflow-checks on)": RUST, "Rust (overflow-checks off)": WRAPS}
SHOWN = ["C", CPP, RUST, WRAPS, "C#"]


def read(path):
    return path.read_text(encoding="utf-8-sig").replace("\r\n", "\n")


def kernels():
    """Each kernel's name, its number of iterations and its Froglet source."""
    counts, name = {}, None
    for line in read(SUITE / "Suite" / "KernelCatalog.cs").split("\n"):
        found = re.match(r'^ +"([a-z-]+)", [A-Za-z]+Aspect,', line)
        if found:
            name = found.group(1)
        found = re.search(r"SuiteIterations: *([0-9_]+)\)", line) or \
            re.match(r"^ +([0-9_]+)(?:, KernelResultKind\.\w+)?\),? *$", line)
        if found and name:
            counts[name] = int(found.group(1).replace("_", ""))
            name = None
    texts = {}
    for found in re.finditer(r'internal const string (\w+) = """\n(.*?)\n( *)""";',
                             read(SUITE / "RuntimeComparisonBenchmark.cs"), re.S):
        margin = found.group(3)
        texts[found.group(1)] = "\n".join(line.removeprefix(margin) for line in found.group(2).split("\n"))
    return {name: (count, texts[IN_CSHARP[name]] if name in IN_CSHARP
                   else read(SUITE / "Suite" / "Kernels" / f"{name}.flet")) for name, count in counts.items()}


def program(count, source):
    """The kernel as a program that times itself. The iterations depend on the command line, so that no pass can be
    worked out once for all."""
    source, calls = re.subn(r"(?m)^(Int|Float) checksum = kernel\(iterationCount\);?\s*\Z", "", source.rstrip() + "\n")
    if calls != 1:
        raise SystemExit("a kernel does not end with `Int checksum = kernel(iterationCount);`")
    return f"""include std.cli as benchmarkCli;
{source}
fun benchmark() {{
    for (pass in 0..{WARMUPS + PASSES}) {{
        Int iterations = {count} + benchmarkCli.args().length;
        Duration before = now();
        checksum = kernel(iterations);
        Duration after = now();
        if (pass >= {WARMUPS}) {{
            print("elapsed ${{after - before}}");
        }}
    }}
    print("checksum ${{checksum}}");
}}
""".replace("fun benchmark() {", "var checksum = kernel(0);\nfun benchmark() {") + "benchmark();\n"


def expected():
    """The result of each kernel at its number of iterations, as the C# frog gives it."""
    rows = [line.split("\t") for line in read(HERE / "results.tsv").split("\n")[1:] if line]
    return {(name, int(count)): bits(result) for name, count, result in rows}


def run(command, **options):
    return subprocess.run([str(part) for part in command], capture_output=True, text=True, encoding="utf-8",
                          errors="replace", **options)


def first_line(command):
    try:
        done = run(command, timeout=60)
    except (OSError, subprocess.TimeoutExpired):
        return "not found"
    lines = [line for line in (done.stdout + done.stderr).split("\n") if line.strip()]
    return lines[0].strip() if lines else "unknown"


def load():
    return os.getloadavg()[0] if hasattr(os, "getloadavg") else None


def machine():
    name = platform.processor() or platform.machine()
    if sys.platform == "darwin":
        name = first_line(["sysctl", "-n", "machdep.cpu.brand_string"])
    elif Path("/proc/cpuinfo").exists():
        found = re.search(r"model name\s*: (.*)", Path("/proc/cpuinfo").read_text())
        name = found.group(1) if found else name
    return f"{name}, {os.cpu_count()} threads, {platform.system()} {platform.release()} {platform.machine()}"


def build(frog, name, count, source, folder, home):
    folder.mkdir(parents=True, exist_ok=True)
    file = folder / f"{name}.flet"
    file.write_text(program(count, source), encoding="utf-8")
    exe = folder / (name + (".exe" if os.name == "nt" else ""))
    exe.unlink(missing_ok=True)
    done = run([frog, "build", "--native", "-o", exe, file], env={**os.environ, "FROG_REPO_ROOT": str(REPO), **home})
    if done.returncode != 0 or not exe.exists():
        said = [line for line in (done.stdout + done.stderr).split("\n") if "error" in line.lower()]
        return None, said[0].strip() if said else f"exit {done.returncode}"
    return exe, ""


def bits(text):
    """A result as the suite prints it: a Float by its bits."""
    if re.fullmatch(r"-?\d+", text):
        return int(text)
    return struct.unpack("<q", struct.pack("<d", float(text)))[0]


def peak_tools(options, work):
    """The launcher that says a program's peak and, on a Mac, wrappers of the C++ and Rust compilers that make their
    programs say it: the suite's own do on Linux only. Compiled from peak.c; nothing on Windows."""
    cc = options.cc or shutil.which("clang") or shutil.which("cc")
    if os.name == "nt" or not cc:
        return None, {}
    launcher, at_exit = work / "peak", work / "peak.o"
    built = run([cc, "-O2", HERE / "peak.c", "-o", launcher])
    if built.returncode != 0:
        print(f"no peak memory: peak.c did not compile\n{built.stderr}", flush=True)
        return None, {}
    if sys.platform != "darwin" or run([cc, "-O2", "-DAT_EXIT", "-c", HERE / "peak.c", "-o", at_exit]).returncode != 0:
        return launcher, {}
    wrappers = {}
    for flag, tool, more in (("cxx", options.cxx or shutil.which("clang++"), f'"{at_exit}"'),
                             ("rustc", options.rustc or shutil.which("rustc") or Path.home() / ".cargo/bin/rustc",
                              f'-C "link-arg={at_exit}"')):
        if tool and Path(tool).exists():
            wrappers[flag] = work / f"{flag}.sh"
            # A question about the version links nothing.
            wrappers[flag].write_text(f'#!/bin/sh\ncase "$*" in *-o*) exec "{tool}" "$@" {more};; esac\nexec "{tool}" "$@"\n')
            wrappers[flag].chmod(0o755)
    return launcher, wrappers


def time_program(exe, launcher):
    try:
        done = run([launcher, exe] if launcher else [exe], timeout=300)
    except subprocess.TimeoutExpired:
        return None, None, None, "more than 300 s"
    passes = [1000 * float(value) for value in re.findall(r"(?m)^elapsed (\S+)$", done.stdout)]
    result = re.search(r"(?m)^checksum (\S+)$", done.stdout)
    if done.returncode != 0 or len(passes) != PASSES or result is None:
        return None, None, None, f"exit {done.returncode}: {done.stderr.strip()[:200]}"
    peak = re.search(r"(?m)^maxrss_kb (\d+)$", done.stdout)
    return statistics.median(passes), int(peak.group(1)) if peak else None, bits(result.group(1)), ""


def suite_round(options, names, work, number, wrappers):
    """One run of Tools/FrogletBenchmarks: {kernel: {column: milliseconds}}, the fastest of the C variants as "C", and
    {kernel: {column: KiB}}, that variant's peak."""
    report, log = work / f"round-{number}.md", work / f"round-{number}.peaks"
    log.write_text("")
    command = ["dotnet", "run", "-c", "Release", "--project", SUITE, "--", "--kernel", ",".join(names), "--runs", "1",
               "--warmups", WARMUPS, "--repeats", PASSES, "--report", report,
               "--columns", ",".join(["hand"] + [c for c in ("rust", "cpp") if c not in options.skip])]
    for flag in ("cxx", "rustc") if sys.platform == "darwin" else ("cc", "cxx", "rustc"):
        if wrappers.get(flag) or getattr(options, flag):
            command += [f"--{flag}", wrappers.get(flag) or getattr(options, flag)]
    if sys.platform == "darwin":
        # The suite's harness reads ru_maxrss, which Apple's headers hide from -std=c11 without this.
        wrapper = work / "cc.sh"
        cc = options.cc or shutil.which("clang")
        wrapper.write_text(f'#!/bin/sh\ncase "$1" in --version) exec "{cc}" "$@";; esac\nexec "{cc}" -D_DARWIN_C_SOURCE "$@"\n')
        wrapper.chmod(0o755)
        command += ["--cc", wrapper]
    # The folder is the same from one run to the next: figures of an earlier one must not pass for this one's.
    figures = report.with_suffix(".tsv")
    for old in (report, figures):
        old.unlink(missing_ok=True)
    done = run(command, cwd=REPO, env={**os.environ, "FROGLET_BENCH_RSS_LOG": str(log)})
    if not figures.exists():
        raise SystemExit(f"Tools/FrogletBenchmarks did not run (exit {done.returncode}):\n{(done.stdout + done.stderr)[-2000:]}")
    logged = {}
    for line in log.read_text(encoding="utf-8-sig").split("\n"):
        cells = line.strip().split("\t")
        if len(cells) == 3 and cells[2].isdigit():
            logged[cells[0], cells[1]] = max(int(cells[2]), logged.get((cells[0], cells[1]), 0))
    found, peaks, notes = {}, {}, []
    for line in figures.read_text(encoding="utf-8").split("\n")[1:]:
        cells = line.split("\t")
        if len(cells) < 6:
            continue
        name, column, state, median = cells[0], cells[2], cells[3], cells[5]
        if state != "Measured":
            if number == 1:
                notes.append(f"{name}, {column}: {state} {cells[4]}".rstrip())
            continue
        shown = COLUMNS.get(column, "C" if "by hand" in column else None)
        if shown:
            mine = found.setdefault(name, {})
            if float(median) < mine.get(shown, math.inf):
                mine[shown] = float(median)
                peaks.setdefault(name, {})[shown] = logged.get((name, column))
    return found, peaks, notes


def geometric(values):
    return math.exp(sum(math.log(value) for value in values) / len(values)) if values else None


def ratio_cell(rounds, name, column, against):
    ratios = [r[name][column] / r[name][against] for r in rounds
              if r.get(name, {}).get(column) and r[name].get(against)]
    if not ratios:
        return "–", None
    middle = statistics.median(ratios)
    return f"{middle:.2f} [{min(ratios):.2f}–{max(ratios):.2f}]", middle


def peak_table(peaks, names, froglets):
    """The peak memory of each program, in MiB: the median of the rounds."""
    columns = [c for c in froglets + SHOWN if any(r.get(n, {}).get(c) for r in peaks for n in names)]
    if not columns:
        return []
    lines = ["", "## Peak memory", "",
             "The most memory each program held at once, in MiB, runtime and code included: the median of the rounds, from the "
             "same runs. C# is not there: its kernels run inside the suite's own process.", "",
             "| kernel | " + " | ".join(columns) + " |", "|---|" + "---:|" * len(columns)]
    ratios = {column: [] for column in columns}
    for name in names:
        middle = {}
        for column in columns:
            found = [r[name][column] for r in peaks if r.get(name, {}).get(column)]
            middle[column] = statistics.median(found) if found else None
            if found and middle.get(froglets[0]):
                ratios[column].append(middle[froglets[0]] / middle[column])
        lines.append(f"| {name} | " + " | ".join(f"{m / 1024:.1f}" if m else "–" for m in middle.values()) + " |")
    lines.append(f"| **{froglets[0]} / it**, geometric mean | " +
                 " | ".join(f"{geometric(ratios[c]):.2f}" if ratios[c] else "–" for c in columns) + " |")
    return lines


def report(options, rounds, peaks, names, notes, facts, froglets):
    ours = froglets[0]
    lines = [f"# Froglet against C, C++, Rust and C#, {options.date}", "",
             f"Every ratio is Froglet's time divided by the other language's on the same kernel: **below 1, Froglet is "
             f"faster**. Median of {len(rounds)} rounds; in brackets, the smallest and the largest round.", "",
             "## Summary", "", "| Froglet against | Geometric mean | Rounds | Kernels | Froglet faster on |",
             "|---|---:|---:|---:|---:|"]
    for other in SHOWN + froglets[1:]:
        per_kernel = [m for n in names for m in [ratio_cell(rounds, n, ours, other)[1]] if m]
        per_round = [geometric([r[n][ours] / r[n][other] for n in names
                                if r.get(n, {}).get(ours) and r[n].get(other)]) for r in rounds]
        per_round = [value for value in per_round if value]
        if per_kernel:
            lines.append(f"| {other} | **{geometric(per_kernel):.3f}** | {min(per_round):.3f}–{max(per_round):.3f} | "
                         f"{len(per_kernel)} | {sum(1 for m in per_kernel if m < 1)} |")
    lines += ["", "- C: the fastest of the variants written by hand for the kernel, with Froglet's checked arithmetic.",
              "- C++: on the standard library's containers; only the kernels that have one.",
              "- Rust: with overflow checks, as Froglet has them; “unchecked” is the same without.", "",
              "## Every kernel", "",
              "| kernel | Froglet, ms | " + " | ".join(f"/ {other}" for other in SHOWN + froglets[1:]) + " |",
              "|---|---:|" + "---:|" * len(SHOWN + froglets[1:])]
    for name in names:
        times = [r[name][ours] for r in rounds if r.get(name, {}).get(ours)]
        shown = f"{statistics.median(times):.3f}" if times else "–"
        lines.append(f"| {name} | {shown} | " +
                     " | ".join(ratio_cell(rounds, name, ours, other)[0] for other in SHOWN + froglets[1:]) + " |")
    lines += peak_table(peaks, names, froglets)
    lines += ["", "## Machine and method", ""] + [f"- {key}: {value}" for key, value in facts]
    lines += [f"- Protocol: {WARMUPS} warm-ups and {PASSES} timed passes inside the process, the median of the passes; "
              "start-up and compilation are not counted.",
              f"- Raw figures: `{options.report.with_suffix('.tsv').name}`. Command: `python3 -I Docs/benchmarks/languages/run.py`."]
    if notes:
        lines += ["", "## What is missing", ""] + [f"- {note}" for note in notes]
    return "\n".join(lines) + "\n"


def main():
    today = datetime.date.today().isoformat()
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--frog", default=shutil.which("frog"))
    parser.add_argument("--before")
    parser.add_argument("--rounds", type=int, default=5)
    parser.add_argument("--kernels")
    parser.add_argument("--report", type=Path, default=HERE.parent / f"languages-{today}.md")
    parser.add_argument("--work", type=Path, default=Path.home() / ".frog" / "benchmarks" / "languages")
    parser.add_argument("--cc")
    parser.add_argument("--cxx")
    parser.add_argument("--rustc")
    parser.add_argument("--skip", default="", type=lambda text: text.split(","))
    options = parser.parse_args()
    options.date = today
    if not options.frog:
        parser.error("no frog on the path: --frog PATH")
    work = options.work.resolve()
    work.mkdir(parents=True, exist_ok=True)
    chosen = kernels()
    names = options.kernels.split(",") if options.kernels else list(chosen)
    froglets = {"Froglet": Path(options.frog).resolve()}
    if options.before:
        froglets["the frog before"] = Path(options.before).resolve()
    notes, programs = [], {}
    for column, frog in froglets.items():
        for name in names:
            exe, why = build(frog, name, *chosen[name], work / column.replace(" ", "-"), {})
            if exe:
                programs[column, name] = exe
            else:
                notes.append(f"{name}, {column}: not built ({why})")
        print(f"{column}: {sum(1 for c, _ in programs if c == column)} of {len(names)} kernels built", flush=True)
    launcher, wrappers = peak_tools(options, work)
    rounds, peaks, loads, results = [], [], [], expected()
    for number in range(1, options.rounds + 1):
        loads.append(load())
        found, held, missing = suite_round(options, names, work, number, wrappers)
        notes += missing
        for name in names:
            for column in froglets:
                if (column, name) not in programs:
                    continue
                median, peak, result, why = time_program(programs[column, name], launcher)
                if median is None:
                    notes.append(f"{name}, {column}, round {number}: {why}")
                    continue
                if results.get((name, chosen[name][0])) != result:
                    notes.append(f"{name}, {column}, round {number}: not the result of results.tsv; left out")
                    continue
                found.setdefault(name, {})[column] = median
                held.setdefault(name, {})[column] = peak
        rounds.append(found)
        peaks.append(held)
        print(f"round {number} of {options.rounds} done, load {loads[-1] or 0:.0f}", flush=True)
    commit = first_line(["git", "-C", REPO, "rev-parse", "--short", "HEAD"])
    cc = options.cc or shutil.which("clang") or "cc"
    facts = [("Date", datetime.datetime.now().strftime("%Y-%m-%d %H:%M")), ("Machine", machine()),
             ("Load average at the start of each round", ", ".join("unknown" if l is None else f"{l:.1f}" for l in loads)),
             ("Froglet", f"commit `{commit}`, {first_line([froglets['Froglet'], '--version'])}"),
             ("C", f"{first_line([cc, '--version'])}, `-std=c11 -O2`"),
             ("C++", f"{first_line([options.cxx or shutil.which('clang++') or 'c++', '--version'])}, `-std=c++20 -O2`"),
             ("Rust", f"{first_line([options.rustc or shutil.which('rustc') or Path.home() / '.cargo/bin/rustc', '--version'])}, "
                      "`-C opt-level=3 -C codegen-units=1`"),
             ("C#", f".NET SDK {first_line(['dotnet', '--version'])}, Release")]
    if any(l and l > (os.cpu_count() or 1) / 2 for l in loads):
        facts.append(("**Warning**", "the machine was busy; only the ratios mean something, and not to better than their range"))
    options.report.parent.mkdir(parents=True, exist_ok=True)
    options.report.write_text(report(options, rounds, peaks, names, notes, facts, list(froglets)), encoding="utf-8")
    rows = ["round\tkernel\tcolumn\tmedian_ms\tpeak_kib"] + [
        f"{i + 1}\t{name}\t{column}\t{value:.6f}\t{peaks[i].get(name, {}).get(column) or ''}"
        for i, r in enumerate(rounds) for name in names for column, value in sorted(r.get(name, {}).items())]
    options.report.with_suffix(".tsv").write_text("\n".join(rows) + "\n", encoding="utf-8")
    print(f"Report written to {options.report}")


if __name__ == "__main__":
    main()
