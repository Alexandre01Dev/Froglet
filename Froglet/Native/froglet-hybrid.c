/*
 * The runtime of Froglet's hybrid mode (froglet-hybrid.h, Docs/froglet/hybrid.md).
 *
 * Each hooked function goes through four phases, all decided here:
 *
 *   observe  its first calls run the C, timed, and their arguments are kept. A function whose C takes less than
 *            FROGLET_HYBRID_MIN_NS stays native for good: a JIT call costs a few tens of nanoseconds more than a C
 *            call, which only pays on functions that do some work.
 *   compile  the JIT program is compiled (fletvm_jit_compile, microseconds), specialised when an Int or Bool argument
 *            was the same on every observed call: the function's loads of that parameter become constants, which the
 *            JIT folds (a division by it becomes a multiplication, a comparison with it an immediate).
 *   trial    the next calls alternate JIT code and C, each timed; the JIT keeps the function only when its fastest call
 *            beats the C's fastest by FROGLET_HYBRID_MARGIN percent.
 *   settled  native (the counter alone remains, set to INT32_MAX) or JIT (the counter is reset on every call).
 *
 * A JIT call runs only while its guards hold (the specialised arguments); one that does not, or one that fails (an
 * overflow, a division by zero: the JIT leaves through its bail stub before any effect, its functions have none), runs
 * the C instead, which reports the error as it always does. Too many misses and the function goes back to the C, then
 * to a new observation without specialising (deoptimisation).
 *
 * FROGLET_HYBRID=off|on|jit, FROGLET_HYBRID_VERBOSE=1 (a line per decision on stderr), FROGLET_HYBRID_PROFILE=<file>
 * (the profile, at exit), FROGLET_HYBRID_OBSERVE, FROGLET_HYBRID_TRIAL, FROGLET_HYBRID_MIN_NS, FROGLET_HYBRID_MARGIN.
 * A program built with FROGLET_HYBRID_NO_JIT (a platform without writable-then-executable memory, iOS) keeps the
 * hooks and the swap API, never the JIT.
 */
#if defined(_WIN32) && !defined(_CRT_SECURE_NO_WARNINGS)
#define _CRT_SECURE_NO_WARNINGS
#endif
#if !defined(_WIN32) && !defined(_POSIX_C_SOURCE)
#define _POSIX_C_SOURCE 200809L
#endif
#include "froglet-hybrid.h"

#include <limits.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#if defined(_WIN32)
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#else
#include <time.h>
#include <unistd.h>
#endif
#if defined(__x86_64__) || defined(_M_X64)
#include <x86intrin.h>
#define HY_TSC 1
#endif

#if !defined(FROGLET_HYBRID_NO_JIT)
int64_t fletvm_jit_version(void);
void *fletvm_jit_compile(const int64_t *program, int64_t length, const double *floats, int64_t float_count);
int64_t fletvm_jit_has(void *handle, int64_t id);
int64_t fletvm_jit_call(void *handle, int64_t id, int64_t *ints, double *floats);
int64_t fletvm_jit_set_exact_ints(int64_t on);
#endif

enum { PH_OBSERVE, PH_TRIAL, PH_JIT, PH_NATIVE, PH_SWAPPED };
#define MAX_SAMPLES 16

typedef struct HyFunction {
    int phase;
    int observed;
    int no_specialize;
    uint32_t const_mask;           /* parameters equal on every observed call */
    int64_t const_value[FROGLET_HYBRID_MAX_PARAMS];
    uint64_t native_best, jit_best; /* fastest call seen, in ticks */
    int native_samples, jit_samples;
    void *unit;                     /* the JIT unit serving it (shared or its own) */
    uint32_t guard_mask;            /* the constants its unit was specialised on */
    int64_t guard_value[FROGLET_HYBRID_MAX_PARAMS];
    int64_t jit_calls, native_calls, misses, bails, deopts;
    FrogletHybridImpl impl;
    void *context;
} HyFunction;

typedef struct HyModule {
    FrogletHybridModule *module;
    HyFunction *fns;
    void *shared_unit;
    int shared_tried;
    const int64_t *program;
    int64_t program_length;
    const double *floats;
    int64_t float_count;
    int32_t record_width;
    struct HyModule *next;
} HyModule;

