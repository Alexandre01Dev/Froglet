"""Re-link already generated standalone objects with a diagnostic runtime.

Only for single-threaded fixtures with no explicit collection or lasting
allocations. Never insert an observer into the source program: it would
disable the very transformation being tested. A reference execution must
trip the existing runtime collection hook, validating the instrumentation.
"""
import os
from pathlib import Path
import re
import subprocess


ROOT = Path(__file__).resolve().parents[3]
DEFER = "-DFROGLET_GC_RESERVE_ENTRIES=((world->quota||world->fail_at||world->fail_one_in||world->collecting)?1024u:0u)"


def linked_runtime(response):
    runtime, = (Path(s.strip('"')) for s in response.read_text().splitlines()
                if Path(s.strip('"')).name.startswith("froglet-rt-"))
    return runtime


def deferred(response):
    runtime = linked_runtime(response)
    stamp = Path(str(runtime) + ".key").read_text()
    lines = [line for line in stamp.splitlines() if " -c " in line and
             ("fletllvm-froglet-rt.c" in line or "fletllvm-graph-world.c" in line)]
    command, = lines
    if ("fletllvm-graph-world.c" in command) != ("-DFLETLLVM_GRAPH_WORLD=1" in command):
        raise AssertionError(("unknown graph domain adapter", command))
    if "FROGLET_GC_RESERVE_ENTRIES" in command and DEFER not in command:
        raise AssertionError(("unknown reserve policy", command))
    return DEFER in command


HOOK = r"""
void graph_collection_started(void);
#define FROGLET_TRACE_COLLECTION_BEGIN(n) graph_collection_started()
#define FROGLET_TRACE_COLLECTION_END() ((void)0)
"""
METER = r"""
#include <stdio.h>
#include <stdlib.h>
#include "fletllvm-full-rt.h"
#include "froglet-rt-mem.h"

static const char *phase = "initialization";
static int report, reference;
static uint64_t interventions;
void graph_visit(int32_t site) {
    fprintf(stderr, "visit %d\n", (int)site);
    if (site <= 0) {
        fflush(stderr);
        _Exit(85);
    }
}
void graph_collection_started(void) {
    ++interventions;
    if (reference) return;
    fprintf(stderr, "legacy collection during %s\n", phase);
    fflush(stderr);
    _Exit(83);
}
static void snapshot(const char *point) {
    FrogletMemoryStats s = { .size = sizeof s };
    if (!froglet_world_stats(froglet_world_current(), &s)) exit(84);
    fprintf(stderr, "%s", point);
    uint64_t row[] = {s.collections, froglet_cycle_candidates, froglet_cycle_root_count,
        s.candidates_dropped, froglet_live_cells, s.live_blocks, s.bytes, s.peak_bytes,
        s.allocations, s.cycle_cells_freed};
    for (size_t i = 0; i < sizeof row / sizeof *row; ++i)
        fprintf(stderr, " %llu", (unsigned long long)row[i]);
    if (report)
        fprintf(stderr, " %llu %llu %llu", (unsigned long long)s.pooled_cells,
            (unsigned long long)s.collector_bytes, (unsigned long long)interventions);
    fputc('\n', stderr);
}
int32_t graph_main(FletLlvmModule *module, FrogletStatus *status) {
    report = getenv("GRAPH_EXIT_REPORT") != NULL;
    reference = report && getenv("GRAPH_REFERENCE") != NULL;
    snapshot("before");
    phase = "program";
    int32_t result = fletllvm_program_main(module, status);
    snapshot("returned");
    if (getenv("GRAPH_STOP_BEFORE_SETTLE")) {
        fflush(NULL);
        _Exit(86);
    }
    phase = "post-return";
    return result;
}
void graph_settle(FrogletStatus *status) {
    phase = "settling";
    froglet_futures_settle(status);
    snapshot("settled");
    phase = "shutdown";
}
/* The counted executable releases globals and constants before this call.
   Record both sides so a final collection cannot hide retained cycles. */
void graph_cleanup(void) {
    if (report) snapshot("unrooted");
    froglet_collect_cycles();
    if (report) snapshot("finished");
}
"""


