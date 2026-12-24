/*
 * froglet-rt-mem.h — where a Froglet world's memory comes from, what it may cost, and how a host reads it.
 *
 * A *world* is one running Froglet program, one library built by `frog build --lib` (its runtime, from create to
 * destroy), or one worker thread. Every allocation the runtime makes for Froglet values — cells, strings, the storage
 * of lists and maps — goes through froglet_mem_alloc and its siblings below, never straight to malloc, and is charged
 * to the current world:
 *
 *   - its heap: with FROGLET_MIMALLOC, a mimalloc heap of its own (ThirdParty/mimalloc), so closing the world gives
 *     every block back at once, whatever a leak left; without it, the C library's malloc;
 *   - its counters: bytes held, peak, blocks taken, refusals. Kept on every build, because a host that budgets
 *     memory (FrogLight's budget, the engine's black box) reads them while the program runs: an addition and a
 *     comparison per allocation, next to an allocator call that costs a hundred times that;
 *   - its limits, all off unless asked for (0 or unset means off): a quota with a pressure mark below it, injected
 *     failures for testing, and a fuel budget per tick (froglet-rt.c, "the simulated machine").
 *
 * What crosses to the host stays on the C library's malloc: a library's runtime struct, its handles, its error
 * messages and the UTF-8 it hands out (froglet-rt-lib.h), and the C strings an extern receives. The host frees
 * those, possibly after the world is gone, so they must not live in its heap.
 *
 * Settings, from strongest to weakest: what the host passes to froglet_world_open (or a library's
 * <lib>_memory_configure), then the environment (FROGLET_MEMORY_QUOTA, FROGLET_GC_THRESHOLD, ... — the list is in
 * Docs/froglet/memory.md), then a device profile (FROGLET_DEVICE_PROFILE=phone-low), then the defaults.
 */

#ifndef FROGLET_RT_MEM_H
#define FROGLET_RT_MEM_H

/* ---- what a host reads ---------------------------------------------------------------------------------- */

/* A library's public header declares the same two structs, under the same guard (FletCLibrary.cs). */
#ifndef FROGLET_MEMORY_TYPES
#define FROGLET_MEMORY_TYPES 1

/*
 * One reading of a world. Versioned by size: the caller sets `size` to sizeof the struct it was compiled with, and
 * only that many bytes are written, so a host built against an older runtime keeps working. Fields are only ever
 * added at the end.
 */
typedef struct FrogletMemoryStats {
    uint32_t size;
    /* 1 when the world's heap is a mimalloc heap, 0 for the C library's malloc. */
    uint32_t allocator;
    /* Bytes the world holds now: the usable size of every live block, pooled cells included. */
    uint64_t bytes;
    uint64_t peak_bytes;
    /* Blocks taken since the world opened, and blocks alive now. */
    uint64_t allocations;
    uint64_t live_blocks;
    /* Allocations refused: over the quota, injected, or refused by the system. */
    uint64_t failed_allocations;
    /* The quota in bytes, 0 for none, and how many times the pressure mark was crossed upwards. */
    uint64_t quota_bytes;
    uint64_t pressure_events;
    /* The cycle collector's own memory (root buffer and marking stack), outside the quota. */
    uint64_t collector_bytes;
    uint64_t collections;
    /* Cells freed by the collector, and candidates it could not remember (the system refused its buffer room). */
    uint64_t cycle_cells_freed;
    uint64_t candidates_dropped;
    /* Cells waiting in the pool, ready for reuse (their bytes are in `bytes`). */
    uint64_t pooled_cells;
    /* Fuel: per tick (0 for none), spent in the current or last tick, and ticks interrupted for running out. */
    uint64_t fuel_per_tick;
    uint64_t fuel_spent;
    uint64_t fuel_exhausted;
    /* With mimalloc, the bytes of the pages the world's heap holds: its live blocks and the free space inside those
     * pages (fragmentation), walked page by page when read. Pages the heap gave back to its arena but that mimalloc
     * has not yet returned to the system are not in it (they belong to the process's arena, not to one world);
     * trimming returns them (froglet_world_trim, and the automatic trim below). 0 on malloc. */
    uint64_t heap_committed_bytes;
    /* Trims done, automatic or asked for, and the bytes freed since the last one. */
    uint64_t trims;
    uint64_t freed_since_trim;
} FrogletMemoryStats;

