"""Count every collector request and entry in each world of a library with real workers.

    GraphChildren.py <frog> <scratch> [--repeat N] [--thread-sanitize]
    GraphChildren.py --self-check        (no compiler: the report checker against altered reports)

Rebuild the distributed adapter (lib/src) with an observer and link it with the
module and bridge objects that frog produced for the same mode. The observer
keeps one ledger per world, on the thread that owns the world:

* a request is a call site reaching the collector, before any filter. Its
  arguments record whether the world was empty, live (roots waiting) or busy;
* an entry is a call of the historical collector itself, before its own early
  returns. A walk is an entry that got past them.

Each worker requests twice as it ends: froglet_collect_cycles, then
froglet_world_close. A join can return between the two, so no counter is read
before the runtime is destroyed, which joins every thread of the library.
"""
import argparse
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile


NODES = 7
LIVES = 3

# The call sites of the audited froglet-rt.c, in order, by enclosing function.
SITES = ("froglet_cycle_candidate", "froglet_collect_cycles", "froglet_gc_collect", "froglet_gc_step",
         "froglet_gc_at_return", "froglet_memory_collect", "froglet_world_safe_point", "froglet_world_trim",
         "froglet_world_close")

SOURCE = """\
class Node {
    var value: Int;
    var next: Any? = null;
    init(value: Int) { this.value = value; }
}
fun plain(n: Int): Int {
    List<Int> values = [];
    for (i in 0..n) { values.add(i); }
    var total = 0;
    for (value in values) { total += value; }
    return total;
}
// The length is only known at run time and the links are dynamic: no static
// proof of this ring. Same answer as plain, only the memory differs.
fun ring(n: Int): Int {
    var first = Node(0);
    var last = first;
    for (i in 1..n) {
        var node = Node(i);
        last.next = node;
        last = node;
    }
    last.next = first;
    return plain(n);
}
fun calm(ready: WorkerChannel<Int>, go: WorkerChannel<Int>): Int {
    ready.sendBlocking(1);
    return plain(go.receiveBlocking());
}
fun looped(ready: WorkerChannel<Int>, go: WorkerChannel<Int>): Int {
    ready.sendBlocking(1);
    return ring(go.receiveBlocking());
}
// Both children are inside their function before either may continue.
fun siblings(n: Int, faulty: Bool): Int {
    var ready = WorkerChannel<Int>(capacity: 2);
    var go = WorkerChannel<Int>(capacity: 2);
    var a = Worker.spawn(calm, ready, go);
    var b = if (faulty) Worker.spawn(looped, ready, go) else Worker.spawn(calm, ready, go);
    var seen = ready.receiveBlocking() + ready.receiveBlocking();
    go.sendBlocking(n);
    go.sendBlocking(n);
    return a.joinBlocking() + b.joinBlocking() + seen - 2;
}
fun relay(n: Int): Int { return Worker.spawn(plain, n).joinBlocking(); }
fun relayRing(n: Int): Int { return Worker.spawn(ring, n).joinBlocking(); }
// The parent's garbage is waiting while its clean child runs and closes.
fun ringRelay(n: Int): Int { return ring(n) + Worker.spawn(plain, n).joinBlocking(); }
fun stuck(ready: WorkerChannel<Int>, never: WorkerChannel<Int>): Int {
    ready.sendBlocking(1);
    return never.receiveBlocking();
}
fun abandon(n: Int): Int {
    var ready = WorkerChannel<Int>(capacity: 1);
    var never = WorkerChannel<Int>(capacity: 1);
    var left = Worker.spawn(stuck, ready, never);
    return n + ready.receiveBlocking() - 1;
}
export fun run(kind: Int, n: Int): Int {
    if (kind == 0) { return siblings(n, false); }
    if (kind == 1) { return siblings(n, true); }
    if (kind == 2) { return Worker.spawn(relay, n).joinBlocking(); }
    if (kind == 3) { return Worker.spawn(relayRing, n).joinBlocking(); }
    if (kind == 4) { return Worker.spawn(ringRelay, n).joinBlocking(); }
    return abandon(n);
}
"""