static HyModule *modules;
static int mode = -1;
static int verbose;
static int observe_calls = 3;
static int trial_calls = 3;
static double min_ns = 2000.0;
static int margin_percent = 3;
static double ns_per_tick;
static const char *profile_path;
static volatile long lock_word;

static void lock(void) {
#if defined(_WIN32)
    while (InterlockedExchange(&lock_word, 1) != 0)
        YieldProcessor();
#else
    while (__atomic_exchange_n(&lock_word, 1, __ATOMIC_ACQUIRE) != 0)
        ;
#endif
}

static void unlock(void) {
#if defined(_WIN32)
    InterlockedExchange(&lock_word, 0);
#else
    __atomic_store_n(&lock_word, 0, __ATOMIC_RELEASE);
#endif
}

static uint64_t nanos_now(void) {
#if defined(_WIN32)
    LARGE_INTEGER count, frequency;
    QueryPerformanceCounter(&count);
    QueryPerformanceFrequency(&frequency);
    return (uint64_t)((double)count.QuadPart * 1e9 / (double)frequency.QuadPart);
#else
    struct timespec now;
    clock_gettime(CLOCK_MONOTONIC, &now);
    return (uint64_t)now.tv_sec * 1000000000u + (uint64_t)now.tv_nsec;
#endif
}

static inline uint64_t ticks(void) {
#if defined(HY_TSC)
    return __rdtsc();
#else
    return nanos_now();
#endif
}

/* Nanoseconds per tick: the time-stamp counter against the system clock over two milliseconds, once. */
static double tick_ns(void) {
    if (ns_per_tick > 0.0)
        return ns_per_tick;
#if defined(HY_TSC)
    uint64_t n0 = nanos_now(), t0 = ticks(), n1;
    do
        n1 = nanos_now();
    while (n1 - n0 < 2000000u);
    uint64_t t1 = ticks();
    ns_per_tick = t1 > t0 ? (double)(n1 - n0) / (double)(t1 - t0) : 1.0;
#else
    ns_per_tick = 1.0;
#endif
    return ns_per_tick;
}

static int env_int(const char *name, int fallback) {
    const char *text = getenv(name);
    if (text == NULL || *text == 0)
        return fallback;
    return atoi(text);
}

static void write_profile_at_exit(void) {
    if (profile_path != NULL)
        froglet_hybrid_write_profile(profile_path);
}

static void settle_mode(void) {
    if (mode >= 0)
        return;
    const char *text = getenv("FROGLET_HYBRID");
    mode = FROGLET_HYBRID_MODE_ON;
    if (text != NULL && (strcmp(text, "off") == 0 || strcmp(text, "0") == 0))
        mode = FROGLET_HYBRID_MODE_OFF;
    else if (text != NULL && strcmp(text, "jit") == 0)
        mode = FROGLET_HYBRID_MODE_JIT;
#if defined(FROGLET_HYBRID_NO_JIT)
    if (mode == FROGLET_HYBRID_MODE_JIT)
        mode = FROGLET_HYBRID_MODE_ON;
#else
    if (fletvm_jit_version() != 1 && mode == FROGLET_HYBRID_MODE_JIT)
        mode = FROGLET_HYBRID_MODE_ON;
#endif
}

void froglet_hybrid_configure(int new_mode) {
    settle_mode();
    mode = new_mode;
    if (mode != FROGLET_HYBRID_MODE_OFF)
        return;
    /* Off: every function back on its C, its counter out of the way. */
    for (HyModule *m = modules; m != NULL; m = m->next) {
        for (int k = 0; k < m->module->function_count; k++) {
            if (m->fns[k].phase != PH_SWAPPED) {
                m->fns[k].phase = PH_NATIVE;
                m->module->state[k] = INT32_MAX;
            }
        }
    }
}

int froglet_hybrid_mode(void) {
    settle_mode();
    return mode;
}

