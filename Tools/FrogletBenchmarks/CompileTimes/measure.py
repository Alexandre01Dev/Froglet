#!/usr/bin/env python3
"""Times compilers as whole processes and appends one JSON row per sample to a results file.

    measure.py gen <generated-dir> --label L [--runs 5] [--langs froglet,rust,csharp,go,c]
    measure.py froglet <entry.flet> --label L [--runs 5] [--prefix 'Int iterationCount = 1;\\n'] [--no-run]
    measure.py rustc <file.rs> --label L          one Rust file (a library crate) with rustc, opt-level 0 and 3
    measure.py cc <file.c> --label L [--include dir]   one C file with clang -c, -O0 and -O2
    measure.py emitted <c-dir> --label L          the C compiler on the backend's output (compile-times --c-out)
    measure.py variants [name=entry.flet]… --frog a=path --frog b=path   frog builds compared, interleaved
    measure.py go <dir> --label L                 one Go main package, cold cache (std pre-built) and rebuilt
    measure.py startup --label L                  the compilers' start-up alone

Every sample records the wall time, the CPU time of the process and its children (user + system), their peak
memory, the machine's load, and the exit code. The machine is shared with other work, so every figure is read with
its load; summarize.py gives medians and ranges.

On Linux, CPU time and peak RSS come from wait4 and the load is the one-minute load average just before the sample.
On Windows (winproc below), the command runs in a Win32 job object: CPU time is the job's total user + kernel time
(every process of the tree, the ones that already exited included), memory is the largest peak *committed private
memory* of one process of the job (not RSS: Windows has no cheap peak-RSS of a process tree), and the load is what
the rest of the machine used during the sample, in busy cores (GetSystemTimes over the sample minus the job's own
CPU time). Children start with CREATE_NO_WINDOW, so nothing shows on screen.

Tools, from the environment or these defaults: FROG (the standalone frog, as publish.sh builds it), BENCH (the
FrogletBenchmarks build, for the in-process phases), GO, CARGO, DOTNET, CC (clang: frog's first choice).
Work folders go under $COMPILE_TIMES_BUILD (default ~/build/compile-times).
"""
import argparse
import ctypes
import json
import os
import shutil
import subprocess
import sys
import tempfile
import time

HOME = os.path.expanduser("~")
EXE = ".exe" if os.name == "nt" else ""
BUILD = os.environ.get("COMPILE_TIMES_BUILD", os.path.join(HOME, "build", "compile-times"))
FROG = os.environ.get("FROG", os.path.join(BUILD, "frog-publish", "frog" + EXE))
BENCH = os.environ.get("BENCH", os.path.join(BUILD, "bench", "FrogletBenchmarks" + EXE))
GO = os.environ.get("GO", os.path.join(HOME, "opt", "go1.27.4", "bin", "go"))
CARGO = os.environ.get("CARGO", shutil.which("cargo") or "cargo")
RUSTC = os.environ.get("RUSTC", shutil.which("rustc") or "rustc")
DOTNET = os.environ.get("DOTNET", shutil.which("dotnet") or "dotnet")
CC = os.environ.get("CC", "clang")
# MinGW's make on Windows; the generated Makefile and the clean step do not need a POSIX shell.
MAKE = os.environ.get("MAKE", "mingw32-make" if os.name == "nt" else "make")
WINDOWS = os.name == "nt"
# Untimed helper processes get no window either.
HIDDEN = {"creationflags": 0x08000000} if WINDOWS else {}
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