class GraphProbe:
    def __init__(self, scratch):
        self.path = scratch / "graph-probe"
        self.path.mkdir()
        rt = ROOT / "Froglet/Native"
        full = ROOT / "Tools/FletLlvm/runtime"
        self.clang = os.environ.get("CLANG", "clang")
        flags = [self.clang, "-std=c11", "-O2", "-D_GNU_SOURCE", "-DFROGLET_STANDALONE=1",
                 "-DFROGLET_SHORT_CELLS=1", "-DFROGLET_TRACK_ALLOCATIONS", "-I", rt, "-I", full]
        hook = self.path / "trace.h"
        hook.write_text(HOOK)
        self.capacity = {}
        world = full / "fletllvm-graph-world.c"
        self.runtime_flags = [*flags, "-include", hook, "-c", world]
        meter = self.path / "meter.c"
        meter.write_text(METER)
        self.objects = []
        for src, options in [(world, ["-include", hook]),
                             (full / "fletllvm-full-rt.c", ["-Dfletllvm_program_main=graph_main",
                                                           "-Dfroglet_collect_cycles=graph_cleanup",
                                                           "-Dfroglet_futures_settle=graph_settle"]),
                             (meter, [])]:
            obj = self.path / (src.stem + ".o")
            subprocess.run([*flags, *options, "-c", src, "-o", obj], check=True, timeout=120)
            self.objects.append(obj)
        self.capacity[False] = self.objects[0]

    def link(self, code, optimize="-O2"):
        exe = self.path / "meter"
        if not code or not all(p.is_file() for p in code):
            raise AssertionError(("missing native code", code))
        subprocess.run([self.clang, optimize, "-Wno-override-module", *code, *self.objects, "-lm", "-o", exe],
                       check=True, timeout=300)
        return exe

    def inspect(self, label, units, want, env, control=0, visits=0):
        # Match the runtime variant that was actually linked, including on cache hits.
        lazy = deferred(units[0].with_name("link.rsp"))
        if lazy != (not control and os.name != "nt"):
            raise AssertionError((label, "unexpected GC buffer policy", lazy))
        if lazy not in self.capacity:
            obj = self.path / "deferred.o"
            subprocess.run([*self.runtime_flags, DEFER, "-o", obj], check=True, timeout=120)
            self.capacity[lazy] = obj
        self.objects[0] = self.capacity[lazy]
        code = [p.with_suffix(".o") for p in units]
        exe = self.link(code)
        options = dict(env, FROGLET_GC_THRESHOLD="1", FROGLET_GC_IDLE_ONLY="0", FROGLET_POOL_CAPACITY="0")
        for key in ("GRAPH_STOP_BEFORE_SETTLE", "GRAPH_EXIT_REPORT", "GRAPH_REFERENCE"):
            options.pop(key, None)
        p = subprocess.run([exe], capture_output=True, timeout=60, env=options)
        (self.path / (label + ".log")).write_bytes(p.stderr)
        if control:
            if p.returncode != 83 or b"legacy collection during program\n" not in p.stderr:
                raise AssertionError((label, "reference must trip the hook during the program", p))
            idle = dict(options, FROGLET_GC_THRESHOLD="100000000", FROGLET_GC_IDLE_ONLY="1",
                        GRAPH_STOP_BEFORE_SETTLE="1")
            run = subprocess.run([exe], capture_output=True, timeout=60, env=idle)
            (self.path / (label + ".idle")).write_bytes(run.stderr)
            match = re.search(rb"^returned 0 (\d+) (\d+) 0 ", run.stderr, re.M)
            if (run.returncode != 86 or run.stdout != want or not match or
                    min(map(int, match.groups())) < control):
                raise AssertionError((label, "missing reference candidates", control, run))
            print(f"ok   {label}: first collection intercepted; {int(match[1])} candidates before cleanup",
                  flush=True)
            self.exit_report(exe, label, want, options, True)
            return
        before, after = validate(p, label, want, 0)
        print(f"ok   {label}: collections=0 candidates=0 pending=0 lost=0 live={before[4]}->{after[4]}"
              f" blocks={before[5]}->{after[5]} bytes={before[6]}->{after[6]} peak={after[7]}"
              f" allocations={after[8] - before[8]}", flush=True)
        if visits:
            self.exit_report(exe, label, want, options, False)
            self.activation(label, units, want, options, visits)

    def exit_report(self, exe, label, want, options, reference):
        # Two independent processes with the normal GC policy. With the
        # pool on, reserved blocks are not necessarily live guest cells.
        env = {k: v for k, v in options.items() if not k.startswith(("FROGLET_", "GRAPH_"))}
        env["GRAPH_EXIT_REPORT"] = "1"
        if reference:
            env["GRAPH_REFERENCE"] = "1"
        for setting in ("default", "unpooled"):
            if setting == "unpooled":
                env["FROGLET_POOL_CAPACITY"] = "0"
            run = subprocess.run([exe], capture_output=True, timeout=60, env=env)
            (self.path / f"{label}.{setting}").write_bytes(run.stderr)
            rows = exit_rows(run, want, reference, setting == "unpooled")
            start, returned, _, released, final = rows
            expected = 28672 if reference or os.name == "nt" else 0
            if start[11] != expected or (not reference and any(r[11] != expected for r in rows)):
                raise AssertionError((label, "unexpected collector storage", rows))
            print(f"ok   {label} {setting}: program allocations={returned[8] - start[8]}"
                  f" peak={final[7]} collections={returned[0]}+{final[0] - returned[0]}"
                  f" live at return={returned[4]} after release={released[4]} final={final[4]}"
                  f" final blocks={final[5]} bytes={final[6]} pooled={final[10]}"
                  f" collector bytes={final[11]}", flush=True)

    def activation(self, label, units, want, env, count):
        # A separate diagnostic build. No changes to the objects, cached IR,
        # source, or executable used by the uninstrumented run.
        code = []
        seen = 0
        for path in sorted(units):
            ir = path.read_text()
            if "label %unlimited" not in ir and "@flcall_.ordinary." not in ir:
                code.append(path if path.name == "module.ll" else path.with_suffix(".o"))
                continue

            def stamp(match):
                nonlocal seen
                body = match[0]
                if "label %unlimited" in body:
                    seen += 1
                    for block, site in (("limited", -seen), ("unlimited", seen)):
                        mark = f"\n{block}:\n"
                        if body.count(mark) != 1:
                            raise AssertionError((path, block, body[:300]))
                        body = body.replace(mark, mark + f"  call void @graph_visit(i32 {site})\n")
                if "@flcall_.ordinary." in body.splitlines()[0]:
                    if "\nentry:\n" not in body:
                        raise AssertionError(("ordinary entry", path))
                    body = body.replace("\nentry:\n", "\nentry:\n  call void @graph_visit(i32 0)\n", 1)
                return body

            original = ir
            ir = re.sub(r"^define [^\n]*@flcall_[^\n]*\n.*?^}", stamp, ir, flags=re.M | re.S)
            if re.sub(r"^  call void @graph_visit\(i32 -?\d+\)\n", "", ir, flags=re.M) != original:
                raise AssertionError((path, "instrumentation changed the original IR"))
            copy = self.path / path.name
            copy.write_text(ir + "\ndeclare void @graph_visit(i32)\n")
            code.append(copy)
        if seen != count or count <= 0:
            raise AssertionError((label, "probe site count", seen, count))
        exe = self.link(code, "-O0")
        hit = subprocess.run([exe], capture_output=True, timeout=60, env=env)
        (self.path / (label + ".visits")).write_bytes(hit.stderr)
        validate(hit, label, want, count)
        # With a quota, the same binary must take the fallback immediately.
        limited = subprocess.run([exe], capture_output=True, timeout=60,
                                 env=dict(env, FROGLET_MEMORY_QUOTA="1073741824"))
        if limited.returncode != 85 or not re.search(rb"^visit -[1-9]\d*$", limited.stderr, re.M):
            raise AssertionError((label, "missing quota control", limited.returncode, limited.stderr[:400]))
        print(f"ok   {label}: {count}/{count} distinct projections executed once; quota control intercepted",
              flush=True)