/*
 * What a host may set when it opens a world. Every field at 0 means "not set here": the environment, then the
 * device profile, then the default decide. `size` is sizeof the struct the caller knows.
 */
typedef struct FrogletWorldConfig {
    uint32_t size;
    /* How full the quota may get before the pressure event, in percent (default 80). */
    uint32_t pressure_percent;
    /* Bytes the world may hold; past it an allocation fails with FROGLET_OUT_OF_MEMORY. */
    uint64_t quota_bytes;
    /* Candidates the collector buffers before it runs (default FROGLET_CYCLE_THRESHOLD). */
    uint64_t gc_threshold;
    /* Cells each size class of the pool keeps for reuse (default FROGLET_POOL_CAPACITY). */
    uint64_t pool_capacity;
    /* Fault injection: the N-th allocation fails (1 is the first), and/or one in `fail_one_in` fails at random,
     * drawn from `fail_seed`. */
    uint64_t fail_at;
    uint64_t fail_one_in;
    uint64_t fail_seed;
    /* Fuel per tick: function entries and loop back edges, counted as the IL tier's Safe budget counts them. */
    uint64_t fuel_per_tick;
    /* A simulated slower machine: each tick's fuel spent is followed by a pause, this many percent of the tick's
     * own time (100 doubles it). */
    uint64_t slowdown_percent;
    /* A device profile's name ("phone-low", "phone", "desktop"), or NULL. */
    const char *profile;
    /* When the cycles left by a call are collected as it returns (an entry point; a library's exported call when it is
     * worth it, froglet_gc_after_call): all of them (0, the default), or for at most this many nanoseconds, the rest
     * waiting for the next return or for the host's froglet_gc_step (a frame's end). */
    uint64_t gc_budget_ns;
    /* Not at all when a call returns (1): only when the buffer reaches the threshold, and when the host collects
     * while the program is idle (froglet_gc_step, <lib>_memory_collect). */
    uint64_t gc_idle_only;
    /* Once this many bytes were freed since the last trim, the next safe point gives the free pages back to the
     * system (mimalloc's heap collection; malloc_trim on glibc): what keeps a world that went idle from holding the
     * memory its last burst used. Default 1 MiB; 0 in the environment or UINT64_MAX through configure turn it off. */
    uint64_t trim_threshold_bytes;
} FrogletWorldConfig;
#endif

typedef struct FrogletWorld FrogletWorld;

/* Called at a safe point after the world crossed its pressure mark: a library's call returned, the program
 * collected. `bytes` and `quota` say how full it is. */
typedef void (*FrogletPressureHandler)(void *context, uint64_t bytes, uint64_t quota);

/* ---- the world ------------------------------------------------------------------------------------------ */

/*
 * For example, a host that gives a script 4 MiB, is told past half of it, and reads what the script holds:
 *
 *     FrogletWorldConfig config = { .size = sizeof config, .quota_bytes = 4u << 20, .pressure_percent = 50 };
 *     FrogletWorld *world = froglet_world_open(&config);
 *     froglet_world_set_pressure_handler(world, drop_caches, NULL);  // called once past 2 MiB, at a safe point
 *     ... run the script ...
 *     FrogletMemoryStats stats = { .size = sizeof stats };
 *     froglet_world_stats(world, &stats);       // stats.bytes: held now; stats.pressure_events: 1
 *     froglet_world_close(world, NULL, NULL);   // 0: nothing was left alive
 */

/* Opens a world and makes it the current one (of this thread, with FROGLET_RT_WORKERS). NULL when the system has
 * no memory for its bookkeeping; `config` may be NULL. */
FROGLET_RT_API FrogletWorld *froglet_world_open(const FrogletWorldConfig *config);
/* The current world, opened with the defaults the first time something allocates if no host opened one. */
FROGLET_RT_API FrogletWorld *froglet_world_current(void);
/* Makes `world` current; returns the one that was. */
FROGLET_RT_API FrogletWorld *froglet_world_enter(FrogletWorld *world);
/*
 * Closes a world: the collector runs, the pool is drained, what is still alive is reported as a leak (when
 * `leak_report` is not NULL, as text: one "<count> <type>" line per type with FROGLET_TRACK_ALLOCATIONS, a total
 * otherwise), and with mimalloc the heap is destroyed whole. Returns the number of blocks still alive before that.
 */
