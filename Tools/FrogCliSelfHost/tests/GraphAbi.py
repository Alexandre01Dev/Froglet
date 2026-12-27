"""Exercise graph lifetimes on both sides of the native C boundary."""
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile

from GraphProbe import DEFER, ROOT, GraphProbe, deferred, exit_rows
from GraphLibProbe import LibraryProbe, closed


PAIR = """class Node { var value: Int = 0; var next: Node? = null; }
fun score(n: Int): Int {
    var a = Node(); var b = Node();
    a.value = n; b.value = n + 3;
    a.next = b; b.next = a;
    return a.value + (a.next as Node).value;
}
"""
LOOP = """fun loop(): Int {
    Int total = 0;
    for (i in 0..8192) { total += score(i); }
    return total;
}
"""
INTERNAL = """
export fun repeatScore(n: Int): Int { return score(n) + score(n + 1); }
export fun indirect(n: Int): Int {
    const f = score;
    return f(n) + f(n + 1);
}
export fun through(ask: fun(Int): Int): Int { return ask(13); }
"""
MEASURE = r'''#include "cycle.h"
#include <string.h>
void graph_phase(const char *, int);
int main(int argc, char **argv) {
    cycle_runtime *rt = NULL;
    int idle = argc == 2 && !strcmp(argv[1], "idle");
    FrogletWorldConfig cfg = {.size = sizeof cfg, .gc_idle_only = idle};
    if (cycle_runtime_create_with(&rt, &cfg) != CYCLE_OK) return 1;
    if (argc == 2 && !strcmp(argv[1], "empty")) {
        graph_phase("destruction", 0);
        cycle_runtime_destroy(rt);
        return 0;
    }
    int64_t value = 0;
    graph_phase("call", 0);
    for (int i = 0; i < (idle ? 1 : 8192); ++i)
        if (cycle_score(rt, i, &value) != CYCLE_OK || value != 2*i+3) return 2;
    if (idle) {
        graph_phase("requested", 1);
        if (cycle_memory_collect(rt, 0) != 0) return 3;
    } else {
        graph_phase("overflow", 0);
        if (cycle_score(rt, INT64_MIN, &value) == CYCLE_OK || value != 0 ||
                strcmp(cycle_error_code(rt), "FLET2003")) return 4;
        graph_phase("quota", 0);
        cfg.quota_bytes = 1048576;
        if (cycle_memory_configure(rt, &cfg) != CYCLE_OK ||
                cycle_score(rt, 9, &value) != CYCLE_OK || value != 21) return 5;
    }
    graph_phase("destruction", 0);
    cycle_runtime_destroy(rt);
    return 0;
}
'''
HOST = r'''#include "cycle.h"
#include <inttypes.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#define REQUIRE(c) do { if (!(c)) { fprintf(stderr,"line %d: %s\n",__LINE__,#c); exit(1); } } while (0)
static cycle_runtime *rt;
static FrogletMemoryStats stats(void) {
    FrogletMemoryStats s = {.size = sizeof s};
    REQUIRE(cycle_memory_stats(rt, &s) == CYCLE_OK);
    return s;
}

static void check(int64_t n, const char *error) {
    int64_t value = -9;
    int32_t result = cycle_score(rt, n, &value);
    if (error == NULL) {
        REQUIRE(result == CYCLE_OK && value == 2*n+3);
    } else {
        REQUIRE(result != CYCLE_OK && value == 0);
        REQUIRE(!strcmp(cycle_error_code(rt), error));
        printf("error %d %s %s\n", result, cycle_error_code(rt), cycle_error_message(rt));
    }
}

static void config(uint64_t quota, uint64_t fail) {
    FrogletWorldConfig c = {.size = sizeof c, .quota_bytes = quota, .fail_at = fail};
    REQUIRE(cycle_memory_configure(rt, &c) == CYCLE_OK);
}

static int releases;
static void release(void *context) { (void)context; ++releases; }
static int32_t reenter(void *ctx, const char *args, size_t length, cycle_string *result) {
    (void)ctx;
    int64_t n, a, b;
    REQUIRE(length == sizeof n);
    memcpy(&n, args, length);
    REQUIRE(cycle_score(rt, n, &a) == CYCLE_OK && a == 29);
    REQUIRE(cycle_score(rt, n + 1, &b) == CYCLE_OK && b == 31);
    n = a + b;
    return cycle_string_set(result, (const char *)&n, sizeof n);
}

/* Deliberately exercise unproven internal and nested calls separately.
   The next admission, the error and the point of recovery must match. */
static void nested(int pooled, int threshold) {
    cycle_function f = {reenter, NULL, release};
    int64_t value;
    REQUIRE(cycle_through(rt, &f, &value) == CYCLE_OK && value == 60 && releases == 1);
    for (int indirect = 0; indirect < 2; ++indirect) {
        int failures = 0;
        for (int i = 1; i <= 8; ++i) {
            cycle_memory_trim(rt, 0);
            config(UINT64_MAX, i);
            int32_t status = indirect ? cycle_indirect(rt, 10, &value) : cycle_repeatScore(rt, 10, &value);
            if (status != CYCLE_OK) {
                REQUIRE(value == 0 && !strcmp(cycle_error_code(rt), "FLET9030"));
                ++failures;
            } else {
                REQUIRE(value == 48);
            }
            printf("internal %d %d %d %" PRId64 "\n", indirect, i, status, value);
            config(UINT64_MAX, UINT64_MAX);
            check(9, NULL);
        }
        /* Taking the function as a value allocates its closure first.
           Only an immediate walk can recycle the first pair inside the call. */
        int reused = threshold == 1 ? (pooled > 2 ? 2 : pooled) : 0;
        REQUIRE(failures == 4 + indirect - reused);
    }
}

int main(int argc, char **argv) {
    REQUIRE(argc == 3);
    int reference = atoi(argv[1]), pooled = atoi(argv[2]);
    REQUIRE(cycle_runtime_create(&rt) == CYCLE_OK);
    FrogletMemoryStats start = stats();
    for (int i = 0; i < 8192; ++i) check(i, NULL);
    FrogletMemoryStats ran = stats();
    REQUIRE(ran.candidates_dropped == 0);
    if (reference) {
        REQUIRE(ran.collections > start.collections && ran.cycle_cells_freed - start.cycle_cells_freed == 16384);
    } else {
        REQUIRE(ran.collections == 0 && ran.cycle_cells_freed == 0);
        if (!pooled) REQUIRE(ran.allocations == start.allocations);
    }
    REQUIRE(ran.live_blocks - ran.pooled_cells == start.live_blocks - start.pooled_cells);
    if (!pooled) REQUIRE(ran.bytes == start.bytes);
    check(INT64_MAX, "FLET2003");       /* before closing the cycle */
    check(INT64_MAX / 2, "FLET2003");   /* after both links */
    check(INT64_MIN, "FLET2003");
    check(-7, NULL);
    if (pooled >= 2) {
        /* Warm entries must still be available after reconfiguration. */
        config(UINT64_MAX, 1);
        check(9, NULL);
        config(UINT64_MAX, UINT64_MAX);
        cycle_memory_trim(rt, 0);
    }
    for (int i = 1; i <= 3; ++i) {
        cycle_memory_trim(rt, 0);
        config(UINT64_MAX, i);
        check(7, i <= 2 ? "FLET9030" : NULL);
        config(UINT64_MAX, UINT64_MAX);
        check(7, NULL);
    }
    /* Vary the quota around both allocation boundaries. Record the
       actual outcome on this allocator for comparison with reference. */
    int failed = 0, passed = 0;
    for (int i = 1; i <= 160; ++i) {
        cycle_memory_trim(rt, 0);
        FrogletMemoryStats before = stats();
        config(before.bytes + i, UINT64_MAX);
        int64_t value = -1;
        int32_t result = cycle_score(rt, 11, &value);
        if (result == CYCLE_OK) {
            REQUIRE(value == 25);
            ++passed;
        } else {
            REQUIRE(value == 0 && !strcmp(cycle_error_code(rt), "FLET9030"));
            ++failed;
        }
        FrogletMemoryStats after = stats();
        printf("%d %d %" PRId64 " %" PRIu64 " %" PRIu64 "\n", i, result, value,
            after.allocations - before.allocations, after.failed_allocations - before.failed_allocations);
        REQUIRE(after.live_blocks - after.pooled_cells == before.live_blocks - before.pooled_cells);
    }
    REQUIRE(failed && passed);
    config(UINT64_MAX, UINT64_MAX);
    check(1234, NULL);
    cycle_memory_collect(rt, 0); /* expose pending candidates even at a large threshold */
    cycle_memory_trim(rt, 0);
    FrogletMemoryStats final = stats();
    REQUIRE(final.bytes == start.bytes && final.candidates_dropped == 0);
    if (!reference) REQUIRE(!final.collections && !final.cycle_cells_freed);
    nested(pooled, atoi(getenv("FROGLET_GC_THRESHOLD")));
    cycle_memory_collect(rt, 0);
    cycle_memory_trim(rt, 0);
    REQUIRE(stats().bytes == start.bytes && stats().candidates_dropped == 0);
    cycle_runtime_destroy(rt);
    return 0;
}
'''


