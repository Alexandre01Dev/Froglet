/* Included only by the diagnostic executable. The regular runtime has no callbacks or clocks.
 * One main-thread event stream is shared by the recorder and up to 16 optional libraries. */
#include <inttypes.h>
#include <time.h>
#ifndef _WIN32
#include <sys/resource.h>
#endif

typedef int (*FletProfileStart)(const char *, const char *, int, int);
typedef void (*FletProfileEvent)(uint32_t, const char *, uint64_t);
typedef int (*FletProfileStop)(int);
typedef struct {
    const char *name;
    void *handle;
    FletProfileStart start;
    FletProfileEvent enter, leave;
    FletProfileStop stop;
} FletObserver;

typedef struct {
    const char *name;
    uint64_t calls, total, self, maximum;
} FletProfileRow;

typedef struct {
    uint32_t id;
    uint64_t since, child;
} FletProfileFrame;

static struct {
    FletObserver observers[16];
    int count, started;
    const char *output;
    uint64_t compile_us, threshold_ns, origin;
    FletProfileRow *rows;
    FletProfileFrame *stack;
    size_t capacity, room, depth;
    bool broken;
} flet_diag;

static _Thread_local bool flet_diag_enabled;

static uint64_t flet_diag_clock(void) {
#ifdef _WIN32
    LARGE_INTEGER ticks, rate;
    QueryPerformanceCounter(&ticks);
    QueryPerformanceFrequency(&rate);
    return (uint64_t)(ticks.QuadPart / rate.QuadPart) * 1000000000 +
           (uint64_t)(ticks.QuadPart % rate.QuadPart) * 1000000000 / rate.QuadPart;
#else
    struct timespec t;
#ifdef __APPLE__
    clock_gettime(CLOCK_UPTIME_RAW, &t);
#else
    clock_gettime(CLOCK_MONOTONIC, &t);
#endif
    return (uint64_t)t.tv_sec * 1000000000 + t.tv_nsec;
#endif
}

static uint64_t flet_diag_rss(void) {
#ifdef _WIN32
    /* Loaded on demand to avoid adding a library to the link for normal programs. */
    typedef struct {
        DWORD size, faults;
        SIZE_T peak, current, page_peak, page, nonpage_peak, nonpage, usage, usage_peak;
    } FletProcessCounters;
    typedef BOOL (WINAPI *ReadCounters)(HANDLE, FletProcessCounters *, DWORD);
    ReadCounters readStats = (ReadCounters)GetProcAddress(GetModuleHandleW(L"kernel32.dll"), "K32GetProcessMemoryInfo");
    FletProcessCounters stats = {0};
    stats.size = sizeof stats;
    return readStats && readStats(GetCurrentProcess(), &stats, sizeof stats) ? stats.peak : 0;
#else
    struct rusage usage;
    if (getrusage(RUSAGE_SELF, &usage)) return 0;
#ifdef __APPLE__
    return (uint64_t)usage.ru_maxrss;
#else
    return (uint64_t)usage.ru_maxrss * 1024;
#endif
#endif
}

static void flet_diag_quote(FILE *out, const char *s) {
    fputc('"', out);
    for (const unsigned char *p = (const unsigned char *)s; *p; ++p) {
        if (*p < 32) fprintf(out, "\\u%04x", (unsigned)*p);
        else {
            if (*p == '"' || *p == '\\') fputc('\\', out);
            fputc(*p, out);
        }
    }
    fputc('"', out);
}

static bool flet_diag_load(FletObserver *p, const char *dir) {
#ifdef _WIN32
    return false;
#else
    char path[8192];
#ifdef __APPLE__
    const char *file = "libprofiler.dylib";
#else
    const char *file = "libprofiler.so";
#endif
    int n = snprintf(path, sizeof path, "%s/%s", dir, file);
    if (*dir != '/' || n < 0 || (size_t)n >= sizeof path) return false;
    p->handle = dlopen(path, RTLD_NOW | RTLD_LOCAL);
    if (!p->handle) { fprintf(stderr, "profiler %s: %s\n", p->name, dlerror()); return false; }
    p->start = (FletProfileStart)dlsym(p->handle, "frog_profiler_start_v1");
    p->enter = (FletProfileEvent)dlsym(p->handle, "frog_profiler_enter_v1");
    p->leave = (FletProfileEvent)dlsym(p->handle, "frog_profiler_leave_v1");
    p->stop = (FletProfileStop)dlsym(p->handle, "frog_profiler_stop_v1");
    if (p->start && p->enter && p->leave && p->stop) return true;
    fprintf(stderr, "Missing profiler ABI v1 callbacks in %s\n", path);
    return false;
#endif
}

