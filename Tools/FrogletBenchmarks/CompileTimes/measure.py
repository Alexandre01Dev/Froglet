#!/usr/bin/env python3
"""Times compilers as whole processes and appends one JSON row per sample to a results file.

    measure.py gen <generated-dir> --label L [--runs 5] [--langs froglet,rust,csharp,go,c]
    measure.py froglet <entry.flet> --label L [--runs 5] [--prefix 'Int iterationCount = 1;\\n'] [--no-run]
    measure.py rustc <file.rs> --label L          one Rust file (a library crate) with rustc, opt-level 0 and 3
    measure.py cc <file.c> --label L [--include dir]   one C file with clang -c, -O0 and -O2
    measure.py go <dir> --label L                 one Go main package, cold cache (std pre-built) and rebuilt
    measure.py startup --label L                  the compilers' start-up alone

Every sample records the wall time, the CPU time of the process and its children (user + system, from wait4),
the one-minute load average just before it, and the exit code. The machine is shared with other sessions' jobs,
so every figure is read with its load; summarize.py gives medians and ranges.

Tools, from the environment or these defaults: FROG (the standalone frog, as publish.sh builds it), BENCH (the
FrogletBenchmarks build, for the in-process phases), GO, CARGO, DOTNET, CC (clang: frog's first choice).
Work folders go under $COMPILE_TIMES_BUILD (default ~/build/compile-times).
"""
import argparse
import json
import os
import shutil
import subprocess
import sys
import tempfile
import time

HOME = os.path.expanduser("~")
BUILD = os.environ.get("COMPILE_TIMES_BUILD", os.path.join(HOME, "build", "compile-times"))
FROG = os.environ.get("FROG", os.path.join(BUILD, "frog-publish", "frog"))
BENCH = os.environ.get("BENCH", os.path.join(BUILD, "bench", "FrogletBenchmarks"))
GO = os.environ.get("GO", os.path.join(HOME, "opt", "go1.27.4", "bin", "go"))
CARGO = os.environ.get("CARGO", shutil.which("cargo") or "cargo")
RUSTC = os.environ.get("RUSTC", shutil.which("rustc") or "rustc")
DOTNET = os.environ.get("DOTNET", shutil.which("dotnet") or "dotnet")
CC = os.environ.get("CC", "clang")
FROG_HOME = os.path.join(BUILD, "froghome")

ENV = dict(os.environ)
ENV.update({
    "FROG_HOME": FROG_HOME,
    "FROGLET_CC": CC,
    "NO_COLOR": "1",
    "DOTNET_CLI_TELEMETRY_OPTOUT": "1",
    "DOTNET_NOLOGO": "1",
    "DOTNET_SKIP_FIRST_TIME_EXPERIENCE": "1",
    "GOTOOLCHAIN": "local",
    "GOPROXY": "off",
    "GOFLAGS": "",
    "GOPATH": os.path.join(BUILD, "gopath"),
})

RESULTS = None
LABEL = None
RUNS = 5


def load1():
    with open("/proc/loadavg") as f:
        return float(f.read().split()[0])


def sample(lang, tier, scenario, cmd, cwd, run, env=None, before=None, keep_output=False, **extra):
    """Runs cmd once and appends a row. `before` runs first, untimed (a clean, an edit)."""
    if before is not None:
        before()
    load = load1()
    with tempfile.TemporaryFile() as out:
        start = time.perf_counter()
        process = subprocess.Popen(cmd, cwd=cwd, env=env or ENV, stdout=out, stderr=subprocess.STDOUT)
        _, status, usage = os.wait4(process.pid, 0)
        wall = time.perf_counter() - start
        process.returncode = os.waitstatus_to_exitcode(status)
        out.seek(0)
        text = out.read().decode("utf-8", "replace")
    row = {
        "label": LABEL, "lang": lang, "tier": tier, "scenario": scenario, "run": run,
        "wall_s": round(wall, 4), "cpu_s": round(usage.ru_utime + usage.ru_stime, 4),
        "maxrss_mb": round(usage.ru_maxrss / 1024, 1), "load1": load, "rc": process.returncode,
        "cmd": " ".join(cmd),
    }
    row.update(extra)
    if process.returncode != 0 or keep_output:
        row["output"] = text[-2000:]
    RESULTS.write(json.dumps(row) + "\n")
    RESULTS.flush()
    status_text = "ok" if process.returncode == 0 else f"rc={process.returncode}"
    print(f"{LABEL:>10} {lang:>8} {tier:>14} {scenario:>12} #{run}: {wall:8.3f} s wall {row['cpu_s']:8.3f} s cpu  "
          f"load {load:5.1f} {status_text}", flush=True)
    if process.returncode != 0:
        print(text[-1500:], flush=True)
    return row, text