def exit_rows(run, want, reference, unpooled, *, allow_allocations=False):
    lines = run.stderr.splitlines()
    phases = [b"before", b"returned", b"settled", b"unrooted", b"finished"]
    if (run.returncode or run.stdout != want or [line.split()[:1] for line in lines] != [[s] for s in phases] or
            not all(re.fullmatch(rb"[a-z]+(?: [0-9]+){13}", line) for line in lines)):
        raise AssertionError(("incomplete exit report", run.returncode, run.stderr[:500]))
    rows = [[int(x) for x in line.split()[1:]] for line in lines]
    for row in rows:
        if (row[0] != row[12] or row[3] or row[7] < row[6] or row[10] > row[5] or
                row[2] > row[1] or (unpooled and row[10])):
            raise AssertionError(("invalid accounting", rows))
        if not reference and (any(row[:3]) or row[9] or (not allow_allocations and row[8] != rows[0][8])):
            raise AssertionError(("unexpected collection, candidate or allocation", rows))
    for row in rows[4 if reference else 3:]:
        if row[2] or row[4] or row[5] != row[10] or (unpooled and row[6]):
            raise AssertionError(("retained guest storage", rows))
    for old, new in zip(rows, rows[1:]):
        if any(new[i] < old[i] for i in (0, 1, 7, 8, 9)):
            raise AssertionError(("counter decreased", old, new))
    if not reference and (rows[-2] != rows[-1] or any(row[11] != rows[0][11] for row in rows)):
        raise AssertionError(("unexpected GC working memory or cleanup", rows))
    if reference and not rows[-1][0]:
        raise AssertionError(("missing reference collection", rows))
    return rows


