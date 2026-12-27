"""C-owned handles and wire lists: check every writer before eliding candidates."""
import hashlib
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

from GraphLibProbe import LibraryProbe, PRESSURE, closed
from GraphProbe import ROOT


SOURCE = """\
export fun total(given: List<Int>): Int {
    var sum = 0;
    for (n in given) { sum = sum + n; }
    return sum;
}
export fun keep(given: List<Int>): List<Int> { return given; }
export fun text(given: List<String>): Int { return given.length; }
export fun bytes(given: List<UInt8>): Int { return given.length; }
export fun at(given: List<Int>, index: Int): Int { return given[index]; }
export fun flags(given: List<Bool>): Int { return given.length; }
export fun reals(given: List<Float>): Int { return given.length; }
export fun optional(given: List<Int?>): Int { return given.length; }
export fun every(xs: List<Int>, step: Int): List<Int> { return xs[::step]; }
export fun reversedCount(xs: List<String>): Int { return xs[::-1].length; }
export fun summedLengths(xs: List<Int>, turns: Int): Int {
    var n = 0;
    for (i in 0..turns) {
        var copy = xs[i % 2:];
        var alias = keep(copy);
        n = n + alias.length;
    }
    return n;
}
"""

UNSAFE = {
    "add": "export fun edit(xs: List<Int>): Int { Any x = xs; x.add(x); return 0; }",
    "set": "export fun edit(xs: List<Int>): Int { List<Any> x = xs as List<Any>; x[0] = x; return 0; }",
    "void": "export fun edit(xs: List<Int>) { Any x = xs; x.add(x); }",
    "extern": 'extern "c" fun abs(n: Int32): Int32;\nexport fun edit(): Int32 { return abs(-1); }',
    "any": "fun edit(xs: Any): Int { return 7; }",
    "nested": "export fun edit(xs: List<Int>): List<List<Int>> { return xs as List<List<Int>>; }",
    "callback": "export fun edit(ask: fun(List<Int>): Int, xs: List<Int>): Int { return ask(xs); }",
    "global": "var retained: List<Int>? = null;\nexport fun edit(xs: List<Int>) { retained = xs; }",
    "opaque": "export fun edit(xs: List<Map<String, Any>>): Int { return 7; }",
    "slice-write": "export fun edit(xs: List<Int>): Int { Any x = xs[0:1]; x.add(x); return 0; }",
}