def rm(path):
    if os.path.isdir(path):
        shutil.rmtree(path)
    elif os.path.exists(path):
        os.remove(path)


class Toggle:
    """A one-line change to one file: the leaf of module 1, `7 + 1)` and `7 + 2)` in turn, so every build sees a
    real change of code (a different constant), not a touched timestamp."""

    def __init__(self, path):
        self.path = path
        self.state = 0

    def __call__(self):
        with open(self.path) as f:
            text = f.read()
        old, new = ("7 + 1)", "7 + 2)") if self.state == 0 else ("7 + 2)", "7 + 1)")
        assert old in text, f"{self.path}: '{old}' not found"
        with open(self.path, "w") as f:
            f.write(text.replace(old, new, 1))
        self.state ^= 1

    def reset(self):
        if self.state == 1:
            self()


# ───────────────────────────── Froglet ─────────────────────────────

def froglet_inprocess(entry, prefix=None, c_out=None, iterations=10):
    """The in-process phases: one fresh process per run, `iterations` compilations in each (iteration 0 cold)."""
    cwd = os.path.dirname(entry)
    for phases_first in (False, True):
        for run in range(RUNS):
            cmd = [BENCH, "compile-times", "--entry", entry, "--iterations", str(iterations)]
            if prefix:
                cmd += ["--prefix", prefix]
            if c_out and run == 0 and not phases_first:
                cmd += ["--c-out", c_out]
            if phases_first:
                cmd += ["--phases-first"]
            row, text = sample("froglet", "inprocess", "phases-first" if phases_first else "official-first",
                               cmd, cwd, run, keep_output=True)
            row.pop("output", None)
            for line in text.splitlines():
                if line.startswith("{"):
                    data = json.loads(line)
                    data.update({"label": LABEL, "lang": "froglet", "tier": "inprocess-iteration", "run": run,
                                 "order": "phases-first" if phases_first else "official-first"})
                    RESULTS.write(json.dumps(data) + "\n")
            RESULTS.flush()


def cc_emitted(c_dir):
    """The C compiler on what the backend emitted: the program and the runtime, apart, at -O0 and -O2."""
    for opt in ("-O0", "-O2"):
        for unit in ("program.c", "froglet-rt.c"):
            for run in range(RUNS):
                sample("froglet", f"cc {opt}", unit, [CC, "-std=c11", opt, "-I", c_dir, "-c", unit, "-o",
                                                      os.devnull], c_dir, run)


def froglet_process(entry, toggle=None, run_tiers=True, entry_function="main"):
    """frog as a user runs it: check (the VM tier's compile), run on each tier, the native cache cold and hot."""
    cwd = os.path.dirname(entry)
    native_cache = os.path.join(FROG_HOME, "cache", "native")
    for run in range(RUNS):
        sample("froglet", "vm", "cold", [FROG, "check", entry], cwd, run)
    if run_tiers:
        entry_args = ["--entry", entry_function] if entry_function else []
        for tier in ("vm", "il"):
            for run in range(RUNS):
                sample("froglet", f"run --{tier}", "cold", [FROG, "run", entry, f"--{tier}", *entry_args], cwd, run,
                       keep_output=run == 0)
        for run in range(RUNS):
            sample("froglet", "run --native", "cold", [FROG, "run", entry, "--native", *entry_args], cwd, run,
                   before=lambda: rm(native_cache), keep_output=run == 0)
        for run in range(RUNS):
            sample("froglet", "run --native", "cached", [FROG, "run", entry, "--native", *entry_args], cwd, run)
    if toggle is not None:
        for run in range(RUNS):
            sample("froglet", "vm", "incremental", [FROG, "check", entry], cwd, run, before=toggle)
        if run_tiers:
            for run in range(RUNS):
                sample("froglet", "run --native", "incremental", [FROG, "run", entry, "--native", "--entry",
                                                                  entry_function], cwd, run, before=toggle)
        toggle.reset()


# ───────────────────────────── other languages ─────────────────────────────

def rust_project(root, toggle):
    target = os.path.join(BUILD, "cargo-target", LABEL)
    env = dict(ENV, CARGO_TARGET_DIR=target)
    for profile, flags in (("debug", []), ("release", ["--release"])):
        for run in range(RUNS):
            sample("rust", f"cargo {profile}", "cold", [CARGO, "build", "-q", *flags], root, run, env=env,
                   before=lambda: rm(target))
        for run in range(RUNS):
            sample("rust", f"cargo {profile}", "incremental", [CARGO, "build", "-q", *flags], root, run, env=env,
                   before=toggle)
        toggle.reset()
        subprocess.run([CARGO, "build", "-q", *flags], cwd=root, env=env, check=True)
    rm(target)


