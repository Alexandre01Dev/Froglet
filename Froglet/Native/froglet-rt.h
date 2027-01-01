/*
 * froglet-rt.h — the Froglet native runtime, code name CCMEL: "CCMEL's Chocolate Milk Execution Layer", a
 * recursive acronym in the spirit of GNU, and a nod to a classic Belgian chocolate milk — frogs love chocolate.
 *
 * This is the C half of the native port. The Froglet compiler stays in C#; it emits C that includes this
 * header, and clang or gcc produces the binary. Nothing here depends on .NET.
 *
 * The rule this file exists to keep: a Froglet program must give the same answer natively as it does on the
 * virtual machine, including when it fails. The virtual machine evaluates Int arithmetic `checked` and
 * reports FLET2003 on overflow and FLET2002 on division by zero, so the helpers below detect both rather
 * than letting C's undefined behaviour decide. Float equality goes through .NET's `double.Equals`, under
 * which NaN equals NaN — which C's `==` does not — so that is reproduced too. Each of these is a place where
 * "obvious" C would silently disagree with the virtual machine.
 *
 * Scope: what the native backend emits — scalars of every width, records, enums and sum types, Result and
 * Optional, exceptions, strings, lists, maps, classes, closures and whole programs — on one reference-counted
 * partition with a cycle collector. It is deliberately the subset the backend emits, not a sketch of more.
 */

#ifndef FROGLET_RT_H
#define FROGLET_RT_H

/* Definitions are tables written field by field, by this runtime and by generated units; a field added at the end of
 * one is zero in those that do not write it. */
#if defined(__clang__) || defined(__GNUC__)
#pragma GCC diagnostic ignored "-Wmissing-field-initializers"
#endif

/*
 * The runtime reads its variables with getenv, which the Windows SDK marks deprecated in favour of _dupenv_s: under
 * the MSVC headers and -Werror, every unit would stop there. Set before any standard header is included.
 */
#if defined(_WIN32) && !defined(_CRT_SECURE_NO_WARNINGS)
#define _CRT_SECURE_NO_WARNINGS
#endif

/*
 * For the static tables a generated unit declares. A record that never escapes is never materialised, so
 * its definition can go unreferenced — which is the optimisation working, not a mistake, and the units are
 * built with -Werror.
 */
#if defined(__GNUC__) || defined(__clang__)
#define FROGLET_MAYBE_UNUSED __attribute__((unused))
/* Libraries and split units can have tens of thousands of move/release sites. Let the
 * optimiser share their reference-counting paths instead of forcing a copy into
 * every caller. Keep the inline hints on the definitions and the stronger contract
 * for whole programs unless they explicitly optimise for size. A split library
 * links one external runtime, so it no longer defines FROGLET_RT_PRIVATE. */
#if defined(FROGLET_RT_PRIVATE) || defined(FROGLET_SPLIT_UNIT) || defined(__OPTIMIZE_SIZE__)
#define FROGLET_ALWAYS_INLINE
#else
#define FROGLET_ALWAYS_INLINE __attribute__((always_inline))
#endif
#define FROGLET_LIKELY(CONDITION) __builtin_expect(!!(CONDITION), 1)
#define FROGLET_UNLIKELY(CONDITION) __builtin_expect(!!(CONDITION), 0)
/* Before a function that runs once, or to say what failed: its code is made small, not fast. */
#if defined(__clang__)
#define FROGLET_SMALL __attribute__((noinline, cold, minsize))
#else
#define FROGLET_SMALL __attribute__((noinline, cold))
#endif
#else
#define FROGLET_MAYBE_UNUSED
#define FROGLET_SMALL
#define FROGLET_ALWAYS_INLINE
#define FROGLET_LIKELY(CONDITION) (CONDITION)
#define FROGLET_UNLIKELY(CONDITION) (CONDITION)
#endif

/*
 * The state a unit keeps between calls: the errors caught and thrown, the error objects, the empty and Boolean
 * strings. A generated program is one translation unit, where this state is static. frog run --native may cut
 * the unit into parts compiled in parallel (FletCUnitSplitter): every part then defines FROGLET_SPLIT_UNIT and
 * the state is external, defined by the one part that also defines FROGLET_SPLIT_OWNER, so the parts share it
 * as one unit would. FROGLET_UNIT_STATE_INIT(...) is an initialiser, written only where the state is defined.
 * Every variable of the unit's state is declared with these: a static one would be one copy per part.
 */
#if !defined(FROGLET_SPLIT_UNIT) || defined(FROGLET_SPLIT_OWNER)
#define FROGLET_UNIT_STATE_INIT(...) = __VA_ARGS__
#else
#define FROGLET_UNIT_STATE_INIT(...)
#endif
#if !defined(FROGLET_SPLIT_UNIT)
#define FROGLET_UNIT_STATE static
#elif defined(FROGLET_SPLIT_OWNER)
#define FROGLET_UNIT_STATE
#else
#define FROGLET_UNIT_STATE extern
#endif

/*
 * The linkage of the few symbols froglet-rt.c defines: the cell pool, the cycle collector's root buffer and the
 * allocation counters. External by default, so a program and the generated unit it links share one of each. A
 * library built by `frog build --lib` compiles the runtime into its own translation unit with FROGLET_RT_PRIVATE
 * defined, which makes them static: the library then exports its own functions and nothing else, and two Froglet
 * libraries in one process never share, or clash over, a pool (Docs/froglet/c-abi.md).
 */
#ifdef FROGLET_RT_PRIVATE
#define FROGLET_RT_API FROGLET_MAYBE_UNUSED static
#define FROGLET_RT_DATA FROGLET_MAYBE_UNUSED static
#else
#define FROGLET_RT_API
#define FROGLET_RT_DATA extern
#endif

/*
 * Per-worker state (std.workers, FROGLET_SPEC.md §10.6). Workers share no mutable memory, so each worker thread
 * owns a runtime's worth of state: a program that runs workers builds the runtime with FROGLET_RT_WORKERS, and the
 * cell pool, the cycle collector's buffers, the text scratch buffer and the allocation counters become
 * thread-local — one of each per thread, exactly as each worker has its own heap on the virtual machine, and no
 * reference count needs to be atomic. A program without workers is built without it and pays nothing.
 */
#ifdef FROGLET_RT_WORKERS
#define FROGLET_RT_TLS _Thread_local
#else
#define FROGLET_RT_TLS
#endif

#include <float.h>
#include <math.h>
#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>
#include <stdlib.h>
#include <string.h>

/*
 * How a generated function reports failure. It mirrors the virtual machine's `FletRuntimeError?` return: a
 * null code means success, and the codes are the same FLET2xxx strings, so a differential test compares them
 * directly rather than through a translation table. Allocation-free by construction — the message is a
 * literal with static storage duration, never owned by the status.
 */
typedef struct FrogletStatus {
    const char *code;
    const char *message;
} FrogletStatus;

#define FROGLET_OK ((FrogletStatus){NULL, NULL})

/* std.math's round: half away from zero, exact for every double. Not the C library's round, which some (MinGW's
   libmingwex among them) compute as floor(x + 0.5): 1 for 0.49999999999999994, and the odd integer above 2^52 moved
   to the next even one. x - trunc(x) is exact, so the comparison with 0.5 is too; NaN and the infinities pass
   through, and -0.4 gives -0.0. */
static inline double froglet_round(double x) {
    double whole = trunc(x);
    return fabs(x - whole) >= 0.5 ? whole + copysign(1.0, x) : whole;
}

static inline bool froglet_failed(const FrogletStatus *status) {
    return status != NULL && status->code != NULL;
}

static inline void froglet_fail(FrogletStatus *status, const char *code, const char *message) {
    if (status != NULL && status->code == NULL) {
        status->code = code;
        status->message = message;
    }
}

/* Where memory comes from: the world's heap, its counters, its limits, the collector's entry points and fuel. */
#include "froglet-rt-mem.h"

#define FROGLET_DIVIDE_BY_ZERO "FLET2002"
#define FROGLET_OVERFLOW "FLET2003"

/*
 * Checked signed integer arithmetic.
 *
 * __builtin_*_overflow is available in both clang and gcc and compiles to the processor's own overflow flag,
 * so the check costs a branch that is never taken rather than a wider computation. Writing `a + b` and
 * hoping would be undefined behaviour on overflow, which is worse than wrong: the optimiser is entitled to
 * assume it cannot happen and delete the test that follows.
 */
#define FROGLET_DEFINE_CHECKED_SIGNED(SUFFIX, TYPE, MIN)                                        \
    static inline TYPE froglet_add_##SUFFIX(TYPE left, TYPE right, FrogletStatus *status) {     \
        TYPE result;                                                                            \
        if (__builtin_add_overflow(left, right, &result)) {                                     \
            froglet_fail(status, FROGLET_OVERFLOW, "Integer arithmetic overflow.");              \
            return 0;                                                                           \
        }                                                                                       \
        return result;                                                                          \
    }                                                                                           \
    static inline TYPE froglet_sub_##SUFFIX(TYPE left, TYPE right, FrogletStatus *status) {     \
        TYPE result;                                                                            \
        if (__builtin_sub_overflow(left, right, &result)) {                                     \
            froglet_fail(status, FROGLET_OVERFLOW, "Integer arithmetic overflow.");              \
            return 0;                                                                           \
        }                                                                                       \
        return result;                                                                          \
    }                                                                                           \
    static inline TYPE froglet_mul_##SUFFIX(TYPE left, TYPE right, FrogletStatus *status) {     \
        TYPE result;                                                                            \
        if (__builtin_mul_overflow(left, right, &result)) {                                     \
            froglet_fail(status, FROGLET_OVERFLOW, "Integer arithmetic overflow.");              \
            return 0;                                                                           \
        }                                                                                       \
        return result;                                                                          \
    }                                                                                           \
    static inline TYPE froglet_div_##SUFFIX(TYPE left, TYPE right, FrogletStatus *status) {     \
        if (right == 0) {                                                                        \
            froglet_fail(status, FROGLET_DIVIDE_BY_ZERO, "Division by zero.");                   \
            return 0;                                                                           \
        }                                                                                        \
        /* The one signed division that overflows: the most negative value divided by -1. The    \
         * virtual machine reports it as overflow because it evaluates `checked`; in C it is      \
         * undefined behaviour, so it is caught here instead of trusted. */                      \
        if (left == (MIN) && right == -1) {                                                      \
            froglet_fail(status, FROGLET_OVERFLOW, "Integer arithmetic overflow.");               \
            return 0;                                                                            \
        }                                                                                        \
        return left / right;                                                                     \
    }                                                                                            \
    static inline TYPE froglet_rem_##SUFFIX(TYPE left, TYPE right, FrogletStatus *status) {      \
        if (right == 0) {                                                                        \
            froglet_fail(status, FROGLET_DIVIDE_BY_ZERO, "Division by zero.");                    \
            return 0;                                                                            \
        }                                                                                         \
        /* MIN % -1 is undefined in C. The virtual machine and the IL tier compute in 64 bits, where   \
         * .NET's long.MinValue % -1 throws, and report FLET2003; a narrower MIN is an ordinary        \
         * value in 64 bits there, whose remainder by -1 is 0. */                                      \
        if (left == (MIN) && right == -1) {                                                       \
            if ((int64_t)(MIN) == INT64_MIN)                                                      \
                froglet_fail(status, FROGLET_OVERFLOW, "Integer arithmetic overflow.");           \
            return 0;                                                                             \
        }                                                                                         \
        return left % right;                                                                      \
    }                                                                                             \
    static inline TYPE froglet_neg_##SUFFIX(TYPE value, FrogletStatus *status) {                  \
        if (value == (MIN)) {                                                                     \
            froglet_fail(status, FROGLET_OVERFLOW, "Integer arithmetic overflow.");                \
            return 0;                                                                             \
        }                                                                                         \
        return -value;                                                                             \
    }

FROGLET_DEFINE_CHECKED_SIGNED(i8, int8_t, INT8_MIN)
FROGLET_DEFINE_CHECKED_SIGNED(i16, int16_t, INT16_MIN)
FROGLET_DEFINE_CHECKED_SIGNED(i32, int32_t, INT32_MIN)
FROGLET_DEFINE_CHECKED_SIGNED(i64, int64_t, INT64_MIN)

/*
 * Checked unsigned integer arithmetic. There is no negative-overflow special case, and negation of a
 * non-zero unsigned value always overflows, which the virtual machine also reports.
 */
#define FROGLET_DEFINE_CHECKED_UNSIGNED(SUFFIX, TYPE)                                           \
    static inline TYPE froglet_add_##SUFFIX(TYPE left, TYPE right, FrogletStatus *status) {     \
        TYPE result;                                                                            \
        if (__builtin_add_overflow(left, right, &result)) {                                     \
            froglet_fail(status, FROGLET_OVERFLOW, "Integer arithmetic overflow.");              \
            return 0;                                                                           \
        }                                                                                       \
        return result;                                                                          \
    }                                                                                           \
    static inline TYPE froglet_sub_##SUFFIX(TYPE left, TYPE right, FrogletStatus *status) {     \
        TYPE result;                                                                            \
        if (__builtin_sub_overflow(left, right, &result)) {                                     \
            froglet_fail(status, FROGLET_OVERFLOW, "Integer arithmetic overflow.");              \
            return 0;                                                                           \
        }                                                                                       \
        return result;                                                                          \
    }                                                                                           \
    static inline TYPE froglet_mul_##SUFFIX(TYPE left, TYPE right, FrogletStatus *status) {     \
        TYPE result;                                                                            \
        if (__builtin_mul_overflow(left, right, &result)) {                                     \
            froglet_fail(status, FROGLET_OVERFLOW, "Integer arithmetic overflow.");              \
            return 0;                                                                           \
        }                                                                                       \
        return result;                                                                          \
    }                                                                                           \
    static inline TYPE froglet_div_##SUFFIX(TYPE left, TYPE right, FrogletStatus *status) {     \
        if (right == 0) {                                                                        \
            froglet_fail(status, FROGLET_DIVIDE_BY_ZERO, "Division by zero.");                   \
            return 0;                                                                           \
        }                                                                                        \
        return left / right;                                                                     \
    }                                                                                            \
    static inline TYPE froglet_rem_##SUFFIX(TYPE left, TYPE right, FrogletStatus *status) {      \
        if (right == 0) {                                                                        \
            froglet_fail(status, FROGLET_DIVIDE_BY_ZERO, "Division by zero.");                    \
            return 0;                                                                            \
        }                                                                                         \
        return left % right;                                                                      \
    }                                                                                             \
    static inline TYPE froglet_neg_##SUFFIX(TYPE value, FrogletStatus *status) {                  \
        if (value != 0) {                                                                         \
            froglet_fail(status, FROGLET_OVERFLOW, "Integer arithmetic overflow.");                \
            return 0;                                                                             \
        }                                                                                         \
        return 0;                                                                                 \
    }

FROGLET_DEFINE_CHECKED_UNSIGNED(u8, uint8_t)
FROGLET_DEFINE_CHECKED_UNSIGNED(u16, uint16_t)
FROGLET_DEFINE_CHECKED_UNSIGNED(u32, uint32_t)
FROGLET_DEFINE_CHECKED_UNSIGNED(u64, uint64_t)

/*
 * The same checked +, - and *, answering whether they succeeded rather than leaving the caller to read the
 * status back. Generated code branches on the returned flag, which after inlining is the processor's overflow
 * flag itself: `status->code` is memory a store through any pointer may alias, so reloading it after every
 * operation costs a load and a compare in the hottest loops, where this costs one never-taken jump.
 */
#define FROGLET_DEFINE_CHECKED_TRY(SUFFIX, TYPE)                                                 \
    static inline bool froglet_try_add_##SUFFIX(TYPE left, TYPE right, TYPE *out, FrogletStatus *status) { \
        if (FROGLET_UNLIKELY(__builtin_add_overflow(left, right, out))) {                       \
            froglet_fail(status, FROGLET_OVERFLOW, "Integer arithmetic overflow.");              \
            return false;                                                                       \
        }                                                                                       \
        return true;                                                                            \
    }                                                                                           \
    static inline bool froglet_try_sub_##SUFFIX(TYPE left, TYPE right, TYPE *out, FrogletStatus *status) { \
        if (FROGLET_UNLIKELY(__builtin_sub_overflow(left, right, out))) {                       \
            froglet_fail(status, FROGLET_OVERFLOW, "Integer arithmetic overflow.");              \
            return false;                                                                       \
        }                                                                                       \
        return true;                                                                            \
    }                                                                                           \
    static inline bool froglet_try_mul_##SUFFIX(TYPE left, TYPE right, TYPE *out, FrogletStatus *status) { \
        if (FROGLET_UNLIKELY(__builtin_mul_overflow(left, right, out))) {                       \
            froglet_fail(status, FROGLET_OVERFLOW, "Integer arithmetic overflow.");              \
            return false;                                                                       \
        }                                                                                       \
        return true;                                                                            \
    }

FROGLET_DEFINE_CHECKED_TRY(i8, int8_t)
FROGLET_DEFINE_CHECKED_TRY(i16, int16_t)
FROGLET_DEFINE_CHECKED_TRY(i32, int32_t)
FROGLET_DEFINE_CHECKED_TRY(i64, int64_t)
FROGLET_DEFINE_CHECKED_TRY(u8, uint8_t)
FROGLET_DEFINE_CHECKED_TRY(u16, uint16_t)
FROGLET_DEFINE_CHECKED_TRY(u32, uint32_t)
FROGLET_DEFINE_CHECKED_TRY(u64, uint64_t)

/*
 * Guards of a versioned counted loop: `for (i = start; i < bound; i += 1)` whose body reads `i + k` for constants k in
 * [lo, hi] (lo <= 0 <= hi). When the guard holds, the generated code runs a copy of the loop without the overflow
 * checks of `i + k` and without the bounds checks of the lists it indexes with them, which clang can vectorize; when
 * it does not, the checked loop runs, so the failure, if there is one, is the same. A loop that runs no turn passes.
 */
static inline bool froglet_counted_bound(int64_t base, int64_t k, int64_t *bound) {
    return !__builtin_add_overflow(base, k, bound);
}
static inline bool froglet_counted_offsets_fit(int64_t start, int64_t bound, int64_t lo, int64_t hi) {
    int64_t first, last;
    return start >= bound ||
        (!__builtin_add_overflow(start, lo, &first) && !__builtin_add_overflow(bound - 1, hi, &last));
}
/* A guard proved block by block: the end of the next one, at most `size` turns from `start`, never past the bound. */
static inline bool froglet_counted_block(int64_t start, int64_t bound, int64_t size, int64_t *end) {
    *end = start < bound && (uint64_t)bound - (uint64_t)start > (uint64_t)size ? start + size : bound;
    return true;
}
static inline bool froglet_counted_within(int64_t start, int64_t bound, int64_t lo, int64_t hi, int64_t count) {
    int64_t first, last;
    return start >= bound ||
        (!__builtin_add_overflow(start, lo, &first) && first >= 0 &&
         !__builtin_add_overflow(bound - 1, hi, &last) && last < count);
}
/*
 * Element ranges of a versioned counted loop: the lowest and highest Int the loop can read at `i + base` over its turns
 * (0 and 0 when it runs none), once the guard has put those indices inside the list. The interval helpers carry ranges
 * through + - *, false when an end overflows: every value between the ends then fits too, so the fast copy can drop
 * the overflow checks of those operations. A sum `s += term` fits on every turn when its extreme partial sums do.
 */
static inline bool froglet_counted_range_i64(const int64_t *items, int64_t start, int64_t bound, int64_t base,
                                             int64_t *low, int64_t *high) {
    int64_t lo = 0, hi = 0;
    if (start < bound) {
        const int64_t *first = items + (start + base);
        int64_t turns = bound - start;
        lo = hi = first[0];
        for (int64_t at = 1; at < turns; at++) {
            int64_t value = first[at];
            lo = value < lo ? value : lo;
            hi = value > hi ? value : hi;
        }
    }
    *low = lo;
    *high = hi;
    return true;
}
static inline bool froglet_range_add_i64(int64_t alo, int64_t ahi, int64_t blo, int64_t bhi, int64_t *lo, int64_t *hi) {
    return !__builtin_add_overflow(alo, blo, lo) && !__builtin_add_overflow(ahi, bhi, hi);
}
static inline bool froglet_range_sub_i64(int64_t alo, int64_t ahi, int64_t blo, int64_t bhi, int64_t *lo, int64_t *hi) {
    return !__builtin_sub_overflow(alo, bhi, lo) && !__builtin_sub_overflow(ahi, blo, hi);
}
static inline bool froglet_range_mul_i64(int64_t alo, int64_t ahi, int64_t blo, int64_t bhi, int64_t *lo, int64_t *hi) {
    int64_t c0, c1, c2, c3;
    if (__builtin_mul_overflow(alo, blo, &c0) || __builtin_mul_overflow(alo, bhi, &c1) ||
        __builtin_mul_overflow(ahi, blo, &c2) || __builtin_mul_overflow(ahi, bhi, &c3))
        return false;
    int64_t l01 = c0 < c1 ? c0 : c1, l23 = c2 < c3 ? c2 : c3, h01 = c0 > c1 ? c0 : c1, h23 = c2 > c3 ? c2 : c3;
    *lo = l01 < l23 ? l01 : l23;
    *hi = h01 > h23 ? h01 : h23;
    return true;
}
static inline bool froglet_counted_sum_fits(int64_t sum, int64_t start, int64_t bound, int64_t lo, int64_t hi) {
    int64_t turns, down, up, lowest, highest;
    return start >= bound ||
        (!__builtin_sub_overflow(bound, start, &turns) &&
         !__builtin_mul_overflow(turns, lo < 0 ? lo : 0, &down) && !__builtin_add_overflow(sum, down, &lowest) &&
         !__builtin_mul_overflow(turns, hi > 0 ? hi : 0, &up) && !__builtin_add_overflow(sum, up, &highest));
}

/*
 * Fuel of a versioned counted loop built with FROGLET_FUEL: whether the tick's fuel covers every back edge the loop can
 * take, at most `bound - start` of `cost` each, so no charge in it can run out. The fast copy then adds its charges up
 * in a local and takes them from the tick's fuel on every way out, which leaves the same fuel as charging each back
 * edge. Without FROGLET_FUEL there is nothing to charge.
 */
#ifdef FROGLET_FUEL
static inline bool froglet_counted_fuel_fits(int64_t start, int64_t bound, int64_t cost) {
    int64_t turns, need;
    return start >= bound ||
        (!__builtin_sub_overflow(bound, start, &turns) && !__builtin_mul_overflow(turns, cost, &need) &&
         froglet_fuel_left >= need);
}
#define FROGLET_FUEL_SETTLE(SPENT) (froglet_fuel_left -= (SPENT))
#else
#define froglet_counted_fuel_fits(START, BOUND, COST) true
#define FROGLET_FUEL_SETTLE(SPENT) ((void)0)
#endif

/*
 * Floating point. Division by zero is an error in Froglet rather than an infinity, on both backends, which
 * is why these are helpers and not bare operators. Remainder is `fmod`, which is what .NET's `%` computes
 * for doubles.
 */
#define FROGLET_DEFINE_FLOAT(SUFFIX, TYPE, FMOD, ISNAN)                                         \
    static inline TYPE froglet_div_##SUFFIX(TYPE left, TYPE right, FrogletStatus *status) {     \
        if (right == 0) {                                                                       \
            froglet_fail(status, FROGLET_DIVIDE_BY_ZERO, "Division by zero.");                  \
            return 0;                                                                           \
        }                                                                                       \
        return left / right;                                                                    \
    }                                                                                           \
    static inline TYPE froglet_rem_##SUFFIX(TYPE left, TYPE right, FrogletStatus *status) {     \
        if (right == 0) {                                                                       \
            froglet_fail(status, FROGLET_DIVIDE_BY_ZERO, "Division by zero.");                  \
            return 0;                                                                           \
        }                                                                                       \
        return FMOD(left, right);                                                               \
    }                                                                                           \
    /* .NET compares floats here with double.Equals, under which NaN equals NaN and the two      \
     * zeroes are equal. C's `==` disagrees on the first, so the rule is written out. */         \
    static inline bool froglet_eq_##SUFFIX(TYPE left, TYPE right) {                             \
        if (ISNAN(left) && ISNAN(right))                                                        \
            return true;                                                                        \
        return left == right;                                                                   \
    }

FROGLET_DEFINE_FLOAT(f32, float, fmodf, isnan)
FROGLET_DEFINE_FLOAT(f64, double, fmod, isnan)

/* ------------------------------------------------------------------------------------------------------
 * The dynamic value, and the reference-counted heap.
 *
 * This is where the native port earns its keep. On .NET a Froglet value is 24 bytes and a two-field record
 * costs 104: sixteen bytes of object header the runtime imposes, twenty-four of array header, and
 * twenty-four per field because the value must stay uniform. Here a value is 16 bytes and that record is 48
 * — a reference count, the definition it belongs to, and its fields inline. No object header, no type
 * handle, no separate array, and no collector walking any of it.
 *
 * The remaining distance to the 32 bytes an equivalent C# record costs is the uniform 16-byte field and the
 * definition pointer. Closing it means laying a record's fields out by their declared types, so two Int
 * fields are two int64_t — which is a different representation rather than a copy to remove, and is not
 * claimed here.
 *
 * Why reference counting and not a collector: records and enums are a provably acyclic partition of the
 * heap, because Froglet's structural traversal never crosses a mutable container. A count is therefore
 * exact, needs no weak references, and frees at a predictable point. Classes, lists and maps can form
 * cycles and will need a bounded cycle collector of their own; nothing of theirs is here.
 * ------------------------------------------------------------------------------------------------------ */

/* The kinds mirror FletValueKind for the subset the backend emits; the numbers are not an ABI. */
typedef enum FrogletKind {
    FROGLET_NULL = 0,
    FROGLET_BOOL,
    FROGLET_INTEGER,
    FROGLET_FLOAT,
    FROGLET_RECORD,
    FROGLET_LIST,
    /* Strings and maps: froglet-rt-text.h. */
    FROGLET_STRING,
    FROGLET_MAP,
    /* A boxed enum: a record cell whose definition is its variant's (see the sum types section). */
    FROGLET_ENUM,
    /* native-objects: a class instance and a function value, both reference counted cells. */
    FROGLET_OBJECT,
    FROGLET_FUNCTION,
    /* A boxed Error: a record-layout cell holding the error's code and message (the sum types section). */
    FROGLET_ERROR,
    /*
     * A page value (std.dom: an element, the document, an event…) or a std.json value: the host's id in the
     * payload, its type's tag in the auxiliary byte (FletCDom.cs). Not counted: the page owns what it names.
     */
    FROGLET_HANDLE = 12,
    /* A context-preserving CSS Length (double in payload.bits, FrogletLengthUnit in auxiliary) and its unit. */
    FROGLET_LENGTH = 13,
    FROGLET_LENGTH_UNIT = 14,
    /*
     * The collections beside List and Map: froglet-rt-collections.h. Numbered from 32 so they never meet the
     * exact-width slot kinds, which start at 16 and share the byte a list definition stores its element kind
     * in. A Set is a map cell without values; every other one has a cell of its own.
     */
    FROGLET_SET = 32,
    FROGLET_DEQUE,
    FROGLET_PRIORITY_QUEUE,
    FROGLET_PERSISTENT_LIST,
    FROGLET_PERSISTENT_MAP,
    FROGLET_SORTED_SET,
    FROGLET_SORTED_MAP,
    FROGLET_SLOT_MAP
} FrogletKind;

/* The name of a page or Json value's type, by its tag (DomApi.Types, FletCDom.JsonTag). */
static inline const char *froglet_handle_type_name(uint8_t tag) {
    static const char *const names[] = { "Handle", "Document", "Element", "Event", "DOMTokenList",
        "CSSStyleDeclaration", "Window", "Console", "Json" };
    return tag < sizeof names / sizeof names[0] ? names[tag] : "Handle";
}

/* LengthUnit values matching Froglet.Runtime.LengthUnit. */
typedef enum FrogletLengthUnit {
    FROGLET_UNIT_PX = 0,
    FROGLET_UNIT_EM = 1,
    FROGLET_UNIT_REM = 2,
    FROGLET_UNIT_VW = 3,
    FROGLET_UNIT_VH = 4,
    FROGLET_UNIT_PERCENT = 5,
    FROGLET_UNIT_FR = 6
} FrogletLengthUnit;

static inline const char *froglet_length_unit_text(uint8_t unit) {
    static const char *const names[] = { "px", "em", "rem", "vw", "vh", "%", "fr" };
    return unit < sizeof names / sizeof names[0] ? names[unit] : "px";
}

/* Whether a kind is one of the collections of froglet-rt-collections.h. */
#define FROGLET_IS_COLLECTION_KIND(KIND) ((KIND) >= FROGLET_SET && (KIND) <= FROGLET_SLOT_MAP)

/*
 * What one slot of a typed cell or one element of a list stores. Bool, Int and Float are their runtime kinds.
 * The exact-width scalars — a `Color { r: UInt8, ... }`, a `List<Float32>` of vertices — are stored at their
 * own width, which is the width the C struct or array a library declares has, and read and written as the
 * Integer or Float the virtual machine holds: it keeps every integer in 64 bits and checks the width as a
 * range on writes, so a narrower store loses nothing the contract allows.
 */
typedef enum FrogletSlotKind {
    FROGLET_SLOT_BOOL = FROGLET_BOOL,
    FROGLET_SLOT_INT64 = FROGLET_INTEGER,
    FROGLET_SLOT_FLOAT64 = FROGLET_FLOAT,
    FROGLET_SLOT_INT8 = 16,
    FROGLET_SLOT_INT16,
    FROGLET_SLOT_INT32,
    FROGLET_SLOT_UINT8,
    FROGLET_SLOT_UINT16,
    FROGLET_SLOT_UINT32,
    FROGLET_SLOT_UINT64,
    FROGLET_SLOT_FLOAT32
} FrogletSlotKind;

/*
 * A value is 16 bytes: eight of payload, a kind, and one spare byte that the Length unit will use. The
 * payload is a union because a value is either a scalar or a reference and never both — which is the one
 * place this layout differs from .NET's, where the two live in separate fields and cost 24 bytes together.
 */
typedef struct FrogletValue {
    union {
        uint64_t bits;
        void *reference;
    } payload;
    uint8_t kind;
    uint8_t auxiliary;
    /* An enum value's variant, by its number in its enum, for a test in place (fletllvm); 0 otherwise. */
    uint16_t variant;
} FrogletValue;

/* A contract a record field's value must satisfy, resolved by the compiler and rendered as a static table. */
typedef enum FrogletCheckShape {
    FROGLET_CHECK_ANY = 0,
    FROGLET_CHECK_EXACT_KIND,
    FROGLET_CHECK_NUMBER,
    FROGLET_CHECK_RECORD,
    /* An exact-width numeric contract: `kind` is the FrogletSlotKind of the width, whose range is tested. */
    FROGLET_CHECK_WIDTH,
    /* An enum: `record` is its first variant's definition and `kind` how many variants follow it. */
    FROGLET_CHECK_ENUM,
    /*
     * native-objects: an instance of a class the compiler found assignable to the contract, or a function of
     * one signature. Neither adds a member to the struct below — every table in the wild initialises it
     * positionally, and -Wextra refuses a member left out — so `record` carries a pointer to the contract's
     * own data instead, converted through void * and back: a FrogletClassSet for a class, the interned
     * signature text for a function.
     */
    FROGLET_CHECK_CLASS,
    FROGLET_CHECK_FUNCTION,
    /*
     * A collection of froglet-rt-collections.h laid out as the contract's instance is: `kind` is its kind and
     * `record` its definition, through void * like a class set. The virtual machine erases type arguments and
     * tests the kind alone; a native collection is stored by its element type, so one laid out for another
     * instance could not be read as this one. Only a value that went through Any can be one, and it fails the
     * contract instead of being misread.
     */
    FROGLET_CHECK_COLLECTION,
    /*
     * A Result<T, E>: `record` points at a FrogletResultCheck, through void * like a class set. The value is the
     * unit's boxed Ok or Err, and its payload passes T's or E's check, as FletTypeFacts.IsValueAssignableTo
     * tests a Result.
     */
    FROGLET_CHECK_RESULT,
    /* An Error: an Error value, or an instance of a class that extends Error (froglet_is_error_value). */
    FROGLET_CHECK_ERROR,
    /* A Future<T>: a cell of the runtime's Future class. T is erased, as the virtual machine's check erases it. */
    FROGLET_CHECK_FUTURE
} FrogletCheckShape;

typedef struct FrogletRecordDef FrogletRecordDef;

typedef struct FrogletFieldCheck {
    uint8_t shape;
    uint8_t kind;
    bool nullable;
    const FrogletRecordDef *record;
} FrogletFieldCheck;

/* FROGLET_CHECK_RESULT's data: the Ok and Err variant definitions and their payloads' checks. */
typedef struct FrogletResultCheck {
    const FrogletRecordDef *ok;
    const FrogletRecordDef *err;
    const FrogletFieldCheck *ok_payload;
    const FrogletFieldCheck *err_payload;
} FrogletResultCheck;

