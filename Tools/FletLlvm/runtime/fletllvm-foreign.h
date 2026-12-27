/* What a shim and the runtime share. A shim is the C that frog writes between a program and a file of another language
 * (Tools/FletSelfHost/Foreign/): it reads the program's values, calls, and makes values of what it is given. It sees the
 * runtime through these functions only, so that nothing of the runtime meets the names of the file it includes.
 *
 * A call that fails says so in its status: the functions below then do nothing, and the shim calls no one. */
#ifndef FLETLLVM_FOREIGN_H
#define FLETLLVM_FOREIGN_H

#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

/* A value of the program: froglet-rt.h's FrogletValue, whose parts a shim does not read. */
typedef struct FletValue {
    uint64_t bits;
    uint8_t kind;
    uint8_t auxiliary;
    uint16_t variant;
} FletValue;

/* One call, from its first argument read to its result made. */
typedef struct FletCall {
    void *module;
    void *status;
    const char *name;   /* of the foreign function, for a message */
    void *lent;         /* what is freed when the call ends */
    struct FletCall *outer;
    void *uses[4];      /* the objects it was given, which it keeps until it ends */
    int32_t used;
    int32_t stays;      /* the texts read now are for C to keep */
} FletCall;
/* Rust and C# have their own copy of it: `Call` in fletllvm-foreign.rs and in Foreign/CSharpGlue.flet. */
typedef char FletCallHasTheSizeOfItsCopies[sizeof(void *) != 8 || sizeof(FletCall) == 80 ? 1 : -1];

FletCall *flet_begin(FletCall *call, void *module, void *status, const char *name);
void flet_end(FletCall *call);
bool flet_failed(const FletCall *call);
/* The program's Error: a code and a message, copied. */
void flet_fail(FletCall *call, const char *code, const char *message);
void flet_fail_count(FletCall *call, size_t count, const char *type);
/* Where the failure of the call comes from on the other side: a line shown after the Error when nothing catches it. */
void flet_say_where(FletCall *call, const char *where);
/* The failure of the call asks to end the program with `exit`, Python's SystemExit for one: when nothing catches it, that is its status
 * and `text` what it says, or NULL. */
void flet_say_exit(FletCall *call, int32_t exit, const char *text);
/* Memory of the call: zeros, freed when it ends. */
void *flet_room(FletCall *call, size_t size);

/* After what C may write in comes a guard, which it has to leave as it is: one that is written over stops the program, with the name
 * of the function and of its parameter (FLET3105), instead of leaving it with memory that is no longer its own. */
#define FLET_GUARD 256
void flet_set_guard(void *guard);
void flet_check_guard(FletCall *call, const void *guard, const char *parameter);
/* One value that C writes, in a local of the shim. */
#define FLET_ONE(TYPE, NAME) struct { TYPE value; unsigned char guard[FLET_GUARD]; } NAME; flet_set_guard(NAME.guard)
/* Several, in memory of the call; flet_check_items looks at their guard. */
void *flet_items(FletCall *call, size_t count, size_t size);
/* What C keeps after the call: a copy that stays for as long as the program runs, once for each content; or one that C frees with
 * `free`. NULL for NULL. */
void *flet_stay(FletCall *call, const void *data, size_t size);
void *flet_give_away(FletCall *call, const void *data, size_t size);
void flet_check_items(FletCall *call, const void *items, size_t size, const char *parameter);

/* ── Values read. One that is not of the type asked for fails the call (FLET2005). ── */

/* The letters are fletllvm-extern.h's: a s i l Int8 to Int64, h t j m UInt8 to UInt64, b Bool, f Float32, d Float64. */
int64_t flet_to_int(FletCall *call, const FletValue *value, char letter);
/* The field `field`, of a few bits, does not hold `value`. */
void flet_fail_bits(FletCall *call, const FletValue *value, const char *field);
double flet_to_real(FletCall *call, const FletValue *value);
float flet_to_single(FletCall *call, const FletValue *value);
bool flet_to_bool(FletCall *call, const FletValue *value);
/* UTF-8, lent for the call; NULL for null. A text that holds U+0000 fails; flet_to_bytes takes any, and its length. */
const char *flet_to_text(FletCall *call, const FletValue *value);
const char *flet_to_bytes(FletCall *call, const FletValue *value, size_t *length);
/* A text into `char to[size]`, with its final zero; one too long fails. */
void flet_to_characters(FletCall *call, const FletValue *value, char *to, size_t size);
void *flet_to_address(FletCall *call, const FletValue *value);
bool flet_is_null(const FletValue *value);

