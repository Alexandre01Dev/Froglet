#!/usr/bin/env python3
"""The harness of the Froglet Canon benchmarks (README in ../canon-2026-12-10.md).

    py run.py prepare            build frog, publish Packages/canon to a folder registry, install the Froglet project,
                                 build the native binaries, the .NET and the Rust references
    py run.py dry                run every case once on every implementation, print check and status (no CSV)
    py run.py measure --csv F    run every case, write the CSV (case, implementation, backend, median_ms, ...)

Everything generated goes under the work folder (--work, or CANON_WORK, default ../../../../canon-work next to the
repository): the frog build, FROG_HOME, the registry, the installed project, the native binaries, the .NET and Rust
builds, the files of files1000. Nothing is written in the repository but the CSV.

Each implementation prints `RESULT <case> <check> t1 t2 t3 t4 t5` (ms): one warmup run, then five timed runs, inside
the process, so start-up and (for Froglet) compilation are excluded. Each case runs in its own process; the harness
takes the median and the range of the five, and the process's peak working set (Windows), which for the Froglet VM
and IL tier includes frog itself (the compiler runs in the same process).
"""
import argparse
import csv
import ctypes
import json
import os
import shutil
import statistics
import subprocess
import sys
import time
from ctypes import wintypes
from pathlib import Path

HERE = Path(__file__).resolve().parent
REPO = HERE.parents[2]
CASES = ["json100k", "csv100k", "gzip10mb", "sha256_100mb", "blake3_100mb", "aesgcm_100mb", "files1000",
         "regex10mb", "decimal"]
# The Froglet file of each case (blake3: Canon has no BLAKE3).
FLET = {"json100k": "json", "csv100k": "csv", "gzip10mb": "gzip", "sha256_100mb": "sha256",
        "aesgcm_100mb": "aesgcm", "files1000": "files", "regex10mb": "regex", "decimal": "decimal"}
# What each reference has; a case it lacks is written to the CSV as skipped with the reason.
DOTNET = {"json100k", "csv100k", "gzip10mb", "sha256_100mb", "aesgcm_100mb", "files1000", "regex10mb", "decimal"}
NODE = {"json100k", "csv100k", "gzip10mb", "sha256_100mb", "aesgcm_100mb", "files1000", "regex10mb"}
RUST = {"json100k", "csv100k", "gzip10mb", "sha256_100mb", "blake3_100mb", "aesgcm_100mb", "files1000", "regex10mb"}
SKIP_REASON = {
    ("froglet", "blake3_100mb"): "Canon has no BLAKE3 (canon.crypto: SHA-1/2, HMAC, HKDF, PBKDF2, AEAD)",
    ("dotnet", "blake3_100mb"): "no BLAKE3 in the .NET base class library",
    ("node", "blake3_100mb"): "no BLAKE3 in node:crypto",
    ("node", "decimal"): "no decimal type in Node",
    ("rust", "decimal"): "no decimal type in Rust std",
}
RUST_LIBRARY = {"json100k": "serde_json 1.0", "gzip10mb": "flate2 1.1 (miniz_oxide)", "sha256_100mb": "sha2 0.10",
                "blake3_100mb": "blake3 1.8", "aesgcm_100mb": "ring 0.17", "regex10mb": "regex 1.13",
                "csv100k": "std (split)", "files1000": "std"}
DOTNET_LIBRARY = {"json100k": "System.Text.Json (JsonNode)", "csv100k": "string.Split",
                  "gzip10mb": "GZipStream (zlib-ng, level 6)", "sha256_100mb": "SHA256.HashData",
                  "aesgcm_100mb": "AesGcm", "files1000": "File", "regex10mb": "Regex (interpreted)",
                  "decimal": "System.Decimal"}
NODE_LIBRARY = {"json100k": "JSON", "csv100k": "String.split", "gzip10mb": "node:zlib (level 6)",
                "sha256_100mb": "node:crypto", "aesgcm_100mb": "node:crypto", "files1000": "node:fs (sync)",
                "regex10mb": "RegExp"}
RUST_CARGO = """[package]
name = "canonbench"
version = "0.1.0"
edition = "2021"
publish = false

[[bin]]
name = "canonbench"
path = "main.rs"

[dependencies]
serde_json = "1"
flate2 = "1"
sha2 = "0.10"
blake3 = "1"
ring = "0.17"
regex = "1"

[profile.release]
codegen-units = 1
"""


