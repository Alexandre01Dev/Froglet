"""End a private C library while real workers and future completions are outstanding.

Run each case with ordinary destruction and with immediate recreation on the
stack of the pressure callback. A new domain must have fresh globals and
working type tables. A timeout is a failure, even for a blocking channel.
"""
import argparse
import os
from pathlib import Path
import subprocess
import sys
import tempfile

from GraphProbe import ROOT


SOURCE = """\
include std.parallel as parallel;
class Item {
    var n: Int;
    init(n: Int) { this.n = n; }
    fun twice(): Int { return this.n * 2; }
}
var told = 0;
fun make(n: Int): Item { return Item(n); }
fun square(n: Int): Int { return n * n; }
fun fail(n: Int): Int { throw Error("Lost", "failed ${n}"); }
fun block(q: WorkerChannel<Int>): Int { return q.receiveBlocking(); }
fun send(q: WorkerChannel<Int>): Int { q.sendBlocking(17); return 42; }
fun nested(q: WorkerChannel<Int>): Int { return Worker.spawn(block, q).joinBlocking(); }
fun abandon(q: WorkerChannel<Int>): Int {
    var child = Worker.spawn(block, q);
    throw Error("Parent", "ended");
}
async fun delayed(n: Int): Int { await sleep(1ms * n); return n; }
async fun read(q: WorkerChannel<Int>): Int { return await q.receive(); }
async fun later(worker: Worker<Int>) { told += await worker.join(); }
async fun pending(q: WorkerChannel<Int>) { told += await q.receive(); }
async fun full(q: WorkerChannel<Int>) { await q.send(37); told += 1; }
async fun refused(sent: Future<Void>): Int {
    try { await sent; return 1000; }
    catch (error: Error) { return if (error.code == "ChannelClosed") 1 else 100; }
}
fun through(q: WorkerChannel<Any>): Future<Void> {
    var child = WorkerChannel<Any>();
    child.sendBlocking(q);
    return q.send(child);
}
async fun closeFull(n: Int): Int {
    var q = WorkerChannel<Any>(capacity: 1);
    q.sendBlocking(n);
    var direct = refused(q.send(q));
    var indirect = refused(through(q));
    List<Future<Int>> sends = [];
    for (i in 0..198) { sends.add(refused(q.send(q))); }
    q.close();
    q.close();
    var total = await direct;
    total += await indirect;
    for (sent in sends) { total += await sent; }
    return (q.receiveBlocking() as Int) + total * 10 + q.size() * 1000;
}
export fun visit(xs: List<Int>): Int { return xs.length; }
export fun fresh(): Int { return Worker.spawn(make, 21).joinBlocking().twice() + told; }
export fun squares(): Int {
    List<Int> values = [];
    for (n in 1..101) { values.add(n); }
    var total = 0;
    for (n in parallel.mapBlocking(values, square, sequential: false)) { total += n; }
    return total;
}
export fun leave(kind: Int): Int {
    var q = WorkerChannel<Int>(capacity: 1);
    if (kind == 0) { return squares(); }
    if (kind == 1) { var w = Worker.spawn(block, q); }
    if (kind == 2) { q.sendBlocking(1); var w = Worker.spawn(send, q); }
    if (kind == 3) { var w = Worker.spawn(read, q); }
    if (kind == 4) { later(Worker.spawn(delayed, 60000)).detach(); }
    if (kind == 5) { pending(q).detach(); }
    if (kind == 6) { q.sendBlocking(1); full(q).detach(); }
    if (kind == 7) { var w = Worker.spawn(fail, 4); while (w.isRunning()) { } }
    if (kind == 8) {
        var w = Worker.spawn(delayed, 2);
        later(w).detach();
        while (w.isRunning()) { }
    }
    if (kind == 9) { var w = Worker.spawn(nested, q); }
    if (kind == 10) { var w = Worker.spawn(abandon, q); while (w.isRunning()) { } }
    if (kind == 11) { for (n in 0..16) { var w = Worker.spawn(square, n); } }
    if (kind == 12) {
        var w = Worker.spawn(send, q);
        var got = Worker.spawn(block, q).joinBlocking();
        return got + w.joinBlocking();
    }
    if (kind == 13) { return Worker.spawn(closeFull, 7).joinBlocking(); }
    return 17;
}
"""