HOST = r'''#include "rows.h"
#include <stdio.h>
#include <inttypes.h>
#include <stdlib.h>
#include <string.h>

#define CHECK(c) do { if (!(c)) { fprintf(stderr, "line %d: %s\n", __LINE__, #c); exit(2); } } while (0)
#ifdef PROBE
void graph_phase(const char *, int);
#else
#define graph_phase(p, explicit_call) ((void)0)
#endif
static rows_runtime *rt;
static FrogletMemoryStats stats(void) {
    FrogletMemoryStats s = {.size = sizeof s};
    CHECK(rows_memory_stats(rt, &s) == ROWS_OK);
    return s;
}
static void wires(int n) {
    int64_t numbers[1002] = {n};
    unsigned char bytes[8+1000] = {0};
    unsigned char texts[8+1000*9] = {0};
    unsigned char flags[8+1000] = {0};
    unsigned char optional[8+1000*9] = {0};
    unsigned char reals[8+1000*8] = {0};
    size_t written = 8;
    memcpy(flags, numbers, 8);
    memcpy(optional, numbers, 8);
    memcpy(reals, numbers, 8);
    memcpy(bytes, numbers, 8);
    memcpy(texts, numbers, 8);
    for (int i = 0; i < n; ++i) {
        numbers[1+i] = i;
        bytes[8+i] = (unsigned char)i;
        texts[8+9*i] = 1;
        texts[8+9*i+8] = 'a';
        flags[8+i] = i % 2;
        double d = i + 0.125;
        memcpy(reals + 8 + 8*i, &d, 8);
        optional[written++] = i % 2;
        if (i % 2) {
            memcpy(optional + written, &numbers[i+1], 8);
            written += 8;
        }
    }
    int64_t got;
    size_t size = (n+1)*8;
    CHECK(rows_total_p(rt, (char *)numbers, size, &got) == ROWS_OK && got == n*(n-1)/2);
    CHECK(rows_bytes_p(rt, (char *)bytes, 8+n, &got) == ROWS_OK && got == n);
    CHECK(rows_text_p(rt, (char *)texts, 8+n*9, &got) == ROWS_OK && got == n);
    CHECK(rows_flags_p(rt, (char *)flags, 8+n, &got) == ROWS_OK && got == n);
    CHECK(rows_optional_p(rt, (char *)optional, written, &got) == ROWS_OK && got == n);
    CHECK(rows_reals_p(rt, (char *)reals, 8+n*8, &got) == ROWS_OK && got == n);
    CHECK(rows_total_p(rt, (char *)numbers, size-1, &got) == ROWS_MISUSE && !got);
    CHECK(rows_total_p(rt, (char *)numbers, size+1, &got) == ROWS_MISUSE && !got);
    if (n) {
        texts[8+n*9-1] = 255;
        CHECK(rows_text_p(rt, (char *)texts, 8+n*9, &got) == ROWS_MISUSE && !got);
    }
}
static void handles(int n) {
    rows_List_Int *list = NULL, *alias = NULL;
    CHECK(rows_List_Int_new(rt, &list) == ROWS_OK);
    for (int k = 0; k < n; ++k)
        CHECK(rows_List_Int_add(rt, list, k) == ROWS_OK);
    int64_t got;
    CHECK(rows_keep(rt, list, &alias) == ROWS_OK);
    if (n) {
        CHECK(rows_List_Int_set(rt, alias, 0, 7) == ROWS_OK);
        CHECK(rows_at(rt, list, 0, &got) == ROWS_OK && got == 7);
    }
    rows_List_Int_release(list);
    CHECK(rows_total(rt, alias, &got) == ROWS_OK && got == n*(n-1)/2+(n ? 7 : 0));
    CHECK(rows_at(rt, alias, n, &got) == ROWS_FAILED && !got);
    rows_List_Int_release(alias);
}
static void slices(void) {
    rows_List_Int *list = NULL, *copy = NULL;
    CHECK(rows_List_Int_new(rt, &list) == ROWS_OK);
    for (int i = 0; i < 32; ++i)
        CHECK(rows_List_Int_add(rt, list, i + 1) == ROWS_OK);
    int64_t got, steps[] = {INT64_MAX, -INT64_MAX, INT64_MIN, 1, -1, 3, -3};
    for (size_t i = 0; i < sizeof steps / sizeof *steps; ++i) {
        int64_t step = steps[i];
        CHECK(rows_every(rt, list, step, &copy) == ROWS_OK && copy);
        int64_t count = step > 32 || step < -32 ? 1 : 1 + 31 / llabs(step);
        CHECK(rows_List_Int_count(rt, copy, &got) == ROWS_OK && got == count);
        for (int64_t j = 0; j < count; ++j)
            CHECK(rows_at(rt, copy, j, &got) == ROWS_OK && got == (step < 0 ? 32 : 1) + j * step);
        CHECK(rows_List_Int_set(rt, copy, 0, 99) == ROWS_OK);
        CHECK(rows_List_Int_add(rt, copy, 100) == ROWS_OK);
        CHECK(rows_total(rt, list, &got) == ROWS_OK && got == 528);
        CHECK(rows_List_Int_set(rt, list, 0, 0) == ROWS_OK);
        CHECK(rows_at(rt, copy, 0, &got) == ROWS_OK && got == 99);
        CHECK(rows_List_Int_set(rt, list, 0, 1) == ROWS_OK);
        rows_List_Int_release(copy);
        copy = NULL;
    }
    CHECK(rows_every(rt, list, 0, &copy) == ROWS_FAILED && !copy);
    CHECK(!strcmp(rows_error_code(rt), "FLET2506"));
    CHECK(rows_summedLengths(rt, list, 5000, &got) == ROWS_OK && got == 157500);
    rows_List_Int_release(list);
}
static void faults(void) {
    int64_t input[18] = {17};
    int failed = 0;
    for (int k = 1; k <= 12; ++k) {
        rows_memory_trim(rt, 0);
        FrogletWorldConfig c = {.size = sizeof c, .fail_at = k};
        CHECK(rows_memory_configure(rt, &c) == ROWS_OK);
        int64_t got = 9;
        int status = rows_total_p(rt, (char *)input, sizeof input, &got);
        CHECK(!got);
        if (status != ROWS_OK) {
            CHECK(status == ROWS_FAILED && !strcmp(rows_error_code(rt), "FLET9030"));
            ++failed;
        }
        printf("%d %d\n", k, status);
        c.fail_at = UINT64_MAX;
        CHECK(rows_memory_configure(rt, &c) == ROWS_OK);
        CHECK(rows_total_p(rt, (char *)input, sizeof input, &got) == ROWS_OK && !got);
    }
    CHECK(failed && failed < 12);
    unsigned char texts[8 + 17*9] = {17};
    for (int i = 0; i < 17; ++i) {
        texts[8 + 9*i] = 1;
        texts[8 + 9*i + 8] = 'a';
    }
    failed = 0;
    for (int k = 1; k <= 32; ++k) {
        rows_memory_trim(rt, 0);
        FrogletWorldConfig c = {.size = sizeof c, .fail_at = k};
        CHECK(rows_memory_configure(rt, &c) == ROWS_OK);
        int64_t got = 9;
        int status = rows_reversedCount_p(rt, (char *)texts, sizeof texts, &got);
        if (status != ROWS_OK) {
            CHECK(!got && status == ROWS_FAILED && !strcmp(rows_error_code(rt), "FLET9030"));
            ++failed;
        } else CHECK(got == 17);
        printf("text %d %d\n", k, status);
        c.fail_at = UINT64_MAX;
        CHECK(rows_memory_configure(rt, &c) == ROWS_OK);
    }
    CHECK(failed && failed < 32);
}
/* Compare the admission state with the ordinary runtime. The collector's
   counters have a separate oracle. Do not compare elapsed time, the number
   of automatic trims, or the allocator's resident pages. */
static void checkpoint(int k, int status) {
    FrogletMemoryStats s = stats();
    CHECK(!s.candidates_dropped && !s.cycle_cells_freed);
    printf("%d %d %" PRIu64 " %" PRIu64 " %" PRIu64 " %" PRIu64 " %" PRIu64
           " %" PRIu64 " %" PRIu64 " %" PRIu64 "\n", k, status, s.bytes,
           s.peak_bytes, s.allocations, s.live_blocks, s.failed_allocations,
           s.quota_bytes, s.pressure_events, s.pooled_cells);
}
static int feed(int n) {
    static int64_t data[4094];
    int64_t answer = 1;
    data[0] = n;
    int code = rows_total_p(rt, (const char *)data, 8*(n+1), &answer);
    CHECK(!answer && (code == ROWS_OK || (code == ROWS_FAILED && !strcmp(rows_error_code(rt), "FLET9030"))));
    return code;
}
static void deferred(void) {
    FrogletWorldConfig c = {.size = sizeof c, .gc_idle_only = 1, .gc_threshold = 1000000,
                           .trim_threshold_bytes = UINT64_MAX};
    CHECK(rows_memory_configure(rt, &c) == ROWS_OK);
    FrogletMemoryStats base = stats();
    /* A pending block is still charged. The second admission must fail
       even if the first list's elements have all been released. */
    CHECK(feed(17) == ROWS_OK);
    FrogletMemoryStats one = stats();
    CHECK(one.bytes > base.bytes);
    c.quota_bytes = one.bytes + 1;
    CHECK(rows_memory_configure(rt, &c) == ROWS_OK);
    CHECK(feed(17) == ROWS_FAILED);
    checkpoint(1, ROWS_FAILED);
    c.quota_bytes = UINT64_MAX;
    CHECK(rows_memory_configure(rt, &c) == ROWS_OK);
    CHECK(rows_memory_collect(rt, 0) == 0);
    rows_memory_trim(rt, 0);
    CHECK(stats().bytes == base.bytes);
    /* Straddle the small and large block boundaries. Exercise more
       outstanding large blocks than the allocator's reuse slots. */
    int sizes[] = {1021, 1022, 4092, 4093};
    for (int j = 0; j < 12; ++j) {
        for (int k = 0; k < 4; ++k) {
            CHECK(feed(sizes[k]) == ROWS_OK);
            checkpoint(4*j+k, ROWS_OK);
        }
    }
    CHECK(rows_memory_collect(rt, 0) == 0);
    checkpoint(50, ROWS_OK);
    for (int k = 0; k < 10000; ++k) CHECK(feed(17) == ROWS_OK);
    checkpoint(51, ROWS_OK);
    uint64_t waiting = rows_memory_collect(rt, 1);
    CHECK(!waiting || (waiting <= 10000 - 256 && waiting % 256 == 10000 % 256));
    CHECK(rows_memory_collect(rt, 0) == 0);
    checkpoint(52, ROWS_OK);
    /* A return budget is measured by the wall clock. One slice is
       deterministic when fewer than 256 blocks are waiting. */
    c.gc_idle_only = UINT64_MAX;
    c.gc_budget_ns = 1;
    CHECK(rows_memory_configure(rt, &c) == ROWS_OK);
    for (int k = 0; k < 10000; ++k) CHECK(feed(17) == ROWS_OK);
    checkpoint(53, ROWS_OK);
    rows_memory_trim(rt, 0);
    CHECK(stats().bytes == base.bytes);
}
static void changes(void) {
    FrogletWorldConfig c = {.size = sizeof c, .gc_idle_only = 1, .gc_threshold = 4096,
                           .pool_capacity = 2, .trim_threshold_bytes = UINT64_MAX};
    CHECK(rows_memory_configure(rt, &c) == ROWS_OK);
    /* Use aliasing handles so the block of each empty-list constructor
       is pending separately, even after the last handle has gone. */
    handles(17);
    handles(65);
    checkpoint(54, ROWS_OK);
    CHECK(rows_memory_collect(rt, 0) == 0);
    c.fail_at = 1;
    CHECK(rows_memory_configure(rt, &c) == ROWS_OK);
    rows_List_Int *a = NULL, *b = NULL;
    CHECK(rows_List_Int_new(rt, &a) == ROWS_OK);
    CHECK(rows_List_Int_new(rt, &b) == ROWS_OK);
    rows_List_Int_release(a);
    rows_List_Int_release(b);
    checkpoint(55, ROWS_OK);
    c.fail_at = UINT64_MAX;
    c.gc_idle_only = UINT64_MAX;
    c.gc_budget_ns = UINT64_MAX;
    CHECK(rows_memory_configure(rt, &c) == ROWS_OK);
    handles(300);
    for (int i = 0; i < 80; ++i) {
        if (i % 10 == 0) {
            c.pool_capacity = i % 20 ? UINT64_MAX : 256;
            c.fail_one_in = 5;
            c.fail_seed = 7 + i;
            CHECK(rows_memory_configure(rt, &c) == ROWS_OK);
        }
        checkpoint(56+i, feed(17+i));
        if (i == 24 || i == 64) printf("trim %" PRIu64 "\n", rows_memory_trim(rt, 1));
    }
    c.fail_one_in = UINT64_MAX;
    CHECK(rows_memory_configure(rt, &c) == ROWS_OK);
    CHECK(feed(300) == ROWS_OK);
    checkpoint(136, ROWS_OK);
}
static int notified;
static void shutdown_on_pressure(void *context, uint64_t bytes, uint64_t quota) {
    CHECK(context == &notified && ++notified == 1 && bytes == stats().bytes && quota == stats().quota_bytes);
    checkpoint(137, ROWS_OK);
    rows_runtime_destroy(rt);
    rt = NULL;
    CHECK(rows_runtime_create(&rt) == ROWS_OK);
    CHECK(feed(17) == ROWS_OK);
}
static void pressure(void) {
    FrogletWorldConfig c = {.size = sizeof c, .gc_idle_only = 1, .gc_threshold = 4096,
                           .quota_bytes = stats().bytes + 4096, .pressure_percent = 60};
    CHECK(rows_memory_configure(rt, &c) == ROWS_OK);
    CHECK(rows_memory_on_pressure(rt, shutdown_on_pressure, &notified) == ROWS_OK);
    CHECK(feed(200) == ROWS_OK && notified == 1);
    CHECK(feed(65) == ROWS_OK);
    checkpoint(138, ROWS_OK);
}
int main(int argc, char **argv) {
    CHECK(rows_runtime_create(&rt) == ROWS_OK);
    int sizes[] = {0, 1, 4, 5, 16, 17, 64, 65, 300, 1000};
    FrogletMemoryStats start = stats();
    if (argc > 1 && !strcmp(argv[1], "auto")) {
        const char *setting = getenv("FROGLET_GC_THRESHOLD");
        uint64_t threshold = setting ? strtoull(setting, NULL, 10) : 0;
        uint64_t room = threshold && threshold < 1024 ? threshold : 1024;
        CHECK(start.collector_bytes == 8 * room);
    }
    int handle_first = argc > 1 && !strcmp(argv[1], "handles");
    int slice_first = argc > 1 && !strcmp(argv[1], "slices");
    if (slice_first) { graph_phase("slices", 0); slices(); }
    for (size_t i = 0; i < sizeof sizes / sizeof *sizes; ++i) {
        for (int j = 0; j < 2; ++j) {
            if (j != handle_first) { graph_phase("handles", 0); handles(sizes[i]); }
            else { graph_phase("wire", 0); wires(sizes[i]); }
        }
    }
    if (!slice_first) { graph_phase("slices", 0); slices(); }
    graph_phase("destruction", 0);
#ifndef PROBE
    FrogletMemoryStats after = stats();
    if (argc > 1 && !strcmp(argv[1], "reference")) CHECK(after.collections > 0);
    else CHECK(!after.collections && !after.candidates_dropped);
    faults();
    rows_memory_collect(rt, 0);
    rows_memory_trim(rt, 0);
    FrogletMemoryStats end = stats();
    CHECK(end.live_blocks == start.live_blocks && end.bytes == start.bytes && !end.candidates_dropped);
    void (*scenarios[])(void) = {deferred, changes, pressure};
    for (size_t i = 0; i < sizeof scenarios / sizeof *scenarios; ++i) {
        rows_runtime_destroy(rt);
        CHECK(rows_runtime_create(&rt) == ROWS_OK);
        CHECK(stats().collector_bytes == start.collector_bytes);
        scenarios[i]();
        rows_memory_trim(rt, 0);
        end = stats();
        CHECK(end.live_blocks == start.live_blocks && end.bytes == start.bytes && !end.candidates_dropped);
        if (!strcmp(argv[1], "auto")) CHECK(!end.collections);
    }
#endif
    rows_runtime_destroy(rt);
    return 0;
}
'''


