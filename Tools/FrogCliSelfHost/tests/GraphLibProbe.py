"""Re-link the real library bridge and module with counters in a scratch copy.

Single-threaded library fixtures only. Count calls before the early returns
separately from collections. The first legacy intervention stops the process,
including during destruction, unless the host explicitly asks for a walk.
"""
import os
from pathlib import Path
import re
import subprocess


TRACE = r"""
#include <stdio.h>
#include <stdlib.h>
static const char *phase = "opening";
static unsigned offers, candidates, attempts, empty, explicit_walks;
static unsigned long long recorded, inspected, returned;
static int requested;
void graph_phase(const char *point, int explicit_call) {
    phase = point;
    requested = explicit_call;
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
    def __init__(self, library):
        self.src = library / "src"
        self.work = library / ".work"
        self.clang = os.environ.get("CLANG", "clang")
        self.obj = self.work / "instrumented.o"
        runtime = (self.src / "froglet-rt.c").read_text()
        runtime = insert(runtime, 'FROGLET_RT_API void froglet_cycle_candidate(void *cell, uint8_t type) {',
                         "\n    ++offers;")
        runtime = insert(runtime, "    FROGLET_ON_CANDIDATE();", "\n    ++candidates;")
        runtime = insert(runtime, "static uint64_t froglet_collect_some(FrogletWorld *world, size_t limit) {",
                         "\n    ++attempts;\n    if (world && !world->roots.count) ++empty;")
        runtime = insert(runtime, "    uint64_t alive = world->live_blocks;", REPORT)
        adapter = (self.src / "fletllvm-lib.c").read_text()
        if adapter.startswith("#define FLETLLVM_FLAT_LISTS 1\n"):
            storage = (self.src / "fletllvm-list-storage.h").read_text()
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
        path = self.work / "instrumented.c"
        path.write_text(adapter.replace(include, TRACE + runtime))
        subprocess.run([self.clang, "-std=c11", "-O2", "-D_GNU_SOURCE", "-DFROGLET_STANDALONE=1",
                        "-I", self.src, "-c", path, "-o", self.obj], check=True, timeout=180)

    def link(self, name, host):
        path = self.work / "measure.c"
        path.write_text(host)
        exe = self.work / "measure"
        subprocess.run([self.clang, "-std=c11", "-O2", "-I", self.src, path,
                        self.work / (name + ".o"), self.work / (name + "_lib.o"), self.obj,
                        "-lm", "-lpthread", "-ldl", "-o", exe], check=True, timeout=120)
        return exe


def closed(run, explicit=False, storage=False):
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
    if (offers < candidates or attempts != empty + asked or asked != collections or
            bool(asked) != explicit or bool(candidates) != explicit or lost or pending or blocks or size):
        raise AssertionError(("inconsistent library report", run.stderr))
    return offers, candidates, attempts, empty, asked


def check_reports():
    def report(line):
        return subprocess.CompletedProcess([], 0, stdout=b"", stderr=line)

    ordinary = b"closed 0 0 1 1 0 0 0 0 0 0\n"
    queue = b"storage 8 8 3\n"
    assert closed(report(queue + ordinary), storage="deferred") == (0, 0, 1, 1, 0)
    faults = [ordinary, queue, queue + queue + ordinary, queue + ordinary * 2, queue + ordinary[:-1]]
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