def csharp_project(root, toggle):
    def clean():
        rm(os.path.join(root, "bin"))
        rm(os.path.join(root, "obj"))

    cold = [DOTNET, "build", "-c", "Release", "-nologo", "-v", "q", "-nodeReuse:false", "-p:UseSharedCompilation=false"]
    warm = [DOTNET, "build", "-c", "Release", "-nologo", "-v", "q"]
    for run in range(RUNS):
        sample("csharp", "dotnet build", "cold", cold, root, run, before=clean)
    # The warm figures use the build servers dotnet keeps by default (MSBuild nodes, the VBCSCompiler server):
    # one untimed build starts them.
    subprocess.run(warm, cwd=root, env=ENV, check=True, stdout=subprocess.DEVNULL)
    for run in range(RUNS):
        sample("csharp", "dotnet build", "warm-server", warm, root, run, before=clean)
    for run in range(RUNS):
        sample("csharp", "dotnet build", "incremental", warm, root, run, before=toggle)
    toggle.reset()
    clean()


def go_std_cache():
    """A Go build cache holding the standard library only, so that a cold project build compiles the project and
    not fmt and the runtime, as Rust's and C#'s standard libraries come pre-built."""
    seed = os.path.join(BUILD, "gocache-std")
    if not os.path.isdir(seed):
        hello = tempfile.mkdtemp(dir=BUILD)
        with open(os.path.join(hello, "go.mod"), "w") as f:
            f.write("module hello\n\ngo 1.27\n")
        with open(os.path.join(hello, "main.go"), "w") as f:
            f.write('package main\n\nimport "fmt"\n\nfunc main() { fmt.Println(1) }\n')
        subprocess.run([GO, "build", "-o", os.devnull, "."], cwd=hello, env=dict(ENV, GOCACHE=seed), check=True)
        rm(hello)
    return seed


def go_project(root, toggle):
    seed = go_std_cache()
    cache = os.path.join(BUILD, "gocache-run")
    env = dict(ENV, GOCACHE=cache)

    def fresh():
        rm(cache)
        shutil.copytree(seed, cache)

    for run in range(RUNS):
        sample("go", "go build", "cold", [GO, "build", "-o", os.path.join(root, "gen.bin"), "."], root, run, env=env,
               before=fresh)
    for run in range(RUNS):
        sample("go", "go build", "incremental", [GO, "build", "-o", os.path.join(root, "gen.bin"), "."], root, run,
               env=env, before=toggle)
    toggle.reset()
    rm(cache)
    rm(os.path.join(root, "gen.bin"))


def c_project(root, toggle):
    jobs = str(os.cpu_count())
    for opt in ("-O0", "-O2"):
        make = ["make", "-s", f"-j{jobs}", f"CC={CC}", f"OPT={opt}"]

        def clean():
            subprocess.run(["make", "-s", "clean"], cwd=root, check=True)

        for run in range(RUNS):
            sample("c", f"make {opt}", "cold", make, root, run, before=clean)
        for run in range(RUNS):
            sample("c", f"make {opt}", "incremental", make, root, run, before=toggle)
        toggle.reset()
        clean()


# ───────────────────────────── commands ─────────────────────────────

def command_gen(args):
    root = os.path.abspath(args.dir)
    langs = args.langs.split(",")
    work = os.path.join(BUILD, "work", LABEL)
    rm(work)
    shutil.copytree(root, work)
    print(f"{LABEL}: copied to {work}", flush=True)
    if "froglet" in langs:
        d = os.path.join(work, "froglet")
        entry = os.path.join(d, "main.flet")
        c_out = os.path.join(BUILD, "emitted-c", LABEL)
        froglet_inprocess(entry, c_out=c_out)
        cc_emitted(c_out)
        froglet_process(entry, toggle=Toggle(os.path.join(d, "m0001.flet")))
    if "rust" in langs:
        rust_project(os.path.join(work, "rust"), Toggle(os.path.join(work, "rust", "src", "m0001.rs")))
    if "csharp" in langs:
        csharp_project(os.path.join(work, "csharp"), Toggle(os.path.join(work, "csharp", "M0001.cs")))
    if "go" in langs:
        go_project(os.path.join(work, "go"), Toggle(os.path.join(work, "go", "m0001", "m0001.go")))
    if "c" in langs:
        c_project(os.path.join(work, "c"), Toggle(os.path.join(work, "c", "m0001.c")))
    rm(work)


