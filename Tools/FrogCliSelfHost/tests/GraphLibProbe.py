"""Re-link the real library bridge and module with counters in a scratch copy.

Serialized fixtures only (no concurrent children). Count calls before the early returns
separately from collections. Automatic walks stop the process, including
during destruction. For auto builds, trap empty entries separately as well.
"""
import os
from pathlib import Path
import re
import subprocess
import sys


PRESSURE = """
export fun measuredSize(value: String): Int { return value.length; }
"""

DOMAIN = r"""
#include "LIB.h"
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#ifdef PROBE
void graph_phase(const char *, int);
#else
#define graph_phase(p, req) ((void)0)
#endif
#define CHECK(c) do { if (!(c)) { fprintf(stderr, "%d: %s\n", __LINE__, #c); exit(2); } } while (0)
static int notified;
static void pressure(void *context, uint64_t bytes, uint64_t quota) {
    CHECK(context == &notified && ++notified == 1 && bytes <= quota && quota == 65536);
}
int main(void) {
    LIB_runtime *rt = NULL;
    if (getenv("GRAPH_DENY_OPEN")) {
        graph_phase("denied", 0);
        CHECK(LIB_runtime_create(&rt) == UPPER_FAILED && rt);
        CHECK(!strcmp(LIB_error_code(rt), "FLET9030"));
        LIB_runtime_destroy(rt);
        rt = NULL;
    }
    graph_phase("open", 0);
    CHECK(LIB_runtime_create(&rt) == UPPER_OK && rt);
    FrogletWorldConfig c = {.size = sizeof c, .quota_bytes = 65536, .pressure_percent = 10, .gc_idle_only = 1};
    CHECK(LIB_memory_configure(rt, &c) == UPPER_OK);
    CHECK(LIB_memory_on_pressure(rt, pressure, &notified) == UPPER_OK);
    graph_phase("pressure", 0);
    char text[8192];
    memset(text, 'x', sizeof text);
    int64_t n = -1;
    CHECK(!LIB_measuredSize(rt, text, sizeof text, &n) && n == sizeof text && notified == 1);
    FrogletMemoryStats stats = {.size = sizeof stats};
    CHECK(!LIB_memory_stats(rt, &stats) && stats.pressure_events == 1);
    CHECK(!stats.collections && !stats.candidates_dropped && !stats.cycle_cells_freed);
    graph_phase("trim", 0);
    LIB_memory_trim(rt, 0);
    graph_phase("requested", 1);
    CHECK(!LIB_memory_collect(rt, 0) && !LIB_memory_collect(rt, 1));
    graph_phase("destruction", 0);
    LIB_runtime_destroy(rt);
    return 0;
}
"""


TRACE = r"""
#include <stdio.h>
#include <stdlib.h>
static const char *phase = "opening";
static unsigned offers, candidates, attempts, empty, explicit_walks;
static unsigned long long recorded, inspected, returned;
static unsigned reserve_attempts;
static int requested;
static int graph_deny_open(const char *point) {
    static int refused;
    const char *asked = getenv("GRAPH_DENY_OPEN");
    if (refused || !asked || strcmp(point, asked)) return 0;
    refused = 1;
    fprintf(stderr, "denied %s\n", point);
    return 1;
}
void graph_phase(const char *point, int explicit_call) {
    phase = point;
    requested = explicit_call;
}
static void graph_entry(int has_roots) {
    ++attempts;
    if (!has_roots) {
        ++empty;
        if (getenv("GRAPH_TRAP_EMPTY")) {
            fprintf(stderr, "empty collector entry during %s\n", phase);
            fflush(stderr);
            _Exit(84);
        }
    }
}
static void graph_begin(size_t count) {
    if (requested) {
        ++explicit_walks;
        return;
    }
    fprintf(stderr, "legacy collection during %s: %zu roots\n", phase, count);
    fflush(stderr);
    _Exit(83);
}
#define FROGLET_TRACE_COLLECTION_BEGIN(n) graph_begin(n)
#define FROGLET_TRACE_COLLECTION_END() ((void)0)
"""

REPORT = r"""
#ifdef FLETLLVM_FLAT_LISTS
    fprintf(stderr, "storage %llu %llu %llu\n", recorded, inspected, returned);
#endif
    fprintf(stderr, "closed %u %u %u %u %u %llu %llu %llu %llu %llu\n",
            offers, candidates, attempts, empty, explicit_walks,
            (unsigned long long)world->collections,
            (unsigned long long)world->candidates_dropped,
            (unsigned long long)world->roots.count,
            (unsigned long long)world->live_blocks,
            (unsigned long long)world->bytes);
"""