HOST = r'''#include "family.h"
#include <pthread.h>
#include <sched.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>
#ifdef AUDIT_THREADS
int threads_joined(void);
int check_oracle(void);
#endif
#ifdef __APPLE__
#include <mach/mach.h>
#endif

static family_runtime *rt;
static int inside, notified, kind;
static pthread_t caller;
#define CHECK(c) do { if (!(c)) { fprintf(stderr, "case %d inside %d line %d: %s\n", \
    kind, inside, __LINE__, #c); exit(2); } } while (0)
static int threads(void) {
#ifdef __APPLE__
    thread_act_array_t list;
    mach_msg_type_number_t count;
    CHECK(task_threads(mach_task_self(), &list, &count) == KERN_SUCCESS);
    for (unsigned i = 0; i < count; ++i) mach_port_deallocate(mach_task_self(), list[i]);
    vm_deallocate(mach_task_self(), (vm_address_t)list, count * sizeof(*list));
    return (int)count;
#else
    FILE *f = fopen("/proc/self/status", "r");
    int count = 0;
    char line[256];
    CHECK(f);
    while (fgets(line, sizeof line, f))
        if (sscanf(line, "Threads: %d", &count) == 1) break;
    fclose(f);
    CHECK(count > 0);
    return count;
#endif
}
/* A joined thread may be visible briefly in task_threads or /proc. This
 * secondary check is independent of the synchronous join audit below. */
static void check_threads(int before) {
    struct timespec begin, now;
    CHECK(clock_gettime(CLOCK_MONOTONIC, &begin) == 0);
    int after = threads();
    while (after != before) {
        CHECK(clock_gettime(CLOCK_MONOTONIC, &now) == 0);
        if ((now.tv_sec - begin.tv_sec) * 1000000000LL + now.tv_nsec - begin.tv_nsec >= 250000000LL) {
            fprintf(stderr, "thread counts: before %d after %d\n", before, after);
            CHECK(after == before);
        }
        sched_yield();
        after = threads();
    }
}
static void restart(void) {
    family_runtime *old = rt;
    family_runtime_destroy(old);
    CHECK(family_runtime_create(&rt) == FAMILY_OK && rt != old);
    int64_t n = 0;
    CHECK(family_fresh(old, &n) == FAMILY_MISUSE);
    CHECK(family_fresh(rt, &n) == FAMILY_OK && n == 42);
    CHECK(family_squares(rt, &n) == FAMILY_OK && n == 338350);
}
static void pressure(void *context, uint64_t bytes, uint64_t quota) {
    CHECK(pthread_equal(caller, pthread_self()));
    CHECK(context == &notified && ++notified == 1 && bytes <= quota && quota == (64u << 20));
    if (inside) restart();
}
int main(int argc, char **argv) {
#ifdef AUDIT_THREADS
    if (argc == 1) return check_oracle();
#endif
    CHECK(argc == 3);
    caller = pthread_self();
    inside = atoi(argv[1]);
    kind = atoi(argv[2]);
    int64_t *wire = calloc(200001, sizeof *wire);
    CHECK(wire);
    wire[0] = 200000;
    int before = threads();
    for (int pass = 0; pass < 3; ++pass) {
        int64_t n = -1;
        notified = 0;
        CHECK(family_runtime_create(&rt) == FAMILY_OK);
        CHECK(family_leave(rt, kind, &n) == FAMILY_OK);
        CHECK(n == (kind == 0 ? 338350 : kind == 12 ? 59 : kind == 13 ? 2007 : 17));
        FrogletWorldConfig cfg = {.size = sizeof cfg, .quota_bytes = 64u << 20, .pressure_percent = 1};
        CHECK(family_memory_configure(rt, &cfg) == FAMILY_OK);
        CHECK(family_memory_on_pressure(rt, pressure, &notified) == FAMILY_OK);
        CHECK(family_visit_p(rt, (const char *)wire, 200001 * sizeof *wire, &n) == FAMILY_OK);
        CHECK(n == 200000 && notified == 1);
        if (!inside) restart();
        CHECK(family_fresh(rt, &n) == FAMILY_OK && n == 42);
        family_runtime_destroy(rt);
#ifdef AUDIT_THREADS
        CHECK(threads_joined());
#endif
        check_threads(before);
    }
    free(wire);
    return 0;
}
'''