def environment(work: Path) -> dict:
    env = dict(os.environ)
    env["FROG_HOME"] = str(work / "home")
    env["FROG_REGISTRY"] = str(work / "registry")
    env["CARGO_BUILD_JOBS"] = "2"
    env["CARGO_NET_OFFLINE"] = "true"
    env["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1"
    # The native binaries load frogsys.dll (canon.sys), which frog builds into its cache, not next to them.
    for library in sorted((work / "home" / "cache" / "native-builds").glob("*/frogsys.dll")):
        env["PATH"] = str(library.parent) + os.pathsep + env.get("PATH", "")
    return env


def frog(work: Path) -> Path:
    return work / "frog" / ("frog.exe" if os.name == "nt" else "frog")


def step(title: str, command: list, cwd: Path, env: dict, check: bool = True) -> int:
    print(f"== {title}: {' '.join(str(c) for c in command)}", flush=True)
    code = subprocess.call([str(c) for c in command], cwd=cwd, env=env)
    if check and code != 0:
        sys.exit(f"{title} failed with exit code {code}")
    return code


def prepare(work: Path, stages: set) -> None:
    env = environment(work)
    work.mkdir(parents=True, exist_ok=True)
    if "frog" in stages:
        prepare_frog(work, env)
    if "canon" in stages:
        prepare_canon(work, env)
    if "native" in stages:
        prepare_native(work, env)
    if "dotnet" in stages:
        prepare_dotnet(work, env)
    if "rust" in stages:
        prepare_rust(work, env)


def prepare_frog(work: Path, env: dict) -> None:
    # 1. frog, Release, without MOSS (it needs a LilyFrame checkout).
    step("frog", ["dotnet", "build", REPO / "Tools/FrogCli/FrogCli.csproj", "-c", "Release", "-m:1", "-nologo",
                  "-v", "q", "-p:SkipNativeEngineBuild=true", "-p:FrogletMoss=false", f"-p:OutDir={work / 'frog'}/"],
         REPO, env)


def prepare_canon(work: Path, env: dict) -> None:
    # 2. Canon, published to a folder registry, as a user would get it (frogsys is built where it is installed).
    shutil.rmtree(work / "canon", ignore_errors=True)
    shutil.rmtree(work / "registry", ignore_errors=True)
    shutil.copytree(REPO / "Packages/canon", work / "canon", ignore=shutil.ignore_patterns("target", ".frog"))
    if not (work / "home" / "keys").exists():
        step("signing key", [frog(work), "key", "generate", "--plain"], work, env)
    for package in ["sys", "path", "regex", "text", "math", "data", "compress", "crypto", "fs"]:
        step(f"publish canon.{package}", [frog(work), "publish", "--plain", "--no-source"], work / "canon" / package, env)
    # 3. The Froglet project: canon.sys added by name (cargo builds frogsys offline), then the rest.
    shutil.rmtree(work / "flet", ignore_errors=True)
    shutil.copytree(HERE / "flet", work / "flet")
    # `frog add` of a name the manifest already lists installs every dependency and grants canon.sys its cargo build
    # (offline: CARGO_NET_OFFLINE, the crates of frogsys/Cargo.lock must be in the cargo cache).
    step("frog add canon.sys", [frog(work), "add", "canon.sys", "--allow-new", "--allow-capability", "ffi",
                                "--allow-network-build", "--plain"], work / "flet", env)


def prepare_native(work: Path, env: dict) -> None:
    # 4. The native binaries: frog run --native builds each into FROG_HOME/cache/native/<key>/; keep their paths.
    index = work / "native-binaries.json"
    binaries = json.loads(index.read_text(encoding="utf-8")) if index.exists() else {}
    for case, file in FLET.items():
        if case in binaries and Path(binaries[case]).exists():
            continue
        before = set((work / "home" / "cache" / "native").glob("*/program.exe"))
        step(f"native {case}", [frog(work), "run", "--native", "--plain", f"{file}.flet"], work / "flet", env,
             check=False)
        built = set((work / "home" / "cache" / "native").glob("*/program.exe")) - before
        if len(built) == 1:
            binaries[case] = str(built.pop())
        else:
            print(f"   no new native binary for {case} ({len(built)} found)")
        index.write_text(json.dumps(binaries, indent=2), encoding="utf-8")


def prepare_dotnet(work: Path, env: dict) -> None:
    # 5. .NET reference, built outside the repository.
    shutil.rmtree(work / "dotnet-src", ignore_errors=True)
    shutil.copytree(HERE / "dotnet", work / "dotnet-src")
    step("dotnet reference", ["dotnet", "build", work / "dotnet-src" / "CanonBench.csproj", "-c", "Release", "-m:1",
                              "-nologo", "-v", "q", f"-p:OutDir={work / 'dotnet-out'}/"], work, env)


def prepare_rust(work: Path, env: dict) -> None:
    # 6. Rust reference: a throwaway cargo project (its crates never enter the repository).
    rust = work / "rust"
    rust.mkdir(exist_ok=True)
    (rust / "Cargo.toml").write_text(RUST_CARGO, encoding="utf-8")
    shutil.copy(HERE / "rust" / "main.rs", rust / "main.rs")
    step("rust reference", ["cargo", "build", "--release", "--offline", "-j", "2"], rust, env)


class ProcessMemoryCounters(ctypes.Structure):
    _fields_ = [("cb", wintypes.DWORD), ("PageFaultCount", wintypes.DWORD),
                ("PeakWorkingSetSize", ctypes.c_size_t), ("WorkingSetSize", ctypes.c_size_t),
                ("QuotaPeakPagedPoolUsage", ctypes.c_size_t), ("QuotaPagedPoolUsage", ctypes.c_size_t),
                ("QuotaPeakNonPagedPoolUsage", ctypes.c_size_t), ("QuotaNonPagedPoolUsage", ctypes.c_size_t),
                ("PagefileUsage", ctypes.c_size_t), ("PeakPagefileUsage", ctypes.c_size_t)]


def peak_mb(process: subprocess.Popen):
    if os.name != "nt":
        return None
    counters = ProcessMemoryCounters()
    counters.cb = ctypes.sizeof(counters)
    psapi = ctypes.WinDLL("psapi")
    psapi.GetProcessMemoryInfo.argtypes = [wintypes.HANDLE, ctypes.POINTER(ProcessMemoryCounters), wintypes.DWORD]
    if not psapi.GetProcessMemoryInfo(int(process._handle), ctypes.byref(counters), counters.cb):
        return None
    return counters.PeakWorkingSetSize / (1024 * 1024)


def runs(work: Path, implementations: list, cases: list):
    """(case, implementation, backend, library, command, cwd) for every pair; command None means skipped."""
    binaries = json.loads((work / "native-binaries.json").read_text(encoding="utf-8")) \
        if (work / "native-binaries.json").exists() else {}
    dotnet = work / "dotnet-out" / ("CanonBench.exe" if os.name == "nt" else "CanonBench")
    rust = work / "rust" / "target" / "release" / ("canonbench.exe" if os.name == "nt" else "canonbench")
    for case in cases:
        for implementation in implementations:
            if implementation.startswith("froglet-"):
                backend = implementation.split("-", 1)[1]
                if case not in FLET:
                    yield case, "froglet", backend, "", None, SKIP_REASON[("froglet", case)]
                elif backend == "native":
                    binary = binaries.get(case)
                    yield (case, "froglet", backend, "Canon", [binary] if binary else None,
                           "" if binary else "no native binary: frog run --native failed in prepare (see its log)")
                else:
                    yield (case, "froglet", backend, "Canon",
                           [str(frog(work)), "run", f"--{backend}", "--plain", f"{FLET[case]}.flet"], "")
            elif implementation == "dotnet":
                yield (case, "dotnet", "net10.0", DOTNET_LIBRARY.get(case, ""),
                       [str(dotnet), case, str(work / "work-dotnet")] if case in DOTNET else None,
                       SKIP_REASON.get(("dotnet", case), ""))
            elif implementation == "rust":
                yield (case, "rust", "release", RUST_LIBRARY.get(case, ""),
                       [str(rust), case, str(work / "work-rust")] if case in RUST else None,
                       SKIP_REASON.get(("rust", case), ""))
            elif implementation == "node":
                yield (case, "node", process_version(), NODE_LIBRARY.get(case, ""),
                       ["node", str(HERE / "node" / "bench.mjs"), case, str(work / "work-node")] if case in NODE
                       else None, SKIP_REASON.get(("node", case), ""))


_NODE_VERSION = None


def process_version():
    global _NODE_VERSION
    if _NODE_VERSION is None:
        _NODE_VERSION = "node " + subprocess.run(["node", "--version"], capture_output=True, text=True).stdout.strip()
    return _NODE_VERSION


def run_one(command: list, cwd: Path, env: dict, timeout: float):
    started = time.perf_counter()
    process = subprocess.Popen(command, cwd=cwd, env=env, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True,
                               encoding="utf-8", errors="replace")
    try:
        out, err = process.communicate(timeout=timeout)
    except subprocess.TimeoutExpired:
        process.kill()
        out, err = process.communicate()
        return None, None, f"timeout after {timeout:.0f} s", time.perf_counter() - started
    memory = peak_mb(process)
    wall = time.perf_counter() - started
    for line in out.splitlines():
        if line.startswith("RESULT "):
            parts = line.split()
            return (parts[2], [float(t) for t in parts[3:]]), memory, "", wall
    lines = [line.strip() for line in (err + "\n" + out).splitlines() if line.strip()]
    return None, memory, f"exit {process.returncode}: " + " | ".join(lines[-3:])[:300], wall


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("command", choices=["prepare", "dry", "measure", "abab"])
    parser.add_argument("--rounds", type=int, default=5, help="abab: rounds alternating Froglet and its references")
    parser.add_argument("--conditions", default="", help="written to the CSV's conditions column")
    parser.add_argument("--work", default=os.environ.get("CANON_WORK", str(REPO.parent / "canon-work")))
    parser.add_argument("--csv", help="the CSV to write (measure)")
    parser.add_argument("--implementations", default="froglet-native,froglet-il,froglet-vm,dotnet,rust,node")
    parser.add_argument("--cases", default=",".join(CASES))
    parser.add_argument("--stages", default="frog,canon,native,dotnet,rust", help="prepare: what to build")
    parser.add_argument("--timeout", type=float, default=900, help="seconds per process")
    parser.add_argument("--known-timeouts", default="",
                        help="case:implementation-backend pairs (froglet-vm, dotnet...) that already timed out in the dry "
                             "run: recorded as failed without being run again, e.g. json100k:froglet-vm")
    args = parser.parse_args()
    work = Path(args.work).resolve()
    if args.command == "prepare":
        prepare(work, set(args.stages.split(",")))
        return
    env = environment(work)
    if args.command == "abab":
        abab(work, env, args)
        return
    rows = []
    begun = time.perf_counter()
    for case, implementation, backend, library, command, note in runs(
            work, args.implementations.split(","), args.cases.split(",")):
        row = {"case": case, "implementation": implementation, "backend": backend, "library": library,
               "median_ms": "", "min_ms": "", "max_ms": "", "stdev_ms": "", "peak_mb": "", "check": "",
               "status": "skipped", "note": note}
        known = f"{case}:{implementation}-{backend}" in args.known_timeouts.split(",") or             f"{case}:{implementation}" in args.known_timeouts.split(",")
        if command is not None and known:
            row["status"] = "failed"
            row["note"] = f"timeout: warmup + 5 runs did not finish in {args.timeout:.0f} s (dry run); not run again"
            print(f"{case:14} {implementation:8} {backend:12} failed  {row['note']}", flush=True)
        elif command is not None:
            cwd = work / "flet" if implementation == "froglet" else work
            result, memory, error, wall = run_one(command, cwd, env, args.timeout)
            row["peak_mb"] = f"{memory:.0f}" if memory is not None else ""
            if result is None:
                row["status"], row["note"] = "failed", error
            else:
                check, times = result
                row.update(status="ok", check=check, median_ms=f"{statistics.median(times):.2f}",
                           min_ms=f"{min(times):.2f}", max_ms=f"{max(times):.2f}",
                           stdev_ms=f"{statistics.stdev(times):.2f}")
            print(f"{case:14} {implementation:8} {backend:12} {row['status']:7} median {row['median_ms']:>10} ms "
                  f"[{row['min_ms']}-{row['max_ms']}] peak {row['peak_mb']} MB check {row['check']} "
                  f"({wall:.1f} s) {row['note']}", flush=True)
        else:
            print(f"{case:14} {implementation:8} {backend:12} skipped {note}", flush=True)
        rows.append(row)
    print(f"total {time.perf_counter() - begun:.0f} s")
    if args.command == "measure" and args.csv:
        with open(args.csv, "w", newline="", encoding="utf-8") as stream:
            writer = csv.DictWriter(stream, fieldnames=list(rows[0].keys()), lineterminator="\n")
            writer.writeheader()
            writer.writerows(rows)
        print(f"wrote {args.csv}")


def abab(work: Path, env: dict, args) -> None:
    """Relative measurement on a busy machine: for each case, `rounds` rounds that run Froglet native then each
    reference, one process each, in alternation (A B C D A B C D ...). Every process does its own warmup and five timed
    runs; its median is one sample. The ratio Froglet / reference is taken per round (both ran under nearly the same
    load), and the CSV gives the median of those ratios with their range, next to the median of the samples."""
    implementations = args.implementations.split(",")
    rows = []
    begun = time.perf_counter()
    for case in args.cases.split(","):
        entries = [r for r in runs(work, implementations, [case])]
        samples = {(i, b): [] for _, i, b, _, _, _ in entries}
        checks, peaks, errors = {}, {}, {}
        for round_ in range(args.rounds):
            for _, implementation, backend, _, command, _ in entries:
                key = (implementation, backend)
                if command is None or key in errors:
                    continue
                cwd = work / "flet" if implementation == "froglet" else work
                result, memory, error, wall = run_one(command, cwd, env, args.timeout)
                if result is None:
                    errors[key] = error
                    print(f"{case:14} r{round_} {implementation:8} {backend:10} failed {error}", flush=True)
                    continue
                checks[key] = result[0]
                peaks[key] = max(peaks.get(key, 0), memory or 0)
                samples[key].append(statistics.median(result[1]))
                print(f"{case:14} r{round_} {implementation:8} {backend:10} {samples[key][-1]:10.2f} ms "
                      f"({wall:.1f} s)", flush=True)
        froglet = next(((i, b) for _, i, b, _, _, _ in entries if i == "froglet"), None)
        for _, implementation, backend, library, command, note in entries:
            key = (implementation, backend)
            row = {"case": case, "implementation": implementation, "backend": backend, "library": library,
                   "median_ms": "", "min_ms": "", "max_ms": "", "rounds": "", "ratio_froglet_over_this": "",
                   "ratio_min": "", "ratio_max": "", "peak_mb": "", "check": checks.get(key, ""),
                   "status": "skipped" if command is None else ("failed" if key in errors else "ok"),
                   "conditions": args.conditions, "note": errors.get(key, note)}
            values = samples[key]
            if values:
                row.update(median_ms=f"{statistics.median(values):.2f}", min_ms=f"{min(values):.2f}",
                           max_ms=f"{max(values):.2f}", rounds=str(len(values)), peak_mb=f"{peaks[key]:.0f}")
            if froglet and key != froglet and values and samples[froglet]:
                ratios = [f / r for f, r in zip(samples[froglet], values)]
                row.update(ratio_froglet_over_this=f"{statistics.median(ratios):.2f}",
                           ratio_min=f"{min(ratios):.2f}", ratio_max=f"{max(ratios):.2f}")
            rows.append(row)
            print(f"== {case:14} {implementation:8} {backend:10} {row['status']:7} median {row['median_ms']:>10} "
                  f"ratio {row['ratio_froglet_over_this']} [{row['ratio_min']}-{row['ratio_max']}]", flush=True)
    print(f"total {time.perf_counter() - begun:.0f} s")
    if args.csv:
        with open(args.csv, "w", newline="", encoding="utf-8") as stream:
            writer = csv.DictWriter(stream, fieldnames=list(rows[0].keys()), lineterminator="\n")
            writer.writeheader()
            writer.writerows(rows)
        print(f"wrote {args.csv}")


if __name__ == "__main__":
    main()
