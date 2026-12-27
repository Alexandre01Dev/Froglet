"""Own a foreign callback exactly once, including failed capture allocation."""
import os
from pathlib import Path
import subprocess
import sys
import tempfile

from GraphProbe import ROOT


SOURCE = """\
var first: List<fun(Int): Int> = [];
var second: List<fun(Int): Int> = [];
export fun once(ask: fun(Int): Int): Int { return ask(1); }
export fun capture(ask: fun(Int): Int): Int {
    const inside = fun(value: Int): Int => ask(value) + 1;
    return inside(5);
}
export fun twice(ask: fun(Int): Int): Int {
    first.add(ask);
    second.add(ask);
    first.clear();
    const result = second[0](2);
    second.clear();
    return result;
}
export fun keep(ask: fun(Int): Int) { first.add(ask); }
export fun call(value: Int): Int { return first[0](value); }
export fun forget() { first.clear(); }
class Holder { var links: List<Any> = []; }
export fun erase(given: List<Int>, how: Int): Int {
    const node = Holder();
    Any open = given;
    List<Any> alias = open as List<Any>;
    if (how == 0) { open.add(node); }
    if (how == 1) { alias[2] = node; }
    if (how == 2) { alias.resize(given.length + 3, node); }
    if (how == 3) { alias.add(node); alias.pop(); alias.add(node); }
    node.links = alias;
    return given.length;
}
"""

HOST = r'''#include "cross.h"
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#define CHECK(c) do { if (!(c)) { fprintf(stderr, "line %d, fault %d: %s\n", __LINE__, fault, #c); exit(2); } } while (0)
static int fault, released, calls, active;
static int levels[] = {0, 1, 2, 3, 4, 5, 6, 7};
static cross_runtime *rt;
static FrogletMemoryStats stats(void) {
    FrogletMemoryStats s = {.size = sizeof s};
    CHECK(cross_memory_stats(rt, &s) == CROSS_OK);
    return s;
}
static void release(void *context) {
    CHECK(!active);
    ++released;
    (void)context;
}
static int32_t ask(void *context, const char *args, size_t length, cross_string *result) {
    int64_t value;
    CHECK(length == sizeof value);
    memcpy(&value, args, length);
    ++active;
    ++calls;
    int depth = context ? *(int *)context : 0;
    if (depth < 0) {
        int before = released;
        CHECK(cross_forget(rt) == CROSS_OK);
        CHECK(released == before);
    } else if (depth > 0) {
        cross_function nested = {ask, &levels[depth - 1], release};
        int64_t nested_value;
        CHECK(cross_once(rt, &nested, &nested_value) == CROSS_OK && nested_value == 2);
    }
    --active;
    value *= 2;
    return cross_string_set(result, (const char *)&value, sizeof value);
}
static int32_t fail(void *ctx, const char *args, size_t n, cross_string *out) {
    (void)ctx; (void)args; (void)n; (void)out;
    return 7;
}
static void callbacks(void) {
    cross_function good = {ask, NULL, release}, bad = {fail, NULL, release};
    int64_t got;
    CHECK(cross_twice(rt, &good, &got) == CROSS_OK && got == 4);
    cross_memory_trim(rt, 0);
    FrogletMemoryStats before = stats();
    for (int i = 0; i < 200; ++i) {
        released = calls = 0;
        CHECK(cross_once(rt, &good, &got) == CROSS_OK && got == 2);
        CHECK(cross_once(rt, &bad, &got) == CROSS_FAILED && got == 0);
        CHECK(cross_twice(rt, &good, &got) == CROSS_OK && got == 4);
        CHECK(released == 3 && calls == 2);
    }
    int depth = 7;
    cross_function nested = {ask, &depth, release};
    released = calls = 0;
    CHECK(cross_once(rt, &nested, &got) == CROSS_OK && got == 2);
    CHECK(released == 8 && calls == 8);
    depth = -1;
    CHECK(cross_keep(rt, &nested) == CROSS_OK && released == 8);
    CHECK(cross_call(rt, 31, &got) == CROSS_OK && got == 62 && released == 9);
    cross_memory_collect(rt, 0);
    cross_memory_trim(rt, 0);
    FrogletMemoryStats end = stats();
    CHECK(!before.collections && !end.collections && !end.candidates_dropped);
    CHECK(end.live_blocks == before.live_blocks && end.bytes == before.bytes);
}
static void mutations(void) {
    /* A wire type cannot prove that a later alias will hold only numbers.
       Keep the cycle real: each case must reclaim both the list and holder. */
    int64_t input[18] = {17};
    FrogletMemoryStats before = stats();
    for (int i = 0; i < 100; ++i) {
        int64_t got;
        CHECK(cross_erase_p(rt, (const char *)input, sizeof input, i % 4, &got) == CROSS_OK);
        CHECK(got == (i % 4 == 1 ? 17 : i % 4 == 2 ? 20 : 18));
    }
    cross_memory_collect(rt, 0);
    cross_memory_trim(rt, 0);
    FrogletMemoryStats end = stats();
    CHECK(end.bytes == before.bytes && end.live_blocks == before.live_blocks);
    CHECK(end.cycle_cells_freed - before.cycle_cells_freed >= 200 && !end.candidates_dropped);
}
static void faults(void) {
    int rejected = 0, passed = 0;
    for (fault = 1; fault <= 32; ++fault) {
        FrogletWorldConfig c = {.size = sizeof c, .fail_at = (uint64_t)fault};
        CHECK(cross_runtime_create(&rt) == CROSS_OK);
        CHECK(cross_memory_configure(rt, &c) == CROSS_OK);
        released = calls = 0;
        int64_t got = -1;
        cross_function f = {ask, NULL, release};
        int32_t status = cross_capture(rt, &f, &got);
        if (status == CROSS_OK) {
            CHECK(got == 11 && calls == 1);
            ++passed;
        } else {
            CHECK(status == CROSS_FAILED && got == 0);
            ++rejected;
        }
        cross_runtime_destroy(rt);
        CHECK(released == 1);
    }
    CHECK(rejected >= 5 && passed > 0);
}
int main(void) {
    CHECK(cross_runtime_create(&rt) == CROSS_OK);
    callbacks();
    mutations();
    cross_runtime_destroy(rt);
    faults();
    return 0;
}
'''


