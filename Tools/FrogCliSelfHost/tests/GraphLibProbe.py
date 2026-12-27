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


def closed(run, explicit=False):
    if run.returncode or run.stdout or not re.fullmatch(rb"closed(?: \d+){10}\n", run.stderr):
        raise AssertionError(("incomplete library report", run))
    offers, candidates, attempts, empty, asked, collections, lost, pending, blocks, size = map(
        int, run.stderr.split()[1:])
    if (offers < candidates or attempts != empty + asked or asked != collections or
            bool(asked) != explicit or bool(candidates) != explicit or lost or pending or blocks or size):
        raise AssertionError(("inconsistent library report", run.stderr))
    return offers, candidates, attempts, empty, asked