/* A Result contract's answer (froglet-rt.c); out of line, since it checks the payload with froglet_check_accepts. */
FROGLET_RT_API bool froglet_check_accepts_result(const FrogletResultCheck *check, FrogletValue value);

/*
 * A record definition is static data, one per record in the program, and identity is the address of it.
 * That is what makes two records with identical fields different types natively as well as interpreted: the
 * virtual machine compares definitions by reference, and so does this.
 */
/*
 * Where one field lives in a typed cell, and what is stored there — a FrogletSlotKind. A typed layout holds
 * an Int as an int64_t rather than as a 16-byte uniform value, which halves a record's size and removes the
 * box on every write and the unbox on every read; an exact-width field is held at its own width.
 */
typedef struct FrogletFieldSlot {
    uint16_t offset;
    uint8_t kind;
    /* For FROGLET_RECORD, the record held inline at this offset, as its value struct; NULL for a scalar. */
    const struct FrogletRecordDef *record;
} FrogletFieldSlot;

/*
 * Where one part of a cell the Froglet-written back end lays out is, and how it is held. Most fields only ever hold values
 * of one kind, as that back end finds (Kinds.flet): such a part is the value's 8 bytes alone, and `tag` what those of its
 * kind have beside them (kind, auxiliary, variant), no bytes at all being null for a reference. A part that can hold
 * anything is a whole FrogletValue (FROGLET_PLACE_WIDE).
 */
typedef struct FrogletPlace {
    uint32_t tag;
    uint16_t offset;
} FrogletPlace;

#define FROGLET_PLACE_WIDE 0xFFFFFFFFu
/* An enum value's variant and whether it can be on a cycle stand in the byte below the highest of its address, which is
 * 0 in every address of a program (the highest is not on every system). */
#define FROGLET_PLACE_ENUM 0x80000000u

struct FrogletRecordDef {
    const char *name;
    int32_t field_count;
    const FrogletFieldCheck *field_checks;
    /*
     * Zero and NULL mean the uniform layout: fields are FrogletValue, in the flexible array. A typed layout
     * gives the cell's total size and where each field sits. Only records whose every field is a
     * non-nullable scalar, or a non-nullable record with a typed layout of its own held inline, get one,
     * which is what makes their release trivial — there is nothing in such a cell to release.
     */
    uint16_t cell_size;
    const FrogletFieldSlot *slots;
    /* The record's or enum's number among its module's types, for a test in place (fletllvm_mod_types); 0: none. */
    uint16_t order;
    /* A variant's number in its enum, which its values carry (FrogletValue.variant). */
    uint16_t variant;
    /* Whether a value of it can be on a cycle: the runtime then marks the ones it makes (FROGLET_AUX_CYCLIC). The C
     * backend, which marks them itself, leaves it false. */
    bool cyclic;
    /* Its place in froglet_definitions, for a program of short cells (FROGLET_SHORT_CELLS). */
    uint16_t number;
    /* Where each field is, when some take less than a FrogletValue; `cell_size` is then the cell's. NULL: see `slots`. */
    const FrogletPlace *places;
};

/*
 * FROGLET_SHORT_CELLS: a program the Froglet-written back end wrote. The header of its objects, records and enum values
 * takes 8 bytes: the count, the collector's state, and the number of the class or definition, its place in
 * froglet_definitions, instead of its address. Every file of the
 * runtime is compiled with it or none is. Without it, as for the C# compiler and for a frog older than it, the header has
 * the address and takes 16. Both are read through froglet_definition_of and froglet_class_of.
 */
#if defined(FROGLET_SHORT_CELLS)
#define FROGLET_DEFINITIONS 65536
/* Written before the program's first cell is made, by its main thread alone. 0: no definition. */
FROGLET_RT_DATA const void *froglet_definitions[FROGLET_DEFINITIONS];
/* The runtime's own, at their numbers; what makes the program's types numbers them after. */
FROGLET_RT_API void froglet_number_definitions(void);

/* The numbers of the runtime's own classes and definitions; those of a program's types come after them. */
enum {
    FROGLET_NUMBER_FUTURE = 1,
    FROGLET_NUMBER_FUTURE_LINK,
    FROGLET_NUMBER_WORKER,
    FROGLET_NUMBER_CHANNEL,
    FROGLET_NUMBER_WORKER_STEP,
    FROGLET_NUMBER_REFERENCE,
    FROGLET_NUMBER_CELL_BOX,
    FROGLET_NUMBER_JSON_DOCUMENT,
    FROGLET_NUMBER_JSON,
    FROGLET_NUMBER_ERROR,
    FROGLET_NUMBER_CONSTANT_ERROR,
    FROGLET_NUMBER_FOREIGN,
    FROGLET_NUMBER_FOREIGN_OPEN,
    FROGLET_NUMBER_HTTP_SERVER,
    FROGLET_NUMBER_HTTP_REQUEST,
    FROGLET_NUMBER_HTTP_RESPONSE,
    FROGLET_NUMBER_HTTP_EVENTS,
    /* std.webgl's, in a page library (fletllvm-webgl.h). */
    FROGLET_NUMBER_PAGE_ARRAY,
    FROGLET_NUMBER_PAGE_THING,
    FROGLET_NUMBER_PAGE_INFO,
    FROGLET_NUMBER_FIRST = 32
};
#define FROGLET_NUMBERED(name) .number = FROGLET_NUMBER_##name
#else
#define FROGLET_NUMBERED(name) .number = 0
#endif

/*
 * A record's header, named so that a generated cell with typed fields can declare it as its first member
 * and share this layout by construction rather than by assuming two structs agree.
 */
#if defined(FROGLET_SHORT_CELLS)
typedef struct FrogletRecordHeader {
    int32_t references;
    uint8_t collector;
    uint8_t reserved;
    uint16_t number;
} FrogletRecordHeader;
#else
typedef struct FrogletRecordHeader {
    int32_t references;
    /* Sixteen bits are plenty for a record's fields, and the two bytes they leave hold the cycle collector's
     * state for a record that can be on a cycle (native-objects); the header stays 16 bytes. */
    int16_t field_count;
    uint8_t collector;
    uint8_t reserved;
    union {
        const FrogletRecordDef *definition;
        /*
         * While a cell sits on a free list it is not a record, so its definition slot carries the link to
         * the next free cell instead. A union rather than a cast: it says what is happening, and it costs
         * nothing — a separate `next` pointer would add eight bytes to every live record, which is the one
         * thing this file is trying not to do.
         */
        struct FrogletRecord *pool_next;
    };
} FrogletRecordHeader;
#endif

typedef struct FrogletRecord {
    FrogletRecordHeader header;
    /* Only where the definition has no typed layout. A typed cell puts its fields here instead, at the
     * offsets the definition's slot table gives. */
    FrogletValue fields[];
} FrogletRecord;

static inline const FrogletRecordDef *froglet_definition_of(const FrogletRecord *record) {
#if defined(FROGLET_SHORT_CELLS)
    return (const FrogletRecordDef *)froglet_definitions[record->header.number];
#else
    return record->header.definition;
#endif
}

static inline int32_t froglet_field_count_of(const FrogletRecord *record) {
#if defined(FROGLET_SHORT_CELLS)
    return froglet_definition_of(record)->field_count;
#else
    return record->header.field_count;
#endif
}

static inline void froglet_header_define(FrogletRecordHeader *header, const FrogletRecordDef *definition) {
#if defined(FROGLET_SHORT_CELLS)
    header->number = definition->number;
#else
    header->field_count = (int16_t)definition->field_count;
    header->definition = definition;
#endif
}

/* The link of a cell on a free list to the next: its second word, which a header or a part had. */
static inline FrogletRecord **froglet_pool_link(FrogletRecord *cell) {
    return (FrogletRecord **)(void *)((char *)cell + 8);
}

/* What a cell takes at the least: a free one holds a link after its first word. */
#define FROGLET_SMALLEST_CELL 16u

/* The size of a cell. Declared here because the pool keys on it. */
static inline size_t froglet_record_size(int32_t field_count) {
    size_t size = sizeof(FrogletRecord) + (size_t)field_count * sizeof(FrogletValue);
    return size < FROGLET_SMALLEST_CELL ? FROGLET_SMALLEST_CELL : size;
}

/* A typed layout states its own size; the uniform one is computed from the field count. */
static inline size_t froglet_cell_size(const FrogletRecordDef *definition) {
    return definition->cell_size != 0
        ? (size_t)definition->cell_size
        : froglet_record_size(definition->field_count);
}

/*
 * A list: an identity, a version that iteration watches, and its elements laid out by their own type —
 * int64_t for a List<Int>, the record's value struct for a List<Point> — in one contiguous array. No element
 * is boxed and none holds a reference, which is what keeps lists in the reference-counted partition: a list
 * of scalars or of scalar records cannot form a cycle, so its count is exact.
 *
 * A list built from a literal holds its first elements inline, in the same allocation as the cell, so a
 * small list costs one block and comes from the pool like a record does. It moves to a separate array only
 * when it grows past that, which is the case `add` in a loop exists for.
 */
typedef struct FrogletListDef {
    const char *name;
    /* A FrogletSlotKind for a list of scalars — FROGLET_SLOT_FLOAT32 for a List<Float32>, whose items are
     * floats a native function can be handed as they are — or FROGLET_RECORD. */
    uint8_t element_kind;
    uint16_t element_size;
    const FrogletRecordDef *record;
    /* native-objects: elements are FrogletValue references, counted by the list (List<Shape>), and — when
     * the element type can reach back — the list can be on a reference cycle. Both false for scalars.
     * FROGLET_BY_ADDRESS: they are counted too, but each takes 8 bytes, all being of the one kind `element_tag` says. */
    uint8_t holds_references;
    bool cyclic;
    /* As FrogletPlace.tag. */
    uint32_t element_tag;
} FrogletListDef;

#define FROGLET_BY_ADDRESS 2

typedef struct FrogletList {
    /* First, at offset zero, exactly as in a record's header: retaining or releasing either kind of cell
     * touches the same word without knowing which it is. */
    int32_t references;
    int32_t version;
    int64_t count;
    int64_t capacity;
    void *items;
    const FrogletListDef *definition;
    /* How many elements fit inline after the cell, fixed at creation; it decides the block's size, and so
     * which pool the block goes back to. */
    int32_t inline_capacity;
    /* native-objects: the cycle collector's state, for a list that can be on a cycle. */
    uint8_t collector;
    uint8_t reserved[3];
} FrogletList;

/* ==== native-objects: cell layouts and collector entry points ===========================================
 *
 * Classes, function values and capture cells are the part of the heap that can form reference cycles
 * (FROGLET_SPEC.md §2.7): a class's `var` fields, a closure's captured cells and a mutable list can point back
 * at whatever holds them. Each is a counted cell like a record, and each that can actually reach back is marked
 * so that the cycle collector below — Bacon and Rajan's synchronous trial deletion — looks at it. A cell that
 * cannot reach back is never marked, and code made only of such cells never calls the collector.
 *
 * The mark lives in two places on purpose. A cell's header says whether it can be on a cycle; a value that
 * refers to it carries the same answer in its `auxiliary` byte (FROGLET_AUX_CYCLIC), so the release fast path
 * decides from a register whether a count that dropped without reaching zero needs remembering, and acyclic
 * code pays one never-taken branch for the existence of the collector. `auxiliary` is free on references: only
 * a Length, which is not a reference, gives it another meaning.
 * --------------------------------------------------------------------------------------------------------- */

#define FROGLET_AUX_CYCLIC 0x80u

/*
 * A value referring to a frame cell: an object or a closure the compiler proved never leaves the frame that
 * made it, stored in that frame's locals. It is not counted at all — retain and release return on this bit —
 * which is what lets clang see that nothing outside the frame ever learns its address, and keep its fields in
 * registers. The bit is set by the frame constructor and travels with every copy of the value.
 */
#define FROGLET_AUX_FRAME 0x40u

/* The collector's state byte: a colour in the low two bits, and whether the cell sits in the root buffer. */
#define FROGLET_COLOR_MASK 0x03u
#define FROGLET_BLACK 0x00u
#define FROGLET_GRAY 0x01u
#define FROGLET_PURPLE 0x03u
#define FROGLET_BUFFERED 0x04u

/* A capture cell is never a value, so it has no FrogletKind; the collector names it with this instead. */
#define FROGLET_CAPTURE_CELL 0xF0u
/* The same of the nodes a persistent list or map shares with others. */
#define FROGLET_VECTOR_NODE 0xF1u
#define FROGLET_CHAMP_NODE 0xF2u

typedef struct FrogletClassDef FrogletClassDef;

/* A method as the class table stores it. Each call site casts it back to the one type every class it can
 * reach implements it with, which the compiler checked; `void (*)(void)` is C's portable "any function". */
typedef void (*FrogletMethod)(void);

/*
 * A class: its name, the size of its cells, where its counted fields are, its methods by the unit's selector
 * numbers, and its `equals`, `hashCode` and `toString` hooks. Identity is the address, as for records.
 */
struct FrogletClassDef {
    const char *name;
    uint16_t cell_size;
    uint16_t reference_count;
    bool cyclic;
    const uint16_t *reference_offsets;
    const FrogletMethod *methods;
    bool (*equals)(FrogletValue self, FrogletValue other, FrogletStatus *status);
    /* The `toString` hook, which displaying an instance runs; NULL for a class without one, whose instances
     * the virtual machine displays with an identity number the native runtime does not keep. */
    FrogletValue (*to_string)(FrogletValue self, FrogletStatus *status);
    /* For a class extending Error, where its `code` and `message` fields are in the cell; 0 for any other
     * class (a field never starts at offset 0, where the header is). */
    uint16_t error_code;
    uint16_t error_message;
    /* native-strings-maps: the `hashCode` hook, which a map of keys of any kind runs (froglet-rt-text.h). */
    int64_t (*hash_code)(FrogletValue self, FrogletStatus *status);
    /*
     * A struct boxed into a dynamic value: its value struct, held in the cell at `value_offset`, laid out as
     * this typed record's members. A struct is a value, so two of one class without an `equals` hook are equal
     * when their fields are, hash by them, and display as `Name(field, ...)`, as the virtual machine's
     * AreObjectsEqual, GetObjectHashCode and GetObjectDisplayString treat a struct. NULL and 0 for a class.
     */
    const struct FrogletRecordDef *value_layout;
    uint16_t value_offset;
    /* The class's number among its module's types, those that extend it right after it; 0: none (fletllvm_mod_types). */
    uint16_t order;
    /* A struct whose cell holds every field as a FrogletValue (the Froglet-written back end's), at `reference_offsets`:
     * displayed by them, as one with a `value_layout`. */
    bool boxed_fields;
    /* Where each of its `place_count` fields is, when some take less than a FrogletValue (FrogletRecordDef.places), and the
     * tags of those at `reference_offsets`, which are then the counted ones only. NULL: each is a FrogletValue. */
    const FrogletPlace *places;
    const uint32_t *reference_tags;
    uint16_t place_count;
    /* Its place in froglet_definitions (FROGLET_SHORT_CELLS). */
    uint16_t number;
};

/* The `order` of the class whose instances hold what lives on the side of another language (fletllvm-foreign-rt.h): its
 * first method, a void (*)(FrogletObject *), lets that go when the last use of the instance is gone. They never cross to
 * another worker. */
#define FROGLET_CLASS_OF_FOREIGN 0xFFFEu
/* The `order` of a class whose instances are the virtual machine's native objects (a Json): they never cross to another
 * worker. */
#define FROGLET_CLASS_OF_HOST 0xFFFFu

/*
 * native-objects: an instance of a class extending Error, thrown. The native Error is a code, a message and a
 * site, as C strings the status can carry, so the instance is kept beside them: counted here until the entry
 * point returns, for whatever Error value names it — a handler's, the caught-error stack's — to reach it
 * again, with its code and message as UTF-8 for the status. See froglet_error_of_object.
 */
typedef struct FrogletErrorObject {
    FrogletValue value;
    const char *code;
    const char *message;
    char *owned_code;
    char *owned_message;
    struct FrogletErrorObject *next;
    /* How many hold it, once it is not in the thread's list (froglet_error_counted). */
    int64_t references;
} FrogletErrorObject;

/*
 * An object's header. Its fields follow, laid out by their declared types — an Int is an int64_t — base class
 * first, so a subclass's cell starts with its base's. 16 bytes, like a record's, and pooled the same way: the
 * class pointer sits where a record keeps its definition, which is where a free cell keeps its link.
 */
typedef struct FrogletObject {
    int32_t references;
    uint8_t collector;
    /* Set while this object's `equals` hook runs (bit 0), its `toString` (bit 1) or its `hashCode` (bit 2): a
     * hook running on its own receiver again is refused, as the virtual machine refuses it (FLET2601). */
    uint8_t hooks;
#if defined(FROGLET_SHORT_CELLS)
    uint16_t number;
#else
    uint16_t reserved;
    const FrogletClassDef *klass;
#endif
} FrogletObject;

static inline const FrogletClassDef *froglet_class_of(const FrogletObject *object) {
#if defined(FROGLET_SHORT_CELLS)
    return (const FrogletClassDef *)froglet_definitions[object->number];
#else
    return object->klass;
#endif
}

static inline void froglet_object_define(FrogletObject *object, const FrogletClassDef *klass) {
#if defined(FROGLET_SHORT_CELLS)
    object->number = klass->number;
#else
    object->reserved = 0;
    object->klass = klass;
#endif
}

/* A boxed struct's value struct, where its cell holds it (FrogletClassDef.value_layout). */
static inline const char *froglet_struct_members(FrogletValue value) {
    const FrogletObject *object = (const FrogletObject *)value.payload.reference;
    return (const char *)object + froglet_class_of(object)->value_offset;
}

/*
 * A captured variable's shared cell. A closure holds the cell, not the value, so a write through either side
 * is seen by both, and a loop that declares the variable gets a fresh cell per iteration, exactly as the
 * virtual machine's FreshLocalCell does. A cell whose variable is only ever one scalar type holds that scalar;
 * one that can hold a reference holds a FrogletValue and is the only kind of cell that can be on a cycle.
 */
typedef struct FrogletCell {
    int32_t references;
    uint8_t collector;
    bool dynamic;
    uint16_t reserved;
    union {
        FrogletValue value;
        int64_t i64;
        double f64;
        bool b;
    } as;
} FrogletCell;

typedef struct FrogletClosure FrogletClosure;

/*
 * A function that can be a value: how many arguments it takes, how many cells it captures, its signature —
 * interned per unit, so a `fun(Int): Int` contract is a pointer comparison — and the entry every unknown call
 * goes through, which checks and unboxes the arguments and boxes the result.
 */
typedef struct FrogletFunctionDef {
    const char *name;
    const char *signature;
    int32_t parameter_count;
    int32_t capture_count;
    FrogletValue (*invoke)(FrogletClosure *closure, const FrogletValue *arguments, FrogletStatus *status);
    /*
     * The same call with its arguments and result in their C types, for a call whose target is statically
     * this signature: a value of a function type satisfies exactly that signature, so its parameters are
     * those C types. NULL where the signature has none the unit can use; each call site casts it back.
     */
    FrogletMethod typed;
} FrogletFunctionDef;

struct FrogletClosure {
    int32_t references;
    uint8_t collector;
    uint8_t reserved[3];
    const FrogletFunctionDef *definition;
    /* The definition's typed entry, copied into the closure: one load from a frame closure rather than two,
     * which is the difference between clang inlining a call through it and leaving it indirect. */
    FrogletMethod typed;
    FrogletCell *captures[];
};

/* The classes a class contract accepts: the named class and every class the compiler found assignable to it. */
typedef struct FrogletClassSet {
    int32_t count;
    const FrogletClassDef *const *classes;
} FrogletClassSet;

static inline bool froglet_class_set_contains(const FrogletClassSet *set, const FrogletClassDef *klass) {
    for (int32_t index = 0; index < set->count; index++)
        if (set->classes[index] == klass)
            return true;
    return false;
}

/* Defined in froglet-rt.c: remembering a cell whose count dropped, collecting, and freeing a dead cell of a
 * kind the inline fast path does not handle itself. */
FROGLET_RT_API void froglet_cycle_candidate(void *cell, uint8_t type);
/* The cycle collector's state byte of a cell of any kind; defined once every cell layout is known, at the end of
 * this header. */
static inline FROGLET_ALWAYS_INLINE uint8_t *froglet_collector_state(void *cell, uint8_t type);
/*
 * A count that dropped without reaching zero on a cell that can be on a cycle. A cell already purple is already in
 * the root buffer and nothing changes, which is nearly every call (FletVm on the objects kernel: 7.28 million of
 * 7.42 million): that test is made here, inline, and only the rest goes to froglet_cycle_candidate.
 */
static inline FROGLET_ALWAYS_INLINE void froglet_cycle_note(void *cell, uint8_t type) {
    if ((*froglet_collector_state(cell, type) & FROGLET_COLOR_MASK) != FROGLET_PURPLE)
        froglet_cycle_candidate(cell, type);
}
FROGLET_RT_API void froglet_collect_cycles(void);
FROGLET_RT_API void froglet_release_dead(FrogletValue value);
FROGLET_RT_API void froglet_cell_dead(FrogletCell *cell);
FROGLET_RT_DATA FROGLET_RT_TLS size_t froglet_cycle_root_count;
/* Whether a persistent collection of the program can be on a cycle, set before the program runs: those that hold values of
 * any kind are then marked, and their nodes remembered like any other cell. False where the types say that none can. */
FROGLET_RT_DATA bool froglet_persistent_cycles;

/* std.now(): seconds of a monotonic clock since this runtime first read it, as the virtual machine's FletClock.System
 * counts from its first use. Defined in froglet-rt.c. */
FROGLET_RT_API double froglet_clock_now(void);

#ifdef FROGLET_TRACK_ALLOCATIONS
/* Cells remembered as possible cycle roots, and collections run: zero for code that cannot form a cycle. */
FROGLET_RT_DATA FROGLET_RT_TLS uint64_t froglet_cycle_candidates;
FROGLET_RT_DATA FROGLET_RT_TLS uint64_t froglet_cycle_collections;
#endif

/* ==== end native-objects (early declarations) ============================================================ */

#define FROGLET_OUT_OF_MEMORY "FLET9030"
#define FROGLET_FIELD_CONTRACT "FLET2005"
/* A failed `value as T`: the value is not a T at run time. */
#define FROGLET_CAST_FAILED "FLET2012"

/*
 * Checked narrowing between numeric widths. The virtual machine holds every integer as 64 bits and checks
 * an exact-width contract — a parameter, a typed local, an extern's argument — against the value's range,
 * failing with FLET2005; these do the same check where C would otherwise wrap silently. Widening never
 * fails and is a plain cast, so it needs no helper.
 */
#define FROGLET_DEFINE_NARROW(SUFFIX, TYPE, MIN, MAX, NAME)                                        \
    static inline TYPE froglet_narrow_##SUFFIX(int64_t value, FrogletStatus *status) {            \
        if (value < (int64_t)(MIN) || value > (int64_t)(MAX)) {                                    \
            froglet_fail(status, FROGLET_FIELD_CONTRACT, "Expected a value of type '" NAME "'."); \
            return 0;                                                                               \
        }                                                                                           \
        return (TYPE)value;                                                                         \
    }

FROGLET_DEFINE_NARROW(i8, int8_t, INT8_MIN, INT8_MAX, "Int8")
FROGLET_DEFINE_NARROW(i16, int16_t, INT16_MIN, INT16_MAX, "Int16")
FROGLET_DEFINE_NARROW(i32, int32_t, INT32_MIN, INT32_MAX, "Int32")
FROGLET_DEFINE_NARROW(u8, uint8_t, 0, UINT8_MAX, "UInt8")
FROGLET_DEFINE_NARROW(u16, uint16_t, 0, UINT16_MAX, "UInt16")
FROGLET_DEFINE_NARROW(u32, uint32_t, 0, UINT32_MAX, "UInt32")

static inline uint64_t froglet_narrow_u64(int64_t value, FrogletStatus *status) {
    if (value < 0) {
        froglet_fail(status, FROGLET_FIELD_CONTRACT, "Expected a value of type 'UInt64'.");
        return 0;
    }
    return (uint64_t)value;
}

/* A UInt64 read as a signed integer: one above Int64's range is the contract failure a narrowing is. */
static inline int64_t froglet_narrow_i64_from_u64(uint64_t value, FrogletStatus *status) {
    if (value > (uint64_t)INT64_MAX) {
        froglet_fail(status, FROGLET_FIELD_CONTRACT, "Expected a value of type 'Int64'.");
        return 0;
    }
    return (int64_t)value;
}

/* A Float32 holds any value of float's range, and infinities and NaN, exactly as the VM's contract does. */
static inline float froglet_narrow_f32(double value, FrogletStatus *status) {
    if (isfinite(value) && (value > FLT_MAX || value < -FLT_MAX)) {
        froglet_fail(status, FROGLET_FIELD_CONTRACT, "Expected a value of type 'Float32'.");
        return 0.0f;
    }
    return (float)value;
}

/*
 * Allocation accounting, for measuring against the .NET floor. Off unless asked for, so a measurement run
 * and a timing run are not the same build: a counter in the allocation path is cheap but it is not free,
 * and a figure taken with it on would be a figure of the instrument.
 */
#ifdef FROGLET_TRACK_ALLOCATIONS
FROGLET_RT_DATA FROGLET_RT_TLS uint64_t froglet_allocated_bytes;
FROGLET_RT_DATA FROGLET_RT_TLS uint64_t froglet_live_cells;
FROGLET_RT_DATA FROGLET_RT_TLS uint64_t froglet_reused_cells;
/* Bytes taken from the system, which a reused cell does not add to: the two counters answer different
 * questions, one about the allocator's traffic and one about a record's footprint. */
#define FROGLET_ON_ALLOCATE(SIZE) do { froglet_allocated_bytes += (uint64_t)(SIZE); } while (0)
#define FROGLET_ON_REUSE() do { froglet_reused_cells++; } while (0)
#define FROGLET_ON_LIVE() do { froglet_live_cells++; } while (0)
#define FROGLET_ON_DEAD() do { froglet_live_cells--; } while (0)
/* The leak registry (froglet-rt.c): which cell is alive, of what type, born when. */
FROGLET_RT_API void froglet_leak_born(void *cell, const char *type);
FROGLET_RT_API void froglet_leak_died(void *cell);
#define FROGLET_ON_BORN(CELL, TYPE) froglet_leak_born((void *)(CELL), (TYPE))
#define FROGLET_ON_DIED(CELL) froglet_leak_died((void *)(CELL))
/* Reference-count traffic and cells born, for profiling which optimization a kernel would gain from. */
FROGLET_RT_DATA FROGLET_RT_TLS uint64_t froglet_profile_retains;
FROGLET_RT_DATA FROGLET_RT_TLS uint64_t froglet_profile_releases;
FROGLET_RT_DATA FROGLET_RT_TLS uint64_t froglet_profile_born;
#define FROGLET_ON_RC(COUNTER) do { (COUNTER)++; } while (0)
#else
#define FROGLET_ON_ALLOCATE(SIZE) ((void)0)
#define FROGLET_ON_REUSE() ((void)0)
#define FROGLET_ON_LIVE() ((void)0)
#define FROGLET_ON_DEAD() ((void)0)
#define FROGLET_ON_BORN(CELL, TYPE) ((void)0)
#define FROGLET_ON_DIED(CELL) ((void)0)
#define FROGLET_ON_RC(COUNTER) ((void)0)
#endif

/* ------------------------------------------------------------------------------------------------------
 * The cell pool.
 *
 * A record's cost is not its size alone but what it takes to get one. With the fields laid out by their
 * declared types, a hand-written version of the benchmark kernel measured 16.69 ms through calloc/free and
 * 1.02 ms over a free list — so the allocator, not the representation, is what stands between this runtime
 * and being faster than hand-written C#. (With the uniform 16-byte value still in place it is a third of
 * the cost rather than nearly all of it; both have to go.)
 *
 * A free list per field count, because that is what makes two cells interchangeable: same arity, same size.
 * Cells are handed back rather than freed, up to a cap per class, after which they go back to the system —
 * a pool that never gives anything back is a memory leak with a nicer name, and the cap is what makes the
 * high-water mark a bound instead of a hope.
 *
 * One thread. Froglet already states that a runtime belongs to the thread that drains its scheduler, so the
 * lists need no locking; that is a constraint this file now relies on rather than one it introduces, and it
 * is worth knowing it is relied upon. Replacing malloc with a list that is not thread-safe would otherwise
 * be a quiet change to what the runtime promises. With workers (FROGLET_RT_WORKERS) the lists are per thread,
 * so the same holds for each worker: a cell freed on a thread goes back to that thread's lists.
 * ------------------------------------------------------------------------------------------------------ */

/*
 * Cells are pooled by their size in eight-byte steps, not by field count: a typed two-field record is 32
 * bytes where a uniform one is 48, so arity no longer tells you whether two cells are interchangeable.
 * Sixteen classes reach 128 bytes, which covers a record of fourteen uniform fields.
 */
#define FROGLET_POOL_CLASSES 17
/* The default cap per class; a world's setting (FrogletWorldConfig.pool_capacity, FROGLET_POOL_CAPACITY in the
 * environment) replaces it at run time, through froglet_pool_capacity. */
#ifndef FROGLET_POOL_CAPACITY
#define FROGLET_POOL_CAPACITY 256
#endif

FROGLET_RT_DATA FROGLET_RT_TLS FrogletRecord *froglet_pool[FROGLET_POOL_CLASSES];
FROGLET_RT_DATA FROGLET_RT_TLS int32_t froglet_pool_depth[FROGLET_POOL_CLASSES];

/* The pool class for a size, or FROGLET_POOL_CLASSES when the cell is too large to pool. */
static inline int32_t froglet_pool_class(size_t size) {
    size_t steps = (size + 7u) / 8u;
    return steps < FROGLET_POOL_CLASSES ? (int32_t)steps : FROGLET_POOL_CLASSES;
}

/*
 * What a fresh cell of `size` bytes is allocated with: its whole pool class, since a pooled cell is handed to any
 * request of the class. A List<UInt8> of 21 elements is 69 bytes; allocated as 69 and pooled, it came back for a
 * 72-byte String, whose last three bytes were past the block.
 */
static inline size_t froglet_pool_bytes(size_t size) {
    return (size + 7u) & ~(size_t)7u;
}

/* Defined in froglet-rt.c; identifies the runtime a generated unit was built against. */
FROGLET_RT_API const char *froglet_runtime_version(void);

/* Hands every pooled cell back to the system. For a host shutting a runtime down, or measuring. */
FROGLET_RT_API void froglet_pool_drain(void);

/* A value was to be put in a place that never holds one of its kind: the program was compiled wrong, and stops. */
#if defined(__GNUC__) || defined(__clang__)
__attribute__((noreturn, cold))
#endif
FROGLET_RT_API void froglet_place_broken(void);

/* Whether a place can hold what has a count. */
static inline bool froglet_place_counted(uint32_t tag) {
    return (tag & 0xFFu) >= (uint32_t)FROGLET_RECORD;
}

/* The value in a place of tag `tag`, at `at`: borrowed. */
static inline FrogletValue froglet_place_read(const void *at, uint32_t tag) {
    FrogletValue value;
    if (tag == FROGLET_PLACE_WIDE) {
        memcpy(&value, at, sizeof value);
        return value;
    }
    uint64_t bits;
    memcpy(&bits, at, sizeof bits);
    if (bits == 0 && froglet_place_counted(tag)) {
        tag = 0;
    } else if (tag & FROGLET_PLACE_ENUM) {
        uint32_t beside = (uint32_t)(bits >> 48) & 0xFFu;
        tag = (tag & 0xFFu) | (beside & 0x80u) << 8 | (beside & 0x7Fu) << 16;
        bits &= ~((uint64_t)0xFFu << 48);
    }
    memset(&value, 0, sizeof value);
    value.payload.bits = bits;
    value.kind = (uint8_t)tag;
    value.auxiliary = (uint8_t)(tag >> 8);
    value.variant = (uint16_t)(tag >> 16);
    return value;
}

/* Puts `value` in such a place, with no regard for the counts of what was there or of `value`. */
static inline void froglet_place_write(void *at, uint32_t tag, FrogletValue value) {
    if (tag == FROGLET_PLACE_WIDE) {
        memcpy(at, &value, sizeof value);
        return;
    }
    uint64_t bits = value.payload.bits;
    if (value.kind == FROGLET_NULL && froglet_place_counted(tag))
        bits = 0;
    else if (value.kind != (tag & 0xFFu) || ((tag & FROGLET_PLACE_ENUM) && value.variant > 0x7Fu))
        froglet_place_broken();
    else if (tag & FROGLET_PLACE_ENUM)
        bits |= (uint64_t)(value.variant | (value.auxiliary & 0x80u)) << 48;
    memcpy(at, &bits, sizeof bits);
}