class winproc:
    """Win32 replacement for Popen + wait4: one job object per sample, for the CPU time of the whole process tree
    and its peak memory, and GetSystemTimes for what the rest of the machine did meanwhile."""

    class IO_COUNTERS(ctypes.Structure):
        _fields_ = [(n, ctypes.c_ulonglong) for n in ("ReadOperationCount", "WriteOperationCount", "OtherOperationCount",
                                                       "ReadTransferCount", "WriteTransferCount", "OtherTransferCount")]

    class BASIC_LIMIT(ctypes.Structure):
        _fields_ = [("PerProcessUserTimeLimit", ctypes.c_longlong), ("PerJobUserTimeLimit", ctypes.c_longlong),
                    ("LimitFlags", ctypes.c_uint32), ("MinimumWorkingSetSize", ctypes.c_size_t),
                    ("MaximumWorkingSetSize", ctypes.c_size_t), ("ActiveProcessLimit", ctypes.c_uint32),
                    ("Affinity", ctypes.c_size_t), ("PriorityClass", ctypes.c_uint32),
                    ("SchedulingClass", ctypes.c_uint32)]

    class EXTENDED_LIMIT(ctypes.Structure):
        pass

    EXTENDED_LIMIT._fields_ = [("BasicLimitInformation", BASIC_LIMIT), ("IoInfo", IO_COUNTERS),
                               ("ProcessMemoryLimit", ctypes.c_size_t), ("JobMemoryLimit", ctypes.c_size_t),
                               ("PeakProcessMemoryUsed", ctypes.c_size_t), ("PeakJobMemoryUsed", ctypes.c_size_t)]

    class BASIC_ACCOUNTING(ctypes.Structure):
        _fields_ = [("TotalUserTime", ctypes.c_longlong), ("TotalKernelTime", ctypes.c_longlong),
                    ("ThisPeriodTotalUserTime", ctypes.c_longlong), ("ThisPeriodTotalKernelTime", ctypes.c_longlong),
                    ("TotalPageFaultCount", ctypes.c_uint32), ("TotalProcesses", ctypes.c_uint32),
                    ("ActiveProcesses", ctypes.c_uint32), ("TotalTerminatedProcesses", ctypes.c_uint32)]

    CREATE_SUSPENDED = 0x00000004
    CREATE_NO_WINDOW = 0x08000000
    BELOW_NORMAL = 0x00004000

    @classmethod
    def _apis(cls):
        if not hasattr(cls, "k32"):
            from ctypes import wintypes
            cls.k32 = ctypes.WinDLL("kernel32", use_last_error=True)
            cls.ntdll = ctypes.WinDLL("ntdll")
            cls.k32.CreateJobObjectW.restype = wintypes.HANDLE
            cls.k32.CreateJobObjectW.argtypes = [ctypes.c_void_p, wintypes.LPCWSTR]
            cls.k32.AssignProcessToJobObject.argtypes = [wintypes.HANDLE, wintypes.HANDLE]
            cls.k32.QueryInformationJobObject.argtypes = [wintypes.HANDLE, ctypes.c_int, ctypes.c_void_p,
                                                          wintypes.DWORD, ctypes.c_void_p]
            cls.k32.CloseHandle.argtypes = [wintypes.HANDLE]
            cls.k32.GetSystemTimes.argtypes = [ctypes.POINTER(ctypes.c_ulonglong)] * 3
            cls.ntdll.NtResumeProcess.argtypes = [wintypes.HANDLE]
        return cls.k32, cls.ntdll

    @classmethod
    def system_busy(cls):
        """Seconds of CPU the whole machine spent busy (all cores) since boot, and the logical core count."""
        k32, _ = cls._apis()
        idle, kernel, user = (ctypes.c_ulonglong() for _ in range(3))
        k32.GetSystemTimes(ctypes.byref(idle), ctypes.byref(kernel), ctypes.byref(user))
        return (kernel.value + user.value - idle.value) / 1e7  # kernel time includes the idle time

    @classmethod
    def run(cls, cmd, cwd, env, out):
        """Runs cmd to completion in its own job. Returns (exit code, cpu seconds, peak MB, others' busy cores)."""
        k32, ntdll = cls._apis()
        job = k32.CreateJobObjectW(None, None)
        if not job:
            raise ctypes.WinError(ctypes.get_last_error())
        try:
            busy0 = cls.system_busy()
            start = time.perf_counter()
            process = subprocess.Popen(cmd, cwd=cwd, env=env, stdout=out, stderr=subprocess.STDOUT,
                                       stdin=subprocess.DEVNULL,
                                       creationflags=cls.CREATE_SUSPENDED | cls.CREATE_NO_WINDOW)
            if not k32.AssignProcessToJobObject(job, int(process._handle)):
                error = ctypes.get_last_error()
                process.kill()
                raise ctypes.WinError(error)
            ntdll.NtResumeProcess(int(process._handle))
            rc = process.wait()
            wall = time.perf_counter() - start
            busy1 = cls.system_busy()
            accounting = cls.BASIC_ACCOUNTING()
            k32.QueryInformationJobObject(job, 1, ctypes.byref(accounting), ctypes.sizeof(accounting), None)
            limits = cls.EXTENDED_LIMIT()
            k32.QueryInformationJobObject(job, 9, ctypes.byref(limits), ctypes.sizeof(limits), None)
        finally:
            k32.CloseHandle(job)
        cpu = (accounting.TotalUserTime + accounting.TotalKernelTime) / 1e7
        others = max(0.0, (busy1 - busy0 - cpu) / wall) if wall > 0 else 0.0
        return rc, wall, cpu, limits.PeakProcessMemoryUsed / 2**20, limits.PeakJobMemoryUsed / 2**20, others