void froglet_hybrid_register(FrogletHybridModule *module) {
    if (module == NULL || module->runtime != NULL || module->version != FROGLET_HYBRID_VERSION)
        return;
    settle_mode();
    verbose = env_int("FROGLET_HYBRID_VERBOSE", 0);
    observe_calls = env_int("FROGLET_HYBRID_OBSERVE", observe_calls);
    if (observe_calls < 1)
        observe_calls = 1;
    trial_calls = env_int("FROGLET_HYBRID_TRIAL", trial_calls);
    if (trial_calls < 1)
        trial_calls = 1;
    if (trial_calls > MAX_SAMPLES)
        trial_calls = MAX_SAMPLES;
    min_ns = (double)env_int("FROGLET_HYBRID_MIN_NS", (int)min_ns);
    margin_percent = env_int("FROGLET_HYBRID_MARGIN", margin_percent);
    HyModule *m = (HyModule *)calloc(1, sizeof(HyModule));
    if (m == NULL)
        return;
    m->module = module;
    m->fns = (HyFunction *)calloc((size_t)(module->function_count + 1), sizeof(HyFunction));
    m->program = module->program;
    m->program_length = module->program_length;
    m->floats = module->floats;
    m->float_count = module->float_count;
    m->record_width = module->record_width;
    module->runtime = m;
    int off = mode == FROGLET_HYBRID_MODE_OFF;
#if defined(FROGLET_HYBRID_NO_JIT)
    off = 1;
#else
    if (fletvm_jit_version() != 1)
        off = 1;
#endif
#if !defined(FROGLET_HYBRID_NO_JIT)
    /* JIT code stands in for C here, so it orders Ints exactly as the C backend does (not as doubles, as the VM). */
    if (!off)
        fletvm_jit_set_exact_ints(1);
#endif
    for (int k = 0; k < module->function_count; k++) {
        m->fns[k].phase = off ? PH_NATIVE : PH_OBSERVE;
        module->state[k] = off ? INT32_MAX : 0;
    }
    lock();
    m->next = modules;
    modules = m;
    unlock();
    const char *path = getenv("FROGLET_HYBRID_PROFILE");
    if (path != NULL && *path != 0 && profile_path == NULL) {
        profile_path = path;
        atexit(write_profile_at_exit);
    }
}

/* ------------------------------------------------------------------------------------------------------------------
 * The JIT program: compiling it, specialising one function of it
 * ---------------------------------------------------------------------------------------------------------------- */

#if !defined(FROGLET_HYBRID_NO_JIT)

/* Where function `jit_id`'s records start in the program and how many there are; 0 when it is not there. */
static int find_records(const int64_t *program, int64_t length, int32_t width, int32_t jit_id, int64_t *start,
    int64_t *count) {
    if (length < 3 || program[0] != 1 || width < 8)
        return 0;
    int64_t at = 3;
    for (int64_t f = 0; f < program[1]; f++) {
        if (at + 2 > length)
            return 0;
        int64_t id = program[at];
        int64_t params = program[at + 1];
        at += 2 + params;
        if (at >= length)
            return 0;
        if (program[at] == 5)
            at += 2 + program[at + 1];
        else
            at += 1;
        if (at + 2 > length)
            return 0;
        int64_t records = program[at + 1];
        at += 2;
        if (records < 0 || at + records * width > length)
            return 0;
        if (id == jit_id) {
            *start = at;
            *count = records;
            return 1;
        }
        at += records * width;
    }
    return 0;
}

enum { R_OP = 1, R_A = 2, R_B = 3, R_EXTRA = 7 };

/*
 * The program with function `fn`'s loads of the parameters in `mask` turned into constants: LoadLocal (op 3) of a
 * parameter no StoreLocal (op 4) writes becomes LoadConstant (op 0: a = kind, extra = value). The stack does not
 * change, so every other field of the record stays. NULL when no parameter could be specialised.
 */