/* Null in a place that can hold a reference. */
static inline void froglet_place_clear(void *at, uint32_t tag) {
    memset(at, 0, tag == FROGLET_PLACE_WIDE ? sizeof(FrogletValue) : sizeof(uint64_t));
}

/* Field `index` of a record or an enum value that has no `slots`: borrowed, and put there (froglet_place_write). */
static inline FrogletValue froglet_record_part(const FrogletRecord *record, int32_t index) {
    const FrogletPlace *places = froglet_definition_of(record)->places;
    return places == NULL ? record->fields[index]
        : froglet_place_read((const char *)record + places[index].offset, places[index].tag);
}

static inline void froglet_record_set_part(FrogletRecord *record, int32_t index, FrogletValue value) {
    const FrogletPlace *places = froglet_definition_of(record)->places;
    if (places == NULL)
        record->fields[index] = value;
    else
        froglet_place_write((char *)record + places[index].offset, places[index].tag, value);
}

/* The `index`th counted field of an object (FrogletClassDef.reference_offsets): the same, and emptied. */
static inline uint32_t froglet_reference_tag(const FrogletClassDef *klass, uint16_t index) {
    return klass->reference_tags == NULL ? FROGLET_PLACE_WIDE : klass->reference_tags[index];
}

static inline FrogletValue froglet_reference_part(const FrogletObject *object, uint16_t index) {
    const FrogletClassDef *klass = froglet_class_of(object);
    return froglet_place_read((const char *)object + klass->reference_offsets[index], froglet_reference_tag(klass, index));
}

static inline void froglet_reference_set(FrogletObject *object, uint16_t index, FrogletValue value) {
    const FrogletClassDef *klass = froglet_class_of(object);
    froglet_place_write((char *)object + klass->reference_offsets[index], froglet_reference_tag(klass, index), value);
}

static inline void froglet_reference_clear(FrogletObject *object, uint16_t index) {
    const FrogletClassDef *klass = froglet_class_of(object);
    froglet_place_clear((char *)object + klass->reference_offsets[index], froglet_reference_tag(klass, index));
}

/* A counted element of a list (FrogletListDef.holds_references), at `at`: borrowed, and put there with no regard for the
 * counts of what was there or of `value`. */
static inline uint32_t froglet_element_tag(const FrogletListDef *definition) {
    return definition->holds_references == FROGLET_BY_ADDRESS ? definition->element_tag : FROGLET_PLACE_WIDE;
}

static inline FrogletValue froglet_element_lent(const FrogletListDef *definition, const void *at) {
    return froglet_place_read(at, froglet_element_tag(definition));
}

static inline void froglet_element_put(const FrogletListDef *definition, void *at, FrogletValue value) {
    froglet_place_write(at, froglet_element_tag(definition), value);
}

/* The same for element `index` of a list. */
static inline FrogletValue froglet_list_lent(const FrogletList *list, int64_t index) {
    const FrogletListDef *definition = list->definition;
    return froglet_element_lent(definition, (const char *)list->items + (size_t)index * definition->element_size);
}

static inline void froglet_list_put(FrogletList *list, int64_t index, FrogletValue value) {
    const FrogletListDef *definition = list->definition;
    froglet_element_put(definition, (char *)list->items + (size_t)index * definition->element_size, value);
}

static inline FrogletValue froglet_null(void) {
    FrogletValue value;
    value.payload.bits = 0;
    value.kind = FROGLET_NULL;
    value.auxiliary = 0;
    value.variant = 0;
    return value;
}

static inline FrogletValue froglet_from_bool(bool source) {
    FrogletValue value = froglet_null();
    value.payload.bits = source ? 1u : 0u;
    value.kind = FROGLET_BOOL;
    return value;
}

static inline FrogletValue froglet_from_i64(int64_t source) {
    FrogletValue value = froglet_null();
    value.payload.bits = (uint64_t)source;
    value.kind = FROGLET_INTEGER;
    return value;
}

/* Bit reinterpretation through memcpy, which every compiler folds away and which type punning does not
 * licence: reading a double through a uint64_t* is undefined, and the optimiser is allowed to act on that. */
static inline FrogletValue froglet_from_f64(double source) {
    FrogletValue value = froglet_null();
    memcpy(&value.payload.bits, &source, sizeof source);
    value.kind = FROGLET_FLOAT;
    return value;
}

static inline FrogletValue froglet_from_length(double magnitude, uint8_t unit) {
    FrogletValue value = froglet_null();
    memcpy(&value.payload.bits, &magnitude, sizeof magnitude);
    value.kind = FROGLET_LENGTH;
    value.auxiliary = unit;
    return value;
}

static inline FrogletValue froglet_from_length_unit(uint8_t unit) {
    FrogletValue value = froglet_null();
    value.payload.bits = (uint64_t)unit;
    value.kind = FROGLET_LENGTH_UNIT;
    return value;
}

static inline bool froglet_as_bool(FrogletValue value) { return value.payload.bits != 0; }

static inline int64_t froglet_as_i64(FrogletValue value) { return (int64_t)value.payload.bits; }

static inline double froglet_as_f64(FrogletValue value) {
    double result;
    memcpy(&result, &value.payload.bits, sizeof result);
    return result;
}

static inline double froglet_length_value(FrogletValue value) { return froglet_as_f64(value); }

static inline uint8_t froglet_length_unit(FrogletValue value) { return value.auxiliary; }

/*
 * Every kind from FROGLET_RECORD to FROGLET_ERROR is a counted cell, and so is every collection kind: two range
 * tests, which every retain and release starts with, where a test per kind was nine compares and branches.
 */
static inline FROGLET_ALWAYS_INLINE bool froglet_is_reference(FrogletValue value) {
    _Static_assert(FROGLET_RECORD == 4 && FROGLET_LIST == 5 && FROGLET_STRING == 6 && FROGLET_MAP == 7 &&
        FROGLET_ENUM == 8 && FROGLET_OBJECT == 9 && FROGLET_FUNCTION == 10 && FROGLET_ERROR == 11,
        "froglet_is_reference reads the counted kinds as one range");
    return (unsigned)value.kind - (unsigned)FROGLET_RECORD <= (unsigned)(FROGLET_ERROR - FROGLET_RECORD) ||
        (unsigned)value.kind - (unsigned)FROGLET_SET <= (unsigned)(FROGLET_SLOT_MAP - FROGLET_SET);
}

/* The count and the definition of a collection of froglet-rt-collections.h, whatever its kind. */
static inline int64_t froglet_collection_count(FrogletValue value);
static inline const void *froglet_collection_definition(FrogletValue value);
static inline bool froglet_map_def_matches(FrogletValue value, const void *want);
/* Structural equality of two persistent collections of the same kind, as FletValue.Equals compares them. */
FROGLET_MAYBE_UNUSED static bool froglet_persistent_equals(FrogletValue left, FrogletValue right);

/*
 * What is done with a collection of a kind that few programs have, a Deque and those after it: a program names these
 * functions only where it makes an empty one (froglet_family_used), and the linker leaves them out of any other.
 * froglet_families has them by kind, from FROGLET_DEQUE on: there is no value of a kind whose place is still NULL.
 */
typedef struct FrogletFamily {
    void (*release)(FrogletValue value);
    /* Of the collection's cell, or of one of the nodes a persistent one is made of. */
    void (*visit)(void *cell, uint8_t type, bool cyclic_only, void (*visit)(void *context, void *cell, uint8_t type), void *context);
    void (*free_cell)(void *cell, uint8_t type);
    void (*display)(void *display, FrogletValue value, int depth);
    /* NULL for a collection that can be changed: it is compared by identity, and is no key. */
    bool (*equals)(FrogletValue left, FrogletValue right);
    uint64_t (*hash)(FrogletValue value);
    /* Reads one that another worker sent (froglet-rt.c, froglet_read_value); NULL for a persistent one, and without workers. */
    FrogletValue (*read)(void *reader, uint8_t auxiliary, FrogletStatus *status);
} FrogletFamily;

FROGLET_RT_DATA const FrogletFamily *froglet_families[FROGLET_SLOT_MAP - FROGLET_DEQUE + 1];
FROGLET_RT_DATA const FrogletFamily froglet_family_deque;
FROGLET_RT_DATA const FrogletFamily froglet_family_queue;
FROGLET_RT_DATA const FrogletFamily froglet_family_vector;
FROGLET_RT_DATA const FrogletFamily froglet_family_champ;
FROGLET_RT_DATA const FrogletFamily froglet_family_sorted_set;
FROGLET_RT_DATA const FrogletFamily froglet_family_sorted_map;
FROGLET_RT_DATA const FrogletFamily froglet_family_slots;

#define FROGLET_IS_FAMILY_KIND(KIND) ((unsigned)(KIND) - (unsigned)FROGLET_DEQUE <= (unsigned)(FROGLET_SLOT_MAP - FROGLET_DEQUE))

/* Stops the program, saying so: a collection was made without froglet_family_used, which is a mistake of this runtime. */
FROGLET_RT_API void froglet_family_missing(void);

static inline const FrogletFamily *froglet_family_of(uint8_t kind) {
    const FrogletFamily *family = froglet_families[kind - FROGLET_DEQUE];
    if (family == NULL)
        froglet_family_missing();
    return family;
}

/* Every function that makes a collection from nothing says so first. Any thread may: they all write the same. */
static inline void froglet_family_used(uint8_t kind, const FrogletFamily *family) {
    if (froglet_families[kind - FROGLET_DEQUE] != family)
        froglet_families[kind - FROGLET_DEQUE] = family;
}

static inline FrogletList *froglet_as_list(FrogletValue value) { return (FrogletList *)value.payload.reference; }

/* The count both kinds of cell keep first. A pointer to a struct converts to a pointer to its first member. */
static inline int32_t *froglet_references_of(FrogletValue value) { return (int32_t *)value.payload.reference; }

static inline FrogletRecord *froglet_as_record(FrogletValue value) {
    return (FrogletRecord *)value.payload.reference;
}

/* Retains a value that is about to be stored in a second place. A scalar has nothing to retain. */
static inline FROGLET_ALWAYS_INLINE FrogletValue froglet_retain(FrogletValue value) {
    /* native-objects: a frame cell is not counted; see FROGLET_AUX_FRAME. */
    if (froglet_is_reference(value) && !(value.auxiliary & FROGLET_AUX_FRAME)) {
        FROGLET_ON_RC(froglet_profile_retains);
        (*froglet_references_of(value))++;
    }
    return value;
}

/*
 * What frees a dead cell is a function of each file that includes this header, or with FROGLET_FREES_HERE one of this file that others
 * call too, which define FROGLET_FREES_ELSEWHERE: fletllvm-inline.c, whose functions go to every unit of a program, else had the
 * 7 KB of them in each.
 */
#if !defined(FROGLET_FREES_HERE) && !defined(FROGLET_FREES_ELSEWHERE)
#define FROGLET_FREES FROGLET_MAYBE_UNUSED static
#elif defined(__GNUC__) && !defined(_WIN32)
#define FROGLET_FREES __attribute__((visibility("hidden")))
#else
#define FROGLET_FREES
#endif

FROGLET_FREES void froglet_release_cell(FrogletRecord *record);
FROGLET_FREES void froglet_release_list(FrogletList *list);
/* Frees a string or a map whose count reached zero; froglet-rt-text.h. */
FROGLET_FREES void froglet_release_text_or_map(FrogletValue value);
FROGLET_FREES void froglet_release_rest(FrogletValue value);
/* Ordinal string equality, for froglet_equals; froglet-rt-text.h. */
static inline bool froglet_text_equal(FrogletValue left, FrogletValue right);

/* Gives back an Error cell's hold on its texts. */
FROGLET_MAYBE_UNUSED static void froglet_error_cell_end(FrogletRecord *record);

/*
 * Releases what a slot holds and empties it. Emptying matters: the generated C releases every slot it
 * declared at one epilogue, whatever path reached it, and that is only safe if a release is idempotent.
 *
 * Split into an inline fast path and an out-of-line slow path, and the split is measured rather than
 * stylistic. The fast path — not a reference, or a count that does not reach zero — is a few instructions
 * and must inline everywhere. When the whole release was one recursive function, clang would not inline
 * it, the address of every released local escaped into a call, and a local that only ever held null could
 * no longer be proven null: the record kernel carried four real calls an iteration for variables nothing
 * ever wrote. Freeing a cell, which walks its fields, is the rare case and lives out of line.
 *
 * With FROGLET_RELEASE_APART, a runtime's file, what comes after the count is one call (froglet_release_rest): written at each
 * of its hundreds of releases, the choice of what frees the cell was a tenth of the runtime.
 */
static inline FROGLET_ALWAYS_INLINE void froglet_release(FrogletValue *slot) {
    FrogletValue value = *slot;
    *slot = froglet_null();
    if (!froglet_is_reference(value) || (value.auxiliary & FROGLET_AUX_FRAME))
        return;
    FROGLET_ON_RC(froglet_profile_releases);
#ifdef FROGLET_RELEASE_APART
    if (--*froglet_references_of(value) <= 0 || (value.auxiliary & FROGLET_AUX_CYCLIC))
        froglet_release_rest(value);
    return;
#endif
    if (--*froglet_references_of(value) > 0) {
        /* native-objects: a count that dropped without reaching zero may have left a cycle behind. Only a
         * cell that can be on one is remembered, and only those carry the mark. */
        if (value.auxiliary & FROGLET_AUX_CYCLIC)
            froglet_cycle_note(value.payload.reference, value.kind);
        return;
    }
    if (value.kind == FROGLET_LIST)
        froglet_release_list(froglet_as_list(value));
    else if (value.kind == FROGLET_RECORD || value.kind == FROGLET_ENUM || value.kind == FROGLET_ERROR)
        /* A boxed Error is a record-layout cell, released like one. */
        froglet_release_cell(froglet_as_record(value));
    else if (value.kind == FROGLET_STRING || value.kind == FROGLET_MAP)
        froglet_release_text_or_map(value);
    else
        froglet_release_dead(value);
}

FROGLET_FREES void froglet_release_child(FrogletValue child);
#ifndef FROGLET_FREES_ELSEWHERE
/* The rest of a release, once the count is one less: a cell that is dead, or that can be on a cycle. */
FROGLET_FREES void froglet_release_rest(FrogletValue value) {
    if (*froglet_references_of(value) > 0) {
        if (value.auxiliary & FROGLET_AUX_CYCLIC)
            froglet_cycle_note(value.payload.reference, value.kind);
    } else if (value.kind == FROGLET_LIST) {
        froglet_release_list(froglet_as_list(value));
    } else if (value.kind == FROGLET_RECORD || value.kind == FROGLET_ENUM || value.kind == FROGLET_ERROR) {
        froglet_release_cell(froglet_as_record(value));
    } else if (value.kind == FROGLET_STRING || value.kind == FROGLET_MAP) {
        froglet_release_text_or_map(value);
    } else {
        froglet_release_dead(value);
    }
}

/*
 * native-objects: releases one count a dying cell held, from the slow path. Not froglet_release, for the
 * reason given above it: the fast path must stay out of any cycle of calls so clang keeps inlining it.
 */
FROGLET_FREES void froglet_release_child(FrogletValue child) {
    if (!froglet_is_reference(child) || (child.auxiliary & FROGLET_AUX_FRAME))
        return;
    if (--*froglet_references_of(child) > 0) {
        if (child.auxiliary & FROGLET_AUX_CYCLIC)
            froglet_cycle_note(child.payload.reference, child.kind);
        return;
    }
    /* A dying child that can hold references goes through the world's queue (froglet_release_dead), not by
     * recursion: a chain nested through a list, a map or a record's field would otherwise take one frame per link. */
    if (child.kind == FROGLET_STRING)
        froglet_release_text_or_map(child);
    else
        froglet_release_dead(child);
}

/*
 * Frees a cell whose count has reached zero, and whatever that frees in turn. A chain through the last field is
 * walked here, in a loop; any other field whose record dies is queued on the world (froglet_release_dead) and freed
 * after, so no chain, through whichever field, recurses once per link and overflows the stack in the one place a
 * program has already finished with the data.
 */
FROGLET_FREES void froglet_release_cell(FrogletRecord *record) {
    while (record != NULL) {
        FrogletRecord *next = NULL;
        const FrogletRecordDef *definition = froglet_definition_of(record);
        int32_t field_count = froglet_field_count_of(record);

        /* A typed layout holds only non-nullable scalars, so there is nothing in it to release. The
         * fields of a uniform one are decremented here rather than through froglet_release: calling the
         * fast path from the slow one made the two mutually recursive, and clang will not inline a
         * function caught in a cycle — so every release in every generated function was a real call. */
        if (definition->slots == NULL) {
            const FrogletPlace *places = definition->places;
            for (int32_t index = 0; index < field_count; index++) {
                FrogletValue field;
                if (places == NULL) {
                    field = record->fields[index];
                    record->fields[index] = froglet_null();
                } else {
                    if (!froglet_place_counted(places[index].tag))
                        continue;
                    char *at = (char *)record + places[index].offset;
                    field = froglet_place_read(at, places[index].tag);
                    froglet_place_clear(at, places[index].tag);
                }
                /* native-objects: anything but a record — a list, an object, a function — is released by
                 * the general child path, which also remembers a cyclic count that did not reach zero. */
                if (field.kind != FROGLET_RECORD) {
                    froglet_release_child(field);
                    continue;
                }
                if (--*froglet_references_of(field) != 0) {
                    if (field.auxiliary & FROGLET_AUX_CYCLIC)
                        froglet_cycle_note(field.payload.reference, field.kind);
                    continue;
                }
                /* The last field continues the loop; another is queued. */
                if (index + 1 == field_count)
                    next = froglet_as_record(field);
                else
                    froglet_release_dead(field);
            }
            /* A size of its own and no slots: a boxed Error. */
            if (definition->cell_size != 0 && places == NULL)
                froglet_error_cell_end(record);
        }

        /* native-objects: a cell the cycle collector still lists is left for it to free, coloured black —
         * its buffer would otherwise point at a cell already reused. */
        if (record->header.collector & FROGLET_BUFFERED) {
            record->header.collector = FROGLET_BUFFERED | FROGLET_BLACK;
            record = next;
            continue;
        }

        /* The cell goes back on its free list rather than to the system, up to the cap. Past the cap it is
         * freed, so a program that builds a burst of records does not hold the peak for ever. */
        FROGLET_ON_DEAD();
        FROGLET_ON_DIED(record);
        int32_t pool_class = froglet_pool_class(froglet_cell_size(definition));
        if (pool_class < FROGLET_POOL_CLASSES &&
                froglet_pool_depth[pool_class] < froglet_pool_capacity) {
            *froglet_pool_link(record) = froglet_pool[pool_class];
            froglet_pool[pool_class] = record;
            froglet_pool_depth[pool_class]++;
        } else {
            froglet_mem_free(record);
        }
        record = next;
    }
}
#endif

static inline size_t froglet_list_block_size(const FrogletListDef *definition, int64_t inline_capacity) {
    return sizeof(FrogletList) + (size_t)inline_capacity * definition->element_size;
}

#ifndef FROGLET_FREES_ELSEWHERE
/*
 * Frees a list whose count reached zero. Its elements hold no references, so there is nothing to walk: the
 * separate array goes back to the system if the list grew into one, and the cell to its pool.
 */
FROGLET_FREES void froglet_release_list(FrogletList *list) {
    /* native-objects: a list of references gives each element its count back. */
    if (list->definition->holds_references) {
        int64_t count = list->count;
        list->count = 0;
        if (list->definition->holds_references == FROGLET_BY_ADDRESS) {
            uint64_t *items = (uint64_t *)list->items;
            uint32_t tag = list->definition->element_tag;
            for (int64_t index = 0; index < count; index++) {
                FrogletValue item = froglet_place_read(&items[index], tag);
                items[index] = 0;
                froglet_release_child(item);
            }
        } else {
            FrogletValue *items = (FrogletValue *)list->items;
            for (int64_t index = 0; index < count; index++) {
                FrogletValue item = items[index];
                items[index] = froglet_null();
                froglet_release_child(item);
            }
        }
    }
    if (list->items != (void *)(list + 1))
        froglet_mem_free(list->items);
    /* native-objects: left for the cycle collector to free when it still lists the list. */
    if (list->collector & FROGLET_BUFFERED) {
        list->items = (void *)(list + 1);
        list->collector = FROGLET_BUFFERED | FROGLET_BLACK;
        return;
    }
    FROGLET_ON_DEAD();
    FROGLET_ON_DIED(list);
    size_t block = froglet_list_block_size(list->definition, list->inline_capacity);
    int32_t pool_class = froglet_pool_class(block);
    if (pool_class < FROGLET_POOL_CLASSES && froglet_pool_depth[pool_class] < froglet_pool_capacity) {
        FrogletRecord *cell = (FrogletRecord *)(void *)list;
        *froglet_pool_link(cell) = froglet_pool[pool_class];
        froglet_pool[pool_class] = cell;
        froglet_pool_depth[pool_class]++;
    } else {
        froglet_mem_free(list);
    }
}
#endif

/* Stores a value the caller keeps: the slot takes its own count. */
/* Always inlined, like release: once strings and maps joined the reference kinds, clang stopped inlining it,
 * and every store of a dynamic value became a call that took a local's address — the optional kernel went
 * from 0.47 ms to 0.96 ms. */
static inline FROGLET_ALWAYS_INLINE void froglet_assign(FrogletValue *slot, FrogletValue value) {
    FrogletValue old = *slot;
    /* What was there is let go last: an object of another language can call the program then, which may read the slot. */
    *slot = froglet_retain(value);
    froglet_release(&old);
}

/*
 * Stores a value the caller gives up, such as a freshly built record: no retain, the count moves.
 *
 * Releasing the slot first is safe even when it already holds the same record, because the value being
 * moved in carries its own count: the release takes the object from two holders to one rather than to zero.
 * An earlier version special-cased that, which both leaked and was unnecessary.
 */
static inline FROGLET_ALWAYS_INLINE void froglet_move(FrogletValue *slot, FrogletValue value) {
    froglet_release(slot);
    *slot = value;
}

/*
 * Takes a slot's value and empties the slot, transferring the count rather than sharing it. The generated
 * code builds a record in a scratch slot and then hands it to its real one; without an explicit transfer
 * both slots would believe they own it, and the epilogue would release it twice.
 */
static inline FrogletValue froglet_take(FrogletValue *slot) {
    FrogletValue value = *slot;
    *slot = froglet_null();
    return value;
}

/* The receiver check the virtual machine makes before every record operation: nominal, by definition. */
static inline bool froglet_is_record_of(FrogletValue value, const FrogletRecordDef *definition) {
    return value.kind == FROGLET_RECORD && froglet_definition_of(froglet_as_record(value)) == definition;
}

#define FROGLET_KIND_MISMATCH "FLET9031"

/*
 * Reading a scalar out of a dynamic value. On .NET the equivalent throws an InvalidOperationException when
 * the kind is wrong, because a well-typed program cannot reach it — the lowering only converts where the
 * contract guarantees the kind. The same reasoning applies here, so a mismatch is reported rather than
 * read: silently reinterpreting the bits of the wrong kind is the one outcome worse than stopping.
 */
#define FROGLET_DEFINE_UNBOX(SUFFIX, TYPE, KIND, READ)                                             \
    static inline TYPE froglet_unbox_##SUFFIX(FrogletValue value, FrogletStatus *status) {         \
        if (value.kind != (KIND)) {                                                                \
            froglet_fail(status, FROGLET_KIND_MISMATCH,                                            \
                "A Froglet value of the wrong kind reached a typed slot.");                        \
            return 0;                                                                              \
        }                                                                                          \
        return READ(value);                                                                        \
    }

FROGLET_DEFINE_UNBOX(bool, bool, FROGLET_BOOL, froglet_as_bool)
FROGLET_DEFINE_UNBOX(i64, int64_t, FROGLET_INTEGER, froglet_as_i64)
FROGLET_DEFINE_UNBOX(f64, double, FROGLET_FLOAT, froglet_as_f64)

/*
 * Allocates a record with its fields null and a count of one. The caller owns that one and either stores it
 * with froglet_move or releases it.
 */
/*
 * Allocates a cell without clearing its payload, for a caller that writes every field immediately after.
 * That is every caller there is — a construction initialises all its fields, and a copy or an update fills
 * all of them — and clearing first meant writing each field twice, once with zero and once with its value.
 *
 * The contract is the caller's to keep: leave a field unwritten and it holds whatever the previous record
 * in that cell left there. Nothing reads a field the construction did not set, because the field count is
 * checked against the definition before any of this.
 */
static inline FrogletValue froglet_record_new_bare(
        const FrogletRecordDef *definition, FrogletStatus *status) {
    size_t size = froglet_cell_size(definition);
    int32_t pool_class = froglet_pool_class(size);
    FrogletRecord *record;

    if (pool_class < FROGLET_POOL_CLASSES && froglet_pool[pool_class] != NULL) {
        record = froglet_pool[pool_class];
        froglet_pool[pool_class] = *froglet_pool_link(record);
        froglet_pool_depth[pool_class]--;
        FROGLET_ON_REUSE();
    } else {
        record = (FrogletRecord *)froglet_mem_alloc(froglet_pool_bytes(size));
        if (record == NULL) {
            froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A Froglet record could not be allocated.");
            return froglet_null();
        }
        FROGLET_ON_ALLOCATE(size);
    }

    FROGLET_ON_LIVE();
    FROGLET_ON_BORN(record, definition->name);
    record->header.references = 1;
    record->header.collector = 0;
    record->header.reserved = 0;
    froglet_header_define(&record->header, definition);

    /* native-objects: a record that can be on a cycle is marked by the code that builds it, which knows its
     * type statically, or by its definition; froglet_record_copy and froglet_record_with pass the mark on. */
    FrogletValue value = froglet_null();
    value.payload.reference = record;
    value.kind = FROGLET_RECORD;
    value.auxiliary = definition->cyclic && definition->field_count > 0 ? FROGLET_AUX_CYCLIC : 0u;
    return value;
}

/* Allocates a cell with every field null, for a caller that may not fill them all. */
static inline FrogletValue froglet_record_new(
        const FrogletRecordDef *definition, FrogletStatus *status) {
    FrogletValue value = froglet_record_new_bare(definition, status);
    if (froglet_failed(status))
        return value;

    size_t size = froglet_cell_size(definition);
    if (size > sizeof(FrogletRecordHeader)) {
        memset((char *)froglet_as_record(value) + sizeof(FrogletRecordHeader), 0,
            size - sizeof(FrogletRecordHeader));
    }
    return value;
}

/*
 * Reading and writing one field of a typed cell. memcpy rather than a cast through a typed pointer: the
 * offsets are aligned, but punning a char* into an int64_t* is the kind of thing the optimiser is entitled
 * to act on, and every compiler folds a fixed-size memcpy into the load or store it is.
 */
/*
 * A record held inline in another, read out as a cell of its own: what a generic reader — one that does not
 * know the field's C type — gets for it. The emitted code never comes here for a field it knows, since it
 * reads the inline struct directly. A cell is the only thing a uniform value can be, so this allocates; and
 * since no status reaches a field read, running out of memory reads as null, which every typed consumer then
 * refuses with its own code.
 */
static inline FrogletValue froglet_inline_record_read(const FrogletRecordDef *definition, const char *payload) {
    FrogletStatus status = FROGLET_OK;
    FrogletValue cell = froglet_record_new_bare(definition, &status);
    if (froglet_failed(&status))
        return froglet_null();
    memcpy((char *)froglet_as_record(cell) + sizeof(FrogletRecordHeader), payload,
        froglet_cell_size(definition) - sizeof(FrogletRecordHeader));
    return cell;
}

static inline FrogletValue froglet_slot_read_at(const char *base, const FrogletFieldSlot *slot) {
    switch (slot->kind) {
        case FROGLET_INTEGER: {
            int64_t value;
            memcpy(&value, base, sizeof value);
            return froglet_from_i64(value);
        }
        case FROGLET_FLOAT: {
            double value;
            memcpy(&value, base, sizeof value);
            return froglet_from_f64(value);
        }
        case FROGLET_BOOL: {
            bool value;
            memcpy(&value, base, sizeof value);
            return froglet_from_bool(value);
        }
#define FROGLET_SLOT_READ_WIDTH(KIND, TYPE, BOX, WIDEN) \
        case KIND: {                                     \
            TYPE value;                                  \
            memcpy(&value, base, sizeof value);          \
            return BOX((WIDEN)value);                    \
        }
        FROGLET_SLOT_READ_WIDTH(FROGLET_SLOT_INT8, int8_t, froglet_from_i64, int64_t)
        FROGLET_SLOT_READ_WIDTH(FROGLET_SLOT_INT16, int16_t, froglet_from_i64, int64_t)
        FROGLET_SLOT_READ_WIDTH(FROGLET_SLOT_INT32, int32_t, froglet_from_i64, int64_t)
        FROGLET_SLOT_READ_WIDTH(FROGLET_SLOT_UINT8, uint8_t, froglet_from_i64, int64_t)
        FROGLET_SLOT_READ_WIDTH(FROGLET_SLOT_UINT16, uint16_t, froglet_from_i64, int64_t)
        FROGLET_SLOT_READ_WIDTH(FROGLET_SLOT_UINT32, uint32_t, froglet_from_i64, int64_t)
        /* A UInt64 slot only ever holds what the VM can: native results above INT64_MAX fail FLET2003. */
        FROGLET_SLOT_READ_WIDTH(FROGLET_SLOT_UINT64, uint64_t, froglet_from_i64, int64_t)
        FROGLET_SLOT_READ_WIDTH(FROGLET_SLOT_FLOAT32, float, froglet_from_f64, double)
#undef FROGLET_SLOT_READ_WIDTH
        case FROGLET_RECORD:
            return froglet_inline_record_read(slot->record, base);
        default:
            return froglet_null();
    }
}

static inline FrogletValue froglet_slot_read(const FrogletRecord *record, const FrogletFieldSlot *slot) {
    return froglet_slot_read_at((const char *)record + slot->offset, slot);
}

static inline void froglet_slot_write(
        FrogletRecord *record, const FrogletFieldSlot *slot, FrogletValue value) {
    char *base = (char *)record + slot->offset;
    switch (slot->kind) {
        case FROGLET_INTEGER: {
            int64_t written = froglet_as_i64(value);
            memcpy(base, &written, sizeof written);
            break;
        }
        case FROGLET_FLOAT: {
            double written = froglet_as_f64(value);
            memcpy(base, &written, sizeof written);
            break;
        }
        case FROGLET_BOOL: {
            bool written = froglet_as_bool(value);
            memcpy(base, &written, sizeof written);
            break;
        }
        /* Every caller has passed the field's FROGLET_CHECK_WIDTH contract, so the cast cannot wrap. */
#define FROGLET_SLOT_WRITE_WIDTH(KIND, TYPE, READ) \
        case KIND: {                                \
            TYPE written = (TYPE)READ(value);       \
            memcpy(base, &written, sizeof written); \
            break;                                  \
        }
        FROGLET_SLOT_WRITE_WIDTH(FROGLET_SLOT_INT8, int8_t, froglet_as_i64)
        FROGLET_SLOT_WRITE_WIDTH(FROGLET_SLOT_INT16, int16_t, froglet_as_i64)
        FROGLET_SLOT_WRITE_WIDTH(FROGLET_SLOT_INT32, int32_t, froglet_as_i64)
        FROGLET_SLOT_WRITE_WIDTH(FROGLET_SLOT_UINT8, uint8_t, froglet_as_i64)
        FROGLET_SLOT_WRITE_WIDTH(FROGLET_SLOT_UINT16, uint16_t, froglet_as_i64)
        FROGLET_SLOT_WRITE_WIDTH(FROGLET_SLOT_UINT32, uint32_t, froglet_as_i64)
        FROGLET_SLOT_WRITE_WIDTH(FROGLET_SLOT_UINT64, uint64_t, froglet_as_i64)
        FROGLET_SLOT_WRITE_WIDTH(FROGLET_SLOT_FLOAT32, float, froglet_as_f64)
#undef FROGLET_SLOT_WRITE_WIDTH
        case FROGLET_RECORD:
            /* The field's contract was checked before this: the value is a cell of exactly this record. */
            memcpy(base, (const char *)froglet_as_record(value) + sizeof(FrogletRecordHeader),
                froglet_cell_size(slot->record) - sizeof(FrogletRecordHeader));
            break;
        default:
            break;
    }
}

/*
 * Allocates an empty list with room for `capacity` elements inline. The emitter writes the elements of a
 * literal straight into the items and sets the count afterwards.
 */