/* What a value is, for a place that takes any. An instance of a class that extends Error is an Error. */
typedef enum FletKind {
    FLET_IS_NULL, FLET_IS_BOOL, FLET_IS_INT, FLET_IS_REAL, FLET_IS_TEXT, FLET_IS_LIST, FLET_IS_SET, FLET_IS_MAP, FLET_IS_RECORD, FLET_IS_ENUM,
    FLET_IS_OBJECT, FLET_IS_FUNCTION, FLET_IS_ERROR, FLET_IS_OTHER
} FletKind;
FletKind flet_kind(const FletValue *value);
/* The number in the program of the record, the enum or the class a value is of; -1 for any other value. */
int32_t flet_number(FletCall *call, const FletValue *value);
/* Whether the class numbered `klass` is `base`, or extends it. */
bool flet_extends(FletCall *call, int32_t klass, int32_t base);
/* The name of a value's type, for a message. */
const char *flet_type_name(FletCall *call, const FletValue *value);

/* What a value holds is borrowed: valid as long as the value is, and never given back. */
bool flet_is_record(FletCall *call, const FletValue *value, int32_t record);
FletValue flet_field(const FletValue *record, int32_t index);
size_t flet_count(FletCall *call, const FletValue *list);
bool flet_has_count(FletCall *call, const FletValue *list, int64_t count);
FletValue flet_item(FletCall *call, const FletValue *list, int64_t index);
/* The members of a set as a new list, to give back with flet_drop. */
FletValue flet_set_items(FletCall *call, const FletValue *set);
/* The variant of a value of the enum numbered `enumeration`; -1 when it is not one, which fails. Its parts are its fields. */
int32_t flet_is_variant(FletCall *call, const FletValue *value, int32_t enumeration);
/* The entries of a map, by their place: false past the last one. `at` starts at 0. */
bool flet_next_entry(FletCall *call, const FletValue *map, int64_t *at, FletValue *key, FletValue *value);
/* How many a list, a set or a map holds now. A shim that reads one while the other side runs its own code, a constructor for one,
 * holds each value it reads (flet_hold_value), and fails with flet_fail_changed when there are no longer as many: that code may have
 * called the program, which may have changed what was given. */
int64_t flet_size(const FletValue *value);
/* A callback can also replace items without changing the size. Read both
 * fields in one call while the shim owns the domain. */
int64_t flet_collection_state(const FletValue *value, int32_t *version);
void flet_fail_changed(FletCall *call, const FletValue *value);
/* What a list or a set was on the other side, which its type in the program does not say: a shim gives it back as that. */
typedef enum FletOrigin { FLET_FROM_LIST, FLET_FROM_TUPLE, FLET_FROM_BYTES, FLET_FROM_FROZEN } FletOrigin;
void flet_set_origin(FletValue *value, FletOrigin origin);
FletOrigin flet_origin(const FletValue *value);
/* A list of numbers as a C array of `letter`: its own when it can be, else a copy. `exact` is the count it must have, or
 * -1. flet_take_numbers brings back what the function left in the first `count`, those that were lent. */
void *flet_lend_numbers(FletCall *call, const FletValue *list, char letter, int64_t exact, size_t *count);
void flet_take_numbers(FletCall *call, const FletValue *list, char letter, const void *numbers, size_t count);
/* The same for C, which may write past the end of a copy: flet_take_written looks at its guard. */
void *flet_lend_written(FletCall *call, const FletValue *list, char letter, int64_t exact, size_t *count);
void flet_take_written(FletCall *call, const FletValue *list, char letter, const void *numbers, size_t count, const char *parameter);
/* Lists that one number counts have the same length, `count` and `other`; or a list that C writes in has room for `needed`. Else the
 * call fails (FLET2005). */
void flet_same_count(FletCall *call, size_t count, size_t other);
void flet_has_room(FletCall *call, size_t count, int64_t needed, const char *parameter);
/* Puts `item` in place of the element `index` of a list, when it still has one; takes it. */
void flet_put_item(FletCall *call, const FletValue *list, int64_t index, FletValue *item);
/* Puts `items` in place of what a list holds; takes them. */
void flet_refill_list(FletCall *call, const FletValue *list, FletValue *items, int64_t count);