def test(frog, folder):
    env = {k: v for k, v in os.environ.items() if not k.startswith(("FROG", "GRAPH_"))}
    env.update(HOME=str(folder), USERPROFILE=str(folder), FROG_REPO_ROOT=str(ROOT),
               FROG_FLETOBJ="0", NO_COLOR="1")

    def run(*cmd, reject=False, **settings):
        p = subprocess.run(cmd, cwd=folder, env=dict(env, **settings), capture_output=True, timeout=180)
        if p.returncode != 0 and not reject:
            raise AssertionError((cmd, settings, p.returncode, p.stdout[-500:], p.stderr[-1300:]))
        if reject:
            assert p.returncode > 0 and b"--gc" in p.stderr, p
        return p

    (folder / "cycle.flet").write_text(PAIR.replace("fun score", "export fun score") + INTERNAL)
    (folder / "host.c").write_text(HOST)
    probe = GraphProbe(folder)
    outputs = {}
    lib = folder / "lib"
    build = [frog, "build", "--lib", "--name", "cycle", "cycle.flet", "-o", lib, "--gc"]
    run(*build, "static", reject=True)
    assert not lib.exists()
    for mode in ("reference", "auto"):
        run(*build, mode)
        ir = (lib / "src/cycle.ll").read_text()
        bridge = (lib / "src/cycle_lib.c").read_text()
        guarded = (lib / "src/fletllvm-lib.c").read_text().startswith("#define FLETLLVM_NONEMPTY 1\n")
        assert guarded == (mode == "auto")
        assert ir.count("call i32 @fletllvm_lib_graph_storage(") == int(mode == "auto")
        if mode == "reference":
            assert "flet_abi_" not in bridge + ir
            original = ir
            reference = LibraryProbe(lib, label="original")
            diagnostic = reference
        if mode == "auto":
            diagnostic = LibraryProbe(lib)
            entry, = re.findall(r"^define hidden void @(flet_abi_\d+)\(", ir, re.M)
            assert ir.count("@" + entry + "(") == 1
            assert bridge.count(entry + "(") == 2 and "flet_abi_" not in (lib / "cycle.h").read_text()
            # Each generated definition includes one blank separator line.
            without, removed = re.subn(r"^define hidden [^\n]*@(?:flcall_)?" + entry + r"\([^\n]*\n.*?^}\n\n",
                                       "", ir, flags=re.M | re.S)
            assert removed == 2
            without = re.sub(r"^declare i32 @fletllvm_lib_graph_storage\([^\n]*\n", "", without, flags=re.M)
            assert without == original, "the table or an internal function changed"
            assert "icmp ne i64 %p0.1, 2" in ir and "@froglet_oom_catchable" not in ir
            fast = ir.split("\ngraph.cells:\n")[1].split("\ngraph.values:\n")[0]
            assert fast.count("call i64 @fletllvm_new_object(") == 2
            assert fast.count("call void @fletllvm_drop(") == 2
            assert "@fl_keep" not in fast and "@fletllvm_keep" not in fast
        measured = diagnostic.link("cycle", MEASURE)
        # A reference adapter with the same auto IR must still enter the
        # original collector once on close. Test both sides of the trap.
        original_exe = reference.link("cycle", MEASURE)
        p = subprocess.run([original_exe, "empty"], cwd=folder, capture_output=True, timeout=30,
                           env=dict(env, GRAPH_TRAP_EMPTY="1"))
        assert p.returncode == 84 and p.stderr == b"empty collector entry during destruction\n", p
        if guarded:
            assert closed(run(measured, "empty", GRAPH_TRAP_EMPTY="1")) == (0, 0, 0, 0, 0)
        for threshold in ("1", "4096"):
            for pool in ("0", "256"):
                options = dict(env, FROGLET_GC_THRESHOLD=threshold, FROGLET_POOL_CAPACITY=pool, GRAPH_TRAP_EMPTY="1")
                p = subprocess.run([measured], cwd=folder, env=options, capture_output=True, timeout=30)
                if mode == "reference":
                    assert p.returncode == 83 and p.stderr.startswith(b"legacy collection during call:"), p
                else:
                    old = run(original_exe, FROGLET_GC_THRESHOLD=threshold, FROGLET_POOL_CAPACITY=pool)
                    assert closed(old, allow_empty=True) == (0, 0, 1, 1, 0)
                    offers, candidates, attempts, empty, asked = closed(p)
                    assert offers == candidates == attempts == empty == asked == 0, p
                    print(f"ok   direct call: pool={pool} threshold={threshold} empty={empty} interventions=0")
        # This control deliberately retains a cycle until the C host asks.
        idle = run(measured, "idle", FROGLET_GC_THRESHOLD="4096", FROGLET_POOL_CAPACITY="0")
        assert closed(idle, explicit=True, allow_empty=not guarded)[4] == 1
        for suffix in ("a", "dylib" if sys.platform == "darwin" else "so"):
            archive = lib / ("libcycle." + suffix)
            host = folder / "host"
            run(probe.clang, "-std=c11", "-O2", "-I", lib, "host.c", archive, "-lm", "-lpthread",
                "-ldl", "-Wl,-rpath," + str(lib), "-o", host)
            for pool in ("0", "1", "2", "256"):
                for threshold in ("1", "4096"):
                    p = run(host, str(int(mode == "reference")), pool,
                            FROGLET_POOL_CAPACITY=pool, FROGLET_GC_THRESHOLD=threshold)
                    assert not p.stderr and outputs.setdefault((pool, threshold), p.stdout) == p.stdout, p
            print(f"ok   C -> Froglet {mode} .{suffix}: four pools, two thresholds, reentry, overflow, injection, quotas, recovery")

    source = folder / "app.flet"
    exe = folder / "app"
    for kind in ("unused", "scalar", "unused"):
        source.write_text('extern "c" fun abs(n: Int32): Int32;\n' + PAIR + LOOP +
                          "print(loop(), " + ("abs(-1)" if kind == "scalar" else "1") + ");\n")
        for mode in ("reference", "auto", "static"):
            refused = mode == "static" and kind == "scalar"
            exe.unlink(missing_ok=True)
            args = [frog, "build", "--native", "--release", "--clang", "--keep-ir", "--chunks", "1",
                    "--gc", mode, source, "-o", exe]
            p = run(*args, reject=refused)
            if refused:
                assert b"CallExtern abs" in p.stderr and re.search(rb"app.flet:1:\d+", p.stderr), p
                assert not exe.exists()
                continue
            want = b"67125248 1\n"
            assert run(exe).stdout == want
            assert b"(reused)" in run(*args).stdout
            response, = folder.glob(".frog/cache/selfhost-rt/work_app-*/link.rsp")
            lazy = deferred(response)
            assert lazy == (mode != "reference" and kind == "unused")
            if lazy not in probe.capacity:
                probe.capacity[lazy] = probe.path / "deferred.o"
                run(*probe.runtime_flags, DEFER, "-o", probe.capacity[lazy])
            probe.objects[0] = probe.capacity[lazy]
            objects = [Path(row.strip('"')) for row in response.read_text().splitlines()]
            code = [o for o in objects if not o.name.startswith(("froglet-rt-", "fletllvm-full-rt-"))]
            meter = probe.link(code)
            opts = dict(GRAPH_EXIT_REPORT="1", FROGLET_POOL_CAPACITY="0", FROGLET_GC_THRESHOLD="1")
            if mode == "reference":
                opts.update(GRAPH_REFERENCE="1")
            rows = exit_rows(run(meter, **opts), want, mode == "reference", True)
            assert rows[0][11] == (0 if lazy else 12304)
            if mode != "reference":
                rows = exit_rows(run(meter, **opts, FROGLET_MEMORY_QUOTA="1048576"),
                                 want, False, True, allow_allocations=True)
                assert rows[1][8] - rows[0][8] == 16384
        print(f"ok   Froglet -> C {kind}: cold, reused, strict and quota")


if __name__ == "__main__":
    if os.name == "nt":
        print("skip C host: needs a Unix linker")
    else:
        with tempfile.TemporaryDirectory(dir=sys.argv[2], prefix="graph-abi.") as scratch:
            test(Path(sys.argv[1]).resolve(), Path(scratch).resolve())
