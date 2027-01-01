"""First allocation, lazy reservation and system fallback in LLVM runtime units.

Each scenario gets a fresh process. Even a single small allocation before a
test can hide a misclassification of a large system allocation.
"""
import argparse
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile

from GraphAbi import PAIR
from GraphProbe import ROOT, linked_runtime


HOST = r'''
#include <pthread.h>
#include <sys/mman.h>
#include <stdatomic.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#ifdef DENY_RESERVATION
static unsigned denied;
#define mmap(...) (++denied, MAP_FAILED)
#endif
#ifdef LIBRARY
static size_t refuse_size;
static void *take(size_t bytes) {
    if (!refuse_size) return malloc(bytes);
    if (refuse_size != bytes) abort();
    refuse_size = 0;
    return NULL;
}
#define malloc(bytes) take(bytes)
#include "fletllvm-lib.c"
#undef malloc
#elif defined(GRAPH)
#include "fletllvm-graph-world.c"
#else
#include "fletllvm-froglet-rt.c"
#endif

#define CHECK(c) do { if (!(c)) { fprintf(stderr, "line %d: %s\n", __LINE__, #c); exit(2); } } while (0)
static void empty(void) {
    FrogletWorld *world = froglet_world_now;
    CHECK(world && !world->live_blocks && !world->bytes && !world->collections && !world->roots.count);
    CHECK(froglet_world_close(world, NULL, NULL) == 0);
}
#ifdef LIBRARY
/* The decoding buffer comes from the system, outside the Froglet quota. */
static void decoding(void) {
    static const FrogletListDef integers = {"List<Int>", FROGLET_INTEGER, sizeof(int64_t), NULL, false, false};
    const FrogletListDef *forms[] = {&integers, &fletllvm_any_list_def, &fletllvm_u8_list_def};
    for (int k = 0; k < 3; ++k) {
        FrogletStatus status = FROGLET_OK;
        FrogletValue bytes = froglet_list_new(forms[k], 17, &status);
        CHECK(!froglet_failed(&status));
        FrogletList *list = froglet_as_list(bytes);
        for (int n = 0; n <= 17; n += 17) {
            for (int i = 0; i < n; ++i) {
                if (!k) ((int64_t *)list->items)[i] = 'a';
                else if (k == 1) ((FrogletValue *)list->items)[i] = froglet_from_i64('a');
                else ((uint8_t *)list->items)[i] = 'a';
            }
            list->count = n;
            FrogletValue text = froglet_null();
            refuse_size = n ? n : 1;
            fletllvm_native_std_fromUtf8(NULL, 0, &bytes, 1, &text, &status);
            CHECK(!refuse_size && status.code && !strcmp(status.code, "FLET9030"));
            CHECK(text.kind == FROGLET_NULL && list->count == n);
            status = FROGLET_OK;
            fletllvm_native_std_fromUtf8(NULL, 0, &bytes, 1, &text, &status);
            CHECK(!froglet_failed(&status) && text.kind == FROGLET_STRING && froglet_as_text(text)->length == n);
            froglet_release(&text);
        }
        froglet_release(&bytes);
    }
    froglet_pool_drain();
    empty();
}
#endif
static void large(size_t n, int zero, int shrink) {
    unsigned char *p = zero ? froglet_mem_calloc(n, 1) : froglet_mem_alloc(n);
    CHECK(p && froglet_world_now->live_blocks == 1 && froglet_world_now->bytes >= n);
#ifdef FROGLET_SYSTEM_USABLE
    CHECK(froglet_world_now->bytes == FROGLET_SYSTEM_USABLE(p));
#endif
    for (size_t i = 0; i < n; ++i) {
        if (zero) CHECK(p[i] == 0);
        p[i] = (unsigned char)(i * 37 + 13);
    }
    size_t m = shrink ? 1000 : 2 * n;
    p = froglet_mem_realloc(p, m);
    CHECK(p && froglet_world_now->live_blocks == 1 && froglet_world_now->bytes >= m);
    for (size_t i = 0; i < n && i < m; ++i) CHECK(p[i] == (unsigned char)(i * 37 + 13));
    froglet_mem_free(p);
    empty();
}
static void quota(void) {
    FrogletWorld *w = froglet_world_current();
    FrogletWorldConfig cfg = {.size = sizeof cfg, .quota_bytes = 4u << 20, .pressure_percent = 80};
    froglet_world_configure(w, &cfg);
    void *blocks[6];
    for (int i = 0; i < 6; ++i) {
        blocks[i] = froglet_mem_alloc(640000);
        CHECK(blocks[i] && w->bytes >= (uint64_t)(i + 1) * 640000);
    }
    CHECK(!froglet_mem_alloc(640000) && w->failed == 1 && w->pressure_events == 1 && w->requests == 7);
    for (int i = 0; i < 6; ++i) froglet_mem_free(blocks[i]);
    empty();
}
static void refused_growth(int inject) {
    FrogletWorld *w = froglet_world_current();
    FrogletWorldConfig cfg = {.size = sizeof cfg, .fail_at = inject ? 2 : 0,
                              .quota_bytes = inject ? 0 : 4u << 20};
    froglet_world_configure(w, &cfg);
    unsigned char *p = froglet_mem_alloc(640000);
    CHECK(p && w->bytes >= 640000 && w->live_blocks == 1);
    for (size_t i = 0; i < 640000; ++i) p[i] = (unsigned char)(i * 13 + 19);
    uint64_t before = w->bytes;
    CHECK(!froglet_mem_realloc(p, 8u << 20));
    CHECK(w->bytes == before && w->failed == 1 && w->live_blocks == 1 && w->requests == 2);
    for (size_t i = 0; i < 640000; ++i) CHECK(p[i] == (unsigned char)(i * 13 + 19));
    unsigned char *grown = froglet_mem_realloc(p, 2u << 20);
    CHECK(grown && w->bytes >= (2u << 20) && w->live_blocks == 1 && w->requests == 3);
    for (size_t i = 0; i < 640000; ++i) CHECK(grown[i] == (unsigned char)(i * 13 + 19));
    froglet_mem_free(grown);
    empty();
}
static void fault(int at) {
    FrogletWorld *w = froglet_world_current();
    FrogletWorldConfig cfg = {.size = sizeof cfg, .fail_at = at};
    froglet_world_configure(w, &cfg);
    for (int k = 1; k <= 32; ++k) {
        void *p = (k % 2) ? froglet_mem_alloc(640000) : froglet_mem_calloc(1, 24);
        CHECK((p == NULL) == (at == k) && w->requests == (uint64_t)k);
        froglet_mem_free(p);
    }
    CHECK(w->failed == 1 && w->allocations == 31);
    empty();
}
#ifdef FROGLET_RT_WORKERS
static atomic_int ready;
static void *race(void *id) {
    froglet_world_current();
    atomic_fetch_add(&ready, 1);
    while (atomic_load(&ready) < 8) sched_yield();
    if ((uintptr_t)id & 1) froglet_mem_free(froglet_mem_alloc(32));
    large(640000, 1, (uintptr_t)id & 2);
    return NULL;
}
#endif
int main(int argc, char **argv) {
    CHECK(argc >= 2);
#ifdef FROGLET_SMALL_BLOCKS
    /* A low address distinguishes the old predicate even on machines
       where malloc happens to give us exclusively high addresses. */
    const void *low = (const void *)(uintptr_t)4096;
    CHECK(froglet_small_base == UINTPTR_MAX);
    CHECK(fletllvm_original_range(low) && !fletllvm_is_small(low));
#endif
    switch (argv[1][0]) {
#ifdef LIBRARY
    case 'd': decoding(); break;
#endif
    case 'q': quota(); break;
    case 'r': refused_growth(atoi(argv[2])); break;
    case 'i': fault(atoi(argv[2])); break;
    case 'p': {
        void *small = froglet_mem_alloc(24);
        CHECK(small && froglet_world_now->bytes >= 24);
#if defined(DENY_RESERVATION) && defined(FROGLET_SMALL_BLOCKS)
        CHECK(denied == 1 && froglet_small_base == UINTPTR_MAX && !fletllvm_is_small(small));
#endif
        froglet_mem_free(small);
        large(640000, 1, 0);
        break;
    }
#ifdef FROGLET_RT_WORKERS
    case 'w': {
        pthread_t threads[8];
        for (uintptr_t i = 0; i < 8; ++i) CHECK(!pthread_create(&threads[i], NULL, race, (void *)i));
        for (int i = 0; i < 8; ++i) CHECK(!pthread_join(threads[i], NULL));
        break;
    }
#endif
#if defined(FROGLET_SMALL_BLOCKS) && defined(EXHAUST)
    case 'e': {
        void *a[64];
        int system = 0;
        for (int i = 0; i < 64; ++i) {
            a[i] = froglet_mem_alloc(16384);
            CHECK(a[i]);
            system += !fletllvm_is_small(a[i]);
            memset(a[i], i, 16384);
        }
        CHECK(system && system < 64);
        for (int i = 0; i < 64; ++i) {
            unsigned char *p = froglet_mem_realloc(a[i], 32768);
            CHECK(p);
            for (int j = 0; j < 16384; ++j) CHECK(p[j] == i);
            froglet_mem_free(p);
        }
        empty();
        break;
    }
#endif
    case 'l': large(atoi(argv[2]), atoi(argv[3]), atoi(argv[4])); break;
    default: return 3;
    }
    return 0;
}
'''