/* A `ref` argument: what its variable holds, counted, to give back with flet_drop; what goes there, which is taken. */
FletValue flet_load_ref(FletCall *call, const FletValue *ref);
void flet_store_ref(FletCall *call, const FletValue *ref, FletValue *value);
void flet_drop(FletValue *value);
/* Another hold of the same value, to give back with flet_drop. */
FletValue flet_hold_value(const FletValue *value);

/* ── Values made, in a place that holds nothing yet ── */

void flet_give_null(FletValue *to);
void flet_give_bool(FletValue *to, bool value);
void flet_give_int(FletValue *to, int64_t value);
/* One above the largest Int fails (FLET2003). */
void flet_give_unsigned(FletCall *call, FletValue *to, uint64_t value);
void flet_give_real(FletValue *to, double value);
/* NULL is null. The text is copied. */
void flet_give_text(FletCall *call, FletValue *to, const char *text);
void flet_give_bytes(FletCall *call, FletValue *to, const char *text, size_t length);
/* `length` bytes, or up to the zero when it is negative. */
void flet_give_text_of(FletCall *call, FletValue *to, const char *text, int64_t length);
/* The same, up to a zero that comes before: `length` may be about something else. */
void flet_give_text_within(FletCall *call, FletValue *to, const char *text, int64_t length);
/* Fails when C gives NULL where its header says _Nonnull (FLET3111). */
void flet_not_null(FletCall *call, const void *given);
void flet_give_characters(FletCall *call, FletValue *to, const char *text, size_t size);
void flet_give_address(FletValue *to, const void *address);
/* These take the values they are given. */
void flet_give_list(FletCall *call, FletValue *to, FletValue *items, int64_t count);
void flet_give_numbers(FletCall *call, FletValue *to, char letter, const void *numbers, size_t count);
void flet_give_set(FletCall *call, FletValue *to, FletValue *items, int64_t count);
void flet_give_map(FletCall *call, FletValue *to, FletValue *pairs, int64_t count);
void flet_give_record(FletCall *call, FletValue *to, int32_t record, FletValue *fields, int32_t count);
void flet_give_variant(FletCall *call, FletValue *to, int32_t enumeration, int32_t variant, FletValue *parts, int32_t count);

/* An Error of the program, as a value: what a Result.Err holds. */
void flet_give_error(FletCall *call, FletValue *to, const char *code, const char *message);
/* ── Objects of the other side ──
 * The program holds one by an instance of the class frog wrote for it, whose first field keeps the address. `release`, or
 * NULL when nothing is to be done, is called once: by dispose(), or when the last use of the instance is gone. */

void flet_give_held(FletCall *call, FletValue *to, int32_t klass, void *address, void (*release)(void *address));
/* A word beside the object that an instance holds, which the other side reads again: what a generic object of Java holds. The text is
 * not copied. "" when there is none. */
void flet_set_note(const FletValue *value, const char *note);
const char *flet_note(const FletValue *value);
/* What a constructor keeps in the instance it makes. */
void flet_give_loose(FletCall *call, FletValue *to, void *address, void (*release)(void *address));
/* The same for an object that only the program lets go, by dispose() or by a function of the library: the end of the last
 * use does nothing. For a library that does not say who keeps what: letting go too early is worse than too late. */
void flet_give_manual(FletCall *call, FletValue *to, int32_t klass, void *address, void (*release)(void *address));
/* The address; NULL for null. An instance that holds none fails (FLET3107). Until the call ends, the object is not let go:
 * neither by the end of its last use, nor by dispose(), which fails (FLET3109). */
void *flet_to_held(FletCall *call, const FletValue *value, int32_t klass);
/* The same, and the instance holds nothing any more: for a function that lets the object go, or keeps it. */
void *flet_take_held(FletCall *call, const FletValue *value, int32_t klass);
/* The address, or NULL when it holds none. */
void *flet_peek_held(FletCall *call, const FletValue *value, int32_t klass);
/* The same for a function that may put another object in its place: used until the call ends, and by no other call (FLET3109). */
void *flet_replace_held(FletCall *call, const FletValue *value, int32_t klass);
/* Makes an instance hold `address`, as flet_give_manual: what it held is not released, as when C writes over a pointer. */
void flet_hold(FletCall *call, const FletValue *value, void *address, void (*release)(void *address));
void flet_dispose_held(FletCall *call, const FletValue *value);