static int64_t *specialise(HyModule *m, const FrogletHybridFunction *fn, uint32_t mask, const int64_t *values,
    uint32_t *taken) {
    int64_t start, count;
    *taken = 0;
    if (!find_records(m->program, m->program_length, m->record_width, fn->jit_id, &start, &count))
        return NULL;
    int32_t w = m->record_width;
    uint32_t stored = 0;
    for (int64_t r = 0; r < count; r++) {
        const int64_t *rec = m->program + start + r * w;
        if (rec[R_OP] == 4 && rec[R_A] >= 0 && rec[R_A] < 32)
            stored |= 1u << rec[R_A];
    }
    uint32_t usable = mask & ~stored;
    if (usable == 0)
        return NULL;
    int64_t *copy = (int64_t *)malloc(sizeof(int64_t) * (size_t)m->program_length);
    if (copy == NULL)
        return NULL;
    memcpy(copy, m->program, sizeof(int64_t) * (size_t)m->program_length);
    for (int64_t r = 0; r < count; r++) {
        int64_t *rec = copy + start + r * w;
        if (rec[R_OP] != 3 || rec[R_A] < 0 || rec[R_A] >= fn->param_count || !(usable & (1u << rec[R_A])))
            continue;
        int p = (int)rec[R_A];
        int kind = fn->param_kinds[p];
        rec[R_OP] = 0;
        rec[R_A] = kind;
        rec[R_B] = 0;
        rec[R_EXTRA] = kind == FROGLET_HYBRID_BOOL ? (values[p] != 0) : values[p];
        *taken |= 1u << p;
    }
    if (*taken == 0) {
        free(copy);
        return NULL;
    }
    return copy;
}

static void *compile(HyModule *m, const int64_t *program) {
    const double none = 0.0;
    const double *floats = m->float_count > 0 ? m->floats : &none;
    return fletvm_jit_compile(program, m->program_length, floats, m->float_count);
}

static void *shared_unit(HyModule *m) {
    if (!m->shared_tried) {
        m->shared_tried = 1;
        m->shared_unit = compile(m, m->program);
    }
    return m->shared_unit;
}

/* Gives function `k` its JIT code: specialised on its constant arguments when it can, else the shared unit. */
static int prepare_jit(HyModule *m, int k) {
    const FrogletHybridFunction *fn = &m->module->functions[k];
    HyFunction *h = &m->fns[k];
    h->unit = NULL;
    h->guard_mask = 0;
    if (!h->no_specialize && h->const_mask != 0) {
        uint32_t taken = 0;
        int64_t *program = specialise(m, fn, h->const_mask, h->const_value, &taken);
        if (program != NULL) {
            void *unit = compile(m, program);
            free(program);
            if (unit != NULL && fletvm_jit_has(unit, fn->jit_id)) {
                h->unit = unit;
                h->guard_mask = taken;
                memcpy(h->guard_value, h->const_value, sizeof h->guard_value);
                return 1;
            }
        }
    }
    void *unit = shared_unit(m);
    if (unit != NULL && fletvm_jit_has(unit, fn->jit_id)) {
        h->unit = unit;
        return 1;
    }
    return 0;
}

/* Runs function `k`'s JIT code: 0 and the result, or 1 when a guard did not hold or the code bailed. */
static int run_jit(HyFunction *h, const FrogletHybridFunction *fn, const int64_t *ints, const double *floats,
    int64_t *result_int, double *result_float) {
    for (uint32_t mask = h->guard_mask; mask != 0; mask &= mask - 1) {
        int p = __builtin_ctz(mask);
        if (ints[p] != h->guard_value[p]) {
            h->misses++;
            return 1;
        }
    }
    int64_t a[FROGLET_HYBRID_MAX_PARAMS];
    double b[FROGLET_HYBRID_MAX_PARAMS];
    for (int p = 0; p < fn->param_count; p++) {
        a[p] = ints[p];
        b[p] = floats[p];
    }
    if (fletvm_jit_call(h->unit, fn->jit_id, a, b) != 0) {
        h->bails++;
        return 1;
    }
    if (fn->return_kind == FROGLET_HYBRID_FLOAT)
        *result_float = b[0];
    else
        *result_int = a[0];
    return 0;
}
#endif

/* ------------------------------------------------------------------------------------------------------------------
 * The slow path
 * ---------------------------------------------------------------------------------------------------------------- */