AUDIT = r'''#include <pthread.h>
#include <stdatomic.h>
#include <sched.h>
#include <errno.h>
#include <stdlib.h>
#include <stdio.h>
typedef struct { void *(*run)(void *); void *arg; } Job;
static _Atomic unsigned created, finished, joined, detached;
static void *job(void *data) {
    Job start = *(Job *)data;
    free(data);
    void *result = start.run(start.arg);
    ++finished;
    return result;
}
static int record_start(pthread_t *thread, const pthread_attr_t *attr, void *(*run)(void *), void *arg) {
    Job *start = malloc(sizeof *start);
    if (!start) return ENOMEM;
    *start = (Job){run, arg};
    int rc = pthread_create(thread, attr, job, start);
    if (rc) free(start);
    else ++created;
    return rc;
}
static int record_join(pthread_t thread, void **result) {
    int rc = pthread_join(thread, result);
    if (!rc) ++joined;
    return rc;
}
static int record_detach(pthread_t thread) {
    ++detached;
    return pthread_detach(thread);
}
int threads_joined(void) {
    if (created && created == finished && created == joined && !detached) return 1;
    fprintf(stderr, "threads: %u created, %u returned, %u joined, %u detached\n",
        (unsigned)created, (unsigned)finished, (unsigned)joined, (unsigned)detached);
    return 0;
}
static _Atomic int release_job;
static void *blocked(void *arg) {
    while (!release_job) sched_yield();
    return arg;
}
/* The audit must distinguish a live thread, a joined thread, and a
 * detached thread even after the detached one has returned. */
int check_oracle(void) {
    pthread_t thread;
    if (record_start(&thread, NULL, blocked, NULL)) return 1;
    if (threads_joined()) return 2;
    release_job = 1;
    if (record_join(thread, NULL) || !threads_joined()) return 3;
    if (record_start(&thread, NULL, blocked, NULL) || record_detach(thread)) return 4;
    while (finished != 2) sched_yield();
    return threads_joined() ? 5 : 0;
}
#define pthread_create record_start
#define pthread_join record_join
#define pthread_detach record_detach
#include "fletllvm-lib.c"
'''

RELOAD = r'''#include "family.h"
#include <dlfcn.h>
#include <stdio.h>
#include <stdlib.h>
#define CHECK(c) do { if (!(c)) { fprintf(stderr, "line %d: %s\n", __LINE__, #c); return 1; } } while (0)
#define LOAD(name) __typeof__(&family_##name) name = (__typeof__(&family_##name))dlsym(lib, "family_" #name); CHECK(name)
int main(int argc, char **argv) {
    CHECK(argc == 2);
    for (int kind = 0; kind < 14; ++kind) {
        void *lib = dlopen(argv[1], RTLD_NOW | RTLD_LOCAL);
        CHECK(lib);
        LOAD(runtime_create);
        LOAD(runtime_destroy);
        LOAD(fresh);
        LOAD(leave);
        family_runtime *rt = NULL;
        int64_t n;
        CHECK(!runtime_create(&rt) && !fresh(rt, &n) && n == 42);
        CHECK(!leave(rt, kind, &n));
        runtime_destroy(rt);
        CHECK(!dlclose(lib));
    }
    return 0;
}
'''