/* An object whose class the program does not know, which an Any holds: its language answers for it. A function that is NULL is
 * something the language does not do; one that fails says so in the call. */
typedef struct FletOpen {
    const char *language;
    void (*release)(void *address);
    void (*text)(FletCall *call, void *address, FletValue *to);
    bool (*equals)(FletCall *call, void *address, void *other);
    int64_t (*hash)(FletCall *call, void *address);
    /* What answers when a program uses the object by the names of its members, through an Any: all of it, or `call` is NULL. */
    /* Calls its method `name`, or itself when that is NULL. The last `named` arguments are given by the names of `names`. */
    void (*call)(FletCall *call, void *address, const char *name, const FletValue *args, int32_t count, const char *const *names, int32_t named, FletValue *to);
    void (*get)(FletCall *call, void *address, const char *name, FletValue *to);
    void (*set)(FletCall *call, void *address, const char *name, const FletValue *value);
    void (*item)(FletCall *call, void *address, const FletValue *key, FletValue *to);
    void (*set_item)(FletCall *call, void *address, const FletValue *key, const FletValue *value);
    /* What a `for` goes over, as a List. */
    void (*items)(FletCall *call, void *address, FletValue *to);
    /* address[start:end:step], each null when it is not given. */
    void (*slice)(FletCall *call, void *address, const FletValue *start, const FletValue *end, const FletValue *step, FletValue *to);
    /* An operator between two values, one of which is such an object: '+', '-', '*', '/', '%', '=' for ==, '<', '>', 'l' for <= and
     * 'g' for >=; and '_', -left, without a right. */
    void (*operate)(FletCall *call, char operation, const FletValue *left, const FletValue *right, FletValue *to);
} FletOpen;
void flet_give_open(FletCall *call, FletValue *to, void *address, const FletOpen *open);
/* Says that instances whose object `open->release` lets go are of this language: they answer by name too. */
void flet_know_language(const FletOpen *open);
/* The address `open`'s language holds in a value, an open object or an instance of a class frog wrote for it; NULL when the value
 * holds none of that language. */
void *flet_open_address(FletCall *call, const FletValue *value, const FletOpen *open);

/* ── Functions of the program that the other side calls ──
 * The other side receives an opaque number as context. An expired loan or a live callback used on the wrong thread
 * stops the program with a diagnostic. The owner revokes retained callbacks before tearing down its module. */

typedef struct FletCallback FletCallback;
/* `stays`: for as long as the program runs; else until the call ends. */
FletCallback *flet_keep_callback(FletCall *call, const FletValue *function, bool stays);
/* A shim prepares retained arguments before doing other conversions. If
 * the call never reaches C, return only what this registration acquired. */
typedef struct FletRegistration {
    FletCallback *number;
    FletCallback **slot;
    uintptr_t previous_owner;
    int index;
    bool fresh;
} FletRegistration;
FletCallback *flet_register_callback(FletCall *call, const FletValue *function, FletCallback **slots, FletRegistration *reg);
/* Rust can copy a 'static closure without ever reporting its last use. */
FletCallback *flet_copy_callback(FletCall *call, const FletValue *function, FletRegistration *reg);
void flet_cancel_registration(FletRegistration *reg);
/* Kept until flet_forget, for a language that says when it no longer needs
 * one. A foreign finalizer can revoke a number on any thread; only the
 * owner runs the destructors, on its next entry or at shutdown. */
FletCallback *flet_hold_callback(FletCall *call, const FletValue *function);
void flet_forget(FletCallback *kept);
void flet_release_forgotten(void);
/* For a C function that keeps a function and has no `void *` to hand back: C is given another function of the shim for each, whose
 * number is its slot. The slot of `kept`, taken once; none left fails (FLET2005). */
#define FLET_SLOTS 64
int flet_take_slot(FletCall *call, FletCallback **slots, FletCallback *kept);
#define FLET_EIGHT(X, A, B, C, D, E, F, G, H) X(A) X(B) X(C) X(D) X(E) X(F) X(G) X(H)
#define FLET_EACH_SLOT(X) FLET_EIGHT(X, 0, 1, 2, 3, 4, 5, 6, 7) FLET_EIGHT(X, 8, 9, 10, 11, 12, 13, 14, 15) \
    FLET_EIGHT(X, 16, 17, 18, 19, 20, 21, 22, 23) FLET_EIGHT(X, 24, 25, 26, 27, 28, 29, 30, 31) \
    FLET_EIGHT(X, 32, 33, 34, 35, 36, 37, 38, 39) FLET_EIGHT(X, 40, 41, 42, 43, 44, 45, 46, 47) \
    FLET_EIGHT(X, 48, 49, 50, 51, 52, 53, 54, 55) FLET_EIGHT(X, 56, 57, 58, 59, 60, 61, 62, 63)