# Per scenario: its name, then (role, role of the parent, what it leaves behind).
# "open" makes no promise on candidates; the filter must still be exact there.
SCENARIOS = (
    ("independent, clean", (("calm", "home", "clean"), ("calm", "home", "clean"))),
    ("independent, one ring", (("calm", "home", "clean"), ("looped", "home", "ring"))),
    ("chain, clean", (("relay", "home", "clean"), ("plain", "relay", "clean"))),
    ("chain, ring in the child", (("relayRing", "home", "clean"), ("ring", "relayRing", "ring"))),
    ("chain, ring in the parent", (("ringRelay", "home", "ring"), ("plain", "ringRelay", "clean"))),
    ("child blocked at shutdown", (("stuck", "home", "open"),)),
)

HOST = r"""
#include "children.h"
#include <stdio.h>
#include <stdlib.h>
#ifdef GRAPH_OBSERVE
void graph_report(int life);
#else
#define graph_report(life) ((void)0)
#endif
#define CHECK(c) do { if (!(c)) { fprintf(stderr, "line %d: %s\n", __LINE__, #c); _Exit(2); } } while (0)
int main(int argc, char **argv) {
    CHECK(argc == 4);
    int kind = atoi(argv[1]), n = atoi(argv[2]), lives = atoi(argv[3]);
    int64_t sum = (int64_t)n * (n - 1) / 2;
    int64_t want[] = {2 * sum, 2 * sum, sum, sum, 2 * sum, n};
    CHECK(kind >= 0 && kind < 6);
    for (int life = 0; life < lives; ++life) {
        children_runtime *rt = NULL;
        int64_t got = -1;
        CHECK(!children_runtime_create(&rt));
        CHECK(!children_run(rt, kind, n, &got) && got == want[kind]);
        children_runtime_destroy(rt);
        /* Every thread of the library has been joined: only now are the ledgers complete. */
        graph_report(life);
    }
    return 0;
}
"""

FIELDS = ("id parent thread role closed offers candidates empty live busy in_empty in_live in_busy "
          "unannounced walks collections freed dropped left blocks bytes").split()