static inline FrogletValue froglet_list_new(
        const FrogletListDef *definition, int64_t capacity, FrogletStatus *status) {
    size_t block = froglet_list_block_size(definition, capacity);
    int32_t pool_class = froglet_pool_class(block);
    FrogletList *list;
    if (pool_class < FROGLET_POOL_CLASSES && froglet_pool[pool_class] != NULL) {
        list = (FrogletList *)(void *)froglet_pool[pool_class];
        froglet_pool[pool_class] = *froglet_pool_link(froglet_pool[pool_class]);
        froglet_pool_depth[pool_class]--;
        FROGLET_ON_REUSE();
    } else {
        list = (FrogletList *)froglet_mem_alloc(froglet_pool_bytes(block));
        if (list == NULL) {
            froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A Froglet list could not be allocated.");
            return froglet_null();
        }
        FROGLET_ON_ALLOCATE(block);
    }

    FROGLET_ON_LIVE();
    FROGLET_ON_BORN(list, definition->name);
    list->references = 1;
    list->version = 0;
    list->count = 0;
    list->capacity = capacity;
    list->inline_capacity = (int32_t)capacity;
    list->collector = 0;
    memset(list->reserved, 0, sizeof list->reserved);
    list->items = (void *)(list + 1);
    list->definition = definition;

    FrogletValue value = froglet_null();
    value.payload.reference = list;
    value.kind = FROGLET_LIST;
    value.auxiliary = definition->cyclic ? FROGLET_AUX_CYCLIC : 0u;
    return value;
}

/*
 * The empty literal `[]` about to be stored into a local that holds `*slot`: when that is a list of the same
 * layout that nothing else holds, it is emptied where it is and handed back, keeping the items it grew, instead
 * of being freed by the store while a new one is allocated (in-place reuse, as Koka's). The local is left null,
 * so the store that follows releases nothing. A list of references, one the cycle collector may list, or a frame
 * cell is not taken: those are freed the usual way. The caller emits this only where nothing between the literal
 * and the store reads the local and no loan of the local is outstanding.
 */
static inline FrogletValue froglet_list_new_over(
        FrogletValue *slot, const FrogletListDef *definition, FrogletStatus *status) {
    if (slot->kind == FROGLET_LIST && slot->auxiliary == 0u && !definition->holds_references) {
        FrogletList *list = froglet_as_list(*slot);
        if (list->references == 1 && list->definition == definition && list->collector == 0) {
            list->count = 0;
            list->version = 0;
            FROGLET_ON_REUSE();
            FrogletValue value = *slot;
            *slot = froglet_null();
            return value;
        }
    }
    return froglet_list_new(definition, 0, status);
}

/* Every mutation moves the version on, which is what lets iteration notice a list changing under it. The
 * arithmetic is unsigned so it wraps as .NET's unchecked `Version++` does, rather than overflowing. */
static inline void froglet_list_touch(FrogletList *list) {
    list->version = (int32_t)((uint32_t)list->version + 1u);
}

/*
 * Makes room for one more element, doubling the array: the rare branch of `add`, out of line, so the call site
 * keeps only the compare (froglet_list_reserve_one). Inline, clang judged the whole function too large and
 * called it on every `add` — a sixth of the ecs kernel's time.
 */
#if defined(__GNUC__) || defined(__clang__)
__attribute__((noinline, cold))
#endif
FROGLET_MAYBE_UNUSED static bool froglet_list_grow(FrogletList *list, FrogletStatus *status) {
    int64_t grown = list->capacity < 4 ? 4 : list->capacity * 2;
    size_t element = list->definition->element_size;
    if (grown > (int64_t)(SIZE_MAX / 2 / (element == 0 ? 1 : element))) {
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A Froglet list could not grow.");
        return false;
    }
    /* The first growth leaves the inline storage, which belongs to the cell, so it copies. Every later one
     * is a realloc: the allocator can often extend the block where it is, and when it cannot it moves it
     * itself, which measured a few percent faster than malloc, memcpy and free on a 300 000-element list. */
    void *items;
    if (list->items == (void *)(list + 1)) {
        items = froglet_mem_alloc((size_t)grown * element);
        if (items != NULL && list->count > 0)
            memcpy(items, list->items, (size_t)list->count * element);
    } else {
        items = froglet_mem_realloc(list->items, (size_t)grown * element);
    }
    if (items == NULL) {
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A Froglet list could not grow.");
        return false;
    }
    /* Counted like any cell: a growing list's array is memory taken from the system, and leaving it out
     * made a 300 000-element list report zero bytes. */
    FROGLET_ON_ALLOCATE((size_t)grown * element);
    list->items = items;
    list->capacity = grown;
    return true;
}

/* Room for one more element: a compare when there is room, the out-of-line growth when there is not. */
static inline FROGLET_ALWAYS_INLINE bool froglet_list_reserve_one(FrogletList *list, FrogletStatus *status) {
    if (FROGLET_LIKELY(list->count < list->capacity))
        return true;
    return froglet_list_grow(list, status);
}

#define FROGLET_LIST_INDEX "FLET2501"
#define FROGLET_LIST_MODIFIED "FLET2504"
#define FROGLET_LIST_REMOVE_INDEX "FLET3002"
/* pop() and last on an empty list. */
#define FROGLET_LIST_EMPTY "FLET2507"
#define FROGLET_ITERATION_INDEX "FLET9022"

/*
 * The element position an index names, or -1 with the given failure. A negative index counts from the end,
 * as it does on the virtual machine; the arithmetic cannot overflow because the count is non-negative.
 */
/*
 * The same check against a count the caller already holds — a loop whose list cannot change length keeps
 * it in a register. The common case, a non-negative index in bounds, is one unsigned comparison; a
 * negative index still counts from the end, as everywhere else.
 */
static inline int64_t froglet_list_slot_counted(
        int64_t count, int64_t index, const char *code, const char *message, FrogletStatus *status) {
    if ((uint64_t)index < (uint64_t)count)
        return index;
    if (index < 0 && index + count >= 0)
        return index + count;
    froglet_fail(status, code, message);
    return -1;
}

static inline int64_t froglet_list_slot(
        const FrogletList *list, int64_t index, const char *code, const char *message, FrogletStatus *status) {
    if (index < 0)
        index += list->count;
    if (index < 0 || index >= list->count) {
        froglet_fail(status, code, message);
        return -1;
    }
    return index;
}

/* Removes the element at a position already checked, closing the gap. */
static inline void froglet_list_remove_slot(FrogletList *list, int64_t slot) {
    size_t element = list->definition->element_size;
    char *items = (char *)list->items;
    memmove(items + (size_t)slot * element, items + (size_t)(slot + 1) * element,
        (size_t)(list->count - slot - 1) * element);
    list->count--;
    froglet_list_touch(list);
}

/* `clear` moves the version only when there was something to clear, as FletList.Clear does. */
static inline void froglet_list_clear(FrogletList *list) {
    if (list->count == 0)
        return;
    list->count = 0;
    froglet_list_touch(list);
}

/* Answers a resolved field contract. The resolution itself was done by the compiler, once, per name. */
/* Always inlined: the check is a static table, and inlined it folds to one kind test. */
FROGLET_RT_DATA const FrogletClassDef froglet_future_class;

static inline FROGLET_ALWAYS_INLINE bool froglet_check_accepts(const FrogletFieldCheck *check, FrogletValue value) {
    if (value.kind == FROGLET_NULL)
        return check->nullable;

    switch (check->shape) {
        case FROGLET_CHECK_ANY:
            return true;
        case FROGLET_CHECK_EXACT_KIND:
            return value.kind == check->kind;
        case FROGLET_CHECK_NUMBER:
            return value.kind == FROGLET_INTEGER || value.kind == FROGLET_FLOAT;
        case FROGLET_CHECK_RECORD:
            return value.kind == FROGLET_RECORD &&
                froglet_definition_of(froglet_as_record(value)) == check->record;
        /* native-objects: a class contract accepts the classes the compiler found assignable to it; a
         * function contract, a function whose signature is the same interned text. */
        case FROGLET_CHECK_CLASS:
            return value.kind == FROGLET_OBJECT && froglet_class_set_contains(
                (const FrogletClassSet *)(const void *)check->record,
                froglet_class_of((const FrogletObject *)value.payload.reference));
        case FROGLET_CHECK_FUNCTION:
            return value.kind == FROGLET_FUNCTION &&
                (const void *)((const FrogletClosure *)value.payload.reference)->definition->signature ==
                    (const void *)check->record;
        case FROGLET_CHECK_COLLECTION:
            if (value.kind != check->kind)
                return false;
            if (froglet_collection_definition(value) == (const void *)check->record)
                return true;
            /* Two lists or deques laid out alike under two names (List<Item> and List<record:..Item>) fit. */
            if (value.kind == FROGLET_LIST || value.kind == FROGLET_DEQUE) {
                const FrogletListDef *have = (const FrogletListDef *)froglet_collection_definition(value);
                const FrogletListDef *want = (const FrogletListDef *)(const void *)check->record;
                return have != NULL && have->element_kind == want->element_kind &&
                    have->element_size == want->element_size && have->record == want->record &&
                    have->holds_references == want->holds_references;
            }
            if (value.kind == FROGLET_MAP || value.kind == FROGLET_SET)
                return froglet_map_def_matches(value, (const void *)check->record);
            return false;
        case FROGLET_CHECK_RESULT:
            return froglet_check_accepts_result((const FrogletResultCheck *)(const void *)check->record, value);
        case FROGLET_CHECK_ERROR:
            return value.kind == FROGLET_ERROR ||
                (value.kind == FROGLET_OBJECT && froglet_class_of((const FrogletObject *)value.payload.reference)->error_code != 0);
        case FROGLET_CHECK_FUTURE:
            return value.kind == FROGLET_OBJECT &&
                froglet_class_of((const FrogletObject *)value.payload.reference) == &froglet_future_class;
        case FROGLET_CHECK_ENUM: {
            if (value.kind != FROGLET_ENUM)
                return false;
            const FrogletRecordDef *variant = froglet_definition_of(froglet_as_record(value));
            for (int32_t index = 0; index < check->kind; index++)
                if (variant == &check->record[index])
                    return true;
            return false;
        }
        case FROGLET_CHECK_WIDTH: {
            /* FletNumericType.Contains: an integer width takes an Integer in its range, Float32 a Float in
             * float's range or not finite. */
            if (check->kind == FROGLET_SLOT_FLOAT32) {
                if (value.kind != FROGLET_FLOAT)
                    return false;
                double number = froglet_as_f64(value);
                return !isfinite(number) || (number <= FLT_MAX && number >= -FLT_MAX);
            }
            if (value.kind != FROGLET_INTEGER)
                return false;
            int64_t integer = froglet_as_i64(value);
            switch (check->kind) {
                case FROGLET_SLOT_INT8: return integer >= INT8_MIN && integer <= INT8_MAX;
                case FROGLET_SLOT_INT16: return integer >= INT16_MIN && integer <= INT16_MAX;
                case FROGLET_SLOT_INT32: return integer >= INT32_MIN && integer <= INT32_MAX;
                case FROGLET_SLOT_UINT8: return integer >= 0 && integer <= UINT8_MAX;
                case FROGLET_SLOT_UINT16: return integer >= 0 && integer <= UINT16_MAX;
                case FROGLET_SLOT_UINT32: return integer >= 0 && integer <= (int64_t)UINT32_MAX;
                case FROGLET_SLOT_UINT64: return integer >= 0;
                default: return false;
            }
        }
        default:
            return false;
    }
}

/*
 * Stores a field during construction, checking its contract exactly as the virtual machine does. The value
 * is retained because the record becomes a second holder of it.
 */
static inline bool froglet_record_init_field(
        FrogletValue record, int32_t index, FrogletValue value, FrogletStatus *status) {
    FrogletRecord *cell = froglet_as_record(record);
    const FrogletRecordDef *definition = froglet_definition_of(cell);
    if (!froglet_check_accepts(&definition->field_checks[index], value)) {
        froglet_fail(status, FROGLET_FIELD_CONTRACT, "A Froglet record field rejected a value.");
        return false;
    }

    if (definition->slots != NULL) {
        froglet_slot_write(cell, &definition->slots[index], value);
        return true;
    }

    froglet_record_set_part(cell, index, froglet_retain(value));
    return true;
}

/* Reads a field. The result is retained, so it is owned by whoever asked for it like any other value. */
static inline FrogletValue froglet_record_field(FrogletValue record, int32_t index) {
    FrogletRecord *cell = froglet_as_record(record);
    const FrogletRecordDef *definition = froglet_definition_of(cell);
    /* A typed field is a scalar, so there is no count to take. */
    return definition->slots != NULL
        ? froglet_slot_read(cell, &definition->slots[index])
        : froglet_retain(froglet_record_part(cell, index));
}

/*
 * Reads a field without taking a count, for a field whose declared type cannot hold a reference. The
 * compiler knows that from the field's contract, and it matters: reading an Int field otherwise cost an
 * increment, a temporary slot and a decrement for a value that has no count at all.
 *
 * The result is only valid while the record is, which is why this is not the default — a borrowed reference
 * outliving its owner is the mistake reference counting exists to prevent.
 */
static inline FrogletValue froglet_record_field_borrowed(FrogletValue record, int32_t index) {
    FrogletRecord *cell = froglet_as_record(record);
    const FrogletRecordDef *definition = froglet_definition_of(cell);
    return definition->slots != NULL
        ? froglet_slot_read(cell, &definition->slots[index])
        : froglet_record_part(cell, index);
}

/* A second record over the same fields, which is what the virtual machine's record copy produces. */
static inline FrogletValue froglet_record_copy(FrogletValue source, FrogletStatus *status) {
    FrogletRecord *from = froglet_as_record(source);
    FrogletValue copy = froglet_record_new_bare(froglet_definition_of(from), status);
    if (froglet_failed(status))
        return copy;
    copy.auxiliary = source.auxiliary; /* native-objects: the copy can be on a cycle when the original can. */

    FrogletRecord *to = froglet_as_record(copy);
    const FrogletRecordDef *definition = froglet_definition_of(from);
    if (definition->slots != NULL) {
        /* Nothing in a typed cell holds a count, so the payload copies wholesale. */
        size_t payload = froglet_cell_size(definition) - sizeof(FrogletRecordHeader);
        memcpy((char *)to + sizeof(FrogletRecordHeader), (const char *)from + sizeof(FrogletRecordHeader),
            payload);
        return copy;
    }

    for (int32_t index = 0; index < froglet_field_count_of(from); index++)
        froglet_record_set_part(to, index, froglet_retain(froglet_record_part(from, index)));
    return copy;
}

/* A record differing in one field, which is what `with` produces. The original is untouched. */
static inline FrogletValue froglet_record_with(
        FrogletValue source, int32_t index, FrogletValue value, FrogletStatus *status) {
    FrogletRecord *from = froglet_as_record(source);
    if (!froglet_check_accepts(&froglet_definition_of(from)->field_checks[index], value)) {
        froglet_fail(status, FROGLET_FIELD_CONTRACT, "A Froglet record field rejected a value.");
        return froglet_null();
    }

    FrogletValue updated = froglet_record_new_bare(froglet_definition_of(from), status);
    if (froglet_failed(status))
        return updated;
    updated.auxiliary = source.auxiliary; /* native-objects: as for a copy. */

    FrogletRecord *to = froglet_as_record(updated);
    const FrogletRecordDef *definition = froglet_definition_of(from);
    if (definition->slots != NULL) {
        size_t payload = froglet_cell_size(definition) - sizeof(FrogletRecordHeader);
        memcpy((char *)to + sizeof(FrogletRecordHeader), (const char *)from + sizeof(FrogletRecordHeader),
            payload);
        froglet_slot_write(to, &definition->slots[index], value);
        return updated;
    }

    for (int32_t field = 0; field < froglet_field_count_of(from); field++) {
        froglet_record_set_part(to, field, froglet_retain(field == index ? value : froglet_record_part(from, field)));
    }
    return updated;
}

/*
 * Structural equality, matching the virtual machine: same definition by reference, then field by field.
 * Iterative over the first field and recursive over the rest, for the same reason release is.
 */
static inline bool froglet_is_number(FrogletValue value) {
    return value.kind == FROGLET_INTEGER || value.kind == FROGLET_FLOAT;
}

/* Widens either numeric kind to a double, which is what FletValue.AsFloat does. */
static inline double froglet_to_f64(FrogletValue value) {
    return value.kind == FROGLET_INTEGER ? (double)froglet_as_i64(value) : froglet_as_f64(value);
}

/*
 * The interpreter's truthiness (FletValue.IsTruthy), for `if`, `while`, `!`, `&&` and `||`: null is false, a
 * Bool is itself, an Integer is true unless zero, a Float unless it compares equal to zero — so -0.0 is false and
 * NaN true — and a list, a string or a map unless empty. Every other kind the native runtime holds is true. A
 * kind added to the runtime that the interpreter treats otherwise must be added here with it.
 */
static inline bool froglet_f64_truthy(double value) {
    /* FletValue.IsTruthy tests `FloatBits != 0`, and FloatBits is the double: -0.0 compares equal to zero and
     * is false there, NaN compares unequal and is true. A bit test made -0.0 true natively. */
    return value != 0;
}

/* A string's code units or a map's entries; froglet-rt-text.h. */
static inline int64_t froglet_text_or_map_count(FrogletValue value);

static inline bool froglet_truthy(FrogletValue value) {
    switch (value.kind) {
        case FROGLET_NULL:
            return false;
        case FROGLET_BOOL:
            return froglet_as_bool(value);
        case FROGLET_INTEGER:
            return froglet_as_i64(value) != 0;
        case FROGLET_FLOAT:
            return froglet_f64_truthy(froglet_as_f64(value));
        case FROGLET_LIST:
            return froglet_as_list(value)->count != 0;
        case FROGLET_STRING:
        case FROGLET_MAP:
            return froglet_text_or_map_count(value) != 0;
        default:
            /* Every collection of froglet-rt-collections.h is true unless it is empty, as FletValue.IsTruthy says. */
            if (FROGLET_IS_COLLECTION_KIND(value.kind))
                return froglet_collection_count(value) != 0;
            return true;
    }
}

static inline bool froglet_equals(FrogletValue left, FrogletValue right);

/*
 * Two typed payloads of the same record, compared slot by slot where they lie: an inline record is walked in
 * place rather than read out into a cell. The Float rule is the interpreter's — NaN equals NaN, and the two
 * zeroes are equal — which is why this is not a memcmp.
 */
FROGLET_MAYBE_UNUSED static bool froglet_typed_payload_equals(
        const FrogletRecordDef *definition, const char *a, const char *b) {
    for (int32_t index = 0; index < definition->field_count; index++) {
        const FrogletFieldSlot *slot = &definition->slots[index];
        size_t at = slot->offset - sizeof(FrogletRecordHeader);
        if (slot->kind == FROGLET_RECORD) {
            if (!froglet_typed_payload_equals(slot->record, a + at, b + at))
                return false;
            continue;
        }
        /* Every scalar slot, whatever its width, is read out as the uniform value the interpreter would
         * compare: an Int32 widened to an Int, a Float32 to a Float. */
        if (!froglet_equals(froglet_slot_read_at(a + at, slot), froglet_slot_read_at(b + at, slot)))
            return false;
    }
    return true;
}

/* Two boxed Errors, as FletRuntimeError's record equality compares them: the sum types section. */
static inline bool froglet_error_equals(FrogletValue left, FrogletValue right);

static inline bool froglet_equals(FrogletValue left, FrogletValue right) {
    while (true) {
        /* An Integer and a Float of the same magnitude are equal in Froglet: FletValue.Equals compares two
         * numbers of different kinds as doubles. Returning false on a kind mismatch — the obvious reading —
         * would make `1 == 1.0` false natively and true interpreted. */
        if (left.kind != right.kind) {
            if (froglet_is_number(left) && froglet_is_number(right))
                return froglet_eq_f64(froglet_to_f64(left), froglet_to_f64(right));
            return false;
        }

        switch (left.kind) {
            case FROGLET_NULL:
                return true;
            case FROGLET_BOOL:
            case FROGLET_INTEGER:
                return left.payload.bits == right.payload.bits;
            case FROGLET_FLOAT:
                return froglet_eq_f64(froglet_as_f64(left), froglet_as_f64(right));
            /* An enum cell is laid out as a record of its payloads under its variant's definition, so the record
             * walk is the enum rule too: the same variant, then equal payloads. */
            case FROGLET_RECORD:
            case FROGLET_ENUM:
                break;
            /* A boxed struct is a value: two of one struct are equal when their fields are. */
            case FROGLET_OBJECT: {
                if (left.payload.reference == right.payload.reference)
                    return true;
                const FrogletClassDef *klass = froglet_class_of((const FrogletObject *)left.payload.reference);
                if (klass->value_layout != NULL && klass->equals == NULL &&
                    klass == froglet_class_of((const FrogletObject *)right.payload.reference))
                    return froglet_typed_payload_equals(klass->value_layout, froglet_struct_members(left),
                        froglet_struct_members(right));
                return false;
            }
            case FROGLET_LIST:
            case FROGLET_MAP:
            /* native-objects: a function value has an identity too; a class instance without an `equals`
             * hook is compared by identity, and a unit with a hook compares through froglet_equals_hooked. */
            case FROGLET_FUNCTION:
            /* The mutable collections of froglet-rt-collections.h have an identity like a list's. */
            case FROGLET_SET:
            case FROGLET_DEQUE:
            case FROGLET_PRIORITY_QUEUE:
            case FROGLET_SORTED_SET:
            case FROGLET_SORTED_MAP:
            case FROGLET_SLOT_MAP:
                /* A list or a map is mutable and has an identity; FletValue.Equals compares two by reference. */
                return left.payload.reference == right.payload.reference;
            /* A persistent collection is a value: equal elements, in order for a list, by key for a map. */
            case FROGLET_PERSISTENT_LIST:
            case FROGLET_PERSISTENT_MAP:
                return froglet_family_of(left.kind)->equals(left, right);
            case FROGLET_STRING:
                return froglet_text_equal(left, right);
            case FROGLET_ERROR:
                return froglet_error_equals(left, right);
            case FROGLET_HANDLE:
                return left.payload.bits == right.payload.bits && left.auxiliary == right.auxiliary;
            case FROGLET_LENGTH:
                return left.auxiliary == right.auxiliary && froglet_eq_f64(froglet_as_f64(left), froglet_as_f64(right));
            case FROGLET_LENGTH_UNIT:
                return left.payload.bits == right.payload.bits;
            default:
                return false;
        }

        FrogletRecord *a = froglet_as_record(left);
        FrogletRecord *b = froglet_as_record(right);
        if (a == b)
            return true;
        const FrogletRecordDef *definition = froglet_definition_of(a);
        if (definition != froglet_definition_of(b))
            return false;

        /* A typed cell holds scalars and inline records: compare them where they lie, which keeps the
         * Float rules — NaN equals NaN here, and the two zeroes are equal — and allocates nothing. */
        if (definition->slots != NULL)
            return froglet_typed_payload_equals(definition,
                (const char *)a + sizeof(FrogletRecordHeader), (const char *)b + sizeof(FrogletRecordHeader));

        for (int32_t index = 1; index < froglet_field_count_of(a); index++) {
            if (!froglet_equals(froglet_record_part(a, index), froglet_record_part(b, index)))
                return false;
        }
        if (froglet_field_count_of(a) == 0)
            return true;
        left = froglet_record_part(a, 0);
        right = froglet_record_part(b, 0);
    }
}

/* ------------------------------------------------------------------------------------------------------
 * Arithmetic and comparison on dynamic values.
 *
 * A record field is read as a dynamic value, so `box.value + 1` is an addition of two dynamic values and
 * cannot be a C operator. These reproduce the virtual machine's own rules rather than the rules C would
 * suggest, and two of them are worth naming because the obvious C would be subtly different:
 *
 *   - Two Integers add `checked`, so overflow is FLET2003, while a Float anywhere makes the whole operation
 *     floating point. The promotion happens after the overflow check, not instead of it.
 *   - An ordering comparison converts *both* operands to double, even two Integers. That loses precision
 *     above 2^53, and it is reproduced on purpose: the native backend has to agree with the interpreter,
 *     including where the interpreter is imprecise. Comparing them as int64_t would be more accurate and
 *     would be a divergence.
 * ------------------------------------------------------------------------------------------------------ */

#define FROGLET_NOT_NUMERIC "FLET2001"

static inline bool froglet_require_numbers(
        FrogletValue left, FrogletValue right, FrogletStatus *status) {
    if (froglet_is_number(left) && froglet_is_number(right))
        return true;
    froglet_fail(status, FROGLET_NOT_NUMERIC, "This operator requires numeric operands.");
    return false;
}

static inline FrogletValue froglet_dyn_length_add_sub(
        FrogletValue left, FrogletValue right, bool subtract, FrogletStatus *status) {
    if (left.kind == FROGLET_LENGTH && right.kind == FROGLET_LENGTH) {
        if (left.auxiliary != right.auxiliary) {
            froglet_fail(status, FROGLET_NOT_NUMERIC, "Length arithmetic requires matching units.");
            return froglet_null();
        }
        double a = froglet_as_f64(left);
        double b = froglet_as_f64(right);
        double result = subtract ? (a - b) : (a + b);
        if (!isfinite(result)) {
            froglet_fail(status, FROGLET_OVERFLOW, "Length arithmetic overflow.");
            return froglet_null();
        }
        return froglet_from_length(result, left.auxiliary);
    }
    froglet_fail(status, FROGLET_NOT_NUMERIC, "This operator is not defined for Length and that operand.");
    return froglet_null();
}

static inline FrogletValue froglet_dyn_add(
        FrogletValue left, FrogletValue right, FrogletStatus *status) {
    if (left.kind == FROGLET_LENGTH || right.kind == FROGLET_LENGTH)
        return froglet_dyn_length_add_sub(left, right, false, status);
    if (!froglet_require_numbers(left, right, status))
        return froglet_null();
    if (left.kind == FROGLET_INTEGER && right.kind == FROGLET_INTEGER) {
        int64_t result = froglet_add_i64(froglet_as_i64(left), froglet_as_i64(right), status);
        return froglet_failed(status) ? froglet_null() : froglet_from_i64(result);
    }
    return froglet_from_f64(froglet_to_f64(left) + froglet_to_f64(right));
}

static inline FrogletValue froglet_dyn_sub(
        FrogletValue left, FrogletValue right, FrogletStatus *status) {
    if (left.kind == FROGLET_LENGTH || right.kind == FROGLET_LENGTH)
        return froglet_dyn_length_add_sub(left, right, true, status);
    if (!froglet_require_numbers(left, right, status))
        return froglet_null();
    if (left.kind == FROGLET_INTEGER && right.kind == FROGLET_INTEGER) {
        int64_t result = froglet_sub_i64(froglet_as_i64(left), froglet_as_i64(right), status);
        return froglet_failed(status) ? froglet_null() : froglet_from_i64(result);
    }
    return froglet_from_f64(froglet_to_f64(left) - froglet_to_f64(right));
}

static inline FrogletValue froglet_dyn_mul(
        FrogletValue left, FrogletValue right, FrogletStatus *status) {
    if (left.kind == FROGLET_LENGTH && froglet_is_number(right)) {
        double result = froglet_as_f64(left) * froglet_to_f64(right);
        if (!isfinite(result)) {
            froglet_fail(status, FROGLET_OVERFLOW, "Length arithmetic overflow.");
            return froglet_null();
        }
        return froglet_from_length(result, left.auxiliary);
    }
    if (right.kind == FROGLET_LENGTH && froglet_is_number(left)) {
        double result = froglet_to_f64(left) * froglet_as_f64(right);
        if (!isfinite(result)) {
            froglet_fail(status, FROGLET_OVERFLOW, "Length arithmetic overflow.");
            return froglet_null();
        }
        return froglet_from_length(result, right.auxiliary);
    }
    if (!froglet_require_numbers(left, right, status))
        return froglet_null();
    if (left.kind == FROGLET_INTEGER && right.kind == FROGLET_INTEGER) {
        int64_t result = froglet_mul_i64(froglet_as_i64(left), froglet_as_i64(right), status);
        return froglet_failed(status) ? froglet_null() : froglet_from_i64(result);
    }
    return froglet_from_f64(froglet_to_f64(left) * froglet_to_f64(right));
}

/*
 * Division and remainder check for zero *before* choosing a representation, because the virtual machine
 * does: it tests `right.AsFloat() == 0` on the dynamic value, so `10 / 0.0` is FLET2002 and not an infinity.
 */
static inline FrogletValue froglet_dyn_div(
        FrogletValue left, FrogletValue right, FrogletStatus *status) {
    if (left.kind == FROGLET_LENGTH && froglet_is_number(right)) {
        double scalar = froglet_to_f64(right);
        if (scalar == 0) {
            froglet_fail(status, FROGLET_DIVIDE_BY_ZERO, "Division by zero.");
            return froglet_null();
        }
        double result = froglet_as_f64(left) / scalar;
        if (!isfinite(result)) {
            froglet_fail(status, FROGLET_OVERFLOW, "Length arithmetic overflow.");
            return froglet_null();
        }
        return froglet_from_length(result, left.auxiliary);
    }
    if (!froglet_require_numbers(left, right, status))
        return froglet_null();
    if (froglet_to_f64(right) == 0) {
        froglet_fail(status, FROGLET_DIVIDE_BY_ZERO, "Division by zero.");
        return froglet_null();
    }
    if (left.kind == FROGLET_INTEGER && right.kind == FROGLET_INTEGER) {
        int64_t result = froglet_div_i64(froglet_as_i64(left), froglet_as_i64(right), status);
        return froglet_failed(status) ? froglet_null() : froglet_from_i64(result);
    }
    return froglet_from_f64(froglet_to_f64(left) / froglet_to_f64(right));
}

static inline FrogletValue froglet_dyn_rem(
        FrogletValue left, FrogletValue right, FrogletStatus *status) {
    if (!froglet_require_numbers(left, right, status))
        return froglet_null();
    if (froglet_to_f64(right) == 0) {
        froglet_fail(status, FROGLET_DIVIDE_BY_ZERO, "Division by zero.");
        return froglet_null();
    }
    if (left.kind == FROGLET_INTEGER && right.kind == FROGLET_INTEGER) {
        int64_t result = froglet_rem_i64(froglet_as_i64(left), froglet_as_i64(right), status);
        return froglet_failed(status) ? froglet_null() : froglet_from_i64(result);
    }
    return froglet_from_f64(fmod(froglet_to_f64(left), froglet_to_f64(right)));
}

static inline FrogletValue froglet_dyn_neg(FrogletValue value, FrogletStatus *status) {
    if (value.kind == FROGLET_LENGTH)
        return froglet_from_length(-froglet_as_f64(value), value.auxiliary);
    if (!froglet_is_number(value)) {
        froglet_fail(status, FROGLET_NOT_NUMERIC, "Negation requires a numeric operand.");
        return froglet_null();
    }
    if (value.kind == FROGLET_INTEGER) {
        int64_t result = froglet_neg_i64(froglet_as_i64(value), status);
        return froglet_failed(status) ? froglet_null() : froglet_from_i64(result);
    }
    return froglet_from_f64(-froglet_as_f64(value));
}

#define FROGLET_DEFINE_DYNAMIC_COMPARISON(NAME, OPERATOR)                                          \
    static inline bool froglet_dyn_##NAME(                                                         \
            FrogletValue left, FrogletValue right, FrogletStatus *status) {                        \
        if (left.kind == FROGLET_LENGTH && right.kind == FROGLET_LENGTH) {                         \
            if (left.auxiliary != right.auxiliary) {                                               \
                froglet_fail(status, FROGLET_NOT_NUMERIC, "Length comparison requires matching units."); \
                return false;                                                                      \
            }                                                                                      \
            return froglet_as_f64(left) OPERATOR froglet_as_f64(right);                            \
        }                                                                                          \
        if (!froglet_require_numbers(left, right, status))                                         \
            return false;                                                                          \
        if (left.kind == FROGLET_INTEGER && right.kind == FROGLET_INTEGER)                         \
            return froglet_as_i64(left) OPERATOR froglet_as_i64(right);                            \
        return froglet_to_f64(left) OPERATOR froglet_to_f64(right);                                \
    }

FROGLET_DEFINE_DYNAMIC_COMPARISON(less, <)
FROGLET_DEFINE_DYNAMIC_COMPARISON(less_or_equal, <=)
FROGLET_DEFINE_DYNAMIC_COMPARISON(greater, >)
FROGLET_DEFINE_DYNAMIC_COMPARISON(greater_or_equal, >=)

/*
 * The first position holding a value, or -1, for a list of scalars. Floats compare with double.Equals
 * semantics — NaN finds NaN — because FletList.IndexOf goes through FletValue.Equals.
 */
static inline int64_t froglet_list_index_of_i64(const FrogletList *list, int64_t value) {
    const int64_t *items = (const int64_t *)list->items;
    for (int64_t index = 0; index < list->count; index++)
        if (items[index] == value)
            return index;
    return -1;
}

static inline int64_t froglet_list_index_of_f64(const FrogletList *list, double value) {
    const double *items = (const double *)list->items;
    for (int64_t index = 0; index < list->count; index++)
        if (froglet_eq_f64(items[index], value))
            return index;
    return -1;
}

static inline int64_t froglet_list_index_of_bool(const FrogletList *list, bool value) {
    const bool *items = (const bool *)list->items;
    for (int64_t index = 0; index < list->count; index++)
        if (items[index] == value)
            return index;
    return -1;
}

