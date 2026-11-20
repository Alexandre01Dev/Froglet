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
 * Scope today: scalars and records. Enums, lists and strings join the same reference-counted partition
 * later; this header is deliberately the subset the native backend emits, not a sketch of all of it.
 */

#ifndef FROGLET_RT_H
#define FROGLET_RT_H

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
    FROGLET_RECORD
} FrogletKind;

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
} FrogletValue;

/* A contract a record field's value must satisfy, resolved by the compiler and rendered as a static table. */
typedef enum FrogletCheckShape {
    FROGLET_CHECK_ANY = 0,
    FROGLET_CHECK_EXACT_KIND,
    FROGLET_CHECK_NUMBER,
    FROGLET_CHECK_RECORD
} FrogletCheckShape;

typedef struct FrogletRecordDef FrogletRecordDef;

typedef struct FrogletFieldCheck {
    uint8_t shape;
    uint8_t kind;
    bool nullable;
    const FrogletRecordDef *record;
} FrogletFieldCheck;

/*
 * A record definition is static data, one per record in the program, and identity is the address of it.
 * That is what makes two records with identical fields different types natively as well as interpreted: the
 * virtual machine compares definitions by reference, and so does this.
 */
struct FrogletRecordDef {
    const char *name;
    int32_t field_count;
    const FrogletFieldCheck *field_checks;
};

typedef struct FrogletRecord {
    int32_t references;
    int32_t field_count;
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
    FrogletValue fields[];
} FrogletRecord;

#define FROGLET_OUT_OF_MEMORY "FLET9030"
#define FROGLET_FIELD_CONTRACT "FLET2005"

/*
 * Allocation accounting, for measuring against the .NET floor. Off unless asked for, so a measurement run
 * and a timing run are not the same build: a counter in the allocation path is cheap but it is not free,
 * and a figure taken with it on would be a figure of the instrument.
 */
#ifdef FROGLET_TRACK_ALLOCATIONS
extern uint64_t froglet_allocated_bytes;
extern uint64_t froglet_live_cells;
extern uint64_t froglet_reused_cells;
/* Bytes taken from the system, which a reused cell does not add to: the two counters answer different
 * questions, one about the allocator's traffic and one about a record's footprint. */
#define FROGLET_ON_ALLOCATE(SIZE) do { froglet_allocated_bytes += (uint64_t)(SIZE); } while (0)
#define FROGLET_ON_REUSE() do { froglet_reused_cells++; } while (0)
#define FROGLET_ON_LIVE() do { froglet_live_cells++; } while (0)
#define FROGLET_ON_DEAD() do { froglet_live_cells--; } while (0)
#else
#define FROGLET_ON_ALLOCATE(SIZE) ((void)0)
#define FROGLET_ON_REUSE() ((void)0)
#define FROGLET_ON_LIVE() ((void)0)
#define FROGLET_ON_DEAD() ((void)0)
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
 * be a quiet change to what the runtime promises.
 * ------------------------------------------------------------------------------------------------------ */

/* Field counts 0 through 8 are pooled, which covers every record anyone writes by hand. */
#define FROGLET_POOL_CLASSES 9
#define FROGLET_POOL_CAPACITY 256

extern FrogletRecord *froglet_pool[FROGLET_POOL_CLASSES];
extern int32_t froglet_pool_depth[FROGLET_POOL_CLASSES];

/* Defined in froglet-rt.c; identifies the runtime a generated unit was built against. */
const char *froglet_runtime_version(void);

/* Hands every pooled cell back to the system. For a host shutting a runtime down, or measuring. */
void froglet_pool_drain(void);