# Counts are only written by the thread that owns the world, without atomics or
# locks: observing a request neither orders two workers nor mixes their counts.
# Opening and closing a world take the lock, and publish its ledger.
LEDGER = r"""
#include <pthread.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
enum { GRAPH_SITES = 9 };
enum { GRAPH_NONE, GRAPH_EMPTY, GRAPH_LIVE, GRAPH_BUSY, GRAPH_STATES };
typedef struct GraphLedger {
    struct GraphLedger *here;   /* the open worlds of one thread */
    struct GraphLedger *next;   /* every world of this life */
    const void *world;
    unsigned id, parent, thread, closed;
    char role[40];
    int pending;                /* the request whose entry has not been seen */
    unsigned long long offers, candidates, requests[GRAPH_STATES], entries[GRAPH_STATES], walks;
    unsigned long long sites[GRAPH_SITES], balance[6];
} GraphLedger;
static pthread_mutex_t graph_lock = PTHREAD_MUTEX_INITIALIZER;
/* Under the lock. */
static GraphLedger *graph_first, **graph_last = &graph_first;
static unsigned graph_ids, graph_threads, graph_closes, graph_children, graph_peak;
static unsigned long long graph_foreign, graph_null[2];
static _Thread_local GraphLedger *graph_here;
static _Thread_local unsigned graph_thread, graph_thread_parent;
static _Thread_local char graph_thread_role[40];

static GraphLedger *graph_find(const void *world) {
    GraphLedger *at = graph_here;
    while (at && at->world != world) at = at->here;
    return at;
}
/* A world used by another thread than its own, already closed, or missing. */
static void graph_stray(const void *world, int entered) {
    pthread_mutex_lock(&graph_lock);
    if (world) ++graph_foreign;
    else ++graph_null[entered];
    pthread_mutex_unlock(&graph_lock);
}
static unsigned graph_current(const void *world) {
    GraphLedger *at = graph_find(world);
    return at ? at->id : 0;
}
static void graph_adopt(unsigned parent, const char *role) {
    graph_thread_parent = parent;
    snprintf(graph_thread_role, sizeof graph_thread_role, "%s", role);
}
static void graph_open(const void *world) {
    GraphLedger *made = calloc(1, sizeof *made);
    if (!made) abort();
    made->world = world;
    made->parent = graph_thread_parent;
    snprintf(made->role, sizeof made->role, "%s", graph_thread_role[0] ? graph_thread_role : "home");
    pthread_mutex_lock(&graph_lock);
    if (!graph_thread) graph_thread = ++graph_threads;
    made->thread = graph_thread;
    made->id = ++graph_ids;
    if (graph_thread_role[0] && ++graph_children > graph_peak) graph_peak = graph_children;
    *graph_last = made;
    graph_last = &made->next;
    pthread_mutex_unlock(&graph_lock);
    made->here = graph_here;
    graph_here = made;
}
static void graph_offer(const void *world) {
    GraphLedger *at = graph_find(world);
    if (at) ++at->offers;
}
static void graph_candidate(const void *world) {
    GraphLedger *at = graph_find(world);
    if (at) ++at->candidates;
    else graph_stray(world, 0);
}
static void graph_request(const void *world, size_t roots, int busy, int site) {
    GraphLedger *at = graph_find(world);
    if (!at) {
        graph_stray(world, 0);
        return;
    }
    at->pending = busy ? GRAPH_BUSY : roots ? GRAPH_LIVE : GRAPH_EMPTY;
    ++at->requests[at->pending];
    ++at->sites[site];
}
static void graph_entry(const void *world) {
    GraphLedger *at = graph_find(world);
    if (!at) {
        graph_stray(world, 1);
        return;
    }
    /* No announced request: a call site this observer does not know. */
    ++at->entries[at->pending];
    at->pending = GRAPH_NONE;
}
static void graph_walk(const void *world) {
    GraphLedger *at = graph_find(world);
    if (at) ++at->walks;
}
static void graph_close(const void *world, const unsigned long long *balance) {
    GraphLedger **link = &graph_here;
    while (*link && (*link)->world != world) link = &(*link)->here;
    GraphLedger *at = *link;
    if (!at) {
        graph_stray(world, 0);
        return;
    }
    *link = at->here;
    memcpy(at->balance, balance, sizeof at->balance);
    pthread_mutex_lock(&graph_lock);
    at->world = NULL;
    at->closed = ++graph_closes;
    if (strcmp(at->role, "home")) --graph_children;
    pthread_mutex_unlock(&graph_lock);
}
void graph_report(int life) {
    pthread_mutex_lock(&graph_lock);
    printf("life %d\n", life);
    for (GraphLedger *at = graph_first, *next; at; at = next) {
        next = at->next;
        printf("world %u %u %u %s %u", at->id, at->parent, at->thread, at->role, at->closed);
        /* An open world still belongs to its thread: do not read its counts. */
        if (at->closed) {
            printf(" %llu %llu", at->offers, at->candidates);
            for (int i = GRAPH_EMPTY; i < GRAPH_STATES; ++i) printf(" %llu", at->requests[i]);
            for (int i = GRAPH_EMPTY; i < GRAPH_STATES; ++i) printf(" %llu", at->entries[i]);
            printf(" %llu %llu", at->entries[GRAPH_NONE], at->walks);
            for (int i = 0; i < 6; ++i) printf(" %llu", at->balance[i]);
            for (int i = 0; i < GRAPH_SITES; ++i) printf(" %llu", at->sites[i]);
            free(at);
        }
        printf("\n");
    }
    printf("end %u %llu %llu %llu\n", graph_peak, graph_foreign, graph_null[0], graph_null[1]);
    graph_first = NULL;
    graph_last = &graph_first;
    graph_peak = graph_children;
    pthread_mutex_unlock(&graph_lock);
    fflush(stdout);
}
"""