/* ==== native-objects: objects, closures, capture cells ===================================================
 *
 * The cells declared near the top, and what the emitted code does with them. The cycle collector itself is
 * out of line, in froglet-rt.c: it runs rarely, and nothing about it needs inlining.
 * --------------------------------------------------------------------------------------------------------- */

#define FROGLET_NO_METHOD "FLET2404"
#define FROGLET_ABSTRACT_METHOD "FLET2405"
#define FROGLET_FIELD_TYPE "FLET2403"
#define FROGLET_NOT_A_FUNCTION "FLET2028"
#define FROGLET_ARGUMENT_COUNT "FLET2029"
#define FROGLET_HOOK_RECURSION "FLET2601"
#define FROGLET_RETURN_CONTRACT "FLET2006"

/* A cell from the pool, or from the system: the same free lists records and lists use, by size. */
/* `type` names what the cell will be, for the leak report of a build with FROGLET_TRACK_ALLOCATIONS. */
static inline void *froglet_cell_take(size_t size, const char *type, FrogletStatus *status) {
    (void)type;
    int32_t pool_class = froglet_pool_class(size);
    void *cell;
    if (pool_class < FROGLET_POOL_CLASSES && froglet_pool[pool_class] != NULL) {
        FrogletRecord *pooled = froglet_pool[pool_class];
        froglet_pool[pool_class] = *froglet_pool_link(pooled);
        froglet_pool_depth[pool_class]--;
        FROGLET_ON_REUSE();
        cell = pooled;
    } else {
        cell = froglet_mem_alloc(froglet_pool_bytes(size));
        if (cell == NULL) {
            froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A Froglet object could not be allocated.");
            return NULL;
        }
        FROGLET_ON_ALLOCATE(size);
    }
    FROGLET_ON_LIVE();
    FROGLET_ON_BORN(cell, type);
    return cell;
}

/* Hands a dead cell back to its free list, or to the system past the cap. */
static inline void froglet_cell_give_back(void *cell, size_t size) {
    FROGLET_ON_DEAD();
    FROGLET_ON_DIED(cell);
    int32_t pool_class = froglet_pool_class(size);
    if (pool_class < FROGLET_POOL_CLASSES && froglet_pool_depth[pool_class] < froglet_pool_capacity) {
        FrogletRecord *pooled = (FrogletRecord *)cell;
        *froglet_pool_link(pooled) = froglet_pool[pool_class];
        froglet_pool[pool_class] = pooled;
        froglet_pool_depth[pool_class]++;
    } else {
        froglet_mem_free(cell);
    }
}

static inline FrogletObject *froglet_as_object(FrogletValue value) { return (FrogletObject *)value.payload.reference; }

static inline FrogletClosure *froglet_as_closure(FrogletValue value) {
    return (FrogletClosure *)value.payload.reference;
}

static inline size_t froglet_closure_size(int32_t capture_count) {
    return sizeof(FrogletClosure) + (size_t)capture_count * sizeof(FrogletCell *);
}

/*
 * A new object with every counted field null and a count of one. The emitter writes the declared defaults
 * straight after, scalars included, so only the counted fields need clearing here: a failure before they are
 * written must not release whatever the cell's previous tenant left.
 */
static inline FrogletValue froglet_object_new(const FrogletClassDef *klass, FrogletStatus *status) {
    FrogletObject *object = (FrogletObject *)froglet_cell_take(klass->cell_size, klass->name, status);
    if (object == NULL)
        return froglet_null();
    object->references = 1;
    object->collector = 0;
    object->hooks = 0;
    froglet_object_define(object, klass);
    for (uint16_t index = 0; index < klass->reference_count; index++)
        froglet_reference_clear(object, index);

    FrogletValue value = froglet_null();
    value.payload.reference = object;
    value.kind = FROGLET_OBJECT;
    value.auxiliary = klass->cyclic ? FROGLET_AUX_CYCLIC : 0u;
    return value;
}

/* Whether a value is an instance of a class, for the receiver check a dynamic receiver needs. */
static inline bool froglet_is_object_of(FrogletValue value, const FrogletClassDef *klass) {
    return value.kind == FROGLET_OBJECT && froglet_class_of(froglet_as_object(value)) == klass;
}

/* Whether a value is an instance of one of a set of classes: a class and its subclasses, an interface's. */
static inline bool froglet_is_instance(FrogletValue value, const FrogletClassSet *set) {
    return value.kind == FROGLET_OBJECT && froglet_class_set_contains(set, froglet_class_of(froglet_as_object(value)));
}

/*
 * One field of an object, as an lvalue of the field's own C type. Reached through the field's offset in the
 * class that declares it rather than through a pointer to that class's cell struct: a subclass's cell is a
 * different struct with the same leading members, and a struct-typed access would let the optimiser assume
 * the two never alias. A scalar access at an offset is what both are.
 */
#define FROGLET_FIELD(VALUE, TYPE, CELL, FIELD) \
    (*(TYPE *)(void *)((char *)(VALUE).payload.reference + offsetof(CELL, FIELD)))

/*
 * The method a class implements for a selector, or NULL with the virtual machine's failure: FLET2404 for a
 * receiver that is not an object or has no such method. A class table entry is NULL exactly where FindMethod
 * finds nothing or an abstract method; the compiler says which code applies through `abstract_code`.
 */
static inline FrogletMethod froglet_method_of(
        FrogletValue receiver, int32_t selector, FrogletStatus *status) {
    if (receiver.kind != FROGLET_OBJECT) {
        froglet_fail(status, FROGLET_NO_METHOD, "Method calls on Froglet objects require an object receiver.");
        return NULL;
    }
    FrogletMethod method = froglet_class_of(froglet_as_object(receiver))->methods[selector];
    if (method == NULL)
        froglet_fail(status, FROGLET_NO_METHOD, "The receiver's class has no such method.");
    return method;
}

/* The same, for a selector every class of the unit implements: no entry can be missing. */
static inline FrogletMethod froglet_method_at(FrogletValue receiver, int32_t selector, FrogletStatus *status) {
    if (receiver.kind != FROGLET_OBJECT) {
        froglet_fail(status, FROGLET_NO_METHOD, "Method calls on Froglet objects require an object receiver.");
        return NULL;
    }
    return froglet_class_of(froglet_as_object(receiver))->methods[selector];
}

/* A capture cell holding a scalar, with a count of one: the frame's. */
static inline FrogletCell *froglet_cell_new(bool dynamic, FrogletStatus *status) {
    FrogletCell *cell = (FrogletCell *)froglet_cell_take(sizeof(FrogletCell), "capture cell", status);
    if (cell == NULL)
        return NULL;
    cell->references = 1;
    cell->collector = 0;
    cell->dynamic = dynamic;
    cell->reserved = 0;
    cell->as.value = froglet_null();
    return cell;
}

static inline void froglet_cell_retain(FrogletCell *cell) {
    if (cell != NULL)
        cell->references++;
}

/*
 * Releases a frame's or a closure's hold on a cell. Only a cell holding a reference can be on a cycle, so
 * only that kind is remembered when its count drops without reaching zero.
 */
static inline void froglet_cell_release(FrogletCell **slot) {
    FrogletCell *cell = *slot;
    *slot = NULL;
    if (cell == NULL)
        return;
    if (--cell->references > 0) {
        if (cell->dynamic)
            froglet_cycle_note(cell, FROGLET_CAPTURE_CELL);
        return;
    }
    froglet_cell_dead(cell);
}

/*
 * FreshLocalCell: the variable gets a new cell holding the value the old one held, and the old cell stays
 * with whatever closures captured it. A loop body that declares a captured variable runs this every
 * iteration, which is what gives each iteration's closures their own variable.
 */
static inline bool froglet_cell_fresh(FrogletCell **slot, FrogletStatus *status) {
    FrogletCell *old = *slot;
    FrogletCell *fresh = froglet_cell_new(old->dynamic, status);
    if (fresh == NULL)
        return false;
    fresh->as = old->as;
    if (fresh->dynamic)
        fresh->as.value = froglet_retain(fresh->as.value);
    *slot = fresh;
    froglet_cell_release(&old);
    return true;
}

/* Writes a dynamic cell: the cell takes its own count of the value and lets go of the old one. */
static inline void froglet_cell_assign(FrogletCell *cell, FrogletValue value) {
    froglet_assign(&cell->as.value, value);
}

/*
 * A global a closure captures (FletVirtualMachine's global cells): its value lives in a dynamic cell, made the
 * first time it is needed, which closures share with the program's own reads and writes of the global.
 */
static inline FrogletCell *froglet_global_cell(FrogletCell **slot, FrogletStatus *status) {
    if (*slot == NULL)
        *slot = froglet_cell_new(true, status);
    return *slot;
}

static inline FrogletValue froglet_global_cell_value(const FrogletCell *cell) {
    return cell == NULL ? froglet_null() : cell->as.value;
}

static inline bool froglet_global_cell_assign(FrogletCell **slot, FrogletValue value, FrogletStatus *status) {
    FrogletCell *cell = froglet_global_cell(slot, status);
    if (cell == NULL)
        return false;
    froglet_cell_assign(cell, value);
    return true;
}

/* FreshGlobalCell: a new cell for the global, holding what the old one held; closures keep the old one. */
static inline bool froglet_global_cell_fresh(FrogletCell **slot, FrogletStatus *status) {
    if (*slot == NULL)
        return froglet_global_cell(slot, status) != NULL;
    return froglet_cell_fresh(slot, status);
}

/*
 * A closure over `capture_count` cells, which the caller then fills with froglet_closure_capture. It can be on
 * a cycle exactly when one of its cells can: the compiler knows which cells hold references and says so.
 */
static inline FrogletValue froglet_closure_new(
        const FrogletFunctionDef *definition, bool cyclic, FrogletStatus *status) {
    FrogletClosure *closure = (FrogletClosure *)froglet_cell_take(
        froglet_closure_size(definition->capture_count), definition->name, status);
    if (closure == NULL)
        return froglet_null();
    closure->references = 1;
    closure->collector = 0;
    memset(closure->reserved, 0, sizeof closure->reserved);
    closure->definition = definition;
    closure->typed = definition->typed;
    for (int32_t index = 0; index < definition->capture_count; index++)
        closure->captures[index] = NULL;

    FrogletValue value = froglet_null();
    value.payload.reference = closure;
    value.kind = FROGLET_FUNCTION;
    value.auxiliary = cyclic ? FROGLET_AUX_CYCLIC : 0u;
    return value;
}

static inline void froglet_closure_capture(FrogletValue closure, int32_t index, FrogletCell *cell) {
    froglet_cell_retain(cell);
    froglet_as_closure(closure)->captures[index] = cell;
}

/*
 * CallValue's two checks, in the virtual machine's order: the target must be a function (FLET2028), and it
 * must take as many arguments as the call passes (FLET2029). The closure is returned for the call itself.
 */
static inline FrogletClosure *froglet_function_target(
        FrogletValue target, int32_t argument_count, FrogletStatus *status) {
    if (target.kind != FROGLET_FUNCTION) {
        froglet_fail(status, FROGLET_NOT_A_FUNCTION, "The called value is not a function belonging to this runtime.");
        return NULL;
    }
    FrogletClosure *closure = froglet_as_closure(target);
    if (closure->definition->parameter_count != argument_count) {
        froglet_fail(status, FROGLET_ARGUMENT_COUNT, "The function takes a different number of arguments.");
        return NULL;
    }
    return closure;
}

/* ---- frame cells ---------------------------------------------------------------------------------------
 * An object, a closure or a capture cell the compiler proved never outlives its frame lives in that frame's C
 * locals instead of the pool. Its count starts where no sequence of retains and releases a frame can make
 * reaches zero, so the ordinary counting code is correct on it unchanged — and since every operation on it
 * is visible, clang folds the count away and keeps the fields in registers. Such a cell is never marked
 * cyclic: nothing outside the frame can point at it. */

#define FROGLET_FRAME_COUNT (INT32_MAX / 2)

static inline FrogletValue froglet_object_frame(FrogletObject *object, const FrogletClassDef *klass) {
    object->references = FROGLET_FRAME_COUNT;
    object->collector = 0;
    object->hooks = 0;
    froglet_object_define(object, klass);
    FrogletValue value = froglet_null();
    value.payload.reference = object;
    value.kind = FROGLET_OBJECT;
    value.auxiliary = FROGLET_AUX_FRAME;
    return value;
}

static inline FrogletValue froglet_closure_frame(FrogletClosure *closure, const FrogletFunctionDef *definition) {
    closure->references = FROGLET_FRAME_COUNT;
    closure->collector = 0;
    memset(closure->reserved, 0, sizeof closure->reserved);
    closure->definition = definition;
    closure->typed = definition->typed;
    FrogletValue value = froglet_null();
    value.payload.reference = closure;
    value.kind = FROGLET_FUNCTION;
    value.auxiliary = FROGLET_AUX_FRAME;
    return value;
}

static inline FrogletCell *froglet_cell_frame(FrogletCell *cell, bool dynamic) {
    cell->references = FROGLET_FRAME_COUNT;
    cell->collector = 0;
    cell->dynamic = dynamic;
    cell->reserved = 0;
    cell->as.value = froglet_null();
    return cell;
}

/* ---- equality with `equals` hooks -----------------------------------------------------------------------
 * The virtual machine's object equality (AreObjectsEqual): the same object is equal to itself; objects of
 * different classes never are; otherwise the left class's `equals` method decides, and without one a class
 * instance is equal only to itself. A record or an enum compares its fields with the same rule, so an object
 * held in a record is compared through its hook too. A unit with no hook uses froglet_equals, which is this
 * function without the hooks and without a status. */

FROGLET_MAYBE_UNUSED static bool froglet_equals_hooked(FrogletValue left, FrogletValue right, FrogletStatus *status) {
    if (left.kind == FROGLET_OBJECT && right.kind == FROGLET_OBJECT) {
        if (left.payload.reference == right.payload.reference)
            return true;
        const FrogletClassDef *klass = froglet_class_of(froglet_as_object(left));
        if (klass != froglet_class_of(froglet_as_object(right)))
            return false;
        if (klass->equals == NULL && klass->value_layout != NULL)
            return froglet_typed_payload_equals(klass->value_layout, froglet_struct_members(left),
                froglet_struct_members(right));
        return klass->equals != NULL && klass->equals(left, right, status);
    }
    if (left.kind != right.kind || (left.kind != FROGLET_RECORD && left.kind != FROGLET_ENUM))
        return froglet_equals(left, right);
    FrogletRecord *a = froglet_as_record(left);
    FrogletRecord *b = froglet_as_record(right);
    if (a == b)
        return true;
    if (froglet_definition_of(a) != froglet_definition_of(b))
        return false;
    /* A typed cell holds no reference, so no object and no hook. */
    if (froglet_definition_of(a)->slots != NULL)
        return froglet_equals(left, right);
    for (int32_t index = 0; index < froglet_field_count_of(a); index++) {
        if (!froglet_equals_hooked(froglet_record_part(a, index), froglet_record_part(b, index), status))
            return false;
        if (froglet_failed(status))
            return false;
    }
    return true;
}

/* The first element equal to the value under the unit's `equals` hooks, each element the receiver as in
 * FletList.IndexOf, or -1; a hook that fails stops the search. A hook can change the list, so its items and
 * count are read again for every element, and the element compared is held until its hook returns. */
FROGLET_MAYBE_UNUSED static int64_t froglet_list_index_of_hooked(
        const FrogletList *list, FrogletValue value, FrogletStatus *status) {
    for (int64_t index = 0; index < list->count; index++) {
        FrogletValue item = froglet_retain(froglet_list_lent(list, index));
        bool equal = froglet_equals_hooked(item, value, status);
        froglet_release(&item);
        if (froglet_failed(status))
            return -1;
        if (equal)
            return index;
    }
    return -1;
}

/*
 * Runs a class's `equals` hook, refusing the re-entry the virtual machine refuses: a hook that compares its
 * own receiver again is FLET2601. The flag lives in the object, which is what the virtual machine's set of
 * active (identity, method) pairs amounts to for one method.
 */
static inline bool froglet_enter_equals(FrogletValue self, const char *message, FrogletStatus *status) {
    FrogletObject *object = froglet_as_object(self);
    if (object->hooks & 1u) {
        froglet_fail(status, FROGLET_HOOK_RECURSION, message);
        return false;
    }
    object->hooks |= 1u;
    return true;
}

static inline void froglet_leave_equals(FrogletValue self) {
    froglet_as_object(self)->hooks &= (uint8_t)~1u;
}

/* The same guard for `toString`, on the next bit: a hook that displays its own receiver again is FLET2601. */
static inline bool froglet_enter_to_string(FrogletValue self, const char *message, FrogletStatus *status) {
    FrogletObject *object = froglet_as_object(self);
    if (object->hooks & 2u) {
        froglet_fail(status, FROGLET_HOOK_RECURSION, message);
        return false;
    }
    object->hooks |= 2u;
    return true;
}

static inline void froglet_leave_to_string(FrogletValue self) {
    froglet_as_object(self)->hooks &= (uint8_t)~2u;
}

/* ---- lists of references ------------------------------------------------------------------------------- */

/* Overwrites one element of a list of references: the list takes a count of the new value and lets go of
 * the old one, in that order, so writing an element over itself is safe. */
static inline void froglet_list_store_reference(FrogletList *list, int64_t slot, FrogletValue value) {
    FrogletValue before = froglet_list_lent(list, slot);
    froglet_list_put(list, slot, froglet_retain(value));
    froglet_release(&before);
}

/* Removes an element of a list of references at a checked position, releasing the list's count of it. */
static inline void froglet_list_remove_reference(FrogletList *list, int64_t slot) {
    FrogletValue removed = froglet_list_lent(list, slot);
    froglet_list_remove_slot(list, slot);
    froglet_release(&removed);
}

/* `clear` on a list of references: every element's count goes back, and the version moves if there was any. */
static inline void froglet_list_clear_references(FrogletList *list) {
    int64_t count = list->count;
    if (count == 0)
        return;
    list->count = 0;
    froglet_list_touch(list);
    for (int64_t index = 0; index < count; index++) {
        FrogletValue item = froglet_list_lent(list, index);
        froglet_release(&item);
    }
}

/* The first element equal to a value, by froglet_equals, as FletList.IndexOf compares. */
static inline int64_t froglet_list_index_of_value(const FrogletList *list, FrogletValue value) {
    for (int64_t index = 0; index < list->count; index++)
        if (froglet_equals(froglet_list_lent(list, index), value))
            return index;
    return -1;
}

/* ==== end native-objects ================================================================================== */

/* The exact-width lists. The value searched for has already been converted to the element's own type. */
#define FROGLET_DEFINE_INDEX_OF(SUFFIX, TYPE, EQUALS)                                               \
    static inline int64_t froglet_list_index_of_##SUFFIX(const FrogletList *list, TYPE value) {    \
        const TYPE *items = (const TYPE *)list->items;                                              \
        for (int64_t index = 0; index < list->count; index++)                                       \
            if (EQUALS(items[index], value))                                                        \
                return index;                                                                       \
        return -1;                                                                                  \
    }
#define FROGLET_SAME_BITS(LEFT, RIGHT) ((LEFT) == (RIGHT))
FROGLET_DEFINE_INDEX_OF(i8, int8_t, FROGLET_SAME_BITS)
FROGLET_DEFINE_INDEX_OF(i16, int16_t, FROGLET_SAME_BITS)
FROGLET_DEFINE_INDEX_OF(i32, int32_t, FROGLET_SAME_BITS)
FROGLET_DEFINE_INDEX_OF(u8, uint8_t, FROGLET_SAME_BITS)
FROGLET_DEFINE_INDEX_OF(u16, uint16_t, FROGLET_SAME_BITS)
FROGLET_DEFINE_INDEX_OF(u32, uint32_t, FROGLET_SAME_BITS)
FROGLET_DEFINE_INDEX_OF(u64, uint64_t, FROGLET_SAME_BITS)
FROGLET_DEFINE_INDEX_OF(f32, float, froglet_eq_f32)
#undef FROGLET_SAME_BITS
#undef FROGLET_DEFINE_INDEX_OF

/*
 * What native code hands back as a uint64_t. The virtual machine holds an integer in 64 signed bits, so a
 * UInt64 above INT64_MAX — returned, written into a List<UInt64>, or a struct field — is its FLET2003 rather
 * than a value it cannot represent. Checking here keeps every uint64_t the emitted code holds within int64_t,
 * which is what lets it be widened to one with a cast.
 */
#define FROGLET_NATIVE_U64_MESSAGE "A native function returned a UInt64 above Int64.MaxValue."

static inline uint64_t froglet_native_u64(uint64_t value, FrogletStatus *status) {
    if (value > (uint64_t)INT64_MAX) {
        froglet_fail(status, FROGLET_OVERFLOW, FROGLET_NATIVE_U64_MESSAGE);
        return 0;
    }
    return value;
}

static inline void froglet_native_list_u64(const FrogletList *list, FrogletStatus *status) {
    const uint64_t *items = (const uint64_t *)list->items;
    for (int64_t index = 0; index < list->count; index++) {
        if (items[index] > (uint64_t)INT64_MAX) {
            froglet_fail(status, FROGLET_OVERFLOW, FROGLET_NATIVE_U64_MESSAGE);
            return;
        }
    }
}

/* ======================================================================================================
 * BEGIN sum types and errors: enums, Result, Optional, and try/catch/finally/throw.
 *
 * An enum whose payloads are all scalars is not a cell at all: the emitter declares a value struct per enum,
 * a tag and the payload fields, and passes it by value like any C struct, so clang takes it apart into
 * registers exactly as it does a hand-written tagged union. Nothing for that is needed here.
 *
 * What is needed here is the error half. A failure in Froglet — a `throw`, or any runtime error such as an
 * overflow — is catchable, and it travels natively the way every failure already does: in the FrogletStatus,
 * out through each function's single epilogue. A `try` body's failures jump to its handler instead of the
 * epilogue, and that is the only difference. No setjmp, no longjmp: a longjmp out of a frame skips the
 * releases that frame owes, which on reference-counted values is a leak at best (see
 * Tools/FrogletBenchmarks/Suite/Kernels/exceptions.longjmp.c, which is also 500 times slower).
 * ====================================================================================================== */

/* The interpreter's codes for the failures this section introduces. */
#define FROGLET_ENUM_PAYLOAD "FLET2001"
#define FROGLET_THROWN_VALUE "FLET4000"
#define FROGLET_LEAVE_CATCH "FLET9025"
#define FROGLET_BARE_THROW "FLET9026"

/*
 * An Error value: what `Error(code, message)` makes and what a catch clause receives. It is the status's own
 * two fields, so catching a failure is a copy and throwing one is a copy back. Both strings have static
 * storage duration, as every status string does — a code and a message are literals in the emitted unit or
 * in this header — so the value owns nothing and needs no release; or `texts` holds them, for whoever counts on it
 * (froglet_error_counted): a boxed Error, and the last one thrown.
 */
typedef struct froglet_error_value {
    const char *code;
    const char *message;
    /*
     * Where the Error(...) that made it is in the source — its span and source file — for the equality the
     * interpreter's record makes, which compares those too; -1 for a runtime failure's, whose span the
     * native runtime does not know.
     */
    int32_t site;
    int32_t site_length;
    int32_t site_source;
    /* Whether the message is the interpreter's own text: a program's message, or a runtime failure whose
     * text is the same in both (see froglet_message_is_exact). */
    bool exact;
    /* native-objects: the error-class instance thrown, or NULL for an Error(...) or a runtime failure. */
    FrogletErrorObject *object;
    /* What holds the two texts (and the instance), counted; NULL when they last by themselves. */
    FrogletErrorObject *texts;
} froglet_error_value;

/* Lets go of an Error's texts: with the last who held them they go, and the instance with them. */
FROGLET_MAYBE_UNUSED static void froglet_error_texts_release(FrogletErrorObject *texts) {
    if (texts == NULL || --texts->references > 0)
        return;
    free(texts->owned_code);
    free(texts->owned_message);
    froglet_release(&texts->value);
    free(texts);
}

/*
 * Whether a handler may receive a failure. The interpreter turns every runtime error into a catchable Error,
 * with four exceptions: running out of memory is a .NET OutOfMemoryException that never reaches its handlers;
 * a value of the wrong kind in a typed slot is an InvalidOperationException, reported outside every handler;
 * and LEAVE_CATCH or a bare `throw` with no caught error are returned directly rather than thrown. The
 * emitter refuses an Error constructed with one of these four codes, so a code alone tells them apart.
 */
static inline bool froglet_catchable(const FrogletStatus *status) {
    /* All four are FLET9xxx codes, so a user's code is told apart by its first characters, not four strcmps:
       on the exceptions kernel those were half the cost of catching. */
    const char *code = status->code;
    if (code[0] != 'F' || code[1] != 'L' || code[2] != 'E' || code[3] != 'T' || (code[4] != '9' && code[4] != '5'))
        return true;
    /* FLET5001, the tick's fuel run out, as the IL tier's budget: no handler sees it (IsCatchableByScript), so
     * a script cannot spend the next tick's fuel catching it. FLET5xxx is otherwise the budget family. */
    if (code[4] == '5')
        return strcmp(code, FROGLET_FUEL_EXHAUSTED) != 0 && strcmp(code, "FLET5002") != 0;
    /* Out of memory is caught only in a world that simulates a machine (a quota, injected failures): there,
     * running out is what is being tested, and the program is meant to recover. */
    if (froglet_oom_catchable && strcmp(code, FROGLET_OUT_OF_MEMORY) == 0)
        return true;
    return strcmp(status->code, FROGLET_OUT_OF_MEMORY) != 0 &&
        strcmp(status->code, FROGLET_KIND_MISMATCH) != 0 &&
        strcmp(status->code, "FLET9032") != 0 &&
        strcmp(status->code, FROGLET_LEAVE_CATCH) != 0 &&
        strcmp(status->code, FROGLET_BARE_THROW) != 0;
}

/*
 * Boxed enums. An enum the emitter cannot hold as a value struct — a payload that holds a reference, a nullable
 * enum, one in an `Any` slot — is a cell: the record layout, uniform fields for the payloads, and for its
 * definition the variant's own static FrogletRecordDef, one per variant in a table per enum. The variant's
 * definition carries the payload contracts, so froglet_record_init_field checks them as the virtual machine's
 * MAKE_ENUM does; releasing and comparing are the record's, since a cell is a cell. The kind is the only
 * difference, and it is what keeps an enum from passing for a record.
 */
static inline FrogletValue froglet_enum_new(const FrogletRecordDef *variant, FrogletStatus *status) {
    FrogletValue value = froglet_record_new_bare(variant, status);
    if (value.kind == FROGLET_RECORD) {
        value.kind = FROGLET_ENUM;
        value.variant = variant->variant;
    }
    return value;
}

static inline bool froglet_is_variant(FrogletValue value, const FrogletRecordDef *variant) {
    return value.kind == FROGLET_ENUM && froglet_definition_of(froglet_as_record(value)) == variant;
}

/* The position of a boxed enum's variant in its enum's table, or -1 when the value is not of that enum. */
static inline int32_t froglet_variant_index(FrogletValue value, const FrogletRecordDef *variants, int32_t count) {
    if (value.kind != FROGLET_ENUM)
        return -1;
    /* The variants are one array, so a variant's index is its offset in it: no search. SyntaxKind has hundreds of
     * variants, and the loop this replaces made every test of a token's kind walk them. Compared as integers,
     * since a definition of another enum lies outside the array. */
    uintptr_t offset = (uintptr_t)froglet_definition_of(froglet_as_record(value)) - (uintptr_t)variants;
    if (offset >= (uintptr_t)count * sizeof(FrogletRecordDef) || offset % sizeof(FrogletRecordDef) != 0)
        return -1;
    return (int32_t)(offset / sizeof(FrogletRecordDef));
}

/* A payload of a boxed enum, borrowed: valid while the cell is. Only after a payload count check. */
static inline FrogletValue froglet_enum_payload(FrogletValue value, int32_t index) {
    return froglet_record_part(froglet_as_record(value), index);
}

static inline bool froglet_enum_has_payload(FrogletValue value, int32_t index) {
    return value.kind == FROGLET_ENUM && froglet_field_count_of(froglet_as_record(value)) > index;
}

/* Ordinal equality of two static strings, which is .NET's string equality for text that encodes to UTF-8. */
static inline bool froglet_cstr_equals(const char *left, const char *right) {
    return left == right || strcmp(left, right) == 0;
}

/*
 * The caught-error stack, which is the interpreter's `_caughtErrors` reproduced rather than approximated.
 * A handler pushes the error it receives, LEAVE_CATCH pops it, and a bare `throw` rethrows and pops the top.
 * The interpreter does not pop on every way out of a catch block — a `return` inside one leaves its entry
 * behind — so a bare `throw` further out can rethrow an error other than the one its own catch received.
 * Reproducing the stack is what keeps the native answer equal to the interpreter's in that case too.
 *
 * Static per unit, like everything else in this header, because a unit is one thread's code.
 */
FROGLET_MAYBE_UNUSED FROGLET_UNIT_STATE FROGLET_RT_TLS froglet_error_value *froglet_caught_errors;
FROGLET_MAYBE_UNUSED FROGLET_UNIT_STATE FROGLET_RT_TLS int64_t froglet_caught_count;
FROGLET_MAYBE_UNUSED FROGLET_UNIT_STATE FROGLET_RT_TLS int64_t froglet_caught_capacity;

/*
 * The runtime failures whose message the native runtime writes exactly as the interpreter does. Every other
 * runtime message carries something the interpreter adds — a type it found, an index, a name — so reading it
 * is refused at run time (froglet_error_message) rather than answered with different text.
 */
#ifdef FROGLET_RT_WORKERS
/* Defined in froglet-rt.c's std.workers section: whether this thread's worker failure with this text is exact. */
FROGLET_RT_API bool froglet_workers_message_exact(const char *message);
#endif

static inline bool froglet_message_is_exact(const char *code, const char *message) {
#ifdef FROGLET_RT_WORKERS
    if (froglet_workers_message_exact(message))
        return true;
#endif
    return (strcmp(code, FROGLET_DIVIDE_BY_ZERO) == 0 && strcmp(message, "Division by zero.") == 0) ||
        (strcmp(code, FROGLET_OVERFLOW) == 0 && strcmp(message, "Integer arithmetic overflow.") == 0) ||
        (strcmp(code, FROGLET_ENUM_PAYLOAD) == 0 &&
            strcmp(message, "Enum payload access does not match the selected variant.") == 0) ||
        /* A NaN key or range bound for a Float-keyed sorted collection (CFunctionEmitter.SortedCollections.cs):
           the only value such a key can be refused for, so the interpreter's text is constant. */
        (strcmp(code, "FLET2508") == 0 &&
            (strcmp(message, "A SortedMap orders numbers or Strings, one kind per collection, and cannot hold "
                "'Float' NaN here.") == 0 ||
             strcmp(message, "A SortedSet orders numbers or Strings, one kind per collection, and cannot hold "
                "'Float' NaN here.") == 0 ||
             strcmp(message, "A SortedMap range needs two bounds of its own key kind, all numbers or all Strings.") == 0 ||
             strcmp(message, "A SortedSet range needs two bounds of its own key kind, all numbers or all Strings.") == 0)) ||
        /* The standard-library globals' constant messages (the section at the end of this file). */
        (strcmp(code, "FLET2009") == 0 &&
            (strcmp(message, "Cannot convert NaN to Int.") == 0 ||
             strcmp(message, "Cannot convert Infinity to Int.") == 0 ||
             strcmp(message, "Cannot convert -Infinity to Int.") == 0)) ||
        (strcmp(code, "FLET2507") == 0 &&
            (strcmp(message, "min() requires a non-empty collection.") == 0 ||
             strcmp(message, "max() requires a non-empty collection.") == 0)) ||
        (strcmp(code, "FLET2505") == 0 && strcmp(message, "A range step cannot be zero.") == 0);
}

/*
 * The error the last `throw` put in the status, so the handler that catches it receives that very error — its
 * site and whether its message is exact — rather than a runtime failure's anonymous one. A throw writes into a
 * clean status, nothing else can write until it is caught, and the pointers are compared, so a runtime failure
 * is never mistaken for it.
 */
FROGLET_MAYBE_UNUSED FROGLET_UNIT_STATE FROGLET_RT_TLS froglet_error_value froglet_thrown_error;
FROGLET_MAYBE_UNUSED FROGLET_UNIT_STATE FROGLET_RT_TLS bool froglet_thrown_pending;

static inline void froglet_throw(FrogletStatus *status, froglet_error_value error) {
    froglet_fail(status, error.code, error.message);
    /* The status names the error's texts: the last one thrown holds them until another is. */
    FrogletErrorObject *before = froglet_thrown_error.texts;
    if (error.texts != NULL)
        error.texts->references++;
    froglet_thrown_error = error;
    froglet_thrown_pending = true;
    if (before != NULL)
        froglet_error_texts_release(before);
}