def insert(source, after, snippet):
    if source.count(after) != 1:
        raise AssertionError(("unrecognized runtime", after))
    return source.replace(after, after + snippet)


class LibraryProbe:
    def __init__(self, library, *, workers=False, page=False, label="instrumented"):
        self.src = library / "src"
        self.work = library / ".work"
        self.clang = os.environ.get("CLANG", "clang")
        self.obj = self.work / (label + ".o")
        runtime = (self.src / "froglet-rt.c").read_text()
        runtime = insert(runtime, 'FROGLET_RT_API void froglet_cycle_candidate(void *cell, uint8_t type) {',
                         "\n    ++offers;")
        runtime = insert(runtime, "    FROGLET_ON_CANDIDATE();", "\n    ++candidates;")
        runtime = insert(runtime, "static uint64_t froglet_collect_some(FrogletWorld *world, size_t limit) {",
                         "\n    graph_entry(world && world->roots.count);")
        runtime = insert(runtime, "    uint64_t alive = world->live_blocks;", REPORT)
        adapter = (self.src / "fletllvm-lib.c").read_text()
        module = "    FletLlvmModule *mod = fletllvm_module_alloc();"
        if adapter.count(module) != 1:
            raise AssertionError("unrecognized module allocation")
        adapter = adapter.replace(module, '    FletLlvmModule *mod = graph_deny_open("module") ? NULL : fletllvm_module_alloc();')
        if adapter.startswith("#define FLETLLVM_CAPTURES 1\n"):
            # A sliced pass first requests room for the unexamined prefix.
            # Deny only that growth, once. The normal queue must still grow
            # while the host registers its callbacks.
            runtime = insert(runtime, "static bool froglet_nodes_reserve(FrogletWorld *world, FrogletNodes *nodes, size_t capacity) {",
                             r"""
    if (capacity > nodes->capacity && phase[0] == 's' && !strcmp(phase, "slice") &&
            (nodes == &world->spare || (nodes == &world->roots && world->collecting))) {
        ++reserve_attempts;
        if (reserve_attempts == 1 && getenv("GRAPH_DENY_SLICE")) return false;
    }
""")
            storage = (self.src / "fletllvm-captures.h").read_text()
            storage = insert(storage, "    ++fletllvm_capture_batches;", "\n    ++recorded;")
            adapter = adapter.replace('#include "fletllvm-captures.h"', storage)
            runtime = insert(runtime, "    uint64_t alive = world->live_blocks;",
                             '\n    if (reserve_attempts) fprintf(stderr, "reserves %u\\n", reserve_attempts);'
                             '\n    fprintf(stderr, "batches %llu\\n", recorded);')
        if adapter.startswith("#define FLETLLVM_FLAT_LISTS 1\n"):
            storage = (self.src / "fletllvm-list-storage.h").read_text()
            storage = insert(storage, "static bool fletllvm_list_open(FrogletWorld *world) {",
                             '\n    if (graph_deny_open("queue")) return false;')
            storage = insert(storage, "    list->collector = FROGLET_BUFFERED | FROGLET_PURPLE;", "\n    ++recorded;")
            storage = insert(storage, "        list->collector = 0;", "\n        ++inspected;")
            storage = insert(storage, "            released++;", "\n            ++returned;")
            adapter = adapter.replace('#include "fletllvm-list-storage.h"', storage)
        wrapper = '#include "fletllvm-allocator.h"'
        if adapter.count(wrapper) != 1:
            raise AssertionError("unrecognized library allocator")
        adapter = adapter.replace(wrapper, (self.src / "fletllvm-allocator.h").read_text())
        include = '#include "froglet-rt.c"'
        if adapter.count(include) != 1:
            raise AssertionError("unrecognized private runtime")
        path = self.obj.with_suffix(".c")
        path.write_text(adapter.replace(include, TRACE + runtime))
        subprocess.run([self.clang, "-std=c11", "-O2", "-D_GNU_SOURCE", "-DFROGLET_STANDALONE=1",
                        *(["-DFROGLET_RT_WORKERS=1"] if workers else []),
                        *(["-DFLETLLVM_PAGE=1"] if page else []),
                        "-I", self.src, "-c", path, "-o", self.obj], check=True, timeout=180)

    def link(self, name, host, *, extra=()):
        path = self.work / "measure.c"
        path.write_text(host)
        exe = self.work / ("measure-" + self.obj.stem)
        subprocess.run([self.clang, "-std=c11", "-O2", "-I", self.src, path,
                        self.work / (name + ".o"), self.work / (name + "_lib.o"), self.obj, *extra,
                        "-lm", "-lpthread", "-ldl", "-o", exe], check=True, timeout=120)
        return exe

    def domain(self, name, env, *, extra=()):
        """One successful lifetime, also after either pre-module failure.

        A text argument crosses the pressure mark without creating any
        graph. Exercise the delivered pair first, then trap empty entries
        in the relink, including during startup failure and shutdown.
        """
        library = self.src.parent
        host = DOMAIN.replace("LIB", name).replace("UPPER", name.upper())
        path = self.work / "domain.c"
        path.write_text(host)
        exe = self.work / "domain"
        options = dict(env, FROGLET_POOL_CAPACITY="0", FROGLET_LEAK_REPORT="1", GRAPH_TRAP_EMPTY="1")
        for suffix in ("a", "dylib" if sys.platform == "darwin" else "so"):
            subprocess.run([self.clang, "-std=c11", "-O2", "-I", library, path, library / f"lib{name}.{suffix}",
                            "-Wl,-rpath," + str(library), "-lm", "-ldl", "-lpthread", "-o", exe],
                           check=True, timeout=120)
            p = subprocess.run([exe], cwd=library, env=options, capture_output=True, timeout=30)
            assert not (p.returncode or p.stdout or p.stderr), (name, suffix, p)
        meter = self.link(name, "#define PROBE 1\n" + host, extra=extra)
        source = (self.src / "fletllvm-lib.c").read_text()
        flat = source.startswith("#define FLETLLVM_FLAT_LISTS 1\n")
        captures = source.startswith("#define FLETLLVM_CAPTURES 1\n")
        assert captures or "#define FLETLLVM_NONEMPTY 1\n" in source
        prefix = b"storage 0 0 0\n" if flat else (b"batches 0\n" if captures else b"")
        report = prefix + b"closed 0 0 0 0 0 0 0 0 0 0\n"
        for fault in (["", "module", "queue"] if flat else ["", "module"]):
            settings = dict(options, GRAPH_DENY_OPEN=fault) if fault else options
            p = subprocess.run([meter], cwd=library, env=settings, capture_output=True, timeout=30)
            want = (f"denied {fault}\n".encode() + report if fault else b"") + report
            assert not p.returncode and not p.stdout and p.stderr == want, (name, fault, p)
        print(f"ok   {name}: pre-module failure, restart, pressure, trim, empty requests and shutdown", flush=True)