def validate(p, label, want, visits):
    if p.returncode or p.stdout != want or b"legacy collection" in p.stderr:
        raise AssertionError((label, p.returncode, p.stdout[:120], p.stderr[:500]))
    rows = p.stderr.splitlines()
    if (len(rows) != visits + 3 or not rows[0].startswith(b"before ") or
            not rows[-2].startswith(b"returned ") or not rows[-1].startswith(b"settled ")):
        raise AssertionError((label, "missing or extra rows", len(rows), rows[:3]))
    if (not all(re.fullmatch(rb"visit [1-9]\d*", row) for row in rows[1:-2]) or
            sorted(int(row[6:]) for row in rows[1:-2]) != list(range(1, visits + 1))):
        raise AssertionError((label, "missing, repeated or unexpected path", rows[1:4]))
    before, returned, after = ([int(x) for x in row.split()[1:]] for row in (rows[0], rows[-2], rows[-1]))
    for row in (before, returned, after):
        if (len(row) != 10 or any(row[:4]) or before[4:7] != row[4:7] or row[9] or row[8] != before[8]):
            raise AssertionError((label, "collection, candidate or unexpected allocation", before, row))
    return before, after


def test_meter():
    start = b"before 0 0 0 0 9 9 288 288 9 0\n"
    end = b"returned 0 0 0 0 9 9 288 288 9 0\n"
    settled = end.replace(b"returned", b"settled")
    ok = start + b"visit 2\nvisit 1\n" + end + settled
    def run(log):
        return validate(subprocess.CompletedProcess([], 0, b"", log), "self-test", b"", 2)
    run(ok)
    faults = [ok.replace(b"visit 1\n", b""), ok.replace(b"visit 1", b"visit 2"),
              ok.replace(b"visit 1", b"visit -1"), ok.replace(start, b""), ok.replace(end, b""),
              ok.replace(settled, b"")]
    for field in (1, 2, 3, 4, 5, 6, 7, 9, 10):
        row = end.split()
        row[field] = str(int(row[field]) + 1).encode()
        faults.append(ok.replace(end, b" ".join(row) + b"\n"))
        row[0] = b"settled"
        faults.append(ok.replace(settled, b" ".join(row) + b"\n"))
    for fault in faults:
        try:
            run(fault)
        except AssertionError:
            continue
        raise AssertionError(("undetected meter fault", fault))
    print(f"ok   {len(faults)} invalid meter reports rejected")
    # A clean last row alone is insufficient: exercise the accounting
    # immediately before the diagnostic runtime's forced cleanup too.
    final = b"finished 0 0 0 0 0 0 0 288 9 0 0 28672 0\n"
    released = final.replace(b"finished", b"unrooted")
    ledger = (start + end + settled).replace(b"\n", b" 0 28672 0\n") + released + final
    def report(text, reference=False):
        return exit_rows(subprocess.CompletedProcess([], 0, b"", text), b"", reference, True)
    report(ledger)
    faults = [(ledger, True), (ledger.replace(released, b""), False), (ledger.replace(final, b""), False)]
    for point in (released, final):
        for field in range(1, 14):
            bits = point.split()
            bits[field] = str(int(bits[field]) + 1).encode()
            faults.append((ledger.replace(point, b" ".join(bits) + b"\n"), False))
    for text, reference in faults:
        try:
            report(text, reference)
        except AssertionError:
            continue
        raise AssertionError(("undetected exit accounting fault", text))
    print(f"ok   {len(faults)} invalid exit reports rejected")


def linked_units(response):
    """Only accept the two standalone runtime objects and retained units."""
    objects = [Path(row.strip('"')) for row in response.read_text().splitlines()]
    units = []
    runtimes = []
    for obj in objects:
        if not obj.is_file() or obj.suffix != ".o":
            raise AssertionError(("missing object", obj))
        if obj.name.startswith("unit_") and obj.parent == response.parent:
            units.append(obj.with_suffix(".ll"))
        else:
            match = re.fullmatch(r"(froglet-rt|fletllvm-full-rt)-[0-9a-f]+\.o", obj.name)
            if not match:
                raise AssertionError(("unexpected object", obj))
            runtimes.append(match[1])
    if (not units or len(set(units)) != len(units) or
            sorted(runtimes) != ["fletllvm-full-rt", "froglet-rt"]):
        raise AssertionError(("incomplete standalone link", response))
    return units


def verify_guards(units, count):
    """Every guarded function has a real fallback, with a delegated status."""
    bodies = []
    for path in units:
        ir = path.read_text()
        for body in re.findall(r"^define [^\n]*@flcall_[^\n]*\n(.*?)^}", ir, re.S | re.M):
            if "label %unlimited" in body:
                bodies.append(body)
    if len(bodies) != count:
        raise AssertionError(("guard count", len(bodies), count))
    for body in bodies:
        if not re.search(r"call [^\n]*@flcall_\.limited\.[^\n]+\n  ret [^\n]*, !either !2\n", body):
            raise AssertionError(("missing propagated status", body[:1500]))


if __name__ == "__main__":
    test_meter()
