"""Use real generated C trampolines across private library restarts."""
import os
from pathlib import Path
import subprocess
import sys
import tempfile

from GraphProbe import ROOT


HEADER = """\
typedef struct Event { int code; } Event;
void on_number(int (*read)(int n, void *user), void *user);
void on_simple(int (*read)(int n), int expected);
void on_payload(int (*read)(const char *name, const Event *event, Event other, void *user), void *user);
int ask_payload(int i, int late);
int on_host_thread(void);
int ask_number(int i);
int ask_simple(int i);
"""

FOREIGN = r"""
#include "events.h"
#include <pthread.h>
#include <stdlib.h>
#include <sys/mman.h>
#include <unistd.h>
static pthread_t host;
__attribute__((constructor)) static void started(void) { host = pthread_self(); }
int on_host_thread(void) { return pthread_equal(host, pthread_self()) != 0; }
static int (*numbers[128])(int, void *);
static void *contexts[128];
static int (*simple[64])(int);
static int (*payloads[128])(const char *, const Event *, Event, void *);
static void *owners[128], *guard;
static size_t page;
static int count, slots, registered;
int ask_payload(int i, int late) {
    Event event = { 17 };
    /* A revoked callback cannot even inspect the text length or read
     * a field. Give it a mapped page that is inaccessible to readers. */
    return payloads[i](late ? guard : "ok", late ? guard : &event, (Event){23}, owners[i]);
}
void on_payload(int (*read)(const char *, const Event *, Event, void *), void *user) {
    if (!registered) {
        page = (size_t)sysconf(_SC_PAGESIZE);
        guard = mmap(NULL, page, PROT_NONE, MAP_ANON | MAP_PRIVATE, -1, 0);
        if (guard == MAP_FAILED) _Exit(15);
    }
    if (registered >= 128) _Exit(16);
    payloads[registered] = read;
    owners[registered++] = user;
}
int ask_number(int i) { return numbers[i](2, contexts[i]); }
int ask_simple(int i) { return simple[i](2); }
static void finish(void) {
    if (count != 128 || slots != 64 || registered != 128) _Exit(9);
    for (int i = 0; i < count; ++i) if (ask_number(i)) _Exit(10);
    for (int i = 0; i < slots; ++i) if (ask_simple(i)) _Exit(11);
    for (int i = 0; i < registered; ++i) if (ask_payload(i, 1)) _Exit(17);
    if (munmap(guard, page)) _Exit(18);
}
void on_number(int (*read)(int, void *), void *user) {
    if (count == 0 && atexit(finish)) _Exit(12);
    if (count >= 128) _Exit(13);
    numbers[count] = read;
    contexts[count++] = user;
}
void on_simple(int (*read)(int), int expected) {
    if (slots >= 64 || slots != expected) _Exit(14);
    simple[slots++] = read;
}
"""

SOURCE = """\
using interop.c;
import events.{Event, on_number, on_simple, on_payload, ask_payload, on_host_thread, ask_number, ask_simple}
class Counter { var value = 40; }
const total = Counter();
export fun registerNumber(index: Int): Int {
    on_number(fun(n: Int): Int => total.value + index + n);
    return ask_number(index);
}
export fun registerSimple(index: Int): Int {
    on_simple(fun(n: Int): Int => total.value + index + n, index);
    return ask_simple(index);
}
export fun oldNumber(index: Int): Int { return ask_number(index); }
export fun oldSimple(index: Int): Int { return ask_simple(index); }
export fun hostThread(): Int { return on_host_thread(); }
export fun payload(index: Int): Int {
    on_payload(fun(name: String?, current: Event?, other: Event): Int {
        if (name == null || current == null) { return -1; }
        return index + current.code + other.code + name.length;
    });
    if (index > 0 && ask_payload(index - 1, 1) != 0) { return -2; }
    return ask_payload(index, 0);
}
"""