# These read the private world, whose fields are only known inside froglet-rt.c.
HOOKS = r"""
#define GRAPH_REQUEST(w, site) \
    graph_request((w), (w) ? (w)->roots.count : 0, (w) && ((w)->collecting || (w)->releasing), (site))
#define FROGLET_TRACE_COLLECTION_BEGIN(n) graph_walk(world)
#define FROGLET_TRACE_COLLECTION_END() ((void)0)
"""

CLOSE = """
    graph_close(world, (const unsigned long long[]){world->collections, world->cycle_cells_freed,
        world->candidates_dropped, world->roots.count, world->live_blocks, world->bytes});"""


def insert(source, after, snippet):
    if source.count(after) != 1:
        raise AssertionError(("unrecognized runtime", after, source.count(after)))
    return source.replace(after, after + snippet)


def splice(source, include, text):
    if source.count(include) != 1:
        raise AssertionError(("unrecognized adapter", include, source.count(include)))
    return source.replace(include, text)


def mark_sites(runtime):
    """Announce each call in its second argument.

    The first argument selects the adapter's own redirection by name. It has to
    stay as written, or the delivered filter would not be the one observed.
    """
    call = re.compile(r"froglet_collect_some\((world|froglet_world_now), (SIZE_MAX|FROGLET_GC_SLICE)\)")
    function = re.compile(r"(?m)^(?:static|FROGLET_RT_API) [^;{}\n]*?\b(\w+)\([^;{}]*\) \{$")
    found = [function.findall(runtime, 0, m.start())[-1] for m in call.finditer(runtime)]
    # Two more mentions: the declaration and the definition.
    if tuple(found) != SITES or runtime.count("froglet_collect_some(") != len(SITES) + 2:
        raise AssertionError(("review the collector's call sites", found))
    # In auto, the adapter redirects the worker's final call *before*
    # froglet_collect_cycles. Observe that request at its origin in both
    # modes. Counting inside the function would miss the redirected call.
    finish = SITES.index("froglet_collect_cycles")
    site = iter(range(len(SITES)))

    def announce(m):
        index = next(site)
        if index == finish:
            return m[0]
        return f"froglet_collect_some({m[1]}, (GRAPH_REQUEST({m[1]}, {index}), {m[2]}))"

    runtime = call.sub(announce, runtime)
    if runtime.count("froglet_collect_cycles();") != 1:
        raise AssertionError("review the worker's final collection request")
    return insert(runtime, "    froglet_worker_program->release();\n",
                  f"    GRAPH_REQUEST(froglet_world_now, {finish});\n")


def profile(adapter):
    return re.findall(r"#define (\w+) 1\n", re.match(r"(?:#define \w+ 1\n)*", adapter)[0])