FROGLET_RT_API uint64_t froglet_world_close(FrogletWorld *world, void (*leak_report)(void *context, const char *line),
    void *context);
/* On the world's own thread (its counters are plain integers, not atomics): a host that reads them from elsewhere
 * reads them at a safe point and posts them on. */
FROGLET_RT_API bool froglet_world_stats(const FrogletWorld *world, FrogletMemoryStats *stats);
/* Changes the settings of a live world. Fields at 0 are left as they are; ~0 sets one to "off". */
FROGLET_RT_API void froglet_world_configure(FrogletWorld *world, const FrogletWorldConfig *config);
/*
 * Gives memory back, cheapest first, until `max_bytes` came back (0: everything it can): the pool's cells, then the
 * cycles (a full collection), then — with mimalloc — the heap's free pages to the system. Returns the bytes the world
 * holds less (pages returned to the system are not in that figure: they were already counted free). On the world's
 * thread, between calls, as a host's memory governor's releaser. For example, after a level of 1 000 two-object
 * cycles in a world that collects only when idle: froglet_world_trim(world, 1) stops at the pool, which gives more
 * than a byte, and leaves the cycles (stats.collections unchanged); froglet_world_trim(world, 0) then collects them.
 * Each call counts one trim (stats.trims).
 */
FROGLET_RT_API uint64_t froglet_world_trim(FrogletWorld *world, uint64_t max_bytes);
FROGLET_RT_API void froglet_world_set_pressure_handler(FrogletWorld *world, FrogletPressureHandler handler,
    void *context);
/* Delivers a pending pressure event, and runs the collector when its policy asks: a library calls it after each
 * exported call, a program at its end and whenever Memory.collect() runs. */
FROGLET_RT_API void froglet_world_safe_point(void);

/* A program's last call before its process ends: the world its thread opened is left as it is. */
FROGLET_RT_API void froglet_process_ends(void);
/* The collector's threshold of a world to which neither its host nor FROGLET_GC_THRESHOLD gives one; 0: adaptive. */
extern int64_t froglet_default_gc_threshold;

/* ---- allocating ----------------------------------------------------------------------------------------- */

/* NULL when the world's quota, an injected fault or the system refuses; the caller reports FROGLET_OUT_OF_MEMORY. */
FROGLET_RT_API void *froglet_mem_alloc(size_t size);
FROGLET_RT_API void *froglet_mem_calloc(size_t count, size_t size);
/* As realloc: on failure the old block is untouched and NULL is returned. */
FROGLET_RT_API void *froglet_mem_realloc(void *block, size_t size);
FROGLET_RT_API void froglet_mem_free(void *block);

/* ---- the collector -------------------------------------------------------------------------------------- */

/*
 * Collects every cycle now. Never from inside a release or a collection (it returns then, having done nothing).
 * Returns the cells it freed.
 */
FROGLET_RT_API uint64_t froglet_gc_collect(void);
/* What an entry point does as it returns: the world's policy (gc_budget_ns, gc_idle_only) applied to the cycles the
 * call left. */
FROGLET_RT_API void froglet_gc_at_return(void);
/* The same after a library's exported call, when it is worth the walk: a world that keeps much waits until it grew by a
 * quarter. */
FROGLET_RT_API void froglet_gc_after_call(void);
/* Whether the world grew by that much since a collection last left no candidate waiting. */
FROGLET_RT_API bool froglet_gc_has_grown(void);
/*
 * Collects for at most about `budget_ns` nanoseconds: the buffered candidates are taken a slice at a time, and what
 * the time did not reach waits for the next call. For an idle moment or the end of a frame. Returns the candidates
 * still waiting: froglet_gc_step(2000000) at a frame's end, after a level of 100 two-room cycles, frees their 200
 * cells and returns 0.
 */
FROGLET_RT_API uint64_t froglet_gc_step(uint64_t budget_ns);

