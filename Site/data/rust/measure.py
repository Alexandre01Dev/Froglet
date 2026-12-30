#!/usr/bin/env python3
"""Froglet beside Rust, for the home page and perf/benchmarks: how long nine programs take, and how big they are.

    python3 -I Site/data/rust/measure.py --frog <frog> [--record]
    python3 -I Site/data/rust/measure.py --frog <frog> --careful [--record]

The programs are kernels of Tools/FrogletBenchmarks, the same work written the ordinary way in each language, with the standard
library of each. Each one is a whole program here, long enough that starting it does not count: nine runs of both, one after the
other, and the median of each. rustc takes opt-level=3 and one codegen unit, frog takes --release. Both must print the same answer.
--careful takes four of them again, beside a Rust that someone tuned by hand (careful/): one text that is used again, a character
pushed instead of formatted, a faster hash function than the one that comes with Rust.
The memory comes from another command, Docs/benchmarks/languages/memory.py --only shapes, and is copied in recorded.json.
"""
import argparse, datetime, json, re, statistics, subprocess, sys, tempfile, time
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

HERE = Path(__file__).resolve().parent
KERNELS = "Tools/FrogletBenchmarks/Suite/Kernels/"
# How many times each one goes round.
ROUNDS = {"string-build": 30_000_000, "strings": 6_000_000, "map-int": 40_000_000, "map-string": 7_500_000, "set-int": 16_000_000,
          "priority-queue": 4_000_000, "text": 2_400_000, "sort": 800_000, "widths": 60_000_000}


def out(command, **options):
    return subprocess.run([str(part) for part in command], capture_output=True, text=True, check=True, **options).stdout


def source(name):
    return out(["git", "show", f"HEAD:{KERNELS}{name}"], cwd=HERE)


def make(name, folder, frog):
    folder.mkdir()
    froglet = re.sub(r"(?m)^(Int|Float) checksum = kernel\(iterationCount\);?\s*\Z", "", source(name + ".flet").rstrip() + "\n")
    (folder / "main.flet").write_text(f"{froglet}\nprint(kernel({ROUNDS[name]}));\n")
    (folder / "main.rs").write_text(f'{source(name + ".rs")}\nfn main() {{ println!("{{}}", kernel({ROUNDS[name]})); }}\n')
    out([frog, "build", "--native", "--release", "-o", folder / "froglet", folder / "main.flet"])
    out(["rustc", "--edition", "2021", "-C", "opt-level=3", "-C", "codegen-units=1", "-o", folder / "rust", folder / "main.rs"])
    return folder


def careful(frog, root):
    """Froglet, then Rust as people write it, then Rust tuned by hand: the medians of nine runs."""
    seen = {}
    names = sorted(file.stem for file in (HERE / "careful").glob("*.rs"))
    with ThreadPoolExecutor(3) as pool:
        made = dict(zip(names, pool.map(lambda name: make(name, Path(root) / name, frog), names)))
    for name, folder in made.items():
        (folder / "tuned.rs").write_text((HERE / "careful" / f"{name}.rs").read_text() + f'\nfn main() {{ println!("{{}}", kernel({ROUNDS[name]})); }}\n')
        out(["rustc", "--edition", "2021", "-C", "opt-level=3", "-C", "codegen-units=1", "-o", folder / "tuned", folder / "tuned.rs"])
        runs = [[once(folder / program) for program in ("froglet", "rust", "tuned")] for _ in range(9)]
        if len({said for run in runs for _, said in run}) != 1:
            sys.exit(f"{name}: the programs do not print the same answer")
        ours, theirs, tuned = (round(statistics.median(run[side][0] for run in runs), 1) for side in range(3))
        seen[name] = {"froglet_ms": ours, "rust_ms": theirs, "tuned_ms": tuned, "times": round(tuned / ours, 2)}
        print(f"{name:16}{ours:8.1f} ms{theirs:9.1f} ms{tuned:9.1f} ms tuned  {tuned / ours:5.2f}x", flush=True)
    return seen


def once(program):
    before = time.perf_counter()
    said = out([program])
    return (time.perf_counter() - before) * 1000, said


def main():
    parser = argparse.ArgumentParser(); parser.add_argument("--frog", default="frog"); parser.add_argument("--record", action="store_true"); parser.add_argument("--careful", action="store_true")
    options = parser.parse_args(); file = HERE / "recorded.json"; seen = {}
    with tempfile.TemporaryDirectory() as root:
        if options.careful:
            seen = careful(options.frog, root)
            if options.record:
                file.write_text(json.dumps({**json.loads(file.read_text()), "careful": seen}, indent=1) + "\n")
            return
        with ThreadPoolExecutor(3) as pool:
            made = list(pool.map(lambda name: make(name, Path(root) / name, options.frog), ROUNDS))
        for name, folder in zip(ROUNDS, made):
            runs = [(once(folder / "froglet"), once(folder / "rust")) for _ in range(9)]
            if len({said for pair in runs for _, said in pair}) != 1:
                sys.exit(f"{name}: the two programs do not print the same answer")
            ours, theirs = (statistics.median(pair[side][0] for pair in runs) for side in (0, 1))
            seen[name] = {"rounds": ROUNDS[name], "froglet_ms": round(ours, 1), "rust_ms": round(theirs, 1), "times": round(theirs / ours, 2),
                          "froglet_bytes": (folder / "froglet").stat().st_size, "rust_bytes": (folder / "rust").stat().st_size}
            print(f"{name:16}{ours:8.1f} ms{theirs:9.1f} ms  {theirs / ours:5.2f}x   {seen[name]['froglet_bytes']:>8} {seen[name]['rust_bytes']:>8} bytes", flush=True)
    if options.record:
        old = json.loads(file.read_text()) if file.exists() else {}
        cpu = out(["sysctl", "-n", "machdep.cpu.brand_string"]).strip() if sys.platform == "darwin" else ""
        file.write_text(json.dumps({**old, "date": datetime.date.today().isoformat(), "machine": cpu, "frog": out([options.frog, "--version"]).strip(), "rustc": out(["rustc", "--version"]).strip(), "programs": seen}, indent=1) + "\n")


main()