def instrument(src):
    runtime = mark_sites((src / "froglet-rt.c").read_text())
    runtime = insert(runtime, "    froglet_world_now = world;\n    froglet_world_load(world);\n",
                     "    graph_open(world);\n")
    runtime = insert(runtime, "FROGLET_RT_API void froglet_cycle_candidate(void *cell, uint8_t type) {",
                     "\n    graph_offer(froglet_world_now);")
    runtime = insert(runtime, "    FROGLET_ON_CANDIDATE();", "\n    graph_candidate(world);")
    runtime = insert(runtime, "static uint64_t froglet_collect_some(FrogletWorld *world, size_t limit) {",
                     "\n    graph_entry(world);")
    runtime = insert(runtime, "    uint64_t alive = world->live_blocks;", CLOSE)
    crew = (src / "fletllvm-lib-workers.h").read_text()
    crew = insert(crew, "    struct FletLibChild *parent;", "\n    unsigned graph_parent;")
    # On the parent's thread, then on the child's before its world opens. The
    # parent may have ended meanwhile: never follow its pointer from here.
    crew = insert(crew, "        child->parent = fletllvm_crew_self;",
                  "\n        child->graph_parent = graph_current(froglet_world_now);")
    crew = insert(crew, "    fletllvm_crew_self = child;",
                  "\n    graph_adopt(child->graph_parent, child->start->entry_name);")
    adapter = (src / "fletllvm-lib.c").read_text()
    adapter = splice(adapter, '#include "fletllvm-lib-workers.h"', crew)
    adapter = splice(adapter, '#include "fletllvm-allocator.h"', (src / "fletllvm-allocator.h").read_text())
    return splice(adapter, '#include "froglet-rt.c"', LEDGER + HOOKS + runtime)


def require(condition, *detail):
    if not condition:
        raise AssertionError(detail)


def parse(text):
    """The lives of a report: each its worlds and the four numbers of its last line."""
    lives, lines = [], text.split("\n")
    require(lines.pop() == "", "truncated report")
    for line in lines:
        word, *rest = line.split(" ")
        if word == "life":
            require(rest == [str(len(lives))] and (not lives or lives[-1][1]), "unexpected life", line)
            lives.append(([], []))
        elif word == "world":
            require(lives and not lives[-1][1], "world outside a life", line)
            require(len(rest) == len(FIELDS) + len(SITES), "world still open or malformed", line)
            values = [v if i == 3 else int(v) for i, v in enumerate(rest)]
            world = dict(zip(FIELDS, values))
            world["sites"] = dict(zip(SITES, values[len(FIELDS):]))
            lives[-1][0].append(world)
        else:
            require(word == "end" and lives and not lives[-1][1] and len(rest) == 4, "malformed report", line)
            lives[-1][1].extend(map(int, rest))
    require(lives and lives[-1][1], "incomplete report")
    return lives


def check(text, kind, mode, threshold, lives=LIVES):
    name, children = SCENARIOS[kind]
    found = parse(text)
    require(len(found) == lives, name, "lives", len(found))
    for worlds, (peak, foreign, null_requests, null_entries) in found:
        by_id = {w["id"]: w for w in worlds}
        home = [w for w in worlds if w["role"] == "home"]
        require(len(by_id) == len(worlds) == len(children) + 1 and len(home) == 1, name, "worlds", worlds)
        home, = home
        # Who opened which world. The pairs are compared as a multiset: two
        # independent children may open and close in any order.
        links = sorted((w["role"], by_id[w["parent"]]["role"] if w["parent"] in by_id else "unknown")
                       for w in worlds if w is not home)
        require(home["parent"] == 0 and links == sorted((r, p) for r, p, _ in children), name, "family", links)
        require(len({w["thread"] for w in worlds}) == len(worlds), name, "two worlds on a thread", worlds)
        require(all(w["closed"] for w in worlds) and len({w["closed"] for w in worlds}) == len(worlds) and
                home["closed"] == max(w["closed"] for w in worlds), name, "closing order", worlds)
        require(peak == len(children), name, "the children did not overlap", peak)
        require(not foreign and not null_requests and not null_entries, name, "request outside its world",
                foreign, null_requests, null_entries)
        content = {r: c for r, _, c in children}
        for w in worlds:
            check_world(w, content.get(w["role"], "clean"), mode, threshold, name)
    return found