static bool flet_diag_stop(int status) {
    bool ok = true;
    while (flet_diag.started > 0) {
        FletObserver *p = &flet_diag.observers[--flet_diag.started];
        if (p->stop(status)) {
            fprintf(stderr, "Failed to finish profiler %s\n", p->name);
            ok = false;
        }
    }
    /* Leave the libraries mapped until the child exits. A provider can own thread-local destructors. */
    return ok;
}

static bool flet_profile_begin(int *argc, char **argv) {
    if (*argc < 8 || strcmp(argv[1], "--frog-diagnose-v1") != 0) {
        fprintf(stderr, "Run this measurement with frog diagnose.\n");
        return false;
    }
    flet_diag.output = argv[2];
    flet_diag.compile_us = strtoull(argv[3], NULL, 10);
    flet_diag.threshold_ns = strtoull(argv[4], NULL, 10) * 1000000;
    int seconds = atoi(argv[5]), frames = atoi(argv[6]);
    int count = atoi(argv[7]);
    if (count < 0 || count > 16 || *argc < 8 + count * 2) return false;
    flet_diag.count = count;
    for (int i = 0; i < count; ++i) {
        FletObserver *p = &flet_diag.observers[i];
        p->name = argv[8 + 2 * i];
        if (!*p->name || strspn(p->name, "abcdefghijklmnopqrstuvwxyz_0123456789") != strlen(p->name) ||
            !flet_diag_load(p, argv[9 + 2 * i])) return false;
    }
    for (int i = 0; i < count; ++i) {
        FletObserver *p = &flet_diag.observers[i];
        char folder[8192];
        int n = snprintf(folder, sizeof folder, "%s/%s", flet_diag.output, p->name);
        if (n < 0 || (size_t)n >= sizeof folder || p->start(argv[9 + 2 * i], folder, seconds, frames)) {
            fprintf(stderr, "Failed to start profiler %s\n", p->name);
            flet_diag_stop(1);
            return false;
        }
        ++flet_diag.started;
    }
    /* The user's program sees precisely the arguments following --. */
    *argc -= 7 + 2 * count;
    memmove(argv + 1, argv + 8 + 2 * count, (size_t)*argc * sizeof *argv);
    flet_diag.origin = flet_diag_clock();
    flet_diag_enabled = true;
    return true;
}

/* Store IDs on the recursion stack, never pointers into the growing table. */
void fletllvm_profile_enter(uint32_t id, const char *name) {
    if (!flet_diag_enabled || flet_diag.broken) return;
    if (id >= flet_diag.capacity) {
        size_t rows = (size_t)id + 128;
        FletProfileRow *grown = realloc(flet_diag.rows, rows * sizeof *grown);
        if (!grown) { flet_diag.broken = true; return; }
        memset(grown + flet_diag.capacity, 0, (rows - flet_diag.capacity) * sizeof *grown);
        flet_diag.rows = grown;
        flet_diag.capacity = rows;
    }
    if (flet_diag.depth == flet_diag.room) {
        size_t size = flet_diag.room ? flet_diag.room * 2 : 128;
        FletProfileFrame *grown = realloc(flet_diag.stack, size * sizeof *grown);
        if (!grown) { flet_diag.broken = true; return; }
        flet_diag.stack = grown;
        flet_diag.room = size;
    }
    flet_diag.rows[id].name = name;
    uint64_t ns = flet_diag_clock() - flet_diag.origin;
    flet_diag.stack[flet_diag.depth++] = (FletProfileFrame){ id, ns, 0 };
    for (int i = 0; i < flet_diag.count; ++i) flet_diag.observers[i].enter(id, name, ns);
}