def test(frog, folder, sanitize, thread_sanitize):
    env = {k: v for k, v in os.environ.items() if not k.startswith(("FROG", "GRAPH_"))}
    env.update(HOME=str(folder), USERPROFILE=str(folder), FROG_REPO_ROOT=str(ROOT), NO_COLOR="1")

    def run(*cmd, timeout=180, **opts):
        p = subprocess.run(cmd, cwd=folder, env=dict(env, **opts), capture_output=True, timeout=timeout)
        if p.returncode:
            raise AssertionError((cmd, p.returncode, p.stdout[-500:], p.stderr[-2500:]))
        return p

    lib = folder / "lib"
    host = folder / "host"
    (folder / "main.flet").write_text(SOURCE)
    (folder / "host.c").write_text(HOST)
    (folder / "audit.c").write_text(AUDIT)
    (folder / "reload.c").write_text(RELOAD)
    run(frog, "build", "--lib", "--name", "family", "main.flet", "-o", lib)
    src = lib / "src"
    assert (src / "fletllvm-lib-workers.h").read_bytes() == (
        ROOT / "Tools/FletLlvm/runtime/fletllvm-lib-workers.h").read_bytes()
    checks = {"lifetime": []}
    if sanitize:
        checks["lifetime-checked"] = ["-fsanitize=address,undefined", "-fno-sanitize-recover=all"]
    if thread_sanitize:
        checks["lifetime-threads"] = ["-fsanitize=thread"]
    for label, flags in checks.items():
        for workers in (False, True):
            define = ["-DFROGLET_RT_WORKERS=1"] if workers else []
            run(env.get("CLANG", "clang"), "-std=c11", "-O1", "-D_GNU_SOURCE", "-DFROGLET_STANDALONE=1",
                *define, *flags, "-I", src, Path(__file__).with_name("GraphLifetime.c").resolve(),
                "-lm", "-lpthread", "-ldl", "-o", host)
            p = run(host, timeout=30, FROGLET_LEAK_REPORT="1", TSAN_OPTIONS="halt_on_error=1")
            assert not p.stdout and not p.stderr, (label, workers, p.stdout[:400], p.stderr[:1600])
            p = run(host, "last", timeout=10, TSAN_OPTIONS="halt_on_error=1")
            assert not p.stdout and not p.stderr, (label, p)
            if not workers:
                p = run(host, "shared", timeout=10, TSAN_OPTIONS="halt_on_error=1")
                assert not p.stdout and not p.stderr, (label, p)
            if label == "lifetime":
                for misuse in ("thread", "expired"):
                    p = subprocess.run([host, misuse], cwd=folder, env=env, capture_output=True, timeout=10)
                    assert p.returncode == 82 and b"FLET3108:" in p.stderr, (misuse, p)
            print(f"ok   {label}, workers={workers}: callbacks, destructors, concurrent views", flush=True)
    targets = {"static": [lib / "libfamily.a"],
               "shared": [lib / ("libfamily.dylib" if sys.platform == "darwin" else "libfamily.so")]}
    targets["audit"] = ["-DFROGLET_RT_WORKERS=1", "-DFROGLET_STANDALONE=1", "-DAUDIT_THREADS",
                        "-I", src, "audit.c", lib / ".work/family.o", lib / ".work/family_lib.o"]
    if sanitize:
        targets["checked"] = [*targets["audit"], "-fsanitize=address,undefined", "-fno-sanitize-recover=all"]
    for label, inputs in targets.items():
        run(env.get("CLANG", "clang"), "-std=c11", "-D_GNU_SOURCE", "-O2", "-I", lib, "host.c", *inputs,
            "-lm", "-lpthread", "-ldl", "-Wl,-rpath," + str(lib), "-o", host)
        if label == "audit":
            p = run(host, timeout=10)
            assert not p.stdout and p.stderr == (
                b"threads: 1 created, 0 returned, 0 joined, 0 detached\n"
                b"threads: 2 created, 2 returned, 1 joined, 1 detached\n"), p
        for kind in range(14):
            for inside in ("0", "1"):
                p = run(host, inside, str(kind), timeout=15, FROGLET_LEAK_REPORT="1")
                assert not p.stdout and not p.stderr, (label, kind, inside, p.stdout[:400], p.stderr[:1600])
        print(f"ok   {label}: 14 worker scenarios, ordinary and reentrant restart, three lives each", flush=True)
    # A successful dlclose can leave the image mapped, e.g. with Apple
    # thread-local storage. Check the host protocol, not physical unmapping.
    run(env.get("CLANG", "clang"), "-std=c11", "-O2", "-I", lib, "reload.c", "-ldl", "-o", host)
    p = run(host, targets["shared"][0], timeout=30, FROGLET_LEAK_REPORT="1")
    assert not p.stdout and not p.stderr, p
    print("ok   14 open / start / destroy / dlclose sequences")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("frog", type=Path)
    parser.add_argument("scratch", type=Path)
    parser.add_argument("--sanitize", action="store_true")
    parser.add_argument("--thread-sanitize", action="store_true")
    args = parser.parse_args()
    if sys.platform not in ("darwin", "linux"):
        print("skip worker checks: needs Darwin or Linux thread accounting")
    else:
        with tempfile.TemporaryDirectory(dir=args.scratch, prefix="graph-workers.") as work:
            test(args.frog.resolve(), Path(work).resolve(), args.sanitize, args.thread_sanitize)
