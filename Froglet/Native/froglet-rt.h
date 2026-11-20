/*
 * froglet-rt.h — the Froglet native runtime.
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
 * Scope today: scalars. Records, enums, lists and strings arrive with the reference-counted heap partition;
 * this header is deliberately the subset the first native binary needs, not a sketch of all of it.
 */

#ifndef FROGLET_RT_H
#define FROGLET_RT_H

#include <math.h>
#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>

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

static inline bool froglet_failed(const FrogletStatus *status) {
    return status != NULL && status->code != NULL;
}

static inline void froglet_fail(FrogletStatus *status, const char *code, const char *message) {
    if (status != NULL && status->code == NULL) {
        status->code = code;
        status->message = message;
    }
}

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
        /* Remainder is not `checked` on the virtual machine, so MIN % -1 is 0 there rather than   \
         * an error. C leaves it undefined, so the answer is stated rather than computed. */       \
        if (left == (MIN) && right == -1)                                                         \
            return 0;                                                                             \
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

#endif /* FROGLET_RT_H */