static inline FrogletValue froglet_null(void) {
    FrogletValue value;
    value.payload.bits = 0;
    value.kind = FROGLET_NULL;
    value.auxiliary = 0;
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

static inline bool froglet_as_bool(FrogletValue value) { return value.payload.bits != 0; }

static inline int64_t froglet_as_i64(FrogletValue value) { return (int64_t)value.payload.bits; }

static inline double froglet_as_f64(FrogletValue value) {
    double result;
    memcpy(&result, &value.payload.bits, sizeof result);
    return result;
}

static inline bool froglet_is_reference(FrogletValue value) { return value.kind == FROGLET_RECORD; }

static inline FrogletRecord *froglet_as_record(FrogletValue value) {
    return (FrogletRecord *)value.payload.reference;
}

/* Retains a value that is about to be stored in a second place. A scalar has nothing to retain. */
static inline FrogletValue froglet_retain(FrogletValue value) {
    if (froglet_is_reference(value))
        froglet_as_record(value)->references++;
    return value;
}

/*
 * Releases what a slot holds and empties it. Emptying matters: the generated C releases every slot it
 * declared at one epilogue, whatever path reached it, and that is only safe if a release is idempotent.
 *
 * Freeing walks a chain iteratively rather than recursing once per link. A deep enough structure would
 * otherwise overflow the stack while *freeing* it — a crash in the one place a program has already finished
 * with the data.
 */
static inline void froglet_release(FrogletValue *slot) {
    FrogletValue value = *slot;
    *slot = froglet_null();
    while (froglet_is_reference(value)) {
        FrogletRecord *record = froglet_as_record(value);
        if (--record->references > 0)
            return;

        /* Take the last field as the next link and release the rest, so the loop walks a chain instead of
         * nesting. Anything beyond one surviving child still needs its own pass, which is what the inner
         * release does; a chain is the shape that would otherwise go deep. */
        FrogletValue next = froglet_null();
        int32_t field_count = record->field_count;
        for (int32_t index = 0; index < field_count; index++) {
            if (index + 1 == field_count) {
                next = record->fields[index];
                record->fields[index] = froglet_null();
                break;
            }
            froglet_release(&record->fields[index]);
        }

        // The cell goes back on its free list rather than to the system, up to the cap. Past the cap it is
        // freed, so a program that builds a burst of records does not hold the peak for ever.
        FROGLET_ON_DEAD();
        if ((uint32_t)field_count < FROGLET_POOL_CLASSES &&
                froglet_pool_depth[field_count] < FROGLET_POOL_CAPACITY) {
            record->pool_next = froglet_pool[field_count];
            froglet_pool[field_count] = record;
            froglet_pool_depth[field_count]++;
        } else {
            free(record);
        }
        value = next;
    }
}

/* Stores a value the caller keeps: the slot takes its own count. */
static inline void froglet_assign(FrogletValue *slot, FrogletValue value) {
    FrogletValue retained = froglet_retain(value);
    froglet_release(slot);
    *slot = retained;
}

/*
 * Stores a value the caller gives up, such as a freshly built record: no retain, the count moves.
 *
 * Releasing the slot first is safe even when it already holds the same record, because the value being
 * moved in carries its own count: the release takes the object from two holders to one rather than to zero.
 * An earlier version special-cased that, which both leaked and was unnecessary.
 */
static inline void froglet_move(FrogletValue *slot, FrogletValue value) {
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
    return value.kind == FROGLET_RECORD && froglet_as_record(value)->definition == definition;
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

static inline size_t froglet_record_size(int32_t field_count) {
    return sizeof(FrogletRecord) + (size_t)field_count * sizeof(FrogletValue);
}

/*
 * Allocates a record with its fields null and a count of one. The caller owns that one and either stores it
 * with froglet_move or releases it.
 */
static inline FrogletValue froglet_record_new(
        const FrogletRecordDef *definition, FrogletStatus *status) {
    int32_t field_count = definition->field_count;
    size_t size = froglet_record_size(field_count);
    FrogletRecord *record;

    if ((uint32_t)field_count < FROGLET_POOL_CLASSES && froglet_pool[field_count] != NULL) {
        record = froglet_pool[field_count];
        froglet_pool[field_count] = record->pool_next;
        froglet_pool_depth[field_count]--;
        /* A reused cell carries whatever the last record left in it, so the fields are cleared here where
         * calloc would have done it. The header is overwritten below in either case. */
        if (field_count > 0)
            memset(record->fields, 0, (size_t)field_count * sizeof(FrogletValue));
        FROGLET_ON_REUSE();
    } else {
        record = (FrogletRecord *)calloc(1, size);
        if (record == NULL) {
            froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A Froglet record could not be allocated.");
            return froglet_null();
        }
        FROGLET_ON_ALLOCATE(size);
        /* calloc already zeroed the fields, and a zeroed FrogletValue is null by construction — which is
         * why FROGLET_NULL is kind 0 rather than a nicer-looking number. */
    }

    FROGLET_ON_LIVE();
    record->references = 1;
    record->field_count = field_count;
    record->definition = definition;

    FrogletValue value = froglet_null();
    value.payload.reference = record;
    value.kind = FROGLET_RECORD;
    return value;
}

/* Answers a resolved field contract. The resolution itself was done by the compiler, once, per name. */
static inline bool froglet_check_accepts(const FrogletFieldCheck *check, FrogletValue value) {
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
                froglet_as_record(value)->definition == check->record;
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
    if (!froglet_check_accepts(&cell->definition->field_checks[index], value)) {
        froglet_fail(status, FROGLET_FIELD_CONTRACT, "A Froglet record field rejected a value.");
        return false;
    }

    cell->fields[index] = froglet_retain(value);
    return true;
}

/* Reads a field. The result is retained, so it is owned by whoever asked for it like any other value. */
static inline FrogletValue froglet_record_field(FrogletValue record, int32_t index) {
    return froglet_retain(froglet_as_record(record)->fields[index]);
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
    return froglet_as_record(record)->fields[index];
}

/* A second record over the same fields, which is what the virtual machine's record copy produces. */
static inline FrogletValue froglet_record_copy(FrogletValue source, FrogletStatus *status) {
    FrogletRecord *from = froglet_as_record(source);
    FrogletValue copy = froglet_record_new(from->definition, status);
    if (froglet_failed(status))
        return copy;

    FrogletRecord *to = froglet_as_record(copy);
    for (int32_t index = 0; index < from->field_count; index++)
        to->fields[index] = froglet_retain(from->fields[index]);
    return copy;
}

/* A record differing in one field, which is what `with` produces. The original is untouched. */
static inline FrogletValue froglet_record_with(
        FrogletValue source, int32_t index, FrogletValue value, FrogletStatus *status) {
    FrogletRecord *from = froglet_as_record(source);
    if (!froglet_check_accepts(&from->definition->field_checks[index], value)) {
        froglet_fail(status, FROGLET_FIELD_CONTRACT, "A Froglet record field rejected a value.");
        return froglet_null();
    }

    FrogletValue updated = froglet_record_new(from->definition, status);
    if (froglet_failed(status))
        return updated;

    FrogletRecord *to = froglet_as_record(updated);
    for (int32_t field = 0; field < from->field_count; field++) {
        to->fields[field] = froglet_retain(field == index ? value : from->fields[field]);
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
            case FROGLET_RECORD:
                break;
            default:
                return false;
        }

        FrogletRecord *a = froglet_as_record(left);
        FrogletRecord *b = froglet_as_record(right);
        if (a == b)
            return true;
        if (a->definition != b->definition)
            return false;
        for (int32_t index = 1; index < a->field_count; index++) {
            if (!froglet_equals(a->fields[index], b->fields[index]))
                return false;
        }
        if (a->field_count == 0)
            return true;
        left = a->fields[0];
        right = b->fields[0];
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

#define FROGLET_DEFINE_DYNAMIC_ARITHMETIC(NAME, INTEGER_OP, FLOAT_EXPRESSION)                      \
    static inline FrogletValue froglet_dyn_##NAME(                                                 \
            FrogletValue left, FrogletValue right, FrogletStatus *status) {                        \
        if (!froglet_require_numbers(left, right, status))                                         \
            return froglet_null();                                                                 \
        if (left.kind == FROGLET_INTEGER && right.kind == FROGLET_INTEGER) {                       \
            int64_t result = INTEGER_OP(froglet_as_i64(left), froglet_as_i64(right), status);      \
            return froglet_failed(status) ? froglet_null() : froglet_from_i64(result);             \
        }                                                                                          \
        double a = froglet_to_f64(left);                                                           \
        double b = froglet_to_f64(right);                                                          \
        (void)a; (void)b;                                                                          \
        return froglet_from_f64(FLOAT_EXPRESSION);                                                 \
    }

FROGLET_DEFINE_DYNAMIC_ARITHMETIC(add, froglet_add_i64, a + b)
FROGLET_DEFINE_DYNAMIC_ARITHMETIC(sub, froglet_sub_i64, a - b)
FROGLET_DEFINE_DYNAMIC_ARITHMETIC(mul, froglet_mul_i64, a * b)

/*
 * Division and remainder check for zero *before* choosing a representation, because the virtual machine
 * does: it tests `right.AsFloat() == 0` on the dynamic value, so `10 / 0.0` is FLET2002 and not an infinity.
 */
static inline FrogletValue froglet_dyn_div(
        FrogletValue left, FrogletValue right, FrogletStatus *status) {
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
        if (!froglet_require_numbers(left, right, status))                                         \
            return false;                                                                          \
        return froglet_to_f64(left) OPERATOR froglet_to_f64(right);                                \
    }

FROGLET_DEFINE_DYNAMIC_COMPARISON(less, <)
FROGLET_DEFINE_DYNAMIC_COMPARISON(less_or_equal, <=)
FROGLET_DEFINE_DYNAMIC_COMPARISON(greater, >)
FROGLET_DEFINE_DYNAMIC_COMPARISON(greater_or_equal, >=)

#endif /* FROGLET_RT_H */
