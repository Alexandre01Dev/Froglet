/*
 * froglet-rt.c — the translation unit of the Froglet native runtime.
 *
 * Nearly all of the runtime is `static inline` in the header, because it is small, hot, and worth inlining
 * into the generated code: a retain is one increment and should not be a call. What has to live in exactly
 * one place lives here.
 */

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
#endif

/*
 * The cell pool. One set of free lists for the runtime, shared by the generated unit and the host, which is
 * why it is here and not in the header. One thread owns them, as the scheduler's contract already says; with
 * workers (FROGLET_RT_WORKERS) each thread has a set of its own.
 */
FROGLET_RT_API FROGLET_RT_TLS FrogletRecord *froglet_pool[FROGLET_POOL_CLASSES] = { 0 };
FROGLET_RT_API FROGLET_RT_TLS int32_t froglet_pool_depth[FROGLET_POOL_CLASSES] = { 0 };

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
    void *cell;
    uint8_t type;
} FrogletNode;

typedef struct FrogletNodes {
    FrogletNode *items;
    size_t count;
    size_t capacity;
} FrogletNodes;

/* How many entries each of the collector's lists holds from the moment its world opens. */
#ifndef FROGLET_GC_RESERVE_ENTRIES
#define FROGLET_GC_RESERVE_ENTRIES 1024u
#endif

/* The root buffer, and how full it may get before a collection runs. A world's setting replaces it. */
#ifndef FROGLET_CYCLE_THRESHOLD
#define FROGLET_CYCLE_THRESHOLD 4096u
#endif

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
    /* How many cells the last collection's trial deletion walked (marked gray): its cost, which froglet_gc_adapt
     * weighs against the candidates it lets in before the next one. */
    uint64_t gc_last_walked;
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
    bool collecting;
    bool releasing;
    uint64_t collector_bytes;
    uint64_t collections;
    uint64_t cycle_cells_freed;
    uint64_t candidates_dropped;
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

FROGLET_RT_API FROGLET_RT_TLS int32_t froglet_pool_capacity = FROGLET_POOL_CAPACITY;
FROGLET_RT_API FROGLET_RT_TLS int64_t froglet_fuel_left = INT64_MAX;
FROGLET_RT_API FROGLET_RT_TLS int64_t froglet_fuel_budget = 0;
FROGLET_RT_API FROGLET_RT_TLS bool froglet_oom_catchable = false;
static FROGLET_RT_TLS uint64_t froglet_gc_threshold_now = FROGLET_CYCLE_THRESHOLD;

/* ---- settings ------------------------------------------------------------------------------------------- */