/* std.memory natively (StandardMemoryModule.cs): collect() — the cells freed; collectFor(us) — the candidates still
 * waiting; bytes() — the world's; underPressure() — true once after each crossing of the pressure mark. */
FROGLET_RT_API int64_t froglet_memory_collect(void);
FROGLET_RT_API int64_t froglet_memory_collect_for(int64_t microseconds);
FROGLET_RT_API int64_t froglet_memory_bytes(void);
FROGLET_RT_API bool froglet_memory_under_pressure(void);

/* The pool's cap per size class, read on every give-back: the world's setting, kept here for the inline path. */
FROGLET_RT_DATA FROGLET_RT_TLS int32_t froglet_pool_capacity;

/* ---- fuel ----------------------------------------------------------------------------------------------- */

/*
 * The fuel left in this tick, when the unit was built with FROGLET_FUEL: function entries take 1, a loop's back
 * edge takes the length of its body in bytecode instructions, as FletIlBudgetMode.Safe charges them. Below zero, the
 * tick has run out: the code fails with FLET5001, which no handler catches, and the world is ready for the next
 * tick. With no budget the counter starts each tick at INT64_MAX, so a charge never reaches the slow path; without
 * FROGLET_FUEL, the checks are not emitted at all.
 */
FROGLET_RT_DATA FROGLET_RT_TLS int64_t froglet_fuel_left;
/* The fuel a tick starts with (0: no budget), set by froglet_fuel_begin_tick. */
FROGLET_RT_DATA FROGLET_RT_TLS int64_t froglet_fuel_budget;
#define FROGLET_FUEL_EXHAUSTED "FLET5001"
/* Starts a tick: an entry point's first instruction, a library's exported call. */
FROGLET_RT_API void froglet_fuel_begin_tick(void);
/* Ends a tick: counts what it spent, and applies the simulated slowdown. */
FROGLET_RT_API void froglet_fuel_end_tick(void);
/* The slow path of a charge that took the fuel below zero: true when the tick has run out, with `status` failed
 * with FLET5001 and the budget's text; false when there is no budget (the counter only wrapped). */
FROGLET_RT_API bool froglet_fuel_out(FrogletStatus *status);

/* Whether a charge of COST took the tick's fuel below zero: a subtraction and a branch never taken until then. The
 * emitted code writes `if (FROGLET_FUEL_SPENT(n) && froglet_fuel_out(status)) <fail>`; without FROGLET_FUEL the
 * condition is the constant 0 and the compiler removes the line. */
#ifdef FROGLET_FUEL
#define FROGLET_FUEL_SPENT(COST) FROGLET_UNLIKELY((froglet_fuel_left -= (int64_t)(COST)) < 0)
#else
#define FROGLET_FUEL_SPENT(COST) 0
#endif

/* ---- leaks ---------------------------------------------------------------------------------------------- */

/* A point in the world's life, for froglet_leak_check: every cell born after it is the block's. */
FROGLET_RT_API uint64_t froglet_leak_mark(void);
/*
 * "This block does not leak": collects the cycles, then reports each type of the cells born since `mark` and still
 * alive, as "<count> <type>" lines, most numerous first, equal counts in the order their first cell was born.
 * Returns their number, 0 when the block left nothing; a build without FROGLET_TRACK_ALLOCATIONS keeps no registry
 * and returns UINT64_MAX. For example, around a call that keeps three Nodes, their List and a String in globals:
 *
 *     uint64_t mark = froglet_leak_mark();
 *     kernel(3, &status);
 *     froglet_leak_check(mark, print_line, NULL);  // 5, in lines "3 Node", "1 List<Node>", "1 String"
 */
FROGLET_RT_API uint64_t froglet_leak_check(uint64_t mark, void (*line)(void *context, const char *text),
    void *context);

/*
 * Whether running out of memory may be caught by a handler. On the virtual machine it cannot (a .NET
 * OutOfMemoryException), and natively it cannot either — except in a world that simulates a machine, with a quota
 * or injected failures, where running out is the thing being tested and the program is meant to recover.
 */
FROGLET_RT_DATA FROGLET_RT_TLS bool froglet_oom_catchable;

#endif