static void say(const FrogletHybridFunction *fn, const HyFunction *h, const char *what) {
    if (!verbose)
        return;
    double scale = tick_ns();
    fprintf(stderr, "#froglet-hybrid %s: %s (C %.0f ns, JIT %.0f ns, specialised 0x%x, misses %lld, bails %lld)\n",
        fn->name, what, (double)h->native_best * scale, (double)h->jit_best * scale, h->guard_mask,
        (long long)h->misses, (long long)h->bails);
}

static void go_native(HyModule *m, int k, const char *why) {
    HyFunction *h = &m->fns[k];
    h->phase = PH_NATIVE;
    m->module->state[k] = INT32_MAX;
    say(&m->module->functions[k], h, why);
}

static void run_native(HyFunction *h, FrogletHybridThunk native, const int64_t *ints, const double *floats,
    int64_t *result_int, double *result_float, struct FrogletStatus *status, int timed) {
    h->native_calls++;
    if (!timed) {
        native(ints, floats, result_int, result_float, status);
        return;
    }
    uint64_t t0 = ticks();
    native(ints, floats, result_int, result_float, status);
    uint64_t spent = ticks() - t0;
    if (h->native_samples == 0 || spent < h->native_best)
        h->native_best = spent;
    h->native_samples++;
}

void froglet_hybrid_call(FrogletHybridModule *module, int32_t k, const int64_t *ints, const double *floats,
    int64_t *result_int, double *result_float, FrogletHybridThunk native, struct FrogletStatus *status) {
    HyModule *m = (HyModule *)module->runtime;
    if (m == NULL) {
        froglet_hybrid_register(module);
        m = (HyModule *)module->runtime;
        if (m == NULL) {
            module->state[k] = INT32_MAX;
            native(ints, floats, result_int, result_float, status);
            return;
        }
    }
    HyFunction *h = &m->fns[k];
    const FrogletHybridFunction *fn = &module->functions[k];
    switch (h->phase) {
    case PH_SWAPPED:
        module->state[k] = 0;
        if (h->impl(h->context, ints, floats, result_int, result_float) != 0)
            run_native(h, native, ints, floats, result_int, result_float, status, 0);
        return;
    case PH_NATIVE:
        /* 2^31 calls since the counter was set: set it again. */
        module->state[k] = INT32_MAX;
        native(ints, floats, result_int, result_float, status);
        return;
#if !defined(FROGLET_HYBRID_NO_JIT)
    case PH_JIT:
        module->state[k] = 0;
        if (run_jit(h, fn, ints, floats, result_int, result_float) == 0) {
            h->jit_calls++;
            return;
        }
        run_native(h, native, ints, floats, result_int, result_float, status, 0);
        /* Deoptimisation: the guards keep missing or the code keeps failing. */
        if ((h->misses > 16 && h->misses * 8 > h->jit_calls) || (h->bails > 8 && h->bails * 8 > h->jit_calls)) {
            h->deopts++;
            if (h->deopts > 2 || h->guard_mask == 0) {
                go_native(m, k, "deoptimised to C for good");
            } else {
                h->no_specialize = 1;
                h->phase = PH_OBSERVE;
                h->observed = observe_calls; /* straight to the generic trial */
                h->native_samples = h->jit_samples = 0;
                say(fn, h, "deoptimised: guards missed, trying the generic JIT code");
            }
        }
        return;
    case PH_OBSERVE: {
        module->state[k] = 0;
        int ran = 0;
        if (h->observed < observe_calls) {
            for (int p = 0; p < fn->param_count && p < FROGLET_HYBRID_MAX_PARAMS; p++) {
                if (fn->param_kinds[p] == FROGLET_HYBRID_FLOAT)
                    continue;
                if (h->observed == 0) {
                    h->const_mask |= 1u << p;
                    h->const_value[p] = ints[p];
                } else if (h->const_value[p] != ints[p]) {
                    h->const_mask &= ~(1u << p);
                }
            }
            h->observed++;
            run_native(h, native, ints, floats, result_int, result_float, status, 1);
            ran = 1;
            if (h->observed < observe_calls)
                return;
            if (mode != FROGLET_HYBRID_MODE_JIT && (double)h->native_best * tick_ns() < min_ns) {
                go_native(m, k, "stays C: too short for the JIT to pay");
                return;
            }
        }
        lock();
        int ready = prepare_jit(m, k);
        unlock();
        if (!ready) {
            go_native(m, k, "stays C: the JIT did not compile it");
            if (!ran)
                native(ints, floats, result_int, result_float, status);
            return;
        }
        h->jit_samples = 0;
        h->native_samples = 0;
        h->phase = mode == FROGLET_HYBRID_MODE_JIT ? PH_JIT : PH_TRIAL;
        if (h->phase == PH_JIT)
            say(fn, h, "JIT (forced)");
        if (ran)
            return;
        /* A call that came back from a deoptimisation observed nothing: it runs as the next phase's first call. */
        if (h->phase == PH_JIT) {
            if (run_jit(h, fn, ints, floats, result_int, result_float) == 0)
                h->jit_calls++;
            else
                run_native(h, native, ints, floats, result_int, result_float, status, 0);
            return;
        }
    }
        /* fall through */
    case PH_TRIAL: {
        module->state[k] = 0;
        int jit_turn = h->jit_samples <= h->native_samples;
        if (jit_turn) {
            uint64_t t0 = ticks();
            int failed = run_jit(h, fn, ints, floats, result_int, result_float);
            uint64_t spent = ticks() - t0;
            if (failed) {
                run_native(h, native, ints, floats, result_int, result_float, status, 0);
                if (h->guard_mask != 0 && h->misses > 0) {
                    /* The specialisation did not hold even here: try the generic code. */
                    h->no_specialize = 1;
                    h->phase = PH_OBSERVE;
                    h->observed = observe_calls;
                    say(fn, h, "guard missed during the trial: generic JIT code next");
                } else {
                    go_native(m, k, "stays C: the JIT code bailed during the trial");
                }
                return;
            }
            h->jit_calls++;
            if (h->jit_samples == 0 || spent < h->jit_best)
                h->jit_best = spent;
            h->jit_samples++;
        } else {
            run_native(h, native, ints, floats, result_int, result_float, status, 1);
        }
        if (h->jit_samples >= trial_calls && h->native_samples >= trial_calls) {
            if ((double)h->jit_best * (100.0 + margin_percent) < (double)h->native_best * 100.0) {
                h->phase = PH_JIT;
                say(fn, h, "JIT: measured faster than the C");
            } else {
                go_native(m, k, "stays C: measured faster than the JIT code");
            }
        }
        return;
    }
#endif
    default:
        go_native(m, k, "stays C");
        native(ints, floats, result_int, result_float, status);
        return;
    }
}