def check_world(w, content, mode, threshold, name):
    where = (name, mode, threshold, w)
    sites = w["sites"]
    require(sum(sites.values()) == w["empty"] + w["live"] + w["busy"], "request without a site", where)
    # The fixture never asks for a collection. A worker ends with two requests, the library's own world with one.
    require(sites["froglet_world_close"] == 1 and
            sites["froglet_collect_cycles"] == (w["role"] != "home"), "closing requests", where)
    allowed = {"froglet_world_close", "froglet_collect_cycles"}
    if content == "open":
        allowed.add("froglet_cycle_candidate")
    if content == "ring" and threshold == 1:
        allowed.add("froglet_cycle_candidate")
    require(not any(n for site, n in sites.items() if site not in allowed), "unexpected request", where)
    # The filter: nothing but live requests enter, and every one of them does.
    require(not w["unannounced"], "entry from an unknown call site", where)
    require(w["in_live"] == w["live"], "a request with waiting roots was lost", where)
    if mode == "auto":
        require(not w["in_empty"] and not w["in_busy"], "historical collector entered for nothing", where)
    else:
        require(w["in_empty"] == w["empty"] and w["in_busy"] == w["busy"], "reference requests changed", where)
    require(w["walks"] == w["live"] == w["collections"], "walks and public counter differ", where)
    require(w["walks"] or not w["freed"], "cells freed without a walk", where)
    require(w["offers"] >= w["candidates"], "candidates", where)
    require(not (w["dropped"] or w["left"] or w["blocks"] or w["bytes"]), "world closed with a balance", where)
    if content == "clean":
        require(not (w["candidates"] or w["live"] or w["freed"]), "cyclic work in a clean world", where)
    if content == "ring":
        require(w["candidates"] and w["freed"] == NODES, "the witness no longer leaves its ring to the collector", where)
        if threshold != 1:
            require((w["live"], w["empty"]) == (1, 1), "the first closing request must do all the work", where)


# ---- the checker itself -------------------------------------------------------------------------------------

def model(kind, mode, threshold):
    """The report of a correct run, one row per world."""
    rows = []
    children = SCENARIOS[kind][1]
    ids = {"home": 1}
    for i, (role, parent, content) in enumerate((("home", None, "clean"), *children)):
        ids.setdefault(role, i + 1)
        w = dict.fromkeys(FIELDS, 0)
        sites = dict.fromkeys(SITES, 0)
        sites["froglet_world_close"] = 1
        sites["froglet_collect_cycles"] = int(role != "home")
        w.update(id=i + 1, parent=ids.get(parent, 0), thread=i + 1, role=role,
                 closed=len(children) + 1 if role == "home" else len(children) - i + 1)
        w["empty"] = sum(sites.values())
        if content == "ring":
            if threshold == 1:
                sites["froglet_cycle_candidate"] = w["live"] = 3
            else:
                w["live"], w["empty"] = 1, 1
            w.update(offers=9, candidates=3, freed=NODES)
        w["in_live"] = w["walks"] = w["collections"] = w["live"]
        w["in_empty"] = 0 if mode == "auto" else w["empty"]
        w["sites"] = sites
        rows.append(w)
    return rows


def render(rows, tail=None, lives=1):
    children = len(rows) - 1
    text = ""
    for life in range(lives):
        text += f"life {life}\n"
        for w in rows:
            text += "world " + " ".join(str(w[f]) for f in FIELDS) + " " + \
                " ".join(str(w["sites"][s]) for s in SITES) + "\n"
        text += "end " + " ".join(map(str, tail or (children, 0, 0, 0))) + "\n"
    return text


def rejected(text, *how, **options):
    try:
        check(text, *how, **options)
    except (AssertionError, ValueError):
        return True
    return False