def check_accessors(text):
    """Re-audit every use when the private adapter's native input changes."""
    for symbol, count in (("froglet_is_small", 4), ("froglet_small_base", 6),
                          ("froglet_small_index", 4), ("froglet_small_start", 3)):
        if len(re.findall(r"\b" + symbol + r"\b", text)) != count:
            raise AssertionError(("review native allocation paths", symbol))
    if text.count("froglet_is_small(block)") != 3 or text.count("froglet_is_small(const void *block)") != 1:
        raise AssertionError("unrecognized native allocation test")


def test(frog, folder, sanitize):
    env = {k: v for k, v in os.environ.items() if not k.startswith(("FROG", "GRAPH_"))}
    env.update(HOME=str(folder), USERPROFILE=str(folder), FROG_REPO_ROOT=str(ROOT), NO_COLOR="1")
    clang = env.get("CLANG", "clang")
    native = (ROOT / "Froglet/Native/froglet-rt.c").read_text()
    check_accessors(native)
    for change in ("froglet_is_small(other)", "((uintptr_t)block - froglet_small_base) < 128",
                   "froglet_small_index(block) < 49", "atomic_load(&froglet_small_start) != 0"):
        try:
            check_accessors(native.replace("froglet_is_small(block)", change, 1))
        except AssertionError:
            continue
        raise AssertionError(("missed allocation mutation", change))

    def run(*cmd):
        p = subprocess.run(cmd, cwd=folder, env=env, capture_output=True, timeout=180)
        if p.returncode:
            raise AssertionError((cmd, p.returncode, p.stdout[-500:], p.stderr[-1500:]))
        return p

    for name, body, unit in (("normal", "print(17);", "fletllvm-froglet-rt.c"),
                             ("ring", PAIR + "print(score(7));", "fletllvm-graph-world.c")):
        source = folder / (name + ".flet")
        source.write_text(body + "\n")
        exe = folder / name
        cmd = (frog, "build", "--release", "--clang", "--native", "--keep-ir", source, "-o", exe)
        run(*cmd)
        assert run(exe).stdout == b"17\n" and b"(reused)" in run(*cmd).stdout
        response, = folder.glob(f".frog/cache/selfhost-rt/work_{name}-*/link.rsp")
        stamp = Path(str(linked_runtime(response)) + ".key").read_text()
        assert any(" -c " in line and unit in line for line in stamp.splitlines()), name
        assert re.search(r"^runtime [0-9a-f]+", stamp, re.M), (name, stamp[-300:])   # of all the runtime's files, this header's too
    lib = folder / "lib"
    (folder / "sample.flet").write_text("export fun answer(): Int { return 17; }\n")
    run(frog, "build", "--lib", "--name", "sample", "sample.flet", "-o", lib)
    rt = ROOT / "Tools/FletLlvm/runtime"
    assert (lib / "src/fletllvm-allocator.h").read_bytes() == (rt / "fletllvm-allocator.h").read_bytes()
    (folder / "check.c").write_text(HOST)
    variants = {"ordinary": [], "graph": ["-DGRAPH"], "workers": ["-DFROGLET_RT_WORKERS=1"],
                "denied": ["-DDENY_RESERVATION"], "full": ["-DEXHAUST", "-DFROGLET_SMALL_SHIFT=18"],
                "system": ["-DFROGLET_NO_SMALL_BLOCKS=1"], "distributed": ["-DLIBRARY"]}
    if sanitize:
        # AddressSanitizer selects the checked, header-based allocator.
        # UBSan alone still exercises the lazy reservation.
        variants.update(ubsan=["-fsanitize=undefined", "-fno-sanitize-recover=all"],
                        asan=["-fsanitize=address,undefined", "-fno-sanitize-recover=all"])
    for label, opts in variants.items():
        extra = ["-DFROGLET_SHORT_CELLS=1", "-I", rt, "-I", ROOT / "Froglet/Native"]
        if label == "distributed":
            # The library unit supplies its own cell layout, just as in LibBuild.
            extra = ["-I", lib / "src", lib / ".work/sample.o", lib / ".work/sample_lib.o"]
        exe = folder / "check"
        run(clang, "-std=c11", "-O2", "-D_GNU_SOURCE", "-DFROGLET_STANDALONE=1",
            *opts, "check.c", *extra, "-lpthread", "-ldl", "-lm", "-o", exe)
        for size in (16385, 65536, 640000, 8 << 20, 40 << 20):
            for zero in ("0", "1"):
                for shrink in ("0", "1"):
                    run(exe, "large", str(size), zero, shrink)
        run(exe, "prime")
        run(exe, "quota")
        for inject in ("0", "1"):
            run(exe, "refuse", inject)
        for k in range(1, 33):
            run(exe, "inject", str(k))
        if label == "full":
            run(exe, "exhaust")
        if label == "distributed":
            run(exe, "decode")
            print("ok   UTF-8: six system allocation failures and retries on three list layouts", flush=True)
        if label == "workers":
            for _ in range(20):
                run(exe, "workers")
        print(f"ok   {label}: first block up to 40 MiB, zeroing, resize, refused growth, quota and 32 faults", flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("frog", type=Path)
    parser.add_argument("scratch", type=Path)
    parser.add_argument("--sanitize", action="store_true")
    args = parser.parse_args()
    if sys.platform not in ("darwin", "linux") or sys.maxsize < 2**32:
        print("skip native allocator checks: requires a 64-bit Unix small-block target")
    else:
        with tempfile.TemporaryDirectory(dir=args.scratch, prefix="graph-allocator.") as work:
            test(args.frog.resolve(), Path(work).resolve(), args.sanitize)