def closed(run, explicit=False, storage=False, *, allow_empty=False):
    log = run.stderr
    if storage:
        counts = re.match(rb"storage (\d+) (\d+) (\d+)\n", log)
        if not counts:
            raise AssertionError(("missing storage report", run))
        recorded, inspected, returned = map(int, counts.groups())
        if not recorded or recorded != inspected or returned > inspected or (storage == "deferred" and not returned):
            raise AssertionError(("unbalanced deferred blocks", counts.group()))
        log = log[counts.end():]
    if run.returncode or run.stdout or not re.fullmatch(rb"closed(?: \d+){10}\n", log):
        raise AssertionError(("incomplete library report", run))
    offers, candidates, attempts, empty, asked, collections, lost, pending, blocks, size = map(
        int, log.split()[1:])
    if (offers < candidates or attempts != empty + asked or (empty and not allow_empty) or asked != collections or
            bool(asked) != explicit or bool(candidates) != explicit or lost or pending or blocks or size):
        raise AssertionError(("inconsistent library report", run.stderr))
    return offers, candidates, attempts, empty, asked


def check_reports():
    def report(line):
        return subprocess.CompletedProcess([], 0, stdout=b"", stderr=line)

    ordinary = b"closed 0 0 0 0 0 0 0 0 0 0\n"
    old = b"closed 0 0 1 1 0 0 0 0 0 0\n"
    queue = b"storage 8 8 3\n"
    assert closed(report(queue + ordinary), storage="deferred") == (0, 0, 0, 0, 0)
    assert closed(report(old), allow_empty=True) == (0, 0, 1, 1, 0)
    faults = [ordinary, queue, queue + old, queue + queue + ordinary, queue + ordinary * 2, queue + ordinary[:-1]]
    for counts in (b"0 0 0", b"7 8 3", b"8 9 3", b"8 8 9", b"8 8 0", b"8 8 -1", b"8 8"):
        faults.append(b"storage " + counts + b"\n" + ordinary)
    for index in range(1, 11):
        fields = ordinary.split()
        fields[index] = str(int(fields[index]) + 1).encode()
        faults.append(queue + b" ".join(fields) + b"\n")
    for fault in faults:
        try:
            assert closed(report(fault), storage="deferred")[:2] == (0, 0)
        except AssertionError:
            continue
        raise AssertionError(("undetected library report mutation", fault))
    print(f"ok   {len(faults)} malformed or inconsistent library reports detected")


if __name__ == "__main__":
    check_reports()
