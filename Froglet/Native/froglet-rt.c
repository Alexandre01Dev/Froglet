/*
 * froglet-rt.c — the translation unit of the Froglet native runtime.
 *
 * Nearly all of the runtime is `static inline` in the header, because it is small, hot, and worth inlining
 * into the generated code: a retain is one increment and should not be a call. What has to live in exactly
 * one place lives here.
 */

/*
 * Programs build with -std=c11, under which glibc and musl hide POSIX (strdup, realpath, getcwd, PATH_MAX) unless
 * a feature-test macro comes before the first system header; realpath also needs the XSI level. Apple's headers show
 * POSIX without it, and defining it there would hide Darwin's own extensions, so it is left out there and on Windows.
 */
#if !defined(_WIN32) && !defined(__APPLE__) && !defined(_POSIX_C_SOURCE) && !defined(_XOPEN_SOURCE)
#define _XOPEN_SOURCE 700
#endif

#ifndef FROGLET_RT_PRIVATE
#define FROGLET_RELEASE_APART 1
#endif
#include "froglet-rt.h"

/*
 * The allocation counters. Defined here rather than in the header so the generated unit and the host
 * program share one pair, and compiled only when asked for, so a timing run and a measuring run are
 * different builds — a figure taken with the counters on would partly be a figure of the counters.
 */
#ifdef FROGLET_TRACK_ALLOCATIONS
FROGLET_RT_API FROGLET_RT_TLS uint64_t froglet_allocated_bytes = 0;
FROGLET_RT_API FROGLET_RT_TLS uint64_t froglet_live_cells = 0;
FROGLET_RT_API FROGLET_RT_TLS uint64_t froglet_reused_cells = 0;
FROGLET_RT_API FROGLET_RT_TLS uint64_t froglet_profile_retains = 0;
FROGLET_RT_API FROGLET_RT_TLS uint64_t froglet_profile_releases = 0;
FROGLET_RT_API FROGLET_RT_TLS uint64_t froglet_profile_born = 0;
#endif

/*
 * The cell pool. One set of free lists for the runtime, shared by the generated unit and the host, which is
 * why it is here and not in the header. One thread owns them, as the scheduler's contract already says; with
 * workers (FROGLET_RT_WORKERS) each thread has a set of its own.
 */
FROGLET_RT_API FROGLET_RT_TLS FrogletRecord *froglet_pool[FROGLET_POOL_CLASSES] = { 0 };
FROGLET_RT_API FROGLET_RT_TLS int32_t froglet_pool_depth[FROGLET_POOL_CLASSES] = { 0 };

#if defined(FROGLET_SHORT_CELLS)
FROGLET_RT_API const void *froglet_definitions[FROGLET_DEFINITIONS] = { 0 };
#endif

/* ==== worlds: the heap, its counters and its limits (froglet-rt-mem.h) ======================================
 *
 * Kept in its own section of froglet-rt.c, before the collector, which uses the world's reserve. Nothing here is
 * on a hot path but froglet_mem_alloc and froglet_mem_free, and those are one allocator call each, plus a few
 * additions and compares on the world.
 * --------------------------------------------------------------------------------------------------------- */

#include <stdio.h>

#if defined(FROGLET_MIMALLOC) && !defined(FROGLET_SYSTEM_MALLOC)
#include "mimalloc.h"
#define FROGLET_USES_MIMALLOC 1
#endif

/*
 * The usable size of a block, which is what the counters add and subtract: the size asked for is not known on
 * free. mimalloc says it; each C library has its own call; where none is known, and in the checking mode below,
 * the runtime keeps a 16-byte header of its own in front of each block.
 */
#if !defined(FROGLET_USES_MIMALLOC)
#if defined(__SANITIZE_ADDRESS__) && !defined(FROGLET_MEM_CHECK)
#define FROGLET_MEM_CHECK 1
#elif defined(__has_feature)
#if __has_feature(address_sanitizer) && !defined(FROGLET_MEM_CHECK)
#define FROGLET_MEM_CHECK 1
#endif
#endif
#if defined(FROGLET_MEM_CHECK)
#define FROGLET_MEM_HEADER 1
#elif defined(__APPLE__)
#include <malloc/malloc.h>
#define FROGLET_SYSTEM_USABLE(BLOCK) malloc_size(BLOCK)
#elif defined(_WIN32)
#include <malloc.h>
#define FROGLET_SYSTEM_USABLE(BLOCK) _msize(BLOCK)
#elif defined(__linux__) || defined(__ANDROID__) || defined(__EMSCRIPTEN__)
#include <malloc.h>
#define FROGLET_SYSTEM_USABLE(BLOCK) malloc_usable_size(BLOCK)
#else
#define FROGLET_MEM_HEADER 1
#endif
#endif

#if defined(_WIN32)
#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <windows.h>
#else
#include <time.h>
#endif

/*
 * Small blocks (froglet_small_*): a program of its own on a 64-bit system takes its blocks of up to a kilobyte from a
 * range of addresses reserved once for the process, not from the C library. Each size has a part of the range to
 * itself, so a block's address says its size, and there is nothing in front of it. A thread takes a run of blocks at
 * a time and keeps what it frees in lists of its own, in its world; a block freed by another thread than the one that
 * took it joins the lists of the one that frees it. What a world leaves when it closes goes to a list the threads
 * share. The memory of the runs stays the program's: a peak of small blocks is used again, not given back.
 */
#if defined(FROGLET_STANDALONE) && !defined(FROGLET_NO_SMALL_BLOCKS) && !defined(FROGLET_USES_MIMALLOC) && \
    !defined(FROGLET_MEM_HEADER) && UINTPTR_MAX > 0xFFFFFFFFu && \
    (defined(_WIN32) || (defined(__linux__) && !defined(__ANDROID__)) || defined(__APPLE__))
#define FROGLET_SMALL_BLOCKS 1
#define FROGLET_SMALL_LARGEST 16384u
#define FROGLET_SMALL_SIZES 49
/* Large blocks a world keeps when they are freed (froglet_large_give): how many, from which size on, and how many bytes. */
#define FROGLET_LARGE_KEPT 8
#define FROGLET_LARGE_SMALLEST 65536u
#define FROGLET_LARGE_BYTES (32u << 20)
/* What one size has of the range: 8 GiB, or 2 GiB on a Mac, whose system takes time for each GiB reserved (3 million
 * instructions for 320 GiB, at the start and the end of every program). Past it a size asks the C library for its blocks
 * (-DFROGLET_SMALL_SHIFT=18 has a test meet that soon). */
#if defined(FROGLET_SMALL_SHIFT)
#elif defined(__APPLE__)
#define FROGLET_SMALL_SHIFT 31
#else
#define FROGLET_SMALL_SHIFT 33
#endif
#include <stdatomic.h>
#if !defined(_WIN32)
#include <sched.h>
#include <sys/mman.h>
#endif
#endif

/* A monotonic-enough clock for budgets measured in microseconds: the collector's time slices and the slowdown. */
static uint64_t froglet_now_ns(void) {
#if defined(_WIN32)
    LARGE_INTEGER frequency, counter;
    QueryPerformanceFrequency(&frequency);
    QueryPerformanceCounter(&counter);
    return (uint64_t)((double)counter.QuadPart * 1e9 / (double)frequency.QuadPart);
#elif defined(__ANDROID__) && defined(__ANDROID_API__) && __ANDROID_API__ < 29
    return (uint64_t)clock() * (1000000000ull / CLOCKS_PER_SEC);
#else
    struct timespec now;
    timespec_get(&now, TIME_UTC);
    return (uint64_t)now.tv_sec * 1000000000ull + (uint64_t)now.tv_nsec;
#endif
}

/*
 * std.now() (FROGLET_SPEC.md §10.3): real, monotonic time in seconds, counted from the first reading in this runtime —
 * the meaning of the virtual machine's FletClock.System, a Stopwatch counted from its first use in the process. The
 * clock is monotonic, unaffected by changes to the wall clock, so `now() - started` is a duration: CLOCK_MONOTONIC on
 * POSIX, QueryPerformanceCounter on Windows (GetSystemTimePreciseAsFileTime is the wall clock, which can step back).
 *
 * glibc and musl hide clock_gettime and CLOCK_MONOTONIC under a strict -std=c11, which is how libraries are built;
 * on Linux the call is the kernel's, with an int clock id and CLOCK_MONOTONIC 1 in every C library, so it is
 * declared here. Elsewhere without CLOCK_MONOTONIC the C11 wall clock stands in.
 */
#if !defined(_WIN32)
#if defined(CLOCK_MONOTONIC)
#define FROGLET_CLOCK_MONOTONIC CLOCK_MONOTONIC
#elif defined(__linux__)
extern int clock_gettime(int clock, struct timespec *time);
#define FROGLET_CLOCK_MONOTONIC 1
#endif
#endif

/* The clock's reading in its own ticks: nanoseconds, or performance-counter ticks on Windows. */
static int64_t froglet_clock_ticks(void) {
#if defined(_WIN32)
    LARGE_INTEGER counter;
    QueryPerformanceCounter(&counter);
    return (int64_t)counter.QuadPart;
#else
    struct timespec now;
#if defined(FROGLET_CLOCK_MONOTONIC)
    clock_gettime(FROGLET_CLOCK_MONOTONIC, &now);
#else
    timespec_get(&now, TIME_UTC);
#endif
    return (int64_t)now.tv_sec * 1000000000 + (int64_t)now.tv_nsec;
#endif
}

static int64_t froglet_clock_origin;

/* The origin is taken once; workers share the runtime's origin, so it is taken under a once guard there. */
#if defined(FROGLET_RT_WORKERS) && defined(_WIN32)
static INIT_ONCE froglet_clock_once = INIT_ONCE_STATIC_INIT;

static BOOL CALLBACK froglet_clock_start(PINIT_ONCE once, PVOID parameter, PVOID *context) {
    (void)once;
    (void)parameter;
    (void)context;
    froglet_clock_origin = froglet_clock_ticks();
    return TRUE;
}
#define FROGLET_CLOCK_START() InitOnceExecuteOnce(&froglet_clock_once, froglet_clock_start, NULL, NULL)
#elif defined(FROGLET_RT_WORKERS)
#include <pthread.h>
static pthread_once_t froglet_clock_once = PTHREAD_ONCE_INIT;

static void froglet_clock_start(void) {
    froglet_clock_origin = froglet_clock_ticks();
}
#define FROGLET_CLOCK_START() pthread_once(&froglet_clock_once, froglet_clock_start)
#else
/* One thread runs a runtime built without workers, as the scheduler's contract says. */
static bool froglet_clock_started;
#define FROGLET_CLOCK_START()                                  \
    do {                                                       \
        if (!froglet_clock_started) {                          \
            froglet_clock_origin = froglet_clock_ticks();      \
            froglet_clock_started = true;                      \
        }                                                      \
    } while (0)
#endif

FROGLET_RT_API double froglet_clock_now(void) {
    FROGLET_CLOCK_START();
    int64_t elapsed = froglet_clock_ticks() - froglet_clock_origin;
    if (elapsed < 0)
        elapsed = 0;
#if defined(_WIN32)
    LARGE_INTEGER frequency;
    QueryPerformanceFrequency(&frequency);
    return (double)(elapsed / frequency.QuadPart) + (double)(elapsed % frequency.QuadPart) / (double)frequency.QuadPart;
#else
    return (double)(elapsed / 1000000000) + (double)(elapsed % 1000000000) / 1e9;
#endif
}

/* The collector's lists of cells: the root buffer, its spare, the marking stack, the garbage and the dying. */
typedef struct FrogletNode {
    uint64_t word;
} FrogletNode;

/* A cell and its kind in 8 bytes, since a program can have as many of them waiting as half its cells: the kind stands in the
 * byte below the highest of the address, which is 0 in every address of a program (the highest is not on every system). */
static inline FrogletNode froglet_node(void *cell, uint8_t type) {
    return (FrogletNode){ (uint64_t)(uintptr_t)cell | (uint64_t)type << 48 };
}

static inline void *froglet_node_cell(FrogletNode node) {
    return (void *)(uintptr_t)(node.word & ~((uint64_t)0xFFu << 48));
}

static inline uint8_t froglet_node_type(FrogletNode node) { return (uint8_t)(node.word >> 48); }

typedef struct FrogletNodes {
    FrogletNode *items;
    size_t count;
    size_t capacity;
} FrogletNodes;

/* How many entries each of the collector's lists holds from the moment its world opens. */
#ifndef FROGLET_GC_RESERVE_ENTRIES
#define FROGLET_GC_RESERVE_ENTRIES 1024u
#endif

/* What an adaptive world holds before the bytes alone make a collection run (froglet_gc_measure). */
#ifndef FROGLET_GC_BYTES_FLOOR
#define FROGLET_GC_BYTES_FLOOR (8u << 20)
#endif
/* The root buffer, and how full it may get before a collection runs. A world's setting replaces it. */
#ifndef FROGLET_CYCLE_THRESHOLD
#define FROGLET_CYCLE_THRESHOLD 4096u
#endif
/* The collector's threshold a world gets when neither its host nor FROGLET_GC_THRESHOLD gives one: 0, adaptive from
 * FROGLET_CYCLE_THRESHOLD. A build sets another for one program's own runtime object (FROG_RUNTIME_GC_THRESHOLD of
 * Tools/FrogCliSelfHost's NativeToolchain: the self-hosted frog is built with 4 000 000). */
#ifndef FROGLET_DEFAULT_GC_THRESHOLD
#define FROGLET_DEFAULT_GC_THRESHOLD 0
#endif
int64_t froglet_default_gc_threshold = FROGLET_DEFAULT_GC_THRESHOLD;

/* The default automatic trim threshold (FrogletWorldConfig.trim_threshold_bytes). */
#ifndef FROGLET_TRIM_THRESHOLD
#define FROGLET_TRIM_THRESHOLD (1024u * 1024u)
#endif
/* At most one automatic trim per this many nanoseconds: calls that follow each other (a frame's events, a benchmark's
 * passes) would otherwise give memory back and fault it in again at every return (the list kernel took 2.7 times as
 * long). The last call before a pause may then keep its memory: a host that knows it is idle calls
 * froglet_world_trim (<lib>_memory_trim). */
#ifndef FROGLET_TRIM_INTERVAL_NS
#define FROGLET_TRIM_INTERVAL_NS 100000000u
#endif

#define FROGLET_WORLD_MAGIC 0xF106E7A1u

/* The leak registry of a build with FROGLET_TRACK_ALLOCATIONS: an open-addressed set of live cells. */
typedef struct FrogletLeakEntry {
    void *cell; /* NULL: empty; (void *)1: removed */
    const char *type;
    uint64_t born;
} FrogletLeakEntry;

struct FrogletWorld {
    uint32_t magic;
    uint32_t allocator;
#if defined(FROGLET_USES_MIMALLOC)
    mi_heap_t *heap;
#endif
    /* counters */
    uint64_t bytes;
    uint64_t peak_bytes;
    uint64_t allocations;
    uint64_t live_blocks;
    uint64_t failed;
    uint64_t requests;
    /* the quota and its pressure mark */
    uint64_t quota;
    uint32_t pressure_percent;
    uint64_t pressure_mark;
    bool pressure_armed;
    bool pressure_pending;
    bool pressure_unread;
    uint64_t pressure_events;
    FrogletPressureHandler pressure_handler;
    void *pressure_context;
    /* injected failures */
    uint64_t fail_at;
    uint64_t fail_one_in;
    uint64_t random;
    /* the collector */
    uint64_t gc_threshold;
    /* The threshold collections run at now: gc_threshold, raised while collections find little garbage when the
     * world was given none (gc_adaptive); see froglet_gc_adapt. */
    uint64_t gc_threshold_live;
    /* How many cells the last collection's trial deletion listed: its cost, which froglet_gc_adapt
     * weighs against the candidates it lets in before the next one. */
    uint64_t gc_last_walked;
    /* What the world held when a collection last left no candidate waiting (froglet_gc_after_call). */
    uint64_t gc_bytes_after;
    /* What the world may hold before a collection runs however few candidates wait: see froglet_gc_measure. */
    uint64_t gc_bytes_next;
    bool gc_adaptive;
    uint64_t trim_threshold;
    uint64_t freed_since_trim;
    uint64_t trims;
    uint64_t last_trim_ns;
    uint64_t gc_budget_ns;
    bool gc_idle_only;
    FrogletNodes roots;
    FrogletNodes spare;
    FrogletNodes work;
    FrogletNodes garbage;
    FrogletNodes dying;
    /* How deep in calls the release under way is (froglet_queue_dead). */
    uint32_t release_depth;
    bool collecting;
    bool releasing;
    uint64_t collector_bytes;
    uint64_t collections;
    uint64_t cycle_cells_freed;
    uint64_t candidates_dropped;
#if defined(FROGLET_SMALL_BLOCKS)
    /* small blocks: the free ones of each size, and the run new ones are cut from */
    void *small_free[FROGLET_SMALL_SIZES];
    char *small_next[FROGLET_SMALL_SIZES];
    char *small_end[FROGLET_SMALL_SIZES];
    uint32_t small_run[FROGLET_SMALL_SIZES];
    /* large blocks freed and kept for the next ones, the oldest at large_oldest once all places are taken */
    void *large[FROGLET_LARGE_KEPT];
    size_t large_size[FROGLET_LARGE_KEPT];
    size_t large_bytes;
    uint32_t large_oldest;
    bool limited; /* a quota or injected failures: each request is looked at */
#endif
    /* the pool, kept here while another world is current */
    FrogletRecord *pool[FROGLET_POOL_CLASSES];
    int32_t pool_depth[FROGLET_POOL_CLASSES];
    int32_t pool_capacity;
    /* fuel */
    uint64_t fuel_per_tick;
    int64_t fuel_left;
    uint64_t fuel_spent;
    uint64_t fuel_exhausted;
    bool fuel_out_this_tick;
    uint64_t slowdown_percent;
    uint64_t tick_started;
    /* the leak registry */
    FrogletLeakEntry *leaks;
    size_t leak_count;
    size_t leak_used;
    size_t leak_capacity;
    uint64_t leak_clock;
    bool leaks_incomplete;
#ifdef FROGLET_TRACK_ALLOCATIONS
    uint64_t allocated_bytes;
    uint64_t live_cells;
    uint64_t reused_cells;
    uint64_t cycle_candidates;
    uint64_t cycle_collections;
#endif
};

static FROGLET_RT_TLS FrogletWorld *froglet_world_now = NULL;

/* A program built to wait for a million candidates or more before it collects its cycles (FROG_RUNTIME_GC_THRESHOLD: frog, which mostly
 * runs for a second) is not to pay for a collection that never comes: while it holds less than 64 bytes for each of them,
 * froglet_cycle_candidate remembers none, and no more than that can stay lost. Once it has asked for a collection itself, as one that
 * stays open does, all are. One for all the threads, and no thread's own: it is looked at each time a count goes down. */
#ifdef FROGLET_RT_WORKERS
#include <stdatomic.h>
typedef atomic_bool FrogletFlag;
#define FROGLET_FLAG_IS(flag) atomic_load_explicit(&(flag), memory_order_relaxed)
#define FROGLET_FLAG_SET(flag, value) atomic_store_explicit(&(flag), value, memory_order_relaxed)
#else
typedef bool FrogletFlag;
#define FROGLET_FLAG_IS(flag) (flag)
#define FROGLET_FLAG_SET(flag, value) ((flag) = (value))
#endif
static FrogletFlag froglet_unnoted;
static FrogletFlag froglet_notes_settled; /* froglet_unnoted has been decided */
static void froglet_note_cycles(void) {
    FROGLET_FLAG_SET(froglet_notes_settled, true);
    FROGLET_FLAG_SET(froglet_unnoted, false);
}

FROGLET_RT_API FROGLET_RT_TLS int32_t froglet_pool_capacity = FROGLET_POOL_CAPACITY;
FROGLET_RT_API FROGLET_RT_TLS int64_t froglet_fuel_left = INT64_MAX;
FROGLET_RT_API FROGLET_RT_TLS int64_t froglet_fuel_budget = 0;
FROGLET_RT_API FROGLET_RT_TLS bool froglet_oom_catchable = false;
static FROGLET_RT_TLS uint64_t froglet_gc_threshold_now = FROGLET_CYCLE_THRESHOLD;

/* ---- settings ------------------------------------------------------------------------------------------- */

/* A size or a count from the environment: digits, then an optional K, M or G (KiB, MiB, GiB), "B" ignored. */
FROGLET_SMALL static bool froglet_env_u64(const char *name, uint64_t *out) {
    const char *text = getenv(name);
    if (text == NULL || *text == '\0')
        return false;
    uint64_t value = 0;
    const char *at = text;
    while (*at >= '0' && *at <= '9') {
        uint64_t digit = (uint64_t)(*at - '0');
        if (value > (UINT64_MAX - digit) / 10u)
            return false;
        value = value * 10u + digit;
        at++;
    }
    if (at == text)
        return false;
    uint64_t scale = 1;
    if (*at == 'k' || *at == 'K')
        scale = 1024u;
    else if (*at == 'm' || *at == 'M')
        scale = 1024u * 1024u;
    else if (*at == 'g' || *at == 'G')
        scale = 1024u * 1024u * 1024u;
    if (scale != 1)
        at++;
    if (*at == 'b' || *at == 'B')
        at++;
    if (*at != '\0' || (value != 0 && value > UINT64_MAX / scale))
        return false;
    *out = value * scale;
    return true;
}

/*
 * The device profiles (Docs/froglet/memory.md): a quota, a fuel per tick and a slowdown, chosen to make a desktop
 * machine behave roughly like the device for a Froglet world. They are a simulation, not a measurement of any phone.
 */
typedef struct FrogletProfile {
    const char *name;
    uint64_t quota_bytes;
    uint64_t fuel_per_tick;
    uint64_t slowdown_percent;
} FrogletProfile;

static const FrogletProfile froglet_profiles[] = {
    { "phone-low", 16u * 1024u * 1024u, 2000000u, 300u },
    { "phone", 64u * 1024u * 1024u, 10000000u, 100u },
    { "tablet", 128u * 1024u * 1024u, 20000000u, 50u },
    { "desktop", 0u, 0u, 0u },
};

FROGLET_SMALL static const FrogletProfile *froglet_profile_named(const char *name) {
    if (name == NULL || *name == '\0')
        return NULL;
    for (size_t index = 0; index < sizeof froglet_profiles / sizeof froglet_profiles[0]; index++)
        if (strcmp(froglet_profiles[index].name, name) == 0)
            return &froglet_profiles[index];
    return NULL;
}

/* A field of the config the host passed, when its struct is recent enough to have it. */
#define FROGLET_CONFIG_HAS(CONFIG, FIELD) \
    ((CONFIG) != NULL && (CONFIG)->size >= offsetof(FrogletWorldConfig, FIELD) + sizeof((CONFIG)->FIELD))
#define FROGLET_CONFIG_GET(CONFIG, FIELD) (FROGLET_CONFIG_HAS(CONFIG, FIELD) ? (CONFIG)->FIELD : 0)

/* The settings in force: the host's, else the environment's, else the profile's, else 0 (off) or the default. */
typedef struct FrogletSettings {
    uint64_t quota;
    uint64_t pressure_percent;
    uint64_t gc_threshold;
    uint64_t pool_capacity;
    uint64_t fail_at;
    uint64_t fail_one_in;
    uint64_t fail_seed;
    uint64_t fuel_per_tick;
    uint64_t slowdown_percent;
    uint64_t gc_budget_ns;
    uint64_t gc_idle_only;
    uint64_t trim_threshold;
} FrogletSettings;

FROGLET_SMALL static uint64_t froglet_setting(uint64_t host, const char *environment, uint64_t profile) {
    uint64_t value = 0;
    if (host != 0)
        return host;
    if (froglet_env_u64(environment, &value))
        return value;
    return profile;
}

FROGLET_SMALL static FrogletSettings froglet_settings_resolve(const FrogletWorldConfig *config) {
    const char *profile_name = FROGLET_CONFIG_HAS(config, profile) && config->profile != NULL
        ? config->profile : getenv("FROGLET_DEVICE_PROFILE");
    const FrogletProfile *profile = froglet_profile_named(profile_name);
    FrogletSettings settings;
    settings.quota = froglet_setting(FROGLET_CONFIG_GET(config, quota_bytes), "FROGLET_MEMORY_QUOTA",
        profile != NULL ? profile->quota_bytes : 0);
    settings.pressure_percent = froglet_setting(FROGLET_CONFIG_GET(config, pressure_percent),
        "FROGLET_MEMORY_PRESSURE", 80);
    /* FROGLET_DEFAULT_GC_THRESHOLD when neither the host nor the environment gives one; 0 is FROGLET_CYCLE_THRESHOLD,
     * adaptive (froglet_gc_adapt). FROGLET_GC_THRESHOLD=0 gives that default back to a program built with another. */
    settings.gc_threshold = froglet_setting(FROGLET_CONFIG_GET(config, gc_threshold), "FROGLET_GC_THRESHOLD",
        froglet_default_gc_threshold);
    settings.pool_capacity = froglet_setting(FROGLET_CONFIG_GET(config, pool_capacity), "FROGLET_POOL_CAPACITY",
        FROGLET_POOL_CAPACITY);
    settings.fail_at = froglet_setting(FROGLET_CONFIG_GET(config, fail_at), "FROGLET_FAIL_ALLOC_AT", 0);
    settings.fail_one_in = froglet_setting(FROGLET_CONFIG_GET(config, fail_one_in), "FROGLET_FAIL_ALLOC_ONE_IN", 0);
    settings.fail_seed = froglet_setting(FROGLET_CONFIG_GET(config, fail_seed), "FROGLET_FAIL_ALLOC_SEED", 1);
    settings.fuel_per_tick = froglet_setting(FROGLET_CONFIG_GET(config, fuel_per_tick), "FROGLET_FUEL",
        profile != NULL ? profile->fuel_per_tick : 0);
    settings.slowdown_percent = froglet_setting(FROGLET_CONFIG_GET(config, slowdown_percent), "FROGLET_SLOWDOWN",
        profile != NULL ? profile->slowdown_percent : 0);
    settings.gc_budget_ns = froglet_setting(FROGLET_CONFIG_GET(config, gc_budget_ns), "FROGLET_GC_BUDGET_NS", 0);
    settings.gc_idle_only = froglet_setting(FROGLET_CONFIG_GET(config, gc_idle_only), "FROGLET_GC_IDLE_ONLY", 0);
    settings.trim_threshold = froglet_setting(FROGLET_CONFIG_GET(config, trim_threshold_bytes), "FROGLET_TRIM_THRESHOLD",
        FROGLET_TRIM_THRESHOLD);
    return settings;
}

/* "Off" given explicitly to froglet_world_configure: every bit set. */
#define FROGLET_SETTING_OFF UINT64_MAX

static void froglet_world_apply(FrogletWorld *world, const FrogletSettings *settings) {
    world->quota = settings->quota == FROGLET_SETTING_OFF ? 0 : settings->quota;
    uint64_t percent = settings->pressure_percent;
    world->pressure_percent = (uint32_t)(percent == 0 || percent > 100 ? 80 : percent);
    world->pressure_mark = world->quota == 0 ? 0
        : world->quota / 100u * world->pressure_percent + world->quota % 100u * world->pressure_percent / 100u;
    world->pressure_armed = world->bytes < world->pressure_mark || world->pressure_mark == 0;
    world->gc_adaptive = settings->gc_threshold == 0 || settings->gc_threshold == FROGLET_SETTING_OFF;
    world->gc_threshold = world->gc_adaptive ? FROGLET_CYCLE_THRESHOLD : settings->gc_threshold;
    world->gc_threshold_live = world->gc_threshold;
    /* (By the first world, the program's own: its threads start later.) */
    if (!FROGLET_FLAG_IS(froglet_notes_settled) && !world->gc_adaptive && froglet_default_gc_threshold >= 1000000 &&
            world->gc_threshold == (uint64_t)froglet_default_gc_threshold) {
        FROGLET_FLAG_SET(froglet_unnoted, true);
        FROGLET_FLAG_SET(froglet_notes_settled, true);
    }
    uint64_t pool = settings->pool_capacity == FROGLET_SETTING_OFF ? 0 : settings->pool_capacity;
    world->pool_capacity = (int32_t)(pool > INT32_MAX ? INT32_MAX : pool);
    world->fail_at = settings->fail_at == FROGLET_SETTING_OFF ? 0 : settings->fail_at;
    world->fail_one_in = settings->fail_one_in == FROGLET_SETTING_OFF ? 0 : settings->fail_one_in;
    world->random = settings->fail_seed == 0 ? 1 : settings->fail_seed;
#if defined(FROGLET_SMALL_BLOCKS)
    world->limited = world->quota != 0 || world->fail_at != 0 || world->fail_one_in != 0;
#endif
    world->fuel_per_tick = settings->fuel_per_tick == FROGLET_SETTING_OFF ? 0 : settings->fuel_per_tick;
    world->slowdown_percent = settings->slowdown_percent == FROGLET_SETTING_OFF ? 0 : settings->slowdown_percent;
    world->gc_budget_ns = settings->gc_budget_ns == FROGLET_SETTING_OFF ? 0 : settings->gc_budget_ns;
    world->gc_idle_only = settings->gc_idle_only != 0 && settings->gc_idle_only != FROGLET_SETTING_OFF;
    world->gc_bytes_next = world->gc_adaptive && !world->gc_idle_only ? FROGLET_GC_BYTES_FLOOR : UINT64_MAX;
    world->trim_threshold = settings->trim_threshold == FROGLET_SETTING_OFF ? 0 : settings->trim_threshold;
}

/* ---- the current world's state on this thread ------------------------------------------------------------ */

/* The inline paths read the pool, the threshold, the fuel and the counters from globals (thread-local with
 * workers), not through the world: entering a world loads them, leaving it stores them back. */
static void froglet_world_store(FrogletWorld *world) {
    memcpy(world->pool, froglet_pool, sizeof world->pool);
    memcpy(world->pool_depth, froglet_pool_depth, sizeof world->pool_depth);
    world->fuel_left = froglet_fuel_left;
#ifdef FROGLET_TRACK_ALLOCATIONS
    world->allocated_bytes = froglet_allocated_bytes;
    world->live_cells = froglet_live_cells;
    world->reused_cells = froglet_reused_cells;
    world->cycle_candidates = froglet_cycle_candidates;
    world->cycle_collections = froglet_cycle_collections;
#endif
}

static void froglet_world_load(FrogletWorld *world) {
    memcpy(froglet_pool, world->pool, sizeof world->pool);
    memcpy(froglet_pool_depth, world->pool_depth, sizeof world->pool_depth);
    froglet_pool_capacity = world->pool_capacity;
    froglet_gc_threshold_now = world->gc_threshold_live;
    froglet_cycle_root_count = world->roots.count;
    froglet_fuel_left = world->fuel_left;
    froglet_fuel_budget = (int64_t)(world->fuel_per_tick > INT64_MAX ? INT64_MAX : world->fuel_per_tick);
    froglet_oom_catchable = world->quota != 0 || world->fail_at != 0 || world->fail_one_in != 0;
#ifdef FROGLET_TRACK_ALLOCATIONS
    froglet_allocated_bytes = world->allocated_bytes;
    froglet_live_cells = world->live_cells;
    froglet_reused_cells = world->reused_cells;
    froglet_cycle_candidates = world->cycle_candidates;
    froglet_cycle_collections = world->cycle_collections;
#endif
}

/* ---- the collector's reserve: the C library's memory, outside the quota and the injected failures ------------ */

static bool froglet_nodes_reserve(FrogletWorld *world, FrogletNodes *nodes, size_t capacity) {
    if (capacity <= nodes->capacity)
        return true;
#ifdef FROGLET_GC_NO_GROWTH
    /* For the tests of what the collector does when the system refuses it room: never more than the reserve. */
    if (nodes->capacity != 0)
        return false;
#endif
    if (capacity > SIZE_MAX / sizeof(FrogletNode))
        return false;
    FrogletNode *items = (FrogletNode *)realloc(nodes->items, capacity * sizeof(FrogletNode));
    if (items == NULL)
        return false;
    world->collector_bytes += (capacity - nodes->capacity) * sizeof(FrogletNode);
    nodes->items = items;
    nodes->capacity = capacity;
    return true;
}

/* Appends, growing by half again past the reserve. False when the system refuses the room: the caller has a way
 * on that needs none (froglet-rt.c, the collector). */
static bool froglet_nodes_push(FrogletNodes *nodes, void *cell, uint8_t type) {
    if (nodes->count == nodes->capacity) {
        FrogletWorld *world = froglet_world_now;
        size_t grown = nodes->capacity < 16 ? 16 : nodes->capacity + nodes->capacity / 2;
        if (world == NULL || !froglet_nodes_reserve(world, nodes, grown))
            return false;
    }
    nodes->items[nodes->count++] = froglet_node(cell, type);
    return true;
}

static void froglet_nodes_release(FrogletWorld *world, FrogletNodes *nodes) {
    world->collector_bytes -= nodes->capacity * sizeof(FrogletNode);
    free(nodes->items);
    nodes->items = NULL;
    nodes->count = 0;
    nodes->capacity = 0;
}

/* ---- opening and closing --------------------------------------------------------------------------------- */

FROGLET_SMALL FROGLET_RT_API FrogletWorld *froglet_world_open(const FrogletWorldConfig *config) {
    FrogletWorld *world = (FrogletWorld *)calloc(1, sizeof(FrogletWorld));
    if (world == NULL)
        return NULL;
    world->magic = FROGLET_WORLD_MAGIC;
    FrogletSettings settings = froglet_settings_resolve(config);
    froglet_world_apply(world, &settings);
    world->fuel_left = INT64_MAX;
#if defined(FROGLET_USES_MIMALLOC)
    world->allocator = 1;
    /* A quota of at least mimalloc's smallest arena (32 MiB on 64-bit) gets an exclusive arena of its own,
     * reserved and not committed: the heap cannot grow past it whatever the counters say. A smaller quota, and a
     * 32-bit or WebAssembly target where reserving is committing, is held by the counters alone. */
    mi_heap_t *heap = NULL;
    /* mimalloc commits its first arena whole on a system that overcommits (Linux): 4 MiB of resident memory for a
     * program that holds a few hundred KiB (the list kernel: 6.3 MiB peak against 2.0 MiB on malloc). Committed on
     * demand instead, the peak is malloc's within a few hundred KiB, for no measurable time. Set once, before the first
     * heap; MIMALLOC_ARENA_EAGER_COMMIT in the environment still decides when it is given. */
    static bool froglet_mimalloc_configured = false;
    if (!froglet_mimalloc_configured) {
        froglet_mimalloc_configured = true;
        if (getenv("MIMALLOC_ARENA_EAGER_COMMIT") == NULL)
            mi_option_set(mi_option_arena_eager_commit, 0);
    }
#if UINTPTR_MAX > 0xFFFFFFFFu && !defined(__EMSCRIPTEN__) && !defined(__wasi__)
    if (world->quota >= 32u * 1024u * 1024u) {
        mi_arena_id_t arena;
        size_t reserve = (size_t)world->quota;
        if (mi_reserve_os_memory_ex(reserve, false, false, true, &arena) == 0)
            heap = mi_heap_new_in_arena(arena);
    }
#endif
    if (heap == NULL)
        heap = mi_heap_new();
    if (heap == NULL) {
        free(world);
        return NULL;
    }
    world->heap = heap;
#endif
    size_t reserve = (size_t)(world->gc_threshold < FROGLET_GC_RESERVE_ENTRIES ? world->gc_threshold
        : FROGLET_GC_RESERVE_ENTRIES);
    if (!froglet_nodes_reserve(world, &world->roots, reserve) || !froglet_nodes_reserve(world, &world->spare, reserve)
            || !froglet_nodes_reserve(world, &world->work, FROGLET_GC_RESERVE_ENTRIES)
            || !froglet_nodes_reserve(world, &world->garbage, FROGLET_GC_RESERVE_ENTRIES / 4u)
            || !froglet_nodes_reserve(world, &world->dying, FROGLET_GC_RESERVE_ENTRIES / 4u)) {
        free(world->roots.items);
        free(world->spare.items);
        free(world->work.items);
        free(world->garbage.items);
        free(world->dying.items);
#if defined(FROGLET_USES_MIMALLOC)
        mi_heap_delete(world->heap);
#endif
        free(world);
        return NULL;
    }
    if (froglet_world_now != NULL)
        froglet_world_store(froglet_world_now);
    froglet_world_now = world;
    froglet_world_load(world);
    return world;
}

static FrogletWorld *froglet_world_open_default(void);

FROGLET_RT_API FrogletWorld *froglet_world_current(void) {
    if (froglet_world_now == NULL)
        froglet_world_open_default();
    return froglet_world_now;
}

FROGLET_RT_API FrogletWorld *froglet_world_enter(FrogletWorld *world) {
    FrogletWorld *previous = froglet_world_now;
    if (previous == world)
        return previous;
    if (previous != NULL)
        froglet_world_store(previous);
    froglet_world_now = world;
    if (world != NULL)
        froglet_world_load(world);
    return previous;
}

#if defined(FROGLET_USES_MIMALLOC)
static bool froglet_heap_area(const mi_heap_t *heap, const mi_heap_area_t *area, void *block, size_t block_size,
        void *total) {
    (void)heap;
    (void)block;
    (void)block_size;
    *(uint64_t *)total += area->committed;
    return true;
}
#endif

/* The bytes of the pages the world's heap holds (mimalloc), walked: a few dozen pages for a world of a few MiB. */
static uint64_t froglet_heap_committed(const FrogletWorld *world) {
#if defined(FROGLET_USES_MIMALLOC)
    uint64_t total = 0;
    mi_heap_visit_blocks(world->heap, false, froglet_heap_area, &total);
    return total;
#else
    (void)world;
    return 0;
#endif
}

#if defined(FROGLET_SMALL_BLOCKS)
/* The large blocks a world keeps, back to the C library. */
static void froglet_large_drop(FrogletWorld *world) {
    for (unsigned at = 0; at < FROGLET_LARGE_KEPT; at++) {
        free(world->large[at]);
        world->large[at] = NULL;
        world->large_size[at] = 0;
    }
    world->large_bytes = 0;
}
#endif

/* Gives the world's free pages back to the system: mimalloc collects the heap and purges what it frees at once (left
 * alone, it purges only when its arena is next touched — never, in a world gone idle); glibc's malloc trims its top. */
static void froglet_release_to_system(FrogletWorld *world) {
#if defined(FROGLET_SMALL_BLOCKS)
    froglet_large_drop(world);
#endif
#if defined(FROGLET_USES_MIMALLOC)
    mi_heap_collect(world->heap, true);
#elif defined(__GLIBC__) && !defined(FROGLET_MEM_CHECK)
    (void)world;
    malloc_trim(0);
#elif defined(_WIN32) && !defined(FROGLET_MEM_CHECK)
    (void)world;
    _heapmin();
#else
    (void)world;
#endif
    world->freed_since_trim = 0;
    world->trims++;
    world->last_trim_ns = froglet_now_ns();
}

FROGLET_RT_API bool froglet_world_stats(const FrogletWorld *world, FrogletMemoryStats *stats) {
    if (world == NULL || world->magic != FROGLET_WORLD_MAGIC || stats == NULL || stats->size < 8)
        return false;
    FrogletMemoryStats reading;
    memset(&reading, 0, sizeof reading);
    reading.size = (uint32_t)sizeof reading;
    reading.allocator = world->allocator;
    reading.bytes = world->bytes;
    reading.peak_bytes = world->peak_bytes;
    reading.allocations = world->allocations;
    reading.live_blocks = world->live_blocks;
    reading.failed_allocations = world->failed;
    reading.quota_bytes = world->quota;
    reading.pressure_events = world->pressure_events;
    reading.collector_bytes = world->collector_bytes;
    reading.collections = world->collections;
    reading.cycle_cells_freed = world->cycle_cells_freed;
    reading.candidates_dropped = world->candidates_dropped;
    const int32_t *depths = world == froglet_world_now ? froglet_pool_depth : world->pool_depth;
    for (int32_t index = 0; index < FROGLET_POOL_CLASSES; index++)
        reading.pooled_cells += (uint64_t)depths[index];
    reading.fuel_per_tick = world->fuel_per_tick;
    reading.fuel_spent = world->fuel_spent;
    reading.fuel_exhausted = world->fuel_exhausted;
    reading.heap_committed_bytes = froglet_heap_committed(world);
    reading.trims = world->trims;
    reading.freed_since_trim = world->freed_since_trim;
    uint32_t size = stats->size < sizeof reading ? stats->size : (uint32_t)sizeof reading;
    memcpy(stats, &reading, size);
    stats->size = size;
    return true;
}

FROGLET_RT_API void froglet_world_configure(FrogletWorld *world, const FrogletWorldConfig *config) {
    if (world == NULL || world->magic != FROGLET_WORLD_MAGIC || config == NULL)
        return;
    FrogletSettings settings;
    settings.quota = FROGLET_CONFIG_GET(config, quota_bytes) != 0 ? config->quota_bytes : world->quota;
    settings.pressure_percent = FROGLET_CONFIG_GET(config, pressure_percent) != 0
        ? config->pressure_percent : world->pressure_percent;
    settings.gc_threshold = FROGLET_CONFIG_GET(config, gc_threshold) != 0 ? config->gc_threshold
        : world->gc_adaptive ? 0 : world->gc_threshold;
    settings.pool_capacity = FROGLET_CONFIG_GET(config, pool_capacity) != 0
        ? config->pool_capacity : (uint64_t)world->pool_capacity;
    settings.fail_at = FROGLET_CONFIG_GET(config, fail_at) != 0 ? config->fail_at : world->fail_at;
    settings.fail_one_in = FROGLET_CONFIG_GET(config, fail_one_in) != 0 ? config->fail_one_in : world->fail_one_in;
    settings.fail_seed = FROGLET_CONFIG_GET(config, fail_seed) != 0 ? config->fail_seed : world->random;
    settings.fuel_per_tick = FROGLET_CONFIG_GET(config, fuel_per_tick) != 0
        ? config->fuel_per_tick : world->fuel_per_tick;
    settings.slowdown_percent = FROGLET_CONFIG_GET(config, slowdown_percent) != 0
        ? config->slowdown_percent : world->slowdown_percent;
    settings.gc_budget_ns = FROGLET_CONFIG_GET(config, gc_budget_ns) != 0 ? config->gc_budget_ns : world->gc_budget_ns;
    settings.gc_idle_only = FROGLET_CONFIG_GET(config, gc_idle_only) != 0 ? config->gc_idle_only
        : (uint64_t)world->gc_idle_only;
    settings.trim_threshold = FROGLET_CONFIG_GET(config, trim_threshold_bytes) != 0 ? config->trim_threshold_bytes
        : world->trim_threshold;
    if (FROGLET_CONFIG_GET(config, fail_at) != 0 || FROGLET_CONFIG_GET(config, fail_one_in) != 0)
        world->requests = 0;
    froglet_world_apply(world, &settings);
    if (world == froglet_world_now) {
        froglet_world_store(world);
        froglet_world_load(world);
    }
}

FROGLET_RT_API void froglet_world_set_pressure_handler(FrogletWorld *world, FrogletPressureHandler handler,
        void *context) {
    if (world == NULL || world->magic != FROGLET_WORLD_MAGIC)
        return;
    world->pressure_handler = handler;
    world->pressure_context = context;
}

/* ---- allocating ------------------------------------------------------------------------------------------ */

#if defined(FROGLET_MEM_HEADER)
#define FROGLET_MEM_HEADER_SIZE 16u
#define FROGLET_MEM_HEADER_MAGIC 0xF06E7A11u
#endif

#if defined(FROGLET_SMALL_BLOCKS)
/* The sizes: every eight bytes up to 128, since most cells are that small and a third of them would leave the last eight
 * (what needs an alignment of 16 has a size that is a multiple of it, and so gets it), every sixteen up to 256, then a
 * quarter of the power of two below at a time; from 1,024 on, a line of the processor's cache more: blocks at a multiple
 * of 4,096 bytes from one another share the same few places of the cache (the rows of a table read by column: a third
 * more time). Then, out of order, those of 32 words and of 32 values behind a header of 8 bytes: the nodes of a
 * PersistentList. */
static const uint16_t froglet_small_bytes[FROGLET_SMALL_SIZES] = { 16, 24, 32, 40, 48, 56, 64, 72, 80, 88, 96, 104, 112,
    120, 128, 144, 160, 176, 192, 208, 224, 240, 256, 320, 384, 448, 512, 640, 768, 896, 1024 + 64, 1280 + 64, 1536 + 64,
    1792 + 64, 2048 + 64, 2560 + 64, 3072 + 64, 3584 + 64, 4096 + 64, 5120 + 64, 6144 + 64, 7168 + 64, 8192 + 64,
    10240 + 64, 12288 + 64, 14336 + 64, 16384 + 64, 256 + 16, 512 + 16 };
/* Of a block of 257 to 1,024 bytes, by (size - 257) / 16. */
static const uint8_t froglet_small_above[48] = { 47, 23, 23, 23, 24, 24, 24, 24, 25, 25, 25, 25, 26, 26, 26, 26,
    48, 27, 27, 27, 27, 27, 27, 27, 28, 28, 28, 28, 28, 28, 28, 28,
    29, 29, 29, 29, 29, 29, 29, 29, 30, 30, 30, 30, 30, 30, 30, 30 };

static _Atomic uintptr_t froglet_small_start = UINTPTR_MAX; /* UINTPTR_MAX: not reserved, no block is in it */
#define froglet_small_base atomic_load_explicit(&froglet_small_start, memory_order_relaxed)
static atomic_int froglet_small_state; /* 0: to reserve, 1: being reserved, 2: done, with or without it */
static _Atomic uint64_t froglet_small_used[FROGLET_SMALL_SIZES]; /* bytes of each part handed out in runs */
static atomic_flag froglet_small_lock = ATOMIC_FLAG_INIT;
static void *froglet_small_left[FROGLET_SMALL_SIZES]; /* lists closed worlds left: a block's second word is the next list */

static inline unsigned froglet_small_size_of(size_t size) {
    if (FROGLET_LIKELY(size <= 128))
        return (unsigned)(((size < 16 ? 16 : size) - 1) >> 3) - 1u;
    if (size <= 256)
        return (unsigned)((size - 1) >> 4) + 7u;
    if (size <= 1024)
        return froglet_small_above[(size - 257) >> 4];
    unsigned power = 10;
    while ((size - 1) >> power > 1)
        power++;
    return 31u + 4u * (power - 10u) + ((unsigned)((size - 1) >> (power - 2u)) & 3u);
}

/* Whether a block is a small one: past the range's end the difference is larger, before its start it wraps. */
static inline bool froglet_is_small(const void *block) {
    return (uintptr_t)block - froglet_small_base < (uintptr_t)FROGLET_SMALL_SIZES << FROGLET_SMALL_SHIFT;
}

static inline unsigned froglet_small_index(const void *block) {
    return (unsigned)(((uintptr_t)block - froglet_small_base) >> FROGLET_SMALL_SHIFT);
}

static void froglet_small_pause(void) {
#if defined(_WIN32)
    SwitchToThread();
#else
    sched_yield();
#endif
}

static bool froglet_small_ready(void) {
    int state = atomic_load_explicit(&froglet_small_state, memory_order_acquire);
    if (state == 2)
        return froglet_small_base != UINTPTR_MAX;
    int expected = 0;
    if (!atomic_compare_exchange_strong(&froglet_small_state, &expected, 1)) {
        while (atomic_load_explicit(&froglet_small_state, memory_order_acquire) != 2)
            froglet_small_pause();
        return froglet_small_base != UINTPTR_MAX;
    }
    size_t range = (size_t)FROGLET_SMALL_SIZES << FROGLET_SMALL_SHIFT;
#if defined(_WIN32)
    void *base = VirtualAlloc(NULL, range, MEM_RESERVE, PAGE_READWRITE);
#else
    int flags = MAP_PRIVATE;
#if defined(MAP_ANONYMOUS)
    flags |= MAP_ANONYMOUS;
#else
    flags |= MAP_ANON;
#endif
#if defined(MAP_NORESERVE)
    flags |= MAP_NORESERVE;
#endif
    void *base = mmap(NULL, range, PROT_READ | PROT_WRITE, flags, -1, 0);
    if (base == MAP_FAILED)
        base = NULL;
#endif
    if (base != NULL)
        atomic_store_explicit(&froglet_small_start, (uintptr_t)base, memory_order_relaxed);
    atomic_store_explicit(&froglet_small_state, 2, memory_order_release);
    return base != NULL;
}

/* A block of a size whose list is empty: from the world's run, a list a closed world left, or a new run. NULL when the
 * system gives no more, and the C library is asked then. */
static void *froglet_small_more(FrogletWorld *world, unsigned index) {
    size_t bytes = froglet_small_bytes[index];
    if ((size_t)(world->small_end[index] - world->small_next[index]) >= bytes) {
        void *block = world->small_next[index];
        world->small_next[index] += bytes;
        return block;
    }
    if (!froglet_small_ready())
        return NULL;
    while (atomic_flag_test_and_set_explicit(&froglet_small_lock, memory_order_acquire))
        froglet_small_pause();
    void **left = (void **)froglet_small_left[index];
    if (left != NULL)
        froglet_small_left[index] = left[1];
    atomic_flag_clear_explicit(&froglet_small_lock, memory_order_release);
    if (left != NULL) {
        world->small_free[index] = left[0];
        return left;
    }
    /* Runs of 64 KiB, then twice as large each time, up to a megabyte. */
    size_t run = (size_t)65536 << world->small_run[index];
    uint64_t at = atomic_fetch_add_explicit(&froglet_small_used[index], run, memory_order_relaxed);
    if (at + run > (uint64_t)1 << FROGLET_SMALL_SHIFT)
        return NULL;
    char *start = (char *)(froglet_small_base + ((uintptr_t)index << FROGLET_SMALL_SHIFT) + (uintptr_t)at);
#if defined(_WIN32)
    if (VirtualAlloc(start, run, MEM_COMMIT, PAGE_READWRITE) == NULL)
        return NULL;
#endif
    if (world->small_run[index] < 4)
        world->small_run[index]++;
    world->small_next[index] = start + bytes;
    world->small_end[index] = start + run;
    return start;
}

static inline void *froglet_small_take(FrogletWorld *world, unsigned index) {
    void *block = world->small_free[index];
    if (FROGLET_LIKELY(block != NULL)) {
        world->small_free[index] = *(void **)block;
        return block;
    }
    return froglet_small_more(world, index);
}

/* Hands the small blocks a closing world has left to the threads that go on. */
static void froglet_small_leave(FrogletWorld *world) {
    for (unsigned index = 0; index < FROGLET_SMALL_SIZES; index++) {
        size_t bytes = froglet_small_bytes[index];
        void *list = world->small_free[index];
        while ((size_t)(world->small_end[index] - world->small_next[index]) >= bytes) {
            *(void **)world->small_next[index] = list;
            list = world->small_next[index];
            world->small_next[index] += bytes;
        }
        world->small_free[index] = NULL;
        if (list == NULL)
            continue;
        while (atomic_flag_test_and_set_explicit(&froglet_small_lock, memory_order_acquire))
            froglet_small_pause();
        ((void **)list)[1] = froglet_small_left[index];
        froglet_small_left[index] = list;
        atomic_flag_clear_explicit(&froglet_small_lock, memory_order_release);
    }
}

/* Gives a small block back: to the world's list, or, on a thread without a world, to the shared one. */
static inline void froglet_small_give(FrogletWorld *world, void *block, unsigned index) {
    if (FROGLET_LIKELY(world != NULL)) {
        *(void **)block = world->small_free[index];
        world->small_free[index] = block;
        return;
    }
    while (atomic_flag_test_and_set_explicit(&froglet_small_lock, memory_order_acquire))
        froglet_small_pause();
    ((void **)block)[0] = NULL;
    ((void **)block)[1] = froglet_small_left[index];
    froglet_small_left[index] = block;
    atomic_flag_clear_explicit(&froglet_small_lock, memory_order_release);
}
#endif

static inline size_t froglet_mem_usable(void *block) {
#if defined(FROGLET_USES_MIMALLOC)
    return mi_usable_size(block);
#elif defined(FROGLET_MEM_HEADER)
    uint64_t size;
    memcpy(&size, (char *)block - 8, sizeof size);
    return (size_t)size;
#else
#if defined(FROGLET_SMALL_BLOCKS)
    if (froglet_is_small(block))
        return froglet_small_bytes[froglet_small_index(block)];
#endif
    return FROGLET_SYSTEM_USABLE(block);
#endif
}

#if defined(FROGLET_SMALL_BLOCKS)
/*
 * Large blocks: the C library hands them back to the system one by one, and each page of the next one is then given,
 * zeroed, on its first use, which costs more than filling it, and more again when several threads ask at once. A world
 * keeps the last few it freed and takes them again for a request of at least half their size.
 */
static void *froglet_large_take(FrogletWorld *world, size_t size) {
    unsigned best = FROGLET_LARGE_KEPT;
    for (unsigned at = 0; at < FROGLET_LARGE_KEPT; at++) {
        size_t has = world->large_size[at];
        if (has >= size && has / 2u <= size && (best == FROGLET_LARGE_KEPT || has < world->large_size[best]))
            best = at;
    }
    if (best == FROGLET_LARGE_KEPT)
        return NULL;
    void *block = world->large[best];
    world->large_bytes -= world->large_size[best];
    world->large[best] = NULL;
    world->large_size[best] = 0;
    return block;
}

static void froglet_large_give(FrogletWorld *world, void *block, size_t usable) {
    if (world == NULL || world->limited || usable < FROGLET_LARGE_SMALLEST || usable > FROGLET_LARGE_BYTES) {
        free(block);
        return;
    }
    unsigned at = 0;
    while (at < FROGLET_LARGE_KEPT && world->large[at] != NULL)
        at++;
    while (at == FROGLET_LARGE_KEPT || world->large_bytes + usable > FROGLET_LARGE_BYTES) {
        unsigned old = world->large_oldest++ % FROGLET_LARGE_KEPT;
        if (world->large[old] == NULL)
            continue;
        free(world->large[old]);
        world->large_bytes -= world->large_size[old];
        world->large[old] = NULL;
        world->large_size[old] = 0;
        at = old;
    }
    world->large[at] = block;
    world->large_size[at] = usable;
    world->large_bytes += usable;
}
#endif

/* Whether the world lets `size` more bytes be taken: the quota, then the injected failures. */
static bool froglet_mem_admit(FrogletWorld *world, size_t size) {
    world->requests++;
    if (world->quota != 0 && (size > world->quota || world->bytes > world->quota - size))
        return false;
    if (world->fail_at != 0 && world->requests == world->fail_at)
        return false;
    if (world->fail_one_in != 0) {
        /* xorshift64*: cheap, and the same sequence from the same seed on every platform. */
        uint64_t x = world->random;
        x ^= x >> 12;
        x ^= x << 25;
        x ^= x >> 27;
        world->random = x;
        if ((x * 0x2545F4914F6CDD1Dull) % world->fail_one_in == 0)
            return false;
    }
    return true;
}

static void froglet_mem_taken(FrogletWorld *world, size_t usable) {
    world->bytes += usable;
    if (FROGLET_FLAG_IS(froglet_unnoted) && world->bytes >= world->gc_threshold * 64u)
        froglet_note_cycles();
    if (world->bytes > world->peak_bytes)
        world->peak_bytes = world->bytes;
    if (world->pressure_armed && world->pressure_mark != 0 && world->bytes >= world->pressure_mark) {
        world->pressure_armed = false;
        world->pressure_pending = true;
        world->pressure_unread = true;
        world->pressure_events++;
    }
}

static void froglet_mem_given(FrogletWorld *world, size_t usable) {
    world->bytes = usable > world->bytes ? 0 : world->bytes - usable;
    world->freed_since_trim += usable;
    /* Armed again once the world is a tenth of the mark below it, so a program hovering on the mark is not told
     * on every allocation. */
    if (!world->pressure_armed && world->bytes < world->pressure_mark - world->pressure_mark / 10u)
        world->pressure_armed = true;
}

static void *froglet_mem_raw_alloc(FrogletWorld *world, size_t size, bool zero) {
#if defined(FROGLET_USES_MIMALLOC)
    return zero ? mi_heap_zalloc(world->heap, size) : mi_heap_malloc(world->heap, size);
#else
    (void)world;
#if defined(FROGLET_MEM_HEADER)
    if (size > SIZE_MAX - FROGLET_MEM_HEADER_SIZE)
        return NULL;
    char *base = (char *)(zero ? calloc(1, size + FROGLET_MEM_HEADER_SIZE) : malloc(size + FROGLET_MEM_HEADER_SIZE));
    if (base == NULL)
        return NULL;
    uint32_t magic = FROGLET_MEM_HEADER_MAGIC;
    uint64_t recorded = (uint64_t)size;
    memcpy(base, &magic, sizeof magic);
    memcpy(base + 8, &recorded, sizeof recorded);
    return base + FROGLET_MEM_HEADER_SIZE;
#else
#if defined(FROGLET_SMALL_BLOCKS)
    if (size <= FROGLET_SMALL_LARGEST) {
        void *block = froglet_small_take(world, froglet_small_size_of(size));
        if (block != NULL)
            return zero ? memset(block, 0, size) : block;
    } else if (size >= FROGLET_LARGE_SMALLEST && world->large_bytes != 0) {
        void *block = froglet_large_take(world, size);
        if (block != NULL)
            return zero ? memset(block, 0, size) : block;
    }
#endif
    return zero ? calloc(1, size) : malloc(size);
#endif
#endif
}

#if defined(FROGLET_MEM_HEADER)
static char *froglet_mem_base(void *block) {
    char *base = (char *)block - FROGLET_MEM_HEADER_SIZE;
    uint32_t magic;
    memcpy(&magic, base, sizeof magic);
    if (magic != FROGLET_MEM_HEADER_MAGIC) {
        /* A checking build: a block the runtime did not take is being given back to it, or the reverse. */
        fputs("froglet-rt: froglet_mem_free was given a block froglet_mem_alloc did not make\n", stderr);
        abort();
    }
    return base;
}
#endif

/*
 * A world a worker thread opened by allocating (froglet_world_current, froglet_mem_alloc) is its own: workers share
 * nothing, so when the thread ends nothing can use the world any more, and it is closed then — the collector's
 * reserve, the registry and, with mimalloc, the heap go back. A thread-local destructor does it: pthread's where
 * there is pthread, a fiber-local one on Windows. A world a host opened itself is the host's to close.
 */
#if defined(FROGLET_RT_WORKERS) && !defined(FROGLET_RT_NO_THREAD_EXIT)
#if defined(_WIN32)
static DWORD froglet_world_slot = FLS_OUT_OF_INDEXES;
static INIT_ONCE froglet_world_slot_once = INIT_ONCE_STATIC_INIT;

static void WINAPI froglet_world_thread_exit(void *world) {
    if (world != NULL)
        froglet_world_close((FrogletWorld *)world, NULL, NULL);
}

static BOOL CALLBACK froglet_world_slot_init(PINIT_ONCE once, PVOID parameter, PVOID *context) {
    (void)once;
    (void)parameter;
    (void)context;
    froglet_world_slot = FlsAlloc(froglet_world_thread_exit);
    return TRUE;
}

static void froglet_world_own_by_thread(FrogletWorld *world) {
    InitOnceExecuteOnce(&froglet_world_slot_once, froglet_world_slot_init, NULL, NULL);
    if (froglet_world_slot != FLS_OUT_OF_INDEXES)
        FlsSetValue(froglet_world_slot, world);
}

/* A world closed by hand is no longer the thread's to close. */
static void froglet_world_disown(FrogletWorld *world) {
    if (froglet_world_slot != FLS_OUT_OF_INDEXES && FlsGetValue(froglet_world_slot) == world)
        FlsSetValue(froglet_world_slot, NULL);
}
#else
#include <pthread.h>
static pthread_key_t froglet_world_key;
static pthread_once_t froglet_world_key_once = PTHREAD_ONCE_INIT;
static bool froglet_world_key_ready = false;

static void froglet_world_thread_exit(void *world) {
    if (world != NULL)
        froglet_world_close((FrogletWorld *)world, NULL, NULL);
}

static void froglet_world_key_init(void) {
    froglet_world_key_ready = pthread_key_create(&froglet_world_key, froglet_world_thread_exit) == 0;
}

static void froglet_world_own_by_thread(FrogletWorld *world) {
    pthread_once(&froglet_world_key_once, froglet_world_key_init);
    if (froglet_world_key_ready)
        pthread_setspecific(froglet_world_key, world);
}

/* A world closed by hand is no longer the thread's to close. */
static void froglet_world_disown(FrogletWorld *world) {
    if (froglet_world_key_ready && pthread_getspecific(froglet_world_key) == world)
        pthread_setspecific(froglet_world_key, NULL);
}
#endif
#else
static void froglet_world_own_by_thread(FrogletWorld *world) { (void)world; }
static void froglet_world_disown(FrogletWorld *world) { (void)world; }
#endif

/* The program is about to end: what the world its thread opened holds goes with the process, not cell by cell. With
 * FROGLET_LEAK_REPORT the world closes as it does otherwise, and says what was left. */
FROGLET_RT_API void froglet_process_ends(void) {
    if (froglet_world_now != NULL && getenv("FROGLET_LEAK_REPORT") == NULL)
        froglet_world_disown(froglet_world_now);
}

static FrogletWorld *froglet_world_open_default(void) {
    FrogletWorld *world = froglet_world_open(NULL);
    if (world != NULL)
        froglet_world_own_by_thread(world);
    return world;
}

static FrogletWorld *froglet_mem_world(void) {
    FrogletWorld *world = froglet_world_now;
    return world != NULL ? world : froglet_world_open_default();
}

FROGLET_RT_API void *froglet_mem_alloc(size_t size) {
#if defined(FROGLET_SMALL_BLOCKS)
    /* A small block of a world without limits, from its list: what most requests are. */
    FrogletWorld *here = froglet_world_now;
    if (FROGLET_LIKELY(size - 1 < FROGLET_SMALL_LARGEST && here != NULL && !here->limited)) {
        unsigned index = froglet_small_size_of(size);
        void *block = here->small_free[index];
        if (FROGLET_LIKELY(block != NULL)) {
            here->small_free[index] = *(void **)block;
            here->requests++;
            here->allocations++;
            here->live_blocks++;
            here->bytes += froglet_small_bytes[index];
            if (here->bytes > here->peak_bytes)
                here->peak_bytes = here->bytes;
            return block;
        }
    }
#endif
    FrogletWorld *world = froglet_mem_world();
    if (world == NULL)
        return NULL;
    if (size == 0)
        size = 1;
    void *block = froglet_mem_admit(world, size) ? froglet_mem_raw_alloc(world, size, false) : NULL;
    if (block == NULL) {
        world->failed++;
        return NULL;
    }
    world->allocations++;
    world->live_blocks++;
    froglet_mem_taken(world, froglet_mem_usable(block));
    return block;
}

FROGLET_RT_API void *froglet_mem_calloc(size_t count, size_t size) {
    FrogletWorld *world = froglet_mem_world();
    if (world == NULL)
        return NULL;
    if (size != 0 && count > SIZE_MAX / size) {
        world->failed++;
        return NULL;
    }
    size_t total = count * size == 0 ? 1 : count * size;
    void *block = froglet_mem_admit(world, total) ? froglet_mem_raw_alloc(world, total, true) : NULL;
    if (block == NULL) {
        world->failed++;
        return NULL;
    }
    world->allocations++;
    world->live_blocks++;
    froglet_mem_taken(world, froglet_mem_usable(block));
    return block;
}

FROGLET_RT_API void froglet_mem_free(void *block) {
    if (block == NULL)
        return;
    FrogletWorld *world = froglet_world_now;
#if defined(FROGLET_SMALL_BLOCKS)
    if (FROGLET_LIKELY(froglet_is_small(block))) {
        unsigned index = froglet_small_index(block);
        if (world != NULL) {
            froglet_mem_given(world, froglet_small_bytes[index]);
            if (world->live_blocks > 0)
                world->live_blocks--;
        }
        froglet_small_give(world, block, index);
        return;
    }
#endif
    size_t usable = froglet_mem_usable(block);
    if (world != NULL) {
        froglet_mem_given(world, usable);
        if (world->live_blocks > 0)
            world->live_blocks--;
    }
#if defined(FROGLET_USES_MIMALLOC)
    mi_free(block);
#elif defined(FROGLET_MEM_HEADER)
    free(froglet_mem_base(block));
#elif defined(FROGLET_SMALL_BLOCKS)
    froglet_large_give(world, block, usable);
#else
    free(block);
#endif
}

FROGLET_RT_API void *froglet_mem_realloc(void *block, size_t size) {
    if (block == NULL)
        return froglet_mem_alloc(size);
    FrogletWorld *world = froglet_mem_world();
    if (world == NULL)
        return NULL;
    if (size == 0)
        size = 1;
    size_t before = froglet_mem_usable(block);
    if (size > before && !froglet_mem_admit(world, size - before)) {
        world->failed++;
        return NULL;
    }
    void *moved;
#if defined(FROGLET_USES_MIMALLOC)
    moved = mi_heap_realloc(world->heap, block, size);
#elif defined(FROGLET_MEM_HEADER)
    if (size > SIZE_MAX - FROGLET_MEM_HEADER_SIZE)
        return NULL;
    char *base = (char *)realloc(froglet_mem_base(block), size + FROGLET_MEM_HEADER_SIZE);
    moved = NULL;
    if (base != NULL) {
        uint64_t recorded = (uint64_t)size;
        memcpy(base + 8, &recorded, sizeof recorded);
        moved = base + FROGLET_MEM_HEADER_SIZE;
    }
#elif defined(FROGLET_SMALL_BLOCKS)
    if (froglet_is_small(block)) {
        if (size <= before && size > before / 2)
            return block;
        moved = froglet_mem_raw_alloc(world, size, false);
        if (moved != NULL) {
            memcpy(moved, block, size < before ? size : before);
            froglet_small_give(world, block, froglet_small_index(block));
        }
    } else if (size > before && size >= FROGLET_LARGE_SMALLEST && (moved = froglet_large_take(world, size)) != NULL) {
        memcpy(moved, block, before);
        froglet_large_give(world, block, before);
    } else {
        moved = realloc(block, size);
    }
#else
    moved = realloc(block, size);
#endif
    if (moved == NULL) {
        world->failed++;
        return NULL;
    }
    world->allocations++;
    froglet_mem_given(world, before);
    froglet_mem_taken(world, froglet_mem_usable(moved));
    return moved;
}

/* ---- the leak registry ----------------------------------------------------------------------------------- */

#ifdef FROGLET_TRACK_ALLOCATIONS
#define FROGLET_LEAK_REMOVED ((void *)1)

static size_t froglet_leak_slot(void *cell, size_t capacity) {
    uint64_t key = (uint64_t)(uintptr_t)cell;
    key ^= key >> 33;
    key *= 0xff51afd7ed558ccdull;
    key ^= key >> 33;
    return (size_t)key & (capacity - 1);
}

static bool froglet_leak_grow(FrogletWorld *world) {
    size_t capacity = world->leak_capacity == 0 ? 1024 : world->leak_capacity * 2;
    FrogletLeakEntry *entries = (FrogletLeakEntry *)calloc(capacity, sizeof(FrogletLeakEntry));
    if (entries == NULL)
        return false;
    for (size_t index = 0; index < world->leak_capacity; index++) {
        FrogletLeakEntry entry = world->leaks[index];
        if (entry.cell == NULL || entry.cell == FROGLET_LEAK_REMOVED)
            continue;
        size_t slot = froglet_leak_slot(entry.cell, capacity);
        while (entries[slot].cell != NULL)
            slot = (slot + 1) & (capacity - 1);
        entries[slot] = entry;
    }
    free(world->leaks);
    world->leaks = entries;
    world->leak_capacity = capacity;
    world->leak_used = world->leak_count;
    return true;
}

FROGLET_RT_API void froglet_leak_born(void *cell, const char *type) {
    froglet_profile_born++;
    FrogletWorld *world = froglet_world_now;
    if (world == NULL || cell == NULL)
        return;
    if ((world->leak_used + 1) * 10 >= world->leak_capacity * 7 && !froglet_leak_grow(world)) {
        world->leaks_incomplete = true;
        return;
    }
    size_t slot = froglet_leak_slot(cell, world->leak_capacity);
    while (world->leaks[slot].cell != NULL && world->leaks[slot].cell != FROGLET_LEAK_REMOVED) {
        if (world->leaks[slot].cell == cell)
            break;
        slot = (slot + 1) & (world->leak_capacity - 1);
    }
    if (world->leaks[slot].cell == NULL)
        world->leak_used++;
    if (world->leaks[slot].cell != cell)
        world->leak_count++;
    world->leaks[slot].cell = cell;
    world->leaks[slot].type = type != NULL ? type : "?";
    world->leaks[slot].born = ++world->leak_clock;
}

FROGLET_RT_API void froglet_leak_died(void *cell) {
    FrogletWorld *world = froglet_world_now;
    if (world == NULL || world->leak_capacity == 0 || cell == NULL)
        return;
    size_t slot = froglet_leak_slot(cell, world->leak_capacity);
    while (world->leaks[slot].cell != NULL) {
        if (world->leaks[slot].cell == cell) {
            world->leaks[slot].cell = FROGLET_LEAK_REMOVED;
            world->leak_count--;
            return;
        }
        slot = (slot + 1) & (world->leak_capacity - 1);
    }
}
#endif

/*
 * The cells alive in the world that were born after `mark` (0: all), counted by type and reported as one
 * "<count> <type>" line each, most numerous first, equal counts in the order their first cell was born (never in the
 * registry's, which follows addresses and changes from one build to the next). Returns how many there are. A build without
 * FROGLET_TRACK_ALLOCATIONS keeps no registry: it reports that, and returns UINT64_MAX.
 */
static uint64_t froglet_leak_lines(FrogletWorld *world, uint64_t mark, void (*line)(void *context, const char *text),
        void *context) {
#ifdef FROGLET_TRACK_ALLOCATIONS
    typedef struct { const char *type; uint64_t count; uint64_t first; } Tally;
    Tally tallies[64];
    size_t kinds = 0;
    uint64_t total = 0, other = 0;
    for (size_t index = 0; index < world->leak_capacity; index++) {
        FrogletLeakEntry entry = world->leaks[index];
        if (entry.cell == NULL || entry.cell == FROGLET_LEAK_REMOVED || entry.born <= mark)
            continue;
        total++;
        size_t at = 0;
        while (at < kinds && tallies[at].type != entry.type && strcmp(tallies[at].type, entry.type) != 0)
            at++;
        if (at == kinds) {
            if (kinds == sizeof tallies / sizeof tallies[0]) {
                other++;
                continue;
            }
            tallies[kinds].type = entry.type;
            tallies[kinds].count = 0;
            tallies[kinds].first = entry.born;
            kinds++;
        }
        tallies[at].count++;
        if (entry.born < tallies[at].first)
            tallies[at].first = entry.born;
    }
    if (line != NULL) {
        for (size_t done = 0; done < kinds; done++) {
            size_t best = done;
            for (size_t at = done + 1; at < kinds; at++)
                if (tallies[at].count > tallies[best].count
                        || (tallies[at].count == tallies[best].count && tallies[at].first < tallies[best].first))
                    best = at;
            Tally swap = tallies[done];
            tallies[done] = tallies[best];
            tallies[best] = swap;
            char text[160];
            snprintf(text, sizeof text, "%llu %s", (unsigned long long)tallies[done].count, tallies[done].type);
            line(context, text);
        }
        if (other != 0) {
            char text[96];
            snprintf(text, sizeof text, "%llu of other types", (unsigned long long)other);
            line(context, text);
        }
        if (world->leaks_incomplete)
            line(context, "(the registry ran out of memory: some cells are not listed)");
    }
    return total;
#else
    (void)world;
    (void)mark;
    if (line != NULL)
        line(context, "(per-type counts need a build with FROGLET_TRACK_ALLOCATIONS)");
    return UINT64_MAX;
#endif
}

FROGLET_RT_API uint64_t froglet_leak_mark(void) {
#ifdef FROGLET_TRACK_ALLOCATIONS
    FrogletWorld *world = froglet_world_current();
    return world != NULL ? world->leak_clock : 0;
#else
    return 0;
#endif
}

/* Defined with the collector, below. */
FROGLET_RT_API uint64_t froglet_gc_collect(void);

/*
 * "This block does not leak": the cycles are collected, then every cell born since `mark` and still alive is
 * reported. Returns how many; 0 means the block left nothing behind.
 */
FROGLET_RT_API uint64_t froglet_leak_check(uint64_t mark, void (*line)(void *context, const char *text),
        void *context) {
    FrogletWorld *world = froglet_world_current();
    if (world == NULL)
        return UINT64_MAX;
    froglet_gc_collect();
    return froglet_leak_lines(world, mark, line, context);
}

static void froglet_leak_to_stderr(void *context, const char *text) {
    (void)context;
    fprintf(stderr, "froglet-rt: leak: %s\n", text);
}

/*
 * Hands every pooled cell back to the world's heap. A host that is shutting a runtime down, or one measuring a
 * footprint, wants the pool empty; a program that is still running does not need to call this.
 */
FROGLET_RT_API void froglet_pool_drain(void) {
    for (int32_t class_index = 0; class_index < FROGLET_POOL_CLASSES; class_index++) {
        FrogletRecord *cell = froglet_pool[class_index];
        while (cell != NULL) {
            FrogletRecord *next = *froglet_pool_link(cell);
            froglet_mem_free(cell);
            cell = next;
        }
        froglet_pool[class_index] = NULL;
        froglet_pool_depth[class_index] = 0;
    }
}

/* ==== native-objects: releasing dead cells, and the cycle collector ======================================
 *
 * Reference counting frees everything that is not on a cycle, and the moment it becomes garbage. What it
 * cannot free is a group of cells that only point at each other: two objects whose fields name each other, a
 * closure whose captured cell holds the closure. FROGLET_SPEC.md §2.7 confines those to one partition — class
 * fields, mutable lists, capture cells — and this is the collector for it: Bacon and Rajan's synchronous
 * cycle collection ("Concurrent Cycle Collection in Reference Counted Systems", ECOOP 2001), by trial
 * deletion.
 *
 * A cell whose count drops without reaching zero might be what keeps a cycle alive, so it is remembered —
 * coloured purple and put in the root buffer — if it is a kind that can be on a cycle at all. When the buffer
 * fills, and when the unit's entry point returns, the collector subtracts every count that comes from inside
 * the subgraph reachable from those roots (mark gray); whatever is left with a count of zero is held only from
 * inside it, anything with a count left is reachable from outside, and so is everything it reaches (scan black,
 * which puts the counts back); the cells still gray are freed. A cell that cannot be on a cycle is never
 * traversed: the collector releases it the ordinary way when a cell holding it is freed.
 *
 * What makes "cannot be on a cycle" safe to decide statically is the type graph: the compiler marks a cell
 * cyclic when its type can reach itself through field, element and capture types (Any reaching everything),
 * which is a property every value of the type has. A cell marked acyclic therefore cannot reach back to
 * anything that reaches it, and leaving it out of the traversal leaves no count unaccounted for.
 *
 * Everything here runs on the runtime's one thread, as the rest of the runtime does.
 * --------------------------------------------------------------------------------------------------------- */

/* Every kind of cell keeps its count first, as an int32_t. */
static int32_t *froglet_count_of(void *cell) { return (int32_t *)cell; }

static uint8_t *froglet_state_of(void *cell, uint8_t type) { return froglet_collector_state(cell, type); }

static uint8_t froglet_color(void *cell, uint8_t type) { return *froglet_state_of(cell, type) & FROGLET_COLOR_MASK; }

static void froglet_set_color(void *cell, uint8_t type, uint8_t color) {
    uint8_t *state = froglet_state_of(cell, type);
    *state = (uint8_t)((*state & ~FROGLET_COLOR_MASK) | color);
}

/*
 * Visits a cell's children. With `cyclic_only`, only the children that can be on a cycle — the ones trial
 * deletion counts; without it, the others — the ones a freed cell still has to release normally.
 */
typedef void (*FrogletVisit)(void *context, void *cell, uint8_t type);

static inline FROGLET_ALWAYS_INLINE void froglet_visit_value(FrogletValue value, bool cyclic_only, FrogletVisit visit, void *context) {
    if (!froglet_is_reference(value))
        return;
    bool cyclic = (value.auxiliary & FROGLET_AUX_CYCLIC) != 0;
    if (cyclic == cyclic_only)
        visit(context, value.payload.reference, value.kind);
}

/*
 * A sorted collection's counted keys, values and separators, node by node. A separator counts the String it
 * copies, so a dead tree's separators are released with its keys; a key or a separator is never on a cycle —
 * an Int or a String — and only a value of any kind can be.
 */
static void froglet_visit_sorted(FrogletSortedNode *node, const FrogletSortedDef *definition, bool cyclic_only,
        FrogletVisit visit, void *context) {
    bool keys = froglet_sorted_counted_keys(definition);
    if (node->leaf) {
        bool values = froglet_sorted_counted_values(definition);
        for (int32_t index = 0; index < node->count; index++) {
            FrogletValue part;
            if (keys)
                froglet_visit_value(froglet_part_read(definition->key_kind, froglet_sorted_key(node, definition, index)),
                    cyclic_only, visit, context);
            if (values) {
                memcpy(&part, froglet_sorted_value(node, definition, index), sizeof part);
                froglet_visit_value(part, cyclic_only, visit, context);
            }
        }
        return;
    }
    for (int32_t index = 0; index < node->count; index++) {
        if (keys && index + 1 < node->count)
            froglet_visit_value(froglet_part_read(definition->key_kind, froglet_sorted_key(node, definition, index)),
                cyclic_only, visit, context);
        froglet_visit_sorted(froglet_sorted_children(node, definition)[index], definition, cyclic_only, visit, context);
    }
}

/* A sorted collection's nodes given back, nothing more: their counts have been dealt with. */
static void froglet_free_sorted_nodes(FrogletSortedNode *node, const FrogletSortedDef *definition) {
    if (!node->leaf) {
        for (int32_t index = 0; index < node->count; index++)
            froglet_free_sorted_nodes(froglet_sorted_children(node, definition)[index], definition);
    }
    froglet_mem_free(node);
}

/* What is done with a cell of the kind `type`: written once in froglet_visit_children, for the kinds every program may have,
 * and once in each family's own function. The same of froglet_free_known and froglet_free_cell. */
static inline FROGLET_ALWAYS_INLINE void froglet_visit_known(
        void *cell, uint8_t type, bool cyclic_only, FrogletVisit visit, void *context) {
    switch (type) {
        case FROGLET_RECORD:
        case FROGLET_ENUM:
        case FROGLET_ERROR: /* a boxed Error is a record-layout cell */ {
            FrogletRecord *record = (FrogletRecord *)cell;
            if (froglet_definition_of(record)->slots != NULL)
                return;
            for (int32_t index = 0; index < froglet_field_count_of(record); index++)
                froglet_visit_value(froglet_record_part(record, index), cyclic_only, visit, context);
            return;
        }
        case FROGLET_LIST: {
            FrogletList *list = (FrogletList *)cell;
            if (!list->definition->holds_references)
                return;
            for (int64_t index = 0; index < list->count; index++)
                froglet_visit_value(froglet_list_lent(list, index), cyclic_only, visit, context);
            return;
        }
        case FROGLET_OBJECT: {
            FrogletObject *object = (FrogletObject *)cell;
            const FrogletClassDef *klass = froglet_class_of(object);
            for (uint16_t index = 0; index < klass->reference_count; index++)
                froglet_visit_value(froglet_reference_part(object, index), cyclic_only, visit, context);
            return;
        }
        case FROGLET_FUNCTION: {
            FrogletClosure *closure = (FrogletClosure *)cell;
            for (int32_t index = 0; index < closure->definition->capture_count; index++) {
                FrogletCell *capture = closure->captures[index];
                if (capture != NULL && capture->dynamic == cyclic_only)
                    visit(context, capture, FROGLET_CAPTURE_CELL);
            }
            return;
        }
        case FROGLET_DEQUE: {
            FrogletDeque *deque = (FrogletDeque *)cell;
            if (!deque->definition->holds_references)
                return;
            for (int64_t position = 0; position < deque->count; position++) {
                FrogletValue item;
                memcpy(&item, froglet_deque_at(deque, deque->definition, position), sizeof item);
                froglet_visit_value(item, cyclic_only, visit, context);
            }
            return;
        }
        case FROGLET_SLOT_MAP: {
            FrogletSlotMap *slots = (FrogletSlotMap *)cell;
            if (!slots->definition->holds_references)
                return;
            for (int64_t position = 0; position < slots->count; position++) {
                FrogletValue item;
                memcpy(&item, froglet_slots_at(slots, slots->definition, position), sizeof item);
                froglet_visit_value(item, cyclic_only, visit, context);
            }
            return;
        }
        case FROGLET_PRIORITY_QUEUE: {
            FrogletPriorityQueue *queue = (FrogletPriorityQueue *)cell;
            const FrogletQueueDef *definition = queue->definition;
            if (!definition->item->holds_references)
                return;
            for (int64_t index = 0; index < queue->count; index++) {
                FrogletValue item;
                memcpy(&item, froglet_queue_entry(queue->entries, definition, index) + definition->item_offset,
                    sizeof item);
                froglet_visit_value(item, cyclic_only, visit, context);
            }
            return;
        }
        case FROGLET_SORTED_SET:
        case FROGLET_SORTED_MAP: {
            FrogletSortedTree *tree = (FrogletSortedTree *)cell;
            if (tree->root != NULL)
                froglet_visit_sorted(tree->root, tree->definition, cyclic_only, visit, context);
            return;
        }
        /* A persistent collection leads to its nodes, and each node to what it holds. An unmarked one is never visited. */
        case FROGLET_PERSISTENT_LIST: {
            FrogletPersistentList *list = (FrogletPersistentList *)cell;
            if (!cyclic_only || !list->definition->holds_references)
                return;
            if (list->root != NULL)
                visit(context, list->root, FROGLET_VECTOR_NODE);
            if (list->tail != NULL)
                visit(context, list->tail, FROGLET_VECTOR_NODE);
            return;
        }
        case FROGLET_VECTOR_NODE: {
            FrogletVectorNode *node = (FrogletVectorNode *)cell;
            if (node->leaf == 2) {
                for (int index = 0; index < node->count; index++)
                    froglet_visit_value(((FrogletValue *)(void *)froglet_vector_elements(node))[index], cyclic_only, visit, context);
            } else if (node->leaf == 0 && cyclic_only) {
                for (int index = 0; index < FROGLET_VECTOR_WIDTH; index++) {
                    if (froglet_vector_children(node)[index] != NULL)
                        visit(context, froglet_vector_children(node)[index], FROGLET_VECTOR_NODE);
                }
            }
            return;
        }
        case FROGLET_PERSISTENT_MAP: {
            FrogletPersistentMap *map = (FrogletPersistentMap *)cell;
            if (cyclic_only && map->root != NULL && froglet_champ_cyclic(map->definition))
                visit(context, map->root, FROGLET_CHAMP_NODE);
            return;
        }
        case FROGLET_CHAMP_NODE: {
            FrogletChampNode *node = (FrogletChampNode *)cell;
            size_t size = (size_t)(node->shape & 7u) * 8u, value = (size_t)(node->shape >> 3 & 7u) * 8u;
            const char *entry = (const char *)(froglet_champ_nodes(node) + node->node_count);
            for (int16_t index = 0; index < node->data_count; index++, entry += size) {
                FrogletValue part;
                /* A counted key of 8 bytes is a String's cell. */
                if (node->shape & 64u)
                    froglet_visit_value(froglet_part_read(value == 8 ? FROGLET_MAP_TEXT : FROGLET_MAP_ANY, entry), cyclic_only,
                        visit, context);
                if (node->shape & 128u) {
                    memcpy(&part, entry + value, sizeof part);
                    froglet_visit_value(part, cyclic_only, visit, context);
                }
            }
            for (int16_t index = 0; cyclic_only && index < node->node_count; index++)
                visit(context, froglet_champ_nodes(node)[index], FROGLET_CHAMP_NODE);
            return;
        }
        case FROGLET_SET: /* a set is a map cell without values: its keys are visited below */
        case FROGLET_MAP: {
            /* A live entry's key and value, when the layout counts them: Strings and values of any kind. */
            FrogletMap *map = (FrogletMap *)cell;
            const FrogletMapDef *definition = map->definition;
            bool keys = froglet_map_counted(definition->key_kind);
            bool values = froglet_map_counted(definition->value_kind);
            if ((!keys && !values) || (cyclic_only && map->quiet != 0))
                return;
            for (int64_t slot = 0; slot < map->used; slot++) {
                if (!froglet_map_alive(map, definition, slot))
                    continue;
                if (keys)
                    froglet_visit_value(froglet_map_key_value(map, slot), cyclic_only, visit, context);
                if (values)
                    froglet_visit_value(*froglet_map_value_value(map, slot), cyclic_only, visit, context);
            }
            return;
        }
        default: {
            FrogletCell *capture = (FrogletCell *)cell;
            if (capture->dynamic)
                froglet_visit_value(capture->as.value, cyclic_only, visit, context);
            return;
        }
    }
}

FROGLET_RT_API void froglet_family_missing(void) {
    fputs("Internal error: the runtime has a collection of a kind that the program never made.\n", stderr);
    fflush(stderr);
    abort();
}

/* The family of a cell that is a collection of one or a node of a persistent one; NULL for any other cell. */
static inline FROGLET_ALWAYS_INLINE const FrogletFamily *froglet_family_of_cell(uint8_t type) {
    switch (type) {
        case FROGLET_DEQUE:
        case FROGLET_PRIORITY_QUEUE:
        case FROGLET_PERSISTENT_LIST:
        case FROGLET_PERSISTENT_MAP:
        case FROGLET_SORTED_SET:
        case FROGLET_SORTED_MAP:
        case FROGLET_SLOT_MAP:
            return froglet_family_of(type);
        case FROGLET_VECTOR_NODE:
            return froglet_family_of(FROGLET_PERSISTENT_LIST);
        case FROGLET_CHAMP_NODE:
            return froglet_family_of(FROGLET_PERSISTENT_MAP);
        default:
            return NULL;
    }
}

static void froglet_visit_children(void *cell, uint8_t type, bool cyclic_only, FrogletVisit visit, void *context) {
    const FrogletFamily *family = froglet_family_of_cell(type);
    if (family != NULL)
        family->visit(cell, type, cyclic_only, visit, context);
    else
        froglet_visit_known(cell, type, cyclic_only, visit, context);
}

/*
 * The same, written in each pass of the collector with the visit it does: of a record, a list or an object, which nearly all
 * the cells of a cycle are.
 */
static inline FROGLET_ALWAYS_INLINE void froglet_visit_each(
        void *cell, uint8_t type, bool cyclic_only, FrogletVisit visit, void *context) {
    if (type == FROGLET_RECORD || type == FROGLET_ENUM) {
        FrogletRecord *record = (FrogletRecord *)cell;
        if (froglet_definition_of(record)->slots != NULL)
            return;
        for (int32_t index = 0; index < froglet_field_count_of(record); index++)
            froglet_visit_value(froglet_record_part(record, index), cyclic_only, visit, context);
    } else if (type == FROGLET_LIST) {
        FrogletList *list = (FrogletList *)cell;
        if (!list->definition->holds_references)
            return;
        for (int64_t index = 0; index < list->count; index++)
            froglet_visit_value(froglet_list_lent(list, index), cyclic_only, visit, context);
    } else if (type == FROGLET_OBJECT) {
        FrogletObject *object = (FrogletObject *)cell;
        const FrogletClassDef *klass = froglet_class_of(object);
        for (uint16_t index = 0; index < klass->reference_count; index++)
            froglet_visit_value(froglet_reference_part(object, index), cyclic_only, visit, context);
    } else {
        froglet_visit_children(cell, type, cyclic_only, visit, context);
    }
}

/* Gives a cell's memory back, nothing more: its counts have been dealt with by whoever calls this. */
static inline FROGLET_ALWAYS_INLINE void froglet_free_known(void *cell, uint8_t type) {
    switch (type) {
        case FROGLET_RECORD:
        case FROGLET_ENUM:
        case FROGLET_ERROR: /* a boxed Error is a record-layout cell */
            froglet_cell_give_back(cell, froglet_cell_size(froglet_definition_of((FrogletRecord *)cell)));
            return;
        case FROGLET_LIST: {
            FrogletList *list = (FrogletList *)cell;
            if (list->items != (void *)(list + 1))
                froglet_mem_free(list->items);
            froglet_cell_give_back(list, froglet_list_block_size(list->definition, list->inline_capacity));
            return;
        }
        case FROGLET_OBJECT:
            froglet_cell_give_back(cell, froglet_class_of((FrogletObject *)cell)->cell_size);
            return;
        case FROGLET_FUNCTION:
            froglet_cell_give_back(cell,
                froglet_closure_size(((FrogletClosure *)cell)->definition->capture_count));
            return;
        case FROGLET_MAP:
        case FROGLET_SET:
            /* NULL already when the map's count reached zero while it was listed; froglet_release_map. */
            froglet_mem_free(((FrogletMap *)cell)->entries);
            froglet_cell_give_back(cell, sizeof(FrogletMap));
            return;
        /* The same for the other collections: their storage is NULL already if they died while listed. */
        case FROGLET_DEQUE:
            froglet_mem_free(((FrogletDeque *)cell)->items);
            froglet_cell_give_back(cell, sizeof(FrogletDeque));
            return;
        case FROGLET_PRIORITY_QUEUE:
            froglet_mem_free(((FrogletPriorityQueue *)cell)->entries);
            froglet_cell_give_back(cell, sizeof(FrogletPriorityQueue));
            return;
        case FROGLET_SORTED_SET:
        case FROGLET_SORTED_MAP: {
            FrogletSortedTree *tree = (FrogletSortedTree *)cell;
            if (tree->root != NULL)
                froglet_free_sorted_nodes(tree->root, tree->definition);
            froglet_cell_give_back(cell, sizeof(FrogletSortedTree));
            return;
        }
        case FROGLET_SLOT_MAP:
            froglet_slots_free_storage((FrogletSlotMap *)cell);
            froglet_cell_give_back(cell, sizeof(FrogletSlotMap));
            return;
        /* A persistent collection's nodes are cells of their own. */
        case FROGLET_VECTOR_NODE:
        case FROGLET_CHAMP_NODE:
            froglet_mem_free(cell);
            return;
        case FROGLET_PERSISTENT_LIST:
            froglet_cell_give_back(cell, sizeof(FrogletPersistentList));
            return;
        case FROGLET_PERSISTENT_MAP:
            froglet_mem_free(((FrogletPersistentMap *)cell)->flattened);
            froglet_cell_give_back(cell, sizeof(FrogletPersistentMap));
            return;
        default:
            froglet_cell_give_back(cell, sizeof(FrogletCell));
            return;
    }
}

static void froglet_free_cell(void *cell, uint8_t type) {
    const FrogletFamily *family = froglet_family_of_cell(type);
    if (family != NULL)
        family->free_cell(cell, type);
    else
        froglet_free_known(cell, type);
}

/* Each family's own functions. NODE: the type of a persistent collection's nodes, KIND again for the others. */
#define FROGLET_FAMILY_FUNCTIONS(NAME, KIND, NODE) \
    static void froglet_family_##NAME##_release(FrogletValue value) { \
        value.kind = KIND; \
        froglet_release_known(value); \
    } \
    static void froglet_family_##NAME##_visit(void *cell, uint8_t type, bool cyclic_only, FrogletVisit visit, void *context) { \
        froglet_visit_known(cell, type == NODE ? NODE : KIND, cyclic_only, visit, context); \
    } \
    static void froglet_family_##NAME##_free(void *cell, uint8_t type) { froglet_free_known(cell, type == NODE ? NODE : KIND); } \
    static void froglet_family_##NAME##_display(void *display, FrogletValue value, int depth) { \
        value.kind = KIND; \
        froglet_display_known((FrogletDisplay *)display, value, depth); \
    }
#ifdef FROGLET_RT_WORKERS
#define FROGLET_FAMILY_READ(NAME) froglet_family_##NAME##_read
#define FROGLET_FAMILY_READS(NAME) static FrogletValue froglet_family_##NAME##_read(void *reader, uint8_t auxiliary, FrogletStatus *status);
#else
#define FROGLET_FAMILY_READ(NAME) NULL
#define FROGLET_FAMILY_READS(NAME)
#endif
#define FROGLET_FAMILY(NAME, KIND) \
    FROGLET_FAMILY_FUNCTIONS(NAME, KIND, KIND) \
    FROGLET_FAMILY_READS(NAME) \
    FROGLET_RT_API const FrogletFamily froglet_family_##NAME = { froglet_family_##NAME##_release, froglet_family_##NAME##_visit, froglet_family_##NAME##_free, \
        froglet_family_##NAME##_display, NULL, NULL, FROGLET_FAMILY_READ(NAME) };
#define FROGLET_PERSISTENT_FAMILY(NAME, KIND, NODE) \
    FROGLET_FAMILY_FUNCTIONS(NAME, KIND, NODE) \
    static bool froglet_family_##NAME##_equals(FrogletValue left, FrogletValue right) { \
        left.kind = right.kind = KIND; \
        return froglet_persistent_equals(left, right); \
    } \
    static uint64_t froglet_family_##NAME##_hash(FrogletValue value) { \
        value.kind = KIND; \
        return froglet_persistent_hash(value); \
    } \
    FROGLET_RT_API const FrogletFamily froglet_family_##NAME = { froglet_family_##NAME##_release, froglet_family_##NAME##_visit, froglet_family_##NAME##_free, \
        froglet_family_##NAME##_display, froglet_family_##NAME##_equals, froglet_family_##NAME##_hash, NULL };
FROGLET_FAMILY(deque, FROGLET_DEQUE)
FROGLET_FAMILY(queue, FROGLET_PRIORITY_QUEUE)
FROGLET_FAMILY(sorted_set, FROGLET_SORTED_SET)
FROGLET_FAMILY(sorted_map, FROGLET_SORTED_MAP)
FROGLET_FAMILY(slots, FROGLET_SLOT_MAP)
FROGLET_PERSISTENT_FAMILY(vector, FROGLET_PERSISTENT_LIST, FROGLET_VECTOR_NODE)
FROGLET_PERSISTENT_FAMILY(champ, FROGLET_PERSISTENT_MAP, FROGLET_CHAMP_NODE)
FROGLET_RT_API const FrogletFamily *froglet_families[FROGLET_SLOT_MAP - FROGLET_DEQUE + 1] = { NULL };

/* ---- releasing a dead cell -------------------------------------------------------------------------------
 * A cell whose count reached zero gives back the counts it holds, which may kill more cells. They are queued
 * rather than freed by recursion, so a long chain of objects is freed in a loop instead of overflowing the
 * stack in the one place a program has already finished with the data. The queue is the world's (froglet-rt-mem.h),
 * reserved when the world opened; if the system refuses it more room, the cell is released at once, by recursion —
 * the one case where a very long chain could still go deep, and never a reason to stop the process. */

#ifdef FROGLET_TRACK_ALLOCATIONS
FROGLET_RT_API FROGLET_RT_TLS uint64_t froglet_cycle_candidates = 0;
FROGLET_RT_API FROGLET_RT_TLS uint64_t froglet_cycle_collections = 0;
#define FROGLET_ON_CANDIDATE() do { froglet_cycle_candidates++; } while (0)
#define FROGLET_ON_COLLECTION() do { froglet_cycle_collections++; } while (0)
#else
#define FROGLET_ON_CANDIDATE() ((void)0)
#define FROGLET_ON_COLLECTION() ((void)0)
#endif

FROGLET_RT_API FROGLET_RT_TLS size_t froglet_cycle_root_count = 0;
FROGLET_RT_API bool froglet_persistent_cycles = false;

void froglet_place_broken(void) {
    fputs("Internal error: a value of the wrong kind for the place it goes to.\n", stderr);
    fflush(stderr);
    abort();
}

static void froglet_release_slot(FrogletValue *slot) {
    FrogletValue value = *slot;
    *slot = froglet_null();
    froglet_release_child(value);
}

static void froglet_finish_dead(void *cell, uint8_t type) {
    /* A record or a list taken off the queue is released the ordinary way; whatever it holds that dies in turn
     * comes back here through froglet_release_dead, queued behind it, so nesting never deepens the stack. */
    switch (type) {
        case FROGLET_RECORD:
        case FROGLET_ENUM:
        case FROGLET_ERROR:
            froglet_release_cell((FrogletRecord *)cell);
            return;
        case FROGLET_LIST:
            froglet_release_list((FrogletList *)cell);
            return;
        case FROGLET_MAP:
        case FROGLET_SET:
            froglet_release_map((FrogletMap *)cell);
            return;
        default:
            if (FROGLET_IS_FAMILY_KIND(type)) {
                froglet_family_of(type)->release(froglet_collection_value(cell, type));
                return;
            }
            break;
    }
    switch (type) {
        case FROGLET_OBJECT: {
            FrogletObject *object = (FrogletObject *)cell;
            const FrogletClassDef *klass = froglet_class_of(object);
            for (uint16_t index = 0; index < klass->reference_count; index++) {
                FrogletValue field = froglet_reference_part(object, index);
                froglet_reference_clear(object, index);
                froglet_release_child(field);
            }
            if (klass->order == FROGLET_CLASS_OF_FOREIGN)
                ((void (*)(FrogletObject *))klass->methods[0])(object);
#ifdef FROGLET_RT_WORKERS
            froglet_workers_object_dead(object);
#endif
            break;
        }
        case FROGLET_FUNCTION: {
            FrogletClosure *closure = (FrogletClosure *)cell;
            for (int32_t index = 0; index < closure->definition->capture_count; index++)
                froglet_cell_release(&closure->captures[index]);
            break;
        }
        default: {
            FrogletCell *capture = (FrogletCell *)cell;
            if (capture->dynamic)
                froglet_release_slot(&capture->as.value);
            break;
        }
    }

    /* A cell the collector still lists is freed by the collector, which would otherwise hold a pointer to
     * memory already handed to someone else. */
    uint8_t *state = froglet_state_of(cell, type);
    if (*state & FROGLET_BUFFERED) {
        *state = FROGLET_BUFFERED | FROGLET_BLACK;
        return;
    }
    froglet_free_cell(cell, type);
}

/* How many cells release one another by calls before the queue takes the next. */
#ifndef FROGLET_RELEASE_DEPTH
#define FROGLET_RELEASE_DEPTH 32u
#endif

/* Releases what a dead cell holds, and the cell. What dies in turn does so at once, a few calls deep, then waits in the queue: a
 * long chain does not fill the stack, and a list of a million objects does not fill the queue. */
static void froglet_queue_dead(void *cell, uint8_t type) {
    FrogletWorld *world = froglet_world_current();
    if (world == NULL) {
        froglet_finish_dead(cell, type);
        return;
    }
    if (world->releasing) {
        if (world->release_depth < FROGLET_RELEASE_DEPTH && !world->collecting) {
            world->release_depth++;
            froglet_finish_dead(cell, type);
            world->release_depth--;
        } else if (!froglet_nodes_push(&world->dying, cell, type)) {
            froglet_finish_dead(cell, type);
        }
        return;
    }
    world->releasing = true;
    froglet_finish_dead(cell, type);
    while (world->dying.count > 0) {
        FrogletNode node = world->dying.items[--world->dying.count];
        froglet_finish_dead(froglet_node_cell(node), froglet_node_type(node));
    }
    world->releasing = false;
}

FROGLET_RT_API void froglet_release_dead(FrogletValue value) {
    switch (value.kind) {
        /* Records and lists too: a dying cell's children reach here, and the queue is what keeps a long chain
         * through any field (`record Node { next: Node?, value: Int }`), or lists nested in lists, from recursing
         * once per link. */
        case FROGLET_OBJECT:
        case FROGLET_FUNCTION:
        case FROGLET_LIST:
        case FROGLET_MAP:
        case FROGLET_SET:
        case FROGLET_RECORD:
        case FROGLET_ENUM:
        case FROGLET_ERROR: /* a boxed Error is a record-layout cell */
            froglet_queue_dead(value.payload.reference, value.kind);
            return;
        case FROGLET_STRING:
            froglet_release_text_or_map(value);
            return;
        default:
            if (FROGLET_IS_FAMILY_KIND(value.kind))
                froglet_queue_dead(value.payload.reference, value.kind);
            return;
    }
}

FROGLET_RT_API void froglet_cell_dead(FrogletCell *cell) {
    froglet_queue_dead(cell, FROGLET_CAPTURE_CELL);
}

/* ---- the root buffer ------------------------------------------------------------------------------------ */

static uint64_t froglet_collect_some(FrogletWorld *world, size_t limit);

/* How far the adaptive threshold may rise above the world's own: 4096 roots become at most 262 144, 2 MB of buffer. */
#ifndef FROGLET_GC_GROWTH_LIMIT
#define FROGLET_GC_GROWTH_LIMIT 64u
#endif

/*
 * After a collection the root buffer's fill triggered. Trial deletion walks everything reachable from each root, so
 * a program that keeps a large structure alive while it drops counts into it (a parser building its tree: every
 * token and node it lets go of a reference to) pays a walk of the live structure per collection and gets nothing
 * back. When a collection frees fewer cells than a quarter of the roots it was given, the threshold doubles, up to
 * FROGLET_GC_GROWTH_LIMIT times the world's; one that frees more brings it back, so a program that does make
 * cyclic garbage is collected as often as before. Only for a world given no threshold of its own (neither the
 * host's config nor FROGLET_GC_THRESHOLD). The self-hosted compiler's native parse of 4 files: 138 ms -> 124 ms.
 *
 * The threshold also follows the walk: a collection that walked W cells it did not free lets at least W / 2 candidates
 * in before the next, so the walks cost at most two live cells per candidate and a program with a large live heap
 * stays linear (FletVm running the self-hosted compiler over 1 200 functions: 87 s at the fixed ceiling of 262 144
 * roots, 28 s now). The buffer that takes them is at most 4 bytes per cell walked. The cells it freed do not count:
 * each is walked once, and a program that only makes cycles of more than two cells would otherwise wait longer after
 * each collection, and hold a part of all it ever made.
 */
static void froglet_gc_adapt(FrogletWorld *world, size_t offered, uint64_t freed) {
    if (!world->gc_adaptive)
        return;
    uint64_t live = world->gc_threshold;
    if (freed * 4u < offered) {
        uint64_t ceiling = world->gc_threshold * FROGLET_GC_GROWTH_LIMIT;
        live = world->gc_threshold_live * 2u;
        if (live > ceiling)
            live = ceiling;
    }
    /* The next collection waits for half as many candidates as this one walked cells that are still there. */
    uint64_t left = world->gc_last_walked > freed ? world->gc_last_walked - freed : 0;
    if (left / 2u > live)
        live = left / 2u;
    world->gc_threshold_live = live;
    froglet_gc_threshold_now = live;
}

/*
 * After a collection of all the candidates of a world that held `before` bytes. A candidate can stand for a great deal: a
 * page and its thousand rows are one, and four thousand such pages would wait for the threshold. So a collection also
 * runs once the world holds twice what the last one left, or three times when that one gave back less than a quarter:
 * a program whose memory only grows walks it a few times in all, not at each step.
 */
static void froglet_gc_measure(FrogletWorld *world, uint64_t before) {
    if (!world->gc_adaptive || world->gc_idle_only)
        return;
    uint64_t left = world->bytes;
    uint64_t next = left * (before > left && before - left >= before / 4u ? 2u : 3u);
    world->gc_bytes_next = next > FROGLET_GC_BYTES_FLOOR ? next : FROGLET_GC_BYTES_FLOOR;
}

/*
 * Whether an object, a record, a map or a short list holds, now, something that can be on a cycle. When it does not, it is on none, and
 * need not be remembered: a cycle becomes garbage when the last count from outside it goes, a count of one of its own
 * cells, which holds the next one by then.
 */
static bool froglet_holds_cyclic(const void *cell, uint8_t type) {
    if (type == FROGLET_OBJECT) {
        const FrogletObject *object = (const FrogletObject *)cell;
        const FrogletClassDef *klass = froglet_class_of(object);
        for (uint16_t index = 0; index < klass->reference_count; index++) {
            FrogletValue field = froglet_reference_part(object, index);
            if ((field.auxiliary & FROGLET_AUX_CYCLIC) && froglet_is_reference(field))
                return true;
        }
        return false;
    }
    if (type == FROGLET_LIST) {
        const FrogletList *list = (const FrogletList *)cell;
        if (!list->definition->holds_references)
            return false;
        if (list->count > 16)
            return true;
        for (int64_t index = 0; index < list->count; index++) {
            FrogletValue item = froglet_list_lent(list, index);
            if ((item.auxiliary & FROGLET_AUX_CYCLIC) && froglet_is_reference(item))
                return true;
        }
        return false;
    }
    if (type == FROGLET_MAP || type == FROGLET_SET) {
        const FrogletMap *map = (const FrogletMap *)cell;
        return map->count > 0 && map->quiet == 0;
    }
    if (type == FROGLET_RECORD || type == FROGLET_ENUM) {
        const FrogletRecord *record = (const FrogletRecord *)cell;
        if (froglet_definition_of(record)->slots != NULL)
            return false;
        for (int32_t index = 0; index < froglet_field_count_of(record); index++) {
            FrogletValue field = froglet_record_part(record, index);
            if ((field.auxiliary & FROGLET_AUX_CYCLIC) && froglet_is_reference(field))
                return true;
        }
        return false;
    }
    if (type == FROGLET_VECTOR_NODE) {
        FrogletVectorNode *node = (FrogletVectorNode *)(uintptr_t)cell;
        if (node->leaf == 0)
            return true;
        for (int index = 0; index < node->count; index++) {
            FrogletValue item = ((const FrogletValue *)(const void *)froglet_vector_elements(node))[index];
            if ((item.auxiliary & FROGLET_AUX_CYCLIC) && froglet_is_reference(item))
                return true;
        }
        return false;
    }
    return true;
}

FROGLET_RT_API void froglet_cycle_candidate(void *cell, uint8_t type) {
    if (FROGLET_FLAG_IS(froglet_unnoted))
        return;
    uint8_t *state = froglet_state_of(cell, type);
    if ((*state & FROGLET_COLOR_MASK) == FROGLET_PURPLE)
        return;
    if (*state & FROGLET_BUFFERED) {
        *state = FROGLET_BUFFERED | FROGLET_PURPLE;
        return;
    }
#if defined(FROGLET_SHORT_CELLS)
    /* One whose type is never on a cycle, given back by code that knows its type less well: purple from here on, so that
     * froglet_cycle_note leaves it. A collection that comes across it may color it again. */
    if ((type == FROGLET_OBJECT && !froglet_class_of((const FrogletObject *)cell)->cyclic) ||
        ((type == FROGLET_RECORD || type == FROGLET_ENUM) && !froglet_definition_of((const FrogletRecord *)cell)->cyclic)) {
        *state |= FROGLET_PURPLE;
        return;
    }
#endif
    if (!froglet_holds_cyclic(cell, type))
        return;
    FrogletWorld *world = froglet_world_current();
    /* No room, and the system refuses more: the cell is not remembered. That is safe — trial deletion only ever
     * frees what it was shown — and it is counted; the next decrement of the cell proposes it again. */
    if (world == NULL || !froglet_nodes_push(&world->roots, cell, type)) {
        if (world != NULL)
            world->candidates_dropped++;
        return;
    }
    *state = FROGLET_BUFFERED | FROGLET_PURPLE;
    FROGLET_ON_CANDIDATE();
    froglet_cycle_root_count = world->roots.count;
    /* Never from inside a release or a collection: both are half way through changing counts. */
    if ((world->roots.count >= froglet_gc_threshold_now || world->bytes >= world->gc_bytes_next) &&
            !world->collecting && !world->releasing) {
        size_t offered = world->roots.count;
        uint64_t before = world->bytes;
        froglet_gc_adapt(world, offered, froglet_collect_some(world, SIZE_MAX));
        froglet_gc_measure(world, before);
    }
}

/* ---- trial deletion --------------------------------------------------------------------------------------
 * The cells the candidates reach are listed, each once, and the counts that come from inside that list are taken away.
 * A cell of the list with a count left is held from outside: it, and what it reaches, gets its counts back. What is
 * left gray is held only by itself. Two walks of what the cells hold, of which the second only through the live ones, and
 * the rest reads the list from one end to the other. */

typedef struct FrogletPass {
    FrogletWorld *world;
    /* The cells the walk reached: its cost, read by froglet_gc_adapt. */
    size_t walked;
    /* The system refused the list more room: the walk went on by recursion, everything gets its counts back, and
     * nothing is freed. */
    bool given_up;
} FrogletPass;

static FrogletNode froglet_pop(FrogletNodes *nodes) { return nodes->items[--nodes->count]; }

/* The count that comes from one place is taken away, and the cell takes its turn in the list. */
static inline void froglet_gray_child(void *context, void *cell, uint8_t type) {
    FrogletPass *pass = (FrogletPass *)context;
    (*froglet_count_of(cell))--;
    if (froglet_color(cell, type) != FROGLET_GRAY) {
        froglet_set_color(cell, type, FROGLET_GRAY);
        pass->walked++;
        if (!froglet_nodes_push(&pass->world->garbage, cell, type)) {
            pass->given_up = true;
            froglet_visit_children(cell, type, true, froglet_gray_child, pass);
        }
    }
}

/* A cell still counted from outside, and everything it reaches, gets its counts back. The work list only holds cells of
 * the garbage list; without room for one, its turn is taken at once: same result, deeper C stack. */
static inline void froglet_black_child(void *context, void *cell, uint8_t type) {
    FrogletPass *pass = (FrogletPass *)context;
    (*froglet_count_of(cell))++;
    if (froglet_color(cell, type) != FROGLET_BLACK) {
        froglet_set_color(cell, type, FROGLET_BLACK);
        if (!froglet_nodes_push(&pass->world->work, cell, type))
            froglet_visit_children(cell, type, true, froglet_black_child, pass);
    }
}

static void froglet_scan_black(FrogletPass *pass, void *cell, uint8_t type) {
    froglet_set_color(cell, type, FROGLET_BLACK);
    froglet_visit_each(cell, type, true, froglet_black_child, pass);
    FrogletNodes *work = &pass->world->work;
    while (work->count > 0) {
        FrogletNode node = froglet_pop(work);
        froglet_visit_each(froglet_node_cell(node), froglet_node_type(node), true, froglet_black_child, pass);
    }
}

/* A cell that is freed still holds counts on its acyclic children, which trial deletion never touched. */
static void froglet_release_acyclic(void *context, void *cell, uint8_t type) {
    (void)context;
    if (type == FROGLET_CAPTURE_CELL) {
        FrogletCell *capture = (FrogletCell *)cell;
        froglet_cell_release(&capture);
        return;
    }
    FrogletValue value = froglet_null();
    value.payload.reference = cell;
    value.kind = type;
    froglet_release_child(value);
}

/* A list that a spike grew far past its reserve gives the memory back once the collection is over. */
static void froglet_nodes_trim(FrogletWorld *world, FrogletNodes *nodes, size_t reserve) {
    if (nodes->count != 0 || nodes->capacity <= reserve * 4u || reserve == 0)
        return;
    FrogletNode *items = (FrogletNode *)realloc(nodes->items, reserve * sizeof(FrogletNode));
    if (items == NULL)
        return;
    world->collector_bytes -= (nodes->capacity - reserve) * sizeof(FrogletNode);
    nodes->items = items;
    nodes->capacity = reserve;
}

/*
 * One collection over the buffered candidates, or over the newest `limit` of them: trial deletion is sound on any
 * subset of the candidates, since it only frees what is held from inside the part it traced. Returns the cells
 * freed.
 */
/* A profiler's view of a collection (froglet-tracy.h, an instrumented build only); nothing otherwise. */
#ifndef FROGLET_TRACE_COLLECTION_BEGIN
#define FROGLET_TRACE_COLLECTION_BEGIN(roots) ((void)0)
#define FROGLET_TRACE_COLLECTION_END() ((void)0)
#endif

static uint64_t froglet_collect_some(FrogletWorld *world, size_t limit) {
    if (world == NULL || world->collecting || world->releasing || world->roots.count == 0)
        return 0;
    world->collecting = true;
    world->collections++;
    FROGLET_ON_COLLECTION();
    FROGLET_TRACE_COLLECTION_BEGIN(world->roots.count);

    /* The buffer is taken; the spare, reserved, takes the candidates released while this runs, and the ones past
     * `limit`, which wait for the next slice. */
    FrogletNodes roots = world->roots;
    world->roots = world->spare;
    world->roots.count = 0;
    world->spare = (FrogletNodes){ NULL, 0, 0 };
    if (limit < roots.count) {
        size_t keep = roots.count - limit;
        if (froglet_nodes_reserve(world, &world->roots, keep)) {
            memcpy(world->roots.items, roots.items, keep * sizeof(FrogletNode));
            world->roots.count = keep;
            memmove(roots.items, roots.items + keep, limit * sizeof(FrogletNode));
            roots.count = limit;
        }
    }
    size_t kept = world->roots.count;
    froglet_cycle_root_count = world->roots.count;

    FrogletPass pass = { world, 0, false };
    uint64_t freed = 0;
    FrogletNodes *found = &world->garbage;

    /* A purple root with a count is traced, and what it reaches with it; anything else only leaves the buffer, and a black
     * one whose count reached zero meanwhile (released while listed) is freed now. */
    size_t traced = 0, walked = 0;
    for (size_t index = 0; index < roots.count; index++) {
        FrogletNode root = roots.items[index];
        void *cell = froglet_node_cell(root);
        uint8_t type = froglet_node_type(root);
        uint8_t *state = froglet_state_of(cell, type);
        uint8_t color = *state & FROGLET_COLOR_MASK;
        *state &= (uint8_t)~FROGLET_BUFFERED;
        if (color == FROGLET_BLACK && *froglet_count_of(cell) == 0) {
            froglet_free_cell(cell, type);
            freed++;
        }
        if (color != FROGLET_PURPLE || *froglet_count_of(cell) == 0)
            continue;
        roots.items[traced++] = root;
        /* It stands for a place that holds it, whose count is not taken away. */
        (*froglet_count_of(cell))++;
        froglet_gray_child(&pass, cell, type);
        for (; walked < found->count; walked++) {
            FrogletNode node = found->items[walked];
            froglet_visit_each(froglet_node_cell(node), froglet_node_type(node), true, froglet_gray_child, &pass);
        }
    }

    /* Nothing was freed yet, so nothing is lost but this pass's work, and the traced roots, counted as dropped. */
    if (pass.given_up) {
        for (size_t index = 0; index < traced; index++) {
            FrogletNode root = roots.items[index];
            if (froglet_color(froglet_node_cell(root), froglet_node_type(root)) == FROGLET_GRAY)
                froglet_scan_black(&pass, froglet_node_cell(root), froglet_node_type(root));
        }
        world->candidates_dropped += traced;
        found->count = 0;
        goto finished;
    }

    for (size_t index = 0; index < walked; index++) {
        FrogletNode node = found->items[index];
        void *cell = froglet_node_cell(node);
        if (*froglet_count_of(cell) > 0 && froglet_color(cell, froglet_node_type(node)) == FROGLET_GRAY)
            froglet_scan_black(&pass, cell, froglet_node_type(node));
    }

    /* A slice: a waiting candidate that is still gray is garbage like the rest, only held from inside what is being freed: it
     * leaves the buffer. */
    if (kept != 0) {
        size_t still = 0;
        for (size_t index = 0; index < kept; index++) {
            FrogletNode root = world->roots.items[index];
            uint8_t *state = froglet_state_of(froglet_node_cell(root), froglet_node_type(root));
            if ((*state & FROGLET_COLOR_MASK) == FROGLET_GRAY)
                *state &= (uint8_t)~FROGLET_BUFFERED;
            else
                world->roots.items[still++] = root;
        }
        world->roots.count = still;
        froglet_cycle_root_count = still;
    }

    found->count = 0;
    for (size_t index = 0; index < walked; index++) {
        FrogletNode node = found->items[index];
        if (froglet_color(froglet_node_cell(node), froglet_node_type(node)) == FROGLET_GRAY) {
            froglet_set_color(froglet_node_cell(node), froglet_node_type(node), FROGLET_BLACK);
            found->items[found->count++] = node;
        }
    }

    /* Each garbage cell lets go of its acyclic children the ordinary way, then its memory goes back. The
     * cyclic children need nothing: they are garbage too, or live cells whose count already lost this edge. */
    world->releasing = true;
    for (size_t index = 0; index < world->garbage.count; index++) {
        FrogletNode node = world->garbage.items[index];
        froglet_visit_each(froglet_node_cell(node), froglet_node_type(node), false, froglet_release_acyclic, NULL);
    }
    while (world->dying.count > 0) {
        FrogletNode node = froglet_pop(&world->dying);
        froglet_finish_dead(froglet_node_cell(node), froglet_node_type(node));
    }
    world->releasing = false;
    for (size_t index = 0; index < world->garbage.count; index++)
        froglet_free_cell(froglet_node_cell(world->garbage.items[index]), froglet_node_type(world->garbage.items[index]));
    freed += world->garbage.count;
    world->cycle_cells_freed += world->garbage.count;
    world->garbage.count = 0;

finished:
    world->gc_last_walked = pass.walked;
    roots.count = 0;
    world->spare = roots;
    world->work.count = 0;
    froglet_nodes_trim(world, &world->work, FROGLET_GC_RESERVE_ENTRIES);
    froglet_nodes_trim(world, &world->garbage, FROGLET_GC_RESERVE_ENTRIES);
    froglet_nodes_trim(world, &world->dying, FROGLET_GC_RESERVE_ENTRIES / 4u);
    froglet_nodes_trim(world, &world->spare, FROGLET_GC_RESERVE_ENTRIES);
    froglet_cycle_root_count = world->roots.count;
    if (world->roots.count == 0)
        world->gc_bytes_after = world->bytes;
    FROGLET_TRACE_COLLECTION_END();
    world->collecting = false;
    return freed;
}

FROGLET_RT_API void froglet_collect_cycles(void) {
    froglet_collect_some(froglet_world_now, SIZE_MAX);
}

FROGLET_RT_API uint64_t froglet_gc_collect(void) {
    froglet_note_cycles();
    return froglet_collect_some(froglet_world_now, SIZE_MAX);
}

/* How many candidates one slice of froglet_gc_step takes: small enough that a slice stays well under a
 * millisecond on ordinary graphs, large enough that the per-slice cost is paid rarely. */
#ifndef FROGLET_GC_SLICE
#define FROGLET_GC_SLICE 256u
#endif

FROGLET_RT_API uint64_t froglet_gc_step(uint64_t budget_ns) {
    FrogletWorld *world = froglet_world_now;
    if (world == NULL)
        return 0;
    uint64_t started = froglet_now_ns();
    while (world->roots.count > 0 && !world->collecting && !world->releasing) {
        froglet_collect_some(world, FROGLET_GC_SLICE);
        if (froglet_now_ns() - started >= budget_ns)
            break;
    }
    return world->roots.count;
}

FROGLET_RT_API void froglet_gc_at_return(void) {
    FrogletWorld *world = froglet_world_now;
    if (world == NULL || world->roots.count == 0 || world->gc_idle_only)
        return;
    if (world->gc_budget_ns == 0)
        froglet_collect_some(world, SIZE_MAX);
    else
        froglet_gc_step(world->gc_budget_ns);
}

/* A walk of this many cells is cheap enough for every call: at most that, and each return collects. */
#ifndef FROGLET_GC_CALL_WALK
#define FROGLET_GC_CALL_WALK 4096u
#endif
/* What a world may grow by between two collections at a return, beside a quarter of what it holds. */
#ifndef FROGLET_GC_CALL_GROWTH
#define FROGLET_GC_CALL_GROWTH (1u << 20)
#endif

/*
 * A library is called again and again (a page's clicks, timers and pictures), and one candidate a call leaves may reach
 * everything the library keeps: collecting at each return walked the whole of it each time. So a world whose last
 * collection walked much waits for the threshold of froglet_cycle_candidate, at least a candidate for every two cells
 * walked, or until it grew by a quarter and FROGLET_GC_CALL_GROWTH, which bounds the garbage that waits: in a world with
 * a quota, by half of the room left at most. What is left when the calls stop is for the host's <lib>_memory_collect.
 */
FROGLET_RT_API void froglet_gc_after_call(void) {
    FrogletWorld *world = froglet_world_now;
    if (world != NULL && (world->gc_last_walked <= FROGLET_GC_CALL_WALK || froglet_gc_has_grown()))
        froglet_gc_at_return();
}

FROGLET_RT_API bool froglet_gc_has_grown(void) {
    const FrogletWorld *world = froglet_world_now;
    if (world == NULL)
        return false;
    uint64_t kept = world->gc_bytes_after;
    uint64_t grown = world->bytes > kept ? world->bytes - kept : 0;
    uint64_t may_grow = kept / 4u + FROGLET_GC_CALL_GROWTH;
    if (world->quota != 0 && (kept >= world->quota || (world->quota - kept) / 2u < may_grow))
        may_grow = kept >= world->quota ? 0 : (world->quota - kept) / 2u;
    return grown >= may_grow;
}

FROGLET_RT_API int64_t froglet_memory_collect(void) {
    FrogletWorld *world = froglet_world_current();
    froglet_note_cycles();
    uint64_t freed = froglet_collect_some(world, SIZE_MAX);
    return freed > INT64_MAX ? INT64_MAX : (int64_t)freed;
}

FROGLET_RT_API int64_t froglet_memory_collect_for(int64_t microseconds) {
    if (froglet_world_current() == NULL)
        return 0;
    froglet_note_cycles();
    uint64_t budget = microseconds <= 0 ? 1u : (uint64_t)microseconds * 1000u;
    uint64_t left = froglet_gc_step(budget);
    return left > INT64_MAX ? INT64_MAX : (int64_t)left;
}

FROGLET_RT_API int64_t froglet_memory_bytes(void) {
    FrogletWorld *world = froglet_world_current();
    return world == NULL ? -1 : (int64_t)(world->bytes > INT64_MAX ? INT64_MAX : world->bytes);
}

FROGLET_RT_API bool froglet_memory_under_pressure(void) {
    FrogletWorld *world = froglet_world_current();
    if (world == NULL || !world->pressure_unread)
        return false;
    world->pressure_unread = false;
    return true;
}

/* ---- safe points, closing, fuel ---------------------------------------------------------------------------- */

FROGLET_RT_API void froglet_world_safe_point(void) {
    FrogletWorld *world = froglet_world_now;
    if (world == NULL || world->collecting || world->releasing)
        return;
    /* A burst freed enough since the last trim: its pages go back now, since this call may be the last before the
     * world goes idle. */
    if (world->trim_threshold != 0 && world->freed_since_trim >= world->trim_threshold &&
            (world->trims == 0 || froglet_now_ns() - world->last_trim_ns >= FROGLET_TRIM_INTERVAL_NS))
        froglet_release_to_system(world);
    if (world->pressure_pending) {
        world->pressure_pending = false;
        /* Under pressure the cycles go first: what they hold is the cheapest memory to give back. */
        froglet_collect_some(world, SIZE_MAX);
        if (world->pressure_handler != NULL)
            world->pressure_handler(world->pressure_context, world->bytes, world->quota);
    }
}

FROGLET_RT_API uint64_t froglet_world_trim(FrogletWorld *world, uint64_t max_bytes) {
    if (world == NULL || world->magic != FROGLET_WORLD_MAGIC || world->collecting || world->releasing)
        return 0;
    FrogletWorld *previous = froglet_world_enter(world);
    uint64_t before = world->bytes;
    froglet_pool_drain();
    if (max_bytes == 0 || before - world->bytes < max_bytes) {
        froglet_collect_some(world, SIZE_MAX);
        /* What the collection freed went back to the pool: given back too. */
        froglet_pool_drain();
    }
    froglet_release_to_system(world);
    uint64_t given = before > world->bytes ? before - world->bytes : 0;
    froglet_world_enter(previous);
    return given;
}

FROGLET_RT_API uint64_t froglet_world_close(FrogletWorld *world, void (*leak_report)(void *context, const char *line),
        void *context) {
    if (world == NULL || world->magic != FROGLET_WORLD_MAGIC)
        return 0;
    froglet_world_disown(world);
    FrogletWorld *previous = froglet_world_enter(world);
    froglet_collect_some(world, SIZE_MAX);
    froglet_pool_drain();
    uint64_t alive = world->live_blocks;
    if (leak_report == NULL && getenv("FROGLET_LEAK_REPORT") != NULL && alive != 0)
        leak_report = froglet_leak_to_stderr;
    if (leak_report != NULL && alive != 0) {
        char text[128];
        snprintf(text, sizeof text, "%llu blocks (%llu bytes) still alive when the world closed",
            (unsigned long long)alive, (unsigned long long)world->bytes);
        leak_report(context, text);
        froglet_leak_lines(world, 0, leak_report, context);
    }
    /* The roots left in the buffer point into the heap: forgotten, not freed. */
    froglet_nodes_release(world, &world->roots);
    froglet_nodes_release(world, &world->spare);
    froglet_nodes_release(world, &world->work);
    froglet_nodes_release(world, &world->garbage);
    froglet_nodes_release(world, &world->dying);
    free(world->leaks);
#if defined(FROGLET_SMALL_BLOCKS)
    froglet_large_drop(world);
    froglet_small_leave(world);
#endif
#if defined(FROGLET_USES_MIMALLOC)
    /* Every block the world still had, a leak's included, goes back at once. */
    mi_heap_destroy(world->heap);
#endif
    world->magic = 0;
    froglet_world_now = NULL;
    if (previous != NULL && previous != world)
        froglet_world_enter(previous);
    else {
        /* No world now: the globals go back to their defaults, so the next one opens on a clean slate. */
        memset(froglet_pool, 0, sizeof froglet_pool);
        memset(froglet_pool_depth, 0, sizeof froglet_pool_depth);
        froglet_cycle_root_count = 0;
        froglet_fuel_left = INT64_MAX;
        froglet_fuel_budget = 0;
        froglet_oom_catchable = false;
        froglet_pool_capacity = FROGLET_POOL_CAPACITY;
        froglet_gc_threshold_now = FROGLET_CYCLE_THRESHOLD;
    }
    free(world);
    return alive;
}

FROGLET_RT_API void froglet_fuel_begin_tick(void) {
    FrogletWorld *world = froglet_world_current();
    if (world == NULL)
        return;
    froglet_fuel_budget = (int64_t)(world->fuel_per_tick > INT64_MAX ? INT64_MAX : world->fuel_per_tick);
    froglet_fuel_left = froglet_fuel_budget > 0 ? froglet_fuel_budget : INT64_MAX;
    world->fuel_out_this_tick = false;
    if (world->slowdown_percent != 0)
        world->tick_started = froglet_now_ns();
}

FROGLET_RT_API void froglet_fuel_end_tick(void) {
    FrogletWorld *world = froglet_world_now;
    if (world == NULL)
        return;
    if (froglet_fuel_budget > 0)
        world->fuel_spent = froglet_fuel_left >= 0 ? (uint64_t)(froglet_fuel_budget - froglet_fuel_left)
            : (uint64_t)froglet_fuel_budget;
    if (world->slowdown_percent != 0 && world->tick_started != 0) {
        /* The simulated slower machine: the tick lasts (100 + slowdown) percent of what it took. A busy wait, as a
         * slower processor would be busy: a sleep would let the host's other threads run in its place. */
        uint64_t took = froglet_now_ns() - world->tick_started;
        uint64_t until = froglet_now_ns() + took / 100u * world->slowdown_percent;
        while (froglet_now_ns() < until) {
        }
        world->tick_started = 0;
    }
    froglet_fuel_left = INT64_MAX;
}

/* The budget's text, as the virtual machine words it, kept where a status can point at it. */
static FROGLET_RT_TLS char froglet_fuel_message[96];

FROGLET_RT_API bool froglet_fuel_out(FrogletStatus *status) {
    if (froglet_fuel_budget <= 0) {
        /* No budget: the counter merely wrapped below its start of INT64_MAX after a very long tick. */
        froglet_fuel_left = INT64_MAX;
        return false;
    }
    FrogletWorld *world = froglet_world_now;
    if (world != NULL && !world->fuel_out_this_tick) {
        world->fuel_out_this_tick = true;
        world->fuel_exhausted++;
    }
    snprintf(froglet_fuel_message, sizeof froglet_fuel_message, "Instruction budget of %lld was exceeded.",
        (long long)froglet_fuel_budget);
    froglet_fail(status, FROGLET_FUEL_EXHAUSTED, froglet_fuel_message);
    return true;
}

/* ==== end native-objects ================================================================================== */

FROGLET_RT_API bool froglet_check_accepts_result(const FrogletResultCheck *check, FrogletValue value) {
    if (value.kind != FROGLET_ENUM)
        return false;
    const FrogletRecordDef *variant = froglet_definition_of(froglet_as_record(value));
    if (variant == check->ok)
        return froglet_check_accepts(check->ok_payload, froglet_record_field_borrowed(value, 0));
    if (variant == check->err)
        return froglet_check_accepts(check->err_payload, froglet_record_field_borrowed(value, 0));
    return false;
}

/* ==== Futures and async functions (the header's section of the same name) ===============================
 *
 * The queue of posted continuations is a ring of (callback, result) pairs, each counted; the timers an array
 * searched for the earliest, by deadline then by creation, as the virtual machine's priority queue orders them
 * (a program waits on a handful at once). Bookkeeping, like the collector's lists, is plain malloc: it holds no
 * Froglet value but through counted references.
 * --------------------------------------------------------------------------------------------------------- */

static const uint16_t froglet_future_references[] = {
    (uint16_t)offsetof(FrogletFuture, result), (uint16_t)offsetof(FrogletFuture, waiting),
    (uint16_t)offsetof(FrogletFuture, wait)
};
static const uint16_t froglet_future_link_references[] = {
    (uint16_t)offsetof(FrogletFutureLink, callback), (uint16_t)offsetof(FrogletFutureLink, next)
};

/* Cyclic both: a continuation's closure can capture the Future it waits for. */
FROGLET_RT_API const FrogletClassDef froglet_future_class = {
    "Future", (uint16_t)sizeof(FrogletFuture), 3, true, froglet_future_references, NULL, NULL, NULL, 0, 0, NULL, NULL, 0,
    FROGLET_NUMBERED(FUTURE)
};
FROGLET_RT_API const FrogletClassDef froglet_future_link_class = {
    "FutureContinuation", (uint16_t)sizeof(FrogletFutureLink), 2, true, froglet_future_link_references, NULL, NULL,
    NULL, 0, 0, NULL, NULL, 0, FROGLET_NUMBERED(FUTURE_LINK)
};

typedef struct FrogletPosted {
    FrogletValue callback;
    FrogletValue result;
} FrogletPosted;

typedef struct FrogletTimer {
    double deadline;
    uint64_t sequence;
    FrogletValue future;
} FrogletTimer;

static FROGLET_RT_TLS const FrogletRecordDef *froglet_result_variants;
static FROGLET_RT_TLS int32_t froglet_result_ok;
static FROGLET_RT_TLS int32_t froglet_result_err;
static FROGLET_RT_TLS int64_t froglet_next_future_identity = 1;
static FROGLET_RT_TLS FrogletPosted *froglet_posted;
static FROGLET_RT_TLS size_t froglet_posted_head;
static FROGLET_RT_TLS size_t froglet_posted_count;
static FROGLET_RT_TLS size_t froglet_posted_capacity;
static FROGLET_RT_TLS FrogletTimer *froglet_timers;
static FROGLET_RT_TLS size_t froglet_timer_count;
static FROGLET_RT_TLS size_t froglet_timer_capacity;
static FROGLET_RT_TLS uint64_t froglet_next_timer_sequence;
static FROGLET_RT_TLS FrogletValue *froglet_failed_futures;
static FROGLET_RT_TLS size_t froglet_failed_count;
static FROGLET_RT_TLS size_t froglet_failed_capacity;
static FROGLET_RT_TLS bool froglet_has_continuation_failure;
static FROGLET_RT_TLS FrogletStatus froglet_continuation_failure;

/* A failure that waits while other code runs keeps its texts: they may be an Error's, which goes with who held it. */
#ifdef FROGLET_RT_WORKERS
static void froglet_workers_drain(FrogletStatus *status);
static double froglet_workers_go_on(uint64_t mark, FrogletStatus *status);
static const char *froglet_keep_text_as(const char *text, bool exact);
#define FROGLET_KEPT_FAILURE(failure) \
    ((FrogletStatus){ froglet_keep_text_as((failure).code, true), \
        froglet_keep_text_as((failure).message, froglet_message_is_exact((failure).code, (failure).message)) })
#else
#define FROGLET_KEPT_FAILURE(failure) (failure)
#endif
/* FLET2032's text, kept where a status can point at it. */
static FROGLET_RT_TLS char froglet_unobserved_message[512];
/* The failure froglet_futures_take_failure gave last, and where it was: the site of a failed Future's Error, or what
 * froglet_failure_site said of a failed continuation. */
static FROGLET_RT_TLS FrogletStatus froglet_taken_failure;
static FROGLET_RT_TLS int32_t froglet_taken_site = -1;
static FROGLET_RT_TLS int32_t froglet_continuation_site = -1;
static int32_t (*froglet_failure_site)(const FrogletStatus *status) = NULL;

FROGLET_RT_API void froglet_futures_note_sites(int32_t (*site_of)(const FrogletStatus *status)) {
    froglet_failure_site = site_of;
}

FROGLET_RT_API int32_t froglet_futures_failed_site(const FrogletStatus *status) {
    return status->code == froglet_taken_failure.code && status->message == froglet_taken_failure.message ? froglet_taken_site : -1;
}

static void froglet_keep_continuation_failure(const FrogletStatus *status) {
    if (!froglet_failed(status) || froglet_has_continuation_failure)
        return;
    froglet_has_continuation_failure = true;
    froglet_continuation_site = froglet_failure_site != NULL ? froglet_failure_site(status) : -1;
    froglet_continuation_failure = FROGLET_KEPT_FAILURE(*status);
}

FROGLET_RT_API void froglet_futures_bind(const FrogletRecordDef *result_variants, int32_t ok, int32_t err) {
    froglet_result_variants = result_variants;
    froglet_result_ok = ok;
    froglet_result_err = err;
}

static FrogletFuture *froglet_as_future(FrogletValue value) {
    return (FrogletFuture *)value.payload.reference;
}

static bool froglet_is_result_value(FrogletValue value) {
    return value.kind == FROGLET_ENUM && froglet_result_variants != NULL &&
        (froglet_definition_of(froglet_as_record(value)) == &froglet_result_variants[froglet_result_ok] ||
            froglet_definition_of(froglet_as_record(value)) == &froglet_result_variants[froglet_result_err]);
}

/* Takes both counts: the pair is the queue's until it runs. */
static bool froglet_post(FrogletValue callback, FrogletValue result, FrogletStatus *status) {
    if (froglet_posted_count == froglet_posted_capacity) {
        size_t capacity = froglet_posted_capacity == 0 ? 16 : froglet_posted_capacity * 2;
        FrogletPosted *grown = (FrogletPosted *)malloc(capacity * sizeof *grown);
        if (grown == NULL) {
            froglet_release(&callback);
            froglet_release(&result);
            froglet_fail(status, FROGLET_OUT_OF_MEMORY, "The queue of Froglet continuations could not grow.");
            return false;
        }
        for (size_t index = 0; index < froglet_posted_count; index++)
            grown[index] = froglet_posted[(froglet_posted_head + index) % froglet_posted_capacity];
        free(froglet_posted);
        froglet_posted = grown;
        froglet_posted_head = 0;
        froglet_posted_capacity = capacity;
    }
    FrogletPosted *slot = &froglet_posted[(froglet_posted_head + froglet_posted_count) % froglet_posted_capacity];
    slot->callback = callback;
    slot->result = result;
    froglet_posted_count++;
    return true;
}

/* What is done with what the futures left to run: run to its end, run so and what holds it given back, or run as far as it goes
 * without waiting for a time to come. */
typedef enum FrogletFuturesEnd { FROGLET_FUTURES_DRAIN, FROGLET_FUTURES_SETTLE, FROGLET_FUTURES_GO_ON } FrogletFuturesEnd;
/* NULL until there is a future, so that a program that makes none does not hold it. (Not static: clang would call the one
 * function a static pointer is ever given, and hold it.) */
double (*froglet_futures_end)(FrogletStatus *status, FrogletFuturesEnd how, uint64_t mark) = NULL;
static double froglet_futures_end_now(FrogletStatus *status, FrogletFuturesEnd how, uint64_t mark);

FROGLET_RT_API FrogletValue froglet_future_new(FrogletStatus *status) {
#ifndef FROGLET_RT_WORKERS
    froglet_futures_end = froglet_futures_end_now;
#endif
    FrogletValue value = froglet_object_new(&froglet_future_class, status);
    if (froglet_failed(status))
        return froglet_null();
    FrogletFuture *future = froglet_as_future(value);
    future->task = NULL;
    future->last = NULL;
    future->parallel_layout = NULL;
    future->identity = froglet_next_future_identity++;
    future->completed = false;
    future->observed = false;
    future->timer = false;
    future->asked = FROGLET_ASK_NONE;
    future->host = false;
    return value;
}

/* Normalize a successful gather once, before any observer can retain a copy.
 * The generic Result may be shared. Build a fresh Ok and leave errors untouched. */
static void froglet_parallel_adapt(FrogletFuture *future, FrogletStatus *status) {
    const FrogletListDef *layout = future->parallel_layout;
    if (layout == NULL || !future->completed)
        return;
    future->parallel_layout = NULL;
    if (froglet_definition_of(froglet_as_record(future->result)) != &froglet_result_variants[froglet_result_ok])
        return;
    FrogletValue payload = froglet_record_field(future->result, 0);
    if (payload.kind != FROGLET_LIST) {
        froglet_release(&payload);
        froglet_fail(status, FROGLET_FIELD_CONTRACT, "A parallel operation must return a list.");
        return;
    }
    FrogletValue list = froglet_parallel_result(froglet_as_list(payload), layout, status);
    froglet_release(&payload);
    if (!froglet_failed(status)) {
        FrogletValue ok = froglet_enum_new(&froglet_result_variants[froglet_result_ok], status);
        if (!froglet_failed(status) && froglet_record_init_field(ok, 0, list, status))
            froglet_move(&future->result, ok);
        else
            froglet_release(&ok);
    }
    froglet_release(&list);
}

FROGLET_RT_API void froglet_parallel_future_layout(FrogletValue value, const FrogletListDef *layout, FrogletStatus *status) {
    if (!froglet_is_future(value)) {
        froglet_fail(status, "FLET9040", "A parallel call must return a Future.");
        return;
    }
    FrogletFuture *future = froglet_as_future(value);
    future->parallel_layout = layout;
    froglet_parallel_adapt(future, status);
}

/*
 * Makes room for one more failed Future. Those something observed since they failed will never be reported: they go
 * first, and the list only grows when what is left fills more than half of it, so a program that awaits its failures
 * keeps a few of them at most.
 */
static bool froglet_failed_futures_reserve(void) {
    if (froglet_failed_count < froglet_failed_capacity)
        return true;
    size_t kept = 0;
    for (size_t index = 0; index < froglet_failed_count; index++) {
        if (froglet_as_future(froglet_failed_futures[index])->observed)
            froglet_release(&froglet_failed_futures[index]);
        else
            froglet_failed_futures[kept++] = froglet_failed_futures[index];
    }
    froglet_failed_count = kept;
    if (kept > froglet_failed_capacity / 2 || froglet_failed_capacity == 0) {
        size_t capacity = froglet_failed_capacity == 0 ? 8 : froglet_failed_capacity * 2;
        FrogletValue *grown = (FrogletValue *)realloc(froglet_failed_futures, capacity * sizeof *grown);
        if (grown != NULL) {
            froglet_failed_futures = grown;
            froglet_failed_capacity = capacity;
        }
    }
    return froglet_failed_count < froglet_failed_capacity;
}

static bool froglet_result_is_cancelled(FrogletValue result) {
    if (froglet_definition_of(froglet_as_record(result)) != &froglet_result_variants[froglet_result_err])
        return false;
    FrogletStatus ignored = FROGLET_OK;
    const char *code = froglet_error_unbox(froglet_enum_payload(result, 0), &ignored).code;
    return code != NULL && strcmp(code, "Cancelled") == 0;
}

/* The async function `task` waited for `value`, which completes: it runs, and a request made of it through this Future is used
 * by the error Cancelled, or is its own when the Future ended without using it. */
static inline void froglet_future_wake(FrogletFuture *task, FrogletValue value) {
    (*froglet_references_of(value))--; /* its wait: the caller still holds this Future */
    task->wait = froglet_from_bool(true);
    if (task->asked == FROGLET_ASK_BELOW)
        task->asked = froglet_result_is_cancelled(froglet_as_future(value)->result) ? FROGLET_ASK_TOLD :
            froglet_as_future(value)->asked == FROGLET_ASK_NEXT ? FROGLET_ASK_NEXT : FROGLET_ASK_NONE;
}

/* Completes a pending Future and posts what waited for it, in the order it was attached. */
static void froglet_future_settle_with(FrogletValue value, FrogletValue result, FrogletStatus *status) {
    FrogletFuture *future = froglet_as_future(value);
    FrogletValue first = future->result;
    future->completed = true;
    future->timer = false;
    future->result = froglet_retain(result);
    froglet_release(&future->wait);
    if (future->observed == FROGLET_FUTURE_CANCELLED)
        future->observed = froglet_result_is_cancelled(result);
    if (future->parallel_layout != NULL) {
        froglet_parallel_adapt(future, status);
        if (froglet_failed(status)) {
            froglet_release(&first);
            return;
        }
    }
    if (froglet_definition_of(froglet_as_record(result)) == &froglet_result_variants[froglet_result_err] &&
            froglet_failed_futures_reserve())
        froglet_failed_futures[froglet_failed_count++] = froglet_retain(value);
    if (first.kind == FROGLET_FUNCTION) {
        FrogletFuture *task = future->task;
        if (!froglet_post(first, froglet_retain(future->result), status))
            return;
        if (task != NULL)
            froglet_future_wake(task, value);
    }
    if (future->last == NULL)
        return;
    FrogletValue chain = future->waiting;
    future->waiting = froglet_null();
    future->last = NULL;
    for (FrogletValue link = chain; link.kind == FROGLET_OBJECT;
         link = ((FrogletFutureLink *)link.payload.reference)->next) {
        FrogletFutureLink *cell = (FrogletFutureLink *)link.payload.reference;
        if (!froglet_post(froglet_retain(cell->callback), froglet_retain(future->result), status))
            break;
        if (cell->task != NULL)
            froglet_future_wake(cell->task, value);
    }
    froglet_release(&chain);
}

FROGLET_RT_API FrogletValue froglet_future_completed(FrogletValue payload, bool is_error, FrogletStatus *status) {
    if (is_error && !froglet_is_error_value(payload)) {
        froglet_fail(status, "FLET2033", "Future.failed needs an Error.");
        return froglet_null();
    }
    FrogletValue result = froglet_enum_new(
        &froglet_result_variants[is_error ? froglet_result_err : froglet_result_ok], status);
    if (froglet_failed(status))
        return froglet_null();
    if (!froglet_record_init_field(result, 0, payload, status)) {
        froglet_release(&result);
        return froglet_null();
    }
    FrogletValue future = froglet_future_new(status);
    if (!froglet_failed(status))
        froglet_future_settle_with(future, result, status);
    froglet_release(&result);
    return future;
}

FROGLET_RT_API void froglet_future_complete(FrogletValue future, FrogletValue result, FrogletStatus *status) {
    if (!froglet_is_future(future)) {
        froglet_fail(status, "FLET9040", "COMPLETE_FUTURE expects a Future.");
        return;
    }
    if (froglet_as_future(future)->completed) {
        if (froglet_as_future(future)->asked != FROGLET_ASK_ENDED)
            froglet_fail(status, "FLET2031", "This Future is already complete; its completer can complete it only once.");
        return;
    }
    if (!froglet_is_result_value(result)) {
        froglet_fail(status, "FLET2033", "A Future is completed with a Result.");
        return;
    }
    froglet_future_settle_with(future, result, status);
}

FROGLET_RT_API void froglet_future_waits(FrogletValue future, FrogletValue what, bool lists) {
    if (!froglet_as_future(future)->completed && (what.kind == FROGLET_FUNCTION || (lists && what.kind == FROGLET_LIST)))
        froglet_assign(&froglet_as_future(future)->wait, what);
}

static void froglet_future_stop(FrogletValue start, FrogletStatus *status);

FROGLET_RT_API void froglet_future_then(FrogletValue value, FrogletValue callback, FrogletStatus *status) {
    froglet_future_await(value, callback, froglet_null(), status);
}

FROGLET_RT_API void froglet_future_await(FrogletValue value, FrogletValue callback, FrogletValue task, FrogletStatus *status) {
    if (!froglet_is_future(value)) {
        froglet_fail(status, "FLET2033", "await and then need a Future.");
        return;
    }
    if (callback.kind != FROGLET_FUNCTION) {
        froglet_fail(status, "FLET2028", "The continuation is not a function belonging to this runtime.");
        return;
    }
    FrogletFuture *future = froglet_as_future(value);
    future->observed = true;
    FrogletFuture *waiting = task.kind == FROGLET_OBJECT ? froglet_as_future(task) : NULL;
    if (waiting != NULL && waiting->asked == FROGLET_ASK_TOLD)
        waiting->asked = FROGLET_ASK_NONE;
    if (future->completed) {
        if (waiting != NULL)
            waiting->wait = froglet_from_bool(true);
        froglet_post(froglet_retain(callback), froglet_retain(future->result), status);
        return;
    }
    if (future->result.kind == FROGLET_NULL && future->last == NULL) {
        future->result = froglet_retain(callback);
        future->task = waiting;
    } else {
        FrogletValue link = froglet_object_new(&froglet_future_link_class, status);
        if (froglet_failed(status))
            return;
        FrogletFutureLink *cell = (FrogletFutureLink *)link.payload.reference;
        cell->callback = froglet_retain(callback);
        cell->task = waiting;
        if (future->last == NULL)
            future->waiting = link;
        else
            future->last->next = link;
        future->last = cell;
    }
    if (waiting == NULL)
        return;
    waiting->wait = froglet_retain(value);
    if (waiting->asked == FROGLET_ASK_NEXT) {
        waiting->asked = FROGLET_ASK_NONE;
        froglet_future_stop(task, status);
    }
}

static void froglet_timer_remove(size_t index) {
    FrogletValue future = froglet_timers[index].future;
    froglet_timers[index] = froglet_timers[--froglet_timer_count];
    froglet_release(&future);
}

static void froglet_timer_stop(FrogletValue value) {
    froglet_as_future(value)->timer = FROGLET_TIMER_STOPPED;
    for (size_t index = 0; index < froglet_timer_count; index++) {
        if (froglet_timers[index].future.payload.reference == value.payload.reference) {
            froglet_timer_remove(index);
            break;
        }
    }
}

/* ---- cancel() ----------------------------------------------------------------------------------------------
 *
 * What is cancelled is the deepest Future that only the cancelled one waits for: it fails with the Error Cancelled, and
 * each async function above it sees that error at its own await, runs its cleanup and ends. A Future that something else
 * waits for too goes on: only the wait ends. A value that came already is delivered, and the request then waits for the
 * next Future that is not complete. */

/* The Result of a Future that is cancelled. */
static FrogletValue froglet_cancelled_result(FrogletStatus *status) {
    froglet_error_value error = { "Cancelled", "This Future was cancelled.", -1, 0, 0, true, NULL, NULL };
    FrogletValue payload = froglet_error_box(error, status);
    FrogletValue result = froglet_enum_new(&froglet_result_variants[froglet_result_err], status);
    if (!froglet_failed(status) && !froglet_record_init_field(result, 0, payload, status))
        froglet_release(&result);
    froglet_release(&payload);
    return result;
}

/* Ends the wait of `task` for `future`, which goes on: its continuation, taken off, gets `result`. */
static void froglet_future_detach(FrogletFuture *future, FrogletFuture *task, FrogletValue result, FrogletStatus *status) {
    if (future->result.kind == FROGLET_FUNCTION && future->task == task) {
        froglet_post(future->result, froglet_retain(result), status);
        future->result = froglet_null();
        future->task = NULL;
    } else {
        FrogletFutureLink *before = NULL;
        FrogletValue *slot = &future->waiting;
        while (((FrogletFutureLink *)slot->payload.reference)->task != task) {
            before = (FrogletFutureLink *)slot->payload.reference;
            slot = &before->next;
        }
        FrogletValue link = *slot;
        FrogletFutureLink *cell = (FrogletFutureLink *)link.payload.reference;
        *slot = cell->next;
        cell->next = froglet_null();
        if (future->last == cell)
            future->last = before;
        froglet_post(froglet_retain(cell->callback), froglet_retain(result), status);
        froglet_release(&link);
    }
    froglet_move(&task->wait, froglet_from_bool(true));
    task->asked = FROGLET_ASK_TOLD;
}

/* How many continuations wait for a pending Future. */
static int64_t froglet_future_waits_count(const FrogletFuture *future) {
    int64_t count = future->result.kind == FROGLET_FUNCTION;
    for (FrogletValue link = future->waiting; link.kind == FROGLET_OBJECT;
         link = ((FrogletFutureLink *)link.payload.reference)->next)
        count++;
    return count;
}

typedef struct FrogletStops {
    FrogletValue *items;
    size_t count;
    size_t capacity;
} FrogletStops;

static void froglet_stops_add(FrogletStops *stops, FrogletValue future, FrogletStatus *status) {
    if (stops->count == stops->capacity) {
        size_t capacity = stops->capacity == 0 ? 16 : stops->capacity * 2;
        FrogletValue *grown = (FrogletValue *)realloc(stops->items, capacity * sizeof *grown);
        if (grown == NULL) {
            froglet_fail(status, FROGLET_OUT_OF_MEMORY, "The Futures to cancel could not be kept.");
            return;
        }
        stops->items = grown;
        stops->capacity = capacity;
    }
    stops->items[stops->count++] = froglet_retain(future);
}

/* Adds the Futures `list` holds that only the Future made of them waits for, the first one last. False when another is
 * pending: that Future then has to end without it. */
static bool froglet_stops_add_all(FrogletStops *stops, const FrogletList *list, FrogletValue start, FrogletStatus *status) {
    bool alone = true;
    for (int64_t index = list->count - 1; index >= 0 && list->definition->holds_references && !froglet_failed(status); index--) {
        FrogletValue value = froglet_list_lent(list, index);
        if (!froglet_is_future(value) || froglet_as_future(value)->completed)
            continue;
        FrogletFuture *future = froglet_as_future(value);
        int64_t waits = froglet_future_waits_count(future);
        int64_t first = index;
        for (int64_t other = 0; waits > 1 && other < list->count; other++) {
            if (froglet_list_lent(list, other).payload.reference == value.payload.reference) {
                if (other < first)
                    first = other;
                if (other != index)
                    waits--;
            }
        }
        if (first < index)
            continue;
        if (waits > 1 || future->host || value.payload.reference == start.payload.reference)
            alone = false;
        else
            froglet_stops_add(stops, value, status);
    }
    return alone;
}

static void froglet_future_stop(FrogletValue start, FrogletStatus *status) {
    FrogletValue result = froglet_cancelled_result(status);
    FrogletStops stops = { NULL, 0, 0 };
    froglet_stops_add(&stops, start, status);
    while (stops.count > 0) {
        FrogletValue value = stops.items[--stops.count];
        FrogletFuture *future = froglet_as_future(value);
        if (froglet_failed(status) || future->completed) {
            froglet_release(&value);
            continue;
        }
        bool ends = false;
        if (future->wait.kind == FROGLET_OBJECT) {
            FrogletFuture *below = froglet_as_future(future->wait);
            if (below->host) {
                future->asked = FROGLET_ASK_NEXT;
            } else if (below == froglet_as_future(start) || froglet_future_waits_count(below) > 1) {
                froglet_future_detach(below, future, result, status);
            } else {
                future->asked = FROGLET_ASK_BELOW;
                froglet_stops_add(&stops, future->wait, status);
            }
        } else if (future->wait.kind == FROGLET_LIST) {
            future->asked = FROGLET_ASK_NEXT;
            ends = !froglet_stops_add_all(&stops, froglet_as_list(future->wait), start, status);
        } else if (future->wait.kind == FROGLET_BOOL) {
            if (future->asked != FROGLET_ASK_TOLD)
                future->asked = FROGLET_ASK_NEXT;
        } else {
            ends = true;
        }
        if (ends) {
            if (future->timer == FROGLET_TIMER_WAITS)
                froglet_timer_stop(value);
            FrogletValue ending = froglet_retain(future->wait);
            future->asked = FROGLET_ASK_ENDED;
            froglet_future_settle_with(value, result, status);
            FrogletClosure *closure = ending.kind == FROGLET_FUNCTION ? froglet_function_target(ending, 0, status) : NULL;
            if (closure != NULL) {
                FrogletValue returned = closure->definition->invoke(closure, NULL, status);
                froglet_release(&returned);
            }
            froglet_release(&ending);
        }
        froglet_release(&value);
    }
    free(stops.items);
    froglet_release(&result);
}

FROGLET_RT_API bool froglet_future_cancel(FrogletValue value, FrogletStatus *status) {
    if (!froglet_is_future(value))
        return false;
    FrogletFuture *future = froglet_as_future(value);
    if (future->timer == FROGLET_TIMER_WAITS) {
        froglet_timer_stop(value);
        return true;
    }
    if (future->completed || future->timer == FROGLET_TIMER_STOPPED || future->host || future->asked == FROGLET_ASK_NEXT ||
            future->asked == FROGLET_ASK_TOLD)
        return false;
    if (!future->observed)
        future->observed = FROGLET_FUTURE_CANCELLED;
    if (future->task != NULL && future->task->asked == FROGLET_ASK_BELOW)
        future->task->asked = FROGLET_ASK_NONE;
    for (FrogletValue link = future->waiting; link.kind == FROGLET_OBJECT;
         link = ((FrogletFutureLink *)link.payload.reference)->next) {
        FrogletFuture *task = ((FrogletFutureLink *)link.payload.reference)->task;
        if (task != NULL && task->asked == FROGLET_ASK_BELOW)
            task->asked = FROGLET_ASK_NONE;
    }
    froglet_future_stop(value, status);
    return true;
}

FROGLET_RT_API FrogletValue froglet_std_sleep(double seconds, FrogletStatus *status) {
    if (!(seconds > 0.0))
        seconds = 0.0;
    if (froglet_timer_count == froglet_timer_capacity) {
        size_t capacity = froglet_timer_capacity == 0 ? 8 : froglet_timer_capacity * 2;
        FrogletTimer *grown = (FrogletTimer *)realloc(froglet_timers, capacity * sizeof *grown);
        if (grown == NULL) {
            froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A Froglet timer could not be kept.");
            return froglet_null();
        }
        froglet_timers = grown;
        froglet_timer_capacity = capacity;
    }
    FrogletValue future = froglet_future_new(status);
    if (froglet_failed(status))
        return froglet_null();
    froglet_as_future(future)->timer = FROGLET_TIMER_WAITS;
    FrogletTimer *timer = &froglet_timers[froglet_timer_count++];
    timer->deadline = froglet_clock_now() + seconds;
    timer->sequence = froglet_next_timer_sequence++;
    timer->future = froglet_retain(future);
    return future;
}

/* The earliest timer of those created before `mark`, by deadline then by creation; -1 when none waits. */
static ptrdiff_t froglet_timer_next(uint64_t mark) {
    ptrdiff_t best = -1;
    for (size_t index = 0; index < froglet_timer_count; index++) {
        if (froglet_timers[index].sequence >= mark)
            continue;
        if (best < 0 || froglet_timers[index].deadline < froglet_timers[best].deadline ||
            (froglet_timers[index].deadline == froglet_timers[best].deadline &&
                froglet_timers[index].sequence < froglet_timers[best].sequence))
            best = (ptrdiff_t)index;
    }
    return best;
}

static void froglet_run_posted(void) {
    while (froglet_posted_count > 0) {
        FrogletPosted posted = froglet_posted[froglet_posted_head];
        froglet_posted_head = (froglet_posted_head + 1) % froglet_posted_capacity;
        froglet_posted_count--;
        FrogletStatus status = FROGLET_OK;
        FrogletClosure *closure = froglet_function_target(posted.callback, 1, &status);
        if (closure != NULL) {
            FrogletValue returned = closure->definition->invoke(closure, &posted.result, &status);
            froglet_release(&returned);
        }
        froglet_keep_continuation_failure(&status);
        froglet_release(&posted.callback);
        froglet_release(&posted.result);
    }
}

/* The timers that began before `mark` alone. */
static double froglet_futures_run_before(uint64_t mark) {
    for (;;) {
        froglet_run_posted();
        /* As the virtual machine's drain: once a continuation failed, no timer is waited for. */
        if (froglet_has_continuation_failure)
            return -1.0;
        ptrdiff_t next = froglet_timer_next(UINT64_MAX);
        if (next < 0)
            return -1.0;
        double now = froglet_clock_now();
        if (froglet_timers[next].deadline > now)
            return froglet_timers[next].deadline - now;
        next = froglet_timer_next(mark);
        if (next < 0 || froglet_timers[next].deadline > now)
            return 0.0;
        /* Every timer due by now, in order, each posting what waits for it. */
        while ((next = froglet_timer_next(mark)) >= 0 && froglet_timers[next].deadline <= now) {
            FrogletValue future = froglet_retain(froglet_timers[next].future);
            froglet_timer_remove((size_t)next);
            FrogletStatus status = FROGLET_OK;
            FrogletValue ok = froglet_enum_new(&froglet_result_variants[froglet_result_ok], &status);
            if (!froglet_failed(&status) && froglet_record_init_field(ok, 0, froglet_null(), &status))
                froglet_future_settle_with(future, ok, &status);
            froglet_keep_continuation_failure(&status);
            froglet_release(&ok);
            froglet_release(&future);
        }
    }
}

FROGLET_RT_API double froglet_futures_run(void) { return froglet_futures_run_before(UINT64_MAX); }

static void froglet_failed_futures_clear(void) {
    for (size_t index = 0; index < froglet_failed_count; index++)
        froglet_release(&froglet_failed_futures[index]);
    froglet_failed_count = 0;
}

FROGLET_SMALL FROGLET_RT_API bool froglet_futures_take_failure(FrogletStatus *status) {
    if (froglet_has_continuation_failure) {
        froglet_has_continuation_failure = false;
        *status = froglet_continuation_failure;
        froglet_taken_failure = *status;
        froglet_taken_site = froglet_continuation_site;
        froglet_failed_futures_clear();
        return true;
    }
    bool found = false;
    for (size_t index = 0; index < froglet_failed_count && !found; index++) {
        FrogletFuture *future = froglet_as_future(froglet_failed_futures[index]);
        if (future->observed || !future->completed)
            continue;
        FrogletStatus ignored = FROGLET_OK;
        froglet_error_value cause = froglet_error_unbox(froglet_enum_payload(future->result, 0), &ignored);
        snprintf(froglet_unobserved_message, sizeof froglet_unobserved_message,
            "A Future failed and nothing awaited it: %s: %s", cause.code != NULL ? cause.code : "",
            cause.message != NULL ? cause.message : "");
        froglet_fail(status, "FLET2032", froglet_unobserved_message);
        froglet_taken_failure = *status;
        froglet_taken_site = cause.site;
        found = true;
    }
    froglet_failed_futures_clear();
    return found;
}

/* Waits the seconds a timer still needs: the program's own thread has nothing else to do. */
FROGLET_SMALL static void froglet_futures_wait(double seconds) {
#if defined(_WIN32)
    DWORD milliseconds = (DWORD)(seconds * 1000.0);
    Sleep(milliseconds == 0 ? 1 : milliseconds);
#else
    struct timespec wait;
    wait.tv_sec = (time_t)seconds;
    wait.tv_nsec = (long)((seconds - (double)wait.tv_sec) * 1e9);
    extern int nanosleep(const struct timespec *requested, struct timespec *remaining);
    nanosleep(&wait, NULL);
#endif
}

/* `mark`: froglet_futures_mark's as the host's call began. A sleep that began since waits for the next call, one of no time too: the host draws and
 * listens in between. A failure that
 * nothing awaits is told once no sleep is left that could end in an await of it, as on the web. */
static double froglet_futures_go_on_now(uint64_t mark, FrogletStatus *status) {
    double wait = froglet_futures_run_before(mark);
    if (wait >= 0.0 && !froglet_has_continuation_failure)
        return wait;
    /* Another may have failed too, or wait for its time: the next call goes on with it. */
    return froglet_futures_take_failure(status) ? 0.0 : wait;
}

FROGLET_MAYBE_UNUSED static double froglet_futures_end_now(FrogletStatus *status, FrogletFuturesEnd how, uint64_t mark) {
    if (how == FROGLET_FUTURES_GO_ON)
        return froglet_futures_go_on_now(mark, status);
    for (;;) {
        double wait = froglet_futures_run();
        if (wait < 0.0)
            break;
        if (wait > 0.0)
            froglet_futures_wait(wait);
    }
    froglet_futures_take_failure(status);
    if (how == FROGLET_FUTURES_SETTLE)
        froglet_futures_release();
    return -1.0;
}

FROGLET_RT_API void froglet_futures_drain(FrogletStatus *status) {
#ifdef FROGLET_RT_WORKERS
    froglet_workers_drain(status);
    return;
#endif
    if (froglet_futures_end != NULL)
        (void)froglet_futures_end(status, FROGLET_FUTURES_DRAIN, UINT64_MAX);
}

FROGLET_RT_API void froglet_futures_settle(FrogletStatus *status) {
#ifdef FROGLET_RT_WORKERS
    froglet_workers_settle(status);
    return;
#endif
    if (froglet_futures_end != NULL)
        (void)froglet_futures_end(status, FROGLET_FUTURES_SETTLE, UINT64_MAX);
}

FROGLET_RT_API uint64_t froglet_futures_mark(void) { return froglet_next_timer_sequence; }

FROGLET_RT_API double froglet_futures_go_on(uint64_t mark, FrogletStatus *status) {
#ifdef FROGLET_RT_WORKERS
    return froglet_workers_go_on(mark, status);
#else
    return froglet_futures_end != NULL ? froglet_futures_end(status, FROGLET_FUTURES_GO_ON, mark) : -1.0;
#endif
}

FROGLET_RT_API void froglet_futures_release(void) {
    while (froglet_posted_count > 0) {
        FrogletPosted posted = froglet_posted[froglet_posted_head];
        froglet_posted_head = (froglet_posted_head + 1) % froglet_posted_capacity;
        froglet_posted_count--;
        froglet_release(&posted.callback);
        froglet_release(&posted.result);
    }
    while (froglet_timer_count > 0) {
        froglet_as_future(froglet_timers[froglet_timer_count - 1].future)->timer = false;
        froglet_timer_remove(froglet_timer_count - 1);
    }
    froglet_failed_futures_clear();
    froglet_has_continuation_failure = false;
    /* Each worker owns these buffers. Draining the values alone leaves the
     * allocation behind when the thread exits. A new run can grow them again. */
    free(froglet_posted);
    froglet_posted = NULL;
    froglet_posted_head = 0;
    froglet_posted_capacity = 0;
    free(froglet_timers);
    froglet_timers = NULL;
    froglet_timer_capacity = 0;
    free(froglet_failed_futures);
    froglet_failed_futures = NULL;
    froglet_failed_capacity = 0;
}

/* ==== end of Futures ======================================================================================= */

/*
 * The runtime's own version, so a generated unit and the runtime it was built against can be told apart
 * later. It also keeps this translation unit from being empty when the counters are compiled out, which ISO
 * C does not allow.
 */
FROGLET_RT_API const char *froglet_runtime_version(void) {
    return "froglet-rt 0.2";
}

/* ==== std.workers (froglet-rt-workers.h) =================================================================
 *
 * The virtual machine's FletVirtualMachine.Workers.cs and the classes of Runtime/Workers, natively. Each part below names
 * the class it mirrors. Locks are taken in one order only: a worker or a channel, then an inbox; the family, then
 * an inbox. Nothing here holds a lock while it runs Froglet code or allocates a cell.
 * --------------------------------------------------------------------------------------------------------- */

#if !defined(_WIN32)
#include <unistd.h>
#endif

/* The logical cores, unless FROGLET_THREADS, a number of 1 or more, says how many threads the program may use. */
FROGLET_RT_API int64_t froglet_cpu_count(void) {
    const char *threads = getenv("FROGLET_THREADS");
    if (threads != NULL) {
        char *end = NULL;
        long long wanted = strtoll(threads, &end, 10);
        while (end != NULL && (*end == ' ' || *end == '\t'))
            end++;
        if (end != threads && end != NULL && *end == '\0' && wanted > 0 && wanted <= INT32_MAX)
            return (int64_t)wanted;
    }
#if defined(_WIN32)
    DWORD count = GetActiveProcessorCount(ALL_PROCESSOR_GROUPS);
    return count > 0 ? (int64_t)count : 1;
#elif defined(_SC_NPROCESSORS_ONLN)
    long count = sysconf(_SC_NPROCESSORS_ONLN);
    return count > 0 ? (int64_t)count : 1;
#else
    return 1;
#endif
}

#ifdef FROGLET_RT_WORKERS

#include <stdio.h>
#if !defined(_WIN32)
#include <pthread.h>
#endif

/* ---- locks, condition variables and threads --------------------------------------------------------------- */

#if defined(_WIN32)
typedef SRWLOCK FrogletLock;
typedef CONDITION_VARIABLE FrogletCond;
#define FROGLET_LOCK_STATIC SRWLOCK_INIT
static void froglet_lock_init(FrogletLock *lock) { InitializeSRWLock(lock); }
static void froglet_lock_destroy(FrogletLock *lock) { (void)lock; }
static void froglet_lock(FrogletLock *lock) { AcquireSRWLockExclusive(lock); }
static void froglet_unlock(FrogletLock *lock) { ReleaseSRWLockExclusive(lock); }
static void froglet_cond_init(FrogletCond *cond) { InitializeConditionVariable(cond); }
static void froglet_cond_destroy(FrogletCond *cond) { (void)cond; }
static void froglet_cond_wait(FrogletCond *cond, FrogletLock *lock) {
    SleepConditionVariableSRW(cond, lock, INFINITE, 0);
}
static void froglet_cond_wait_for(FrogletCond *cond, FrogletLock *lock, double seconds) {
    double milliseconds = seconds * 1000.0;
    DWORD wait = milliseconds < 1.0 ? 1u : milliseconds > 3600000.0 ? 3600000u : (DWORD)milliseconds;
    SleepConditionVariableSRW(cond, lock, wait, 0);
}
static void froglet_cond_broadcast(FrogletCond *cond) { WakeAllConditionVariable(cond); }
#else
typedef pthread_mutex_t FrogletLock;
typedef pthread_cond_t FrogletCond;
#define FROGLET_LOCK_STATIC PTHREAD_MUTEX_INITIALIZER
static void froglet_lock_init(FrogletLock *lock) { pthread_mutex_init(lock, NULL); }
static void froglet_lock_destroy(FrogletLock *lock) { pthread_mutex_destroy(lock); }
static void froglet_lock(FrogletLock *lock) { pthread_mutex_lock(lock); }
static void froglet_unlock(FrogletLock *lock) { pthread_mutex_unlock(lock); }
static void froglet_cond_init(FrogletCond *cond) { pthread_cond_init(cond, NULL); }
static void froglet_cond_destroy(FrogletCond *cond) { pthread_cond_destroy(cond); }
static void froglet_cond_wait(FrogletCond *cond, FrogletLock *lock) { pthread_cond_wait(cond, lock); }
static void froglet_cond_wait_for(FrogletCond *cond, FrogletLock *lock, double seconds) {
    struct timespec until;
    timespec_get(&until, TIME_UTC);
    if (seconds > 3600.0)
        seconds = 3600.0;
    long long nanoseconds = (long long)until.tv_nsec + (long long)((seconds - (double)(long long)seconds) * 1e9);
    until.tv_sec += (time_t)seconds + (time_t)(nanoseconds / 1000000000LL);
    until.tv_nsec = (long)(nanoseconds % 1000000000LL);
    pthread_cond_timedwait(cond, lock, &until);
}
static void froglet_cond_broadcast(FrogletCond *cond) { pthread_cond_broadcast(cond); }
#endif

/* As the virtual machine's WorkerStackBytes: deep recursion in a worker is as deep as on the main thread. */
#define FROGLET_WORKER_STACK_BYTES (16u * 1024u * 1024u)

/* ---- parcels ---------------------------------------------------------------------------------------------- */

static bool froglet_parcel_reserve(FrogletParcel *parcel, size_t more) {
    if (parcel->length + more <= parcel->capacity)
        return true;
    size_t capacity = parcel->capacity == 0 ? 256 : parcel->capacity;
    while (capacity < parcel->length + more)
        capacity *= 2;
    unsigned char *grown = (unsigned char *)realloc(parcel->bytes, capacity);
    if (grown == NULL)
        return false;
    parcel->bytes = grown;
    parcel->capacity = capacity;
    return true;
}

static bool froglet_parcel_put(FrogletParcel *parcel, const void *data, size_t size) {
    if (!froglet_parcel_reserve(parcel, size))
        return false;
    if (size > 0)
        memcpy(parcel->bytes + parcel->length, data, size);
    parcel->length += size;
    return true;
}

/* ---- the shared handles ----------------------------------------------------------------------------------- */

typedef struct FrogletInbox FrogletInbox;
typedef struct FrogletWaiter FrogletWaiter;

/* A runtime's inbox: what other threads completed for it, run on its own thread when it next settles. */
struct FrogletInbox {
    FrogletLock lock;
    FrogletCond wake;
    int32_t references;
    FrogletWaiter *first;
    FrogletWaiter *last;
    size_t count;
    /* Set by the family when every runtime waits with nothing runnable: the waiting ends with FLET2042. */
    bool deadlocked;
};

enum {
    FROGLET_WAIT_JOIN = 1,
    FROGLET_WAIT_SEND,
    FROGLET_WAIT_RECEIVE,
    FROGLET_WAIT_NEXT,
    FROGLET_WAIT_CHILD_ENDED
};

enum {
    FROGLET_OUTCOME_PENDING = 0,
    FROGLET_OUTCOME_DONE,
    FROGLET_OUTCOME_REFUSED
};

/*
 * Someone waiting for a worker or a channel: a runtime's Future (inbox set), or a thread that blocks (inbox NULL),
 * which waits on the target's condition variable until `done`. The target fills the outcome under its own lock.
 */
struct FrogletWaiter {
    FrogletWaiter *next;
    FrogletWaiter *owned_previous;
    FrogletWaiter *owned_next;
    FrogletInbox *inbox;
    void *target;
    FrogletValue future;
    FrogletParcel parcel;
    uint8_t kind;
    uint8_t outcome;
    bool done;
};

/* FletWorker: the handle Worker.spawn returns, and what the worker's runtime ended with. */
typedef struct FrogletWorkerShared {
    FrogletLock lock;
    FrogletCond ended_signal;
    int32_t references;
    int64_t number;
    const char *entry_name;
    char placement[160];
    bool ended;
    bool observed;
    bool failed;
    bool failure_exact;
    bool result_shareable;
    FrogletInbox *result_owner;
    FrogletParcel result;
    char *failure_code;
    char *failure_message;
    FrogletWaiter *joiners;
    /* The start, which the worker's thread reads once. */
    FrogletParcel start;
    int32_t argument_count;
    FrogletInbox *inbox;
    FrogletInbox *parent;
    int affinity;
    int64_t core;
} FrogletWorkerShared;

/* FletWorkerChannel. */
typedef struct FrogletChannelShared {
    FrogletLock lock;
    FrogletCond changed;
    int32_t references;
    int64_t capacity;
    bool closed;
    FrogletParcel *items;
    size_t head;
    size_t count;
    size_t slots;
    FrogletWaiter *receivers;
    FrogletWaiter *receivers_last;
    FrogletWaiter *senders;
    FrogletWaiter *senders_last;
} FrogletChannelShared;

/* The cell a runtime holds a Worker or a WorkerChannel through. */
typedef struct FrogletProxy {
    FrogletObject header;
    void *shared;
} FrogletProxy;

typedef struct FrogletWorkerStepCell {
    FrogletObject header;
    FrogletValue value;
    bool done;
} FrogletWorkerStepCell;

static const uint16_t froglet_worker_step_references[] = { (uint16_t)offsetof(FrogletWorkerStepCell, value) };

FROGLET_RT_API const FrogletClassDef froglet_worker_class = {
    "Worker", (uint16_t)sizeof(FrogletProxy), 0, false, NULL, NULL, NULL, NULL, 0, 0, NULL, NULL, 0,
    FROGLET_NUMBERED(WORKER)
};
FROGLET_RT_API const FrogletClassDef froglet_channel_class = {
    "WorkerChannel", (uint16_t)sizeof(FrogletProxy), 0, false, NULL, NULL, NULL, NULL, 0, 0, NULL, NULL, 0,
    FROGLET_NUMBERED(CHANNEL)
};
FROGLET_RT_API const FrogletClassDef froglet_worker_step_class = {
    "WorkerStep", (uint16_t)sizeof(FrogletWorkerStepCell), 1, false, froglet_worker_step_references, NULL, NULL,
    NULL, 0, 0, NULL, NULL, 0, FROGLET_NUMBERED(WORKER_STEP)
};

/* What a contract naming Worker<T>, WorkerChannel<T> or WorkerStep accepts (FROGLET_CHECK_CLASS); T is erased. */
static const FrogletClassDef *const froglet_worker_class_members[] = { &froglet_worker_class };
static const FrogletClassDef *const froglet_channel_class_members[] = { &froglet_channel_class };
static const FrogletClassDef *const froglet_worker_step_class_members[] = { &froglet_worker_step_class };
FROGLET_RT_API const FrogletClassSet froglet_worker_class_set = { 1, froglet_worker_class_members };
FROGLET_RT_API const FrogletClassSet froglet_channel_class_set = { 1, froglet_channel_class_members };
FROGLET_RT_API const FrogletClassSet froglet_worker_step_class_set = { 1, froglet_worker_step_class_members };

static FrogletInbox *froglet_inbox_new(void) {
    FrogletInbox *inbox = (FrogletInbox *)calloc(1, sizeof *inbox);
    if (inbox == NULL)
        return NULL;
    froglet_lock_init(&inbox->lock);
    froglet_cond_init(&inbox->wake);
    inbox->references = 1;
    return inbox;
}

static void froglet_inbox_retain(FrogletInbox *inbox) {
    froglet_lock(&inbox->lock);
    inbox->references++;
    froglet_unlock(&inbox->lock);
}

static void froglet_inbox_release(FrogletInbox *inbox) {
    if (inbox == NULL)
        return;
    froglet_lock(&inbox->lock);
    bool last = --inbox->references == 0;
    froglet_unlock(&inbox->lock);
    if (!last)
        return;
    froglet_cond_destroy(&inbox->wake);
    froglet_lock_destroy(&inbox->lock);
    free(inbox);
}

/* Hands a completed waiter to the runtime it belongs to. */
static void froglet_inbox_post(FrogletInbox *inbox, FrogletWaiter *waiter) {
    waiter->next = NULL;
    froglet_lock(&inbox->lock);
    if (inbox->last == NULL)
        inbox->first = waiter;
    else
        inbox->last->next = waiter;
    inbox->last = waiter;
    inbox->count++;
    froglet_cond_broadcast(&inbox->wake);
    froglet_unlock(&inbox->lock);
}

static size_t froglet_inbox_count(FrogletInbox *inbox) {
    froglet_lock(&inbox->lock);
    size_t count = inbox->count;
    froglet_unlock(&inbox->lock);
    return count;
}

static void froglet_parcel_drop(FrogletParcel *parcel);
static void froglet_parcel_discard(FrogletParcel *parcel);

static void froglet_worker_shared_retain(FrogletWorkerShared *worker) {
    froglet_lock(&worker->lock);
    worker->references++;
    froglet_unlock(&worker->lock);
}

static void froglet_worker_shared_release(FrogletWorkerShared *worker) {
    froglet_lock(&worker->lock);
    bool last = --worker->references == 0;
    froglet_unlock(&worker->lock);
    if (!last)
        return;
    froglet_parcel_discard(&worker->result);
    froglet_parcel_drop(&worker->start);
    free(worker->failure_code);
    free(worker->failure_message);
    froglet_cond_destroy(&worker->ended_signal);
    froglet_lock_destroy(&worker->lock);
    free(worker);
}

static void froglet_channel_shared_retain(FrogletChannelShared *channel) {
    froglet_lock(&channel->lock);
    channel->references++;
    froglet_unlock(&channel->lock);
}

static void froglet_channel_shared_release(FrogletChannelShared *channel) {
    froglet_lock(&channel->lock);
    bool last = --channel->references == 0;
    froglet_unlock(&channel->lock);
    if (!last)
        return;
    /* Unread messages can own channel handles, including a pool's inboxes and outbox. */
    for (size_t index = 0; index < channel->count; index++)
        froglet_parcel_discard(&channel->items[(channel->head + index) % channel->slots]);
    free(channel->items);
    froglet_cond_destroy(&channel->changed);
    froglet_lock_destroy(&channel->lock);
    free(channel);
}

FROGLET_RT_API void froglet_workers_object_dead(FrogletObject *object) {
    if (froglet_class_of(object) == &froglet_worker_class)
        froglet_worker_shared_release((FrogletWorkerShared *)((FrogletProxy *)object)->shared);
    else if (froglet_class_of(object) == &froglet_channel_class)
        froglet_channel_shared_release((FrogletChannelShared *)((FrogletProxy *)object)->shared);
}

/* A new proxy holding one count of `shared`, which the caller has already taken. */
static FrogletValue froglet_proxy_new(const FrogletClassDef *klass, void *shared, FrogletStatus *status) {
    FrogletValue value = froglet_object_new(klass, status);
    if (froglet_failed(status))
        return froglet_null();
    ((FrogletProxy *)value.payload.reference)->shared = shared;
    return value;
}

static void *froglet_proxy_shared(FrogletValue value, const FrogletClassDef *klass, const char *what,
        FrogletStatus *status) {
    if (value.kind != FROGLET_OBJECT || froglet_class_of(froglet_as_object(value)) != klass) {
        froglet_fail(status, FROGLET_KIND_MISMATCH, what);
        return NULL;
    }
    return ((FrogletProxy *)value.payload.reference)->shared;
}

/* ---- what crosses: FletWorkerTransfer ---------------------------------------------------------------------
 *
 * The writer walks a value on the sender's thread; the reader builds it again on the receiver's, in its own heap.
 * Every cell written gets a number, in the order the reader numbers what it builds, so a cell met twice — shared,
 * or on a cycle — is written once and referred to after. Handles (Worker, WorkerChannel) cross as their shared
 * object: the parcel keeps one count of each it names until it is dropped. */

enum {
    /* SHARE: only what is immutable all the way down (IsShareable). ANY: a worker's result (CanHandBack). */
    FROGLET_CROSS_SHARE = 0,
    FROGLET_CROSS_ANY = 1,
    /* A function value at the top of what crosses: a spawn's entry, or a worker function (FLET2046). Its captures
       cross shareable; a function anywhere else does not cross, as on the virtual machine. */
    FROGLET_CROSS_FUNCTION = 2,
    /* MOVED: a Deque, a PriorityQueue, a sorted collection or a SlotMap given up with `move`; what it holds is SHARE's. */
    FROGLET_CROSS_MOVED = 3
};

#define FROGLET_TAG_BACK 0xFEu
#define FROGLET_TAG_HANDLE 0xFDu
#define FROGLET_CAPTURE_NONE 2u
/* What the reader numbers a capture cell as: no value kind is this. */
#define FROGLET_READ_CAPTURE 0xFCu

typedef struct FrogletWriter {
    FrogletParcel *parcel;
    const void **seen;
    uint32_t *numbers;
    size_t seen_capacity;
    size_t seen_count;
    uint32_t next_number;
    /* Whether nothing mutable was written: a result every joiner may take. */
    bool shareable;
    bool out_of_memory;
    /* What could not cross, written for a message: "a mutable List". */
    char refused[160];
} FrogletWriter;

static void froglet_writer_end(FrogletWriter *writer) {
    free(writer->seen);
    free(writer->numbers);
    writer->seen = NULL;
    writer->numbers = NULL;
}

static size_t froglet_pointer_slot(const void *pointer, size_t capacity) {
    uintptr_t bits = (uintptr_t)pointer;
    return (size_t)((bits >> 4) * 0x9E3779B97F4A7C15ull) & (capacity - 1);
}

/* True when the cell was written already: its back reference is written instead. Else it gets its number. */
static bool froglet_writer_seen(FrogletWriter *writer, const void *cell) {
    if (writer->seen_capacity != 0) {
        for (size_t slot = froglet_pointer_slot(cell, writer->seen_capacity);;
             slot = (slot + 1) & (writer->seen_capacity - 1)) {
            if (writer->seen[slot] == NULL)
                break;
            if (writer->seen[slot] == cell) {
                uint8_t tag = FROGLET_TAG_BACK;
                if (!froglet_parcel_put(writer->parcel, &tag, 1) ||
                        !froglet_parcel_put(writer->parcel, &writer->numbers[slot], sizeof(uint32_t)))
                    writer->out_of_memory = true;
                return true;
            }
        }
    }
    if ((writer->seen_count + 1) * 2 > writer->seen_capacity) {
        size_t capacity = writer->seen_capacity == 0 ? 64 : writer->seen_capacity * 2;
        const void **seen = (const void **)calloc(capacity, sizeof *seen);
        uint32_t *numbers = (uint32_t *)calloc(capacity, sizeof *numbers);
        if (seen == NULL || numbers == NULL) {
            free(seen);
            free(numbers);
            writer->out_of_memory = true;
            return false;
        }
        for (size_t old = 0; old < writer->seen_capacity; old++) {
            if (writer->seen[old] == NULL)
                continue;
            size_t slot = froglet_pointer_slot(writer->seen[old], capacity);
            while (seen[slot] != NULL)
                slot = (slot + 1) & (capacity - 1);
            seen[slot] = writer->seen[old];
            numbers[slot] = writer->numbers[old];
        }
        free(writer->seen);
        free(writer->numbers);
        writer->seen = seen;
        writer->numbers = numbers;
        writer->seen_capacity = capacity;
    }
    size_t slot = froglet_pointer_slot(cell, writer->seen_capacity);
    while (writer->seen[slot] != NULL)
        slot = (slot + 1) & (writer->seen_capacity - 1);
    writer->seen[slot] = cell;
    writer->numbers[slot] = writer->next_number++;
    writer->seen_count++;
    return false;
}

static bool froglet_write(FrogletWriter *writer, const void *data, size_t size) {
    if (!froglet_parcel_put(writer->parcel, data, size)) {
        writer->out_of_memory = true;
        return false;
    }
    return true;
}

static bool froglet_write_u8(FrogletWriter *writer, uint8_t value) { return froglet_write(writer, &value, 1); }
static bool froglet_write_i64(FrogletWriter *writer, int64_t value) {
    return froglet_write(writer, &value, sizeof value);
}
static bool froglet_write_pointer(FrogletWriter *writer, const void *pointer) {
    return froglet_write(writer, &pointer, sizeof pointer);
}
static bool froglet_write_text(FrogletWriter *writer, const char *text) {
    int64_t length = text == NULL ? -1 : (int64_t)strlen(text);
    return froglet_write_i64(writer, length) && (length <= 0 || froglet_write(writer, text, (size_t)length));
}

/* What a value is, as FletWorkerTransfer.Describe writes it for a message. */
static void froglet_describe_crossing(FrogletValue value, char *out, size_t size) {
    switch (value.kind) {
        case FROGLET_LIST: snprintf(out, size, "a mutable List"); return;
        case FROGLET_MAP: snprintf(out, size, "a mutable Map"); return;
        case FROGLET_SET: snprintf(out, size, "a mutable Set"); return;
        case FROGLET_DEQUE: snprintf(out, size, "a mutable Deque"); return;
        case FROGLET_PRIORITY_QUEUE: snprintf(out, size, "a mutable PriorityQueue"); return;
        case FROGLET_SORTED_SET: snprintf(out, size, "a mutable SortedSet"); return;
        case FROGLET_SORTED_MAP: snprintf(out, size, "a mutable SortedMap"); return;
        case FROGLET_SLOT_MAP: snprintf(out, size, "a mutable SlotMap"); return;
        case FROGLET_FUNCTION: snprintf(out, size, "a function"); return;
        case FROGLET_HANDLE: snprintf(out, size, "the native object '%s'", froglet_handle_type_name(value.auxiliary));
            return;
        case FROGLET_OBJECT: {
            const FrogletClassDef *klass = froglet_class_of(froglet_as_object(value));
            if (klass == &froglet_future_class)
                snprintf(out, size, "a Future");
            else if (klass->value_layout != NULL)
                snprintf(out, size, "a struct '%s'", klass->name);
            else if (klass->order == FROGLET_CLASS_OF_FOREIGN)
                snprintf(out, size, "an object of another language");
            else if (klass->order == FROGLET_CLASS_OF_HOST)
                snprintf(out, size, "the native object '%s'", klass->name);
            else
                snprintf(out, size, "an instance of the class '%s'", klass->name);
            return;
        }
        default: snprintf(out, size, "a value of kind %d", (int)value.kind); return;
    }
}

static bool froglet_writer_refuse(FrogletWriter *writer, FrogletValue value) {
    froglet_describe_crossing(value, writer->refused, sizeof writer->refused);
    return false;
}

static bool froglet_write_value(FrogletWriter *writer, FrogletValue value, int mode);

static bool froglet_write_map(FrogletWriter *writer, FrogletValue value, int mode) {
    const FrogletMap *map = froglet_as_map(value);
    const FrogletMapDef *definition = map->definition;
    if (!froglet_write_pointer(writer, definition) || !froglet_write_i64(writer, map->count))
        return false;
    bool keys = froglet_map_counted(definition->key_kind);
    bool values = froglet_map_counted(definition->value_kind);
    for (int64_t slot = 0; slot < map->used; slot++) {
        if (!froglet_map_alive(map, definition, slot))
            continue;
        if (!froglet_write(writer, froglet_map_entry(map, slot), definition->entry_size))
            return false;
        if (keys && !froglet_write_value(writer, froglet_map_key_value(map, slot), mode))
            return false;
        if (values && !froglet_write_value(writer, *froglet_map_value_value(map, slot), mode))
            return false;
    }
    return true;
}

static bool froglet_write_element(FrogletWriter *writer, const FrogletListDef *definition, const char *at, int mode) {
    return definition->holds_references ? froglet_write_value(writer, froglet_element_lent(definition, at), mode)
        : froglet_write(writer, at, definition->element_size);
}

static bool froglet_is_ordered_collection(uint8_t kind) {
    return kind == FROGLET_DEQUE || kind == FROGLET_PRIORITY_QUEUE || kind == FROGLET_SORTED_SET ||
        kind == FROGLET_SORTED_MAP || kind == FROGLET_SLOT_MAP;
}

/* A queue crosses with the numbers that order its ties, and a slot map with its free slots: its handles stay good, and the
 * next one given out is the one the sender would have given. */
static bool froglet_write_ordered(FrogletWriter *writer, FrogletValue value, int mode) {
    switch (value.kind) {
        case FROGLET_DEQUE: {
            const FrogletDeque *deque = froglet_as_deque(value);
            const FrogletListDef *definition = deque->definition;
            if (!froglet_write_pointer(writer, definition) || !froglet_write_i64(writer, deque->count))
                return false;
            for (int64_t index = 0; index < deque->count; index++) {
                if (!froglet_write_element(writer, definition, froglet_deque_at(deque, definition, index), mode))
                    return false;
            }
            return true;
        }
        case FROGLET_PRIORITY_QUEUE: {
            const FrogletPriorityQueue *queue = froglet_as_queue(value);
            const FrogletQueueDef *definition = queue->definition;
            if (!froglet_write_pointer(writer, definition) || !froglet_write_i64(writer, queue->count) ||
                    !froglet_write_i64(writer, queue->next_sequence))
                return false;
            for (int64_t index = 0; index < queue->count; index++) {
                const char *entry = froglet_queue_entry(queue->entries, definition, index);
                if (!froglet_write(writer, entry, sizeof(FrogletQueueHead)) ||
                        !froglet_write_element(writer, definition->item, entry + definition->item_offset, mode))
                    return false;
            }
            return true;
        }
        case FROGLET_SLOT_MAP: {
            const FrogletSlotMap *slots = froglet_as_slots(value);
            const FrogletListDef *definition = slots->definition;
            if (!froglet_write_pointer(writer, definition) || !froglet_write_i64(writer, slots->count) ||
                    !froglet_write_i64(writer, slots->slot_count) || !froglet_write_i64(writer, slots->free_head) ||
                    !froglet_write(writer, slots->slots, (size_t)slots->slot_count * sizeof *slots->slots) ||
                    !froglet_write(writer, slots->slot_of_value, (size_t)slots->count * sizeof *slots->slot_of_value))
                return false;
            for (int64_t index = 0; index < slots->count; index++) {
                if (!froglet_write_element(writer, definition, froglet_slots_at(slots, definition, index), mode))
                    return false;
            }
            return true;
        }
        default: {
            const FrogletSortedTree *tree = froglet_as_sorted(value);
            const FrogletSortedDef *definition = tree->definition;
            if (!froglet_write_pointer(writer, definition) || !froglet_write_i64(writer, froglet_sorted_count(tree)))
                return false;
            for (FrogletSortedNode *leaf = tree->first; leaf != NULL; leaf = leaf->next) {
                for (int64_t index = 0; index < leaf->count; index++) {
                    const char *key = froglet_sorted_key(leaf, definition, index);
                    const char *item = froglet_sorted_value(leaf, definition, index);
                    FrogletValue held;
                    if (froglet_sorted_counted_keys(definition)
                            ? !froglet_write_value(writer, froglet_part_read(definition->key_kind, key), mode)
                            : !froglet_write(writer, key, definition->key_size))
                        return false;
                    if (!froglet_sorted_counted_values(definition)) {
                        if (!froglet_write(writer, item, definition->value_size))
                            return false;
                        continue;
                    }
                    memcpy(&held, item, sizeof held);
                    if (!froglet_write_value(writer, held, mode))
                        return false;
                }
            }
            return true;
        }
    }
}

static bool froglet_write_value(FrogletWriter *writer, FrogletValue value, int mode) {
    uint8_t auxiliary = (uint8_t)(value.auxiliary & ~FROGLET_AUX_FRAME);
    switch (value.kind) {
        case FROGLET_NULL:
        case FROGLET_BOOL:
        case FROGLET_INTEGER:
        case FROGLET_FLOAT:
            return froglet_write_u8(writer, value.kind) && froglet_write_u8(writer, value.auxiliary) &&
                froglet_write(writer, &value.payload.bits, sizeof value.payload.bits);
        default:
            break;
    }
    void *cell = value.payload.reference;
    if (value.kind == FROGLET_OBJECT &&
            (froglet_class_of(froglet_as_object(value)) == &froglet_worker_class ||
             froglet_class_of(froglet_as_object(value)) == &froglet_channel_class)) {
        bool worker = froglet_class_of(froglet_as_object(value)) == &froglet_worker_class;
        void *shared = ((FrogletProxy *)cell)->shared;
        if (worker)
            froglet_worker_shared_retain((FrogletWorkerShared *)shared);
        else
            froglet_channel_shared_retain((FrogletChannelShared *)shared);
        /* The count is the parcel's until it is dropped: a handle stays alive while it is on its way. */
        return froglet_write_u8(writer, FROGLET_TAG_HANDLE) && froglet_write_u8(writer, worker ? 1u : 0u) &&
            froglet_write_pointer(writer, shared);
    }
    switch (value.kind) {
        case FROGLET_STRING: case FROGLET_RECORD: case FROGLET_ENUM: case FROGLET_ERROR: case FROGLET_LIST:
        case FROGLET_MAP: case FROGLET_SET: case FROGLET_OBJECT: case FROGLET_FUNCTION:
        case FROGLET_PERSISTENT_LIST: case FROGLET_PERSISTENT_MAP:
        case FROGLET_DEQUE: case FROGLET_PRIORITY_QUEUE: case FROGLET_SORTED_SET: case FROGLET_SORTED_MAP:
        case FROGLET_SLOT_MAP:
            break;
        default:
            return froglet_writer_refuse(writer, value);
    }
    if (value.kind == FROGLET_FUNCTION && mode != FROGLET_CROSS_FUNCTION)
        return froglet_writer_refuse(writer, value);
    /* What a reader refuses is refused before anything of it is written. */
    if (value.kind == FROGLET_OBJECT) {
        const FrogletClassDef *klass = froglet_class_of(froglet_as_object(value));
        if (klass == &froglet_future_class || klass == &froglet_future_link_class ||
                klass == &froglet_worker_step_class || klass->order == FROGLET_CLASS_OF_FOREIGN || klass->order == FROGLET_CLASS_OF_HOST)
            return froglet_writer_refuse(writer, value);
    }
    if (mode == FROGLET_CROSS_SHARE &&
            (value.kind == FROGLET_LIST || value.kind == FROGLET_MAP || value.kind == FROGLET_SET ||
             value.kind == FROGLET_OBJECT || froglet_is_ordered_collection(value.kind)))
        return froglet_writer_refuse(writer, value);
    if (froglet_writer_seen(writer, cell))
        return !writer->out_of_memory;
    if (writer->out_of_memory || !froglet_write_u8(writer, value.kind) || !froglet_write_u8(writer, auxiliary))
        return false;
    switch (value.kind) {
        case FROGLET_STRING: {
            const FrogletString *text = froglet_as_text(value);
            return froglet_write_i64(writer, text->length) && froglet_write_u8(writer, text->wide) &&
                froglet_write(writer, froglet_text_units(text), (size_t)text->length << text->wide);
        }
        case FROGLET_RECORD:
        case FROGLET_ENUM: {
            const FrogletRecord *record = froglet_as_record(value);
            const FrogletRecordDef *definition = froglet_definition_of(record);
            if (!froglet_write_pointer(writer, definition))
                return false;
            if (definition->slots != NULL)
                return froglet_write(writer, (const char *)record + sizeof(FrogletRecordHeader),
                    froglet_cell_size(definition) - sizeof(FrogletRecordHeader));
            for (int32_t index = 0; index < definition->field_count; index++) {
                if (!froglet_write_value(writer, froglet_record_part(record, index), mode))
                    return false;
            }
            return true;
        }
        case FROGLET_ERROR: {
            const froglet_error_value *error = &((const FrogletErrorCell *)cell)->error;
            return froglet_write_text(writer, error->code) && froglet_write_text(writer, error->message) &&
                froglet_write(writer, &error->site, sizeof error->site) &&
                froglet_write(writer, &error->site_length, sizeof error->site_length) &&
                froglet_write(writer, &error->site_source, sizeof error->site_source) &&
                froglet_write_u8(writer, error->exact ? 1u : 0u);
        }
        case FROGLET_LIST: {
            writer->shareable = false;
            const FrogletList *list = froglet_as_list(value);
            const FrogletListDef *definition = list->definition;
            if (!froglet_write_pointer(writer, definition) || !froglet_write_i64(writer, list->count))
                return false;
            if (!definition->holds_references)
                return froglet_write(writer, list->items, (size_t)list->count * definition->element_size);
            for (int64_t index = 0; index < list->count; index++) {
                if (!froglet_write_value(writer, froglet_list_lent(list, index), mode))
                    return false;
            }
            return true;
        }
        case FROGLET_MAP:
        case FROGLET_SET:
            writer->shareable = false;
            return froglet_write_map(writer, value, mode);
        case FROGLET_DEQUE:
        case FROGLET_PRIORITY_QUEUE:
        case FROGLET_SORTED_SET:
        case FROGLET_SORTED_MAP:
        case FROGLET_SLOT_MAP:
            writer->shareable = false;
            return froglet_write_ordered(writer, value, mode == FROGLET_CROSS_MOVED ? FROGLET_CROSS_SHARE : mode);
        case FROGLET_OBJECT: {
            writer->shareable = false;
            const FrogletObject *object = froglet_as_object(value);
            const FrogletClassDef *klass = froglet_class_of(object);
            if (!froglet_write_pointer(writer, klass) ||
                    !froglet_write(writer, (const char *)object + sizeof(FrogletObject),
                        klass->cell_size - sizeof(FrogletObject)))
                return false;
            for (uint16_t index = 0; index < klass->reference_count; index++) {
                if (!froglet_write_value(writer, froglet_reference_part(object, index), mode))
                    return false;
            }
            return true;
        }
        case FROGLET_PERSISTENT_LIST: {
            const FrogletPersistentList *list = froglet_as_vector(value);
            const FrogletListDef *definition = list->definition;
            if (!froglet_write_pointer(writer, definition) || !froglet_write_i64(writer, list->count))
                return false;
            for (int64_t index = 0; index < list->count; index++) {
                const char *at = froglet_vector_at(list, definition, index);
                if (!definition->holds_references) {
                    if (!froglet_write(writer, at, definition->element_size))
                        return false;
                    continue;
                }
                FrogletValue element;
                memcpy(&element, at, sizeof element);
                if (!froglet_write_value(writer, element, mode))
                    return false;
            }
            return true;
        }
        case FROGLET_PERSISTENT_MAP: {
            FrogletPersistentMap *map = froglet_as_champ(value);
            const FrogletChampDef *definition = map->definition;
            if (!froglet_write_pointer(writer, definition) || !froglet_write_i64(writer, map->count))
                return false;
            bool keys = froglet_champ_counted_keys(definition);
            bool values = froglet_champ_counted_values(definition);
            for (int64_t index = 0; index < map->count; index++) {
                FrogletStatus ignored = FROGLET_OK;
                const char *entry = froglet_champ_entry_at(map, definition, index, &ignored);
                if (entry == NULL) {
                    writer->out_of_memory = true;
                    return false;
                }
                if (!froglet_write(writer, entry, definition->entry_size))
                    return false;
                FrogletValue part;
                if (keys && !froglet_write_value(writer, froglet_part_read(definition->key_kind, entry + definition->key_offset), mode))
                    return false;
                if (values) {
                    memcpy(&part, entry + definition->value_offset, sizeof part);
                    if (!froglet_write_value(writer, part, mode))
                        return false;
                }
            }
            return true;
        }
        case FROGLET_FUNCTION: {
            const FrogletClosure *closure = froglet_as_closure(value);
            if (!froglet_write_pointer(writer, closure->definition))
                return false;
            for (int32_t index = 0; index < closure->definition->capture_count; index++) {
                const FrogletCell *capture = closure->captures[index];
                if (capture == NULL) {
                    if (!froglet_write_u8(writer, FROGLET_CAPTURE_NONE))
                        return false;
                    continue;
                }
                if (froglet_writer_seen(writer, capture)) {
                    if (writer->out_of_memory)
                        return false;
                    continue;
                }
                if (writer->out_of_memory || !froglet_write_u8(writer, capture->dynamic ? 1u : 0u))
                    return false;
                if (capture->dynamic) {
                    if (!froglet_write_value(writer, capture->as.value, FROGLET_CROSS_SHARE))
                        return false;
                } else if (!froglet_write(writer, &capture->as.i64, sizeof capture->as.i64)) {
                    return false;
                }
            }
            return true;
        }
        default:
            return froglet_writer_refuse(writer, value);
    }
}

/* Frees a parcel's bytes; froglet_parcel_discard also gives back the counts of the handles it names. */
static void froglet_parcel_drop(FrogletParcel *parcel) {
    free(parcel->bytes);
    parcel->bytes = NULL;
    parcel->length = 0;
    parcel->capacity = 0;
}

typedef struct FrogletReader {
    const unsigned char *at;
    const unsigned char *end;
    struct FrogletReadCell { void *pointer; uint8_t kind; uint8_t auxiliary; uint16_t variant; } *cells;
    size_t count;
    size_t capacity;
} FrogletReader;

static bool froglet_read(FrogletReader *reader, void *out, size_t size) {
    if ((size_t)(reader->end - reader->at) < size)
        return false;
    memcpy(out, reader->at, size);
    reader->at += size;
    return true;
}

static bool froglet_reader_note(FrogletReader *reader, void *pointer, uint8_t kind, uint8_t auxiliary) {
    if (reader->count == reader->capacity) {
        size_t capacity = reader->capacity == 0 ? 64 : reader->capacity * 2;
        struct FrogletReadCell *grown = (struct FrogletReadCell *)realloc(reader->cells, capacity * sizeof *grown);
        if (grown == NULL)
            return false;
        reader->cells = grown;
        reader->capacity = capacity;
    }
    reader->cells[reader->count].pointer = pointer;
    reader->cells[reader->count].kind = kind;
    reader->cells[reader->count].auxiliary = auxiliary;
    reader->cells[reader->count].variant = 0;
    reader->count++;
    return true;
}

static void froglet_reader_out_of_memory(FrogletStatus *status) {
    froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A value crossing between workers could not be rebuilt.");
}

static FrogletValue froglet_read_value(FrogletReader *reader, FrogletStatus *status);

static char *froglet_read_text_copy(FrogletReader *reader, bool *ok) {
    int64_t length;
    if (!froglet_read(reader, &length, sizeof length)) {
        *ok = false;
        return NULL;
    }
    if (length < 0)
        return NULL;
    char *text = (char *)malloc((size_t)length + 1);
    if (text == NULL || !froglet_read(reader, text, (size_t)length)) {
        free(text);
        *ok = false;
        return NULL;
    }
    text[length] = '\0';
    return text;
}

/* The texts of the failures this thread was told of, each once: kept until the thread ends, as a status may name them. */
typedef struct FrogletKeptText {
    struct FrogletKeptText *next;
    /* Whether the virtual machine words this failure the same: a handler may then read its message. */
    bool exact;
    char text[];
} FrogletKeptText;

static FROGLET_RT_TLS FrogletKeptText *froglet_kept_texts;

static const char *froglet_keep_text_as(const char *text, bool exact) {
    if (text == NULL)
        return NULL;
    for (FrogletKeptText *known = froglet_kept_texts; known != NULL; known = known->next) {
        if (known->exact == exact && strcmp(known->text, text) == 0)
            return known->text;
    }
    size_t length = strlen(text);
    FrogletKeptText *kept = (FrogletKeptText *)malloc(sizeof *kept + length + 1);
    if (kept == NULL)
        return "(the text could not be kept)";
    memcpy(kept->text, text, length + 1);
    kept->exact = exact;
    kept->next = froglet_kept_texts;
    froglet_kept_texts = kept;
    return kept->text;
}

static const char *froglet_keep_text(const char *text) { return froglet_keep_text_as(text, true); }

/* froglet_message_is_exact's answer for a failure std.workers raised in this thread: the texts it keeps are its own. */
FROGLET_RT_API bool froglet_workers_message_exact(const char *message) {
    for (const FrogletKeptText *kept = froglet_kept_texts; kept != NULL; kept = kept->next) {
        if (kept->text == message)
            return kept->exact;
    }
    return false;
}

static void froglet_kept_texts_free(void) {
    while (froglet_kept_texts != NULL) {
        FrogletKeptText *next = froglet_kept_texts->next;
        free(froglet_kept_texts);
        froglet_kept_texts = next;
    }
}

static bool froglet_read_map(FrogletReader *reader, FrogletValue map_value, FrogletStatus *status) {
    FrogletMap *map = froglet_as_map(map_value);
    const FrogletMapDef *definition = map->definition;
    int64_t count;
    if (!froglet_read(reader, &count, sizeof count))
        return false;
    bool keys = froglet_map_counted(definition->key_kind);
    bool values = froglet_map_counted(definition->value_kind);
    char *entry = (char *)malloc(definition->entry_size);
    if (entry == NULL)
        return false;
    bool ok = true;
    for (int64_t index = 0; index < count && ok; index++) {
        if (!froglet_read(reader, entry, definition->entry_size)) {
            ok = false;
            break;
        }
        int64_t integer_key = 0;
        FrogletValue key = froglet_null();
        if (keys) {
            key = froglet_read_value(reader, status);
            if (froglet_failed(status)) {
                ok = false;
                break;
            }
        } else {
            memcpy(&integer_key, entry + definition->key_offset, sizeof integer_key);
        }
        uint32_t hash;
        if (definition->key_offset != 0)
            memcpy(&hash, entry, sizeof hash);
        else
            hash = keys ? froglet_text_hash(froglet_as_text(key)) : froglet_hash_i64(integer_key);
        FrogletValue item = froglet_null();
        if (values) {
            item = froglet_read_value(reader, status);
            if (froglet_failed(status)) {
                froglet_release(&key);
                ok = false;
                break;
            }
        }
        int64_t slot = froglet_map_insert_slot(map, definition, hash, integer_key, key, status);
        froglet_release(&key);
        if (slot < 0) {
            froglet_release(&item);
            ok = false;
            break;
        }
        char *target = froglet_map_entry_of(map, definition, slot);
        size_t scalar = definition->value_kind == FROGLET_BOOL ? sizeof(bool)
            : definition->value_kind == FROGLET_INTEGER || definition->value_kind == FROGLET_FLOAT ? 8u : 0u;
        if (values)
            memcpy(target + definition->value_offset, &item, sizeof item);
        else if (scalar != 0)
            memcpy(target + definition->value_offset, entry + definition->value_offset, scalar);
    }
    free(entry);
    return ok;
}

/* Reads an element into an empty place. */
static bool froglet_read_element(FrogletReader *reader, const FrogletListDef *definition, char *at, FrogletStatus *status) {
    if (!definition->holds_references)
        return froglet_read(reader, at, definition->element_size);
    FrogletValue value = froglet_read_value(reader, status);
    if (froglet_failed(status))
        return false;
    froglet_element_put(definition, at, value);
    return true;
}

static bool froglet_read_sorted(FrogletReader *reader, FrogletSortedTree *tree, int64_t count, FrogletStatus *status) {
    const FrogletSortedDef *definition = tree->definition;
    bool keys = froglet_sorted_counted_keys(definition);
    bool values = froglet_sorted_counted_values(definition);
    for (int64_t index = 0; index < count; index++) {
        FrogletValue key_place = froglet_null();
        FrogletValue key = froglet_null();
        FrogletValue item = froglet_null();
        if (keys) {
            key = froglet_read_value(reader, status);
            if (froglet_failed(status))
                return false;
            froglet_part_put(definition->key_kind, (char *)&key_place, key);
        } else if (!froglet_read(reader, &key_place, definition->key_size)) {
            return false;
        }
        bool ok;
        if (values) {
            item = froglet_read_value(reader, status);
            ok = !froglet_failed(status);
        } else {
            ok = froglet_read(reader, &item, definition->value_size);
        }
        if (ok) {
            FrogletValue old = froglet_null();
            ok = froglet_sorted_store(tree, definition, &key_place, &item, true, &old, status) >= 0;
            if (ok)
                froglet_release_child(old);
            else if (values)
                froglet_release(&item);
        }
        froglet_release(&key);
        if (!ok)
            return false;
    }
    return true;
}

static bool froglet_read_slots(FrogletReader *reader, FrogletSlotMap *slots, int64_t count, FrogletStatus *status) {
    const FrogletListDef *definition = slots->definition;
    int64_t slot_count;
    int64_t free_head;
    if (!froglet_read(reader, &slot_count, sizeof slot_count) || !froglet_read(reader, &free_head, sizeof free_head))
        return false;
    int64_t rooms = 4;
    while (rooms < slot_count)
        rooms *= 2;
    if (slot_count > 0 && !froglet_slots_grow((void **)&slots->slots, rooms, sizeof *slots->slots, status))
        return false;
    int64_t places = 4;
    while (places < count)
        places *= 2;
    if (count > 0 && (!froglet_slots_grow((void **)&slots->values, places, definition->element_size, status) ||
            !froglet_slots_grow((void **)&slots->slot_of_value, places, sizeof *slots->slot_of_value, status)))
        return false;
    slots->value_capacity = count > 0 ? (int32_t)places : 0;
    if (slot_count > 0 && !froglet_read(reader, slots->slots, (size_t)slot_count * sizeof *slots->slots))
        return false;
    if (count > 0 && !froglet_read(reader, slots->slot_of_value, (size_t)count * sizeof *slots->slot_of_value))
        return false;
    slots->slot_count = (int32_t)slot_count;
    slots->free_head = (int32_t)free_head;
    for (int64_t index = 0; index < count; index++) {
        if (!froglet_read_element(reader, definition, froglet_slots_at(slots, definition, index), status))
            return false;
        slots->count = index + 1;
    }
    return true;
}

/* What froglet_write_ordered wrote; null, the status failed or not, when it could not be read. */
static inline FROGLET_ALWAYS_INLINE FrogletValue froglet_read_ordered(FrogletReader *reader, uint8_t kind, uint8_t auxiliary, FrogletStatus *status) {
    const void *definition;
    int64_t count;
    if (!froglet_read(reader, &definition, sizeof definition) || !froglet_read(reader, &count, sizeof count) || count < 0)
        return froglet_null();
    FrogletValue value = kind == FROGLET_DEQUE ? froglet_deque_new((const FrogletListDef *)definition, status)
        : kind == FROGLET_PRIORITY_QUEUE ? froglet_queue_new((const FrogletQueueDef *)definition, status)
        : kind == FROGLET_SLOT_MAP ? froglet_slots_new((const FrogletListDef *)definition, status)
        : froglet_sorted_new((const FrogletSortedDef *)definition, kind, status);
    if (froglet_failed(status))
        return froglet_null();
    value.auxiliary = auxiliary;
    if (!froglet_reader_note(reader, value.payload.reference, kind, auxiliary)) {
        froglet_release(&value);
        froglet_reader_out_of_memory(status);
        return froglet_null();
    }
    bool ok = true;
    if (kind == FROGLET_DEQUE) {
        FrogletDeque *deque = froglet_as_deque(value);
        const FrogletListDef *element = deque->definition;
        for (int64_t index = 0; index < count && ok; index++) {
            ok = froglet_deque_reserve_one(deque, element, status) &&
                froglet_read_element(reader, element, froglet_deque_back_slot(deque, element), status);
            if (ok)
                froglet_deque_pushed(deque);
        }
    } else if (kind == FROGLET_PRIORITY_QUEUE) {
        FrogletPriorityQueue *queue = froglet_as_queue(value);
        const FrogletQueueDef *layout = queue->definition;
        ok = froglet_read(reader, &queue->next_sequence, sizeof queue->next_sequence);
        for (int64_t index = 0; index < count && ok; index++) {
            ok = queue->count < queue->capacity || froglet_queue_grow(queue, layout, status);
            if (!ok)
                break;
            char *entry = froglet_queue_entry(queue->entries, layout, index);
            ok = froglet_read(reader, entry, sizeof(FrogletQueueHead)) &&
                froglet_read_element(reader, layout->item, entry + layout->item_offset, status);
            if (ok)
                queue->count++;
        }
    } else if (kind == FROGLET_SLOT_MAP) {
        ok = froglet_read_slots(reader, froglet_as_slots(value), count, status);
    } else {
        ok = froglet_read_sorted(reader, froglet_as_sorted(value), count, status);
    }
    if (!ok) {
        froglet_release(&value);
        return froglet_null();
    }
    return value;
}

/* Each kind's own: its family has it, so that a program with workers holds only those of the collections it makes. */
#define FROGLET_FAMILY_READER(NAME, KIND)     static FrogletValue froglet_family_##NAME##_read(void *reader, uint8_t auxiliary, FrogletStatus *status) {         return froglet_read_ordered((FrogletReader *)reader, KIND, auxiliary, status);     }
FROGLET_FAMILY_READER(deque, FROGLET_DEQUE)
FROGLET_FAMILY_READER(queue, FROGLET_PRIORITY_QUEUE)
FROGLET_FAMILY_READER(sorted_set, FROGLET_SORTED_SET)
FROGLET_FAMILY_READER(sorted_map, FROGLET_SORTED_MAP)
FROGLET_FAMILY_READER(slots, FROGLET_SLOT_MAP)

static FrogletValue froglet_read_value(FrogletReader *reader, FrogletStatus *status) {
    uint8_t kind;
    uint8_t auxiliary;
    if (!froglet_read(reader, &kind, 1))
        goto malformed;
    if (kind == FROGLET_TAG_BACK) {
        uint32_t number;
        if (!froglet_read(reader, &number, sizeof number) || number >= reader->count)
            goto malformed;
        FrogletValue value = froglet_null();
        value.payload.reference = reader->cells[number].pointer;
        value.kind = reader->cells[number].kind;
        value.auxiliary = reader->cells[number].auxiliary;
        value.variant = reader->cells[number].variant;
        return froglet_retain(value);
    }
    if (!froglet_read(reader, &auxiliary, 1))
        goto malformed;
    switch (kind) {
        case FROGLET_NULL:
        case FROGLET_BOOL:
        case FROGLET_INTEGER:
        case FROGLET_FLOAT: {
            FrogletValue value = froglet_null();
            if (!froglet_read(reader, &value.payload.bits, sizeof value.payload.bits))
                goto malformed;
            value.kind = kind;
            value.auxiliary = auxiliary;
            return value;
        }
        case FROGLET_TAG_HANDLE: {
            void *shared;
            if (!froglet_read(reader, &shared, sizeof shared))
                goto malformed;
            if (auxiliary == 1u)
                froglet_worker_shared_retain((FrogletWorkerShared *)shared);
            else
                froglet_channel_shared_retain((FrogletChannelShared *)shared);
            FrogletValue proxy = froglet_proxy_new(auxiliary == 1u ? &froglet_worker_class : &froglet_channel_class,
                shared, status);
            if (froglet_failed(status)) {
                if (auxiliary == 1u)
                    froglet_worker_shared_release((FrogletWorkerShared *)shared);
                else
                    froglet_channel_shared_release((FrogletChannelShared *)shared);
            }
            return proxy;
        }
        case FROGLET_STRING: {
            int64_t length;
            uint8_t wide;
            if (!froglet_read(reader, &length, sizeof length) || !froglet_read(reader, &wide, 1) || length < 0)
                goto malformed;
            FrogletString *text = froglet_text_allocate(length, wide, status);
            if (text == NULL)
                return froglet_null();
            FrogletValue value = froglet_from_text(text);
            if (!froglet_read(reader, froglet_text_units(text), (size_t)length << wide)) {
                froglet_release(&value);
                goto malformed;
            }
            text->length = length;
            if (!froglet_reader_note(reader, text, FROGLET_STRING, 0)) {
                froglet_release(&value);
                froglet_reader_out_of_memory(status);
                return froglet_null();
            }
            return value;
        }
        case FROGLET_RECORD:
        case FROGLET_ENUM: {
            const FrogletRecordDef *definition;
            if (!froglet_read(reader, &definition, sizeof definition))
                goto malformed;
            FrogletValue value = froglet_record_new(definition, status);
            if (froglet_failed(status))
                return froglet_null();
            value.kind = kind;
            value.auxiliary = auxiliary;
            value.variant = definition->variant;
            if (!froglet_reader_note(reader, value.payload.reference, kind, auxiliary)) {
                froglet_release(&value);
                froglet_reader_out_of_memory(status);
                return froglet_null();
            }
            reader->cells[reader->count - 1].variant = definition->variant;
            FrogletRecord *record = froglet_as_record(value);
            if (definition->slots != NULL) {
                if (!froglet_read(reader, (char *)record + sizeof(FrogletRecordHeader),
                        froglet_cell_size(definition) - sizeof(FrogletRecordHeader))) {
                    froglet_release(&value);
                    goto malformed;
                }
                return value;
            }
            for (int32_t index = 0; index < definition->field_count; index++) {
                FrogletValue field = froglet_read_value(reader, status);
                if (!froglet_failed(status))
                    froglet_record_set_part(record, index, field);
                if (froglet_failed(status)) {
                    froglet_release(&value);
                    return froglet_null();
                }
            }
            return value;
        }
        case FROGLET_ERROR: {
            bool ok = true;
            char *code = froglet_read_text_copy(reader, &ok);
            char *message = ok ? froglet_read_text_copy(reader, &ok) : NULL;
            froglet_error_value error = { NULL, NULL, -1, 0, 0, false, NULL, NULL };
            uint8_t exact = 0;
            ok = ok && froglet_read(reader, &error.site, sizeof error.site) &&
                froglet_read(reader, &error.site_length, sizeof error.site_length) &&
                froglet_read(reader, &error.site_source, sizeof error.site_source) &&
                froglet_read(reader, &exact, 1);
            FrogletErrorObject *texts = ok ? (FrogletErrorObject *)calloc(1, sizeof *texts) : NULL;
            if (texts == NULL) {
                free(code);
                free(message);
                if (!ok)
                    goto malformed;
                froglet_reader_out_of_memory(status);
                return froglet_null();
            }
            /* The cell alone holds its texts. */
            texts->value = froglet_null();
            texts->owned_code = code;
            texts->owned_message = message;
            texts->references = 1;
            error.code = texts->code = code;
            error.message = texts->message = message;
            error.exact = exact != 0;
            error.texts = texts;
            FrogletValue value = froglet_error_box(error, status);
            froglet_error_texts_release(texts);
            if (froglet_failed(status))
                return froglet_null();
            if (!froglet_reader_note(reader, value.payload.reference, FROGLET_ERROR, 0)) {
                froglet_release(&value);
                froglet_reader_out_of_memory(status);
                return froglet_null();
            }
            return value;
        }
        case FROGLET_LIST: {
            const FrogletListDef *definition;
            int64_t count;
            if (!froglet_read(reader, &definition, sizeof definition) || !froglet_read(reader, &count, sizeof count) ||
                    count < 0)
                goto malformed;
            FrogletValue value = froglet_list_new(definition, count, status);
            if (froglet_failed(status))
                return froglet_null();
            value.auxiliary = auxiliary;
            if (!froglet_reader_note(reader, value.payload.reference, FROGLET_LIST, auxiliary)) {
                froglet_release(&value);
                froglet_reader_out_of_memory(status);
                return froglet_null();
            }
            FrogletList *list = froglet_as_list(value);
            if (!definition->holds_references) {
                if (!froglet_read(reader, list->items, (size_t)count * definition->element_size)) {
                    froglet_release(&value);
                    goto malformed;
                }
                list->count = count;
                return value;
            }
            for (int64_t index = 0; index < count; index++) {
                FrogletValue item = froglet_read_value(reader, status);
                if (froglet_failed(status)) {
                    froglet_release(&value);
                    return froglet_null();
                }
                froglet_list_put(list, index, item);
                list->count = index + 1;
            }
            return value;
        }
        case FROGLET_MAP:
        case FROGLET_SET: {
            const FrogletMapDef *definition;
            if (!froglet_read(reader, &definition, sizeof definition))
                goto malformed;
            FrogletValue value = froglet_map_new(definition, status);
            if (froglet_failed(status))
                return froglet_null();
            value.kind = kind;
            value.auxiliary = auxiliary;
            if (!froglet_reader_note(reader, value.payload.reference, kind, auxiliary)) {
                froglet_release(&value);
                froglet_reader_out_of_memory(status);
                return froglet_null();
            }
            if (!froglet_read_map(reader, value, status)) {
                froglet_release(&value);
                if (!froglet_failed(status))
                    goto malformed;
                return froglet_null();
            }
            return value;
        }
        case FROGLET_DEQUE:
        case FROGLET_PRIORITY_QUEUE:
        case FROGLET_SORTED_SET:
        case FROGLET_SORTED_MAP:
        case FROGLET_SLOT_MAP: {
            FrogletValue value = froglet_family_of(kind)->read(reader, auxiliary, status);
            if (value.kind == FROGLET_NULL && !froglet_failed(status))
                goto malformed;
            return value;
        }
        case FROGLET_PERSISTENT_LIST: {
            const FrogletListDef *definition;
            int64_t count;
            if (!froglet_read(reader, &definition, sizeof definition) || !froglet_read(reader, &count, sizeof count) ||
                    count < 0)
                goto malformed;
            FrogletValue value = froglet_vector_new(definition, status);
            if (froglet_failed(status))
                return froglet_null();
            if (!froglet_reader_note(reader, value.payload.reference, value.kind, value.auxiliary)) {
                froglet_release(&value);
                froglet_reader_out_of_memory(status);
                return froglet_null();
            }
            char *element = (char *)malloc(definition->element_size);
            if (element == NULL) {
                froglet_release(&value);
                froglet_reader_out_of_memory(status);
                return froglet_null();
            }
            for (int64_t index = 0; index < count; index++) {
                if (definition->holds_references) {
                    FrogletValue item = froglet_read_value(reader, status);
                    if (froglet_failed(status))
                        break;
                    memcpy(element, &item, sizeof item);
                } else if (!froglet_read(reader, element, definition->element_size)) {
                    froglet_fail(status, "FLET9041", "A value crossing between workers arrived malformed.");
                    break;
                }
                if (!froglet_vector_append_owned(froglet_as_vector(value), definition, element, status)) {
                    froglet_element_drop_count(definition, element);
                    break;
                }
            }
            free(element);
            if (froglet_failed(status)) {
                froglet_release(&value);
                return froglet_null();
            }
            return value;
        }
        case FROGLET_PERSISTENT_MAP: {
            const FrogletChampDef *definition;
            int64_t count;
            if (!froglet_read(reader, &definition, sizeof definition) || !froglet_read(reader, &count, sizeof count) ||
                    count < 0)
                goto malformed;
            FrogletValue value = froglet_champ_new(definition, status);
            if (froglet_failed(status))
                return froglet_null();
            /* Each entry makes a new map: the number given now is pointed at the last one when it is done. */
            size_t number = reader->count;
            char *entry = (char *)malloc(definition->entry_size);
            if (entry == NULL || !froglet_reader_note(reader, value.payload.reference, value.kind, value.auxiliary)) {
                free(entry);
                froglet_release(&value);
                froglet_reader_out_of_memory(status);
                return froglet_null();
            }
            bool keys = froglet_champ_counted_keys(definition);
            bool values = froglet_champ_counted_values(definition);
            for (int64_t index = 0; index < count && !froglet_failed(status); index++) {
                if (!froglet_read(reader, entry, definition->entry_size)) {
                    froglet_fail(status, "FLET9041", "A value crossing between workers arrived malformed.");
                    break;
                }
                FrogletValue key = froglet_null();
                FrogletValue item = froglet_null();
                if (keys) {
                    key = froglet_read_value(reader, status);
                    if (froglet_failed(status))
                        break;
                    froglet_part_put(definition->key_kind, entry + definition->key_offset, key);
                }
                if (values) {
                    item = froglet_read_value(reader, status);
                    if (froglet_failed(status)) {
                        froglet_release(&key);
                        break;
                    }
                    memcpy(entry + definition->value_offset, &item, sizeof item);
                }
                FrogletValue next = froglet_champ_set(froglet_as_champ(value), definition, entry, status);
                froglet_release(&value);
                value = next;
            }
            free(entry);
            if (froglet_failed(status)) {
                froglet_release(&value);
                return froglet_null();
            }
            reader->cells[number].pointer = value.payload.reference;
            return value;
        }
        case FROGLET_OBJECT: {
            const FrogletClassDef *klass;
            if (!froglet_read(reader, &klass, sizeof klass))
                goto malformed;
            FrogletValue value = froglet_object_new(klass, status);
            if (froglet_failed(status))
                return froglet_null();
            value.auxiliary = auxiliary;
            FrogletObject *object = froglet_as_object(value);
            /* The fields as the sender's cell held them, then every counted one emptied before it is read again:
               until it is, the cell names cells of the sender's heap. */
            if (!froglet_read(reader, (char *)object + sizeof(FrogletObject), klass->cell_size - sizeof(FrogletObject))) {
                for (uint16_t index = 0; index < klass->reference_count; index++)
                    froglet_reference_clear(object, index);
                froglet_release(&value);
                goto malformed;
            }
            for (uint16_t index = 0; index < klass->reference_count; index++)
                froglet_reference_clear(object, index);
            if (!froglet_reader_note(reader, object, FROGLET_OBJECT, auxiliary)) {
                froglet_release(&value);
                froglet_reader_out_of_memory(status);
                return froglet_null();
            }
            for (uint16_t index = 0; index < klass->reference_count; index++) {
                FrogletValue field = froglet_read_value(reader, status);
                if (froglet_failed(status)) {
                    froglet_release(&value);
                    return froglet_null();
                }
                froglet_reference_set(object, index, field);
            }
            return value;
        }
        case FROGLET_FUNCTION: {
            const FrogletFunctionDef *definition;
            if (!froglet_read(reader, &definition, sizeof definition))
                goto malformed;
            FrogletValue value = froglet_closure_new(definition, (auxiliary & FROGLET_AUX_CYCLIC) != 0, status);
            if (froglet_failed(status))
                return froglet_null();
            if (!froglet_reader_note(reader, value.payload.reference, FROGLET_FUNCTION, value.auxiliary)) {
                froglet_release(&value);
                froglet_reader_out_of_memory(status);
                return froglet_null();
            }
            FrogletClosure *closure = froglet_as_closure(value);
            for (int32_t index = 0; index < definition->capture_count; index++) {
                uint8_t tag;
                if (!froglet_read(reader, &tag, 1)) {
                    froglet_release(&value);
                    goto malformed;
                }
                if (tag == FROGLET_CAPTURE_NONE)
                    continue;
                if (tag == FROGLET_TAG_BACK) {
                    uint32_t number;
                    if (!froglet_read(reader, &number, sizeof number) || number >= reader->count) {
                        froglet_release(&value);
                        goto malformed;
                    }
                    FrogletCell *shared_cell = (FrogletCell *)reader->cells[number].pointer;
                    froglet_cell_retain(shared_cell);
                    closure->captures[index] = shared_cell;
                    continue;
                }
                FrogletCell *capture = froglet_cell_new(tag == 1u, status);
                if (capture == NULL) {
                    froglet_release(&value);
                    return froglet_null();
                }
                closure->captures[index] = capture;
                if (!froglet_reader_note(reader, capture, FROGLET_READ_CAPTURE, 0)) {
                    froglet_release(&value);
                    froglet_reader_out_of_memory(status);
                    return froglet_null();
                }
                if (tag == 1u) {
                    capture->as.value = froglet_read_value(reader, status);
                    if (froglet_failed(status)) {
                        froglet_release(&value);
                        return froglet_null();
                    }
                } else if (!froglet_read(reader, &capture->as.i64, sizeof capture->as.i64)) {
                    froglet_release(&value);
                    goto malformed;
                }
            }
            return value;
        }
        default:
            goto malformed;
    }
malformed:
    froglet_fail(status, "FLET9041", "A value crossing between workers arrived malformed.");
    return froglet_null();
}

/* The parcel's counts of the handles it names, given back: what reading it made, or dropping it unread. */
static void froglet_parcel_release_handles(FrogletParcel *parcel);

static void froglet_reader_end(FrogletReader *reader) {
    free(reader->cells);
    reader->cells = NULL;
}

/* Reads the next of several values written one after the other (a worker's start): each was written with a writer of its
 * own, which numbered its cells from zero. */
static FrogletValue froglet_read_next(FrogletReader *reader, FrogletStatus *status) {
    reader->count = 0;
    return froglet_read_value(reader, status);
}

/* Reads one value out of a parcel written with one, into this thread's heap, and drops the parcel. */
static FrogletValue froglet_parcel_take(FrogletParcel *parcel, FrogletStatus *status) {
    FrogletReader reader = { parcel->bytes, parcel->bytes + parcel->length, NULL, 0, 0 };
    FrogletValue value = froglet_read_value(&reader, status);
    froglet_reader_end(&reader);
    froglet_parcel_release_handles(parcel);
    froglet_parcel_drop(parcel);
    return value;
}

/*
 * The handles a parcel names: its writer took a count of each, and whoever reads the parcel took its own, so the
 * parcel's go back here. A second pass over the bytes, rare enough (a parcel names a handle only when a Worker or a
 * WorkerChannel itself crosses) that a flag says whether it is needed.
 */
static void froglet_skip_value(FrogletReader *reader, bool release);

static void froglet_parcel_release_handles(FrogletParcel *parcel) {
    if (parcel->bytes == NULL || memchr(parcel->bytes, FROGLET_TAG_HANDLE, parcel->length) == NULL)
        return;
    FrogletReader reader = { parcel->bytes, parcel->bytes + parcel->length, NULL, 0, 0 };
    while (reader.at < reader.end)
        froglet_skip_value(&reader, true);
    froglet_reader_end(&reader);
}

/* Walks one value without building it; with `release`, gives back the parcel's count of each handle on the way. */
static void froglet_skip_bytes(FrogletReader *reader, size_t size) {
    reader->at = (size_t)(reader->end - reader->at) >= size ? reader->at + size : reader->end;
}

static void froglet_skip_element(FrogletReader *reader, const FrogletListDef *definition, bool release) {
    if (definition->holds_references)
        froglet_skip_value(reader, release);
    else
        froglet_skip_bytes(reader, definition->element_size);
}

static void froglet_skip_ordered(FrogletReader *reader, uint8_t kind, bool release) {
    const void *definition = NULL;
    int64_t count = 0;
    int64_t slot_count = 0;
    if (!froglet_read(reader, &definition, sizeof definition) || !froglet_read(reader, &count, sizeof count)) {
        reader->at = reader->end;
        return;
    }
    if (kind == FROGLET_PRIORITY_QUEUE) {
        froglet_skip_bytes(reader, sizeof(int64_t));
    } else if (kind == FROGLET_SLOT_MAP) {
        if (!froglet_read(reader, &slot_count, sizeof slot_count)) {
            reader->at = reader->end;
            return;
        }
        froglet_skip_bytes(reader, sizeof(int64_t) + (size_t)slot_count * sizeof(FrogletSlot) + (size_t)count * sizeof(int32_t));
    }
    for (int64_t index = 0; index < count && reader->at < reader->end; index++) {
        if (kind == FROGLET_PRIORITY_QUEUE) {
            froglet_skip_bytes(reader, sizeof(FrogletQueueHead));
            froglet_skip_element(reader, ((const FrogletQueueDef *)definition)->item, release);
        } else if (kind == FROGLET_SORTED_SET || kind == FROGLET_SORTED_MAP) {
            const FrogletSortedDef *sorted = (const FrogletSortedDef *)definition;
            if (froglet_sorted_counted_keys(sorted))
                froglet_skip_value(reader, release);
            else
                froglet_skip_bytes(reader, sorted->key_size);
            if (froglet_sorted_counted_values(sorted))
                froglet_skip_value(reader, release);
            else
                froglet_skip_bytes(reader, sorted->value_size);
        } else {
            froglet_skip_element(reader, (const FrogletListDef *)definition, release);
        }
    }
}

static void froglet_skip_value(FrogletReader *reader, bool release) {
    uint8_t kind;
    uint8_t auxiliary;
    if (!froglet_read(reader, &kind, 1)) {
        reader->at = reader->end;
        return;
    }
    if (kind == FROGLET_TAG_BACK) {
        reader->at = (size_t)(reader->end - reader->at) >= 4 ? reader->at + 4 : reader->end;
        return;
    }
    if (!froglet_read(reader, &auxiliary, 1)) {
        reader->at = reader->end;
        return;
    }
    /* Numbers are given as the reader gives them, so a back reference past this point stays meaningful. */
    if (kind != FROGLET_NULL && kind != FROGLET_BOOL && kind != FROGLET_INTEGER && kind != FROGLET_FLOAT &&
            kind != FROGLET_TAG_HANDLE)
        froglet_reader_note(reader, NULL, kind, auxiliary);
    switch (kind) {
        case FROGLET_NULL: case FROGLET_BOOL: case FROGLET_INTEGER: case FROGLET_FLOAT:
            reader->at = (size_t)(reader->end - reader->at) >= 8 ? reader->at + 8 : reader->end;
            return;
        case FROGLET_TAG_HANDLE: {
            void *shared = NULL;
            if (!froglet_read(reader, &shared, sizeof shared)) {
                reader->at = reader->end;
                return;
            }
            if (release) {
                if (auxiliary == 1u)
                    froglet_worker_shared_release((FrogletWorkerShared *)shared);
                else
                    froglet_channel_shared_release((FrogletChannelShared *)shared);
            }
            return;
        }
        case FROGLET_STRING: {
            int64_t length = 0;
            uint8_t wide = 0;
            if (!froglet_read(reader, &length, sizeof length) || !froglet_read(reader, &wide, 1) ||
                    (size_t)(reader->end - reader->at) < ((size_t)length << wide)) {
                reader->at = reader->end;
                return;
            }
            reader->at += (size_t)length << wide;
            return;
        }
        case FROGLET_RECORD:
        case FROGLET_ENUM: {
            const FrogletRecordDef *definition = NULL;
            if (!froglet_read(reader, &definition, sizeof definition)) {
                reader->at = reader->end;
                return;
            }
            if (definition->slots != NULL) {
                size_t size = froglet_cell_size(definition) - sizeof(FrogletRecordHeader);
                reader->at = (size_t)(reader->end - reader->at) >= size ? reader->at + size : reader->end;
                return;
            }
            for (int32_t index = 0; index < definition->field_count && reader->at < reader->end; index++)
                froglet_skip_value(reader, release);
            return;
        }
        case FROGLET_ERROR: {
            for (int text = 0; text < 2; text++) {
                int64_t length = 0;
                if (!froglet_read(reader, &length, sizeof length)) {
                    reader->at = reader->end;
                    return;
                }
                if (length > 0)
                    reader->at = (size_t)(reader->end - reader->at) >= (size_t)length ? reader->at + length : reader->end;
            }
            size_t rest = 3 * sizeof(int32_t) + 1;
            reader->at = (size_t)(reader->end - reader->at) >= rest ? reader->at + rest : reader->end;
            return;
        }
        case FROGLET_LIST: {
            const FrogletListDef *definition = NULL;
            int64_t count = 0;
            if (!froglet_read(reader, &definition, sizeof definition) || !froglet_read(reader, &count, sizeof count)) {
                reader->at = reader->end;
                return;
            }
            if (!definition->holds_references) {
                size_t size = (size_t)count * definition->element_size;
                reader->at = (size_t)(reader->end - reader->at) >= size ? reader->at + size : reader->end;
                return;
            }
            for (int64_t index = 0; index < count && reader->at < reader->end; index++)
                froglet_skip_value(reader, release);
            return;
        }
        case FROGLET_MAP:
        case FROGLET_SET: {
            const FrogletMapDef *definition = NULL;
            int64_t count = 0;
            if (!froglet_read(reader, &definition, sizeof definition) || !froglet_read(reader, &count, sizeof count)) {
                reader->at = reader->end;
                return;
            }
            bool keys = froglet_map_counted(definition->key_kind);
            bool values = froglet_map_counted(definition->value_kind);
            for (int64_t index = 0; index < count && reader->at < reader->end; index++) {
                reader->at = (size_t)(reader->end - reader->at) >= definition->entry_size
                    ? reader->at + definition->entry_size : reader->end;
                if (keys)
                    froglet_skip_value(reader, release);
                if (values)
                    froglet_skip_value(reader, release);
            }
            return;
        }
        case FROGLET_DEQUE:
        case FROGLET_PRIORITY_QUEUE:
        case FROGLET_SORTED_SET:
        case FROGLET_SORTED_MAP:
        case FROGLET_SLOT_MAP:
            froglet_skip_ordered(reader, kind, release);
            return;
        case FROGLET_PERSISTENT_LIST: {
            const FrogletListDef *definition = NULL;
            int64_t count = 0;
            if (!froglet_read(reader, &definition, sizeof definition) || !froglet_read(reader, &count, sizeof count)) {
                reader->at = reader->end;
                return;
            }
            for (int64_t index = 0; index < count && reader->at < reader->end; index++) {
                if (definition->holds_references)
                    froglet_skip_value(reader, release);
                else
                    reader->at = (size_t)(reader->end - reader->at) >= definition->element_size
                        ? reader->at + definition->element_size : reader->end;
            }
            return;
        }
        case FROGLET_PERSISTENT_MAP: {
            const FrogletChampDef *definition = NULL;
            int64_t count = 0;
            if (!froglet_read(reader, &definition, sizeof definition) || !froglet_read(reader, &count, sizeof count)) {
                reader->at = reader->end;
                return;
            }
            bool keys = froglet_champ_counted_keys(definition);
            bool values = froglet_champ_counted_values(definition);
            for (int64_t index = 0; index < count && reader->at < reader->end; index++) {
                reader->at = (size_t)(reader->end - reader->at) >= definition->entry_size
                    ? reader->at + definition->entry_size : reader->end;
                if (keys)
                    froglet_skip_value(reader, release);
                if (values)
                    froglet_skip_value(reader, release);
            }
            return;
        }
        case FROGLET_OBJECT: {
            const FrogletClassDef *klass = NULL;
            if (!froglet_read(reader, &klass, sizeof klass)) {
                reader->at = reader->end;
                return;
            }
            size_t size = klass->cell_size - sizeof(FrogletObject);
            reader->at = (size_t)(reader->end - reader->at) >= size ? reader->at + size : reader->end;
            for (uint16_t index = 0; index < klass->reference_count && reader->at < reader->end; index++)
                froglet_skip_value(reader, release);
            return;
        }
        case FROGLET_FUNCTION: {
            const FrogletFunctionDef *definition = NULL;
            if (!froglet_read(reader, &definition, sizeof definition)) {
                reader->at = reader->end;
                return;
            }
            for (int32_t index = 0; index < definition->capture_count && reader->at < reader->end; index++) {
                uint8_t tag = 0;
                froglet_read(reader, &tag, 1);
                if (tag == FROGLET_CAPTURE_NONE)
                    continue;
                if (tag == FROGLET_TAG_BACK) {
                    reader->at = (size_t)(reader->end - reader->at) >= 4 ? reader->at + 4 : reader->end;
                    continue;
                }
                froglet_reader_note(reader, NULL, FROGLET_READ_CAPTURE, 0);
                if (tag == 1u)
                    froglet_skip_value(reader, release);
                else
                    reader->at = (size_t)(reader->end - reader->at) >= 8 ? reader->at + 8 : reader->end;
            }
            return;
        }
        default:
            reader->at = reader->end;
            return;
    }
}

/* A parcel dropped unread: the handles it names are given back too. */
static void froglet_parcel_discard(FrogletParcel *parcel) {
    froglet_parcel_release_handles(parcel);
    froglet_parcel_drop(parcel);
}

/* Writes one value; false with the reason in the writer when it cannot cross as asked. */
static bool froglet_parcel_write(FrogletParcel *parcel, FrogletValue value, int mode, FrogletWriter *writer) {
    memset(writer, 0, sizeof *writer);
    writer->parcel = parcel;
    writer->shareable = true;
    size_t start = parcel->length;
    bool ok = froglet_write_value(writer, value, mode) && !writer->out_of_memory;
    froglet_writer_end(writer);
    if (!ok) {
        /* What was written goes, and with it the counts of the handles it named. */
        FrogletParcel tail = { parcel->bytes + start, parcel->length - start, 0 };
        froglet_parcel_release_handles(&tail);
        parcel->length = start;
    }
    return ok;
}

/*
 * FletWorkerTransfer.IsMovable: what `move x` may give up — a mutable collection or a class instance whose contents
 * are shareable (or proved so, `trusted`), so handing it over hands nothing else; or any shareable value.
 */
static bool froglet_parcel_write_moved(FrogletParcel *parcel, FrogletValue value, bool trusted, FrogletWriter *writer) {
    switch (value.kind) {
        case FROGLET_LIST:
        case FROGLET_MAP:
        case FROGLET_SET:
            break;
        case FROGLET_DEQUE:
        case FROGLET_PRIORITY_QUEUE:
        case FROGLET_SORTED_SET:
        case FROGLET_SORTED_MAP:
        case FROGLET_SLOT_MAP: {
            if (froglet_parcel_write(parcel, value, trusted ? FROGLET_CROSS_ANY : FROGLET_CROSS_MOVED, writer))
                return true;
            char inside[160];
            memcpy(inside, writer->refused, sizeof inside);
            snprintf(writer->refused, sizeof writer->refused, "it holds %.140s", inside);
            return false;
        }
        case FROGLET_OBJECT: {
            const FrogletClassDef *klass = froglet_class_of(froglet_as_object(value));
            if (klass->value_layout != NULL) {
                memset(writer, 0, sizeof *writer);
                snprintf(writer->refused, sizeof writer->refused,
                    "a struct, which is copied on every assignment and has nothing to move");
                return false;
            }
            if (klass == &froglet_future_class || klass == &froglet_worker_step_class ||
                    klass == &froglet_future_link_class)
                break;
            if (klass == &froglet_worker_class || klass == &froglet_channel_class)
                return froglet_parcel_write(parcel, value, FROGLET_CROSS_SHARE, writer);
            break;
        }
        default:
            if (froglet_parcel_write(parcel, value, FROGLET_CROSS_SHARE, writer))
                return true;
            {
                char what[160];
                froglet_describe_crossing(value, what, sizeof what);
                snprintf(writer->refused, sizeof writer->refused, "%s, which cannot move", what);
            }
            return false;
    }
    /* The container itself is written as a result is; its contents must be shareable, unless proved so. */
    if (trusted || (value.kind == FROGLET_LIST && !froglet_as_list(value)->definition->holds_references))
        return froglet_parcel_write(parcel, value, FROGLET_CROSS_ANY, writer);
    if (froglet_parcel_write(parcel, value, FROGLET_CROSS_ANY, writer)) {
        /* Check the contents: written again, shareable only, into a scratch parcel. */
        FrogletParcel check = { NULL, 0, 0 };
        FrogletWriter inner;
        bool shareable = true;
        char what[160] = { 0 };
        if (value.kind == FROGLET_LIST) {
            for (int64_t index = 0; index < froglet_as_list(value)->count && shareable; index++) {
                if (!froglet_parcel_write(&check, froglet_list_lent(froglet_as_list(value), index), FROGLET_CROSS_SHARE, &inner)) {
                    shareable = false;
                    snprintf(what, sizeof what, "its element %lld is %s", (long long)index, inner.refused);
                }
            }
        } else if (value.kind == FROGLET_OBJECT) {
            const FrogletObject *object = froglet_as_object(value);
            for (uint16_t index = 0; index < froglet_class_of(object)->reference_count && shareable; index++) {
                if (!froglet_parcel_write(&check, froglet_reference_part(object, index), FROGLET_CROSS_SHARE, &inner)) {
                    shareable = false;
                    snprintf(what, sizeof what, "its field %u holds %s", (unsigned)index, inner.refused);
                }
            }
        } else {
            const FrogletMap *map = froglet_as_map(value);
            const FrogletMapDef *definition = map->definition;
            for (int64_t slot = 0; slot < map->used && shareable; slot++) {
                if (!froglet_map_alive(map, definition, slot))
                    continue;
                if ((froglet_map_counted(definition->key_kind) &&
                        !froglet_parcel_write(&check, froglet_map_key_value(map, slot), FROGLET_CROSS_SHARE, &inner)) ||
                    (froglet_map_counted(definition->value_kind) &&
                        !froglet_parcel_write(&check, *froglet_map_value_value(map, slot), FROGLET_CROSS_SHARE, &inner))) {
                    shareable = false;
                    snprintf(what, sizeof what, "it holds %s", inner.refused);
                }
            }
        }
        froglet_parcel_discard(&check);
        if (shareable)
            return true;
        froglet_parcel_discard(parcel);
        memset(writer, 0, sizeof *writer);
        snprintf(writer->refused, sizeof writer->refused, "%s", what);
        return false;
    }
    char what[160];
    froglet_describe_crossing(value, what, sizeof what);
    snprintf(writer->refused, sizeof writer->refused, "%s, which cannot move", what);
    return false;
}

/* ---- the program's hooks and statics ----------------------------------------------------------------------- */

static const FrogletWorkerProgram *froglet_worker_program;

FROGLET_RT_API void froglet_workers_program(const FrogletWorkerProgram *program) {
    froglet_worker_program = program;
}

FROGLET_RT_API void froglet_parcel_put_global(FrogletParcel *parcel, int32_t index, FrogletValue value) {
    if (value.kind == FROGLET_NULL)
        return;
    size_t start = parcel->length;
    FrogletWriter writer;
    if (!froglet_parcel_put(parcel, &index, sizeof index) ||
            !froglet_parcel_write(parcel, value, FROGLET_CROSS_SHARE, &writer))
        parcel->length = start;
}

/* ---- the runtime of this thread ----------------------------------------------------------------------------- */

static FROGLET_RT_TLS FrogletInbox *froglet_inbox_now;
/* Operations another thread will finish and post here: a spawned worker not yet ended, a join, a send or receive. */
static FROGLET_RT_TLS int64_t froglet_pending_external;
/* This runtime's waiters still queued on a worker or a channel, cancelled if it ends before they complete. */
static FROGLET_RT_TLS FrogletWaiter *froglet_waiters_now;
static FROGLET_RT_TLS FrogletWorkerShared **froglet_spawned;
static FROGLET_RT_TLS size_t froglet_spawned_count;
static FROGLET_RT_TLS size_t froglet_spawned_capacity;
static FROGLET_RT_TLS FrogletWorkerShared *froglet_running_as;
static FROGLET_RT_TLS bool froglet_in_family;
static FROGLET_RT_TLS char froglet_worker_message[512];

static FrogletInbox *froglet_inbox_of_this_thread(void) {
    if (froglet_inbox_now == NULL)
        froglet_inbox_now = froglet_inbox_new();
    return froglet_inbox_now;
}

static void froglet_waiter_own(FrogletWaiter *waiter) {
    waiter->owned_previous = NULL;
    waiter->owned_next = froglet_waiters_now;
    if (froglet_waiters_now != NULL)
        froglet_waiters_now->owned_previous = waiter;
    froglet_waiters_now = waiter;
}

static void froglet_waiter_disown(FrogletWaiter *waiter) {
    if (waiter->owned_previous != NULL)
        waiter->owned_previous->owned_next = waiter->owned_next;
    else if (froglet_waiters_now == waiter)
        froglet_waiters_now = waiter->owned_next;
    if (waiter->owned_next != NULL)
        waiter->owned_next->owned_previous = waiter->owned_previous;
    waiter->owned_previous = NULL;
    waiter->owned_next = NULL;
}

/* A waiter for this runtime's Future, which it counts; NULL when out of memory. */
static FrogletWaiter *froglet_waiter_new(uint8_t kind, void *target, FrogletValue future) {
    FrogletInbox *inbox = froglet_inbox_of_this_thread();
    FrogletWaiter *waiter = (FrogletWaiter *)calloc(1, sizeof *waiter);
    if (inbox == NULL || waiter == NULL) {
        free(waiter);
        return NULL;
    }
    froglet_inbox_retain(inbox);
    waiter->inbox = inbox;
    waiter->kind = kind;
    waiter->target = target;
    waiter->future = froglet_retain(future);
    return waiter;
}

/* Under the target's lock: tells the waiter it is done, posting it or waking the thread that blocks on it. */
static void froglet_waiter_fire(FrogletWaiter *waiter, uint8_t outcome, FrogletCond *target_signal) {
    waiter->outcome = outcome;
    if (waiter->inbox != NULL) {
        froglet_inbox_post(waiter->inbox, waiter);
    } else {
        waiter->done = true;
        froglet_cond_broadcast(target_signal);
    }
}

/* ---- the family: FletWorkerFamily --------------------------------------------------------------------------- */

static struct {
    FrogletLock lock;
    FrogletInbox **members;
    size_t count;
    size_t capacity;
    size_t blocked;
    bool deadlocked;
    int64_t next_number;
    /* The channels made with closeWhenIdle: closed, instead of a deadlock, once every member waits. One count each. */
    FrogletChannelShared **idle;
    size_t idle_count;
    size_t idle_capacity;
    /* A member is closing those channels: some of the runtimes they wake have no news yet, so nobody is stuck. */
    bool closing;
} froglet_family = { FROGLET_LOCK_STATIC, NULL, 0, 0, 0, false, 0, NULL, 0, 0, false };

static void froglet_channel_shared_close(FrogletChannelShared *channel);

/*
 * Under the family's lock. A post before this check is in an inbox and seen; one after it needs a member that runs.
 * When the family would be stuck and closeWhenIdle channels are open, hands them back (with their counts) to be closed
 * outside the lock instead, and sets *idle_count; otherwise returns NULL.
 */
static FrogletChannelShared **froglet_family_check(size_t *idle_count) {
    *idle_count = 0;
    if (froglet_family.deadlocked || froglet_family.closing || froglet_family.count == 0 ||
            froglet_family.blocked < froglet_family.count)
        return NULL;
    for (size_t index = 0; index < froglet_family.count; index++) {
        if (froglet_inbox_count(froglet_family.members[index]) > 0)
            return NULL;
    }
    if (froglet_family.idle_count > 0) {
        FrogletChannelShared **idle = froglet_family.idle;
        *idle_count = froglet_family.idle_count;
        froglet_family.idle = NULL;
        froglet_family.idle_count = 0;
        froglet_family.idle_capacity = 0;
        froglet_family.closing = true;
        return idle;
    }
    froglet_family.deadlocked = true;
    for (size_t index = 0; index < froglet_family.count; index++) {
        FrogletInbox *member = froglet_family.members[index];
        froglet_lock(&member->lock);
        member->deadlocked = true;
        froglet_cond_broadcast(&member->wake);
        froglet_unlock(&member->lock);
    }
    return NULL;
}

/*
 * Closing wakes the runtimes waiting on the channels; when none was waiting, nothing would check again, so the family
 * looks once more, now without them. Called without the family's lock.
 */
static void froglet_family_close_idle(FrogletChannelShared **idle, size_t count) {
    while (idle != NULL) {
        for (size_t index = 0; index < count; index++) {
            froglet_channel_shared_close(idle[index]);
            froglet_channel_shared_release(idle[index]);
        }
        free(idle);
        froglet_lock(&froglet_family.lock);
        froglet_family.closing = false;
        idle = froglet_family_check(&count);
        froglet_unlock(&froglet_family.lock);
    }
}

static bool froglet_family_add_idle(FrogletChannelShared *channel) {
    froglet_lock(&froglet_family.lock);
    if (froglet_family.idle_count == froglet_family.idle_capacity) {
        size_t capacity = froglet_family.idle_capacity == 0 ? 4 : froglet_family.idle_capacity * 2;
        FrogletChannelShared **grown =
            (FrogletChannelShared **)realloc(froglet_family.idle, capacity * sizeof *grown);
        if (grown == NULL) {
            froglet_unlock(&froglet_family.lock);
            return false;
        }
        froglet_family.idle = grown;
        froglet_family.idle_capacity = capacity;
    }
    froglet_channel_shared_retain(channel);
    froglet_family.idle[froglet_family.idle_count++] = channel;
    froglet_unlock(&froglet_family.lock);
    return true;
}

static bool froglet_family_join(FrogletInbox *inbox) {
    froglet_lock(&froglet_family.lock);
    if (froglet_family.count == froglet_family.capacity) {
        size_t capacity = froglet_family.capacity == 0 ? 8 : froglet_family.capacity * 2;
        FrogletInbox **grown = (FrogletInbox **)realloc(froglet_family.members, capacity * sizeof *grown);
        if (grown == NULL) {
            froglet_unlock(&froglet_family.lock);
            return false;
        }
        froglet_family.members = grown;
        froglet_family.capacity = capacity;
    }
    froglet_inbox_retain(inbox);
    froglet_family.members[froglet_family.count++] = inbox;
    froglet_unlock(&froglet_family.lock);
    return true;
}

static void froglet_family_leave(FrogletInbox *inbox) {
    froglet_lock(&froglet_family.lock);
    for (size_t index = 0; index < froglet_family.count; index++) {
        if (froglet_family.members[index] == inbox) {
            froglet_family.members[index] = froglet_family.members[--froglet_family.count];
            froglet_inbox_release(inbox);
            break;
        }
    }
    size_t idle_count;
    FrogletChannelShared **idle = froglet_family_check(&idle_count);
    froglet_unlock(&froglet_family.lock);
    froglet_family_close_idle(idle, idle_count);
}

/* Waits until this runtime's inbox has work: false when the family deadlocked instead. */
static bool froglet_family_wait(FrogletInbox *inbox) {
    if (!froglet_in_family) {
        if (!froglet_family_join(inbox))
            return false;
        froglet_in_family = true;
    }
    froglet_lock(&froglet_family.lock);
    if (froglet_family.deadlocked) {
        froglet_unlock(&froglet_family.lock);
        return false;
    }
    if (froglet_inbox_count(inbox) > 0) {
        froglet_unlock(&froglet_family.lock);
        return true;
    }
    froglet_family.blocked++;
    size_t idle_count;
    FrogletChannelShared **idle = froglet_family_check(&idle_count);
    froglet_unlock(&froglet_family.lock);
    froglet_family_close_idle(idle, idle_count);

    froglet_lock(&inbox->lock);
    /* Woken by a post or by the deadlock; the timeout only bounds a missed wake. */
    while (inbox->count == 0 && !inbox->deadlocked)
        froglet_cond_wait_for(&inbox->wake, &inbox->lock, 0.2);
    bool work = inbox->count > 0;
    froglet_unlock(&inbox->lock);

    froglet_lock(&froglet_family.lock);
    froglet_family.blocked--;
    bool deadlocked = froglet_family.deadlocked;
    froglet_unlock(&froglet_family.lock);
    /* The deadlock first, as on the virtual machine: a worker it failed may have posted its news already. */
    (void)work;
    return !deadlocked;
}

/* ---- completing this runtime's Futures ---------------------------------------------------------------------- */

static FrogletValue froglet_workers_result(bool failed, FrogletValue payload, FrogletStatus *status) {
    FrogletValue result = froglet_enum_new(&froglet_result_variants[failed ? froglet_result_err : froglet_result_ok],
        status);
    if (froglet_failed(status))
        return froglet_null();
    if (!froglet_record_init_field(result, 0, payload, status))
        froglet_release(&result);
    return result;
}

/* Completes a Future this runtime made with Ok(payload) or Err(payload); both borrowed. */
static void froglet_workers_complete(FrogletValue future, bool failed, FrogletValue payload, FrogletStatus *status) {
    FrogletValue result = froglet_workers_result(failed, payload, status);
    if (froglet_failed(status))
        return;
    froglet_future_settle_with(future, result, status);
    froglet_release(&result);
}

static FrogletValue froglet_static_error(const char *code, const char *message, FrogletStatus *status) {
    froglet_error_value error = { code, message, -1, 0, 0, true, NULL, NULL };
    return froglet_error_box(error, status);
}

static void froglet_complete_with_error(FrogletValue future, const char *code, const char *message,
        FrogletStatus *status) {
    FrogletValue error = froglet_static_error(code, message, status);
    if (froglet_failed(status))
        return;
    froglet_workers_complete(future, true, error, status);
    froglet_release(&error);
}

/* A worker's outcome, for this runtime: its result read into this heap, else its failure into `status`. */
static FrogletValue froglet_worker_take_result(FrogletWorkerShared *worker, FrogletStatus *status) {
    FrogletInbox *claimant = froglet_inbox_of_this_thread();
    froglet_lock(&worker->lock);
    if (worker->failed) {
        const char *code = froglet_keep_text(worker->failure_code);
        const char *message = froglet_keep_text_as(worker->failure_message, worker->failure_exact);
        froglet_unlock(&worker->lock);
        froglet_fail(status, code, message);
        return froglet_null();
    }
    if (!worker->result_shareable && worker->result_owner != NULL && worker->result_owner != claimant) {
        froglet_unlock(&worker->lock);
        snprintf(froglet_worker_message, sizeof froglet_worker_message,
            "Worker #%lld returned a mutable value, and another runtime already took it: a mutable value has one "
            "owner. Join the worker from one runtime, or return an immutable value (a record, a PersistentList) "
            "that every joiner can share.", (long long)worker->number);
        froglet_fail(status, "FLET2044", froglet_keep_text(froglet_worker_message));
        return froglet_null();
    }
    if (!worker->result_shareable)
        worker->result_owner = claimant;
    /* The bytes are read under the lock: another joiner reads them at the same time otherwise. Reading takes this
       runtime's cells only, never another thread's. */
    FrogletReader reader = { worker->result.bytes, worker->result.bytes + worker->result.length, NULL, 0, 0 };
    FrogletValue value = worker->result.length == 0 ? froglet_null() : froglet_read_value(&reader, status);
    froglet_reader_end(&reader);
    froglet_unlock(&worker->lock);
    return value;
}

/* The Error a failure is, made in this runtime: what a join's Future fails with. */
static FrogletValue froglet_error_of_failure(const FrogletStatus *failure, bool exact, FrogletStatus *status) {
    /* The failure's texts, which the status may only borrow, last as long as the thread. */
    froglet_error_value error = { froglet_keep_text(failure->code), froglet_keep_text_as(failure->message, exact), -1, 0, 0,
        exact, NULL, NULL };
    return froglet_error_box(error, status);
}

static void froglet_join_complete(FrogletWorkerShared *worker, FrogletValue future, FrogletStatus *status) {
    FrogletStatus outcome = FROGLET_OK;
    FrogletValue value = froglet_worker_take_result(worker, &outcome);
    if (froglet_failed(&outcome)) {
        bool exact;
        froglet_lock(&worker->lock);
        exact = worker->failed ? worker->failure_exact : true;
        froglet_unlock(&worker->lock);
        FrogletValue error = froglet_error_of_failure(&outcome, exact, status);
        if (!froglet_failed(status))
            froglet_workers_complete(future, true, error, status);
        froglet_release(&error);
        return;
    }
    froglet_workers_complete(future, false, value, status);
    froglet_release(&value);
}

static FrogletValue froglet_worker_step_new(FrogletValue value, bool done, FrogletStatus *status) {
    FrogletValue step = froglet_object_new(&froglet_worker_step_class, status);
    if (froglet_failed(status))
        return froglet_null();
    FrogletWorkerStepCell *cell = (FrogletWorkerStepCell *)step.payload.reference;
    cell->value = froglet_retain(value);
    cell->done = done;
    return step;
}

/* What receive or next completes with, once a value arrived (`received`) or the channel ended. */
static void froglet_receive_complete(FrogletValue future, bool for_await, bool received, FrogletParcel *parcel,
        FrogletStatus *status) {
    FrogletValue value = froglet_null();
    if (received) {
        value = froglet_parcel_take(parcel, status);
        if (froglet_failed(status))
            return;
    }
    if (for_await) {
        FrogletValue step = froglet_worker_step_new(value, !received, status);
        if (!froglet_failed(status))
            froglet_workers_complete(future, false, step, status);
        froglet_release(&step);
    } else if (received) {
        froglet_workers_complete(future, false, value, status);
    } else {
        froglet_complete_with_error(future, "ChannelClosed", "This WorkerChannel is closed and empty.", status);
    }
    froglet_release(&value);
}

static void froglet_workers_note_failure(const FrogletStatus *status) {
    froglet_keep_continuation_failure(status);
}

/* Runs what other threads completed for this runtime: each completes one of its Futures. */
static void froglet_inbox_drain(void) {
    FrogletInbox *inbox = froglet_inbox_now;
    if (inbox == NULL)
        return;
    froglet_lock(&inbox->lock);
    FrogletWaiter *waiter = inbox->first;
    inbox->first = NULL;
    inbox->last = NULL;
    inbox->count = 0;
    froglet_unlock(&inbox->lock);
    while (waiter != NULL) {
        FrogletWaiter *next = waiter->next;
        FrogletStatus status = FROGLET_OK;
        froglet_pending_external--;
        switch (waiter->kind) {
            case FROGLET_WAIT_CHILD_ENDED:
                break;
            case FROGLET_WAIT_JOIN:
                froglet_waiter_disown(waiter);
                froglet_join_complete((FrogletWorkerShared *)waiter->target, waiter->future, &status);
                froglet_worker_shared_release((FrogletWorkerShared *)waiter->target);
                break;
            case FROGLET_WAIT_SEND:
                froglet_waiter_disown(waiter);
                if (waiter->outcome == FROGLET_OUTCOME_DONE)
                    froglet_workers_complete(waiter->future, false, froglet_null(), &status);
                else
                    froglet_complete_with_error(waiter->future, "ChannelClosed",
                        "This WorkerChannel was closed before the value could be sent.", &status);
                froglet_channel_shared_release((FrogletChannelShared *)waiter->target);
                break;
            default:
                froglet_waiter_disown(waiter);
                froglet_receive_complete(waiter->future, waiter->kind == FROGLET_WAIT_NEXT,
                    waiter->outcome == FROGLET_OUTCOME_DONE, &waiter->parcel, &status);
                froglet_channel_shared_release((FrogletChannelShared *)waiter->target);
                break;
        }
        froglet_workers_note_failure(&status);
        froglet_parcel_discard(&waiter->parcel);
        froglet_release(&waiter->future);
        froglet_inbox_release(waiter->inbox);
        free(waiter);
        waiter = next;
    }
}

/* ---- channels: FletWorkerChannel ----------------------------------------------------------------------------- */

static FrogletChannelShared *froglet_as_channel(FrogletValue value, FrogletStatus *status) {
    return (FrogletChannelShared *)froglet_proxy_shared(value, &froglet_channel_class,
        "A WorkerChannel method was called on a value that is not a WorkerChannel.", status);
}

FROGLET_RT_API FrogletValue froglet_channel_new(int64_t capacity, FrogletStatus *status) {
    if (capacity < 0 || capacity > INT32_MAX) {
        froglet_fail(status, "SyncError", froglet_keep_text("A WorkerChannel's capacity is 0, for unbounded, or more."));
        return froglet_null();
    }
    FrogletChannelShared *channel = (FrogletChannelShared *)calloc(1, sizeof *channel);
    if (channel == NULL) {
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A WorkerChannel could not be allocated.");
        return froglet_null();
    }
    froglet_lock_init(&channel->lock);
    froglet_cond_init(&channel->changed);
    channel->references = 1;
    channel->capacity = capacity;
    FrogletValue proxy = froglet_proxy_new(&froglet_channel_class, channel, status);
    if (froglet_failed(status))
        froglet_channel_shared_release(channel);
    return proxy;
}

/* `WorkerChannel<T>(capacity, closeWhenIdle: b)`: with b, the family closes it instead of a deadlock. */
FROGLET_RT_API FrogletValue froglet_channel_new_idle(int64_t capacity, bool close_when_idle, FrogletStatus *status) {
    FrogletValue proxy = froglet_channel_new(capacity, status);
    if (froglet_failed(status) || !close_when_idle)
        return proxy;
    if (!froglet_family_add_idle((FrogletChannelShared *)((FrogletProxy *)proxy.payload.reference)->shared)) {
        froglet_release(&proxy);
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A WorkerChannel could not be allocated.");
        return froglet_null();
    }
    return proxy;
}

/* Under the channel's lock: takes a parcel (moved in) into the buffer. False when out of memory. */
static bool froglet_channel_push(FrogletChannelShared *channel, FrogletParcel *parcel) {
    if (channel->count == channel->slots) {
        size_t slots = channel->slots == 0 ? 8 : channel->slots * 2;
        FrogletParcel *grown = (FrogletParcel *)malloc(slots * sizeof *grown);
        if (grown == NULL)
            return false;
        for (size_t index = 0; index < channel->count; index++)
            grown[index] = channel->items[(channel->head + index) % channel->slots];
        free(channel->items);
        channel->items = grown;
        channel->head = 0;
        channel->slots = slots;
    }
    channel->items[(channel->head + channel->count) % channel->slots] = *parcel;
    channel->count++;
    memset(parcel, 0, sizeof *parcel);
    return true;
}

static void froglet_channel_pop(FrogletChannelShared *channel, FrogletParcel *out) {
    *out = channel->items[channel->head];
    channel->head = (channel->head + 1) % channel->slots;
    channel->count--;
}

static FrogletWaiter *froglet_queue_take(FrogletWaiter **first, FrogletWaiter **last) {
    FrogletWaiter *waiter = *first;
    if (waiter != NULL) {
        *first = waiter->next;
        if (*first == NULL)
            *last = NULL;
        waiter->next = NULL;
    }
    return waiter;
}

static void froglet_queue_add(FrogletWaiter **first, FrogletWaiter **last, FrogletWaiter *waiter) {
    waiter->next = NULL;
    if (*last == NULL)
        *first = waiter;
    else
        (*last)->next = waiter;
    *last = waiter;
}

static bool froglet_queue_remove(FrogletWaiter **first, FrogletWaiter **last, FrogletWaiter *waiter) {
    FrogletWaiter *previous = NULL;
    for (FrogletWaiter *at = *first; at != NULL; previous = at, at = at->next) {
        if (at != waiter)
            continue;
        if (previous == NULL)
            *first = at->next;
        else
            previous->next = at->next;
        if (*last == at)
            *last = previous;
        at->next = NULL;
        return true;
    }
    return false;
}

enum { FROGLET_SENT, FROGLET_SEND_WAITING, FROGLET_SEND_FULL, FROGLET_SEND_CLOSED, FROGLET_SEND_FAILED };

/* Under the channel's lock: Send. The parcel moves into the channel, a receiver, or the waiter. */
static int froglet_channel_offer(FrogletChannelShared *channel, FrogletParcel *parcel, FrogletWaiter *waiter) {
    if (channel->closed)
        return FROGLET_SEND_CLOSED;
    FrogletWaiter *receiver = froglet_queue_take(&channel->receivers, &channel->receivers_last);
    if (receiver != NULL) {
        receiver->parcel = *parcel;
        memset(parcel, 0, sizeof *parcel);
        froglet_waiter_fire(receiver, FROGLET_OUTCOME_DONE, &channel->changed);
        return FROGLET_SENT;
    }
    if (channel->capacity == 0 || (int64_t)channel->count < channel->capacity)
        return froglet_channel_push(channel, parcel) ? FROGLET_SENT : FROGLET_SEND_FAILED;
    if (waiter == NULL)
        return FROGLET_SEND_FULL;
    waiter->parcel = *parcel;
    memset(parcel, 0, sizeof *parcel);
    froglet_queue_add(&channel->senders, &channel->senders_last, waiter);
    return FROGLET_SEND_WAITING;
}

/* Under the channel's lock: a value taken out leaves room for the first sender waiting. */
static void froglet_channel_admit(FrogletChannelShared *channel) {
    FrogletWaiter *sender = froglet_queue_take(&channel->senders, &channel->senders_last);
    if (sender == NULL)
        return;
    if (!froglet_channel_push(channel, &sender->parcel)) {
        froglet_parcel_discard(&sender->parcel);
        froglet_waiter_fire(sender, FROGLET_OUTCOME_REFUSED, &channel->changed);
        return;
    }
    froglet_waiter_fire(sender, FROGLET_OUTCOME_DONE, &channel->changed);
}

/* Writes what a send carries: FLET2043 for a value that cannot move, FLET2040 for one that cannot be copied. */
static bool froglet_channel_parcel(FrogletValue value, int64_t flags, FrogletParcel *parcel, FrogletStatus *status) {
    FrogletWriter writer;
    bool moved = (flags & 1) != 0;
    /* Flag 4: the compiler proved the value a worker function, which crosses with its captures. */
    bool function = (flags & 4) != 0 && value.kind == FROGLET_FUNCTION;
    bool ok = function
        ? froglet_parcel_write(parcel, value, FROGLET_CROSS_FUNCTION, &writer)
        : moved
        ? froglet_parcel_write_moved(parcel, value, (flags & 2) != 0, &writer)
        : froglet_parcel_write(parcel, value, FROGLET_CROSS_SHARE, &writer);
    if (ok)
        return true;
    if (function) {
        snprintf(froglet_worker_message, sizeof froglet_worker_message,
            "The worker function sent on a WorkerChannel cannot cross: it captures %s.", writer.refused);
        froglet_fail(status, writer.out_of_memory ? FROGLET_OUT_OF_MEMORY : "FLET2046",
            froglet_keep_text_as(froglet_worker_message, false));
    } else if (moved) {
        snprintf(froglet_worker_message, sizeof froglet_worker_message,
            "The value sent on a WorkerChannel cannot move: %s.", writer.refused);
        froglet_fail(status, "FLET2043", froglet_keep_text_as(froglet_worker_message, false));
    } else {
        snprintf(froglet_worker_message, sizeof froglet_worker_message,
            "The value sent on a WorkerChannel is %s, which cannot cross to another worker: give it up with 'move', "
            "or send an immutable value (a record, a PersistentList).", writer.refused);
        froglet_fail(status, "FLET2040", froglet_keep_text_as(froglet_worker_message, false));
    }
    return false;
}

FROGLET_RT_API FrogletValue froglet_channel_send(FrogletValue channel_value, FrogletValue value, int64_t flags,
        FrogletStatus *status) {
    FrogletChannelShared *channel = froglet_as_channel(channel_value, status);
    if (channel == NULL)
        return froglet_null();
    FrogletParcel parcel = { NULL, 0, 0 };
    if (!froglet_channel_parcel(value, flags, &parcel, status))
        return froglet_null();
    FrogletValue future = froglet_future_new(status);
    FrogletWaiter *waiter = froglet_failed(status) ? NULL : froglet_waiter_new(FROGLET_WAIT_SEND, channel, future);
    if (waiter == NULL) {
        froglet_parcel_discard(&parcel);
        froglet_release(&future);
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A WorkerChannel send could not wait.");
        return froglet_null();
    }
    froglet_lock(&channel->lock);
    int outcome = froglet_channel_offer(channel, &parcel, waiter);
    if (outcome == FROGLET_SEND_WAITING)
        channel->references++;
    froglet_unlock(&channel->lock);
    if (outcome == FROGLET_SEND_WAITING) {
        froglet_as_future(future)->host = true;
        froglet_waiter_own(waiter);
        froglet_pending_external++;
        return future;
    }
    froglet_parcel_discard(&parcel);
    froglet_release(&waiter->future);
    froglet_inbox_release(waiter->inbox);
    free(waiter);
    if (outcome == FROGLET_SENT)
        froglet_workers_complete(future, false, froglet_null(), status);
    else if (outcome == FROGLET_SEND_CLOSED)
        froglet_complete_with_error(future, "ChannelClosed", "This WorkerChannel is closed.", status);
    else
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A WorkerChannel could not grow.");
    return future;
}

FROGLET_RT_API bool froglet_channel_try_send(FrogletValue channel_value, FrogletValue value, FrogletStatus *status) {
    FrogletChannelShared *channel = froglet_as_channel(channel_value, status);
    if (channel == NULL)
        return false;
    FrogletParcel parcel = { NULL, 0, 0 };
    if (!froglet_channel_parcel(value, 0, &parcel, status))
        return false;
    froglet_lock(&channel->lock);
    int outcome = froglet_channel_offer(channel, &parcel, NULL);
    froglet_unlock(&channel->lock);
    froglet_parcel_discard(&parcel);
    return outcome == FROGLET_SENT;
}

FROGLET_RT_API void froglet_channel_send_blocking(FrogletValue channel_value, FrogletValue value, int64_t flags,
        FrogletStatus *status) {
    FrogletChannelShared *channel = froglet_as_channel(channel_value, status);
    if (channel == NULL)
        return;
    FrogletParcel parcel = { NULL, 0, 0 };
    if (!froglet_channel_parcel(value, flags, &parcel, status))
        return;
    FrogletWaiter waiter;
    memset(&waiter, 0, sizeof waiter);
    waiter.kind = FROGLET_WAIT_SEND;
    froglet_lock(&channel->lock);
    int outcome = froglet_channel_offer(channel, &parcel, &waiter);
    if (outcome == FROGLET_SEND_WAITING) {
        while (!waiter.done)
            froglet_cond_wait(&channel->changed, &channel->lock);
        outcome = waiter.outcome == FROGLET_OUTCOME_DONE ? FROGLET_SENT : FROGLET_SEND_CLOSED;
    }
    froglet_unlock(&channel->lock);
    froglet_parcel_discard(&parcel);
    if (outcome == FROGLET_SEND_CLOSED)
        froglet_fail(status, "ChannelClosed", froglet_keep_text("This WorkerChannel is closed."));
    else if (outcome == FROGLET_SEND_FAILED)
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A WorkerChannel could not grow.");
}

FROGLET_RT_API FrogletValue froglet_channel_receive(FrogletValue channel_value, bool for_await, FrogletStatus *status) {
    FrogletChannelShared *channel = froglet_as_channel(channel_value, status);
    if (channel == NULL)
        return froglet_null();
    FrogletValue future = froglet_future_new(status);
    if (froglet_failed(status))
        return froglet_null();
    FrogletWaiter *waiter = froglet_waiter_new(for_await ? FROGLET_WAIT_NEXT : FROGLET_WAIT_RECEIVE, channel, future);
    if (waiter == NULL) {
        froglet_release(&future);
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A WorkerChannel receive could not wait.");
        return froglet_null();
    }
    FrogletParcel parcel = { NULL, 0, 0 };
    bool received = false;
    bool waiting = false;
    froglet_lock(&channel->lock);
    if (channel->count > 0) {
        froglet_channel_pop(channel, &parcel);
        froglet_channel_admit(channel);
        received = true;
    } else if (!channel->closed) {
        froglet_queue_add(&channel->receivers, &channel->receivers_last, waiter);
        channel->references++;
        waiting = true;
    }
    froglet_unlock(&channel->lock);
    if (waiting) {
        froglet_as_future(future)->host = true;
        froglet_waiter_own(waiter);
        froglet_pending_external++;
        return future;
    }
    froglet_release(&waiter->future);
    froglet_inbox_release(waiter->inbox);
    free(waiter);
    froglet_receive_complete(future, for_await, received, &parcel, status);
    froglet_parcel_discard(&parcel);
    return future;
}

FROGLET_RT_API FrogletValue froglet_channel_receive_blocking(FrogletValue channel_value, FrogletStatus *status) {
    FrogletChannelShared *channel = froglet_as_channel(channel_value, status);
    if (channel == NULL)
        return froglet_null();
    FrogletParcel parcel = { NULL, 0, 0 };
    bool received = false;
    froglet_lock(&channel->lock);
    if (channel->count > 0) {
        froglet_channel_pop(channel, &parcel);
        froglet_channel_admit(channel);
        received = true;
    } else if (!channel->closed) {
        FrogletWaiter waiter;
        memset(&waiter, 0, sizeof waiter);
        waiter.kind = FROGLET_WAIT_RECEIVE;
        froglet_queue_add(&channel->receivers, &channel->receivers_last, &waiter);
        while (!waiter.done)
            froglet_cond_wait(&channel->changed, &channel->lock);
        received = waiter.outcome == FROGLET_OUTCOME_DONE;
        parcel = waiter.parcel;
    }
    froglet_unlock(&channel->lock);
    if (!received) {
        froglet_fail(status, "ChannelClosed", froglet_keep_text("This WorkerChannel is closed and empty."));
        return froglet_null();
    }
    return froglet_parcel_take(&parcel, status);
}

FROGLET_RT_API void froglet_channel_close(FrogletValue channel_value, FrogletStatus *status) {
    FrogletChannelShared *channel = froglet_as_channel(channel_value, status);
    if (channel == NULL)
        return;
    froglet_channel_shared_close(channel);
}

static void froglet_channel_shared_close(FrogletChannelShared *channel) {
    froglet_lock(&channel->lock);
    if (!channel->closed) {
        channel->closed = true;
        FrogletWaiter *waiter;
        while ((waiter = froglet_queue_take(&channel->receivers, &channel->receivers_last)) != NULL)
            froglet_waiter_fire(waiter, FROGLET_OUTCOME_REFUSED, &channel->changed);
        while ((waiter = froglet_queue_take(&channel->senders, &channel->senders_last)) != NULL) {
            froglet_parcel_discard(&waiter->parcel);
            froglet_waiter_fire(waiter, FROGLET_OUTCOME_REFUSED, &channel->changed);
        }
    }
    froglet_unlock(&channel->lock);
}

FROGLET_RT_API bool froglet_channel_is_closed(FrogletValue channel_value, FrogletStatus *status) {
    FrogletChannelShared *channel = froglet_as_channel(channel_value, status);
    if (channel == NULL)
        return false;
    froglet_lock(&channel->lock);
    bool closed = channel->closed;
    froglet_unlock(&channel->lock);
    return closed;
}

FROGLET_RT_API int64_t froglet_channel_size(FrogletValue channel_value, FrogletStatus *status) {
    FrogletChannelShared *channel = froglet_as_channel(channel_value, status);
    if (channel == NULL)
        return 0;
    froglet_lock(&channel->lock);
    int64_t count = (int64_t)channel->count;
    froglet_unlock(&channel->lock);
    return count;
}

FROGLET_RT_API FrogletValue froglet_worker_step_value(FrogletValue step, FrogletStatus *status) {
    if (!froglet_is_object_of(step, &froglet_worker_step_class)) {
        froglet_fail(status, FROGLET_KIND_MISMATCH, "A WorkerStep was expected.");
        return froglet_null();
    }
    return froglet_retain(((FrogletWorkerStepCell *)step.payload.reference)->value);
}

FROGLET_RT_API bool froglet_worker_step_done(FrogletValue step, FrogletStatus *status) {
    if (!froglet_is_object_of(step, &froglet_worker_step_class)) {
        froglet_fail(status, FROGLET_KIND_MISMATCH, "A WorkerStep was expected.");
        return true;
    }
    return ((FrogletWorkerStepCell *)step.payload.reference)->done;
}

/* ---- placement: FletWorkerAffinity ------------------------------------------------------------------------------ */

enum { FROGLET_AFFINITY_ANY = 0, FROGLET_AFFINITY_PERFORMANCE, FROGLET_AFFINITY_EFFICIENCY, FROGLET_AFFINITY_CORE };

/* Reads std.workers' Affinity by the name of its case, alone or after its enum's: null is Any. False, with the refusal in
 * `status`, for what cannot be honoured here. */
static bool froglet_read_affinity(FrogletValue value, int *kind, int64_t *core, FrogletStatus *status) {
    *kind = FROGLET_AFFINITY_ANY;
    *core = -1;
    if (value.kind == FROGLET_NULL)
        return true;
    const char *name = value.kind == FROGLET_ENUM ? froglet_definition_of(froglet_as_record(value))->name : NULL;
    if (name == NULL) {
        froglet_fail(status, "WorkerAffinity", froglet_keep_text("Worker.spawn's affinity is an Affinity from std.workers."));
        return false;
    }
    if (strncmp(name, "Affinity.", 9) == 0)
        name += 9;
    if (strcmp(name, "Any") == 0)
        return true;
    if (strcmp(name, "Performance") == 0) {
        *kind = FROGLET_AFFINITY_PERFORMANCE;
        return true;
    }
    if (strcmp(name, "Efficiency") == 0) {
        *kind = FROGLET_AFFINITY_EFFICIENCY;
        return true;
    }
    if (strcmp(name, "Core") != 0) {
        froglet_fail(status, "WorkerAffinity", froglet_keep_text("This Affinity is not a placement this runtime knows."));
        return false;
    }
    FrogletValue index = froglet_enum_payload(value, 0);
    *kind = FROGLET_AFFINITY_CORE;
    *core = index.kind == FROGLET_INTEGER ? froglet_as_i64(index) : -1;
    if (*core < -1)
        *core = -1;
#if defined(__APPLE__)
    froglet_fail(status, "WorkerAffinity", froglet_keep_text("macOS cannot pin a thread to a core: the kernel offers no API for it. Ask "
        "for a tier instead, Affinity.Performance or Affinity.Efficiency, which it does honour."));
    return false;
#elif !defined(_WIN32) && !defined(__linux__)
    froglet_fail(status, "WorkerAffinity",
        "This platform offers no way to pin a thread to a core; ask for Affinity.Performance or Efficiency.");
    return false;
#else
    int64_t cores = froglet_cpu_count();
    if (*core < 0 || *core >= cores) {
        snprintf(froglet_worker_message, sizeof froglet_worker_message,
            "Affinity.Core(%lld) names no core: this machine has cores 0 to %lld.", (long long)*core,
            (long long)(cores - 1));
        froglet_fail(status, "WorkerAffinity", froglet_keep_text(froglet_worker_message));
        return false;
    }
#if defined(_WIN32)
    if (*core >= 64) {
        froglet_fail(status, "WorkerAffinity",
            "Windows pins a thread to one of the first 64 cores of its processor group only.");
        return false;
    }
#endif
    return true;
#endif
}

#if defined(__linux__)
#ifdef _GNU_SOURCE
/* With _GNU_SOURCE glibc declares them itself, with its own types. */
#include <sched.h>
#include <sys/resource.h>
#define FROGLET_AFFINITY_MASK(mask) ((const cpu_set_t *)(const void *)(mask))
#else
/* Declared here: glibc hides them under a strict -std=c11. */
extern int sched_setaffinity(int pid, size_t size, const void *mask);
extern int setpriority(int which, unsigned who, int priority);
#define FROGLET_AFFINITY_MASK(mask) (mask)
#endif

static bool froglet_pin_linux(const uint64_t *mask, size_t words) {
    return sched_setaffinity(0, words * sizeof(uint64_t), FROGLET_AFFINITY_MASK(mask)) == 0;
}

/* The cores of one kind a hybrid CPU lists (cpu_core, cpu_atom), into `mask`; false when it lists none. */
static bool froglet_linux_tier(bool performance, uint64_t *mask, size_t words, char *cores, size_t size) {
    FILE *file = fopen(performance ? "/sys/devices/cpu_core/cpus" : "/sys/devices/cpu_atom/cpus", "r");
    if (file == NULL)
        return false;
    char text[256] = { 0 };
    bool read = fgets(text, sizeof text, file) != NULL;
    fclose(file);
    if (!read)
        return false;
    cores[0] = '\0';
    for (char *at = text; *at != '\0' && *at != '\n';) {
        long first = strtol(at, &at, 10);
        long last = first;
        if (*at == '-')
            last = strtol(at + 1, &at, 10);
        for (long core = first; core <= last; core++) {
            if (core >= 0 && (size_t)core < words * 64) {
                mask[core / 64] |= 1ull << (core % 64);
                size_t used = strlen(cores);
                snprintf(cores + used, size - used, "%s%ld", used > 0 ? "," : "", core);
            }
        }
        if (*at == ',')
            at++;
        else
            break;
    }
    return cores[0] != '\0';
}
#endif

/* Applies the placement to the calling thread; writes what it became, for worker.placement(). */
static void froglet_apply_affinity(int kind, int64_t core, char *placement, size_t size) {
    if (kind == FROGLET_AFFINITY_ANY) {
        snprintf(placement, size, "any core");
        return;
    }
#if defined(_WIN32)
    HANDLE thread = GetCurrentThread();
    if (kind == FROGLET_AFFINITY_CORE) {
        if (SetThreadAffinityMask(thread, (DWORD_PTR)1 << core) == 0)
            snprintf(placement, size, "any core (the system refused the placement: SetThreadAffinityMask failed "
                "with %lu.)", (unsigned long)GetLastError());
        else
            snprintf(placement, size, "core %lld", (long long)core);
        return;
    }
    /* THREAD_POWER_THROTTLING_STATE { Version 1, ControlMask EXECUTION_SPEED, StateMask on or off }; class 3. */
    struct { ULONG version; ULONG control; ULONG state; } throttling = {
        1, 1, kind == FROGLET_AFFINITY_EFFICIENCY ? 1u : 0u
    };
    if (!SetThreadInformation(thread, (THREAD_INFORMATION_CLASS)3, &throttling, (DWORD)sizeof throttling))
        snprintf(placement, size, "any core (the system refused the placement: SetThreadInformation failed with %lu.)",
            (unsigned long)GetLastError());
    else
        snprintf(placement, size, kind == FROGLET_AFFINITY_EFFICIENCY
            ? "efficiency (EcoQoS)" : "performance (power throttling off)");
#elif defined(__linux__)
    uint64_t mask[16] = { 0 };
    size_t words = sizeof mask / sizeof mask[0];
    if (kind == FROGLET_AFFINITY_CORE) {
        mask[core / 64] |= 1ull << (core % 64);
        if (froglet_pin_linux(mask, words))
            snprintf(placement, size, "core %lld", (long long)core);
        else
            snprintf(placement, size, "any core (the system refused the placement: sched_setaffinity failed)");
        return;
    }
    char cores[128];
    bool performance = kind == FROGLET_AFFINITY_PERFORMANCE;
    if (froglet_linux_tier(performance, mask, words, cores, sizeof cores) && froglet_pin_linux(mask, words)) {
        snprintf(placement, size, "%s cores %s", performance ? "performance" : "efficiency", cores);
        return;
    }
    if (!performance) {
        if (setpriority(0, 0, 10) == 0)
            snprintf(placement, size, "any core, nice 10 (this CPU has one kind of core)");
        else
            snprintf(placement, size, "any core (the system refused the placement: setpriority failed)");
        return;
    }
    snprintf(placement, size, "any core (this CPU has one kind of core)");
#else
    (void)core;
    snprintf(placement, size, "any core (this platform offers no placement)");
#endif
}

/* ---- workers: spawn, the worker's own thread, join ------------------------------------------------------------ */

static FrogletWorkerShared *froglet_as_worker(FrogletValue value, FrogletStatus *status) {
    return (FrogletWorkerShared *)froglet_proxy_shared(value, &froglet_worker_class,
        "A Worker method was called on a value that is not a Worker.", status);
}

/* The item of any list as a value of its own, counted. */
static FrogletValue froglet_list_item_value(const FrogletList *list, int64_t index) {
    const FrogletListDef *definition = list->definition;
    if (definition->holds_references)
        return froglet_retain(froglet_list_lent(list, index));
    FrogletFieldSlot slot = { 0, definition->element_kind, definition->record };
    return froglet_slot_read_at((const char *)list->items + (size_t)index * definition->element_size, &slot);
}

static void froglet_worker_main(FrogletWorkerShared *worker);

#if defined(_WIN32)
static DWORD WINAPI froglet_worker_thread(LPVOID argument) {
    froglet_worker_main((FrogletWorkerShared *)argument);
    return 0;
}

static bool froglet_thread_start(FrogletWorkerShared *worker) {
    HANDLE thread = CreateThread(NULL, FROGLET_WORKER_STACK_BYTES, froglet_worker_thread, worker,
        STACK_SIZE_PARAM_IS_A_RESERVATION, NULL);
    if (thread == NULL)
        return false;
    CloseHandle(thread);
    return true;
}
#else
static void *froglet_worker_thread(void *argument) {
    froglet_worker_main((FrogletWorkerShared *)argument);
    return NULL;
}

static bool froglet_thread_start(FrogletWorkerShared *worker) {
    pthread_attr_t attributes;
    if (pthread_attr_init(&attributes) != 0)
        return false;
    pthread_attr_setstacksize(&attributes, FROGLET_WORKER_STACK_BYTES);
    pthread_attr_setdetachstate(&attributes, PTHREAD_CREATE_DETACHED);
    pthread_t thread;
    bool started = pthread_create(&thread, &attributes, froglet_worker_thread, worker) == 0;
    pthread_attr_destroy(&attributes);
    return started;
}
#endif

/*
 * Lets go of the workers that ended with nothing left to report: they succeeded, or something joined them. Called when
 * the list of spawned workers is full, so a program that spawns and joins all its life keeps a few handles at most.
 */
static void froglet_spawned_forget(void) {
    size_t kept = 0;
    for (size_t index = 0; index < froglet_spawned_count; index++) {
        FrogletWorkerShared *worker = froglet_spawned[index];
        froglet_lock(&worker->lock);
        bool done = worker->ended && (!worker->failed || worker->observed);
        froglet_unlock(&worker->lock);
        if (done)
            froglet_worker_shared_release(worker);
        else
            froglet_spawned[kept++] = worker;
    }
    froglet_spawned_count = kept;
}

FROGLET_RT_API FrogletValue froglet_worker_spawn(FrogletValue entry, FrogletValue affinity, int64_t moved,
        int64_t trusted, FrogletValue arguments, FrogletStatus *status) {
    if (entry.kind != FROGLET_FUNCTION) {
        froglet_fail(status, "FLET2028", froglet_keep_text("Worker.spawn needs a function of this runtime to run."));
        return froglet_null();
    }
    if (froglet_worker_program == NULL) {
        froglet_fail(status, "WorkerError", froglet_keep_text("Worker.spawn runs in a whole native program, built with its entry point."));
        return froglet_null();
    }
    const FrogletFunctionDef *function = froglet_as_closure(entry)->definition;
    const FrogletList *list = arguments.kind == FROGLET_LIST ? froglet_as_list(arguments) : NULL;
    int64_t count = list != NULL ? list->count : 0;
    if (count != function->parameter_count) {
        snprintf(froglet_worker_message, sizeof froglet_worker_message,
            "The worker's function expects %d argument(s), but received %lld.", (int)function->parameter_count,
            (long long)count);
        froglet_fail(status, "FLET2029", froglet_keep_text(froglet_worker_message));
        return froglet_null();
    }
    int kind;
    int64_t core;
    if (!froglet_read_affinity(affinity, &kind, &core, status))
        return froglet_null();

    FrogletWorkerShared *worker = (FrogletWorkerShared *)calloc(1, sizeof *worker);
    FrogletInbox *parent = froglet_inbox_of_this_thread();
    if (worker == NULL || parent == NULL) {
        free(worker);
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A worker could not be allocated.");
        return froglet_null();
    }
    froglet_lock_init(&worker->lock);
    froglet_cond_init(&worker->ended_signal);
    worker->references = 1;
    worker->affinity = kind;
    worker->core = core;
    worker->argument_count = (int32_t)count;
    snprintf(worker->placement, sizeof worker->placement, "not started");
    const char *name = function->name;
    worker->entry_name = name == NULL || name[0] == '$' || strchr(name, '<') != NULL ? "anonymous function" : name;

    /* The start: the function, its arguments, then the statics the program lets a worker read. */
    FrogletWriter writer;
    if (!froglet_parcel_write(&worker->start, entry, FROGLET_CROSS_FUNCTION, &writer)) {
        snprintf(froglet_worker_message, sizeof froglet_worker_message,
            "The function given to Worker.spawn captures %s, which cannot cross to a worker.", writer.refused);
        froglet_fail(status, writer.out_of_memory ? FROGLET_OUT_OF_MEMORY : "FLET2040",
            froglet_keep_text_as(froglet_worker_message, false));
        froglet_worker_shared_release(worker);
        return froglet_null();
    }
    for (int64_t index = 0; index < count; index++) {
        FrogletValue argument = froglet_list_item_value(list, index);
        bool is_moved = index < 63 && ((moved >> index) & 1) != 0;
        bool is_trusted = index < 63 && ((trusted >> index) & 1) != 0;
        /* Trusted without a move: the compiler proved the argument a worker function. */
        bool is_function = !is_moved && is_trusted && argument.kind == FROGLET_FUNCTION;
        bool ok = is_moved
            ? froglet_parcel_write_moved(&worker->start, argument, is_trusted, &writer)
            : froglet_parcel_write(&worker->start, argument,
                is_function ? FROGLET_CROSS_FUNCTION : FROGLET_CROSS_SHARE, &writer);
        froglet_release(&argument);
        if (ok)
            continue;
        if (is_function) {
            snprintf(froglet_worker_message, sizeof froglet_worker_message,
                "Argument %lld of Worker.spawn is a worker function that cannot cross: it captures %s.",
                (long long)index + 1, writer.refused);
            froglet_fail(status, writer.out_of_memory ? FROGLET_OUT_OF_MEMORY : "FLET2046",
                froglet_keep_text_as(froglet_worker_message, false));
            froglet_worker_shared_release(worker);
            return froglet_null();
        }
        if (is_moved)
            snprintf(froglet_worker_message, sizeof froglet_worker_message,
                "Argument %lld of Worker.spawn cannot move to a worker: %s.", (long long)index + 1, writer.refused);
        else
            snprintf(froglet_worker_message, sizeof froglet_worker_message,
                "Argument %lld of Worker.spawn is %s, which cannot cross to a worker: give it up with 'move', or pass "
                "an immutable value (a record, a PersistentList).", (long long)index + 1, writer.refused);
        froglet_fail(status, is_moved ? "FLET2043" : "FLET2040", froglet_keep_text_as(froglet_worker_message, false));
        froglet_worker_shared_release(worker);
        return froglet_null();
    }
    froglet_worker_program->export_globals(&worker->start);
    int32_t end = -1;
    froglet_parcel_put(&worker->start, &end, sizeof end);

    worker->inbox = froglet_inbox_new();
    if (worker->inbox == NULL) {
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A worker could not be allocated.");
        froglet_worker_shared_release(worker);
        return froglet_null();
    }
    if (froglet_spawned_count == froglet_spawned_capacity)
        froglet_spawned_forget();
    if (froglet_spawned_count == froglet_spawned_capacity) {
        size_t capacity = froglet_spawned_capacity == 0 ? 8 : froglet_spawned_capacity * 2;
        FrogletWorkerShared **grown = (FrogletWorkerShared **)realloc(froglet_spawned, capacity * sizeof *grown);
        if (grown == NULL) {
            froglet_inbox_release(worker->inbox);
            worker->inbox = NULL;
            froglet_worker_shared_release(worker);
            froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A worker could not be allocated.");
            return froglet_null();
        }
        froglet_spawned = grown;
        froglet_spawned_capacity = capacity;
    }
    froglet_inbox_retain(parent);
    worker->parent = parent;
    /* The worker's runtime joins the family before its thread runs: until it has, this runtime waiting alone
       would look like a deadlock. */
    if (!froglet_in_family && froglet_family_join(parent))
        froglet_in_family = true;
    froglet_family_join(worker->inbox);
    froglet_lock(&froglet_family.lock);
    worker->number = ++froglet_family.next_number;
    froglet_unlock(&froglet_family.lock);

    FrogletValue proxy = froglet_proxy_new(&froglet_worker_class, worker, status);
    if (froglet_failed(status)) {
        froglet_family_leave(worker->inbox);
        froglet_inbox_release(worker->inbox);
        worker->inbox = NULL;
        froglet_inbox_release(worker->parent);
        worker->parent = NULL;
        froglet_worker_shared_release(worker);
        return froglet_null();
    }
    /* Counts: the proxy's (taken at creation), this runtime's list of spawned workers, the thread's. */
    worker->references += 2;
    froglet_spawned[froglet_spawned_count++] = worker;
    froglet_pending_external++;
    if (!froglet_thread_start(worker)) {
        froglet_spawned_count--;
        froglet_pending_external--;
        froglet_family_leave(worker->inbox);
        froglet_inbox_release(worker->inbox);
        worker->inbox = NULL;
        froglet_inbox_release(worker->parent);
        worker->parent = NULL;
        worker->references -= 2;
        froglet_release(&proxy);
        froglet_fail(status, "WorkerError", froglet_keep_text("The worker's thread could not start."));
        return froglet_null();
    }
    return proxy;
}

/* A failure's texts, copied out of this thread's memory before it is given back. */
static void froglet_worker_keep_failure(FrogletWorkerShared *worker, const FrogletStatus *failure) {
    worker->failed = true;
    worker->failure_code = (char *)malloc(strlen(failure->code) + 1);
    if (worker->failure_code != NULL)
        strcpy(worker->failure_code, failure->code);
    const char *message = failure->message != NULL ? failure->message : "";
    worker->failure_message = (char *)malloc(strlen(message) + 1);
    if (worker->failure_message != NULL)
        strcpy(worker->failure_message, message);
    worker->failure_exact = failure->message != NULL &&
        (strncmp(failure->code, "FLET", 4) != 0 || froglet_message_is_exact(failure->code, failure->message));
}

/* Drops this runtime's waiters still queued elsewhere, and what was posted for it: it ends. */
static void froglet_workers_cancel(void) {
    while (froglet_waiters_now != NULL) {
        FrogletWaiter *waiter = froglet_waiters_now;
        froglet_waiter_disown(waiter);
        bool removed;
        if (waiter->kind == FROGLET_WAIT_JOIN) {
            FrogletWorkerShared *worker = (FrogletWorkerShared *)waiter->target;
            froglet_lock(&worker->lock);
            FrogletWaiter *last = NULL;
            for (FrogletWaiter *at = worker->joiners; at != NULL; at = at->next)
                last = at;
            removed = froglet_queue_remove(&worker->joiners, &last, waiter);
            froglet_unlock(&worker->lock);
        } else {
            FrogletChannelShared *channel = (FrogletChannelShared *)waiter->target;
            froglet_lock(&channel->lock);
            removed = waiter->kind == FROGLET_WAIT_SEND
                ? froglet_queue_remove(&channel->senders, &channel->senders_last, waiter)
                : froglet_queue_remove(&channel->receivers, &channel->receivers_last, waiter);
            froglet_unlock(&channel->lock);
        }
        /* Not removed: it was fired, and sits in the inbox, which the drain below empties. */
        if (!removed)
            continue;
        froglet_pending_external--;
        if (waiter->kind == FROGLET_WAIT_JOIN)
            froglet_worker_shared_release((FrogletWorkerShared *)waiter->target);
        else
            froglet_channel_shared_release((FrogletChannelShared *)waiter->target);
        froglet_parcel_discard(&waiter->parcel);
        froglet_release(&waiter->future);
        froglet_inbox_release(waiter->inbox);
        free(waiter);
    }
}

/*
 * The failures of workers this runtime spawned that ended failing while nothing joined them (FLET2041), as an
 * unobserved failed Future is reported: an error in a worker is never lost. Ended workers leave the list.
 */
static void froglet_workers_take_unobserved(FrogletStatus *status) {
    size_t kept = 0;
    for (size_t index = 0; index < froglet_spawned_count; index++) {
        FrogletWorkerShared *worker = froglet_spawned[index];
        froglet_lock(&worker->lock);
        bool ended = worker->ended;
        bool lost = ended && worker->failed && !worker->observed;
        if (lost && !froglet_failed(status)) {
            snprintf(froglet_worker_message, sizeof froglet_worker_message,
                "Worker #%lld (%s) failed and nothing joined it: %s: %s", (long long)worker->number, worker->entry_name,
                worker->failure_code != NULL ? worker->failure_code : "", worker->failure_message != NULL
                    ? worker->failure_message : "");
            froglet_fail(status, "FLET2041", froglet_keep_text(froglet_worker_message));
        }
        froglet_unlock(&worker->lock);
        if (ended)
            froglet_worker_shared_release(worker);
        else
            froglet_spawned[kept++] = worker;
    }
    froglet_spawned_count = kept;
}

/* Waits the seconds a timer still needs, or less when something is posted. */
static void froglet_workers_wait(double seconds) {
    FrogletInbox *inbox = froglet_inbox_now;
    if (inbox == NULL) {
        froglet_futures_wait(seconds);
        return;
    }
    froglet_lock(&inbox->lock);
    if (inbox->count == 0 && !inbox->deadlocked)
        froglet_cond_wait_for(&inbox->wake, &inbox->lock, seconds);
    froglet_unlock(&inbox->lock);
}

static void froglet_workers_drain(FrogletStatus *status) {
    for (;;) {
        froglet_inbox_drain();
        double wait = froglet_futures_run();
        if (froglet_has_continuation_failure)
            break;
        if (froglet_inbox_now != NULL && froglet_inbox_count(froglet_inbox_now) > 0)
            continue;
        if (wait > 0.0) {
            froglet_workers_wait(wait);
            continue;
        }
        if (wait == 0.0)
            continue;
        if (froglet_pending_external <= 0)
            break;
        /*
         * The deadlock itself, as the virtual machine reports it: the news a worker posts when the deadlock fails it
         * (a join's FLET2032) is not let in first, or the error would depend on timing.
         */
        if (!froglet_family_wait(froglet_inbox_of_this_thread())) {
            froglet_workers_note_failure(&(FrogletStatus){ "FLET2042",
                "Deadlock: every runtime of this program waits \xE2\x80\x94 for a WorkerChannel value or a worker's "
                "end \xE2\x80\x94 and none of them can make progress. Close the channels a 'for await' reads once "
                "nothing more will be sent, and check that every receive has a sender." });
            break;
        }
    }
    froglet_futures_take_failure(status);
    froglet_workers_take_unobserved(status);
}

/* What a worker posts wakes no host: it is looked for again soon, for as long as something is waited for from one. */
static double froglet_workers_go_on(uint64_t mark, FrogletStatus *status) {
    froglet_inbox_drain();
    double wait = froglet_futures_go_on_now(mark, status);
    if (!froglet_failed(status))
        froglet_workers_take_unobserved(status);
    if (froglet_failed(status))
        return 0.0;
    return froglet_pending_external > 0 && (wait < 0.0 || wait > 0.015) ? 0.015 : wait;
}

FROGLET_RT_API void froglet_workers_settle(FrogletStatus *status) {
    froglet_workers_drain(status);
    froglet_workers_cancel();
    froglet_inbox_drain();
    froglet_has_continuation_failure = false;
    froglet_futures_release();
}

/*
 * The handles a start parcel names: the entry and the arguments are values, but each static after them is an int32
 * index before its value, up to -1, which froglet_parcel_release_handles would read as a value's kind.
 */
static void froglet_start_release_handles(FrogletParcel *start, int32_t count) {
    if (start->bytes == NULL || memchr(start->bytes, FROGLET_TAG_HANDLE, start->length) == NULL)
        return;
    FrogletReader reader = { start->bytes, start->bytes + start->length, NULL, 0, 0 };
    for (int32_t index = 0; index <= count && reader.at < reader.end; index++)
        froglet_skip_value(&reader, true);
    int32_t global = -1;
    while (froglet_read(&reader, &global, sizeof global) && global >= 0)
        froglet_skip_value(&reader, true);
    froglet_reader_end(&reader);
}

/* The thread of one worker: its own runtime, from the start parcel to the end it records. */
static void froglet_worker_main(FrogletWorkerShared *worker) {
    char placement[160];
    froglet_apply_affinity(worker->affinity, worker->core, placement, sizeof placement);
    froglet_lock(&worker->lock);
    memcpy(worker->placement, placement, sizeof placement);
    froglet_unlock(&worker->lock);

    froglet_inbox_now = worker->inbox;
    froglet_running_as = worker;
    froglet_in_family = true;
    froglet_worker_program->start();

    FrogletStatus status = FROGLET_OK;
    FrogletValue closure = froglet_null();
    FrogletValue result = froglet_null();
    int32_t count = worker->argument_count;
    FrogletValue *arguments = (FrogletValue *)calloc(count > 0 ? (size_t)count : 1u, sizeof *arguments);
    if (arguments == NULL)
        froglet_fail(&status, FROGLET_OUT_OF_MEMORY, "A worker's arguments could not be allocated.");

    if (!froglet_failed(&status)) {
        FrogletReader reader = { worker->start.bytes, worker->start.bytes + worker->start.length, NULL, 0, 0 };
        closure = froglet_read_next(&reader, &status);
        for (int32_t index = 0; index < count && !froglet_failed(&status); index++)
            arguments[index] = froglet_read_next(&reader, &status);
        /* The statics, each a parcel's index and value, until -1. */
        while (!froglet_failed(&status)) {
            int32_t global;
            if (!froglet_read(&reader, &global, sizeof global) || global < 0)
                break;
            FrogletValue value = froglet_read_next(&reader, &status);
            if (!froglet_failed(&status))
                froglet_worker_program->import_global(global, value, &status);
            froglet_release(&value);
        }
        froglet_reader_end(&reader);
    }
    froglet_start_release_handles(&worker->start, count);
    froglet_parcel_drop(&worker->start);

    if (!froglet_failed(&status)) {
        FrogletClosure *target = froglet_function_target(closure, count, &status);
        if (target != NULL)
            result = target->definition->invoke(target, arguments, &status);
    }
    for (int32_t index = 0; index < count && arguments != NULL; index++)
        froglet_release(&arguments[index]);
    free(arguments);

    bool asynchronous = !froglet_failed(&status) && froglet_is_future(result);
    if (asynchronous)
        froglet_as_future(result)->observed = true;
    if (!froglet_failed(&status))
        froglet_workers_settle(&status);
    if (asynchronous && !froglet_failed(&status)) {
        FrogletFuture *future = froglet_as_future(result);
        if (!future->completed) {
            froglet_fail(&status, "FLET2042",
                "The worker's async function never completed: it waits for something no runtime will produce.");
        } else {
            FrogletValue payload = froglet_retain(froglet_enum_payload(future->result, 0));
            bool failed = froglet_definition_of(froglet_as_record(future->result)) ==
                &froglet_result_variants[froglet_result_err];
            froglet_release(&result);
            result = payload;
            if (failed) {
                froglet_error_value error = froglet_error_unbox(result, &status);
                if (!froglet_failed(&status))
                    froglet_fail(&status, froglet_keep_text(error.code), froglet_keep_text_as(error.message, error.exact));
                froglet_release(&result);
            }
        }
    }

    FrogletParcel handed = { NULL, 0, 0 };
    bool shareable = false;
    if (!froglet_failed(&status)) {
        FrogletWriter writer;
        if (froglet_parcel_write(&handed, result, FROGLET_CROSS_ANY, &writer)) {
            shareable = writer.shareable;
        } else {
            snprintf(froglet_worker_message, sizeof froglet_worker_message,
                "The worker returned %s, which cannot cross back to the runtime that joins it.", writer.refused);
            froglet_fail(&status, writer.out_of_memory ? FROGLET_OUT_OF_MEMORY : "FLET2040", froglet_worker_message);
        }
    }

    /* The end, recorded before this runtime's memory goes: the failure's texts are copied out of it. */
    froglet_lock(&worker->lock);
    if (froglet_failed(&status))
        froglet_worker_keep_failure(worker, &status);
    else {
        worker->result = handed;
        worker->result_shareable = shareable;
    }
    froglet_unlock(&worker->lock);
    if (froglet_failed(&status))
        froglet_parcel_discard(&handed);

    froglet_release(&result);
    froglet_release(&closure);
    froglet_workers_cancel();
    froglet_inbox_drain();
    froglet_futures_release();
    froglet_has_continuation_failure = false;
    froglet_worker_program->release();
    froglet_collect_cycles();
    froglet_kept_texts_free();

    /* Tell the joiners and the parent first, then leave the family: leaving first could let a parent waiting alone
       see a deadlock in the instant before the news arrives. */
    /* The parent's news is posted before `ended` is set: a parent that sees it ended has the news in its inbox. */
    FrogletWaiter *ended = (FrogletWaiter *)calloc(1, sizeof *ended);
    froglet_lock(&worker->lock);
    if (ended != NULL) {
        ended->kind = FROGLET_WAIT_CHILD_ENDED;
        ended->inbox = worker->parent;
        froglet_inbox_post(worker->parent, ended);
    }
    worker->ended = true;
    froglet_cond_broadcast(&worker->ended_signal);
    FrogletWaiter *joiner;
    while ((joiner = worker->joiners) != NULL) {
        worker->joiners = joiner->next;
        froglet_waiter_fire(joiner, FROGLET_OUTCOME_DONE, &worker->ended_signal);
    }
    froglet_unlock(&worker->lock);

    froglet_family_leave(worker->inbox);
    froglet_inbox_release(worker->inbox);
    froglet_inbox_now = NULL;
    froglet_running_as = NULL;
    for (size_t index = 0; index < froglet_spawned_count; index++)
        froglet_worker_shared_release(froglet_spawned[index]);
    free(froglet_spawned);
    froglet_spawned = NULL;
    froglet_spawned_count = 0;
    froglet_spawned_capacity = 0;
    /* The parent's inbox count goes with the event's: whoever drains it releases waiter->inbox. */
    froglet_worker_shared_release(worker);
    /* This thread opened the world, and nothing uses it any more. Its end would close it too (froglet_world_own_by_thread),
       but on macOS the thread's variables, the pool among them, are gone by then, with the cells it holds. */
    if (froglet_world_now != NULL)
        froglet_world_close(froglet_world_now, NULL, NULL);
}

FROGLET_RT_API FrogletValue froglet_worker_join(FrogletValue worker_value, FrogletStatus *status) {
    FrogletWorkerShared *worker = froglet_as_worker(worker_value, status);
    if (worker == NULL)
        return froglet_null();
    FrogletValue future = froglet_future_new(status);
    if (froglet_failed(status))
        return froglet_null();
    FrogletWaiter *waiter = froglet_waiter_new(FROGLET_WAIT_JOIN, worker, future);
    if (waiter == NULL) {
        froglet_release(&future);
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A join could not wait.");
        return froglet_null();
    }
    froglet_lock(&worker->lock);
    worker->observed = true;
    bool ended = worker->ended;
    if (!ended) {
        waiter->next = worker->joiners;
        worker->joiners = waiter;
        worker->references++;
    }
    froglet_unlock(&worker->lock);
    if (!ended) {
        froglet_as_future(future)->host = true;
        froglet_waiter_own(waiter);
        froglet_pending_external++;
        return future;
    }
    froglet_release(&waiter->future);
    froglet_inbox_release(waiter->inbox);
    free(waiter);
    froglet_join_complete(worker, future, status);
    return future;
}

FROGLET_RT_API FrogletValue froglet_worker_join_blocking(FrogletValue worker_value, FrogletStatus *status) {
    FrogletWorkerShared *worker = froglet_as_worker(worker_value, status);
    if (worker == NULL)
        return froglet_null();
    if (worker == froglet_running_as) {
        froglet_fail(status, "FLET2045", froglet_keep_text("A worker cannot join itself: it would wait for its own end."));
        return froglet_null();
    }
    froglet_lock(&worker->lock);
    worker->observed = true;
    while (!worker->ended)
        froglet_cond_wait(&worker->ended_signal, &worker->lock);
    froglet_unlock(&worker->lock);
    return froglet_worker_take_result(worker, status);
}

FROGLET_RT_API bool froglet_worker_is_running(FrogletValue worker_value, FrogletStatus *status) {
    FrogletWorkerShared *worker = froglet_as_worker(worker_value, status);
    if (worker == NULL)
        return false;
    froglet_lock(&worker->lock);
    bool running = !worker->ended;
    froglet_unlock(&worker->lock);
    return running;
}

FROGLET_RT_API FrogletValue froglet_worker_placement(FrogletValue worker_value, FrogletStatus *status) {
    FrogletWorkerShared *worker = froglet_as_worker(worker_value, status);
    if (worker == NULL)
        return froglet_null();
    char placement[160];
    froglet_lock(&worker->lock);
    memcpy(placement, worker->placement, sizeof placement);
    froglet_unlock(&worker->lock);
    return froglet_text_from_cstr(placement, status);
}

FROGLET_RT_API FrogletValue froglet_worker_tier(FrogletValue worker_value, FrogletStatus *status) {
    if (froglet_as_worker(worker_value, status) == NULL)
        return froglet_null();
    return froglet_text_from_cstr("native", status);
}

/* The members the compiler calls by name when a Worker, WorkerChannel or WorkerStep was held as Any. */
FROGLET_RT_API bool froglet_workers_dynamic_member(FrogletValue receiver, const char *name, bool method,
        const FrogletValue *arguments, int32_t count, FrogletValue *result, FrogletStatus *status) {
    const FrogletClassDef *klass = froglet_class_of(froglet_as_object(receiver));
    *result = froglet_null();
    if (klass == &froglet_worker_step_class) {
        if (method)
            return false;
        if (strcmp(name, "value") == 0)
            *result = froglet_worker_step_value(receiver, status);
        else if (strcmp(name, "done") == 0)
            *result = froglet_from_bool(froglet_worker_step_done(receiver, status));
        else
            return false;
        return true;
    }
    if (!method)
        return false;
    if (klass == &froglet_worker_class && count == 0) {
        if (strcmp(name, "join") == 0)
            *result = froglet_worker_join(receiver, status);
        else if (strcmp(name, "joinBlocking") == 0)
            *result = froglet_worker_join_blocking(receiver, status);
        else if (strcmp(name, "isRunning") == 0)
            *result = froglet_from_bool(froglet_worker_is_running(receiver, status));
        else if (strcmp(name, "placement") == 0)
            *result = froglet_worker_placement(receiver, status);
        else if (strcmp(name, "tier") == 0)
            *result = froglet_worker_tier(receiver, status);
        else
            return false;
        return true;
    }
    if (klass != &froglet_channel_class)
        return false;
    int64_t flags = count == 2 && arguments[1].kind == FROGLET_INTEGER ? froglet_as_i64(arguments[1]) : 0;
    if ((count == 1 || count == 2) && strcmp(name, "send") == 0)
        *result = froglet_channel_send(receiver, arguments[0], flags, status);
    else if ((count == 1 || count == 2) && strcmp(name, "sendBlocking") == 0)
        froglet_channel_send_blocking(receiver, arguments[0], flags, status);
    else if (count == 1 && strcmp(name, "trySend") == 0)
        *result = froglet_from_bool(froglet_channel_try_send(receiver, arguments[0], status));
    else if (count == 0 && (strcmp(name, "receive") == 0 || strcmp(name, "next") == 0))
        *result = froglet_channel_receive(receiver, name[0] == 'n', status);
    else if (count == 0 && strcmp(name, "receiveBlocking") == 0)
        *result = froglet_channel_receive_blocking(receiver, status);
    else if (count == 0 && strcmp(name, "close") == 0)
        froglet_channel_close(receiver, status);
    else if (count == 0 && strcmp(name, "isClosed") == 0)
        *result = froglet_from_bool(froglet_channel_is_closed(receiver, status));
    else if (count == 0 && strcmp(name, "size") == 0)
        *result = froglet_from_i64(froglet_channel_size(receiver, status));
    else
        return false;
    return true;
}

#endif /* FROGLET_RT_WORKERS */

/* ==== end of std.workers ================================================================================== */

#if defined(FROGLET_SHORT_CELLS)
FROGLET_RT_API void froglet_number_definitions(void) {
    froglet_definitions[FROGLET_NUMBER_FUTURE] = &froglet_future_class;
    froglet_definitions[FROGLET_NUMBER_FUTURE_LINK] = &froglet_future_link_class;
    froglet_definitions[FROGLET_NUMBER_ERROR] = &froglet_error_definition;
#if defined(FROGLET_RT_WORKERS)
    froglet_definitions[FROGLET_NUMBER_WORKER] = &froglet_worker_class;
    froglet_definitions[FROGLET_NUMBER_CHANNEL] = &froglet_channel_class;
    froglet_definitions[FROGLET_NUMBER_WORKER_STEP] = &froglet_worker_step_class;
#endif
}
#endif

/* ==========================================================================================================
 * std.cli, std.env, std.fs and runtime capability grants
 * ========================================================================================================== */

#include <stdarg.h>
#if defined(_WIN32)
#include <io.h>
#include <fcntl.h>
#include <ctype.h>
#else
#include <ctype.h>
#include <dirent.h>
#include <errno.h>
#include <limits.h>
#include <sys/stat.h>
#include <unistd.h>
#if defined(__APPLE__)
#include <mach-o/dyld.h>
#endif
#endif

static int froglet_cli_argc = 0;
static char **froglet_cli_argv = NULL;
static const char *froglet_cli_frog_executable = NULL;

static FrogletRuntimeGrants froglet_runtime_grants = {
    true, NULL, NULL, 0, NULL, 0, true, NULL, 0, "project.pad", NULL
};

FROGLET_RT_API void froglet_cli_set_args(int argc, char **argv) {
    froglet_cli_argc = argc;
    froglet_cli_argv = argv;
}

FROGLET_RT_API void froglet_cli_set_frog_path(const char *path) {
    froglet_cli_frog_executable = path;
}

/*
 * PWD made to name the process's working folder, as a POSIX shell does at start-up. A program started with another
 * working folder by something that is not a shell (an agent harness, an editor, CI, Python's subprocess with cwd=)
 * inherits its parent's PWD, which then names the wrong folder; the frog written in Froglet takes its working folder
 * from PWD. Kept as it is when it is absolute, has no `.` or `..` segment and names the same folder as getcwd (so a
 * shell's path through a symbolic link stays); set to getcwd otherwise, also when missing. Windows keeps a working
 * folder per process that the frog reads through `cmd /c cd`, and usually has no PWD: nothing is done there.
 */
FROGLET_RT_API void froglet_cli_sync_pwd(void) {
#if !defined(_WIN32)
    char cwd[PATH_MAX];
    if (getcwd(cwd, sizeof cwd) == NULL)
        return;
    const char *pwd = getenv("PWD");
    if (pwd != NULL && pwd[0] == '/' && strstr(pwd, "/./") == NULL && strstr(pwd, "/../") == NULL) {
        size_t len = strlen(pwd);
        bool dotted = (len >= 2 && strcmp(pwd + len - 2, "/.") == 0) || (len >= 3 && strcmp(pwd + len - 3, "/..") == 0);
        struct stat named, actual;
        if (!dotted && stat(pwd, &named) == 0 && stat(".", &actual) == 0 && named.st_dev == actual.st_dev &&
                named.st_ino == actual.st_ino)
            return;
    }
    setenv("PWD", cwd, 1);
#endif
}

FROGLET_RT_API void froglet_grants_init(const FrogletRuntimeGrants *grants) {
    if (grants != NULL)
        froglet_runtime_grants = *grants;
}

static bool froglet_text_contains_nul(FrogletValue value) {
    const FrogletString *text = froglet_as_text(value);
    for (int64_t i = 0; i < text->length; i++) {
        if (froglet_text_unit(text, i) == 0)
            return true;
    }
    return false;
}

static bool froglet_text_contains_char(FrogletValue value, uint16_t ch) {
    const FrogletString *text = froglet_as_text(value);
    for (int64_t i = 0; i < text->length; i++) {
        if (froglet_text_unit(text, i) == ch)
            return true;
    }
    return false;
}

/* ---- std.cli --------------------------------------------------------------------------------------------- */

FROGLET_RT_API FrogletValue froglet_std_cli_args(const FrogletListDef *string_list_def, FrogletStatus *status) {
    int64_t count = froglet_cli_argc > 1 ? (int64_t)(froglet_cli_argc - 1) : 0;
    FrogletValue list_value = froglet_list_new(string_list_def, count, status);
    if (froglet_failed(status))
        return froglet_null();
    FrogletList *list = froglet_as_list(list_value);
    for (int64_t i = 0; i < count; i++) {
        const char *arg = froglet_cli_argv[i + 1];
        if (arg == NULL)
            arg = "";
        FrogletValue item = froglet_text_from_utf8((const uint8_t *)arg, strlen(arg), status);
        if (froglet_failed(status)) {
            froglet_release(&list_value);
            return froglet_null();
        }
        froglet_list_put(list, list->count++, item);
    }
    return list_value;
}

#if defined(_WIN32)
/* A Windows console takes UTF-16. Keep files and pipes byte-for-byte UTF-8.
 * Do not change the console code page shared with the caller. */
FROGLET_RT_API bool froglet_write_console(FILE *stream, const FrogletString *text, int64_t length) {
    HANDLE handle = (HANDLE)_get_osfhandle(_fileno(stream));
    DWORD mode;
    if (length <= 0 || !GetConsoleMode(handle, &mode))
        return false;
    fflush(stream);
    bool restore = false;
    WCHAR buffer[2048];
    int64_t at = 0;
    while (at < length) {
        DWORD count = 0;
        while (at < length && count < 2046) {
            uint16_t unit = froglet_text_unit(text, at++);
            if (unit == '\n')
                buffer[count++] = '\r';
            if (unit == 27 && !(mode & ENABLE_VIRTUAL_TERMINAL_PROCESSING) && !restore)
                restore = SetConsoleMode(handle, mode | ENABLE_PROCESSED_OUTPUT | ENABLE_VIRTUAL_TERMINAL_PROCESSING) != 0;
            if (unit >= 0xD800 && unit <= 0xDFFF) {
                uint16_t next = at < length ? froglet_text_unit(text, at) : 0;
                if (unit < 0xDC00 && next >= 0xDC00 && next <= 0xDFFF) {
                    buffer[count++] = unit;
                    unit = next;
                    at++;
                } else unit = 0xFFFD;
            }
            buffer[count++] = unit;
        }
        DWORD sent = 0;
        while (sent < count) {
            DWORD written = 0;
            if (!WriteConsoleW(handle, buffer + sent, count - sent, &written, NULL) || !written)
                goto done;
            sent += written;
        }
    }
done:
    if (restore)
        SetConsoleMode(handle, mode);
    return true;
}
#endif

FROGLET_RT_API void froglet_std_cli_eprint(FrogletValue value, FrogletStatus *status) {
    FrogletValue text = value.kind == FROGLET_STRING
        ? froglet_retain(value)
        : froglet_text_display_value(value, status);
    if (froglet_failed(status)) {
        froglet_release(&text);
        return;
    }
#if defined(_WIN32)
    if (froglet_write_console(stderr, froglet_as_text(text), froglet_as_text(text)->length)) {
        froglet_release(&text);
        fputc('\n', stderr);
        fflush(stderr);
        return;
    }
#endif
    size_t length = 0;
    char *utf8 = froglet_lib_text_to_utf8(text, &length);
    froglet_release(&text);
    if (utf8 == NULL) {
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "Out of memory writing to standard error.");
        return;
    }
    if (length > 0)
        (void)fwrite(utf8, 1, length, stderr);
    (void)fputc('\n', stderr);
    (void)fflush(stderr);
    free(utf8);
}

#define FROGLET_CLI_MAX_INPUT ((size_t)(16u << 20))

FROGLET_RT_API FrogletValue froglet_std_cli_read_line(FrogletStatus *status) {
    fflush(stdout);
    size_t capacity = 256;
    size_t length = 0;
    uint8_t *buffer = (uint8_t *)malloc(capacity);
    if (buffer == NULL) {
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "Out of memory reading standard input.");
        return froglet_null();
    }
    bool saw_any = false;
    while (true) {
        int ch = fgetc(stdin);
        if (ch == EOF) {
            if (ferror(stdin)) {
                free(buffer);
                froglet_fail(status, "FLET3007", "The input cannot be read.");
                return froglet_null();
            }
            if (!saw_any) {
                free(buffer);
                return froglet_null();
            }
            break;
        }
        saw_any = true;
        if (ch == '\n')
            break;
        if (length >= FROGLET_CLI_MAX_INPUT) {
            free(buffer);
            froglet_fail(status, "FLET3007", "A line of the input is longer than 16777216 characters.");
            return froglet_null();
        }
        if (length == capacity) {
            size_t next = capacity * 2;
            uint8_t *grown = (uint8_t *)realloc(buffer, next);
            if (grown == NULL) {
                free(buffer);
                froglet_fail(status, FROGLET_OUT_OF_MEMORY, "Out of memory reading standard input.");
                return froglet_null();
            }
            buffer = grown;
            capacity = next;
        }
        buffer[length++] = (uint8_t)ch;
    }
    if (length > 0 && buffer[length - 1] == '\r')
        length--;
    FrogletValue result = froglet_text_from_utf8(buffer, length, status);
    free(buffer);
    return result;
}

/*
 * readText(byteCount): the next byteCount bytes of the standard input as UTF-8 text, fewer at its end, null when it
 * has ended. For a protocol that frames its messages by a byte length (the Language Server Protocol's Content-Length):
 * readLine cannot read a body that no line end follows. On Windows the input is read as bytes from the first call on,
 * so that a "\r\n" counts two bytes as the sender counted it.
 */
FROGLET_RT_API FrogletValue froglet_std_cli_read_text(FrogletValue byte_count, FrogletStatus *status) {
    fflush(stdout);
    if (byte_count.kind != FROGLET_INTEGER) {
        froglet_fail(status, FROGLET_NATIVE_ARGUMENT, "readText takes the number of bytes to read.");
        return froglet_null();
    }
    int64_t wanted = froglet_as_i64(byte_count);
    if (wanted < 0 || (uint64_t)wanted > (uint64_t)FROGLET_CLI_MAX_INPUT) {
        froglet_fail(status, "FLET3007", "readText reads from 0 to 16777216 bytes at a time.");
        return froglet_null();
    }
#if defined(_WIN32)
    static bool binary_input = false;
    if (!binary_input) {
        (void)_setmode(_fileno(stdin), _O_BINARY);
        binary_input = true;
    }
#endif
    size_t count = (size_t)wanted;
    uint8_t *buffer = (uint8_t *)malloc(count > 0 ? count : 1);
    if (buffer == NULL) {
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "Out of memory reading standard input.");
        return froglet_null();
    }
    size_t length = 0;
    while (length < count) {
        size_t got = fread(buffer + length, 1, count - length, stdin);
        length += got;
        if (got == 0) {
            if (ferror(stdin)) {
                free(buffer);
                froglet_fail(status, "FLET3007", "The input cannot be read.");
                return froglet_null();
            }
            break;
        }
    }
    if (length == 0 && count > 0) {
        free(buffer);
        return froglet_null();
    }
    FrogletValue result = froglet_text_from_utf8(buffer, length, status);
    free(buffer);
    return result;
}

/*
 * writeText(text): the text on the standard output as it is, its UTF-8 bytes and nothing more: no line end after it,
 * no cut past 16 KiB as print's display has, no "\n" written "\r\n" on Windows. Flushed at once. For a protocol
 * whose messages carry their own byte length.
 */
FROGLET_RT_API void froglet_std_cli_write_text(FrogletValue value, FrogletStatus *status) {
    if (value.kind != FROGLET_STRING) {
        froglet_fail(status, FROGLET_NATIVE_ARGUMENT, "writeText takes a String.");
        return;
    }
    size_t length = 0;
    char *utf8 = froglet_lib_text_to_utf8(value, &length);
    if (utf8 == NULL) {
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "Out of memory writing to standard output.");
        return;
    }
    fflush(stdout);
#if defined(_WIN32)
    int previous = _setmode(_fileno(stdout), _O_BINARY);
#endif
    size_t written = length > 0 ? fwrite(utf8, 1, length, stdout) : 0;
    fflush(stdout);
#if defined(_WIN32)
    if (previous != -1)
        (void)_setmode(_fileno(stdout), previous);
#endif
    free(utf8);
    if (written != length)
        froglet_fail(status, "FLET3007", "The output cannot be written.");
}

FROGLET_RT_API FrogletValue froglet_std_cli_read_all(FrogletStatus *status) {
    size_t capacity = 4096;
    size_t length = 0;
    uint8_t *buffer = (uint8_t *)malloc(capacity);
    if (buffer == NULL) {
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "Out of memory reading standard input.");
        return froglet_null();
    }
    uint8_t chunk[8192];
    while (true) {
        size_t got = fread(chunk, 1, sizeof chunk, stdin);
        if (got > 0) {
            if (length + got > FROGLET_CLI_MAX_INPUT) {
                free(buffer);
                froglet_fail(status, "FLET3007", "The input is longer than 16777216 characters.");
                return froglet_null();
            }
            if (length + got > capacity) {
                size_t next = capacity;
                while (next < length + got)
                    next *= 2;
                uint8_t *grown = (uint8_t *)realloc(buffer, next);
                if (grown == NULL) {
                    free(buffer);
                    froglet_fail(status, FROGLET_OUT_OF_MEMORY, "Out of memory reading standard input.");
                    return froglet_null();
                }
                buffer = grown;
                capacity = next;
            }
            memcpy(buffer + length, chunk, got);
            length += got;
        }
        if (got < sizeof chunk) {
            if (ferror(stdin)) {
                free(buffer);
                froglet_fail(status, "FLET3007", "The input cannot be read.");
                return froglet_null();
            }
            break;
        }
    }
    FrogletValue result = froglet_text_from_utf8(buffer, length, status);
    free(buffer);
    return result;
}

FROGLET_RT_API bool froglet_std_cli_is_terminal(void) {
#if defined(_WIN32)
    return _isatty(_fileno(stdin)) != 0 && _isatty(_fileno(stdout)) != 0 && _isatty(_fileno(stderr)) != 0;
#else
    return isatty(0) != 0 && isatty(1) != 0;
#endif
}

FROGLET_RT_API FrogletValue froglet_std_cli_frog_path(FrogletStatus *status) {
    if (froglet_cli_frog_executable == NULL)
        return froglet_null();
    return froglet_text_from_utf8((const uint8_t *)froglet_cli_frog_executable,
        strlen(froglet_cli_frog_executable), status);
}

/* ---- std.env --------------------------------------------------------------------------------------------- */

static bool froglet_env_grant_allows(const char *name) {
    if (froglet_runtime_grants.unrestricted)
        return true;
    if (!froglet_runtime_grants.env_granted)
        return false;
    if (froglet_runtime_grants.env_pattern_count == 0)
        return true;
    for (size_t i = 0; i < froglet_runtime_grants.env_pattern_count; i++) {
        const char *pattern = froglet_runtime_grants.env_patterns[i];
        size_t plen = strlen(pattern);
        if (plen > 0 && pattern[plen - 1] == '*') {
            if (strncmp(name, pattern, plen - 1) == 0)
                return true;
        } else {
            if (strcmp(name, pattern) == 0)
                return true;
        }
    }
    return false;
}

#if !defined(_WIN32) && !defined(__wasi__) && !defined(__EMSCRIPTEN__)
#include <fcntl.h>
#include <sys/file.h>
#if defined(__APPLE__)
int csops(pid_t pid, unsigned int ops, void *useraddr, size_t usersize); /* <sys/codesign.h>, which no SDK has */
#endif

/* What frog asks of itself, where it started a shell for each: names that no variable has, answered to a program that nothing
 * holds, to any other as an unset variable. None writes anything on the disk. Null: not known here.
 *   FROGLET_PID              this process
 *   FROGLET_IDENTITY         a Mac: the hash of the running program's signature, which covers every page of its file as it was
 *                            when it started; a file put in its place since is not it
 *   FROGLET_ALONE:<folder>   "yes" when no other running program holds this folder, which has to be there, and this one holds it
 *                            until it ends, however it does, or leaves it; "no" when one does (Windows: a name, above)
 *   FROGLET_LEAVE:<folder>   it no longer does */
#define FROGLET_ENV_HELD 16
static struct {
    char *folder;
    int file;
} froglet_env_held[FROGLET_ENV_HELD];

static const char *froglet_env_alone(const char *folder) {
    int place = -1;
    for (int k = 0; k < FROGLET_ENV_HELD; k++) {
        if (froglet_env_held[k].folder == NULL)
            place = place < 0 ? k : place;
        else if (strcmp(froglet_env_held[k].folder, folder) == 0)
            return "yes";
    }
    int file = place < 0 ? -1 : open(folder, O_RDONLY | O_DIRECTORY | O_CLOEXEC);
    if (file < 0)
        return NULL;
    if (flock(file, LOCK_EX | LOCK_NB) != 0) {
        bool other = errno == EWOULDBLOCK;
        close(file);
        return other ? "no" : NULL;
    }
    froglet_env_held[place].folder = strdup(folder);
    if (froglet_env_held[place].folder == NULL) {
        close(file);
        return NULL;
    }
    froglet_env_held[place].file = file;
    return "yes";
}
static void froglet_env_leave(const char *folder) {
    for (int k = 0; k < FROGLET_ENV_HELD; k++) {
        if (froglet_env_held[k].folder == NULL || strcmp(froglet_env_held[k].folder, folder) != 0)
            continue;
        close(froglet_env_held[k].file);
        free(froglet_env_held[k].folder);
        froglet_env_held[k].folder = NULL;
    }
}
/* True when `name` is one of these: `answer` is then what it says, or NULL. */
static bool froglet_env_asked(const char *name, const char **answer, char said[64]) {
    *answer = NULL;
    if (strncmp(name, "FROGLET_", 8) != 0)
        return false;
    bool held = !froglet_runtime_grants.unrestricted;
    if (strcmp(name, "FROGLET_PID") == 0) {
        snprintf(said, 64, "%ld", (long)getpid());
        *answer = held ? NULL : said;
    } else if (strcmp(name, "FROGLET_IDENTITY") == 0) {
#if defined(__APPLE__)
        unsigned char hash[20];
        if (!held && csops(getpid(), 5 /* CS_OPS_CDHASH */, hash, sizeof hash) == 0) {
            for (int k = 0; k < 20; k++)
                snprintf(said + 2 * k, 3, "%02x", hash[k]);
            *answer = said;
        }
#endif
    } else if (strncmp(name, "FROGLET_ALONE:/", 15) == 0) {
        *answer = held ? NULL : froglet_env_alone(name + 14);
    } else if (strncmp(name, "FROGLET_LEAVE:/", 15) == 0) {
        if (!held)
            froglet_env_leave(name + 14);
    } else
        return false;
    return true;
}
#endif

FROGLET_RT_API FrogletValue froglet_std_env_get(FrogletValue name, FrogletStatus *status) {
    if (name.kind != FROGLET_STRING || froglet_as_text(name)->length == 0 ||
            froglet_text_contains_nul(name) || froglet_text_contains_char(name, '=')) {
        froglet_fail(status, "FLET3002", "A variable's name is a non-empty String without '=' or NUL.");
        return froglet_null();
    }
    size_t name_len = 0;
    char *utf8 = froglet_lib_text_to_utf8(name, &name_len);
    if (utf8 == NULL) {
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "Out of memory reading environment variable.");
        return froglet_null();
    }
    if (!froglet_env_grant_allows(utf8)) {
        free(utf8);
        froglet_fail(status, "FLET3006", "The environment variable is not granted.");
        return froglet_null();
    }
#if defined(_WIN32)
    int wlen = MultiByteToWideChar(CP_UTF8, 0, utf8, (int)name_len, NULL, 0);
    wchar_t *wname = (wchar_t *)malloc(((size_t)wlen + 1) * sizeof(wchar_t));
    if (wname == NULL) {
        free(utf8);
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "Out of memory reading environment variable.");
        return froglet_null();
    }
    MultiByteToWideChar(CP_UTF8, 0, utf8, (int)name_len, wname, wlen);
    wname[wlen] = 0;
    free(utf8);
    /* FROGLET_ALONE:<name>: "yes" when no other running program holds this name, and this one holds it from then on, until
     * it ends (the kernel sees to that, however it ends); "no" when one does. */
    if (wcsncmp(wname, L"FROGLET_ALONE:", 14) == 0 && wlen > 14) {
        wchar_t held[128];
        _snwprintf(held, 128, L"Local\\froglet-%ls", wname + 14);
        held[127] = 0;
        free(wname);
        HANDLE mutex = CreateMutexW(NULL, FALSE, held);
        DWORD got = mutex == NULL ? WAIT_FAILED : WaitForSingleObject(mutex, 0);
        if (mutex != NULL && got != WAIT_OBJECT_0 && got != WAIT_ABANDONED)
            CloseHandle(mutex);
        return got == WAIT_TIMEOUT ? froglet_text_from_utf8((const uint8_t *)"no", 2, status)
            : froglet_text_from_utf8((const uint8_t *)"yes", 3, status);
    }
    /* PWD: the current folder, as froglet_cli_sync_pwd makes it elsewhere. Windows does not set it, and a shell that
     * does (Git's) writes it its own way. */
    bool folder = wcscmp(wname, L"PWD") == 0;
    /* FROGLET_PROGRAM: the running program's own file. */
    bool program = wcscmp(wname, L"FROGLET_PROGRAM") == 0;
    DWORD needed = program ? 32767 : folder ? GetCurrentDirectoryW(0, NULL) : GetEnvironmentVariableW(wname, NULL, 0);
    if (needed == 0 && (folder || GetLastError() == ERROR_ENVVAR_NOT_FOUND)) {
        free(wname);
        return froglet_null();
    }
    wchar_t *wval = (wchar_t *)malloc(((size_t)needed + 1) * sizeof(wchar_t));
    if (wval == NULL) {
        free(wname);
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "Out of memory reading environment variable.");
        return froglet_null();
    }
    DWORD got = program ? GetModuleFileNameW(NULL, wval, needed + 1)
        : folder ? GetCurrentDirectoryW(needed + 1, wval) : GetEnvironmentVariableW(wname, wval, needed + 1);
    free(wname);
    int u8len = WideCharToMultiByte(CP_UTF8, 0, wval, (int)got, NULL, 0, NULL, NULL);
    char *u8val = (char *)malloc((size_t)u8len + 1);
    if (u8val == NULL) {
        free(wval);
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "Out of memory reading environment variable.");
        return froglet_null();
    }
    if (u8len > 0)
        WideCharToMultiByte(CP_UTF8, 0, wval, (int)got, u8val, u8len, NULL, NULL);
    free(wval);
    FrogletValue result = froglet_text_from_utf8((const uint8_t *)u8val, (size_t)u8len, status);
    free(u8val);
    return result;
#else
#if defined(__APPLE__)
    if (strcmp(utf8, "FROGLET_PROGRAM") == 0) {
        /* dyld can return a relative path or the symlink a package manager installed. */
        char path[PATH_MAX], resolved[PATH_MAX];
        uint32_t size = sizeof path;
        free(utf8);
        if (_NSGetExecutablePath(path, &size) != 0 || !realpath(path, resolved))
            return froglet_null();
        return froglet_text_from_utf8((const uint8_t *)resolved, strlen(resolved), status);
    }
#elif defined(__linux__)
    if (strcmp(utf8, "FROGLET_PROGRAM") == 0) { /* the running program's own file */
        char self[PATH_MAX];
        ssize_t length = readlink("/proc/self/exe", self, sizeof self);
        free(utf8);
        return length > 0 ? froglet_text_from_utf8((const uint8_t *)self, (size_t)length, status) : froglet_null();
    }
#endif
#if !defined(__wasi__) && !defined(__EMSCRIPTEN__)
    char said[64];
    const char *answer;
    if (froglet_env_asked(utf8, &answer, said)) {
        free(utf8);
        return answer == NULL ? froglet_null() : froglet_text_from_utf8((const uint8_t *)answer, strlen(answer), status);
    }
#endif
    const char *val = getenv(utf8);
    free(utf8);
    if (val == NULL)
        return froglet_null();
    return froglet_text_from_utf8((const uint8_t *)val, strlen(val), status);
#endif
}

/* ---- std.fs ---------------------------------------------------------------------------------------------- */

#define FROGLET_FS_MAX_READ_BYTES ((uint64_t)(64ull << 20))

#if defined(_WIN32)

static wchar_t *froglet_utf8_to_wide(const char *utf8) {
    int needed = MultiByteToWideChar(CP_UTF8, 0, utf8, -1, NULL, 0);
    if (needed <= 0)
        return NULL;
    wchar_t *wide = (wchar_t *)malloc((size_t)needed * sizeof(wchar_t));
    if (wide == NULL)
        return NULL;
    if (MultiByteToWideChar(CP_UTF8, 0, utf8, -1, wide, needed) <= 0) {
        free(wide);
        return NULL;
    }
    return wide;
}

static char *froglet_wide_to_utf8(const wchar_t *wide, size_t *out_len) {
    int needed = WideCharToMultiByte(CP_UTF8, 0, wide, -1, NULL, 0, NULL, NULL);
    if (needed <= 0)
        return NULL;
    char *utf8 = (char *)malloc((size_t)needed);
    if (utf8 == NULL)
        return NULL;
    int got = WideCharToMultiByte(CP_UTF8, 0, wide, -1, utf8, needed, NULL, NULL);
    if (got <= 0) {
        free(utf8);
        return NULL;
    }
    if (out_len != NULL)
        *out_len = (size_t)(got - 1);
    return utf8;
}

static bool froglet_is_reserved_win_name(const char *part, size_t len) {
    while (len > 0 && (part[len - 1] == '.' || part[len - 1] == ' '))
        len--;
    size_t dot = 0;
    while (dot < len && part[dot] != '.')
        dot++;
    while (dot > 0 && part[dot - 1] == ' ')
        dot--;
    if (dot == 0 || dot > 7)
        return false;
    char upper[8];
    for (size_t i = 0; i < dot; i++)
        upper[i] = (char)toupper((unsigned char)part[i]);
    upper[dot] = 0;
    if (strcmp(upper, "CON") == 0 || strcmp(upper, "PRN") == 0 || strcmp(upper, "AUX") == 0 ||
            strcmp(upper, "NUL") == 0 || strcmp(upper, "CONIN$") == 0 || strcmp(upper, "CONOUT$") == 0)
        return true;
    if (dot == 4 && (strncmp(upper, "COM", 3) == 0 || strncmp(upper, "LPT", 3) == 0) &&
            upper[3] >= '1' && upper[3] <= '9')
        return true;
    return false;
}

static bool froglet_fs_is_device_or_share(const char *path) {
    if ((path[0] == '\\' || path[0] == '/') && (path[1] == '\\' || path[1] == '/'))
        return true;
    const char *p = path;
    while (*p != 0) {
        const char *start = p;
        while (*p != 0 && *p != '\\' && *p != '/')
            p++;
        if (froglet_is_reserved_win_name(start, (size_t)(p - start)))
            return true;
        if (*p != 0)
            p++;
    }
    return false;
}

static bool froglet_win_is_rooted(const wchar_t *p) {
    if (p[0] == L'\\' || p[0] == L'/')
        return true;
    if (((p[0] >= L'A' && p[0] <= L'Z') || (p[0] >= L'a' && p[0] <= L'z')) && p[1] == L':' &&
            (p[2] == L'\\' || p[2] == L'/'))
        return true;
    return false;
}

static wchar_t *froglet_win_full_path(const wchar_t *wpath, const char *base_dir) {
    wchar_t *combined = NULL;
    const wchar_t *input = wpath;
    if (!froglet_win_is_rooted(wpath) && base_dir != NULL && base_dir[0] != 0) {
        wchar_t *wbase = froglet_utf8_to_wide(base_dir);
        if (wbase == NULL)
            return NULL;
        size_t blen = wcslen(wbase);
        size_t plen = wcslen(wpath);
        combined = (wchar_t *)malloc((blen + plen + 2) * sizeof(wchar_t));
        if (combined == NULL) {
            free(wbase);
            return NULL;
        }
        memcpy(combined, wbase, blen * sizeof(wchar_t));
        size_t pos = blen;
        if (pos > 0 && combined[pos - 1] != L'\\' && combined[pos - 1] != L'/')
            combined[pos++] = L'\\';
        memcpy(combined + pos, wpath, (plen + 1) * sizeof(wchar_t));
        free(wbase);
        input = combined;
    }
    DWORD needed = GetFullPathNameW(input, 0, NULL, NULL);
    if (needed == 0) {
        free(combined);
        return NULL;
    }
    wchar_t *full = (wchar_t *)malloc(((size_t)needed + 1) * sizeof(wchar_t));
    if (full == NULL) {
        free(combined);
        return NULL;
    }
    DWORD got = GetFullPathNameW(input, needed + 1, full, NULL);
    free(combined);
    if (got == 0) {
        free(full);
        return NULL;
    }
    return full;
}

/* Resolves symlinks/junctions along existing prefix of full_path (returns malloc'd wide path, or NULL). */
static wchar_t *froglet_win_resolve_links(const wchar_t *full_path) {
    size_t len = wcslen(full_path);
    wchar_t *copy = (wchar_t *)malloc((len + 1) * sizeof(wchar_t));
    if (copy == NULL)
        return NULL;
    memcpy(copy, full_path, (len + 1) * sizeof(wchar_t));

    /* Find longest existing prefix */
    size_t split = len;
    while (split > 0) {
        wchar_t saved = copy[split];
        copy[split] = 0;
        DWORD attrs = GetFileAttributesW(copy);
        if (attrs != INVALID_FILE_ATTRIBUTES) {
            HANDLE h = CreateFileW(copy, 0, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
                NULL, OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS, NULL);
            copy[split] = saved;
            if (h != INVALID_HANDLE_VALUE) {
                DWORD final_len = GetFinalPathNameByHandleW(h, NULL, 0, FILE_NAME_NORMALIZED);
                if (final_len > 0) {
                    wchar_t *final_buf = (wchar_t *)malloc(((size_t)final_len + 1) * sizeof(wchar_t));
                    if (final_buf != NULL &&
                            GetFinalPathNameByHandleW(h, final_buf, final_len + 1, FILE_NAME_NORMALIZED) > 0) {
                        CloseHandle(h);
                        const wchar_t *prefix = final_buf;
                        if (wcsncmp(prefix, L"\\\\?\\UNC\\", 8) == 0) {
                            /* UNC share -> return with \\ prefix so device/share check refuses it */
                            size_t rlen = wcslen(prefix + 8);
                            size_t tail_len = len - split;
                            wchar_t *out = (wchar_t *)malloc((2 + rlen + tail_len + 1) * sizeof(wchar_t));
                            if (out != NULL) {
                                out[0] = L'\\'; out[1] = L'\\';
                                memcpy(out + 2, prefix + 8, rlen * sizeof(wchar_t));
                                memcpy(out + 2 + rlen, full_path + split, (tail_len + 1) * sizeof(wchar_t));
                            }
                            free(final_buf);
                            free(copy);
                            return out;
                        }
                        if (wcsncmp(prefix, L"\\\\?\\", 4) == 0)
                            prefix += 4;
                        size_t plen = wcslen(prefix);
                        while (plen > 3 && prefix[plen - 1] == L'\\')
                            plen--;
                        size_t tail_len = len - split;
                        wchar_t *out = (wchar_t *)malloc((plen + tail_len + 1) * sizeof(wchar_t));
                        if (out != NULL) {
                            memcpy(out, prefix, plen * sizeof(wchar_t));
                            memcpy(out + plen, full_path + split, (tail_len + 1) * sizeof(wchar_t));
                        }
                        free(final_buf);
                        free(copy);
                        return out;
                    }
                    free(final_buf);
                }
                CloseHandle(h);
            }
            return copy;
        }
        copy[split] = saved;
        size_t next = split;
        while (next > 0 && copy[next - 1] != L'\\' && copy[next - 1] != L'/')
            next--;
        if (next <= 3)
            break;
        split = next - 1;
    }
    return copy;
}

static bool froglet_win_is_under(const wchar_t *path, const wchar_t *folder) {
    size_t flen = wcslen(folder);
    while (flen > 3 && (folder[flen - 1] == L'\\' || folder[flen - 1] == L'/'))
        flen--;
    size_t plen = wcslen(path);
    while (plen > 3 && (path[plen - 1] == L'\\' || path[plen - 1] == L'/'))
        plen--;
    if (plen < flen)
        return false;
    if (_wcsnicmp(path, folder, flen) != 0)
        return false;
    if (plen == flen)
        return true;
    if (flen > 0 && (folder[flen - 1] == L'\\' || folder[flen - 1] == L'/'))
        return true;
    return path[flen] == L'\\' || path[flen] == L'/';
}

static wchar_t *froglet_fs_resolve_and_check_win(FrogletValue path_value, bool write, FrogletStatus *status) {
    if (path_value.kind != FROGLET_STRING || froglet_as_text(path_value)->length == 0 ||
            froglet_text_contains_nul(path_value)) {
        froglet_fail(status, "FLET3002", "A path is a non-empty String without NUL characters.");
        return NULL;
    }
    size_t utf8_len = 0;
    char *utf8 = froglet_lib_text_to_utf8(path_value, &utf8_len);
    if (utf8 == NULL) {
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "Out of memory resolving path.");
        return NULL;
    }
    if (!froglet_runtime_grants.unrestricted && froglet_fs_is_device_or_share(utf8)) {
        free(utf8);
        froglet_fail(status, "FLET3006", "Device or network share paths are never granted.");
        return NULL;
    }
    wchar_t *wraw = froglet_utf8_to_wide(utf8);
    free(utf8);
    if (wraw == NULL) {
        froglet_fail(status, "FLET3005", "Path cannot be converted.");
        return NULL;
    }
    wchar_t *wfull = froglet_win_full_path(wraw, froglet_runtime_grants.base_directory);
    free(wraw);
    if (wfull == NULL) {
        froglet_fail(status, "FLET3005", "Path cannot be resolved.");
        return NULL;
    }
    if (!froglet_runtime_grants.unrestricted) {
        wchar_t *wresolved = froglet_win_resolve_links(wfull);
        if (wresolved == NULL) {
            free(wfull);
            froglet_fail(status, "FLET3006", "Path cannot be resolved.");
            return NULL;
        }
        char *ru8 = froglet_wide_to_utf8(wresolved, NULL);
        if (ru8 == NULL || froglet_fs_is_device_or_share(ru8)) {
            free(ru8);
            free(wresolved);
            free(wfull);
            froglet_fail(status, "FLET3006", "Path leads to a device or share, which is never granted.");
            return NULL;
        }
        free(ru8);
        bool allowed = false;
        for (size_t i = 0; i < froglet_runtime_grants.write_folder_count && !allowed; i++) {
            wchar_t *wf = froglet_utf8_to_wide(froglet_runtime_grants.write_folders[i]);
            if (wf != NULL) {
                allowed = froglet_win_is_under(wresolved, wf);
                free(wf);
            }
        }
        if (!write) {
            for (size_t i = 0; i < froglet_runtime_grants.read_folder_count && !allowed; i++) {
                wchar_t *rf = froglet_utf8_to_wide(froglet_runtime_grants.read_folders[i]);
                if (rf != NULL) {
                    allowed = froglet_win_is_under(wresolved, rf);
                    free(rf);
                }
            }
        }
        free(wresolved);
        if (!allowed) {
            free(wfull);
            froglet_fail(status, "FLET3006", write ? "Path is outside the folders granted to write."
                : "Path is outside the folders granted to read.");
            return NULL;
        }
    }
    return wfull;
}

static bool froglet_win_read_file_bytes(const wchar_t *wpath, uint8_t **out_buf, size_t *out_len, FrogletStatus *status) {
    HANDLE h = CreateFileW(wpath, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
        NULL, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, NULL);
    if (h == INVALID_HANDLE_VALUE) {
        froglet_fail(status, "FLET3005", "File cannot be read.");
        return false;
    }
    LARGE_INTEGER size;
    if (!GetFileSizeEx(h, &size) || size.QuadPart < 0 || (uint64_t)size.QuadPart > FROGLET_FS_MAX_READ_BYTES) {
        CloseHandle(h);
        froglet_fail(status, "FLET3005", "File is larger than 67108864 bytes or cannot be sized.");
        return false;
    }
    size_t total = (size_t)size.QuadPart;
    uint8_t *buf = (uint8_t *)malloc(total > 0 ? total : 1);
    if (buf == NULL) {
        CloseHandle(h);
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "Out of memory reading file.");
        return false;
    }
    size_t offset = 0;
    while (offset < total) {
        DWORD chunk = (DWORD)((total - offset) > 0x40000000u ? 0x40000000u : (total - offset));
        DWORD got = 0;
        if (!ReadFile(h, buf + offset, chunk, &got, NULL)) {
            free(buf);
            CloseHandle(h);
            froglet_fail(status, "FLET3005", "File cannot be read.");
            return false;
        }
        if (got == 0)
            break;
        offset += got;
    }
    CloseHandle(h);
    *out_buf = buf;
    *out_len = offset;
    return true;
}

static bool froglet_win_write_file_bytes(const wchar_t *wpath, const uint8_t *data, size_t len, FrogletStatus *status) {
    HANDLE h = CreateFileW(wpath, GENERIC_WRITE, FILE_SHARE_READ, NULL, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, NULL);
    if (h == INVALID_HANDLE_VALUE) {
        froglet_fail(status, "FLET3005", "File cannot be written.");
        return false;
    }
    size_t offset = 0;
    while (offset < len) {
        DWORD chunk = (DWORD)((len - offset) > 0x40000000u ? 0x40000000u : (len - offset));
        DWORD wrote = 0;
        if (!WriteFile(h, data + offset, chunk, &wrote, NULL)) {
            CloseHandle(h);
            froglet_fail(status, "FLET3005", "File cannot be written.");
            return false;
        }
        offset += wrote;
    }
    CloseHandle(h);
    return true;
}

static bool froglet_win_create_folder_recursive(const wchar_t *wpath) {
    DWORD attrs = GetFileAttributesW(wpath);
    if (attrs != INVALID_FILE_ATTRIBUTES)
        return (attrs & FILE_ATTRIBUTE_DIRECTORY) != 0;
    size_t len = wcslen(wpath);
    wchar_t *buf = (wchar_t *)malloc((len + 1) * sizeof(wchar_t));
    if (buf == NULL)
        return false;
    memcpy(buf, wpath, (len + 1) * sizeof(wchar_t));
    for (size_t i = 3; i < len; i++) {
        if (buf[i] == L'\\' || buf[i] == L'/') {
            wchar_t saved = buf[i];
            buf[i] = 0;
            DWORD a = GetFileAttributesW(buf);
            if (a == INVALID_FILE_ATTRIBUTES)
                (void)CreateDirectoryW(buf, NULL);
            buf[i] = saved;
        }
    }
    bool ok = CreateDirectoryW(buf, NULL) != 0;
    if (!ok) {
        DWORD err = GetLastError();
        if (err == ERROR_ALREADY_EXISTS) {
            DWORD a = GetFileAttributesW(buf);
            ok = (a != INVALID_FILE_ATTRIBUTES) && ((a & FILE_ATTRIBUTE_DIRECTORY) != 0);
        }
    }
    free(buf);
    return ok;
}

#else /* POSIX */

static bool froglet_posix_is_under(const char *path, const char *folder) {
    size_t flen = strlen(folder);
    while (flen > 1 && folder[flen - 1] == '/')
        flen--;
    size_t plen = strlen(path);
    while (plen > 1 && path[plen - 1] == '/')
        plen--;
    if (plen < flen || strncmp(path, folder, flen) != 0)
        return false;
    if (plen == flen)
        return true;
    if (flen == 1 && folder[0] == '/')
        return true;
    return path[flen] == '/';
}

static char *froglet_posix_full_path(const char *path, const char *base_dir) {
    char *combined = NULL;
    if (path[0] == '/') {
        combined = strdup(path);
    } else {
        char cwd[PATH_MAX];
        const char *base = (base_dir != NULL && base_dir[0] != 0) ? base_dir : getcwd(cwd, sizeof cwd);
        if (base == NULL)
            return NULL;
        size_t blen = strlen(base);
        size_t plen = strlen(path);
        combined = (char *)malloc(blen + plen + 2);
        if (combined == NULL)
            return NULL;
        memcpy(combined, base, blen);
        size_t pos = blen;
        if (pos == 0 || combined[pos - 1] != '/')
            combined[pos++] = '/';
        memcpy(combined + pos, path, plen + 1);
    }
    if (combined == NULL)
        return NULL;
    /* Lexical normalization */
    size_t cap = strlen(combined) + 2;
    char *out = (char *)malloc(cap);
    if (out == NULL) {
        free(combined);
        return NULL;
    }
    size_t out_len = 0;
    out[out_len++] = '/';
    const char *p = combined;
    while (*p != 0) {
        while (*p == '/')
            p++;
        if (*p == 0)
            break;
        const char *seg = p;
        while (*p != 0 && *p != '/')
            p++;
        size_t slen = (size_t)(p - seg);
        if (slen == 1 && seg[0] == '.')
            continue;
        if (slen == 2 && seg[0] == '.' && seg[1] == '.') {
            if (out_len > 1) {
                out_len--;
                while (out_len > 1 && out[out_len - 1] != '/')
                    out_len--;
            }
            continue;
        }
        if (out_len > 1)
            out[out_len++] = '/';
        memcpy(out + out_len, seg, slen);
        out_len += slen;
    }
    if (out_len > 1 && out[out_len - 1] == '/')
        out_len--;
    out[out_len] = 0;
    free(combined);
    return out;
}

/* `full` with every link among its parts followed, as opening it follows them: one that leads nowhere too, for writing
 * through it makes what it names. On the heap; NULL past 40 links, and where a part cannot be looked at, for it may be a
 * link: the system still opens it by a shorter path when this one is past PATH_MAX. */
static char *froglet_posix_follow_links(const char *full) {
    size_t capacity = strlen(full) + 2;
    char *rest = strdup(full);
    char *out = (char *)malloc(capacity);
    const char *at = rest;
    size_t length = 0;
    int links = 0;
    if (rest == NULL || out == NULL)
        goto failed;
    out[0] = 0;
    while (true) {
        while (*at == '/')
            at++;
        if (*at == 0)
            break;
        const char *end = at;
        while (*end != 0 && *end != '/')
            end++;
        size_t size = (size_t)(end - at);
        if (size == 1 && at[0] == '.') {
            at = end;
            continue;
        }
        size_t before = length;
        if (size == 2 && at[0] == '.' && at[1] == '.') {
            while (length > 0 && out[--length] != '/')
                ;
            out[length] = 0;
            at = end;
            continue;
        }
        if (length + size + 2 > capacity) {
            capacity = (length + size + 2) * 2;
            char *grown = (char *)realloc(out, capacity);
            if (grown == NULL)
                goto failed;
            out = grown;
        }
        out[length++] = '/';
        memcpy(out + length, at, size);
        length += size;
        out[length] = 0;
        struct stat info;
        bool there = lstat(out, &info) == 0;
        if (!there && errno != ENOENT && errno != ENOTDIR)
            goto failed;
        if (!there || !S_ISLNK(info.st_mode)) {
            at = end;
            continue;
        }
        /* Again from what the link names, with what comes after it. */
        size_t tail = strlen(end) + 1;
        char *target = ++links > 40 ? NULL : (char *)malloc(PATH_MAX + tail);
        ssize_t got = target == NULL ? -1 : readlink(out, target, PATH_MAX);
        if (got <= 0 || got >= PATH_MAX) {
            free(target);
            goto failed;
        }
        memcpy(target + got, end, tail);
        free(rest);
        rest = target;
        at = rest;
        length = target[0] == '/' ? 0 : before;
        out[length] = 0;
    }
    if (length == 0)
        memcpy(out, "/", 2);
    free(rest);
    return out;
failed:
    free(rest);
    free(out);
    return NULL;
}

/* A path without links, its existing parts as the file system names them (macOS takes `DATA` for `data`). */
static char *froglet_posix_canonical(const char *full) {
    size_t len = strlen(full);
    char *copy = strdup(full);
    if (copy == NULL)
        return NULL;
    size_t split = len;
    while (split > 0) {
        char saved = copy[split];
        copy[split] = 0;
        char resolved[PATH_MAX];
        if (realpath(copy, resolved) != NULL) {
            copy[split] = saved;
            size_t rlen = strlen(resolved);
            size_t tlen = len - split;
            char *out = (char *)malloc(rlen + tlen + 1);
            if (out != NULL) {
                memcpy(out, resolved, rlen);
                memcpy(out + rlen, full + split, tlen + 1);
            }
            free(copy);
            return out;
        }
        copy[split] = saved;
        size_t next = split;
        while (next > 0 && copy[next - 1] != '/')
            next--;
        if (next <= 1)
            break;
        split = next - 1;
    }
    return copy;
}

static char *froglet_posix_resolve_links(const char *full) {
    char *followed = froglet_posix_follow_links(full);
    char *resolved = followed != NULL ? froglet_posix_canonical(followed) : NULL;
    free(followed);
    return resolved;
}

static bool froglet_posix_is_device(const char *full) {
    return froglet_posix_is_under(full, "/dev") || froglet_posix_is_under(full, "/proc") ||
        froglet_posix_is_under(full, "/sys");
}

static char *froglet_fs_resolve_and_check_posix(FrogletValue path_value, bool write, FrogletStatus *status) {
    if (path_value.kind != FROGLET_STRING || froglet_as_text(path_value)->length == 0 ||
            froglet_text_contains_nul(path_value)) {
        froglet_fail(status, "FLET3002", "A path is a non-empty String without NUL characters.");
        return NULL;
    }
    size_t utf8_len = 0;
    char *utf8 = froglet_lib_text_to_utf8(path_value, &utf8_len);
    if (utf8 == NULL) {
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "Out of memory resolving path.");
        return NULL;
    }
    char *full = froglet_posix_full_path(utf8, froglet_runtime_grants.base_directory);
    free(utf8);
    if (full == NULL) {
        froglet_fail(status, "FLET3005", "Path cannot be resolved.");
        return NULL;
    }
    if (!froglet_runtime_grants.unrestricted) {
        if (froglet_posix_is_device(full)) {
            free(full);
            froglet_fail(status, "FLET3006", "Device paths are never granted.");
            return NULL;
        }
        char *resolved = froglet_posix_resolve_links(full);
        if (resolved == NULL || froglet_posix_is_device(resolved)) {
            free(resolved);
            free(full);
            froglet_fail(status, "FLET3006", "Path leads to a device or cannot be resolved.");
            return NULL;
        }
        bool allowed = false;
        for (size_t i = 0; i < froglet_runtime_grants.write_folder_count && !allowed; i++)
            allowed = froglet_posix_is_under(resolved, froglet_runtime_grants.write_folders[i]);
        if (!write) {
            for (size_t i = 0; i < froglet_runtime_grants.read_folder_count && !allowed; i++)
                allowed = froglet_posix_is_under(resolved, froglet_runtime_grants.read_folders[i]);
        }
        free(resolved);
        if (!allowed) {
            free(full);
            froglet_fail(status, "FLET3006", write ? "Path is outside the folders granted to write."
                : "Path is outside the folders granted to read.");
            return NULL;
        }
    }
    return full;
}

static bool froglet_posix_read_file_bytes(const char *path, uint8_t **out_buf, size_t *out_len, FrogletStatus *status) {
    struct stat st;
    bool known = stat(path, &st) == 0;
    if (known && (uint64_t)st.st_size > FROGLET_FS_MAX_READ_BYTES) {
        froglet_fail(status, "FLET3005", "File is larger than 67108864 bytes.");
        return false;
    }
    FILE *f = fopen(path, "rb");
    if (f == NULL) {
        froglet_fail(status, "FLET3005", "File cannot be read.");
        return false;
    }
    /* One byte more than the file says it has: the end is then seen in one read. */
    size_t cap = known && S_ISREG(st.st_mode) && st.st_size >= 4096 ? (size_t)st.st_size + 1 : 4096;
    size_t len = 0;
    uint8_t *buf = (uint8_t *)malloc(cap);
    if (buf == NULL) {
        fclose(f);
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "Out of memory reading file.");
        return false;
    }
    uint8_t chunk[8192];
    while (true) {
        size_t got = fread(chunk, 1, sizeof chunk, f);
        if (got > 0) {
            if ((uint64_t)(len + got) > FROGLET_FS_MAX_READ_BYTES) {
                free(buf); fclose(f);
                froglet_fail(status, "FLET3005", "File is larger than 67108864 bytes.");
                return false;
            }
            if (len + got > cap) {
                while (cap < len + got) cap *= 2;
                uint8_t *grown = (uint8_t *)realloc(buf, cap);
                if (grown == NULL) {
                    free(buf); fclose(f);
                    froglet_fail(status, FROGLET_OUT_OF_MEMORY, "Out of memory reading file.");
                    return false;
                }
                buf = grown;
            }
            memcpy(buf + len, chunk, got);
            len += got;
        }
        if (got < sizeof chunk) {
            if (ferror(f)) {
                free(buf); fclose(f);
                froglet_fail(status, "FLET3005", "File cannot be read.");
                return false;
            }
            break;
        }
    }
    fclose(f);
    *out_buf = buf;
    *out_len = len;
    return true;
}

static bool froglet_posix_write_file_bytes(const char *path, const uint8_t *data, size_t len, FrogletStatus *status) {
    FILE *f = fopen(path, "wb");
    if (f == NULL) {
        froglet_fail(status, "FLET3005", "File cannot be written.");
        return false;
    }
    if (len > 0 && fwrite(data, 1, len, f) != len) {
        fclose(f);
        froglet_fail(status, "FLET3005", "File cannot be written.");
        return false;
    }
    if (fclose(f) != 0) {
        froglet_fail(status, "FLET3005", "File cannot be written.");
        return false;
    }
    return true;
}

static bool froglet_posix_create_folder_recursive(const char *path) {
    struct stat st;
    if (stat(path, &st) == 0)
        return S_ISDIR(st.st_mode);
    char *buf = strdup(path);
    if (buf == NULL)
        return false;
    size_t len = strlen(buf);
    for (size_t i = 1; i < len; i++) {
        if (buf[i] == '/') {
            buf[i] = 0;
            (void)mkdir(buf, 0777);
            buf[i] = '/';
        }
    }
    bool ok = mkdir(buf, 0777) == 0 || (errno == EEXIST && stat(buf, &st) == 0 && S_ISDIR(st.st_mode));
    free(buf);
    return ok;
}

#endif

/* ---- what the grants refuse, in the words of the virtual machine (FletRuntimeGrants) ---- */

#if defined(_WIN32)
/* `path`, from `base` when it is relative, with its links followed; on the heap, NULL when that cannot be told. */
static char *froglet_path_resolved(const char *path, const char *base) {
    wchar_t *wide = froglet_utf8_to_wide(path);
    wchar_t *full = wide != NULL ? froglet_win_full_path(wide, base) : NULL;
    wchar_t *resolved = full != NULL ? froglet_win_resolve_links(full) : NULL;
    char *text = resolved != NULL ? froglet_wide_to_utf8(resolved, NULL) : NULL;
    free(wide);
    free(full);
    free(resolved);
    return text;
}

static bool froglet_path_is_under(const char *path, const char *folder) {
    wchar_t *wpath = froglet_utf8_to_wide(path);
    wchar_t *wfolder = froglet_utf8_to_wide(folder);
    bool under = wpath != NULL && wfolder != NULL && froglet_win_is_under(wpath, wfolder);
    free(wpath);
    free(wfolder);
    return under;
}

static bool froglet_path_is_device(const char *path) { return froglet_fs_is_device_or_share(path); }
#else
static char *froglet_path_resolved(const char *path, const char *base) {
    char *full = froglet_posix_full_path(path, base);
    char *resolved = full != NULL ? froglet_posix_resolve_links(full) : NULL;
    free(full);
    return resolved;
}

static bool froglet_path_is_under(const char *path, const char *folder) { return froglet_posix_is_under(path, folder); }

static bool froglet_path_is_device(const char *path) { return path[0] == '/' && froglet_posix_is_device(path); }
#endif

FROGLET_RT_API char *froglet_grants_folder(const char *folder, const char *base) {
    char *resolved = froglet_path_is_device(folder) ? NULL : froglet_path_resolved(folder, base);
    if (resolved != NULL && froglet_path_is_device(resolved)) {
        free(resolved);
        return NULL;
    }
    return resolved;
}

/* The texts up to a NULL one after another, on the heap; NULL without memory. */
static char *froglet_joined(const char *first, ...) {
    size_t length = 0;
    va_list texts;
    va_start(texts, first);
    for (const char *text = first; text != NULL; text = va_arg(texts, const char *))
        length += strlen(text);
    va_end(texts);
    char *joined = (char *)malloc(length + 1);
    if (joined == NULL)
        return NULL;
    size_t at = 0;
    va_start(texts, first);
    for (const char *text = first; text != NULL; text = va_arg(texts, const char *)) {
        size_t size = strlen(text);
        memcpy(joined + at, text, size);
        at += size;
    }
    va_end(texts);
    joined[at] = 0;
    return joined;
}

/* `list` (on the heap, or NULL) with the texts of `more` after it, `, ` between two. */
static char *froglet_listed(char *list, const char *const *more, size_t count) {
    for (size_t i = 0; i < count; i++) {
        char *longer = list == NULL ? froglet_joined(more[i], NULL) : froglet_joined(list, ", ", more[i], NULL);
        free(list);
        list = longer;
    }
    return list;
}

FROGLET_RT_API char *froglet_grants_file_refusal(const char *path, bool write) {
    const FrogletRuntimeGrants *grants = &froglet_runtime_grants;
    if (grants->unrestricted)
        return NULL;
    if (froglet_path_is_device(path))
        return froglet_joined("'", path, "' is a device or a network share, which is never granted.", NULL);
    char *resolved = froglet_path_resolved(path, grants->base_directory);
    if (resolved == NULL)
        return froglet_joined("'", path, "' cannot be resolved: too many links, or a part of it that cannot be looked at.", NULL);
    char *said = NULL;
    bool written = false, read = false;
    for (size_t i = 0; i < grants->write_folder_count && !written; i++)
        written = froglet_path_is_under(resolved, grants->write_folders[i]);
    for (size_t i = 0; i < grants->read_folder_count && !read; i++)
        read = froglet_path_is_under(resolved, grants->read_folders[i]);
    /* The line format of the old manifest writes a folder without quotes. */
    bool quoted = strcmp(grants->manifest_name, "froglet.fletproj") != 0;
    const char *line = write ? (quoted ? "capability fs \"<folder>\"" : "capability fs <folder>")
        : quoted ? "capability fs-read \"<folder>\" (or capability fs \"<folder>\")"
        : "capability fs-read <folder> (or capability fs <folder>)";
    if (froglet_path_is_device(resolved)) {
        said = froglet_joined("'", path, "' leads to a device ('", resolved, "'), which is never granted.", NULL);
    } else if (written || (read && !write)) {
        said = NULL;
    } else if (read) {
        said = froglet_joined("'", path, "' may only be read: it is in a 'capability fs-read' folder; add '", line, "' to ",
            grants->manifest_name, " to change it.", NULL);
    } else if (grants->write_folder_count + (write ? 0 : grants->read_folder_count) == 0) {
        said = froglet_joined("files are not granted: '", path, "' cannot be ", write ? "written" : "read", "; add '", line,
            "' to ", grants->manifest_name, ".", NULL);
    } else {
        char *folders = froglet_listed(NULL, grants->write_folders, grants->write_folder_count);
        if (!write)
            folders = froglet_listed(folders, grants->read_folders, grants->read_folder_count);
        said = froglet_joined("'", path, "' is outside the folders granted to ", write ? "write" : "read", " (",
            folders != NULL ? folders : "", "); add '", line, "' to ", grants->manifest_name, ".", NULL);
        free(folders);
    }
    free(resolved);
    return said;
}

FROGLET_RT_API char *froglet_grants_env_refusal(const char *name) {
    const FrogletRuntimeGrants *grants = &froglet_runtime_grants;
    if (froglet_env_grant_allows(name))
        return NULL;
    if (!grants->env_granted)
        return froglet_joined("the environment (", name, ") is not granted: add 'capability env ", name, "' to ",
            grants->manifest_name, ".", NULL);
    char *names = froglet_listed(NULL, grants->env_patterns, grants->env_pattern_count);
    char *said = froglet_joined("the variable '", name, "' is not among those granted (", names != NULL ? names : "",
        "): add it to the 'capability env' line of ", grants->manifest_name, ".", NULL);
    free(names);
    return said;
}

static int froglet_cstr_compare(const void *a, const void *b) {
    const char *sa = *(const char *const *)a;
    const char *sb = *(const char *const *)b;
    return strcmp(sa, sb);
}

FROGLET_RT_API FrogletValue froglet_std_fs_read_text(FrogletValue path, FrogletStatus *status) {
    uint8_t *buf = NULL;
    size_t len = 0;
#if defined(_WIN32)
    wchar_t *wpath = froglet_fs_resolve_and_check_win(path, false, status);
    if (wpath == NULL)
        return froglet_null();
    bool ok = froglet_win_read_file_bytes(wpath, &buf, &len, status);
    free(wpath);
#else
    char *full = froglet_fs_resolve_and_check_posix(path, false, status);
    if (full == NULL)
        return froglet_null();
    bool ok = froglet_posix_read_file_bytes(full, &buf, &len, status);
    free(full);
#endif
    if (!ok)
        return froglet_null();
    const uint8_t *start = buf;
    if (len >= 3 && buf[0] == 0xEFu && buf[1] == 0xBBu && buf[2] == 0xBFu) {
        start += 3;
        len -= 3;
    }
    FrogletValue result = froglet_text_from_utf8(start, len, status);
    free(buf);
    return result;
}

FROGLET_RT_API void froglet_std_fs_write_text(FrogletValue path, FrogletValue text, FrogletStatus *status) {
    if (text.kind != FROGLET_STRING) {
        froglet_fail(status, "FLET3002", "writeText's text must be a String.");
        return;
    }
#if defined(_WIN32)
    wchar_t *wpath = froglet_fs_resolve_and_check_win(path, true, status);
    if (wpath == NULL)
        return;
    size_t len = 0;
    char *utf8 = froglet_lib_text_to_utf8(text, &len);
    if (utf8 == NULL) {
        free(wpath);
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "Out of memory writing file.");
        return;
    }
    (void)froglet_win_write_file_bytes(wpath, (const uint8_t *)utf8, len, status);
    free(utf8);
    free(wpath);
#else
    char *full = froglet_fs_resolve_and_check_posix(path, true, status);
    if (full == NULL)
        return;
    size_t len = 0;
    char *utf8 = froglet_lib_text_to_utf8(text, &len);
    if (utf8 == NULL) {
        free(full);
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "Out of memory writing file.");
        return;
    }
    (void)froglet_posix_write_file_bytes(full, (const uint8_t *)utf8, len, status);
    free(utf8);
    free(full);
#endif
}

FROGLET_RT_API bool froglet_std_fs_exists(FrogletValue path, FrogletStatus *status) {
#if defined(_WIN32)
    wchar_t *wpath = froglet_fs_resolve_and_check_win(path, false, status);
    if (wpath == NULL)
        return false;
    DWORD attrs = GetFileAttributesW(wpath);
    free(wpath);
    return attrs != INVALID_FILE_ATTRIBUTES;
#else
    char *full = froglet_fs_resolve_and_check_posix(path, false, status);
    if (full == NULL)
        return false;
    struct stat st;
    bool found = stat(full, &st) == 0;
    free(full);
    return found;
#endif
}

FROGLET_RT_API FrogletValue froglet_std_fs_list(FrogletValue folder, const FrogletListDef *string_list_def,
        FrogletStatus *status) {
    char **names = NULL;
    size_t count = 0;
    size_t capacity = 0;
#if defined(_WIN32)
    wchar_t *wfolder = froglet_fs_resolve_and_check_win(folder, false, status);
    if (wfolder == NULL)
        return froglet_null();
    size_t flen = wcslen(wfolder);
    wchar_t *pattern = (wchar_t *)malloc((flen + 3) * sizeof(wchar_t));
    if (pattern == NULL) {
        free(wfolder);
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "Out of memory listing folder.");
        return froglet_null();
    }
    memcpy(pattern, wfolder, flen * sizeof(wchar_t));
    size_t pos = flen;
    if (pos > 0 && pattern[pos - 1] != L'\\' && pattern[pos - 1] != L'/')
        pattern[pos++] = L'\\';
    pattern[pos++] = L'*';
    pattern[pos] = 0;
    free(wfolder);
    WIN32_FIND_DATAW data;
    HANDLE h = FindFirstFileW(pattern, &data);
    free(pattern);
    if (h == INVALID_HANDLE_VALUE) {
        froglet_fail(status, "FLET3005", "Folder cannot be listed.");
        return froglet_null();
    }
    do {
        if (wcscmp(data.cFileName, L".") == 0 || wcscmp(data.cFileName, L"..") == 0)
            continue;
        char *u8 = froglet_wide_to_utf8(data.cFileName, NULL);
        if (u8 == NULL) {
            FindClose(h);
            for (size_t i = 0; i < count; i++) free(names[i]);
            free(names);
            froglet_fail(status, FROGLET_OUT_OF_MEMORY, "Out of memory listing folder.");
            return froglet_null();
        }
        if (count == capacity) {
            size_t next = capacity == 0 ? 16 : capacity * 2;
            char **grown = (char **)realloc(names, next * sizeof(char *));
            if (grown == NULL) {
                free(u8);
                FindClose(h);
                for (size_t i = 0; i < count; i++) free(names[i]);
                free(names);
                froglet_fail(status, FROGLET_OUT_OF_MEMORY, "Out of memory listing folder.");
                return froglet_null();
            }
            names = grown;
            capacity = next;
        }
        names[count++] = u8;
    } while (FindNextFileW(h, &data));
    FindClose(h);
#else
    char *full = froglet_fs_resolve_and_check_posix(folder, false, status);
    if (full == NULL)
        return froglet_null();
    DIR *dir = opendir(full);
    free(full);
    if (dir == NULL) {
        froglet_fail(status, "FLET3005", "Folder cannot be listed.");
        return froglet_null();
    }
    struct dirent *entry;
    while ((entry = readdir(dir)) != NULL) {
        if (strcmp(entry->d_name, ".") == 0 || strcmp(entry->d_name, "..") == 0)
            continue;
        char *copy = strdup(entry->d_name);
        if (copy == NULL) {
            closedir(dir);
            for (size_t i = 0; i < count; i++) free(names[i]);
            free(names);
            froglet_fail(status, FROGLET_OUT_OF_MEMORY, "Out of memory listing folder.");
            return froglet_null();
        }
        if (count == capacity) {
            size_t next = capacity == 0 ? 16 : capacity * 2;
            char **grown = (char **)realloc(names, next * sizeof(char *));
            if (grown == NULL) {
                free(copy);
                closedir(dir);
                for (size_t i = 0; i < count; i++) free(names[i]);
                free(names);
                froglet_fail(status, FROGLET_OUT_OF_MEMORY, "Out of memory listing folder.");
                return froglet_null();
            }
            names = grown;
            capacity = next;
        }
        names[count++] = copy;
    }
    closedir(dir);
#endif
    if (count > 1)
        qsort(names, count, sizeof(char *), froglet_cstr_compare);
    FrogletValue list_value = froglet_list_new(string_list_def, (int64_t)count, status);
    if (froglet_failed(status)) {
        for (size_t i = 0; i < count; i++) free(names[i]);
        free(names);
        return froglet_null();
    }
    FrogletList *list = froglet_as_list(list_value);
    for (size_t i = 0; i < count; i++) {
        FrogletValue item = froglet_text_from_utf8((const uint8_t *)names[i], strlen(names[i]), status);
        free(names[i]);
        if (froglet_failed(status)) {
            for (size_t j = i + 1; j < count; j++) free(names[j]);
            free(names);
            froglet_release(&list_value);
            return froglet_null();
        }
        froglet_list_put(list, list->count++, item);
    }
    free(names);
    return list_value;
}

FROGLET_RT_API FrogletValue froglet_std_fs_read_bytes(FrogletValue path, const FrogletListDef *byte_list_def,
        FrogletStatus *status) {
    uint8_t *buf = NULL;
    size_t len = 0;
#if defined(_WIN32)
    wchar_t *wpath = froglet_fs_resolve_and_check_win(path, false, status);
    if (wpath == NULL)
        return froglet_null();
    bool ok = froglet_win_read_file_bytes(wpath, &buf, &len, status);
    free(wpath);
#else
    char *full = froglet_fs_resolve_and_check_posix(path, false, status);
    if (full == NULL)
        return froglet_null();
    bool ok = froglet_posix_read_file_bytes(full, &buf, &len, status);
    free(full);
#endif
    if (!ok)
        return froglet_null();
    FrogletValue list_value = froglet_list_new(byte_list_def, (int64_t)len, status);
    if (froglet_failed(status)) {
        free(buf);
        return froglet_null();
    }
    FrogletList *list = froglet_as_list(list_value);
    if (len > 0)
        memcpy(list->items, buf, len);
    list->count = (int64_t)len;
    free(buf);
    return list_value;
}

FROGLET_RT_API void froglet_std_fs_write_bytes(FrogletValue path, FrogletValue bytes_value, FrogletStatus *status) {
    if (bytes_value.kind != FROGLET_LIST) {
        froglet_fail(status, "FLET3002", "writeBytes's bytes must be a List<UInt8>.");
        return;
    }
    const FrogletList *list = froglet_as_list(bytes_value);
    size_t len = (size_t)list->count;
    uint8_t *owned = NULL;
    const uint8_t *data = NULL;
    if (list->definition->element_kind == FROGLET_SLOT_UINT8) {
        data = (const uint8_t *)list->items;
    } else {
        owned = (uint8_t *)malloc(len > 0 ? len : 1);
        if (owned == NULL) {
            froglet_fail(status, FROGLET_OUT_OF_MEMORY, "Out of memory writing bytes.");
            return;
        }
        for (int64_t i = 0; i < list->count; i++) {
            FrogletValue elem = froglet_element_boxed(list->definition,
                (const char *)list->items + (size_t)i * list->definition->element_size);
            if (elem.kind != FROGLET_INTEGER || froglet_as_i64(elem) < 0 || froglet_as_i64(elem) > 255) {
                free(owned);
                froglet_fail(status, "FLET3002", "writeBytes expects bytes from 0 to 255.");
                return;
            }
            owned[i] = (uint8_t)froglet_as_i64(elem);
        }
        data = owned;
    }
#if defined(_WIN32)
    wchar_t *wpath = froglet_fs_resolve_and_check_win(path, true, status);
    if (wpath != NULL) {
        (void)froglet_win_write_file_bytes(wpath, data, len, status);
        free(wpath);
    }
#else
    char *full = froglet_fs_resolve_and_check_posix(path, true, status);
    if (full != NULL) {
        (void)froglet_posix_write_file_bytes(full, data, len, status);
        free(full);
    }
#endif
    free(owned);
}

FROGLET_RT_API void froglet_std_fs_create_folder(FrogletValue folder, FrogletStatus *status) {
#if defined(_WIN32)
    wchar_t *wpath = froglet_fs_resolve_and_check_win(folder, true, status);
    if (wpath == NULL)
        return;
    bool ok = froglet_win_create_folder_recursive(wpath);
    free(wpath);
#else
    char *full = froglet_fs_resolve_and_check_posix(folder, true, status);
    if (full == NULL)
        return;
    bool ok = froglet_posix_create_folder_recursive(full);
    free(full);
#endif
    if (!ok)
        froglet_fail(status, "FLET3005", "Folder cannot be created.");
}
