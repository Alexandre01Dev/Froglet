"""Re-link a real C callback with a first-collection trap, including shutdown.

Only the library's home thread runs Froglet, even in the workers profile.
The host runs one lifetime per process. Keep the candidate and empty-call
counts separate from the number of completed batches and actual walks.
"""
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile

from GraphLibProbe import LibraryProbe, PRESSURE
from GraphProbe import ROOT


HEADER = """\
void remember(int (*read)(int n, void *user), void *user);
int apply(int n);
"""

FOREIGN = """\
#include "receiver.h"
static int (*saved)(int, void *);
static void *context;
void remember(int (*read)(int, void *), void *user) { saved = read; context = user; }
int apply(int n) { return saved(n, context); }
"""

SOURCE = """\
using interop.c;
include std.memory as memory;
import receiver.{remember, apply}
export fun keep(n: Int): Int {
    var x = n;
    const read = fun(): Int => x;
    remember(fun(k: Int): Int { x += k; return x; });
    return apply(2) + read();
}
export fun touch(n: Int): Int { return apply(n); }
export fun ask(timed: Bool): Int {
    return if (timed) memory.collectFor(10) else memory.collect();
}
export fun recursive(n: Int): Int {
    var f: Any = n;
    f = fun(k: Int): Int { if (k <= 0) { return n; }; return f(k - 1) as Int; };
    return f(4) as Int;
}
export fun named(n: Int): Int {
    fun inner(k: Int): Int { if (k <= 0) { return n; }; return inner(k - 1); }
    return inner(4);
}
export fun twice(n: Int): Int {
    var f: Any = n;
    var h: Any = n;
    f = fun(k: Int): Int {
        if (k <= 0) { return n; };
        return (if (k % 2 == 0) f(k - 1) else h(k - 1)) as Int;
    };
    h = f;
    return f(5) as Int;
}
export fun mutual(n: Int): Int {
    var f: Any = n;
    var g: Any = n;
    f = fun(k: Int): Int { if (k <= 0) { return n; }; return g(k - 1) as Int; };
    g = fun(k: Int): Int { if (k <= 0) { return n + 1; }; return f(k - 1) as Int; };
    return f(5) as Int;
}
"""

HOST = r"""
#include "captures.h"
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#ifdef DELIVERED
static void graph_phase(const char *point, int requested) { (void)point; (void)requested; }
#else
void graph_phase(const char *, int);
#endif
#define CHECK(c) do { if (!(c)) { fprintf(stderr, "%d: %s\n", __LINE__, #c); _Exit(1); } } while (0)
int main(int argc, char **argv) {
    CHECK(argc == 2);
    int action = atoi(argv[1]);
    captures_runtime *rt = NULL;
    FrogletWorldConfig c = {.size = sizeof c, .gc_idle_only = action > 0, .trim_threshold_bytes = UINT64_MAX};
    CHECK(!captures_runtime_create_with(&rt, &c));
    int64_t n = -1;
    if (action < 0) {
        if (action == -1) {
            graph_phase("mutual", 0);
            CHECK(!captures_mutual(rt, 21, &n) && n == 22);
        } else if (action == -2) {
            graph_phase("recursive", 0);
            CHECK(!captures_recursive(rt, 21, &n) && n == 21);
        } else if (action == -3) {
            graph_phase("named", 0);
            CHECK(!captures_named(rt, 21, &n) && n == 21);
        } else {
            graph_phase("twice", 0);
            CHECK(!captures_twice(rt, 21, &n) && n == 21);
        }
#ifdef DELIVERED
        FrogletMemoryStats stats = {.size = sizeof stats};
        CHECK(!captures_memory_stats(rt, &stats));
        CHECK(stats.cycle_cells_freed && !stats.candidates_dropped);
        CHECK((stats.collections != 0) == (DELIVERED != 1 || action == -1));
#endif
        graph_phase("closing", 0);
        captures_runtime_destroy(rt);
        return 0;
    }
    if (action == 7 || action == 8) {
        graph_phase("refused", 0);
        if (action == 7) c.fail_at = 1;
        else c.quota_bytes = 1;
        CHECK(!captures_memory_configure(rt, &c));
        CHECK(captures_keep(rt, 19, &n) == CAPTURES_FAILED);
        CHECK(!strcmp(captures_error_code(rt), "FLET9030"));
        c.fail_at = UINT64_MAX;
        c.quota_bytes = 1 << 20;
        c.gc_idle_only = UINT64_MAX;
        CHECK(!captures_memory_configure(rt, &c));
    }
    graph_phase("keep", 0);
    CHECK(!captures_keep(rt, 19, &n) && n == 42);
    graph_phase("touch", 0);
    for (int i = 1; i <= 63; ++i)
        CHECK(!captures_touch(rt, 1, &n) && n == 21 + i);
    if (action == 6 || action == 9) {
        /* More than one slice. The registration API cannot signal that
         * C has stopped using earlier numbers, so all are still valid. */
        graph_phase("budget", 0);
        int count = action == 6 ? 180 : 1500;
        for (int i = 0; i < count; ++i)
            CHECK(!captures_keep(rt, i, &n) && n == 2 * (i + 2));
        if (action == 9) graph_phase("slice", 0);
        c.gc_idle_only = UINT64_MAX;
        c.gc_budget_ns = 1;
        CHECK(!captures_memory_configure(rt, &c));
        CHECK(!captures_touch(rt, 1, &n) && n == count + 2);
    }
    if (action >= 1 && action <= 4) {
        graph_phase("requested", 1);
        if (action <= 2)
            CHECK(!captures_memory_collect(rt, action == 2 ? 1 : 0));
        else
            CHECK(!captures_ask(rt, action == 4, &n) && !n);
        graph_phase("resumed", 0);
        CHECK(!captures_touch(rt, 1, &n) && n == 85);
    }
#ifdef DELIVERED
    FrogletMemoryStats stats = {.size = sizeof stats};
    CHECK(!captures_memory_stats(rt, &stats));
    CHECK(!stats.candidates_dropped && !stats.cycle_cells_freed);
    if (DELIVERED == 1) CHECK(stats.collections == (uint64_t)(action >= 1 && action <= 4));
    else CHECK(stats.collections > 0);
#endif
    graph_phase("closing", 0);
    captures_runtime_destroy(rt);
    return 0;
}
"""