/* A size or a count from the environment: digits, then an optional K, M or G (KiB, MiB, GiB), "B" ignored. */
static bool froglet_env_u64(const char *name, uint64_t *out) {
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

static const FrogletProfile *froglet_profile_named(const char *name) {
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

static uint64_t froglet_setting(uint64_t host, const char *environment, uint64_t profile) {
    uint64_t value = 0;
    if (host != 0)
        return host;
    if (froglet_env_u64(environment, &value))
        return value;
    return profile;
}

static FrogletSettings froglet_settings_resolve(const FrogletWorldConfig *config) {
    const char *profile_name = FROGLET_CONFIG_HAS(config, profile) && config->profile != NULL
        ? config->profile : getenv("FROGLET_DEVICE_PROFILE");
    const FrogletProfile *profile = froglet_profile_named(profile_name);
    FrogletSettings settings;
    settings.quota = froglet_setting(FROGLET_CONFIG_GET(config, quota_bytes), "FROGLET_MEMORY_QUOTA",
        profile != NULL ? profile->quota_bytes : 0);
    settings.pressure_percent = froglet_setting(FROGLET_CONFIG_GET(config, pressure_percent),
        "FROGLET_MEMORY_PRESSURE", 80);
    /* 0 when neither the host nor the environment gives one: FROGLET_CYCLE_THRESHOLD, adaptive (froglet_gc_adapt). */
    settings.gc_threshold = froglet_setting(FROGLET_CONFIG_GET(config, gc_threshold), "FROGLET_GC_THRESHOLD", 0);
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
    uint64_t pool = settings->pool_capacity == FROGLET_SETTING_OFF ? 0 : settings->pool_capacity;
    world->pool_capacity = (int32_t)(pool > INT32_MAX ? INT32_MAX : pool);
    world->fail_at = settings->fail_at == FROGLET_SETTING_OFF ? 0 : settings->fail_at;
    world->fail_one_in = settings->fail_one_in == FROGLET_SETTING_OFF ? 0 : settings->fail_one_in;
    world->random = settings->fail_seed == 0 ? 1 : settings->fail_seed;
    world->fuel_per_tick = settings->fuel_per_tick == FROGLET_SETTING_OFF ? 0 : settings->fuel_per_tick;
    world->slowdown_percent = settings->slowdown_percent == FROGLET_SETTING_OFF ? 0 : settings->slowdown_percent;
    world->gc_budget_ns = settings->gc_budget_ns == FROGLET_SETTING_OFF ? 0 : settings->gc_budget_ns;
    world->gc_idle_only = settings->gc_idle_only != 0 && settings->gc_idle_only != FROGLET_SETTING_OFF;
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
    nodes->items[nodes->count].cell = cell;
    nodes->items[nodes->count].type = type;
    nodes->count++;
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

FROGLET_RT_API FrogletWorld *froglet_world_open(const FrogletWorldConfig *config) {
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

/* Gives the world's free pages back to the system: mimalloc collects the heap and purges what it frees at once (left
 * alone, it purges only when its arena is next touched — never, in a world gone idle); glibc's malloc trims its top. */
static void froglet_release_to_system(FrogletWorld *world) {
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

static inline size_t froglet_mem_usable(void *block) {
#if defined(FROGLET_USES_MIMALLOC)
    return mi_usable_size(block);
#elif defined(FROGLET_MEM_HEADER)
    uint64_t size;
    memcpy(&size, (char *)block - 8, sizeof size);
    return (size_t)size;
#else
    return FROGLET_SYSTEM_USABLE(block);
#endif
}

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
            FrogletRecord *next = cell->header.pool_next;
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
 * inside it (scan: white), anything with a count left is reachable from outside, and so is everything it
 * reaches (scan black, which puts the counts back); the white cells are freed. A cell that cannot be on a
 * cycle is never traversed: the collector releases it the ordinary way when a white cell holding it is freed.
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

static uint8_t *froglet_state_of(void *cell, uint8_t type) {
    switch (type) {
        case FROGLET_RECORD:
        case FROGLET_ENUM:
        case FROGLET_ERROR: /* a boxed Error is a record-layout cell */
            return &((FrogletRecord *)cell)->header.collector;
        case FROGLET_LIST:
            return &((FrogletList *)cell)->collector;
        case FROGLET_OBJECT:
            return &((FrogletObject *)cell)->collector;
        case FROGLET_FUNCTION:
            return &((FrogletClosure *)cell)->collector;
        case FROGLET_MAP:
        case FROGLET_SET: /* a set is a map cell without values */
            return &((FrogletMap *)cell)->collector;
        case FROGLET_DEQUE:
            return &((FrogletDeque *)cell)->collector;
        case FROGLET_PRIORITY_QUEUE:
            return &((FrogletPriorityQueue *)cell)->collector;
        case FROGLET_SORTED_SET:
        case FROGLET_SORTED_MAP:
            return &((FrogletSortedTree *)cell)->collector;
        /* Never on a cycle — the backend refuses a persistent collection whose type could be — but a cell all the
         * same, with a colour byte of its own. */
        case FROGLET_SLOT_MAP:
            return &((FrogletSlotMap *)cell)->collector;
        case FROGLET_PERSISTENT_LIST:
            return &((FrogletPersistentList *)cell)->collector;
        case FROGLET_PERSISTENT_MAP:
            return &((FrogletPersistentMap *)cell)->collector;
        default:
            return &((FrogletCell *)cell)->collector;
    }
}

static uint8_t froglet_color(void *cell, uint8_t type) { return *froglet_state_of(cell, type) & FROGLET_COLOR_MASK; }

static void froglet_set_color(void *cell, uint8_t type, uint8_t color) {
    uint8_t *state = froglet_state_of(cell, type);
    *state = (uint8_t)((*state & ~FROGLET_COLOR_MASK) | color);
}

/*
 * Visits a cell's children. With `cyclic_only`, only the children that can be on a cycle — the ones trial
 * deletion counts; without it, the others — the ones a freed white cell still has to release normally.
 */
typedef void (*FrogletVisit)(void *context, void *cell, uint8_t type);

static void froglet_visit_value(FrogletValue value, bool cyclic_only, FrogletVisit visit, void *context) {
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
            if (keys) {
                memcpy(&part, froglet_sorted_key(node, definition, index), sizeof part);
                froglet_visit_value(part, cyclic_only, visit, context);
            }
            if (values) {
                memcpy(&part, froglet_sorted_value(node, definition, index), sizeof part);
                froglet_visit_value(part, cyclic_only, visit, context);
            }
        }
        return;
    }
    for (int32_t index = 0; index < node->count; index++) {
        if (keys && index + 1 < node->count) {
            FrogletValue separator;
            memcpy(&separator, froglet_sorted_key(node, definition, index), sizeof separator);
            froglet_visit_value(separator, cyclic_only, visit, context);
        }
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

static void froglet_visit_children(
        void *cell, uint8_t type, bool cyclic_only, FrogletVisit visit, void *context) {
    switch (type) {
        case FROGLET_RECORD:
        case FROGLET_ENUM:
        case FROGLET_ERROR: /* a boxed Error is a record-layout cell */ {
            FrogletRecord *record = (FrogletRecord *)cell;
            if (record->header.definition->slots != NULL)
                return;
            for (int32_t index = 0; index < record->header.field_count; index++)
                froglet_visit_value(record->fields[index], cyclic_only, visit, context);
            return;
        }
        case FROGLET_LIST: {
            FrogletList *list = (FrogletList *)cell;
            if (!list->definition->holds_references)
                return;
            for (int64_t index = 0; index < list->count; index++)
                froglet_visit_value(((FrogletValue *)list->items)[index], cyclic_only, visit, context);
            return;
        }
        case FROGLET_OBJECT: {
            FrogletObject *object = (FrogletObject *)cell;
            const FrogletClassDef *klass = object->klass;
            for (uint16_t index = 0; index < klass->reference_count; index++) {
                FrogletValue field;
                memcpy(&field, (char *)object + klass->reference_offsets[index], sizeof field);
                froglet_visit_value(field, cyclic_only, visit, context);
            }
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
        case FROGLET_SET: /* a set is a map cell without values: its keys are visited below */
        case FROGLET_MAP: {
            /* A live entry's key and value, when the layout counts them: Strings and values of any kind. */
            FrogletMap *map = (FrogletMap *)cell;
            const FrogletMapDef *definition = map->definition;
            bool keys = froglet_map_counted(definition->key_kind);
            bool values = froglet_map_counted(definition->value_kind);
            if (!keys && !values)
                return;
            for (int64_t slot = 0; slot < map->used; slot++) {
                if (froglet_map_entry_hash(map, slot) == 0)
                    continue;
                if (keys)
                    froglet_visit_value(*froglet_map_key_value(map, slot), cyclic_only, visit, context);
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

/* Gives a cell's memory back, nothing more: its counts have been dealt with by whoever calls this. */
static void froglet_free_cell(void *cell, uint8_t type) {
    switch (type) {
        case FROGLET_RECORD:
        case FROGLET_ENUM:
        case FROGLET_ERROR: /* a boxed Error is a record-layout cell */
            froglet_cell_give_back(cell, froglet_cell_size(((FrogletRecord *)cell)->header.definition));
            return;
        case FROGLET_LIST: {
            FrogletList *list = (FrogletList *)cell;
            if (list->items != (void *)(list + 1))
                froglet_mem_free(list->items);
            froglet_cell_give_back(list, froglet_list_block_size(list->definition, list->inline_capacity));
            return;
        }
        case FROGLET_OBJECT:
            froglet_cell_give_back(cell, ((FrogletObject *)cell)->klass->cell_size);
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
        /* A persistent collection only ever reaches here having died while listed: its nodes are gone already. */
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
        default:
            break;
    }
    switch (type) {
        case FROGLET_OBJECT: {
            FrogletObject *object = (FrogletObject *)cell;
            const FrogletClassDef *klass = object->klass;
            for (uint16_t index = 0; index < klass->reference_count; index++) {
                FrogletValue field;
                memcpy(&field, (char *)object + klass->reference_offsets[index], sizeof field);
                FrogletValue empty = froglet_null();
                memcpy((char *)object + klass->reference_offsets[index], &empty, sizeof empty);
                froglet_release_child(field);
            }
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

static void froglet_queue_dead(void *cell, uint8_t type) {
    FrogletWorld *world = froglet_world_current();
    if (world == NULL || world->releasing) {
        if (world == NULL || !froglet_nodes_push(&world->dying, cell, type))
            froglet_finish_dead(cell, type);
        return;
    }
    world->releasing = true;
    froglet_finish_dead(cell, type);
    while (world->dying.count > 0) {
        FrogletNode node = world->dying.items[--world->dying.count];
        froglet_finish_dead(node.cell, node.type);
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
        case FROGLET_RECORD:
        case FROGLET_ENUM:
        case FROGLET_ERROR: /* a boxed Error is a record-layout cell */
            froglet_queue_dead(value.payload.reference, value.kind);
            return;
        case FROGLET_STRING:
        case FROGLET_MAP:
            froglet_release_text_or_map(value);
            return;
        default:
            if (FROGLET_IS_COLLECTION_KIND(value.kind))
                froglet_release_collection(value);
            return;
    }
}

FROGLET_RT_API void froglet_cell_dead(FrogletCell *cell) {
    froglet_queue_dead(cell, FROGLET_CAPTURE_CELL);
}

/* ---- the root buffer ------------------------------------------------------------------------------------ */

static uint64_t froglet_collect_some(FrogletWorld *world, size_t limit);

/* How far the adaptive threshold may rise above the world's own: 4096 roots become at most 262 144, 4 MB of buffer. */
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
 * The threshold also follows the walk: a collection that walked W cells lets at least W / 2 candidates in before
 * the next, whatever it freed, so the walks cost at most two cells per candidate and a program with a large live
 * heap stays linear (FletVm running the self-hosted compiler over 1 200 functions: 87 s at the fixed ceiling of
 * 262 144 roots, 28 s now). The buffer that takes them is at most 8 bytes per cell walked.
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
    /* Whatever it freed, the next collection waits for half as many candidates as this one walked cells. */
    if (world->gc_last_walked / 2u > live)
        live = world->gc_last_walked / 2u;
    world->gc_threshold_live = live;
    froglet_gc_threshold_now = live;
}

FROGLET_RT_API void froglet_cycle_candidate(void *cell, uint8_t type) {
    uint8_t *state = froglet_state_of(cell, type);
    if ((*state & FROGLET_COLOR_MASK) == FROGLET_PURPLE)
        return;
    if (*state & FROGLET_BUFFERED) {
        *state = FROGLET_BUFFERED | FROGLET_PURPLE;
        return;
    }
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
    if (world->roots.count >= froglet_gc_threshold_now && !world->collecting && !world->releasing) {
        size_t offered = world->roots.count;
        froglet_gc_adapt(world, offered, froglet_collect_some(world, SIZE_MAX));
    }
}

/* ---- trial deletion --------------------------------------------------------------------------------------
 * Every pass walks with the world's marking stack. When the system refuses it more room, the cell that did not
 * fit is processed at once by recursion instead: same result, deeper C stack, no failure. */

typedef struct FrogletPass {
    FrogletWorld *world;
    /* Cells scan turned white: an upper bound on the garbage, whose room is reserved before anything is freed. */
    size_t whites;
    /* Cells mark gray reached: the size of the walk, read by froglet_gc_adapt. */
    size_t grays;
} FrogletPass;

static FrogletNode froglet_pop(FrogletNodes *nodes) { return nodes->items[--nodes->count]; }

/* Mark gray: every count from inside the subgraph is subtracted, once per edge. */
static void froglet_gray_child(void *context, void *cell, uint8_t type) {
    FrogletPass *pass = (FrogletPass *)context;
    (*froglet_count_of(cell))--;
    if (froglet_color(cell, type) != FROGLET_GRAY) {
        froglet_set_color(cell, type, FROGLET_GRAY);
        pass->grays++;
        if (!froglet_nodes_push(&pass->world->work, cell, type))
            froglet_visit_children(cell, type, true, froglet_gray_child, pass);
    }
}

static void froglet_mark_gray(FrogletPass *pass, void *cell, uint8_t type) {
    if (froglet_color(cell, type) == FROGLET_GRAY)
        return;
    froglet_set_color(cell, type, FROGLET_GRAY);
    pass->grays++;
    FrogletNodes *work = &pass->world->work;
    size_t base = work->count;
    if (!froglet_nodes_push(work, cell, type)) {
        froglet_visit_children(cell, type, true, froglet_gray_child, pass);
        return;
    }
    while (work->count > base) {
        FrogletNode node = froglet_pop(work);
        froglet_visit_children(node.cell, node.type, true, froglet_gray_child, pass);
    }
}

/* Scan black: a cell still counted from outside, and everything it reaches, gets its counts back. */
static void froglet_black_child(void *context, void *cell, uint8_t type) {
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
    FrogletNodes *work = &pass->world->work;
    size_t base = work->count;
    if (!froglet_nodes_push(work, cell, type)) {
        froglet_visit_children(cell, type, true, froglet_black_child, pass);
        return;
    }
    while (work->count > base) {
        FrogletNode node = froglet_pop(work);
        froglet_visit_children(node.cell, node.type, true, froglet_black_child, pass);
    }
}

/* Scan: gray cells with a count left are live; the rest turn white, and so may what they reach. */
static void froglet_scan_one(FrogletPass *pass, void *cell, uint8_t type);

static void froglet_scan_child(void *context, void *cell, uint8_t type) {
    FrogletPass *pass = (FrogletPass *)context;
    if (!froglet_nodes_push(&pass->world->work, cell, type))
        froglet_scan_one(pass, cell, type);
}

static void froglet_scan_one(FrogletPass *pass, void *cell, uint8_t type) {
    if (froglet_color(cell, type) != FROGLET_GRAY)
        return;
    if (*froglet_count_of(cell) > 0) {
        froglet_scan_black(pass, cell, type);
        return;
    }
    froglet_set_color(cell, type, FROGLET_WHITE);
    pass->whites++;
    froglet_visit_children(cell, type, true, froglet_scan_child, pass);
}

static void froglet_scan(FrogletPass *pass, void *cell, uint8_t type) {
    FrogletNodes *work = &pass->world->work;
    size_t base = work->count;
    if (!froglet_nodes_push(work, cell, type)) {
        froglet_scan_one(pass, cell, type);
        return;
    }
    while (work->count > base) {
        FrogletNode node = froglet_pop(work);
        froglet_scan_one(pass, node.cell, node.type);
    }
}

/* Collect white: every white cell not in the buffer is garbage held only from inside the cycle. Its room in the
 * garbage list was reserved before this runs, so the push below cannot fail. */
static void froglet_white_one(FrogletPass *pass, void *cell, uint8_t type);

static void froglet_white_child(void *context, void *cell, uint8_t type) {
    FrogletPass *pass = (FrogletPass *)context;
    if (!froglet_nodes_push(&pass->world->work, cell, type))
        froglet_white_one(pass, cell, type);
}

static void froglet_white_one(FrogletPass *pass, void *cell, uint8_t type) {
    uint8_t *state = froglet_state_of(cell, type);
    if ((*state & FROGLET_COLOR_MASK) != FROGLET_WHITE || (*state & FROGLET_BUFFERED))
        return;
    *state = FROGLET_BLACK;
    FrogletNodes *garbage = &pass->world->garbage;
    garbage->items[garbage->count].cell = cell;
    garbage->items[garbage->count].type = type;
    garbage->count++;
    froglet_visit_children(cell, type, true, froglet_white_child, pass);
}

static void froglet_collect_white(FrogletPass *pass, void *cell, uint8_t type) {
    FrogletNodes *work = &pass->world->work;
    size_t base = work->count;
    if (!froglet_nodes_push(work, cell, type)) {
        froglet_white_one(pass, cell, type);
        return;
    }
    while (work->count > base) {
        FrogletNode node = froglet_pop(work);
        froglet_white_one(pass, node.cell, node.type);
    }
}

/* A freed white cell still holds counts on its acyclic children, which trial deletion never touched. */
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

    FrogletPass pass = { world, 0, 0 };
    uint64_t freed = 0;

    /* Mark roots: a purple root with a count is traced; anything else leaves the buffer, and a black one
     * whose count reached zero meanwhile — released while listed — is freed now. */
    size_t traced = 0;
    for (size_t index = 0; index < roots.count; index++) {
        FrogletNode root = roots.items[index];
        uint8_t *state = froglet_state_of(root.cell, root.type);
        if ((*state & FROGLET_COLOR_MASK) == FROGLET_PURPLE && *froglet_count_of(root.cell) > 0) {
            froglet_mark_gray(&pass, root.cell, root.type);
            roots.items[traced++] = root;
            continue;
        }
        *state &= (uint8_t)~FROGLET_BUFFERED;
        if ((*state & FROGLET_COLOR_MASK) == FROGLET_BLACK && *froglet_count_of(root.cell) == 0) {
            froglet_free_cell(root.cell, root.type);
            freed++;
        }
    }
    roots.count = traced;

    for (size_t index = 0; index < roots.count; index++)
        froglet_scan(&pass, roots.items[index].cell, roots.items[index].type);

    /* Room for every white cell before anything is freed. When the system refuses it, the collection is given up
     * cleanly: scan black from each white root restores every count trial deletion took, and the roots leave the
     * buffer (counted as dropped). Nothing was freed yet, so nothing is lost but this pass's work. */
    if (!froglet_nodes_reserve(world, &world->garbage, pass.whites)) {
        for (size_t index = 0; index < roots.count; index++) {
            FrogletNode root = roots.items[index];
            *froglet_state_of(root.cell, root.type) &= (uint8_t)~FROGLET_BUFFERED;
            if (froglet_color(root.cell, root.type) == FROGLET_WHITE)
                froglet_scan_black(&pass, root.cell, root.type);
            world->candidates_dropped++;
        }
        for (size_t index = 0; index < kept; index++) {
            FrogletNode root = world->roots.items[index];
            if (froglet_color(root.cell, root.type) == FROGLET_WHITE)
                froglet_scan_black(&pass, root.cell, root.type);
        }
        goto finished;
    }

    for (size_t index = 0; index < roots.count; index++) {
        FrogletNode root = roots.items[index];
        *froglet_state_of(root.cell, root.type) &= (uint8_t)~FROGLET_BUFFERED;
        froglet_collect_white(&pass, root.cell, root.type);
    }
    /* A slice: a waiting candidate this pass found white is garbage like the rest — it is only held from inside
     * what is being freed — so it is collected now and leaves the buffer; left there white, its next turn would
     * drop it with its counts still lowered. */
    if (kept != 0) {
        size_t still = 0;
        for (size_t index = 0; index < kept; index++) {
            FrogletNode root = world->roots.items[index];
            uint8_t *state = froglet_state_of(root.cell, root.type);
            if ((*state & FROGLET_COLOR_MASK) == FROGLET_WHITE) {
                *state &= (uint8_t)~FROGLET_BUFFERED;
                froglet_collect_white(&pass, root.cell, root.type);
                continue;
            }
            world->roots.items[still++] = root;
        }
        world->roots.count = still;
        froglet_cycle_root_count = still;
    }

    /* Each garbage cell lets go of its acyclic children the ordinary way, then its memory goes back. The
     * cyclic children need nothing: they are garbage too, or live cells whose count already lost this edge. */
    world->releasing = true;
    for (size_t index = 0; index < world->garbage.count; index++) {
        FrogletNode node = world->garbage.items[index];
        froglet_visit_children(node.cell, node.type, false, froglet_release_acyclic, NULL);
    }
    while (world->dying.count > 0) {
        FrogletNode node = froglet_pop(&world->dying);
        froglet_finish_dead(node.cell, node.type);
    }
    world->releasing = false;
    for (size_t index = 0; index < world->garbage.count; index++)
        froglet_free_cell(world->garbage.items[index].cell, world->garbage.items[index].type);
    freed += world->garbage.count;
    world->cycle_cells_freed += world->garbage.count;
    world->garbage.count = 0;

finished:
    world->gc_last_walked = pass.grays;
    roots.count = 0;
    world->spare = roots;
    world->work.count = 0;
    froglet_nodes_trim(world, &world->work, FROGLET_GC_RESERVE_ENTRIES);
    froglet_nodes_trim(world, &world->garbage, FROGLET_GC_RESERVE_ENTRIES / 4u);
    froglet_nodes_trim(world, &world->dying, FROGLET_GC_RESERVE_ENTRIES / 4u);
    froglet_nodes_trim(world, &world->spare, FROGLET_GC_RESERVE_ENTRIES);
    froglet_cycle_root_count = world->roots.count;
    FROGLET_TRACE_COLLECTION_END();
    world->collecting = false;
    return freed;
}

FROGLET_RT_API void froglet_collect_cycles(void) {
    froglet_collect_some(froglet_world_now, SIZE_MAX);
}

FROGLET_RT_API uint64_t froglet_gc_collect(void) {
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

FROGLET_RT_API int64_t froglet_memory_collect(void) {
    FrogletWorld *world = froglet_world_current();
    uint64_t freed = froglet_collect_some(world, SIZE_MAX);
    return freed > INT64_MAX ? INT64_MAX : (int64_t)freed;
}

FROGLET_RT_API int64_t froglet_memory_collect_for(int64_t microseconds) {
    if (froglet_world_current() == NULL)
        return 0;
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
    const FrogletRecordDef *variant = froglet_as_record(value)->header.definition;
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
    (uint16_t)offsetof(FrogletFuture, result), (uint16_t)offsetof(FrogletFuture, waiting)
};
static const uint16_t froglet_future_link_references[] = {
    (uint16_t)offsetof(FrogletFutureLink, callback), (uint16_t)offsetof(FrogletFutureLink, next)
};

/* Cyclic both: a continuation's closure can capture the Future it waits for. */
FROGLET_RT_API const FrogletClassDef froglet_future_class = {
    "Future", (uint16_t)sizeof(FrogletFuture), 2, true, froglet_future_references, NULL, NULL, NULL, 0, 0, NULL, NULL, 0
};
FROGLET_RT_API const FrogletClassDef froglet_future_link_class = {
    "FutureContinuation", (uint16_t)sizeof(FrogletFutureLink), 2, true, froglet_future_link_references, NULL, NULL,
    NULL, 0, 0, NULL, NULL, 0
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
/* FLET2032's text, kept where a status can point at it. */
static FROGLET_RT_TLS char froglet_unobserved_message[512];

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
        (froglet_as_record(value)->header.definition == &froglet_result_variants[froglet_result_ok] ||
            froglet_as_record(value)->header.definition == &froglet_result_variants[froglet_result_err]);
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

FROGLET_RT_API FrogletValue froglet_future_new(FrogletStatus *status) {
    FrogletValue value = froglet_object_new(&froglet_future_class, status);
    if (froglet_failed(status))
        return froglet_null();
    FrogletFuture *future = froglet_as_future(value);
    future->last = NULL;
    future->identity = froglet_next_future_identity++;
    future->completed = false;
    future->observed = false;
    future->timer = false;
    return value;
}

/* Completes a pending Future and posts what waited for it, in the order it was attached. */
static void froglet_future_settle_with(FrogletValue value, FrogletValue result, FrogletStatus *status) {
    FrogletFuture *future = froglet_as_future(value);
    future->completed = true;
    future->timer = false;
    future->result = froglet_retain(result);
    if (froglet_as_record(result)->header.definition == &froglet_result_variants[froglet_result_err]) {
        if (froglet_failed_count == froglet_failed_capacity) {
            size_t capacity = froglet_failed_capacity == 0 ? 8 : froglet_failed_capacity * 2;
            FrogletValue *grown = (FrogletValue *)realloc(froglet_failed_futures, capacity * sizeof *grown);
            if (grown != NULL) {
                froglet_failed_futures = grown;
                froglet_failed_capacity = capacity;
            }
        }
        if (froglet_failed_count < froglet_failed_capacity)
            froglet_failed_futures[froglet_failed_count++] = froglet_retain(value);
    }
    FrogletValue chain = future->waiting;
    future->waiting = froglet_null();
    future->last = NULL;
    for (FrogletValue link = chain; link.kind == FROGLET_OBJECT;
         link = ((FrogletFutureLink *)link.payload.reference)->next) {
        FrogletFutureLink *cell = (FrogletFutureLink *)link.payload.reference;
        if (!froglet_post(froglet_retain(cell->callback), froglet_retain(result), status))
            break;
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
        froglet_fail(status, "FLET2031", "This Future is already complete; its completer can complete it only once.");
        return;
    }
    if (!froglet_is_result_value(result)) {
        froglet_fail(status, "FLET2033", "A Future is completed with a Result.");
        return;
    }
    froglet_future_settle_with(future, result, status);
}

FROGLET_RT_API void froglet_future_then(FrogletValue value, FrogletValue callback, FrogletStatus *status) {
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
    if (future->completed) {
        froglet_post(froglet_retain(callback), froglet_retain(future->result), status);
        return;
    }
    FrogletValue link = froglet_object_new(&froglet_future_link_class, status);
    if (froglet_failed(status))
        return;
    FrogletFutureLink *cell = (FrogletFutureLink *)link.payload.reference;
    cell->callback = froglet_retain(callback);
    if (future->last == NULL)
        future->waiting = link;
    else
        future->last->next = link;
    future->last = cell;
}

static void froglet_timer_remove(size_t index) {
    FrogletValue future = froglet_timers[index].future;
    froglet_timers[index] = froglet_timers[--froglet_timer_count];
    froglet_release(&future);
}

FROGLET_RT_API bool froglet_future_cancel(FrogletValue value, FrogletStatus *status) {
    (void)status;
    if (!froglet_is_future(value) || !froglet_as_future(value)->timer)
        return false;
    froglet_as_future(value)->timer = false;
    for (size_t index = 0; index < froglet_timer_count; index++) {
        if (froglet_timers[index].future.payload.reference == value.payload.reference) {
            froglet_timer_remove(index);
            break;
        }
    }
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
    froglet_as_future(future)->timer = true;
    FrogletTimer *timer = &froglet_timers[froglet_timer_count++];
    timer->deadline = froglet_clock_now() + seconds;
    timer->sequence = froglet_next_timer_sequence++;
    timer->future = froglet_retain(future);
    return future;
}

/* The earliest timer, by deadline then by creation; -1 when none waits. */
static ptrdiff_t froglet_timer_next(void) {
    ptrdiff_t best = -1;
    for (size_t index = 0; index < froglet_timer_count; index++) {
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
        if (froglet_failed(&status) && !froglet_has_continuation_failure) {
            froglet_has_continuation_failure = true;
            froglet_continuation_failure = status;
        }
        froglet_release(&posted.callback);
        froglet_release(&posted.result);
    }
}

FROGLET_RT_API double froglet_futures_run(void) {
    for (;;) {
        froglet_run_posted();
        /* As the virtual machine's drain: once a continuation failed, no timer is waited for. */
        if (froglet_has_continuation_failure)
            return -1.0;
        ptrdiff_t next = froglet_timer_next();
        if (next < 0)
            return -1.0;
        double now = froglet_clock_now();
        if (froglet_timers[next].deadline > now)
            return froglet_timers[next].deadline - now;
        /* Every timer due by now, in order, each posting what waits for it. */
        while ((next = froglet_timer_next()) >= 0 && froglet_timers[next].deadline <= now) {
            FrogletValue future = froglet_retain(froglet_timers[next].future);
            froglet_timer_remove((size_t)next);
            FrogletStatus status = FROGLET_OK;
            FrogletValue ok = froglet_enum_new(&froglet_result_variants[froglet_result_ok], &status);
            if (!froglet_failed(&status) && froglet_record_init_field(ok, 0, froglet_null(), &status))
                froglet_future_settle_with(future, ok, &status);
            if (froglet_failed(&status) && !froglet_has_continuation_failure) {
                froglet_has_continuation_failure = true;
                froglet_continuation_failure = status;
            }
            froglet_release(&ok);
            froglet_release(&future);
        }
    }
}

static void froglet_failed_futures_clear(void) {
    for (size_t index = 0; index < froglet_failed_count; index++)
        froglet_release(&froglet_failed_futures[index]);
    froglet_failed_count = 0;
}

FROGLET_RT_API bool froglet_futures_take_failure(FrogletStatus *status) {
    if (froglet_has_continuation_failure) {
        froglet_has_continuation_failure = false;
        *status = froglet_continuation_failure;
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
        found = true;
    }
    froglet_failed_futures_clear();
    return found;
}

/* Waits the seconds a timer still needs: the program's own thread has nothing else to do. */
static void froglet_futures_wait(double seconds) {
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

FROGLET_RT_API void froglet_futures_settle(FrogletStatus *status) {
    for (;;) {
        double wait = froglet_futures_run();
        if (wait < 0.0)
            break;
        if (wait > 0.0)
            froglet_futures_wait(wait);
    }
    froglet_futures_take_failure(status);
    froglet_futures_release();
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
