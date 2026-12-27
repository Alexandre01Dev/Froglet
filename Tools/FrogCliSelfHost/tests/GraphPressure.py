"""Re-enter a generated C library while the previous call is unwinding."""
import os
from pathlib import Path
import subprocess
import sys
import tempfile

from GraphProbe import ROOT
from GraphLibProbe import LibraryProbe, PRESSURE


SOURCE = """\
export fun visit(xs: List<Int>): Int { return xs.length; }
export fun answer(): Int { return 73; }
export fun notify(ask: fun(Int): Int): Int {
    List<Int> numbers = [];
    numbers.resize(1024, 7);
    return ask(numbers[1]);
}
"""

HOST = r'''#include "nest.h"
#include <pthread.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#define CHECK(c) do { if (!(c)) { fprintf(stderr, "line %d: %s\n", __LINE__, #c); exit(2); } } while (0)
enum action { END, RESTART, CALLBACK, SHARE };
static enum action action;
static nest_runtime *rt, *next;
static int notified, released, asked;
static pthread_t caller;

static void check_answer(nest_runtime *view) {
    int64_t answer = 0;
    CHECK(nest_answer(view, &answer) == NEST_OK && answer == 73);
}
static void close_view(void) {
    int64_t answer = -1;
    check_answer(rt);
    nest_runtime_destroy(rt);
    CHECK(nest_answer(rt, &answer) == NEST_MISUSE);
    if (action == RESTART)
        CHECK(nest_runtime_create(&next) == NEST_OK);
    if (action == SHARE)
        CHECK(nest_runtime_shared(&next) == NEST_OK);
    if (next)
        check_answer(next);
}
static void pressure(void *context, uint64_t bytes, uint64_t quota) {
    CHECK(pthread_equal(caller, pthread_self()));
    CHECK(++notified == 1 && (action == END || action == RESTART));
    CHECK(context == &notified && bytes <= quota && quota == 65536);
    close_view();
}
static int32_t ask(void *context, const char *args, size_t length, nest_string *out) {
    CHECK(pthread_equal(caller, pthread_self()));
    CHECK(context == &asked && ++asked == 1 && !notified && length == sizeof(int64_t));
    int64_t n;
    memcpy(&n, args, length);
    CHECK(n == 7);
    close_view();
    return nest_string_set(out, (const char *)&n, sizeof n);
}
static void release(void *context) {
    CHECK(context == &asked && asked == 1 && ++released == 1);
}
static void scenario(enum action how) {
    action = how;
    notified = released = asked = 0;
    next = NULL;
    CHECK(nest_runtime_create(&rt) == NEST_OK);
    FrogletWorldConfig cfg = {.size = sizeof cfg, .quota_bytes = 65536, .pressure_percent = 10};
    CHECK(nest_memory_configure(rt, &cfg) == NEST_OK);
    CHECK(nest_memory_on_pressure(rt, pressure, &notified) == NEST_OK);
    int64_t answer = -1;
    if (how == END || how == RESTART) {
        int64_t wire[1001] = {1000};
        CHECK(nest_visit_p(rt, (const char *)wire, sizeof wire, &answer) == NEST_OK);
        CHECK(answer == 1000 && notified == 1 && !asked && !released);
    } else {
        nest_function fn = {ask, &asked, release};
        CHECK(nest_notify(rt, &fn, &answer) == NEST_OK);
        CHECK(answer == 7 && !notified && asked == 1 && released == 1);
    }
    CHECK(nest_answer(rt, &answer) == NEST_MISUSE);
    if (!next)
        CHECK(nest_runtime_create(&next) == NEST_OK);
    check_answer(next);
    nest_runtime_destroy(next);
}
static void shared_pressure(void *context, uint64_t bytes, uint64_t quota) {
    CHECK(context == &notified && ++notified == 1 && bytes <= quota && quota == 65536);
    check_answer(next);
}
static void shared_views(void) {
    CHECK(nest_runtime_create(&rt) == NEST_OK);
    CHECK(nest_runtime_shared(&next) == NEST_OK);
    FrogletWorldConfig cfg = {.size = sizeof cfg, .quota_bytes = 65536, .pressure_percent = 10};
    CHECK(nest_memory_configure(rt, &cfg) == NEST_OK);
    CHECK(nest_memory_on_pressure(rt, shared_pressure, &notified) == NEST_OK);
    nest_runtime_destroy(rt);
    int64_t wire[1001] = {1000}, answer = -1;
    for (int i = 0; i < 2; ++i) {
        CHECK(nest_visit_p(next, (const char *)wire, sizeof wire, &answer) == NEST_OK);
        CHECK(answer == 1000 && notified == 1);
        CHECK(nest_memory_on_pressure(next, NULL, NULL) == NEST_OK);
        nest_memory_trim(next, 0);
    }
    FrogletMemoryStats stats = {.size = sizeof stats};
    CHECK(nest_memory_stats(next, &stats) == NEST_OK && stats.pressure_events == 2);
    nest_runtime_destroy(next);
}
int main(int argc, char **argv) {
    caller = pthread_self();
    if (argc > 1) {
        shared_views();
        return 0;
    }
    for (int i = 0; i < 4; i++) {
        scenario(END);
        scenario(RESTART);
        scenario(CALLBACK);
    }
    /* A shared domain lives for the rest of the process. */
    scenario(SHARE);
    return 0;
}
'''