def test(frog, folder):
    env = {k: v for k, v in os.environ.items() if not k.startswith("FROG")}
    env.update(HOME=str(folder), USERPROFILE=str(folder), FROG_REPO_ROOT=str(ROOT),
               FROGLET_POOL_CAPACITY="0", NO_COLOR="1")

    def run(*cmd, **settings):
        p = subprocess.run(cmd, env=dict(env, **settings), cwd=folder, capture_output=True, timeout=180)
        if p.returncode:
            raise AssertionError((cmd, settings, p.returncode, p.stdout[-500:], p.stderr[-1300:]))
        return p

    (folder / "cross.flet").write_text(SOURCE)
    (folder / "host.c").write_text(HOST)
    lib = folder / "lib"
    run(frog, "build", "--lib", "--name", "cross", "cross.flet", "-o", lib)
    assert "call ptr @fletllvm_variable_cell(" in (lib / "src/cross.ll").read_text()
    for suffix in ("a", "dylib" if sys.platform == "darwin" else "so"):
        host = folder / "host"
        run(env.get("CLANG", "clang"), "-std=c11", "-O2", "-I", lib, "host.c",
            lib / ("libcross." + suffix), "-lm", "-lpthread", "-ldl", "-Wl,-rpath," + str(lib), "-o", host)
        for threshold in ("1", "4096"):
            p = run(host, FROGLET_GC_THRESHOLD=threshold)
            assert not p.stdout and not p.stderr, p
        print(f"ok   .{suffix}: callbacks, reentry, wire-list cycles and 32 capture fault positions")


if __name__ == "__main__":
    if os.name == "nt":
        print("skip callback host: needs a Unix linker")
    else:
        with tempfile.TemporaryDirectory(dir=sys.argv[2], prefix="graph-callbacks.") as folder:
            test(Path(sys.argv[1]).resolve(), Path(folder).resolve())