HOST = r"""
#include "events_test.h"
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#define CHECK(c) do { if (!(c)) { fprintf(stderr, "%d: %s\n", __LINE__, #c); _Exit(1); } } while (0)
int main(void) {
    for (int i = 0; i < 128; ++i) {
        events_test_runtime *rt = NULL;
        int64_t value = -1;
        CHECK(!events_test_runtime_create(&rt));
        CHECK(!events_test_hostThread(rt, &value) && value == !WITH_WORKERS);
        CHECK(!events_test_registerNumber(rt, i, &value) && value == i + 42);
        CHECK(!events_test_payload(rt, i, &value) && value == i + 42);
        /* A later argument is outside C's range. The failed registrations
         * must leave all 64 addresses available and no retained captures. */
        if (i == 0 || i == 64) {
            FrogletMemoryStats before = {.size = sizeof before}, after = {.size = sizeof after};
            for (int j = 0; j < 1025; ++j) {
                CHECK(events_test_registerSimple(rt, i ? i : INT64_MAX, &value) == EVENTS_TEST_FAILED);
                CHECK(!strcmp(events_test_error_code(rt), "FLET2005"));
                CHECK(!events_test_oldNumber(rt, i, &value) && value == i + 42);
                if (!j) CHECK(!events_test_memory_stats(rt, &before));
            }
            CHECK(!events_test_memory_stats(rt, &after));
            CHECK(after.live_blocks - after.pooled_cells == before.live_blocks - before.pooled_cells);
        }
        if (i < 64) {
            CHECK(!events_test_registerSimple(rt, i, &value) && value == i + 42);
        }
        for (int j = 0; j < i; ++j) {
            CHECK(!events_test_oldNumber(rt, j, &value) && !value);
            if (j < 64) CHECK(!events_test_oldSimple(rt, j, &value) && !value);
        }
        CHECK(!events_test_oldNumber(rt, i, &value) && value == i + 42);
        FrogletMemoryStats final = {.size = sizeof final};
        CHECK(!events_test_memory_stats(rt, &final));
        CHECK(!final.collections && !final.candidates_dropped && !final.cycle_cells_freed);
        events_test_runtime_destroy(rt);
    }
    return 0;
}
"""


def test(frog, folder):
    env = {k: v for k, v in os.environ.items() if not k.startswith(("FROG", "GRAPH_"))}
    env.update(HOME=str(folder), USERPROFILE=str(folder), FROG_REPO_ROOT=str(ROOT),
               NO_COLOR="1", FROGLET_LEAK_REPORT="1")

    def run(*cmd, **settings):
        p = subprocess.run(cmd, cwd=folder, capture_output=True, timeout=120, env=dict(env, **settings))
        if p.returncode:
            raise AssertionError((cmd, p.returncode, p.stdout[-500:], p.stderr[-2500:]))
        return p

    (folder / "events.h").write_text(HEADER)
    (folder / "events.c").write_text(FOREIGN)
    (folder / "host.c").write_text(HOST)
    for workers in (False, True):
        (folder / "main.flet").write_text(SOURCE + (
            "export fun cores(): Int { return cpuCount(); }\n" if workers else ""))
        lib = folder / ("threaded" if workers else "plain")
        run(frog, "build", "--lib", "--name", "events_test", "main.flet", "-o", lib)
        for ext in (".a", ".dylib" if sys.platform == "darwin" else ".so"):
            archive = lib / ("libevents_test" + ext)
            host = folder / "host"
            run(env.get("CLANG", "clang"), "-std=c11", "-O2", f"-DWITH_WORKERS={int(workers)}", "-I", lib, "host.c", archive,
                "-lm", "-ldl", "-lpthread", "-Wl,-rpath," + str(lib), "-o", host)
            for threshold in ("1", "2", "4096"):
                p = run(host, FROGLET_GC_THRESHOLD=threshold)
                assert not p.stdout and not p.stderr, (p.stdout[:400], p.stderr[:800])
            print(f"ok   {ext}, workers={workers}: 3 thresholds x 128 lives, 64 permanent slots, late calls and atexit")


if __name__ == "__main__":
    if sys.platform not in ("darwin", "linux"):
        print("skip retained callbacks: needs a Unix linker")
    else:
        with tempfile.TemporaryDirectory(dir=sys.argv[2], prefix="graph-retained.") as work:
            test(Path(sys.argv[1]).resolve(), Path(work).resolve())
