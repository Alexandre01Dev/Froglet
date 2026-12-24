/*
 * fletllvm-lib.h — the boundary of a C library that the Froglet-written frog builds with `frog build --lib`
 * (Tools/FrogCliSelfHost/src/Cli/LibEmitter.flet) through the LLVM backend.
 *
 * The contract is the public one, Docs/froglet/c-abi.md: every call returns a status, an error is read from the runtime the
 * call was made with, as a code and a UTF-8 message, strings cross as UTF-8 bytes and a length, records of scalars as C
 * structs, enums without payloads as their index, everything else as an object the caller holds, or as bytes in the
 * functions made for other languages (fletllvm_lib_unpack, fletllvm_lib_pack).
 *
 * In the LLVM backend every Froglet value is a boxed FrogletValue, and a compiled function has the shape
 * flet_fn_N(FletLlvmModule *, FletLlvmClosure *, FrogletValue *args, int32_t argc, FrogletValue *ret, FrogletStatus *).
 * The functions below are where a C value becomes a boxed one and back, written once: the generated wrappers
 * (<lib>_lib.c) only call them. They are defined in fletllvm-lib.c, the library's one runtime unit (this runtime,
 * fletllvm-full-rt.c and CCMEL's froglet-rt.c), whose symbols are made local once the library is linked: only the
 * functions of the public header stay visible, so two Froglet libraries in one process never share a pool.
 *
 * `magic` is the library's own number (a hash of its name): a runtime or an object of another library is refused.
 *
 * What the outside holds, a runtime or an object, is a number written as a pointer, never an address: nothing a caller
 * passes is read as memory but its texts, its bytes and its records. Inside a call, `view` is that runtime's own memory:
 * the functions that take it record the error of a refusal there and return the status.
 */
#ifndef FLETLLVM_LIB_H
#define FLETLLVM_LIB_H

#include "fletllvm-full-rt.h"