def command_froglet(args):
    entry = os.path.abspath(args.entry)
    c_out = os.path.join(BUILD, "emitted-c", LABEL)
    froglet_inprocess(entry, prefix=args.prefix, c_out=c_out)
    if os.path.exists(os.path.join(c_out, "program.c")):
        cc_emitted(c_out)
    if not args.no_process:
        froglet_process(entry, run_tiers=not args.no_run, entry_function=args.entry_function)


def command_rustc(args):
    source = os.path.abspath(args.file)
    out = tempfile.mkdtemp(dir=BUILD)
    for opt in ("0", "3"):
        for run in range(RUNS):
            sample("rust", f"rustc -O{opt}", "cold", [RUSTC, "--edition", "2021", "-C", f"opt-level={opt}",
                                                     "--crate-type", "lib", source, "--out-dir", out],
                   out, run)
    rm(out)


def command_cc(args):
    source = os.path.abspath(args.file)
    include = ["-I", os.path.abspath(args.include)] if args.include else []
    for opt in ("-O0", "-O2"):
        for run in range(RUNS):
            sample("c", f"cc {opt}", "cold", [CC, "-std=c11", opt, *include, "-c", source, "-o", os.devnull],
                   os.path.dirname(source), run)


def command_go(args):
    root = os.path.abspath(args.dir)
    seed = go_std_cache()
    cache = os.path.join(BUILD, "gocache-run")
    env = dict(ENV, GOCACHE=cache)

    def fresh():
        rm(cache)
        shutil.copytree(seed, cache)

    for run in range(RUNS):
        sample("go", "go build", "cold", [GO, "build", "-o", os.devnull, "."], root, run, env=env, before=fresh)
    rm(cache)


def command_startup(args):
    empty = os.path.join(BUILD, "empty")
    os.makedirs(empty, exist_ok=True)
    open(os.path.join(empty, "empty.flet"), "w").close()
    for name, frog in (("frog", FROG), ("frog-r2r", os.path.join(BUILD, "frog-r2r", "frog"))):
        if not os.path.exists(frog):
            continue
        for run in range(RUNS):
            sample("froglet", f"{name} --version", "startup", [frog, "--version"], empty, run)
        for run in range(RUNS):
            sample("froglet", f"{name} check", "empty file", [frog, "check", "empty.flet"], empty, run)
    for run in range(RUNS):
        sample("froglet", "bench", "empty file", [BENCH, "compile-times", "--entry", "empty.flet", "--iterations",
                                                  "1"], empty, run)
    for run in range(RUNS):
        sample("rust", "rustc", "--version", [RUSTC, "--version"], empty, run)
    for run in range(RUNS):
        sample("go", "go", "version", [GO, "version"], empty, run)
    for run in range(RUNS):
        sample("csharp", "dotnet", "--version", [DOTNET, "--version"], empty, run)


def main():
    global RESULTS, LABEL, RUNS
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--results", default=os.path.join(BUILD, "results.jsonl"))
    parser.add_argument("--runs", type=int, default=5)
    sub = parser.add_subparsers(dest="command", required=True)
    p = sub.add_parser("gen")
    p.add_argument("dir")
    p.add_argument("--label", required=True)
    p.add_argument("--langs", default="froglet,rust,csharp,go,c")
    p = sub.add_parser("froglet")
    p.add_argument("entry")
    p.add_argument("--label", required=True)
    p.add_argument("--prefix")
    p.add_argument("--no-run", action="store_true", help="time frog check only, not frog run on each tier")
    p.add_argument("--no-process", action="store_true", help="the in-process phases and cc only")
    p.add_argument("--entry-function", default="main")
    p = sub.add_parser("rustc")
    p.add_argument("file")
    p.add_argument("--label", required=True)
    p = sub.add_parser("cc")
    p.add_argument("file")
    p.add_argument("--label", required=True)
    p.add_argument("--include")
    p = sub.add_parser("go")
    p.add_argument("dir")
    p.add_argument("--label", required=True)
    p = sub.add_parser("startup")
    p.add_argument("--label", default="startup")
    args = parser.parse_args()
    LABEL = args.label
    RUNS = args.runs
    os.makedirs(BUILD, exist_ok=True)
    os.makedirs(FROG_HOME, exist_ok=True)
    with open(args.results, "a") as RESULTS:
        globals()["RESULTS"] = RESULTS
        {"gen": command_gen, "froglet": command_froglet, "rustc": command_rustc, "cc": command_cc,
         "go": command_go, "startup": command_startup}[args.command](args)


if __name__ == "__main__":
    sys.exit(main())