def groups(folder, env):
    """Compare every slice with the unmodified collector in the same private unit."""
    expected = {}
    source = Path(__file__).with_name("GraphCaptureGroups.c").resolve()
    for mode in ("reference", "captures"):
        exe = folder / ("groups-" + mode)
        flags = [] if mode == "reference" else ["-DFLETLLVM_CAPTURES=1"]
        subprocess.run([env.get("CLANG", "clang"), "-std=c11", "-O2", "-D_GNU_SOURCE",
                        "-DFROGLET_STANDALONE=1", *flags, "-I", ROOT / "Tools/FletLlvm/runtime",
                        "-I", ROOT / "Froglet/Native", source, "-lm", "-ldl", "-lpthread", "-o", exe],
                       cwd=folder, env=env, check=True, timeout=180)
        for pool in ("0", "256"):
            p = subprocess.run([exe], cwd=folder, capture_output=True, timeout=30,
                               env=dict(env, FROGLET_POOL_CAPACITY=pool, FROGLET_LEAK_REPORT="1"))
            assert not p.returncode and not p.stderr and len(p.stdout.splitlines()) >= 1800, p
            assert expected.setdefault(pool, p.stdout) == p.stdout, (mode, pool, "different owners after a slice")
    print(f"ok   {sum(len(s.splitlines()) for s in expected.values())} slice states: shared cells, owners, "
          "refused reservations and retained cycles", flush=True)