def test(frog, folder):
    env = {k: v for k, v in os.environ.items() if not k.startswith(("FROG", "GRAPH_"))}
    env.update(HOME=str(folder), USERPROFILE=str(folder), FROG_REPO_ROOT=str(ROOT), NO_COLOR="1")

    def run(*cmd, timeout=180, **opts):
        p = subprocess.run(cmd, cwd=folder, env=dict(env, **opts), capture_output=True, timeout=timeout)
        if p.returncode:
            raise AssertionError((cmd, opts, p.returncode, p.stdout[-500:], p.stderr[-1500:]))
        return p

    lib = folder / "lib"
    host = folder / "host"
    (folder / "host.c").write_text(HOST)
    for workers in (False, True):
        extra = "export fun threads(): Int { return cpuCount(); }\n" if workers else ""
        (folder / "nest.flet").write_text(SOURCE + PRESSURE + extra)
        run(frog, "build", "--lib", "--name", "nest", "nest.flet", "-o", lib)
        assert ("std.cpuCount" in (lib / "src/nest.ll").read_text()) == workers
        LibraryProbe(lib, workers=workers).domain("nest", env)
        for suffix in ("a", "dylib" if sys.platform == "darwin" else "so"):
            run(env.get("CLANG", "clang"), "-std=c11", "-O2", "-I", lib, "host.c",
                lib / ("libnest." + suffix), "-lm", "-lpthread", "-ldl", "-Wl,-rpath," + str(lib), "-o", host)
            for threshold in ("1", "4096"):
                for args in ([], ["shared"]):
                    p = run(host, *args, timeout=20, FROGLET_GC_THRESHOLD=threshold)
                    assert not p.stdout and not p.stderr, p
            print(f"ok   .{suffix}, workers={workers}: pressure, destruction, restart and shared reentry")
        page = folder / ("page-workers" if workers else "page")
        (folder / "screen.flet").write_text("include std.dom;\n"
            "export fun title(): String { return document.title; }\n" + PRESSURE + extra)
        run(frog, "build", "--lib", "--name", "screen", "screen.flet", "-o", page)
        assert "screen_dom_attach(" in (page / "screen.h").read_text()
        LibraryProbe(page, workers=workers, page=True).domain("screen", env)


if __name__ == "__main__":
    if os.name == "nt":
        print("skip pressure host: needs a Unix linker")
    else:
        with tempfile.TemporaryDirectory(dir=sys.argv[2], prefix="graph-pressure.") as name:
            test(Path(sys.argv[1]).resolve(), Path(name).resolve())