def self_check():
    count = 0

    def refuse(what, text, how):
        nonlocal count
        count += 1
        if not rejected(text, *how, lives=1):
            raise AssertionError(("undetected fault", what, how))

    for kind, (_, children) in enumerate(SCENARIOS):
        for threshold in (1, 4096):
            for mode in ("reference", "auto"):
                how = (kind, mode, threshold)
                good = render(model(*how))
                check(good, *how, lives=1)
                # One counter wrong in one world, up or down.
                for i, row in enumerate(model(*how)):
                    content = "clean" if row["role"] == "home" else children[i - 1][2]
                    names = [f for f in FIELDS if f not in ("id", "thread", "role", "closed", "offers")]
                    if content != "clean":
                        names.remove("candidates")
                    for field in (*names, *SITES):
                        for change in (-1, 1):
                            rows = model(*how)
                            target = rows[i]["sites"] if field in SITES else rows[i]
                            target[field] += change
                            # Down from zero is unsigned in C and could not be printed.
                            if target[field] >= 0:
                                refuse((field, change), render(rows), how)
                faults = {}

                def fault(what):
                    faults[what] = model(*how)
                    return faults[what]

                if mode == "auto":
                    for w in fault("filter removed"):
                        w["in_empty"] = w["empty"]
                else:
                    for w in fault("reference replaced by the filtered runtime"):
                        w["in_empty"] = 0
                for lost in ("froglet_world_close", "froglet_collect_cycles"):
                    w = fault(lost + " lost")[-1]
                    w["sites"][lost] = 0
                    w["empty"] -= 1
                    w["in_empty"] = 0 if mode == "auto" else w["empty"]
                fault("child never closed")[-1]["closed"] = 0
                rows = fault("child outlives the library")
                rows[0]["closed"], rows[-1]["closed"] = rows[-1]["closed"], rows[0]["closed"]
                rows = fault("worlds share a thread")
                rows[-1]["thread"] = rows[0]["thread"]
                fault("missing world").pop()
                rows = fault("duplicate world")
                rows.append(rows[-1])
                if any(c == "ring" for _, _, c in children):
                    ring = 1 + [c for _, _, c in children].index("ring")
                    w = fault("live request filtered out")[ring]
                    w.update(in_live=0, walks=0, collections=0, freed=0, left=1, blocks=NODES, bytes=64 * NODES)
                    w = fault("roots forgotten without a report")[ring]
                    w.update(live=0, in_live=0, walks=0, collections=0, freed=0)
                    rows = fault("ring attributed to another world")
                    other = 3 - ring
                    for f in ("offers", "candidates", "live", "in_live", "walks", "collections", "freed"):
                        rows[ring][f], rows[other][f] = rows[other][f], rows[ring][f]
                for what, rows in faults.items():
                    refuse(what, render(rows, tail=(len(children), 0, 0, 0)), how)
                for tail in ((len(children) - 1, 0, 0, 0), (len(children), 1, 0, 0),
                             (len(children), 0, 1, 0), (len(children), 0, 0, 1)):
                    refuse(("tail", tail), render(model(*how), tail), how)
                for text in ("", good[:-1], good + good, good.replace("end", "world", 1), good.split("end")[0]):
                    refuse("malformed", text, how)
                other = "reference" if mode == "auto" else "auto"
                refuse("wrong mode", good, (kind, other, threshold))
    for a, b in ((0, 1), (1, 0), (2, 3), (3, 2), (3, 4), (4, 3)):
        refuse("wrong witness", render(model(a, "auto", 4096)), (b, "auto", 4096))
    print(f"ok   {count} altered reports rejected", flush=True)


# ---- the real library ---------------------------------------------------------------------------------------