/* ------------------------------------------------------------------------------------------------------------------
 * Hot swap, reload, profile
 * ---------------------------------------------------------------------------------------------------------------- */

static int find(const char *name, HyModule **found) {
    for (HyModule *m = modules; m != NULL; m = m->next) {
        for (int k = 0; k < m->module->function_count; k++) {
            if (strcmp(m->module->functions[k].name, name) == 0) {
                *found = m;
                return k;
            }
        }
    }
    return -1;
}

int froglet_hybrid_swap(const char *name, FrogletHybridImpl impl, void *context) {
    HyModule *m = NULL;
    int k = name == NULL || impl == NULL ? -1 : find(name, &m);
    if (k < 0)
        return -1;
    lock();
    m->fns[k].impl = impl;
    m->fns[k].context = context;
    m->fns[k].phase = PH_SWAPPED;
    m->module->state[k] = 0;
    unlock();
    return 0;
}

int froglet_hybrid_restore(const char *name) {
    HyModule *m = NULL;
    int k = name == NULL ? -1 : find(name, &m);
    if (k < 0)
        return -1;
    lock();
    HyFunction *h = &m->fns[k];
    h->impl = NULL;
    h->context = NULL;
    h->phase = mode == FROGLET_HYBRID_MODE_OFF ? PH_NATIVE : PH_OBSERVE;
    h->observed = 0;
    h->const_mask = 0;
    h->native_samples = h->jit_samples = 0;
    m->module->state[k] = h->phase == PH_NATIVE ? INT32_MAX : 0;
    unlock();
    return 0;
}