void fletllvm_profile_leave(void) {
    if (!flet_diag_enabled || flet_diag.broken) return;
    if (!flet_diag.depth) { flet_diag.broken = true; return; }
    uint64_t ns = flet_diag_clock() - flet_diag.origin;
    FletProfileFrame f = flet_diag.stack[--flet_diag.depth];
    FletProfileRow *r = &flet_diag.rows[f.id];
    uint64_t elapsed = ns - f.since;
    r->calls++;
    r->total += elapsed;
    r->self += elapsed - f.child;
    if (elapsed > r->maximum) r->maximum = elapsed;
    if (flet_diag.depth) flet_diag.stack[flet_diag.depth - 1].child += elapsed;
    for (int i = flet_diag.count - 1; i >= 0; --i) flet_diag.observers[i].leave(f.id, r->name, ns);
}

static bool flet_profile_end(int status) {
    uint64_t us = (flet_diag_clock() - flet_diag.origin + 999) / 1000;
    flet_diag_enabled = false;
    FrogletMemoryStats stats = {0};
    stats.size = sizeof stats;
    bool stats_ok = froglet_world_stats(froglet_world_current(), &stats);
    uint64_t rss = flet_diag_rss();
    bool success = flet_diag_stop(status);
    if (flet_diag.depth || flet_diag.broken || !stats_ok) {
        fprintf(stderr, "Incomplete native profiling data (open calls: %zu, memory available: %d).\n",
                flet_diag.depth, (int)stats_ok);
        return false;
    }
    char path[8192];
    int n = snprintf(path, sizeof path, "%s/profile.json", flet_diag.output);
    if (n < 0 || (size_t)n >= sizeof path) return false;
    FILE *out = fopen(path, "wx");
    if (!out) { perror("Cannot create profile.json"); return false; }
    fprintf(out, "{\n  \"schema\":\"frog-profile/1\",\"thread\":\"main\",\"exitCode\":%d,"
            "\"observersOk\":%s,\n  \"compileUs\":%" PRIu64 ",\"executionUs\":%" PRIu64
            ",\"peakRssBytes\":%" PRIu64 ",\"peakHeapBytes\":%" PRIu64 ",\"allocations\":%" PRIu64
            ",\"collections\":%" PRIu64 ",\"slowThresholdNs\":%" PRIu64 ",\n  \"profilers\":[",
            status, success ? "true" : "false", flet_diag.compile_us, us, rss, (uint64_t)stats.peak_bytes,
            (uint64_t)stats.allocations, (uint64_t)stats.collections, flet_diag.threshold_ns);
    for (int i = 0; i < flet_diag.count; ++i) {
        if (i) fputc(',', out);
        flet_diag_quote(out, flet_diag.observers[i].name);
    }
    fputs("],\n  \"functions\":[", out);
    bool next = false;
    FletProfileRow *hot = NULL;
    for (size_t id = 0; id < flet_diag.capacity; ++id) {
        FletProfileRow *r = &flet_diag.rows[id];
        if (!r->calls) continue;
        if (!hot || r->self > hot->self) hot = r;
        if (next) fputc(',', out);
        next = true;
        fprintf(out, "\n    {\"id\":%zu,\"name\":", id);
        flet_diag_quote(out, r->name);
        bool slow = r->maximum >= flet_diag.threshold_ns;
        fprintf(out, ",\"calls\":%" PRIu64 ",\"totalNs\":%" PRIu64 ",\"selfNs\":%" PRIu64
                ",\"maxNs\":%" PRIu64 ",\"slow\":%s}", r->calls, r->total, r->self, r->maximum,
                slow ? "true" : "false");
        if (slow) fprintf(stderr, "Slow call: %s (%.3f ms maximum)\n", r->name, r->maximum / 1e6);
    }
    fputs("\n  ]\n}\n", out);
    bool written = !ferror(out);
    if (fclose(out) || !written) { perror("Cannot write profile.json"); return false; }
    fprintf(stderr, "Compile: %.3f ms | Run: %.3f ms | Peak RSS: %" PRIu64
            " B | Peak Froglet heap: %" PRIu64 " B | Allocations: %" PRIu64 "\n",
            flet_diag.compile_us / 1000.0, us / 1000.0, rss, (uint64_t)stats.peak_bytes, (uint64_t)stats.allocations);
    if (hot) fprintf(stderr, "Highest self time: %s (%.3f ms, %" PRIu64 " calls)\n",
                     hot->name, hot->self / 1e6, hot->calls);
    free(flet_diag.stack);
    free(flet_diag.rows);
    return success;
}