/*
 * The catch of a unit that never reads an error's message and never boxes one: the error's exactness and site
 * are never observed there, so nothing is kept for them. Keeping them cost the exceptions kernel half again
 * its time (0.77 ms against 0.93 ms), though only a throw and its catch touch them. FLET_CATCH and FLET_THROW,
 * defined by each unit, choose between the two forms.
 */
static inline froglet_error_value froglet_catch_plain(FrogletStatus *status) {
    froglet_error_value caught = { status->code, status->message, -1, 0, 0, false, NULL, NULL };
    status->code = NULL;
    status->message = NULL;
    return caught;
}

/* Takes the failure out of the status, which is how a handler starts: the status is clean again. */
static inline froglet_error_value froglet_catch(FrogletStatus *status) {
    froglet_error_value caught;
    if (froglet_thrown_pending && status->code == froglet_thrown_error.code &&
            status->message == froglet_thrown_error.message) {
        caught = froglet_thrown_error;
    } else {
        caught.code = status->code;
        caught.message = status->message;
        caught.site = -1;
        caught.site_length = 0;
        caught.site_source = 0;
        caught.exact = froglet_message_is_exact(status->code, status->message);
        caught.object = NULL;
        caught.texts = NULL;
    }
    froglet_thrown_pending = false;
    status->code = NULL;
    status->message = NULL;
    return caught;
}

static inline bool froglet_caught_push(froglet_error_value error, FrogletStatus *status) {
    if (froglet_caught_count == froglet_caught_capacity) {
        int64_t grown = froglet_caught_capacity < 8 ? 8 : froglet_caught_capacity * 2;
        froglet_error_value *errors = (froglet_error_value *)froglet_mem_realloc(
            froglet_caught_errors, (size_t)grown * sizeof(froglet_error_value));
        if (errors == NULL) {
            froglet_fail(status, FROGLET_OUT_OF_MEMORY, "The caught-error stack could not grow.");
            return false;
        }
        froglet_caught_errors = errors;
        froglet_caught_capacity = grown;
    }
    froglet_caught_errors[froglet_caught_count++] = error;
    return true;
}

static inline bool froglet_leave_catch(FrogletStatus *status) {
    if (froglet_caught_count == 0) {
        froglet_fail(status, FROGLET_LEAVE_CATCH, "LEAVE_CATCH was executed without an active caught error.");
        return false;
    }
    froglet_caught_count--;
    return true;
}

/* A bare `throw`: the top caught error fails again, and leaves the stack. Always reports a failure. */
static inline void froglet_rethrow(FrogletStatus *status) {
    if (froglet_caught_count == 0) {
        froglet_fail(status, FROGLET_BARE_THROW, "A bare throw was executed without an active caught error.");
        return;
    }
    froglet_error_value error = froglet_caught_errors[--froglet_caught_count];
    froglet_throw(status, error);
}

/*
 * A boxed Error, for one that reaches a dynamic slot — a global, an Any, a list of them. It is a cell laid out
 * as a record with no fields under a static definition of its own, so releasing it and pooling it are the
 * record's, and its kind keeps it from passing for one. Its strings are static, or its texts hold them.
 */
typedef struct FrogletErrorCell {
    FrogletRecordHeader header;
    froglet_error_value error;
} FrogletErrorCell;

static const FrogletFieldCheck froglet_error_checks[1] = { { FROGLET_CHECK_ANY, 0, true, NULL } };
FROGLET_MAYBE_UNUSED static const FrogletRecordDef froglet_error_definition = {
    "Error", 0, froglet_error_checks, (uint16_t)sizeof(FrogletErrorCell), NULL, FROGLET_NUMBERED(ERROR)
};

static inline FrogletValue froglet_error_box(froglet_error_value error, FrogletStatus *status) {
    /* native-objects: an Error that is an error-class instance is that instance, as the interpreter's is. */
    if (error.object != NULL)
        return froglet_retain(error.object->value);
    FrogletValue boxed = froglet_record_new_bare(&froglet_error_definition, status);
    if (boxed.kind != FROGLET_RECORD)
        return boxed;
    boxed.kind = FROGLET_ERROR;
    if (error.texts != NULL)
        error.texts->references++;
    ((FrogletErrorCell *)(void *)froglet_as_record(boxed))->error = error;
    return boxed;
}

static void froglet_error_cell_end(FrogletRecord *record) {
    froglet_error_texts_release(((FrogletErrorCell *)(void *)record)->error.texts);
}

/* A dynamic value read back as an Error. Reached only where the type says it is one; a mismatch is FLET9031. */
static inline froglet_error_value froglet_error_of_object(
        FrogletValue value, int32_t site, int32_t site_length, int32_t site_source, FrogletStatus *status);

/* native-objects: whether a dynamic value is an Error — a boxed one, or an instance of a class extending it. */
static inline bool froglet_is_error_value(FrogletValue value) {
    return value.kind == FROGLET_ERROR ||
        (value.kind == FROGLET_OBJECT && froglet_class_of((const FrogletObject *)value.payload.reference)->error_code != 0);
}

static inline froglet_error_value froglet_error_unbox(FrogletValue value, FrogletStatus *status) {
    if (value.kind == FROGLET_OBJECT && froglet_is_error_value(value))
        return froglet_error_of_object(value, -1, 0, 0, status);
    if (value.kind != FROGLET_ERROR) {
        froglet_error_value none = { NULL, NULL, -1, 0, 0, false, NULL, NULL };
        froglet_fail(status, FROGLET_KIND_MISMATCH, "A Froglet value of the wrong kind reached a typed slot.");
        return none;
    }
    return ((FrogletErrorCell *)(void *)froglet_as_record(value))->error;
}

/*
 * FletRuntimeError is a record: two errors are equal when their codes, messages and source positions are.
 * Natively a program's Error(...) knows its position and a runtime failure does not, so two runtime failures
 * are equal here only when they are the same cell.
 */
static inline bool froglet_error_equals(FrogletValue left, FrogletValue right) {
    if (left.payload.reference == right.payload.reference)
        return true;
    froglet_error_value a = ((FrogletErrorCell *)left.payload.reference)->error;
    froglet_error_value b = ((FrogletErrorCell *)right.payload.reference)->error;
    if (a.site < 0 || b.site < 0)
        return false;
    return a.site == b.site && a.site_length == b.site_length && a.site_source == b.site_source &&
        strcmp(a.code, b.code) == 0 && strcmp(a.message, b.message) == 0;
}

/* ====================================================================================================== *
 * END sum types and errors.
 * ====================================================================================================== */

/* Strings, maps and list slices. FletCCompiler splices this file in place of the line when it embeds the
 * header, so a generated unit still needs only froglet-rt.h beside it. */
#include "froglet-rt-text.h"

/* Where the cycle collector's state byte sits in a cell, by its kind (froglet_cycle_note, and the collector in
 * froglet-rt.c). A capture cell, which has no value kind, is named by FROGLET_CAPTURE_CELL. Offsets rather than
 * addresses, so that clang turns the switch into one table load and inlines it into every release. */
static inline FROGLET_ALWAYS_INLINE size_t froglet_collector_offset(uint8_t type) {
    switch (type) {
        case FROGLET_RECORD:
        case FROGLET_ENUM:
        case FROGLET_ERROR: /* a boxed Error is a record-layout cell */
            return offsetof(FrogletRecordHeader, collector);
        case FROGLET_LIST:
            return offsetof(FrogletList, collector);
        case FROGLET_OBJECT:
            return offsetof(FrogletObject, collector);
        case FROGLET_FUNCTION:
            return offsetof(FrogletClosure, collector);
        case FROGLET_MAP:
        case FROGLET_SET: /* a set is a map cell without values */
            return offsetof(FrogletMap, collector);
        case FROGLET_DEQUE:
            return offsetof(FrogletDeque, collector);
        case FROGLET_PRIORITY_QUEUE:
            return offsetof(FrogletPriorityQueue, collector);
        case FROGLET_SORTED_SET:
        case FROGLET_SORTED_MAP:
            return offsetof(FrogletSortedTree, collector);
        case FROGLET_SLOT_MAP:
            return offsetof(FrogletSlotMap, collector);
        case FROGLET_PERSISTENT_LIST:
            return offsetof(FrogletPersistentList, collector);
        case FROGLET_PERSISTENT_MAP:
            return offsetof(FrogletPersistentMap, collector);
        case FROGLET_VECTOR_NODE:
            return offsetof(FrogletVectorNode, collector);
        case FROGLET_CHAMP_NODE:
            return offsetof(FrogletChampNode, collector);
        default:
            return offsetof(FrogletCell, collector);
    }
}

static inline FROGLET_ALWAYS_INLINE uint8_t *froglet_collector_state(void *cell, uint8_t type) {
    return (uint8_t *)cell + froglet_collector_offset(type);
}

/* ======================================================================================================
 * Sum types and errors, part 2: what needs the native String of froglet-rt-text.h.
 * ====================================================================================================== */

/*
 * A native String from a static C string: an Error's code or message, read as a String. The text is UTF-8 —
 * a literal the emitter rendered, or a runtime code — and becomes UTF-16 code units, one byte each while every
 * unit fits in one, as every native String is held.
 */
static inline FrogletValue froglet_text_from_cstr(const char *source, FrogletStatus *status) {
    const unsigned char *bytes = (const unsigned char *)source;
    int64_t units = 0;
    int wide = 0;
    for (size_t index = 0; bytes[index] != 0;) {
        uint32_t point;
        if (bytes[index] < 0x80) { point = bytes[index]; index += 1; }
        else if ((bytes[index] & 0xE0) == 0xC0) { point = (uint32_t)(bytes[index] & 0x1F) << 6 | (bytes[index + 1] & 0x3F); index += 2; }
        else if ((bytes[index] & 0xF0) == 0xE0) { point = (uint32_t)(bytes[index] & 0x0F) << 12 | (uint32_t)(bytes[index + 1] & 0x3F) << 6 | (bytes[index + 2] & 0x3F); index += 3; }
        else { point = 0x10000; index += 4; }
        units += point >= 0x10000 ? 2 : 1;
        if (point > 0xFF)
            wide = 1;
    }
    FrogletString *text = froglet_text_allocate(units, wide, status);
    if (text == NULL)
        return froglet_null();
    int64_t at = 0;
    for (size_t index = 0; bytes[index] != 0;) {
        uint32_t point;
        if (bytes[index] < 0x80) { point = bytes[index]; index += 1; }
        else if ((bytes[index] & 0xE0) == 0xC0) { point = (uint32_t)(bytes[index] & 0x1F) << 6 | (bytes[index + 1] & 0x3F); index += 2; }
        else if ((bytes[index] & 0xF0) == 0xE0) { point = (uint32_t)(bytes[index] & 0x0F) << 12 | (uint32_t)(bytes[index + 1] & 0x3F) << 6 | (bytes[index + 2] & 0x3F); index += 3; }
        else { point = (uint32_t)(bytes[index] & 0x07) << 18 | (uint32_t)(bytes[index + 1] & 0x3F) << 12 | (uint32_t)(bytes[index + 2] & 0x3F) << 6 | (bytes[index + 3] & 0x3F); index += 4; }
        if (point >= 0x10000) {
            point -= 0x10000;
            froglet_text_wide_units(text)[at++] = (uint16_t)(0xD800 | (point >> 10));
            froglet_text_wide_units(text)[at++] = (uint16_t)(0xDC00 | (point & 0x3FF));
        } else if (wide) {
            froglet_text_wide_units(text)[at++] = (uint16_t)point;
        } else {
            froglet_text_bytes(text)[at++] = (uint8_t)point;
        }
    }
    text->length = units;
    return froglet_from_text(text);
}

#define FROGLET_MESSAGE_UNAVAILABLE "FLET9032"

/*
 * `error.message` as a String. A runtime failure whose text the interpreter writes differently — it adds the
 * type it found, the index, the name — has no exact native answer, so reading it stops the program with
 * FLET9032 instead of printing other words; like a kind mismatch, no handler can catch it. The emitter refuses
 * none of this statically because which failure a handler receives is only known when it runs.
 */
static inline FrogletValue froglet_error_field(froglet_error_value error, bool code);

static inline FrogletValue froglet_error_message(froglet_error_value error, FrogletStatus *status) {
    /* native-objects: an instance's `message` is its field, read now, as the interpreter reads it. */
    if (error.object != NULL)
        return froglet_error_field(error, false);
    if (!error.exact) {
        froglet_fail(status, FROGLET_MESSAGE_UNAVAILABLE,
            "The native runtime does not reproduce the interpreter's message for this failure.");
        return froglet_null();
    }
    return froglet_text_from_cstr(error.message, status);
}

/* ====================================================================================================== *
 * END sum types and errors, part 2.
 * ====================================================================================================== */

/* ==== native-objects, part 2: error-class instances as Errors ========================================== */

FROGLET_MAYBE_UNUSED FROGLET_UNIT_STATE FROGLET_RT_TLS FrogletErrorObject *froglet_error_objects;
/* Entries whose instances were released when an entry point returned: their strings may still be what the
 * status the host reads names, so they are freed when the next entry point returns. */
FROGLET_MAYBE_UNUSED FROGLET_UNIT_STATE FROGLET_RT_TLS FrogletErrorObject *froglet_error_objects_retired;

/* A String as a C string in UTF-8, as .NET encodes one (see froglet_print_units); NULL when out of memory. */
static inline char *froglet_text_to_cstr(const FrogletString *text) {
    /* A narrow string's units are Latin-1: ASCII copies as it is, a unit above 0x7F takes two bytes. Taken
     * before the general loop, which reads every unit through froglet_text_unit twice: writing a 2 MB dump
     * through fopen/fwrite spent more time here than in the dump. */
    if (!text->wide) {
        const uint8_t *units = froglet_text_bytes(text);
        size_t length = (size_t)text->length;
        size_t high = 0;
        for (size_t index = 0; index < length; index++)
            high += units[index] >> 7;
        char *out = (char *)malloc(length + high + 1);
        if (out == NULL)
            return NULL;
        if (high == 0) {
            memcpy(out, units, length);
            out[length] = '\0';
            return out;
        }
        size_t at = 0;
        for (size_t index = 0; index < length; index++) {
            uint8_t unit = units[index];
            if (unit < 0x80u) {
                out[at++] = (char)unit;
            } else {
                out[at++] = (char)(0xC0u | (unit >> 6));
                out[at++] = (char)(0x80u | (unit & 0x3Fu));
            }
        }
        out[at] = '\0';
        return out;
    }
    size_t bytes = 1;
    for (int pass = 0; pass < 2; pass++) {
        char *out = NULL;
        if (pass == 1) {
            out = (char *)malloc(bytes);
            if (out == NULL)
                return NULL;
        }
        size_t at = 0;
        for (int64_t index = 0; index < text->length; index++) {
            uint32_t point = froglet_text_unit(text, index);
            if (point >= 0xD800u && point <= 0xDBFFu && index + 1 < text->length) {
                uint32_t low = froglet_text_unit(text, index + 1);
                if (low >= 0xDC00u && low <= 0xDFFFu) {
                    point = 0x10000u + ((point - 0xD800u) << 10) + (low - 0xDC00u);
                    index++;
                }
            }
            if (point >= 0xD800u && point <= 0xDFFFu)
                point = 0xFFFDu;
            unsigned char encoded[4];
            size_t count;
            if (point < 0x80u) {
                encoded[0] = (unsigned char)point;
                count = 1;
            } else if (point < 0x800u) {
                encoded[0] = (unsigned char)(0xC0u | (point >> 6));
                encoded[1] = (unsigned char)(0x80u | (point & 0x3Fu));
                count = 2;
            } else if (point < 0x10000u) {
                encoded[0] = (unsigned char)(0xE0u | (point >> 12));
                encoded[1] = (unsigned char)(0x80u | ((point >> 6) & 0x3Fu));
                encoded[2] = (unsigned char)(0x80u | (point & 0x3Fu));
                count = 3;
            } else {
                encoded[0] = (unsigned char)(0xF0u | (point >> 18));
                encoded[1] = (unsigned char)(0x80u | ((point >> 12) & 0x3Fu));
                encoded[2] = (unsigned char)(0x80u | ((point >> 6) & 0x3Fu));
                encoded[3] = (unsigned char)(0x80u | (point & 0x3Fu));
                count = 4;
            }
            if (out != NULL)
                memcpy(out + at, encoded, count);
            at += count;
        }
        if (out != NULL) {
            out[at] = '\0';
            return out;
        }
        bytes = at + 1;
    }
    return NULL;
}

/* ==== extern: strings and pointers across the C ABI (FROGLET_SPEC.md §14.6.2) ============================ */

/*
 * A native function is declared under the unit's own name, flet_extern_<symbol>, bound to the library's symbol by
 * an assembler label: the platform's symbol prefix (`_` on Apple targets, none on ELF and 64-bit Windows) and
 * the symbol. A prototype written in Froglet's terms — `uint64_t` where libc says `size_t`, `const char *` where
 * it says `char *` — therefore never conflicts with a system header this unit includes, while calling the very
 * function the header declares.
 */
#define FROGLET_EXTERN_STRINGIFY_(text) #text
#define FROGLET_EXTERN_STRINGIFY(text) FROGLET_EXTERN_STRINGIFY_(text)
#ifdef __USER_LABEL_PREFIX__
#define FROGLET_EXTERN_SYMBOL(symbol) __asm__(FROGLET_EXTERN_STRINGIFY(__USER_LABEL_PREFIX__) #symbol)
#else
#define FROGLET_EXTERN_SYMBOL(symbol) __asm__(#symbol)
#endif

#define FROGLET_EXTERN_NULL "FLET3105"
#define FROGLET_EXTERN_CONTRACT "FLET2005"

/*
 * The next code point of `length` bytes of UTF-8 from *at, which it advances, decoded as .NET's Encoding.UTF8
 * decodes them: an ill-formed sequence is one U+FFFD per maximal subpart (Unicode §3.9, the WHATWG decoder) —
 * an invalid lead byte alone, or a valid prefix cut short, whose offending byte starts the next sequence.
 * Overlong forms, surrogates and points above U+10FFFF are refused through the lead byte's ranges.
 */
static inline uint32_t froglet_utf8_next(const uint8_t *bytes, size_t length, size_t *at) {
    size_t index = *at;
    uint8_t lead = bytes[index++];
    uint32_t point;
    int needed;
    uint8_t lower = 0x80, upper = 0xBF;
    if (lead < 0x80) {
        *at = index;
        return lead;
    }
    if (lead >= 0xC2 && lead <= 0xDF) {
        needed = 1;
        point = lead & 0x1Fu;
    } else if (lead >= 0xE0 && lead <= 0xEF) {
        needed = 2;
        point = lead & 0x0Fu;
        if (lead == 0xE0) lower = 0xA0;
        else if (lead == 0xED) upper = 0x9F;
    } else if (lead >= 0xF0 && lead <= 0xF4) {
        needed = 3;
        point = lead & 0x07u;
        if (lead == 0xF0) lower = 0x90;
        else if (lead == 0xF4) upper = 0x8F;
    } else {
        *at = index;
        return 0xFFFDu;
    }
    while (needed > 0) {
        if (index >= length || bytes[index] < lower || bytes[index] > upper) {
            *at = index;
            return 0xFFFDu;
        }
        point = (point << 6) | (bytes[index] & 0x3Fu);
        index++;
        needed--;
        lower = 0x80;
        upper = 0xBF;
    }
    *at = index;
    return point;
}

/* `length` bytes of UTF-8 as a new String, in the canonical form every native String has. */
static inline FrogletValue froglet_text_from_utf8(const uint8_t *bytes, size_t length, FrogletStatus *status) {
    int64_t units = 0;
    int wide = 0;
    for (size_t at = 0; at < length;) {
        if (bytes[at] < 0x80) {
            size_t plain = froglet_utf8_plain(bytes, length, at);
            if (plain > 0) {
                at += plain;
                units += (int64_t)plain;
                continue;
            }
        }
        uint32_t point = froglet_utf8_next(bytes, length, &at);
        units += point >= 0x10000u ? 2 : 1;
        if (point > 0xFFu)
            wide = 1;
    }
    FrogletString *text = froglet_text_allocate(units, wide, status);
    if (text == NULL)
        return froglet_null();
    int64_t written = 0;
    for (size_t at = 0; at < length;) {
        size_t plain = bytes[at] < 0x80 ? froglet_utf8_plain(bytes, length, at) : 0;
        if (plain > 0) {
            if (wide) {
                uint16_t *to = froglet_text_wide_units(text) + written;
                for (size_t k = 0; k < plain; k++)
                    to[k] = bytes[at + k];
            } else {
                memcpy(froglet_text_bytes(text) + written, bytes + at, plain);
            }
            written += (int64_t)plain;
            at += plain;
            continue;
        }
        uint32_t point = froglet_utf8_next(bytes, length, &at);
        if (point >= 0x10000u) {
            point -= 0x10000u;
            froglet_text_wide_units(text)[written++] = (uint16_t)(0xD800u | (point >> 10));
            froglet_text_wide_units(text)[written++] = (uint16_t)(0xDC00u | (point & 0x3FFu));
        } else if (wide) {
            froglet_text_wide_units(text)[written++] = (uint16_t)point;
        } else {
            froglet_text_bytes(text)[written++] = (uint8_t)point;
        }
    }
    text->length = units;
    return froglet_from_text(text);
}

/*
 * A String argument as the NUL-terminated UTF-8 a C function reads, which the caller frees once the call has
 * returned. NULL for a null `String?`, and NULL without trying once the status has failed, so a call with
 * several strings converts them in turn and frees them all at one check. U+0000 cannot be in a C string — the
 * library would read a shorter one — so it is the contract error, as on the virtual machine.
 */
static inline char *froglet_extern_text_arg(FrogletValue value, bool nullable, FrogletStatus *status) {
    if (status->code != NULL || (nullable && value.kind == FROGLET_NULL))
        return NULL;
    const FrogletString *text = froglet_as_text(value);
    bool has_zero = false;
    if (!text->wide) {
        has_zero = text->length > 0 && memchr(froglet_text_bytes(text), 0, (size_t)text->length) != NULL;
    } else {
        for (int64_t index = 0; index < text->length && !has_zero; index++)
            has_zero = froglet_text_unit(text, index) == 0;
    }
    if (has_zero) {
        froglet_fail(status, FROGLET_EXTERN_CONTRACT,
            "A String passed to a native function contains U+0000, which a C string cannot hold.");
        return NULL;
    }
    char *bytes = froglet_text_to_cstr(text);
    if (bytes == NULL)
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A String could not be converted for a native function.");
    return bytes;
}

/* A C string a native function returned, copied into a new String; NULL is null for `String?`, else FLET3105. */
static inline FrogletValue froglet_extern_text_result(const char *text, bool nullable, FrogletStatus *status) {
    if (text == NULL) {
        if (!nullable)
            froglet_fail(status, FROGLET_EXTERN_NULL,
                "A native function returned NULL where its declaration promises a String.");
        return froglet_null();
    }
    return froglet_text_from_utf8((const uint8_t *)text, strlen(text), status);
}

/* A `Pointer?` argument: the address its Int holds, or NULL for null. */
static inline void *froglet_extern_pointer_arg(FrogletValue value) {
    return value.kind == FROGLET_NULL ? NULL : (void *)(intptr_t)(int64_t)value.payload.bits;
}

/* A `Pointer` result: its address as the Int a Pointer is; NULL is FLET3105. */
static inline int64_t froglet_extern_pointer_result(void *pointer, FrogletStatus *status) {
    if (pointer == NULL) {
        froglet_fail(status, FROGLET_EXTERN_NULL,
            "A native function returned NULL where its declaration promises a Pointer.");
        return 0;
    }
    return (int64_t)(intptr_t)pointer;
}

/* What a library left in a `ref Pointer`: NULL is FLET3105, and the variable keeps what it held. */
static inline int64_t froglet_extern_pointer_ref_result(void *pointer, int64_t previous, FrogletStatus *status) {
    if (pointer == NULL) {
        froglet_fail(status, FROGLET_EXTERN_NULL, "A native function left NULL in a 'ref Pointer'.");
        return previous;
    }
    return (int64_t)(intptr_t)pointer;
}

/* A `Pointer?` result, or what a library left in a `ref Pointer?`: null for NULL. */
static inline FrogletValue froglet_extern_nullable_pointer_result(void *pointer) {
    return pointer == NULL ? froglet_null() : froglet_from_i64((int64_t)(intptr_t)pointer);
}

/* The field an Error instance keeps its code or message in, borrowed. */
static inline FrogletValue froglet_error_object_field(FrogletValue value, bool code) {
    const FrogletObject *object = (const FrogletObject *)value.payload.reference;
    uint16_t offset = code ? froglet_class_of(object)->error_code : froglet_class_of(object)->error_message;
    uint32_t tag = FROGLET_PLACE_WIDE;
    for (uint16_t index = 0; froglet_class_of(object)->places != NULL && index < froglet_class_of(object)->place_count; index++) {
        if (froglet_class_of(object)->places[index].offset == offset)
            tag = froglet_class_of(object)->places[index].tag;
    }
    return froglet_place_read((const char *)object + offset, tag);
}

/*
 * The code or message the interpreter's CreateThrownError gives a thrown instance: its field, when that is a
 * non-empty String, or else the class name. NULL only when out of memory.
 */
static inline const char *froglet_error_object_text(FrogletValue value, bool code, char **owned) {
    FrogletValue field = froglet_error_object_field(value, code);
    *owned = NULL;
    if (field.kind == FROGLET_STRING && froglet_as_text(field)->length > 0) {
        *owned = froglet_text_to_cstr(froglet_as_text(field));
        return *owned;
    }
    return froglet_class_of((const FrogletObject *)value.payload.reference)->name;
}

/* An error-class instance as an Error: thrown, passed where an Error is expected, or read from an Any. */
static inline froglet_error_value froglet_error_of_object(
        FrogletValue value, int32_t site, int32_t site_length, int32_t site_source, FrogletStatus *status) {
    froglet_error_value error = { FROGLET_OUT_OF_MEMORY, "An Error instance could not be kept.", -1, 0, 0, false,
        NULL, NULL };
    FrogletErrorObject *entry = (FrogletErrorObject *)malloc(sizeof *entry);
    if (entry == NULL) {
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "An Error instance could not be kept.");
        return error;
    }
    entry->code = froglet_error_object_text(value, true, &entry->owned_code);
    entry->message = froglet_error_object_text(value, false, &entry->owned_message);
    if (entry->code == NULL || entry->message == NULL) {
        free(entry->owned_code);
        free(entry->owned_message);
        free(entry);
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "An Error instance could not be kept.");
        return error;
    }
    entry->value = froglet_retain(value);
    entry->next = froglet_error_objects;
    froglet_error_objects = entry;
    error.code = entry->code;
    error.message = entry->message;
    error.site = site;
    error.site_length = site_length;
    error.site_source = site_source;
    error.exact = true;
    error.object = entry;
    return error;
}

/*
 * `Error(code, message)` whose message is a String computed at run time — `panic("unknown '${name}'")`, an assert's
 * message: the text is kept as an instance's is, in an entry with no instance, so the Error stays two C strings
 * that live until the entry point after this one returns, and its message is exactly the program's.
 */
static inline froglet_error_value froglet_error_of_text(const char *code, FrogletValue message, int32_t site,
        int32_t site_length, int32_t site_source, FrogletStatus *status) {
    froglet_error_value error = { FROGLET_OUT_OF_MEMORY, "An Error message could not be kept.", -1, 0, 0, false,
        NULL, NULL };
    FrogletErrorObject *entry = (FrogletErrorObject *)malloc(sizeof *entry);
    char *text = entry != NULL ? froglet_text_to_cstr(froglet_as_text(message)) : NULL;
    if (text == NULL) {
        free(entry);
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "An Error message could not be kept.");
        return error;
    }
    entry->value = froglet_null();
    entry->code = code;
    entry->message = text;
    entry->owned_code = NULL;
    entry->owned_message = text;
    entry->next = froglet_error_objects;
    froglet_error_objects = entry;
    error.code = code;
    error.message = text;
    error.site = site;
    error.site_length = site_length;
    error.site_source = site_source;
    error.exact = true;
    return error;
}

/*
 * `Error(code, message)` whose code is a String computed at run time — a function that builds the Errors it is
 * asked for, `Error(code, text)` with the code a parameter: the code is kept as froglet_error_of_text keeps a
 * message, and the message is such a String too or, when `literal_message` is not NULL, that literal.
 *
 * The runtime keeps a few codes for failures no handler may catch (froglet_catchable). The emitter refuses one of
 * them as a literal (FLETC1513); computed, it is known only here. On the virtual machine such an Error is an
 * ordinary one a handler catches, natively it would not be, so the program stops with FLET9032, as when a message
 * has no exact native answer, rather than run on with a different outcome.
 */
static inline froglet_error_value froglet_error_of_texts(FrogletValue code, FrogletValue message,
        const char *literal_message, int32_t site, int32_t site_length, int32_t site_source, FrogletStatus *status) {
    froglet_error_value error = { FROGLET_OUT_OF_MEMORY, "An Error message could not be kept.", -1, 0, 0, false,
        NULL, NULL };
    FrogletErrorObject *entry = (FrogletErrorObject *)malloc(sizeof *entry);
    char *code_text = entry != NULL ? froglet_text_to_cstr(froglet_as_text(code)) : NULL;
    char *text = code_text != NULL && literal_message == NULL ? froglet_text_to_cstr(froglet_as_text(message)) : NULL;
    if (code_text == NULL || (literal_message == NULL && text == NULL)) {
        free(code_text);
        free(entry);
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "An Error message could not be kept.");
        return error;
    }
    if (strcmp(code_text, FROGLET_LEAVE_CATCH) == 0 || strcmp(code_text, FROGLET_BARE_THROW) == 0 ||
            strcmp(code_text, FROGLET_OUT_OF_MEMORY) == 0 || strcmp(code_text, FROGLET_KIND_MISMATCH) == 0 ||
            strcmp(code_text, FROGLET_MESSAGE_UNAVAILABLE) == 0 || strcmp(code_text, FROGLET_FUEL_EXHAUSTED) == 0 ||
            strcmp(code_text, "FLET5002") == 0) {
        free(code_text);
        free(text);
        free(entry);
        froglet_fail(status, FROGLET_MESSAGE_UNAVAILABLE,
            "An Error was built with a code the native runtime keeps for failures no handler may catch.");
        error.code = FROGLET_MESSAGE_UNAVAILABLE;
        return error;
    }
    entry->value = froglet_null();
    entry->code = code_text;
    entry->message = text != NULL ? text : literal_message;
    entry->owned_code = code_text;
    entry->owned_message = text;
    entry->next = froglet_error_objects;
    froglet_error_objects = entry;
    error.code = entry->code;
    error.message = entry->message;
    error.site = site;
    error.site_length = site_length;
    error.site_source = site_source;
    error.exact = true;
    return error;
}

/*
 * An Error the functions above just made, taken out of the thread's list, where what holds its texts stays until an
 * entry point returns: the caller holds them, one count, and lets go of them (froglet_error_texts_release) once the
 * Error is boxed or thrown. For a program that makes them by the million (fletllvm).
 */
static inline froglet_error_value froglet_error_counted(froglet_error_value error) {
    if (froglet_error_objects != NULL && froglet_error_objects->message == error.message) {
        error.texts = froglet_error_objects;
        froglet_error_objects = error.texts->next;
        error.texts->next = NULL;
        error.texts->references = 1;
    }
    return error;
}

/* `error.code` or `error.message` of an Error that is an instance: the field itself, as GET_NATIVE_PROPERTY
 * reads it, so a code the program changed after the throw is the code it reads. */
static inline FrogletValue froglet_error_field(froglet_error_value error, bool code) {
    return froglet_retain(froglet_error_object_field(error.object->value, code));
}

/* `error.code` as a String, an instance's field or the code's own text. */
static inline FrogletValue froglet_error_code_text(froglet_error_value error, FrogletStatus *status) {
    if (error.object != NULL)
        return froglet_error_field(error, true);
    return froglet_text_from_cstr(error.code, status);
}

/* The instance an Error is, borrowed, or null: what a field read or an `is` of an error class sees. */
static inline FrogletValue froglet_error_object_value(froglet_error_value error) {
    return error.object != NULL ? error.object->value : froglet_null();
}

/* At an entry point's return: the instances go back, and the entries of the previous call are freed. */
static inline void froglet_error_objects_release(void) {
    while (froglet_error_objects_retired != NULL) {
        FrogletErrorObject *entry = froglet_error_objects_retired;
        froglet_error_objects_retired = entry->next;
        free(entry->owned_code);
        free(entry->owned_message);
        free(entry);
    }
    FrogletErrorObject *entry = froglet_error_objects;
    froglet_error_objects = NULL;
    while (entry != NULL) {
        FrogletErrorObject *next = entry->next;
        froglet_release(&entry->value);
        entry->next = froglet_error_objects_retired;
        froglet_error_objects_retired = entry;
        entry = next;
    }
}

/* ==== end native-objects, part 2 ======================================================================== */