int froglet_hybrid_reload(const int64_t *program, int64_t length, const double *floats, int64_t float_count,
    int32_t record_width) {
#if defined(FROGLET_HYBRID_NO_JIT)
    (void)program, (void)length, (void)floats, (void)float_count, (void)record_width;
    return -1;
#else
    if (program == NULL || length < 3 || fletvm_jit_version() != 1)
        return -1;
    const double none = 0.0;
    void *unit = fletvm_jit_compile(program, length, float_count > 0 ? floats : &none, float_count);
    if (unit == NULL)
        return -1;
    int taken = 0;
    lock();
    for (HyModule *m = modules; m != NULL; m = m->next) {
        m->program = program;
        m->program_length = length;
        m->floats = floats;
        m->float_count = float_count;
        m->record_width = record_width;
        m->shared_unit = unit;
        m->shared_tried = 1;
        for (int k = 0; k < m->module->function_count; k++) {
            HyFunction *h = &m->fns[k];
            if (h->phase == PH_SWAPPED || !fletvm_jit_has(unit, m->module->functions[k].jit_id))
                continue;
            h->unit = unit;
            h->guard_mask = 0;
            h->no_specialize = 1;
            h->phase = PH_JIT;
            m->module->state[k] = 0;
            taken++;
        }
    }
    unlock();
    return taken;
#endif
}

static const char *phase_name(int phase) {
    switch (phase) {
    case PH_OBSERVE: return "observing";
    case PH_TRIAL: return "trial";
    case PH_JIT: return "jit";
    case PH_NATIVE: return "native";
    case PH_SWAPPED: return "swapped";
    default: return "?";
    }
}

/*
 * The profile: one line a hooked function, `fn <name> <symbol> <decision> calls=<n> c_ns=<fastest C call>
 * jit_ns=<fastest JIT call> const=<parameter>:<value>,... misses=<n> bails=<n>`. frog build --hybrid-profile reads it
 * back (FletCHybrid.cs): a function that stayed C is not hooked again, and the hottest functions are named to clang.
 */
int froglet_hybrid_write_profile(const char *path) {
    /* "%p" in the path becomes the process id: one profile per process when many run (a benchmark suite). */
    char expanded[1024];
    const char *mark = path == NULL ? NULL : strstr(path, "%p");
    if (mark != NULL && strlen(path) < 1000) {
#if defined(_WIN32)
        unsigned long pid = (unsigned long)GetCurrentProcessId();
#else
        unsigned long pid = (unsigned long)getpid();
#endif
        snprintf(expanded, sizeof expanded, "%.*s%lu%s", (int)(mark - path), path, pid, mark + 2);
        path = expanded;
    }
    FILE *out = path == NULL ? NULL : fopen(path, "w");
    if (out == NULL)
        return -1;
    double scale = tick_ns();
    fprintf(out, "# froglet hybrid profile %d\n", FROGLET_HYBRID_VERSION);
    for (HyModule *m = modules; m != NULL; m = m->next) {
        for (int k = 0; k < m->module->function_count; k++) {
            const FrogletHybridFunction *fn = &m->module->functions[k];
            HyFunction *h = &m->fns[k];
            int64_t calls = h->jit_calls + h->native_calls;
            if (h->phase == PH_NATIVE)
                calls += (int64_t)INT32_MAX - m->module->state[k];
            fprintf(out, "fn %s %s %s calls=%lld c_ns=%.0f jit_ns=%.0f const=", fn->name, fn->symbol,
                phase_name(h->phase), (long long)calls, (double)h->native_best * scale, (double)h->jit_best * scale);
            int any = 0;
            for (int p = 0; p < fn->param_count && p < FROGLET_HYBRID_MAX_PARAMS; p++) {
                if (h->observed >= observe_calls && (h->const_mask & (1u << p))) {
                    fprintf(out, "%s%d:%lld", any ? "," : "", p, (long long)h->const_value[p]);
                    any = 1;
                }
            }
            fprintf(out, "%s misses=%lld bails=%lld\n", any ? "" : "-", (long long)h->misses, (long long)h->bails);
        }
    }
    fclose(out);
    return 0;
}