def sample(lang, tier, scenario, cmd, cwd, run, env=None, before=None, keep_output=False, **extra):
    """Runs cmd once and appends a row. `before` runs first, untimed (a clean, an edit)."""
    if before is not None:
        before()
    memory = {}
    with tempfile.TemporaryFile() as out:
        if WINDOWS:
            returncode, wall, cpu, peak, peak_job, load = winproc.run(cmd, cwd, env or ENV, out)
            memory = {"peak_commit_mb": round(peak, 1), "peak_job_commit_mb": round(peak_job, 1)}
            load = round(load, 2)
        else:
            load = load1()
            start = time.perf_counter()
            process = subprocess.Popen(cmd, cwd=cwd, env=env or ENV, stdout=out, stderr=subprocess.STDOUT)
            _, status, usage = os.wait4(process.pid, 0)
            wall = time.perf_counter() - start
            returncode = os.waitstatus_to_exitcode(status)
            cpu = usage.ru_utime + usage.ru_stime
            memory = {"maxrss_mb": round(usage.ru_maxrss / 1024, 1)}
        out.seek(0)
        text = out.read().decode("utf-8", "replace")
    row = {
        "label": LABEL, "lang": lang, "tier": tier, "scenario": scenario, "run": run,
        "wall_s": round(wall, 4), "cpu_s": round(cpu, 4), **memory, "load1": load, "rc": returncode,
        "cmd": " ".join(cmd),
    }
    row.update(extra)
    if returncode != 0 or keep_output:
        row["output"] = text[-2000:]
    RESULTS.write(json.dumps(row) + "\n")
    RESULTS.flush()
    status_text = "ok" if returncode == 0 else f"rc={returncode}"
    print(f"{LABEL:>10} {lang:>8} {tier:>14} {scenario:>12} #{run}: {wall:8.3f} s wall {row['cpu_s']:8.3f} s cpu  "
          f"load {load:5.1f} {status_text}", flush=True)
    if returncode != 0:
        print(text[-1500:], flush=True)
    return row, text


def _writable_and_retry(function, path, _):
    os.chmod(path, 0o700)  # Windows refuses to delete read-only files (Go's module cache, git objects)
    function(path)


def rm(path):
    if os.path.isdir(path):
        shutil.rmtree(path, onerror=_writable_and_retry)
    elif os.path.exists(path):
        os.remove(path)


class Toggle:
    """A one-line change to one file: the leaf of module 1, whose `7 + 1)` becomes `7 + 2)`, then `7 + 3)`, and so on,
    so every build sees a real change of code (a different constant), not a touched timestamp, and never a text it
    has seen before. A two-state edit (1, 2, 1, 2…) would let a content-addressed cache answer every other build:
    frog's native cache (keyed by a hash of the whole program) and Go's build cache both do. reset() writes 1 back."""

    def __init__(self, path):
        self.path = path
        self.state = 1

    def _replace(self, old, new):
        with open(self.path, encoding="utf-8", newline="") as f:
            text = f.read()
        old_text, new_text = f"7 + {old})", f"7 + {new})"
        assert old_text in text, f"{self.path}: '{old_text}' not found"
        with open(self.path, "w", encoding="utf-8", newline="") as f:
            f.write(text.replace(old_text, new_text, 1))

    def __call__(self):
        self._replace(self.state, self.state + 1)
        self.state += 1

    def reset(self):
        if self.state != 1:
            self._replace(self.state, 1)
            self.state = 1


# ───────────────────────────── Froglet ─────────────────────────────

# Compilations per in-process run; the 100k-line program can do with fewer (COMPILE_TIMES_ITERATIONS=5).
ITERATIONS = int(os.environ.get("COMPILE_TIMES_ITERATIONS", "10"))