FletCall *flet_enter(FletCallback *kept, FletCall *call, const char *name);
/* Only immediately after flet_enter. There is no module to convert arguments
 * in after revocation. End the call with a null result and return to the host. */
static inline bool flet_has_ended(const FletCall *call) { return call->module == NULL; }

/* What frog read of a C file without a compiler, which the compiler is asked about: where they differ, the program is not built. */
#define FLET_DIFFERS ", and this C compiler does not: the file decides it with an #if or a macro that frog reads otherwise"
#define FLET_READS_INTEGER(NAME, VALUE) _Static_assert((long long)(NAME) == VALUE, "frog reads '" #NAME "' as " #VALUE FLET_DIFFERS);
#define FLET_READS_REAL(NAME, VALUE) _Static_assert((double)(NAME) == VALUE, "frog reads '" #NAME "' as " #VALUE FLET_DIFFERS);
#define FLET_READS_TEXT(NAME, VALUE) _Static_assert(__builtin_strcmp(NAME, VALUE) == 0, "frog reads '" #NAME "' as another text" FLET_DIFFERS);
/* A name of a scalar type: how wide it is, whether it has a sign, whether it holds 0.5. -1 is not asked. */
#define FLET_READS_ALIAS(TYPE, SIZE, SIGNED, REAL) _Static_assert(sizeof(TYPE) == SIZE && (SIGNED < 0 || ((TYPE)-1 < 0) == SIGNED) && \
    (REAL < 0 || ((TYPE)0.5 != 0) == REAL), "frog reads '" #TYPE "' as another type" FLET_DIFFERS);
/* The fields of a struct follow each other, with nothing between them but what places the next one. */
#define FLET_END(TYPE, FIELD) (__builtin_offsetof(TYPE, FIELD) + sizeof(((TYPE *)0)->FIELD))
#define FLET_READS_FIELD(TYPE, FIELD, START) _Static_assert(__builtin_offsetof(TYPE, FIELD) - (START) < __alignof__(((TYPE *)0)->FIELD), \
    "frog reads '" #TYPE "' with nothing before '" #FIELD "'" FLET_DIFFERS);
#define FLET_READS_TYPE(TYPE, FIELD, WRITTEN) _Static_assert(__builtin_types_compatible_p(__typeof__(((TYPE *)0)->FIELD), WRITTEN), \
    "frog reads '" #FIELD "' of '" #TYPE "' as another type" FLET_DIFFERS);
#define FLET_READS_ALL(TYPE, LAST) _Static_assert(sizeof(TYPE) - FLET_END(TYPE, LAST) < __alignof__(TYPE), \
    "frog reads '" #TYPE "' with nothing after '" #LAST "'" FLET_DIFFERS);
/* Takes what is in `given`. A call that failed, or a failure of the function, leaves null in `back`. */
void flet_call_back(FletCall *call, FletCallback *kept, FletValue *given, int32_t count, FletValue *back);
void flet_leave(FletCall *call, FletValue *back);
/* The Error a call failed with, as a value: the call has no longer failed. False, and null, when it had not, or when what
 * failed is not to be caught. */
bool flet_take_error(FletCall *call, FletValue *error);
/* Fails the call with an Error that was taken, as itself; takes it. */
void flet_throw(FletCall *call, FletValue *error);
/* The texts of an Error, lent for the call. */
void flet_error_texts(FletCall *call, const FletValue *error, const char **code, const char **message);

/* The function `symbol` of a library of the machine, looked for once and kept in `address` (FLET3102, FLET3103): in `file`,
 * where it was when the program was built, or NULL, else where the system finds `library`. Without a call: NULL when there is
 * none. */
void *flet_library_function(FletCall *call, void **address, const char *library, const char *file, const char *symbol);

#ifdef __cplusplus
}
#endif

#endif /* FLETLLVM_FOREIGN_H */