def test(frog, folder, repeat, sanitize):
    from GraphProbe import ROOT
    env = {k: v for k, v in os.environ.items() if not k.startswith(("FROG", "GRAPH_"))}
    env.update(HOME=str(folder), USERPROFILE=str(folder), FROG_REPO_ROOT=str(ROOT), NO_COLOR="1")
    clang = env.get("CLANG", "clang")

    def run(*cmd, timeout=180, **more):
        p = subprocess.run([str(c) for c in cmd], cwd=folder, env=dict(env, **more), capture_output=True,
                           text=True, timeout=timeout)
        require(not p.returncode, cmd, more, p.returncode, p.stdout[-800:], p.stderr[-2500:])
        return p

    (folder / "children.flet").write_text(SOURCE)
    (folder / "host.c").write_text(HOST)
    extra = ["-fsanitize=thread", "-g"] if sanitize else []
    for mode in ("reference", "auto"):
        lib = folder / mode
        run(frog, "build", "--lib", "--name", "children", "--gc", mode, "children.flet", "-o", lib)
        # The mode of the sources must be the mode asked for, or a clean result means nothing.
        have = profile((lib / "src/fletllvm-lib.c").read_text())
        require(have == ([] if mode == "reference" else ["FLETLLVM_NONEMPTY"]), mode, "unexpected runtime profile", have)
        require("std.Worker" in (lib / "src/children.ll").read_text(), "no workers in this module")
        for suffix in ("a", "dylib" if sys.platform == "darwin" else "so"):
            delivered = folder / f"{mode}-{suffix}"
            run(clang, "-std=c11", "-O2", "-I", lib, "host.c", lib / f"libchildren.{suffix}",
                "-Wl,-rpath," + str(lib), "-lm", "-lpthread", "-ldl", "-o", delivered)
            for kind, (name, _) in enumerate(SCENARIOS):
                p = run(delivered, kind, NODES, LIVES, timeout=30, FROGLET_GC_THRESHOLD="1",
                        FROGLET_POOL_CAPACITY="0", FROGLET_LEAK_REPORT="1")
                require(not p.stderr and not p.stdout, mode, suffix, name, p)
            print(f"ok   {mode} .{suffix}: worker results and shutdown", flush=True)
        unit = folder / f"{mode}-observed.c"
        unit.write_text(instrument(lib / "src"))
        exe = folder / f"{mode}-observed"
        run(clang, "-std=c11", "-O1", "-D_GNU_SOURCE", "-DGRAPH_OBSERVE=1",
            "-DFROGLET_STANDALONE=1", "-DFROGLET_RT_WORKERS=1", *extra,
            "-I", lib / "src", "host.c", unit, lib / ".work/children.o", lib / ".work/children_lib.o",
            "-lm", "-lpthread", "-ldl", "-o", exe)
        for threshold in (1, 4096):
            for kind, (name, _) in enumerate(SCENARIOS):
                for turn in range(repeat):
                    p = run(exe, kind, NODES, LIVES, timeout=30, FROGLET_GC_THRESHOLD=str(threshold),
                            FROGLET_POOL_CAPACITY=str(256 * (turn % 2)), FROGLET_LEAK_REPORT="1",
                            TSAN_OPTIONS="halt_on_error=1:exitcode=66")
                    require(not p.stderr, mode, name, p.stderr[:1500])
                    check(p.stdout, kind, mode, threshold)
                    # The real reports, not only the model, must fail under the other mode's rules.
                    require(rejected(p.stdout, kind, "reference" if mode == "auto" else "auto", threshold),
                            "the two runtimes cannot be told apart", mode, name)
                print(f"ok   {mode}, threshold {threshold}: {name}", flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("frog", type=Path, nargs="?")
    parser.add_argument("scratch", type=Path, nargs="?")
    parser.add_argument("--repeat", type=int, default=6)
    parser.add_argument("--thread-sanitize", action="store_true")
    parser.add_argument("--self-check", action="store_true")
    args = parser.parse_args()
    if args.repeat < 1:
        parser.error("--repeat must be positive")
    self_check()
    if not args.self_check:
        if not args.frog or not args.scratch:
            parser.error("a frog and a scratch folder are required")
        if sys.platform not in ("darwin", "linux"):
            print("skip worker worlds: needs POSIX threads and a Unix linker")
        else:
            with tempfile.TemporaryDirectory(dir=args.scratch, prefix="graph-children.") as work:
                test(args.frog.resolve(), Path(work).resolve(), args.repeat, args.thread_sanitize)