def test(frog, folder):
    env = {k: v for k, v in os.environ.items() if not k.startswith(("FROG", "GRAPH_"))}
    env.update(HOME=str(folder), USERPROFILE=str(folder), FROG_REPO_ROOT=str(ROOT), NO_COLOR="1")
    groups(folder, env)
    (folder / "receiver.h").write_text(HEADER)
    (folder / "receiver.c").write_text(FOREIGN)
    for workers in (False, True):
        (folder / "main.flet").write_text(SOURCE + PRESSURE + (
            "export fun cores(): Int { return cpuCount(); }\n" if workers else ""))
        for turn, mode in enumerate(("auto", "reference", "auto")):
            lib = folder / f"{workers}-{turn}"
            cmd = [frog, "build", "--lib", "--gc", mode, "--name", "captures", "main.flet", "-o", lib]
            p = subprocess.run(cmd, cwd=folder, env=env, capture_output=True, timeout=180)
            assert not p.returncode, (cmd, p.stdout[-500:], p.stderr[-1500:])
            marked = (lib / "src/fletllvm-lib.c").read_text().startswith("#define FLETLLVM_CAPTURES 1\n")
            assert marked == (mode == "auto"), (workers, mode, marked)
            host = folder / "host.c"
            host.write_text(HOST)
            for ext in (".a", ".dylib" if sys.platform == "darwin" else ".so"):
                exe = folder / "host"
                subprocess.run([env.get("CLANG", "clang"), "-std=c11", "-O2", "-I", lib,
                                "-DDELIVERED=" + ("1" if marked else "2"), host, lib / ("libcaptures" + ext),
                                "-Wl,-rpath," + str(lib), "-lm", "-ldl", "-lpthread", "-o", exe],
                               cwd=folder, env=env, check=True, timeout=120)
                for action in (range(-4, 10) if marked else range(-4, 1)):
                    p = subprocess.run([exe, str(action)], cwd=folder,
                                       env=dict(env, FROGLET_POOL_CAPACITY="0", FROGLET_LEAK_REPORT="1"),
                                       capture_output=True, timeout=20)
                    assert not (p.returncode or p.stdout or p.stderr), (mode, workers, ext, action, p)
            if turn == 0:
                continue
            probe = LibraryProbe(lib, workers=workers)
            extra = sorted(obj for obj in probe.work.rglob("*.o")
                           if obj.name not in ("captures.o", "captures_lib.o", "captures_all.o", probe.obj.name))
            if marked:
                probe.domain("captures", env, extra=extra)
            exe = probe.link("captures", HOST, extra=extra)

            def invoke(action, threshold, pool, **options):
                settings = dict(env, FROGLET_GC_THRESHOLD=str(threshold), FROGLET_POOL_CAPACITY=str(pool),
                                GRAPH_TRAP_EMPTY="1", **options)
                return subprocess.run([exe, str(action)], cwd=folder, env=settings, capture_output=True, timeout=20)

            for threshold in (1, 2, 4096):
                for pool in (0, 256):
                    p = invoke(0, threshold, pool)
                    if not marked:
                        assert p.returncode == 83 and b"legacy collection during keep:" in p.stderr, p
                    else:
                        check(p, False)
                    for action in (-4, -3, -2):
                        p = invoke(action, threshold, pool)
                        if marked:
                            check(p, False)
                        else:
                            assert p.returncode == 83 and b"legacy collection during " in p.stderr, p
            if marked:
                # Both explicit interfaces, with and without a budget, and
                # a final lifetime leaving its first pending batch to destroy.
                for action in range(1, 9):
                    check(invoke(action, 4096, 0), action <= 4, minimum=2 if action == 6 else 1)
                for pool in (0, 256):
                    for denied in (False, True):
                        options = {"GRAPH_DENY_SLICE": "1"} if denied else {}
                        p = invoke(9, 65536, pool, **options)
                        check(p, False, minimum=1 if denied else 2, reserve=True)
                p = invoke(-1, 4096, 0)
                assert p.returncode == 83 and b"legacy collection during mutual:" in p.stderr, p
            print(f"ok   {mode}, workers={workers}: shared mutable capture, thresholds, pool and collection trap", flush=True)


def check(p, explicit, minimum=1, reserve=False):
    prefix = rb"reserves 1\n" if reserve else b""
    match = re.fullmatch(prefix + rb"batches (\d+)\nclosed((?: \d+){10})\n", p.stderr)
    assert not p.returncode and not p.stdout and match, p
    batches = int(match[1])
    offers, candidates, attempts, empty, requested, collections, lost, pending, blocks, size = map(int, match[2].split())
    assert offers >= candidates > 0 and batches >= minimum, p
    if reserve:
        assert candidates > 1024 + 256, p
    assert requested == collections == int(explicit) and attempts == requested and not empty, p
    assert not (lost or pending or blocks or size), p


if __name__ == "__main__":
    if sys.platform not in ("darwin", "linux"):
        print("skip capture checks: needs a Unix linker")
    else:
        with tempfile.TemporaryDirectory(dir=sys.argv[2], prefix="graph-captures.") as work:
            test(Path(sys.argv[1]).resolve(), Path(work).resolve())