/* ==== The standard-library globals (FROGLET_SPEC.md §13) ============================================== *
 *
 * Int, Float, min, max, clamp, len, typeOf and range, as FletStandardFunctions.cs writes the rules: the same
 * results, NaN and the signs of zero included, and the same codes when they fail. A message that names a value —
 * a type found, a number formatted as .NET formats it — is not reproduced: reading it is FLET9032, as for every
 * runtime message the native runtime does not write exactly (froglet_message_is_exact). The constant ones are.
 * The emitter calls these only where the typed lowering left a dynamic value or a check to make; a typed Int of a
 * typed integer, say, is a C conversion in place (CFunctionEmitter.Standard.cs).
 */

#define FROGLET_STD_CONVERSION "FLET2009"
#define FROGLET_STD_INVALID "FLET3002"
#define FROGLET_STD_CONTRACT "FLET2005"

/* Int of a Float: truncation toward zero; NaN, an infinity or a truncation outside Int64 is FLET2009. -2^63 and
   2^63 are exact doubles and NaN fails both comparisons, so one range test covers every failure. */
static inline int64_t froglet_std_int_f64(double value, FrogletStatus *status) {
    if (value >= -9223372036854775808.0 && value < 9223372036854775808.0)
        return (int64_t)value;
    froglet_fail(status, FROGLET_STD_CONVERSION,
        isnan(value) ? "Cannot convert NaN to Int."
            : isinf(value) ? (value > 0 ? "Cannot convert Infinity to Int." : "Cannot convert -Infinity to Int.")
            : "Cannot convert this Float to Int: it is outside the Int range -9223372036854775808..9223372036854775807.");
    return 0;
}

/* Int of a UInt64 (typed IL's case too): a value above Int64's maximum has no Int. */
static inline int64_t froglet_std_int_u64(uint64_t value, FrogletStatus *status) {
    if (value <= (uint64_t)INT64_MAX)
        return (int64_t)value;
    froglet_fail(status, FROGLET_STD_CONVERSION,
        "Cannot convert this UInt64 to Int: it is outside the Int range -9223372036854775808..9223372036854775807.");
    return 0;
}

static inline int64_t froglet_std_int_value(FrogletValue value, FrogletStatus *status) {
    if (value.kind == FROGLET_INTEGER)
        return froglet_as_i64(value);
    if (value.kind == FROGLET_FLOAT)
        return froglet_std_int_f64(froglet_as_f64(value), status);
    froglet_fail(status, FROGLET_STD_INVALID, "Int expects a number.");
    return 0;
}

static inline double froglet_std_float_value(FrogletValue value, FrogletStatus *status) {
    if (value.kind == FROGLET_INTEGER)
        return (double)froglet_as_i64(value);
    if (value.kind == FROGLET_FLOAT)
        return froglet_as_f64(value);
    froglet_fail(status, FROGLET_STD_INVALID, "Float expects a number.");
    return 0;
}

/* IEEE 754-2019 minimum and maximum, as .NET's Math.Min and Math.Max: NaN propagates, -0.0 is below 0.0. Not C's
   fmin and fmax, which drop a NaN. */
static inline double froglet_std_min_f64(double a, double b) {
    if (a != b)
        return isnan(a) ? a : (a < b ? a : b);
    return signbit(a) ? a : b;
}

static inline double froglet_std_max_f64(double a, double b) {
    if (a != b)
        return isnan(a) ? a : (b < a ? a : b);
    return signbit(b) ? a : b;
}

static inline float froglet_std_min_f32(float a, float b) {
    if (a != b)
        return isnan(a) ? a : (a < b ? a : b);
    return signbit(a) ? a : b;
}

static inline float froglet_std_max_f32(float a, float b) {
    if (a != b)
        return isnan(a) ? a : (b < a ? a : b);
    return signbit(b) ? a : b;
}

/* The two-number rule on dynamic values: two Ints compare exactly and stay an Int, anything else as Floats. */
static inline FrogletValue froglet_std_extreme_value(FrogletValue a, FrogletValue b, bool maximum,
        FrogletStatus *status) {
    bool numbers = (a.kind == FROGLET_INTEGER || a.kind == FROGLET_FLOAT) &&
        (b.kind == FROGLET_INTEGER || b.kind == FROGLET_FLOAT);
    if (!numbers) {
        froglet_fail(status, FROGLET_STD_INVALID, maximum
            ? "max expects two numbers or one List, Set or Deque of numbers."
            : "min expects two numbers or one List, Set or Deque of numbers.");
        return froglet_null();
    }
    if (a.kind == FROGLET_INTEGER && b.kind == FROGLET_INTEGER) {
        int64_t x = froglet_as_i64(a);
        int64_t y = froglet_as_i64(b);
        return froglet_from_i64(maximum ? (x > y ? x : y) : (x < y ? x : y));
    }
    double x = a.kind == FROGLET_INTEGER ? (double)froglet_as_i64(a) : froglet_as_f64(a);
    double y = b.kind == FROGLET_INTEGER ? (double)froglet_as_i64(b) : froglet_as_f64(b);
    return froglet_from_f64(maximum ? froglet_std_max_f64(x, y) : froglet_std_min_f64(x, y));
}

/* min or max of one List, Set or Deque: the two-number rule folded in iteration order; empty is FLET2507. */
static inline FrogletValue froglet_std_extreme_of(FrogletValue values, bool maximum, FrogletStatus *status) {
    int64_t count;
    if (values.kind == FROGLET_LIST)
        count = froglet_as_list(values)->count;
    else if (values.kind == FROGLET_SET || values.kind == FROGLET_DEQUE)
        count = froglet_collection_count(values);
    else {
        froglet_fail(status, FROGLET_STD_INVALID, maximum
            ? "max with one argument expects a List, Set or Deque of numbers."
            : "min with one argument expects a List, Set or Deque of numbers.");
        return froglet_null();
    }
    if (count == 0) {
        froglet_fail(status, FROGLET_LIST_EMPTY,
            maximum ? "max() requires a non-empty collection." : "min() requires a non-empty collection.");
        return froglet_null();
    }
    FrogletValue result = froglet_null();
    for (int64_t index = 0; index < count; index++) {
        FrogletValue element;
        if (values.kind == FROGLET_LIST) {
            FrogletList *list = froglet_as_list(values);
            element = froglet_element_boxed(list->definition,
                (const char *)list->items + (size_t)index * list->definition->element_size);
        } else if (values.kind == FROGLET_DEQUE) {
            FrogletDeque *deque = (FrogletDeque *)values.payload.reference;
            element = froglet_element_boxed(deque->definition, froglet_deque_at(deque, deque->definition, index));
        } else {
            FrogletMap *set = (FrogletMap *)values.payload.reference;
            int64_t slot = froglet_map_iteration_slot(set, index);
            element = froglet_entry_part_boxed(set->definition->key_kind,
                set->entries + (size_t)slot * set->definition->entry_size + set->definition->key_offset);
        }
        if (element.kind != FROGLET_INTEGER && element.kind != FROGLET_FLOAT) {
            froglet_fail(status, FROGLET_STD_INVALID, maximum
                ? "max expects a collection of numbers."
                : "min expects a collection of numbers.");
            return froglet_null();
        }
        result = index == 0 ? element : froglet_std_extreme_value(result, element, maximum, status);
    }
    return result;
}

/* clamp: the bounds checked first — a NaN bound or minimum > maximum is FLET3002 — then min(max(v, lo), hi). */
static inline int64_t froglet_std_clamp_i64(int64_t value, int64_t minimum, int64_t maximum, FrogletStatus *status) {
    if (minimum > maximum) {
        froglet_fail(status, FROGLET_STD_INVALID,
            "clamp requires minimum <= maximum, neither of them NaN.");
        return 0;
    }
    int64_t raised = value > minimum ? value : minimum;
    return raised < maximum ? raised : maximum;
}

static inline double froglet_std_clamp_f64(double value, double minimum, double maximum, FrogletStatus *status) {
    if (isnan(minimum) || isnan(maximum) || minimum > maximum) {
        froglet_fail(status, FROGLET_STD_INVALID,
            "clamp requires minimum <= maximum, neither of them NaN.");
        return 0;
    }
    return froglet_std_min_f64(froglet_std_max_f64(value, minimum), maximum);
}

static inline float froglet_std_clamp_f32(float value, float minimum, float maximum, FrogletStatus *status) {
    if (isnan(minimum) || isnan(maximum) || minimum > maximum) {
        froglet_fail(status, FROGLET_STD_INVALID,
            "clamp requires minimum <= maximum, neither of them NaN.");
        return 0;
    }
    return froglet_std_min_f32(froglet_std_max_f32(value, minimum), maximum);
}

static inline FrogletValue froglet_std_clamp_value(FrogletValue value, FrogletValue minimum, FrogletValue maximum,
        FrogletStatus *status) {
    bool numbers = (value.kind == FROGLET_INTEGER || value.kind == FROGLET_FLOAT) &&
        (minimum.kind == FROGLET_INTEGER || minimum.kind == FROGLET_FLOAT) &&
        (maximum.kind == FROGLET_INTEGER || maximum.kind == FROGLET_FLOAT);
    if (!numbers) {
        froglet_fail(status, FROGLET_STD_INVALID, "clamp expects three numbers.");
        return froglet_null();
    }
    if (value.kind == FROGLET_INTEGER && minimum.kind == FROGLET_INTEGER && maximum.kind == FROGLET_INTEGER)
        return froglet_from_i64(froglet_std_clamp_i64(froglet_as_i64(value), froglet_as_i64(minimum),
            froglet_as_i64(maximum), status));
    double v = value.kind == FROGLET_INTEGER ? (double)froglet_as_i64(value) : froglet_as_f64(value);
    double lo = minimum.kind == FROGLET_INTEGER ? (double)froglet_as_i64(minimum) : froglet_as_f64(minimum);
    double hi = maximum.kind == FROGLET_INTEGER ? (double)froglet_as_i64(maximum) : froglet_as_f64(maximum);
    return froglet_from_f64(froglet_std_clamp_f64(v, lo, hi, status));
}

/* n / 10^digits with all its digits, for an n below 2^63 and at most 20 digits; returns the length. */
static inline int froglet_format_fixed(uint64_t n, int digits, bool negative, char out[400]) {
    char decimal[24];
    int length = 0;
    int start = froglet_format_i64((int64_t)n, decimal);
    while (24 - start < digits + 1)
        decimal[--start] = '0';
    if (negative)
        out[length++] = '-';
    froglet_copy_bytes(out + length, decimal + start, (size_t)(24 - digits - start));
    length += 24 - digits - start;
    if (digits > 0) {
        out[length++] = '.';
        froglet_copy_bytes(out + length, decimal + 24 - digits, (size_t)digits);
        length += digits;
    }
    return length;
}

/* x.toFixed(digits) as JavaScript writes it below 1e21: n, the integer closest to |x| * 10^digits computed exactly
   (the larger on a tie), with "-" when x < 0 (so -0 gives "0.00" and -0.001 "-0.00"); from 1e21 up the exact integer
   digits, where JavaScript would switch to its exponent form; NaN and the infinities by name. Digits outside 0..20
   is FLET3002. x = m * 2^e exactly (m < 2^53): for e >= 0, n is m doubled e times then shifted by digits zeros, in
   decimal; for e < 0, n = (m * 10^digits + 2^(k-1)) >> k with k = -e, in 128 bits (m * 10^20 < 2^120), and 0 once
   k > 120 since m * 10^digits < 2^120 <= 2^(k-1) there. */
static inline FrogletValue froglet_text_to_fixed(double value, int64_t digits, FrogletStatus *status) {
    if (digits < 0 || digits > 20) {
        froglet_fail(status, FROGLET_STD_INVALID, "toFixed expects a number of digits from 0 to 20.");
        return froglet_null();
    }
    char out[400];
    int length = 0;
    if (isnan(value)) {
        memcpy(out, "NaN", 3);
        length = 3;
    } else if (isinf(value)) {
        length = value < 0 ? 9 : 8;
        memcpy(out, value < 0 ? "-Infinity" : "Infinity", (size_t)length);
    } else {
        int f = (int)digits;
        uint64_t bits;
        memcpy(&bits, &value, sizeof bits);
        int biased = (int)(bits >> 52) & 0x7ff;
        /* A subnormal's m is below 2^52, and its n is 0 whatever the digits. */
        uint64_t m = (bits & ((UINT64_C(1) << 52) - 1)) | (uint64_t)(biased != 0) << 52;
        int e = (biased != 0 ? biased : 1) - 1075;
        unsigned char decimal[400]; /* n's digits, least significant first */
        int count = 0;
        if (m == 0) {
            decimal[count++] = 0;
        } else if (e >= 0) {
            for (uint64_t rest = m; rest != 0; rest /= 10)
                decimal[count++] = (unsigned char)(rest % 10);
            for (int doubling = 0; doubling < e; doubling++) {
                int carry = 0;
                for (int at = 0; at < count; at++) {
                    int twice = decimal[at] * 2 + carry;
                    decimal[at] = (unsigned char)(twice % 10);
                    carry = twice / 10;
                }
                if (carry != 0)
                    decimal[count++] = (unsigned char)carry;
            }
            memmove(decimal + f, decimal, (size_t)count);
            memset(decimal, 0, (size_t)f);
            count += f;
        } else {
            int k = -e;
            unsigned __int128 scaled = froglet_power_of_ten(f) * m;
            unsigned __int128 n = k > 120 ? 0 : (scaled + ((unsigned __int128)1 << (k - 1))) >> k;
            if (n >> 63 == 0) {
                length = froglet_format_fixed((uint64_t)n, f, value < 0, out);
            } else {
                for (; n != 0; n /= 10)
                    decimal[count++] = (unsigned char)(n % 10);
            }
        }
        while (length == 0 && count < f + 1)
            decimal[count++] = 0;
        if (value < 0 && length == 0)
            out[length++] = '-';
        for (int at = count - 1; at >= 0; at--) {
            out[length++] = (char)('0' + decimal[at]);
            if (at == f && f > 0)
                out[length++] = '.';
        }
    }
    FrogletString *text = froglet_text_allocate(length + FROGLET_TEXT_SPARE, 0, status);
    if (text == NULL)
        return froglet_null();
    froglet_copy_bytes(froglet_text_bytes(text), out, (size_t)length);
    text->length = length;
    return froglet_from_text(text);
}

/* toFixed of a dynamic receiver: an Int or a Float, else FLET3002. */
static inline FrogletValue froglet_text_to_fixed_value(FrogletValue value, int64_t digits, FrogletStatus *status) {
    if (value.kind != FROGLET_INTEGER && value.kind != FROGLET_FLOAT) {
        froglet_fail(status, FROGLET_STD_INVALID, "toFixed expects a number.");
        return froglet_null();
    }
    return froglet_text_to_fixed(value.kind == FROGLET_INTEGER ? (double)froglet_as_i64(value) : froglet_as_f64(value),
        digits, status);
}

/* len of a dynamic value: a String's UTF-16 length or a collection's count, else FLET3002. */
static inline int64_t froglet_std_len_value(FrogletValue value, FrogletStatus *status) {
    switch (value.kind) {
        case FROGLET_STRING:
            return froglet_as_text(value)->length;
        case FROGLET_LIST:
            return froglet_as_list(value)->count;
        case FROGLET_MAP:
            return froglet_as_map(value)->count;
        case FROGLET_SET:
        case FROGLET_DEQUE:
        case FROGLET_PRIORITY_QUEUE:
            return froglet_collection_count(value);
        default:
            froglet_fail(status, FROGLET_STD_INVALID, "len expects a String or a collection.");
            return 0;
    }
}

/* typeOf: FletTypeFacts.GetTypeName of the value's runtime representation, as a String. */
static inline FrogletValue froglet_std_type_of(FrogletValue value, FrogletStatus *status) {
    const char *name;
    switch (value.kind) {
        case FROGLET_NULL: name = "Null"; break;
        case FROGLET_BOOL: name = "Bool"; break;
        case FROGLET_INTEGER: name = "Int"; break;
        case FROGLET_FLOAT: name = "Float"; break;
        case FROGLET_STRING: name = "String"; break;
        case FROGLET_LIST: name = "List"; break;
        case FROGLET_MAP: name = "Map"; break;
        case FROGLET_ERROR: name = "Error"; break;
        case FROGLET_FUNCTION: name = "Function"; break;
        case FROGLET_HANDLE: name = froglet_handle_type_name(value.auxiliary); break;
        case FROGLET_LENGTH: name = "Length"; break;
        case FROGLET_LENGTH_UNIT: name = "LengthUnit"; break;
        case FROGLET_SET: name = "Set"; break;
        case FROGLET_DEQUE: name = "Deque"; break;
        case FROGLET_PRIORITY_QUEUE: name = "PriorityQueue"; break;
        case FROGLET_PERSISTENT_LIST: name = "PersistentList"; break;
        case FROGLET_PERSISTENT_MAP: name = "PersistentMap"; break;
        case FROGLET_SORTED_SET: name = "SortedSet"; break;
        case FROGLET_SORTED_MAP: name = "SortedMap"; break;
        case FROGLET_SLOT_MAP: name = "SlotMap"; break;
        case FROGLET_OBJECT: name = froglet_class_of(froglet_as_object(value))->name; break;
        case FROGLET_RECORD: name = froglet_definition_of(froglet_as_record(value))->name; break;
        case FROGLET_ENUM: {
            /* A variant's definition is named Enum.Variant: the enum's name is what precedes the last dot. */
            const char *variant = froglet_definition_of(froglet_as_record(value))->name;
            const char *dot = strrchr(variant, '.');
            if (dot == NULL) {
                name = variant;
                break;
            }
            char enum_name[256];
            size_t length = (size_t)(dot - variant);
            if (length >= sizeof enum_name)
                length = sizeof enum_name - 1;
            memcpy(enum_name, variant, length);
            enum_name[length] = 0;
            return froglet_text_from_cstr(enum_name, status);
        }
        default:
            froglet_fail(status, FROGLET_DISPLAY_FAILED, "The native runtime cannot name this value's type.");
            return froglet_null();
    }
    return froglet_text_from_cstr(name, status);
}

/* The VM's TryGetListIndex: an Int, negative counting from the end, within bounds. */
static inline bool froglet_dynamic_list_position(FrogletValue index, int64_t count, int64_t *position) {
    if (index.kind != FROGLET_INTEGER)
        return false;
    int64_t candidate = froglet_as_i64(index);
    if (candidate < 0)
        candidate += count;
    if (candidate < 0 || candidate >= count)
        return false;
    *position = candidate;
    return true;
}

/* A stored element as an owned dynamic value: a record stored inline is copied into a cell of its own. */
static inline FrogletValue froglet_element_owned(const FrogletListDef *definition, const char *at,
        FrogletStatus *status) {
    if (definition->element_kind == FROGLET_RECORD) {
        FrogletValue record = froglet_record_new_bare(definition->record, status);
        if (froglet_failed(status))
            return froglet_null();
        memcpy((char *)froglet_as_record(record) + sizeof(FrogletRecordHeader), at, definition->element_size);
        return record;
    }
    return froglet_retain(froglet_element_boxed(definition, at));
}

/* The input to std.parallel is read once and never mutated. A copy owns each boxed element.
 * The count advances only after initialization so cleanup also works on a partial failure. */
static inline FrogletValue froglet_parallel_snapshot(const FrogletList *source,
        const FrogletListDef *boxed, FrogletStatus *status) {
    FrogletValue result = froglet_list_new(boxed, source->count, status);
    if (froglet_failed(status))
        return result;
    FrogletList *copy = froglet_as_list(result);
    for (int64_t index = 0; index < source->count; index++) {
        const char *at = (const char *)source->items + (size_t)index * source->definition->element_size;
        FrogletValue element = froglet_element_owned(source->definition, at, status);
        if (froglet_failed(status))
            break;
        ((FrogletValue *)copy->items)[copy->count++] = element;
    }
    return result;
}

/*
 * `receiver[index]` where the receiver is only known at run time (a value typed Any, a gradual collection): the
 * virtual machine's TryReadIndex, same codes and messages. A List and a Deque are read here; a receiver that
 * cannot be indexed is FLET2503 with its type's name.
 */
FROGLET_MAYBE_UNUSED static FrogletValue froglet_dynamic_get_index(FrogletValue receiver, FrogletValue index,
        FrogletStatus *status) {
    int64_t position;
    switch (receiver.kind) {
        case FROGLET_LIST: {
            FrogletList *list = froglet_as_list(receiver);
            if (!froglet_dynamic_list_position(index, list->count, &position)) {
                froglet_fail(status, "FLET2501", "List index must be an Int within bounds.");
                return froglet_null();
            }
            return froglet_element_owned(list->definition,
                (const char *)list->items + (size_t)position * list->definition->element_size, status);
        }
        case FROGLET_DEQUE: {
            FrogletDeque *deque = froglet_as_deque(receiver);
            if (!froglet_dynamic_list_position(index, deque->count, &position)) {
                froglet_fail(status, "FLET2501", "Deque index must be an Int within bounds.");
                return froglet_null();
            }
            return froglet_element_owned(deque->definition,
                froglet_deque_at(deque, deque->definition, position), status);
        }
        case FROGLET_NULL: froglet_fail(status, "FLET2503", "Type 'Null' does not support indexing."); break;
        case FROGLET_BOOL: froglet_fail(status, "FLET2503", "Type 'Bool' does not support indexing."); break;
        case FROGLET_INTEGER: froglet_fail(status, "FLET2503", "Type 'Int' does not support indexing."); break;
        case FROGLET_FLOAT: froglet_fail(status, "FLET2503", "Type 'Float' does not support indexing."); break;
        case FROGLET_STRING: froglet_fail(status, "FLET2503", "Type 'String' does not support indexing."); break;
        case FROGLET_FUNCTION:
            froglet_fail(status, "FLET2503", "Type 'Function' does not support indexing.");
            break;
        case FROGLET_SET: froglet_fail(status, "FLET2503", "Type 'Set' does not support indexing."); break;
        default:
            /* Maps, persistent and sorted collections, SlotMaps: their keyed reads by a dynamic key are not native yet. */
            froglet_fail(status, "FLETC1510", "The native runtime cannot index this value dynamically yet.");
            break;
    }
    return froglet_null();
}

/*
 * Writes a dynamic value into a stored element: a list or deque of references holds it as itself, counted; one
 * of scalars takes a value of the kind it stores. Anything else would need the element's contract checked here,
 * which a typed collection reached through Any does not carry yet.
 */
static inline bool froglet_element_store_dynamic(const FrogletListDef *definition, char *at, FrogletValue value,
        FrogletStatus *status) {
    if (definition->holds_references) {
        froglet_element_put(definition, at, froglet_retain(value));
        return true;
    }
    if (definition->element_kind == value.kind &&
            (value.kind == FROGLET_INTEGER || value.kind == FROGLET_FLOAT || value.kind == FROGLET_BOOL)) {
        if (value.kind == FROGLET_INTEGER) {
            int64_t written = froglet_as_i64(value);
            memcpy(at, &written, sizeof written);
        } else if (value.kind == FROGLET_FLOAT) {
            double written = froglet_as_f64(value);
            memcpy(at, &written, sizeof written);
        } else {
            bool written = froglet_as_bool(value);
            memcpy(at, &written, sizeof written);
        }
        return true;
    }
    froglet_fail(status, "FLETC1510", "The native runtime cannot store this value into a typed collection reached as Any yet.");
    return false;
}

/* Gather produces a fresh list of boxed results. Restore a scalar layout before the
 * first typed read. Never reinterpret the source buffer as an array of numbers. */
static inline FrogletValue froglet_parallel_result(const FrogletList *source,
        const FrogletListDef *target, FrogletStatus *status) {
    FrogletValue result = froglet_list_new(target, source->count, status);
    if (froglet_failed(status))
        return result;
    FrogletList *copy = froglet_as_list(result);
    for (int64_t index = 0; index < source->count; index++) {
        const char *at = (const char *)source->items + (size_t)index * source->definition->element_size;
        char *slot = (char *)copy->items + (size_t)index * target->element_size;
        if (!froglet_element_store_dynamic(target, slot, froglet_element_boxed(source->definition, at), status))
            break;
        copy->count++;
    }
    return result;
}

/*
 * Overwrites one stored element with a dynamic value, the inverse of froglet_element_owned: a list of references
 * takes a count of the new value and lets go of the old one, a list of records stored inline copies in a record of
 * its own definition, and a list of scalars takes a value of the kind it stores.
 */
static inline bool froglet_element_overwrite_dynamic(const FrogletListDef *definition, char *at, FrogletValue value,
        FrogletStatus *status) {
    if (definition->holds_references) {
        FrogletValue before = froglet_element_lent(definition, at);
        froglet_element_put(definition, at, froglet_retain(value));
        froglet_release(&before);
        return true;
    }
    if (definition->element_kind == FROGLET_RECORD) {
        if (value.kind == FROGLET_RECORD && froglet_definition_of(froglet_as_record(value)) == definition->record) {
            memcpy(at, (const char *)froglet_as_record(value) + sizeof(FrogletRecordHeader), definition->element_size);
            return true;
        }
        froglet_fail(status, "FLETC1510", "The native runtime cannot store this value into a typed collection reached as Any yet.");
        return false;
    }
    return froglet_element_store_dynamic(definition, at, value, status);
}

/*
 * What the virtual machine's ExecuteCreateIndexReference and TryWriteIndex say about a receiver that cannot be
 * written by index, FLET2503 with its type's name; true when the receiver is one they accept.
 */
static inline bool froglet_dynamic_index_target(FrogletValue receiver, FrogletStatus *status) {
    switch (receiver.kind) {
        case FROGLET_LIST: case FROGLET_MAP: case FROGLET_DEQUE: case FROGLET_SORTED_MAP: case FROGLET_SLOT_MAP:
            return true;
        case FROGLET_NULL: froglet_fail(status, "FLET2503", "Type 'Null' does not support indexed assignment."); break;
        case FROGLET_BOOL: froglet_fail(status, "FLET2503", "Type 'Bool' does not support indexed assignment."); break;
        case FROGLET_INTEGER: froglet_fail(status, "FLET2503", "Type 'Int' does not support indexed assignment."); break;
        case FROGLET_FLOAT: froglet_fail(status, "FLET2503", "Type 'Float' does not support indexed assignment."); break;
        case FROGLET_STRING:
            froglet_fail(status, "FLET2503", "Type 'String' does not support indexed assignment.");
            break;
        case FROGLET_FUNCTION:
            froglet_fail(status, "FLET2503", "Type 'Function' does not support indexed assignment.");
            break;
        case FROGLET_SET: froglet_fail(status, "FLET2503", "Type 'Set' does not support indexed assignment."); break;
        default:
            froglet_fail(status, "FLETC1510", "The native runtime cannot write this value by index dynamically yet.");
            break;
    }
    return false;
}

/*
 * `receiver[index] = value` where the receiver is only known at run time (a global the top-level code sets after a
 * call, which functions read as Any): the virtual machine's TryWriteIndex for a List, same codes and messages, and
 * the version moves as FletList's indexer moves it. The result is the stored value, owned, as SetIndex leaves it.
 */
FROGLET_MAYBE_UNUSED static FrogletValue froglet_dynamic_set_index(FrogletValue receiver, FrogletValue index,
        FrogletValue value, FrogletStatus *status) {
    if (!froglet_dynamic_index_target(receiver, status))
        return froglet_null();
    if (receiver.kind != FROGLET_LIST) {
        /* Deques, maps, sorted maps and SlotMaps written by a dynamic key are not native yet. */
        froglet_fail(status, "FLETC1510", "The native runtime cannot write this value by index dynamically yet.");
        return froglet_null();
    }
    FrogletList *list = froglet_as_list(receiver);
    int64_t position;
    if (!froglet_dynamic_list_position(index, list->count, &position)) {
        froglet_fail(status, "FLET2501", "List index must be an Int within bounds.");
        return froglet_null();
    }
    if (!froglet_element_overwrite_dynamic(list->definition,
            (char *)list->items + (size_t)position * list->definition->element_size, value, status))
        return froglet_null();
    froglet_list_touch(list);
    return froglet_retain(value);
}

/* The same store where the assignment is a statement: nothing keeps the stored value. */
FROGLET_MAYBE_UNUSED static void froglet_dynamic_store_index(FrogletValue receiver, FrogletValue index, FrogletValue value,
        FrogletStatus *status) {
    FrogletValue stored = froglet_dynamic_set_index(receiver, index, value, status);
    froglet_release(&stored);
}

/*
 * `value.name` on a value only known at run time: an Error's code and message, a collection's length, a List's
 * last, a Deque's front and back, with the standard library's own failures. `missing` is the virtual machine's
 * text for a null receiver, which the emitter spells with the member's name.
 */
#ifdef FROGLET_RT_WORKERS
/* Defined in froglet-rt.c's std.workers section: a member of a Worker, WorkerChannel or WorkerStep reached as Any.
   False when the value is none of them or has no such member. */
FROGLET_RT_API bool froglet_workers_dynamic_member(FrogletValue receiver, const char *name, bool method,
    const FrogletValue *arguments, int32_t count, FrogletValue *result, FrogletStatus *status);
#endif

FROGLET_MAYBE_UNUSED static FrogletValue froglet_dynamic_property(FrogletValue value, const char *name,
        const char *missing, FrogletStatus *status) {
#ifdef FROGLET_RT_WORKERS
    if (value.kind == FROGLET_OBJECT) {
        FrogletValue member;
        if (froglet_workers_dynamic_member(value, name, false, NULL, 0, &member, status))
            return member;
    }
#endif
    if (froglet_is_error_value(value)) {
        froglet_error_value error = froglet_error_unbox(value, status);
        if (froglet_failed(status))
            return froglet_null();
        if (strcmp(name, "code") == 0)
            return froglet_error_code_text(error, status);
        if (strcmp(name, "message") == 0)
            return froglet_error_message(error, status);
    }
    if (value.kind == FROGLET_NULL) {
        froglet_fail(status, "FLET3004", missing);
        return froglet_null();
    }
    if (value.kind == FROGLET_LENGTH) {
        if (strcmp(name, "value") == 0)
            return froglet_from_f64(froglet_as_f64(value));
        if (strcmp(name, "unit") == 0)
            return froglet_from_length_unit(value.auxiliary);
    }
    if (strcmp(name, "length") == 0 && (value.kind == FROGLET_LIST || value.kind == FROGLET_DEQUE ||
            value.kind == FROGLET_MAP || value.kind == FROGLET_SET || value.kind == FROGLET_STRING ||
            value.kind == FROGLET_PRIORITY_QUEUE))
        return froglet_from_i64(froglet_std_len_value(value, status));
    if (strcmp(name, "isEmpty") == 0 && (value.kind == FROGLET_LIST || value.kind == FROGLET_DEQUE ||
            value.kind == FROGLET_MAP || value.kind == FROGLET_SET || value.kind == FROGLET_STRING ||
            value.kind == FROGLET_PRIORITY_QUEUE))
        return froglet_from_bool(froglet_std_len_value(value, status) == 0);
    if (value.kind == FROGLET_LIST && strcmp(name, "first") == 0) {
        FrogletList *list = froglet_as_list(value);
        if (list->count == 0) {
            froglet_fail(status, FROGLET_LIST_EMPTY, "first requires a non-empty List.");
            return froglet_null();
        }
        return froglet_element_owned(list->definition, (const char *)list->items, status);
    }
    if (value.kind == FROGLET_LIST && strcmp(name, "last") == 0) {
        FrogletList *list = froglet_as_list(value);
        if (list->count == 0) {
            froglet_fail(status, FROGLET_LIST_EMPTY, "last requires a non-empty List.");
            return froglet_null();
        }
        return froglet_element_owned(list->definition,
            (const char *)list->items + (size_t)(list->count - 1) * list->definition->element_size, status);
    }
    if (value.kind == FROGLET_DEQUE && (strcmp(name, "front") == 0 || strcmp(name, "back") == 0)) {
        FrogletDeque *deque = froglet_as_deque(value);
        bool front = name[0] == 'f';
        if (deque->count == 0) {
            froglet_fail(status, FROGLET_COLLECTION_EMPTY,
                front ? "front requires a non-empty Deque." : "back requires a non-empty Deque.");
            return froglet_null();
        }
        return froglet_element_owned(deque->definition,
            froglet_deque_at(deque, deque->definition, front ? 0 : deque->count - 1), status);
    }
    froglet_fail(status, "FLET3004", "The value has no property of that name.");
    return froglet_null();
}

/*
 * `receiver.name(arguments)` on a value only known at run time: the List and Deque members a gradual
 * collection is used through (std.sync's queues of waiters), with FletList's and FletDeque's semantics. The
 * result is owned; a method answering nothing answers null.
 */