def froglet_inprocess(entry, prefix=None, c_out=None, iterations=None):
    """The in-process phases: one fresh process per run, `iterations` compilations in each (iteration 0 cold)."""
    cwd = os.path.dirname(entry)
    iterations = iterations or ITERATIONS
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
    native = run_tiers
    for run in range(RUNS):
        sample("froglet", "vm", "cold", [FROG, "check", entry], cwd, run)
    if run_tiers:
        entry_args = ["--entry", entry_function] if entry_function else []
        for tier in ("vm", "il"):
            for run in range(RUNS):
                sample("froglet", f"run --{tier}", "cold", [FROG, "run", entry, f"--{tier}", *entry_args], cwd, run,
                       keep_output=run == 0)
        native = True
        for run in range(RUNS):
            row, _ = sample("froglet", "run --native", "cold", [FROG, "run", entry, "--native", *entry_args], cwd,
                            run, before=lambda: rm(native_cache), keep_output=run == 0)
            if row["rc"] != 0:
                # The C backend refuses some programs (FLETC codes): the refusal is in the row's output; no figure.
                print(f"{LABEL}: the native tier refuses this program, skipped", flush=True)
                native = False
                break
        for run in range(RUNS if native else 0):
            sample("froglet", "run --native", "cached", [FROG, "run", entry, "--native", *entry_args], cwd, run)
    if toggle is not None:
        for run in range(RUNS):
            sample("froglet", "vm", "incremental", [FROG, "check", entry], cwd, run, before=toggle)
        if run_tiers and native:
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
        subprocess.run([CARGO, "build", "-q", *flags], cwd=root, env=env, check=True, **HIDDEN)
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
    subprocess.run(warm, cwd=root, env=ENV, check=True, stdout=subprocess.DEVNULL, **HIDDEN)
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
            f.write("module hello\n\ngo 1.26\n")
        with open(os.path.join(hello, "main.go"), "w") as f:
            f.write('package main\n\nimport "fmt"\n\nfunc main() { fmt.Println(1) }\n')
        subprocess.run([GO, "build", "-o", os.devnull, "."], cwd=hello, env=dict(ENV, GOCACHE=seed), check=True,
                       **HIDDEN)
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
        make = [MAKE, "-s", f"-j{jobs}", f"CC={CC}", f"OPT={opt}"]

        def clean():
            # The Makefile's own clean uses rm, which MinGW's make lacks without a POSIX shell.
            for name in os.listdir(root):
                if name.endswith(".o") or name in ("gen", "gen.exe"):
                    os.remove(os.path.join(root, name))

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
    if not args.no_inprocess:
        froglet_inprocess(entry, prefix=args.prefix, c_out=c_out)
        if os.path.exists(os.path.join(c_out, "program.c")):
            cc_emitted(c_out)
    if not args.no_process:
        froglet_process(entry, run_tiers=not args.no_run, entry_function=args.entry_function)


def command_emitted(args):
    """gcc/clang on C the backend already emitted (program.c with a main, froglet-rt.c), at -O0 and -O2."""
    cc_emitted(os.path.abspath(args.dir))


def command_variants(args):
    """Several builds of frog on the same inputs, interleaved: each round runs every build once on each input, so a
    load that comes and goes falls on all of them alike. Rows: tier "check <name>", scenario = the input's name."""
    # name=path, or name=path|VAR=value;VAR=value for the same frog under other runtime settings (DOTNET_gcServer…).
    builds = []
    for item in args.frog:
        name, rest = item.split("=", 1)
        path, _, settings = rest.partition("|")
        env = dict(ENV, **dict(kv.split("=", 1) for kv in settings.split(";") if kv))
        builds.append((name, path, env))
    empty = os.path.join(BUILD, "empty")
    os.makedirs(empty, exist_ok=True)
    open(os.path.join(empty, "empty.flet"), "w").close()
    entries = [("empty file", os.path.join(empty, "empty.flet"))]
    for entry in args.entries:
        name, _, path = entry.rpartition("=")
        entries.append((name or os.path.basename(path), os.path.abspath(path)))
    for run in range(RUNS):
        for scenario, entry in entries:
            for name, frog, env in builds:
                sample("froglet", f"check {name}", scenario, [frog, "check", entry], os.path.dirname(entry), run,
                       env=env)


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
    for name, frog in (("frog", FROG), ("frog-r2r", os.path.join(BUILD, "frog-r2r", "frog" + EXE))):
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
    # Compiler messages carry arrows and dashes; a Windows console's code page cannot print them.
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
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
    p.add_argument("--no-inprocess", action="store_true",
                   help="whole frog processes only (to compare two frog builds, e.g. FROG=a ReadyToRun one)")
    p.add_argument("--entry-function", default="main")
    p = sub.add_parser("emitted")
    p.add_argument("dir", help="a folder holding program.c, froglet-rt.c and froglet-rt.h (compile-times --c-out)")
    p.add_argument("--label", required=True)
    p = sub.add_parser("variants")
    p.add_argument("entries", nargs="*", help="name=path.flet (the empty file is always first)")
    p.add_argument("--label", default="frog-variants")
    p.add_argument("--frog", action="append", required=True, help="name=path of a frog build; give several")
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
    with open(args.results, "a", encoding="utf-8") as RESULTS:
        globals()["RESULTS"] = RESULTS
        {"gen": command_gen, "froglet": command_froglet, "emitted": command_emitted, "variants": command_variants, "rustc": command_rustc, "cc": command_cc,
         "go": command_go, "startup": command_startup}[args.command](args)


if __name__ == "__main__":
    sys.exit(main())