def test(frog, folder):
    header_bytes = (ROOT / "Froglet/Native/froglet-rt-lib.h").read_bytes().replace(b"\r\n", b"\n")
    assert hashlib.sha256(header_bytes).hexdigest() == "d58a0ee596cfd08d64f7f5736c6a18bad9f4d135efc921439895c819b7333cf2"
    text_bytes = (ROOT / "Froglet/Native/froglet-rt-text.h").read_bytes().replace(b"\r\n", b"\n")
    assert hashlib.sha256(text_bytes).hexdigest() == "67e03ba6c7204136c2ba36bb15b8a264bb63519c439cbe4fb8cd62421ada6f74"
    env = {k: v for k, v in os.environ.items() if not k.startswith(("FROG", "GRAPH_"))}
    env.update(HOME=str(folder), USERPROFILE=str(folder), FROG_REPO_ROOT=str(ROOT), NO_COLOR="1")
    clang = env.get("CLANG", "clang")
    lib = folder / "lib"
    source = folder / "rows.flet"

    def run(*cmd, **settings):
        p = subprocess.run(cmd, cwd=folder, env=dict(env, **settings), capture_output=True, timeout=180)
        if p.returncode or p.stderr:
            raise AssertionError((cmd, settings, p.returncode, p.stdout[-500:], p.stderr[-1300:]))
        return p.stdout

    def build(mode, extra="", *flags):
        source.write_text(SOURCE + PRESSURE + extra + "\n")
        run(frog, "build", "--lib", "--name", "rows", "--gc", mode, *flags, source, "-o", lib)
        return (lib / "src/fletllvm-lib.c").read_text().startswith("#define FLETLLVM_FLAT_LISTS 1\n")

    host = folder / "host"
    (folder / "host.c").write_text(HOST)
    answers = {}
    for mode in ("reference", "auto"):
        flat = build(mode)
        bridge = (lib / "src/rows_lib.c").read_bytes()
        probe = LibraryProbe(lib)
        if mode == "reference":
            header = (lib / "rows.h").read_bytes()
            ordinary = bridge
        assert header == (lib / "rows.h").read_bytes()
        assert bridge == ordinary
        assert flat == (mode == "auto"), (mode, flat)
        assert ("#define FLETLLVM_NONEMPTY 1\n" in (lib / "src/fletllvm-lib.c").read_text()) == flat
        if flat:
            probe.domain("rows", env)
        meter = probe.link("rows", "#define PROBE 1\n" + HOST)
        for first in ("wire", "handles", "slices"):
            for threshold in ("1", "4096"):
                p = subprocess.run([meter, first], cwd=folder, capture_output=True, timeout=30,
                                    env=dict(env, FROGLET_GC_THRESHOLD=threshold, FROGLET_POOL_CAPACITY="0",
                                             GRAPH_TRAP_EMPTY="1"))
                if mode == "reference":
                    assert p.returncode == 83 and p.stderr.startswith(f"legacy collection during {first}:".encode()), p
                else:
                    check = "deferred" if threshold == "4096" else True
                    assert closed(p, storage=check) == (0, 0, 0, 0, 0)
        for suffix in ("a", "dylib" if sys.platform == "darwin" else "so"):
            run(clang, "-std=c11", "-O2", "-I", lib, "host.c", lib / ("librows." + suffix),
                "-lm", "-lpthread", "-ldl", "-Wl,-rpath," + str(lib), "-o", host)
            for pool in ("0", "256"):
                for threshold in ("1", "4096"):
                    answer = run(host, mode, FROGLET_GC_THRESHOLD=threshold, FROGLET_POOL_CAPACITY=pool)
                    prior = answers.setdefault((pool, threshold), answer)
                    if prior != answer:
                        difference = next(((a, b) for a, b in zip(prior.splitlines(), answer.splitlines()) if a != b), None)
                        raise AssertionError((mode, suffix, pool, threshold, difference, len(prior), len(answer)))
            print(f"ok   {mode} .{suffix}: aliases, wire data, malformed input, failed takes and recovery")
    for kind, body in UNSAFE.items():
        assert not build("auto", body), kind
    for body in ("export fun ping() {}", "export fun ping(): Void {}",
                 "export fun edit(xs: List<Int>): Int { Any x = xs; return 0; }"):
        assert build("auto", body), body
    assert build("auto") and not build("reference") and build("auto")
    print("ok   unverified writes, nested handles and callbacks reject the proof")
    other = folder / "runtime"
    for sub in ("Froglet/Native", "Tools/FletLlvm/runtime"):
        (other / sub).mkdir(parents=True)
        for path in (ROOT / sub).glob("*.[ch]"):
            shutil.copyfile(path, other / sub / path.name)
    for name in ("froglet-rt.c", "froglet-rt.h", "froglet-rt-mem.h", "froglet-rt-lib.h", "froglet-rt-text.h"):
        path = other / "Froglet/Native" / name
        before = path.read_bytes()
        path.write_bytes(before + b"\n")
        assert not build("auto", "", "--runtime", other), name
        path.write_bytes(before)
    assert build("auto", "", "--runtime", other)
    print("ok   changed runtime sources disable specialization; restoring them re-enables it")


if __name__ == "__main__":
    if os.name == "nt":
        print("skip C host: needs a Unix linker")
    else:
        with tempfile.TemporaryDirectory(dir=sys.argv[2], prefix="graph-lists.") as work:
            test(Path(sys.argv[1]).resolve(), Path(work).resolve())