FROGLET_MAYBE_UNUSED static FrogletValue froglet_dynamic_method(FrogletValue receiver, const char *name,
        const FrogletValue *arguments, int32_t count, const char *missing, FrogletStatus *status) {
    if (receiver.kind == FROGLET_NULL) {
        froglet_fail(status, "FLET3004", missing);
        return froglet_null();
    }
    if (receiver.kind == FROGLET_DEQUE) {
        FrogletDeque *deque = froglet_as_deque(receiver);
        const FrogletListDef *definition = deque->definition;
        if (count == 1 && (strcmp(name, "pushBack") == 0 || strcmp(name, "pushFront") == 0)) {
            if (!froglet_deque_reserve_one(deque, definition, status))
                return froglet_null();
            /* The slot is taken only once the value is known to fit, so a refused store leaves the deque as it was. */
            if (!definition->holds_references && !(definition->element_kind == arguments[0].kind &&
                    (arguments[0].kind == FROGLET_INTEGER || arguments[0].kind == FROGLET_FLOAT ||
                     arguments[0].kind == FROGLET_BOOL))) {
                froglet_fail(status, "FLETC1510",
                    "The native runtime cannot store this value into a typed collection reached as Any yet.");
                return froglet_null();
            }
            char *slot = name[4] == 'B' ? froglet_deque_back_slot(deque, definition)
                                        : froglet_deque_front_slot(deque, definition);
            (void)froglet_element_store_dynamic(definition, slot, arguments[0], status);
            froglet_deque_pushed(deque);
            return froglet_null();
        }
        if (count == 0 && (strcmp(name, "popFront") == 0 || strcmp(name, "popBack") == 0)) {
            bool front = name[3] == 'F';
            if (deque->count == 0) {
                froglet_fail(status, FROGLET_COLLECTION_EMPTY,
                    front ? "popFront() requires a non-empty Deque." : "popBack() requires a non-empty Deque.");
                return froglet_null();
            }
            FrogletValue item = froglet_element_owned(definition,
                froglet_deque_at(deque, definition, front ? 0 : deque->count - 1), status);
            if (froglet_failed(status))
                return froglet_null();
            if (front)
                froglet_deque_drop_front(deque, definition);
            else
                froglet_deque_drop_back(deque, definition);
            return item;
        }
        if (count == 0 && strcmp(name, "clear") == 0) {
            froglet_deque_clear(deque, definition);
            return froglet_null();
        }
    }
    if (receiver.kind == FROGLET_LIST) {
        FrogletList *list = froglet_as_list(receiver);
        const FrogletListDef *definition = list->definition;
        if (count == 1 && strcmp(name, "add") == 0) {
            if (!froglet_list_reserve_one(list, status))
                return froglet_null();
            char *slot = (char *)list->items + (size_t)list->count * definition->element_size;
            if (!froglet_element_store_dynamic(definition, slot, arguments[0], status))
                return froglet_null();
            list->count++;
            froglet_list_touch(list);
            return froglet_null();
        }
        if (count == 0 && strcmp(name, "pop") == 0) {
            if (list->count == 0) {
                froglet_fail(status, FROGLET_LIST_EMPTY, "pop() requires a non-empty List.");
                return froglet_null();
            }
            FrogletValue item = froglet_element_owned(definition,
                (const char *)list->items + (size_t)(list->count - 1) * definition->element_size, status);
            if (froglet_failed(status))
                return froglet_null();
            if (definition->holds_references)
                froglet_list_remove_reference(list, list->count - 1);
            else
                froglet_list_remove_slot(list, list->count - 1);
            return item;
        }
        if (count == 0 && strcmp(name, "clear") == 0) {
            if (definition->holds_references) {
                for (int64_t index = 0; index < list->count; index++) {
                    FrogletValue item = froglet_list_lent(list, index);
                    froglet_release(&item);
                }
            }
            list->count = 0;
            froglet_list_touch(list);
            return froglet_null();
        }
        if (count == 1 && (strcmp(name, "contains") == 0 || strcmp(name, "indexOf") == 0)) {
            bool as_index = name[0] == 'i';
            for (int64_t i = 0; i < list->count; i++) {
                FrogletValue elem = froglet_element_owned(definition,
                    (const char *)list->items + (size_t)i * definition->element_size, status);
                if (froglet_failed(status))
                    return froglet_null();
                bool eq = froglet_equals(elem, arguments[0]);
                froglet_release(&elem);
                if (eq)
                    return as_index ? froglet_from_i64(i) : froglet_from_bool(true);
            }
            return as_index ? froglet_from_i64(-1) : froglet_from_bool(false);
        }
        if (count == 1 && strcmp(name, "removeAt") == 0 && arguments[0].kind == FROGLET_INTEGER) {
            int64_t idx = froglet_as_i64(arguments[0]);
            if (idx < 0 || idx >= list->count) {
                froglet_fail(status, FROGLET_LIST_INDEX, "List index out of bounds.");
                return froglet_null();
            }
            FrogletValue item = froglet_element_owned(definition,
                (const char *)list->items + (size_t)idx * definition->element_size, status);
            if (froglet_failed(status))
                return froglet_null();
            if (definition->holds_references)
                froglet_list_remove_reference(list, idx);
            else
                froglet_list_remove_slot(list, idx);
            return item;
        }
        if (count == 1 && strcmp(name, "join") == 0) {
            if (arguments[0].kind != FROGLET_STRING) {
                froglet_fail(status, FROGLET_NATIVE_ARGUMENT, "join expects a String separator.");
                return froglet_null();
            }
            if (!definition->holds_references) {
                if (list->count == 0)
                    return froglet_text_empty();
                froglet_fail(status, FROGLET_NATIVE_ARGUMENT, "join expects a List of Strings.");
                return froglet_null();
            }
            return froglet_text_join(list, arguments[0], NULL, status);
        }
    }
    if (receiver.kind == FROGLET_STRING) {
        if (strcmp(name, "indexOf") == 0 && count == 2 && arguments[0].kind == FROGLET_STRING && arguments[1].kind == FROGLET_INTEGER) {
            int64_t from = count == 2 ? froglet_as_i64(arguments[1]) : 0;
            const FrogletString *hay = froglet_as_text(receiver);
            const FrogletString *ndl = froglet_as_text(arguments[0]);
            return froglet_from_i64(from < 0 || from > hay->length ? -1 : froglet_text_find(hay, ndl, from));
        }
        if (count == 1 && arguments[0].kind == FROGLET_STRING) {
            if (strcmp(name, "startsWith") == 0)
                return froglet_from_bool(froglet_text_starts_with(receiver, arguments[0]));
            if (strcmp(name, "endsWith") == 0)
                return froglet_from_bool(froglet_text_ends_with(receiver, arguments[0]));
            if (strcmp(name, "contains") == 0)
                return froglet_from_bool(froglet_text_contains(receiver, arguments[0]));
            if (strcmp(name, "indexOf") == 0)
                return froglet_from_i64(froglet_text_index_of(receiver, arguments[0]));
        }
        if ((count == 1 || count == 2) && strcmp(name, "substring") == 0 &&
                arguments[0].kind == FROGLET_INTEGER &&
                (count == 1 || arguments[1].kind == FROGLET_INTEGER)) {
            return froglet_text_substring(receiver, froglet_as_i64(arguments[0]),
                count == 2, count == 2 ? froglet_as_i64(arguments[1]) : 0, NULL, status);
        }
        if (count == 0 && strcmp(name, "trim") == 0)
            return froglet_text_trim(receiver, NULL, status);
        if (count == 2 && strcmp(name, "replace") == 0 &&
                arguments[0].kind == FROGLET_STRING && arguments[1].kind == FROGLET_STRING)
            return froglet_text_replace(receiver, arguments[0], arguments[1], NULL, status);
    }
    if (receiver.kind == FROGLET_MAP || receiver.kind == FROGLET_SET) {
        FrogletMap *map = froglet_as_map(receiver);
        const FrogletMapDef *def = map->definition;
        bool is_set = receiver.kind == FROGLET_SET;
        if (count == 0 && strcmp(name, "clear") == 0) {
            froglet_map_clear(map);
            return froglet_null();
        }
        if (count == 1 && ((is_set && strcmp(name, "contains") == 0) ||
                (!is_set && (strcmp(name, "containsKey") == 0 || strcmp(name, "has") == 0)))) {
            int64_t slot = -1;
            if (def->key_kind == FROGLET_INTEGER) {
                if (arguments[0].kind == FROGLET_INTEGER)
                    slot = froglet_map_find_i64(map, def, froglet_as_i64(arguments[0]));
            } else if (froglet_map_text_keys(def)) {
                if (arguments[0].kind == FROGLET_STRING)
                    slot = froglet_map_find_text(map, def, arguments[0]);
            } else {
                slot = froglet_map_find_any(map, def, arguments[0]);
            }
            return froglet_from_bool(slot >= 0);
        }
        if (!is_set && (count == 1 || count == 2) && (strcmp(name, "get") == 0 || strcmp(name, "tryGet") == 0)) {
            int64_t slot = -1;
            if (def->key_kind == FROGLET_INTEGER) {
                if (arguments[0].kind == FROGLET_INTEGER)
                    slot = froglet_map_find_i64(map, def, froglet_as_i64(arguments[0]));
            } else if (froglet_map_text_keys(def)) {
                if (arguments[0].kind == FROGLET_STRING)
                    slot = froglet_map_find_text(map, def, arguments[0]);
            } else {
                slot = froglet_map_find_any(map, def, arguments[0]);
            }
            if (slot < 0)
                return count == 2 ? froglet_retain(arguments[1]) : froglet_null();
            const char *vp = froglet_map_entry_of(map, def, slot) + def->value_offset;
            switch (def->value_kind) {
                case FROGLET_INTEGER: return froglet_from_i64(*(const int64_t *)(const void *)vp);
                case FROGLET_FLOAT: return froglet_from_f64(*(const double *)(const void *)vp);
                case FROGLET_BOOL: return froglet_from_bool(*(const bool *)(const void *)vp);
                default: return froglet_retain(*(const FrogletValue *)(const void *)vp);
            }
        }
        if (count == 1 && strcmp(name, "remove") == 0) {
            int64_t slot = -1;
            if (def->key_kind == FROGLET_INTEGER) {
                if (arguments[0].kind == FROGLET_INTEGER)
                    slot = froglet_map_find_i64(map, def, froglet_as_i64(arguments[0]));
            } else if (froglet_map_text_keys(def)) {
                if (arguments[0].kind == FROGLET_STRING)
                    slot = froglet_map_find_text(map, def, arguments[0]);
            } else {
                slot = froglet_map_find_any(map, def, arguments[0]);
            }
            return froglet_from_bool(slot >= 0 && froglet_map_remove(map, slot));
        }
        if (is_set && count == 1 && strcmp(name, "add") == 0) {
            int64_t before = map->count;
            if (def->key_kind == FROGLET_INTEGER && arguments[0].kind == FROGLET_INTEGER)
                froglet_map_store_slot_i64(map, def, froglet_as_i64(arguments[0]), status);
            else if (froglet_map_text_keys(def) && arguments[0].kind == FROGLET_STRING)
                froglet_map_store_slot_text(map, def, arguments[0], status);
            else if (def->key_kind == FROGLET_MAP_ANY)
                froglet_map_store_slot_any(map, def, arguments[0], status);
            else {
                froglet_fail(status, "FLET3002", "Set element type mismatch.");
                return froglet_null();
            }
            return froglet_from_bool(!froglet_failed(status) && map->count > before);
        }
        if (!is_set && count == 2 && strcmp(name, "set") == 0) {
            int64_t slot = -1;
            if (def->key_kind == FROGLET_INTEGER && arguments[0].kind == FROGLET_INTEGER)
                slot = froglet_map_store_slot_i64(map, def, froglet_as_i64(arguments[0]), status);
            else if (froglet_map_text_keys(def) && arguments[0].kind == FROGLET_STRING)
                slot = froglet_map_store_slot_text(map, def, arguments[0], status);
            else if (def->key_kind == FROGLET_MAP_ANY)
                slot = froglet_map_store_slot_any(map, def, arguments[0], status);
            else {
                froglet_fail(status, "FLET3002", "Map key type mismatch.");
                return froglet_null();
            }
            if (froglet_failed(status) || slot < 0)
                return froglet_null();
            char *vp = froglet_map_entry_of(map, def, slot) + def->value_offset;
            if (def->value_kind == FROGLET_INTEGER && arguments[1].kind == FROGLET_INTEGER)
                *(int64_t *)(void *)vp = froglet_as_i64(arguments[1]);
            else if (def->value_kind == FROGLET_FLOAT && (arguments[1].kind == FROGLET_FLOAT || arguments[1].kind == FROGLET_INTEGER))
                *(double *)(void *)vp = arguments[1].kind == FROGLET_FLOAT ? froglet_as_f64(arguments[1]) : (double)froglet_as_i64(arguments[1]);
            else if (def->value_kind == FROGLET_BOOL && arguments[1].kind == FROGLET_BOOL)
                *(bool *)(void *)vp = froglet_as_bool(arguments[1]);
            else if (def->value_kind == FROGLET_MAP_ANY || def->value_kind == FROGLET_STRING)
                froglet_assign((FrogletValue *)(void *)vp, arguments[1]);
            else
                froglet_fail(status, "FLET3002", "Map value type mismatch.");
            return froglet_null();
        }
    }
    if (receiver.kind == FROGLET_OBJECT &&
            froglet_class_of((const FrogletObject *)receiver.payload.reference) == &froglet_future_class) {
        if (count == 0 && strcmp(name, "detach") == 0)
            return froglet_null();
    }
#ifdef FROGLET_RT_WORKERS
    if (receiver.kind == FROGLET_OBJECT) {
        FrogletValue member;
        if (froglet_workers_dynamic_member(receiver, name, true, arguments, count, &member, status))
            return member;
    }
#endif
    froglet_fail(status, "FLET3004", "The value has no method of that name.");
    return froglet_null();
}

/* The VM's TryGetCollectionState for the kinds the native runtime iterates dynamically: List, Deque, Map, Set. */
static inline bool froglet_dynamic_collection_state(FrogletValue collection, int64_t *count, int64_t *version,
        FrogletStatus *status) {
    switch (collection.kind) {
        case FROGLET_LIST:
            *count = froglet_as_list(collection)->count;
            *version = froglet_as_list(collection)->version;
            return true;
        case FROGLET_DEQUE:
            *count = froglet_as_deque(collection)->count;
            *version = froglet_as_deque(collection)->version;
            return true;
        case FROGLET_MAP:
        case FROGLET_SET:
            *count = ((FrogletMap *)collection.payload.reference)->count;
            *version = ((FrogletMap *)collection.payload.reference)->version;
            return true;
        case FROGLET_NULL: froglet_fail(status, "FLET2503", "Type 'Null' is not iterable."); return false;
        case FROGLET_BOOL: froglet_fail(status, "FLET2503", "Type 'Bool' is not iterable."); return false;
        case FROGLET_INTEGER: froglet_fail(status, "FLET2503", "Type 'Int' is not iterable."); return false;
        case FROGLET_FLOAT: froglet_fail(status, "FLET2503", "Type 'Float' is not iterable."); return false;
        case FROGLET_STRING: froglet_fail(status, "FLET2503", "Type 'String' is not iterable."); return false;
        case FROGLET_FUNCTION: froglet_fail(status, "FLET2503", "Type 'Function' is not iterable."); return false;
        default:
            froglet_fail(status, "FLETC1510", "The native runtime cannot iterate this value dynamically yet.");
            return false;
    }
}

/* GetIterationVersion on a value only known at run time. */
FROGLET_MAYBE_UNUSED static int64_t froglet_dynamic_iteration_version(FrogletValue collection, FrogletStatus *status) {
    int64_t count;
    int64_t version;
    return froglet_dynamic_collection_state(collection, &count, &version, status) ? version : 0;
}

/* GetIterationCount: the count, once the version taken when the loop started is still the collection's. */
FROGLET_MAYBE_UNUSED static int64_t froglet_dynamic_iteration_count(FrogletValue collection, int64_t expected,
        FrogletStatus *status) {
    int64_t count;
    int64_t version;
    if (!froglet_dynamic_collection_state(collection, &count, &version, status))
        return 0;
    if (version != expected) {
        froglet_fail(status, "FLET2504", "A collection cannot be modified while it is being iterated.");
        return 0;
    }
    return count;
}

/* GetIterationItem: the element (a List's or Deque's) or key (a Map's or Set's) at a position, owned. */
FROGLET_MAYBE_UNUSED static FrogletValue froglet_dynamic_iteration_item(FrogletValue collection, int64_t position,
        int64_t expected, FrogletStatus *status) {
    int64_t count = froglet_dynamic_iteration_count(collection, expected, status);
    if (froglet_failed(status))
        return froglet_null();
    if (position < 0)
        position += count;
    if (position < 0 || position >= count) {
        froglet_fail(status, "FLET9022", "Collection bytecode contains an invalid iteration index.");
        return froglet_null();
    }
    if (collection.kind == FROGLET_LIST) {
        FrogletList *list = froglet_as_list(collection);
        return froglet_element_owned(list->definition,
            (const char *)list->items + (size_t)position * list->definition->element_size, status);
    }
    if (collection.kind == FROGLET_DEQUE) {
        FrogletDeque *deque = froglet_as_deque(collection);
        return froglet_element_owned(deque->definition, froglet_deque_at(deque, deque->definition, position), status);
    }
    FrogletMap *map = (FrogletMap *)collection.payload.reference;
    int64_t slot = froglet_map_iteration_slot(map, position);
    return froglet_retain(froglet_entry_part_boxed(map->definition->key_kind,
        map->entries + (size_t)slot * map->definition->entry_size + map->definition->key_offset));
}

/* GetIterationValue: the value of a Map entry at a position, owned. */
FROGLET_MAYBE_UNUSED static FrogletValue froglet_dynamic_iteration_value(FrogletValue collection, int64_t position,
        int64_t expected, FrogletStatus *status) {
    int64_t count = froglet_dynamic_iteration_count(collection, expected, status);
    if (froglet_failed(status))
        return froglet_null();
    if (collection.kind != FROGLET_MAP) {
        froglet_fail(status, "FLET2503", "Only a Map has iteration values.");
        return froglet_null();
    }
    if (position < 0)
        position += count;
    if (position < 0 || position >= count) {
        froglet_fail(status, "FLET9022", "Collection bytecode contains an invalid iteration index.");
        return froglet_null();
    }
    FrogletMap *map = (FrogletMap *)collection.payload.reference;
    int64_t slot = froglet_map_iteration_slot(map, position);
    return froglet_retain(froglet_entry_part_boxed(map->definition->value_kind,
        map->entries + (size_t)slot * map->definition->entry_size + map->definition->value_offset));
}

/*
 * range(start, end, step): a new List<Int> of exactly the values `for (i in start..end step step)` visits. The
 * distance fits in an unsigned 64-bit word even across the entire signed range. Round up without overflowing
 * or requiring a 128-bit division helper on Windows. A zero step is FLET2505 and an oversized list is FLET3002.
 */
static inline FrogletValue froglet_std_range(int64_t start, int64_t end, int64_t step, const FrogletListDef *definition,
        FrogletStatus *status) {
    if (step == 0) {
        froglet_fail(status, "FLET2505", "A range step cannot be zero.");
        return froglet_null();
    }
    uint64_t distance = 0;
    if (step > 0 && end > start)
        distance = (uint64_t)end - (uint64_t)start;
    else if (step < 0 && start > end)
        distance = (uint64_t)start - (uint64_t)end;
    uint64_t magnitude = step > 0 ? (uint64_t)step : UINT64_C(0) - (uint64_t)step;
    uint64_t count = distance == 0 ? 0 : 1 + (distance - 1) / magnitude;
    if (count > 2147483591) {
        froglet_fail(status, FROGLET_STD_INVALID, "range would hold more values than a List can.");
        return froglet_null();
    }
    FrogletValue list = froglet_list_new(definition, (int64_t)count, status);
    if (froglet_failed(status))
        return froglet_null();
    int64_t *items = (int64_t *)froglet_as_list(list)->items;
    uint64_t current = (uint64_t)start;
    for (int64_t index = 0; index < (int64_t)count; index++) {
        items[index] = (int64_t)current;
        /* The step past the last value may leave Int64; that value is never stored. */
        current += (uint64_t)step;
    }
    froglet_as_list(list)->count = (int64_t)count;
    return list;
}

/* ==== end of the standard-library globals ============================================================== */

/* ==== Futures and async functions (FROGLET_SPEC.md §10.2) ===============================================
 *
 * The virtual machine's rules (FletVirtualMachine.Futures.cs, .Timers.cs), natively. A Future is a counted cell
 * of a class the runtime defines, so the counting, the cycle collector and `typeOf` treat it as any object: it
 * holds its Result once complete, and until then the continuations waiting for it, in the order they were
 * attached, as a chain of link cells. A continuation is never run inline: completing a Future, or attaching to
 * one already complete, posts it to the runtime's queue (one per thread, as the cell pool), which the program's
 * entry point runs to the end before it returns, waiting for sleep's timers, and which a library's host runs
 * from its own loop (<lib>_futures_run). A continuation that fails ends the run with its error once the queue
 * is empty; a Future that failed and that nothing ever observed is reported as FLET2032.
 *
 * Result values are the unit's own (its boxed Result variants), bound once by the unit (froglet_futures_bind).
 * ====================================================================================================== */

typedef struct FrogletFutureLink FrogletFutureLink;

typedef struct FrogletFuture {
    FrogletObject header;
    /* The Result once complete. Before, the first continuation waiting, or null: most Futures have one, and `task` is its
     * FrogletFutureLink.task. */
    FrogletValue result;
    struct FrogletFuture *task;
    /* The first link of the other continuations waiting, or null; `last` is the chain's end, not counted. */
    FrogletValue waiting;
    /* What cancel() has to stop for it to end: null; true, an async function that runs; the Future that function awaits;
     * the List of the Futures it is made of (Future.all); the function its executor gave (Future.from). */
    FrogletValue wait;
    FrogletFutureLink *last;
    /* A fresh scalar list produced by a generic parallel operation, otherwise NULL. */
    const FrogletListDef *parallel_layout;
    int64_t identity;
    bool completed;
    /* Whether a continuation was ever attached: a failed Future nothing observed is reported. FROGLET_FUTURE_CANCELLED:
     * none was, but the program cancelled it, and what it fails with for that is not. */
    uint8_t observed;
    /* A sleep's Future while its timer waits, FROGLET_TIMER_STOPPED once cancel() stopped it: it then never completes. */
    uint8_t timer;
    /* Where a request to cancel it is (FROGLET_ASK_*). */
    uint8_t asked;
    /* Another thread completes it (a worker, a WorkerChannel): it cannot be interrupted. */
    bool host;
} FrogletFuture;

struct FrogletFutureLink {
    FrogletObject header;
    FrogletValue callback;
    FrogletValue next;
    /* The Future of the async function this continuation is of, or NULL; not counted: the callback holds it. */
    FrogletFuture *task;
};

/* FrogletFuture.observed, .timer and .asked. A request to cancel is delivered at the next Future its async function waits for
 * (NEXT), is on its way as the Error Cancelled (TOLD), was made to the Future it waits for (BELOW), or ended a Future that is not
 * an async function's, whose completer may still come (ENDED). */
enum { FROGLET_FUTURE_CANCELLED = 2 };
enum { FROGLET_TIMER_WAITS = 1, FROGLET_TIMER_STOPPED };
enum { FROGLET_ASK_NONE, FROGLET_ASK_NEXT, FROGLET_ASK_TOLD, FROGLET_ASK_BELOW, FROGLET_ASK_ENDED };

FROGLET_RT_DATA const FrogletClassDef froglet_future_class;
FROGLET_RT_DATA const FrogletClassDef froglet_future_link_class;

static inline bool froglet_is_future(FrogletValue value) {
    return value.kind == FROGLET_OBJECT &&
        froglet_class_of((const FrogletObject *)value.payload.reference) == &froglet_future_class;
}

/* The unit's boxed Result variants, by the index of Ok and of Err in the table. */
FROGLET_RT_API void froglet_futures_bind(const FrogletRecordDef *result_variants, int32_t ok, int32_t err);
/* CreateFuture: a pending Future. */
FROGLET_RT_API FrogletValue froglet_future_new(FrogletStatus *status);
FROGLET_RT_API void froglet_parallel_future_layout(FrogletValue value, const FrogletListDef *layout, FrogletStatus *status);
/* CompletedFuture: Future.resolved(payload), or Future.failed(payload) when is_error. The payload is borrowed. */
FROGLET_RT_API FrogletValue froglet_future_completed(FrogletValue payload, bool is_error, FrogletStatus *status);
/* CompleteFuture: completes a pending Future with a Result; both borrowed. FLET2031 when it is already complete. */
FROGLET_RT_API void froglet_future_complete(FrogletValue future, FrogletValue result, FrogletStatus *status);
/* CompletedFuture 2 and 3: what the executor of Future.from returned, for cancel(); both borrowed. A function, or with `lists`
 * the List of the Futures it waits for, is its FrogletFuture.wait; anything else is of no use. */
FROGLET_RT_API void froglet_future_waits(FrogletValue future, FrogletValue what, bool lists);
/* FutureThen and the native then: posts callback with the Result once the Future completes; both borrowed. */
FROGLET_RT_API void froglet_future_then(FrogletValue future, FrogletValue callback, FrogletStatus *status);
/* FutureThen 1, an await: the same, for the async function whose Future is `task`, below both on the stack; cancel() then
 * finds it there. */
FROGLET_RT_API void froglet_future_await(FrogletValue future, FrogletValue callback, FrogletValue task, FrogletStatus *status);
/* cancel(): stops a sleep that has not fired, which then never completes; ends any other pending Future with the Error
 * Cancelled, an async function's at the await it is at or at its next one. False when there was nothing to stop: it is
 * complete, already asked to stop, or another thread's. */
FROGLET_RT_API bool froglet_future_cancel(FrogletValue future, FrogletStatus *status);
/* std.sleep(duration): a Future that completes with Ok(null) once `seconds` have passed on the runtime's clock. */
FROGLET_RT_API FrogletValue froglet_std_sleep(double seconds, FrogletStatus *status);
/*
 * Runs the continuations queued now, and those they queue in turn, then the timers that are due and what they
 * wake, without waiting. Returns the seconds until the next timer is due, 0 when work is runnable again, or -1
 * when nothing is left at all. A continuation's failure is kept for froglet_futures_take_failure.
 */
FROGLET_RT_API double froglet_futures_run(void);
/* The first asynchronous failure since the last call — a continuation's, else a failed Future nothing observed
 * (FLET2032) — into `status`; false when there was none. */
FROGLET_RT_API bool froglet_futures_take_failure(FrogletStatus *status);
/* A program's entry point as it returns: everything queued, and every timer waited for, then the first failure. */
FROGLET_RT_API void froglet_futures_settle(FrogletStatus *status);
/* The site (froglet_error_value.site) of the failure in `status` when it is the one the scheduler gave last, or -1. */
FROGLET_RT_API int32_t froglet_futures_failed_site(const FrogletStatus *status);
/* Has the scheduler ask `site_of` where a continuation failed: only a program whose code notes it can say. */
FROGLET_RT_API void froglet_futures_note_sites(int32_t (*site_of)(const FrogletStatus *status));
/* The same for a program that goes on: its top-level code has ended and its entry function comes next. The workers that
 * still run are left to it. */
FROGLET_RT_API void froglet_futures_drain(FrogletStatus *status);
/* For a host with a loop of its own, after each call it makes, `mark` taken before it: what is ready is run, nothing is waited
 * for, and a sleep of that call's, of no time too, ends in another one. The seconds until there is more to run, 0 at once, -1 when nothing waits for a time; with the first failure in `status`, the others for the
 * next call. */
FROGLET_RT_API uint64_t froglet_futures_mark(void);
FROGLET_RT_API double froglet_futures_go_on(uint64_t mark, FrogletStatus *status);
/* Drops whatever is still queued or waiting (a run that failed, a library being destroyed). */
FROGLET_RT_API void froglet_futures_release(void);

/* OpCode.AppendChildren: FletList.TryAppendChildren — skips null, recursively splices Lists (FLET2027 on cycle). */
FROGLET_MAYBE_UNUSED static bool froglet_list_append_children_walk(
        FrogletList *target, FrogletValue value, const FrogletList **active, size_t active_count,
        FrogletStatus *status) {
    if (value.kind == FROGLET_NULL)
        return true;
    if (value.kind == FROGLET_LIST) {
        FrogletList *src = froglet_as_list(value);
        for (size_t i = 0; i < active_count; i++) {
            if (active[i] == src) {
                froglet_fail(status, "FLET2027", "A cyclic List cannot be flattened as children.");
                return false;
            }
        }
        if (active_count >= 256) {
            froglet_fail(status, "FLET2027", "A cyclic List cannot be flattened as children.");
            return false;
        }
        const FrogletList *next_active[256];
        if (active_count > 0)
            memcpy(next_active, active, active_count * sizeof(const FrogletList *));
        next_active[active_count] = src;
        int64_t count = src->count;
        for (int64_t i = 0; i < count; i++) {
            FrogletValue item = froglet_element_owned(src->definition,
                (const char *)src->items + (size_t)i * src->definition->element_size, status);
            if (froglet_failed(status))
                return false;
            bool ok = froglet_list_append_children_walk(target, item, next_active, active_count + 1, status);
            froglet_release(&item);
            if (!ok)
                return false;
        }
        return true;
    }
    if (!froglet_list_reserve_one(target, status))
        return false;
    char *slot = (char *)target->items + (size_t)target->count * target->definition->element_size;
    if (!froglet_element_store_dynamic(target->definition, slot, value, status))
        return false;
    target->count++;
    froglet_list_touch(target);
    return true;
}

FROGLET_MAYBE_UNUSED static void froglet_list_append_children(
        FrogletValue target_value, FrogletValue value, FrogletStatus *status) {
    if (target_value.kind != FROGLET_LIST) {
        froglet_fail(status, "FLET9020", "Child accumulator must be a List.");
        return;
    }
    (void)froglet_list_append_children_walk(froglet_as_list(target_value), value, NULL, 0, status);
}

/* ======================================================================================================
 * std.cli, std.env, std.fs and runtime capability grants (implemented in froglet-rt.c).
 * ====================================================================================================== */

typedef struct FrogletRuntimeGrants {
    bool unrestricted;
    const char *base_directory;
    const char *const *write_folders;
    size_t write_folder_count;
    const char *const *read_folders;
    size_t read_folder_count;
    bool env_granted;
    const char *const *env_patterns;
    size_t env_pattern_count;
    const char *manifest_name;
    const char *holder;
} FrogletRuntimeGrants;

FROGLET_RT_API void froglet_cli_set_args(int argc, char **argv);
FROGLET_RT_API void froglet_cli_set_frog_path(const char *path);
FROGLET_RT_API void froglet_cli_sync_pwd(void);
FROGLET_RT_API void froglet_grants_init(const FrogletRuntimeGrants *grants);
/* The folder a grant names, as the checks compare it: from `base` when it is relative, its links followed. On the heap;
 * NULL for a device, a share, or a path that cannot be resolved, which are never granted. */
FROGLET_RT_API char *froglet_grants_folder(const char *folder, const char *base);
/* Why the program may not read (or `write`) a path, or read a variable, in the virtual machine's words, on the heap; NULL
 * when it may. */
FROGLET_RT_API char *froglet_grants_file_refusal(const char *path, bool write);
FROGLET_RT_API char *froglet_grants_env_refusal(const char *name);

FROGLET_RT_API FrogletValue froglet_std_cli_args(const FrogletListDef *string_list_def, FrogletStatus *status);
FROGLET_RT_API void froglet_std_cli_eprint(FrogletValue value, FrogletStatus *status);
FROGLET_RT_API FrogletValue froglet_std_cli_read_line(FrogletStatus *status);
FROGLET_RT_API FrogletValue froglet_std_cli_read_all(FrogletStatus *status);
FROGLET_RT_API FrogletValue froglet_std_cli_read_text(FrogletValue byte_count, FrogletStatus *status);
FROGLET_RT_API void froglet_std_cli_write_text(FrogletValue value, FrogletStatus *status);
FROGLET_RT_API bool froglet_std_cli_is_terminal(void);
FROGLET_RT_API FrogletValue froglet_std_cli_frog_path(FrogletStatus *status);

FROGLET_RT_API FrogletValue froglet_std_env_get(FrogletValue name, FrogletStatus *status);

FROGLET_RT_API FrogletValue froglet_std_fs_read_text(FrogletValue path, FrogletStatus *status);
FROGLET_RT_API void froglet_std_fs_write_text(FrogletValue path, FrogletValue text, FrogletStatus *status);
FROGLET_RT_API bool froglet_std_fs_exists(FrogletValue path, FrogletStatus *status);
FROGLET_RT_API FrogletValue froglet_std_fs_list(FrogletValue folder, const FrogletListDef *string_list_def, FrogletStatus *status);
FROGLET_RT_API FrogletValue froglet_std_fs_read_bytes(FrogletValue path, const FrogletListDef *byte_list_def, FrogletStatus *status);
FROGLET_RT_API void froglet_std_fs_write_bytes(FrogletValue path, FrogletValue bytes, FrogletStatus *status);
FROGLET_RT_API void froglet_std_fs_create_folder(FrogletValue folder, FrogletStatus *status);

#include "froglet-rt-workers.h"

#endif /* FROGLET_RT_H */