#ifdef __cplusplus
extern "C" {
#endif

/* The statuses, as c-abi.md numbers them (froglet-rt-text.h's FROGLET_LIB_*). */
#define FLETLLVM_LIB_OK 0
#define FLETLLVM_LIB_ERR 1
#define FLETLLVM_LIB_FAILED 2
#define FLETLLVM_LIB_MISUSE 3

/* The C type a scalar crosses as. */
enum {
    FLETLLVM_LIB_I64 = 0, FLETLLVM_LIB_F64, FLETLLVM_LIB_BOOL,
    FLETLLVM_LIB_I8, FLETLLVM_LIB_I16, FLETLLVM_LIB_I32,
    FLETLLVM_LIB_U8, FLETLLVM_LIB_U16, FLETLLVM_LIB_U32, FLETLLVM_LIB_U64,
    FLETLLVM_LIB_F32
};

/* The layout of <lib>_string. */
typedef struct FletLlvmLibText {
    char *utf8;
    size_t length;
} FletLlvmLibText;

/* The layout of <lib>_function: one the caller gives, called with its arguments as bytes. It puts its answer in `result`
 * and returns 0; or the code and the message of an error, and returns anything else. `release`, or NULL, is called once. */
typedef struct FletLlvmLibFunction {
    int32_t (*call)(void *context, const char *arguments, size_t length, FletLlvmLibText *result);
    void *context;
    void (*release)(void *context);
} FletLlvmLibFunction;

/* ── The runtime's life (c-abi.md, "The runtime") ── */

/* Starts the library for its caller alone; or gives a line to the one of the process, started by the first, which stays. */
int32_t fletllvm_lib_runtime_create(uint32_t magic, void **runtime, const FrogletWorldConfig *config);
int32_t fletllvm_lib_runtime_shared(uint32_t magic, void **runtime);
void fletllvm_lib_runtime_destroy(uint32_t magic, void *runtime);
const char *fletllvm_lib_error_code(uint32_t magic, const void *runtime);
const char *fletllvm_lib_error_message(uint32_t magic, const void *runtime);
void fletllvm_lib_string_free(FletLlvmLibText *text);
/* A copy of `length` bytes, in place of what the text held: what a function of the caller answers with. 0, or not. */
int32_t fletllvm_lib_string_set(FletLlvmLibText *text, const char *bytes, size_t length);
int32_t fletllvm_lib_memory_stats(uint32_t magic, const void *runtime, FrogletMemoryStats *stats);
int32_t fletllvm_lib_memory_configure(uint32_t magic, void *runtime, const FrogletWorldConfig *config);
uint64_t fletllvm_lib_memory_collect(uint32_t magic, void *runtime, uint64_t budget_ns);
uint64_t fletllvm_lib_memory_trim(uint32_t magic, void *runtime, uint64_t max_bytes);
int32_t fletllvm_lib_memory_on_pressure(uint32_t magic, void *runtime,
    void (*handler)(void *context, uint64_t bytes, uint64_t quota), void *context);
/* Froglet cells alive (0 once the runtime is destroyed); only counted when the unit is built with
 * -DFROGLET_TRACK_ALLOCATIONS, else 0. */
uint64_t fletllvm_lib_live_cells(void);

/* ── One exported call ── */

/* What a call does once the library is its thread's: reads its arguments in `with`, calls, writes its result there. */
typedef int32_t (*FletLlvmLibBody)(void *view, FletLlvmModule *mod, void *with);
/* Any thread, one at a time: the others wait. A function of the caller that the library calls may call it again. */
int32_t fletllvm_lib_call(uint32_t magic, void *runtime, FletLlvmLibBody body, void *with);
/* The Froglet code failed: its code and message, copied into the runtime; FLETLLVM_LIB_FAILED. */
int32_t fletllvm_lib_failed(void *view, const FrogletStatus *status);
/* The caller broke the contract: FLETC1517 and `message`; FLETLLVM_LIB_MISUSE. */
int32_t fletllvm_lib_misuse(void *view, const char *message);

/* A String parameter: strict UTF-8 to an owned String; `refusal` is the message of a misuse. */
int32_t fletllvm_lib_text_in(void *view, const char *utf8, size_t length, FrogletValue *out, const char *refusal);
/* A String result (borrowed) to a <lib>_string the caller frees; `result` may be NULL. */
int32_t fletllvm_lib_text_out(void *view, const FrogletValue *value, FletLlvmLibText *result);
/* A scalar parameter. */
FrogletValue fletllvm_lib_scalar_in_i64(int64_t value);
/* A UInt64 one: `about` names it in the message of a number above the greatest Int, which Froglet holds none above. */
int32_t fletllvm_lib_unsigned_in(void *view, uint64_t value, FrogletValue *out, const char *about);
FrogletValue fletllvm_lib_scalar_in_f64(double value);
FrogletValue fletllvm_lib_scalar_in_bool(bool value);
/* A scalar result (borrowed) to `result`, of the C type `kind` names; `result` may be NULL. A value out of the
 * type's range fails as on the virtual machine (FLET2005). */
int32_t fletllvm_lib_scalar_out(void *view, const FrogletValue *value, int32_t kind, void *result);
/* An enum without payloads: its index in, checked against its `count` variants, and out. */
int32_t fletllvm_lib_enum_in(void *view, FletLlvmModule *mod, int32_t enum_index, int32_t value, FrogletValue *out,
    const char *refusal);
int32_t fletllvm_lib_enum_out(void *view, FletLlvmModule *mod, int32_t enum_index, const FrogletValue *value,
    int32_t *result);
/* A record of scalars: made from its fields (taken, then released), and one field read back (owned). */
int32_t fletllvm_lib_record_in(void *view, FletLlvmModule *mod, int32_t record_index, FrogletValue *fields,
    int32_t count, FrogletValue *out);
int32_t fletllvm_lib_record_field(void *view, FletLlvmModule *mod, int32_t record_index, const FrogletValue *record,
    int32_t field, FrogletValue *out);
/* A Result return: Ok replaces *value with its payload (owned); Err records FLETLLVM_LIB_ERR with the payload's code
 * and text. */
int32_t fletllvm_lib_result(void *view, FrogletValue *value);
/* Releases a value the wrapper owns. */
void fletllvm_lib_release(FrogletValue *value);

/* ── Types ── */

enum {
    FLETLLVM_LIB_NUMBER = 0, FLETLLVM_LIB_TEXT, FLETLLVM_LIB_BYTES, FLETLLVM_LIB_LIST, FLETLLVM_LIB_SET, FLETLLVM_LIB_MAP,
    FLETLLVM_LIB_RECORD, FLETLLVM_LIB_ENUM, FLETLLVM_LIB_VARIANT, FLETLLVM_LIB_OBJECT, FLETLLVM_LIB_FUNCTION
};

/* A type whose values are objects or cross as bytes: the generated wrappers hold one for each. */
typedef struct FletLlvmLibType {
    uint8_t shape;
    /* Of a number, its FLETLLVM_LIB_I64... */
    uint8_t scalar;
    bool nullable;
    /* Of a record or an enum, its number in the module; of an object, its handle type; of a function, whether it gives
     * something: its last part then. */
    int32_t index;
    /* An element, a key and a value, a record's fields, an enum's variants, a variant's payloads, a function's parameters. */
    int32_t count;
    const struct FletLlvmLibType *const *parts;
    /* The handle types an object may be of, its own first, then its subclasses', and the class of each in the module, or -1. */
    int32_t accepted_count;
    const uint32_t *accepted;
    const int32_t *classes;
} FletLlvmLibType;

/* ── Objects ──
 * A value the caller holds, with its own count of owners. Retained and released by any thread at any time, without
 * waiting: the last release only puts the object on a list, which the next call empties. */

/* An object parameter: one that `type` accepts, held by someone and of this life of the library; `out` gets the value,
 * owned. */
int32_t fletllvm_lib_handle_in(void *view, uint32_t magic, void *handle, const FletLlvmLibType *type, const char *refusal,
    FrogletValue *out);
/* Gives back what fletllvm_lib_handle_in read, before the rest of the call's values are released; null stays null. */
void fletllvm_lib_handle_back(uint32_t magic, const void *handle, FrogletValue *value);
/* An object result: the value (taken) in a new object, of the handle type of its own class when `type` accepts one; `result`
 * may be NULL (the value is released). */
int32_t fletllvm_lib_handle_out(void *view, uint32_t magic, FletLlvmModule *mod, const FletLlvmLibType *type, FrogletValue *owned,
    void **result);
void *fletllvm_lib_handle_retain(uint32_t magic, void *handle);
void fletllvm_lib_handle_release(uint32_t magic, void *handle);
/* The handle type of an object someone holds; -1 for anything else. */
int32_t fletllvm_lib_handle_type(uint32_t magic, const void *handle);
/* A number that two handles of one object share, while they are held: it is another object's afterwards. 0 for anything else. */
int64_t fletllvm_lib_handle_identity(uint32_t magic, const void *handle);

/* ── Values as bytes (c-abi.md, "Values as bytes") ── */

/* A value read from `bytes`, which hold it and nothing else. Whatever they are, a wrong one is a misuse, told after
 * `refusal`. Objects in them are lent. */
int32_t fletllvm_lib_unpack(void *view, uint32_t magic, FletLlvmModule *mod, const FletLlvmLibType *type, const char *bytes,
    size_t length, FrogletValue *out, const char *refusal);
/* A value (borrowed) written as bytes the caller frees as a string; `result` may be NULL. The caller owns the objects in
 * them. */
int32_t fletllvm_lib_pack(void *view, uint32_t magic, FletLlvmModule *mod, const FletLlvmLibType *type,
    const FrogletValue *value, FletLlvmLibText *result);

/* ── Functions given to the library ── */

/* A function parameter, as a function of the program that calls it. It is released when the program holds it no more; at once
 * when it cannot be given. */
int32_t fletllvm_lib_function_in(void *view, uint32_t magic, const FletLlvmLibFunction *given, const FletLlvmLibType *type,
    const char *refusal, FrogletValue *out);
/* Releases one that a call was given and never read. */
void fletllvm_lib_function_drop(const FletLlvmLibFunction *given);

/* ── Lists, sets, maps and enums, one part at a time ──
 * What the functions of the header for a C program run: the arguments are boxed, the first is what the program holds. An
 * index outside, a key that is not there, another variant's payload fail as in Froglet. */

void fletllvm_lib_list_new(FletLlvmModule *mod, const FrogletValue *args, FrogletValue *ret, FrogletStatus *status);
void fletllvm_lib_list_count(FletLlvmModule *mod, const FrogletValue *args, FrogletValue *ret, FrogletStatus *status);
void fletllvm_lib_list_get(FletLlvmModule *mod, const FrogletValue *args, FrogletValue *ret, FrogletStatus *status);
void fletllvm_lib_list_set(FletLlvmModule *mod, const FrogletValue *args, FrogletValue *ret, FrogletStatus *status);
void fletllvm_lib_list_add(FletLlvmModule *mod, const FrogletValue *args, FrogletValue *ret, FrogletStatus *status);
void fletllvm_lib_set_new(FletLlvmModule *mod, const FrogletValue *args, FrogletValue *ret, FrogletStatus *status);
void fletllvm_lib_set_count(FletLlvmModule *mod, const FrogletValue *args, FrogletValue *ret, FrogletStatus *status);
void fletllvm_lib_set_at(FletLlvmModule *mod, const FrogletValue *args, FrogletValue *ret, FrogletStatus *status);
void fletllvm_lib_set_has(FletLlvmModule *mod, const FrogletValue *args, FrogletValue *ret, FrogletStatus *status);
void fletllvm_lib_set_add(FletLlvmModule *mod, const FrogletValue *args, FrogletValue *ret, FrogletStatus *status);
void fletllvm_lib_map_new(FletLlvmModule *mod, const FrogletValue *args, FrogletValue *ret, FrogletStatus *status);
void fletllvm_lib_map_count(FletLlvmModule *mod, const FrogletValue *args, FrogletValue *ret, FrogletStatus *status);
void fletllvm_lib_map_key_at(FletLlvmModule *mod, const FrogletValue *args, FrogletValue *ret, FrogletStatus *status);
void fletllvm_lib_map_value_at(FletLlvmModule *mod, const FrogletValue *args, FrogletValue *ret, FrogletStatus *status);
void fletllvm_lib_map_has(FletLlvmModule *mod, const FrogletValue *args, FrogletValue *ret, FrogletStatus *status);
void fletllvm_lib_map_get(FletLlvmModule *mod, const FrogletValue *args, FrogletValue *ret, FrogletStatus *status);
void fletllvm_lib_map_set(FletLlvmModule *mod, const FrogletValue *args, FrogletValue *ret, FrogletStatus *status);
/* Which variant of the enum numbered `enumeration`, and the payload `at` of `variant`. */
void fletllvm_lib_variant_of(FletLlvmModule *mod, int32_t enumeration, const FrogletValue *args, FrogletValue *ret,
    FrogletStatus *status);
void fletllvm_lib_payload_of(FletLlvmModule *mod, int32_t enumeration, int32_t variant, int32_t at, const FrogletValue *args,
    FrogletValue *ret, FrogletStatus *status);

#ifdef FLETLLVM_PAGE
/* ── A page library (c-abi.md, "Pages"): the host's function, and what it calls ── */

#ifndef FROGLET_DOM_TYPES
#define FROGLET_DOM_TYPES 1
typedef struct FrogletDomCall {
    uint32_t op;
    uint32_t reserved;
    int64_t node;
    int64_t other;
    int64_t number;
    const char *text;
    size_t text_length;
    const char *text2;
    size_t text2_length;
} FrogletDomCall;
typedef struct FrogletDomResult {
    int32_t status;
    int32_t has_text;
    int64_t value;
    const char *text;
    size_t text_length;
    const int64_t *nodes;
    size_t node_count;
} FrogletDomResult;
typedef void (*FrogletDomHostFn)(void *context, const FrogletDomCall *call, FrogletDomResult *result);
#endif

/* The page's host, for the calls that follow; NULL: none. */
int32_t fletllvm_lib_dom_attach(uint32_t magic, void *runtime, FrogletDomHostFn host, void *context);
/* The listener the host was handed as `listener`, called with the event `event` (0: a timer's, without one). */
int32_t fletllvm_lib_dom_dispatch(uint32_t magic, void *runtime, int64_t listener, int64_t event);
/* An onMessage listener, called with a channel and a payload. */
int32_t fletllvm_lib_dom_message(uint32_t magic, void *runtime, int64_t listener, const char *channel,
    size_t channel_length, const char *payload, size_t payload_length);
/* A listener the host names no more: its function is released. */
int32_t fletllvm_lib_dom_forget(uint32_t magic, void *runtime, int64_t listener);
#endif

#ifdef __cplusplus
}
#endif

#endif /* FLETLLVM_LIB_H */
