/*
 * fletllvm-lib.h — the boundary of a C library that the Froglet-written frog builds with `frog build --lib`
 * (Tools/FrogCliSelfHost/src/Cli/LibEmitter.flet) through the LLVM backend.
 *
 * The contract is the public one, Docs/froglet/c-abi.md, which the C backend keeps with froglet-rt-lib.h and
 * FletCLibrary.cs: every call returns a status, an error is read from the runtime as a code and a UTF-8 message,
 * a caller creates and destroys the runtime, strings cross as UTF-8 bytes and a length, records of scalars by value,
 * enums without payloads as their index, everything else as a counted handle.
 *
 * In the LLVM backend every Froglet value is a boxed FrogletValue, and a compiled function has the shape
 * flet_fn_N(FletLlvmModule *, FletLlvmClosure *, FrogletValue *args, int32_t argc, FrogletValue *ret, FrogletStatus *).
 * The functions below are where a C value becomes a boxed one and back, written once: the generated wrappers
 * (<lib>_lib.c) only call them. They are defined in fletllvm-lib.c, the library's one runtime unit (this runtime,
 * fletllvm-full-rt.c and CCMEL's froglet-rt.c), whose symbols are made local once the library is linked: only the
 * functions of the public header stay visible, so two Froglet libraries in one process never share a pool.
 *
 * `magic` is the library's own number (a hash of its name): a runtime or a handle of another library is refused.
 * Every function taking `runtime` records the error of a refusal there and returns the status.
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

/* ── The runtime's life (c-abi.md, "The runtime") ── */

int32_t fletllvm_lib_runtime_create(uint32_t magic, void **runtime, const FrogletWorldConfig *config);
void fletllvm_lib_runtime_destroy(uint32_t magic, void *runtime);
const char *fletllvm_lib_error_code(uint32_t magic, const void *runtime);
const char *fletllvm_lib_error_message(uint32_t magic, const void *runtime);
void fletllvm_lib_string_free(FletLlvmLibText *text);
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

/* The start of a call: the runtime is this library's live one. NULL, with *outcome set, when it is not. */
FletLlvmModule *fletllvm_lib_enter(uint32_t magic, void *runtime, int32_t *outcome);
/* The end of every call that entered: what the call left is collected. Returns `outcome`. */
int32_t fletllvm_lib_leave(int32_t outcome);
/* The Froglet code failed: its code and message, copied into the runtime; FLETLLVM_LIB_FAILED. */
int32_t fletllvm_lib_failed(void *runtime, const FrogletStatus *status);
/* The caller broke the contract: FLETC1517 and `message`; FLETLLVM_LIB_MISUSE. */
int32_t fletllvm_lib_misuse(void *runtime, const char *message);

/* A String parameter: strict UTF-8 to an owned String; `refusal` is the message of a misuse. */
int32_t fletllvm_lib_text_in(void *runtime, const char *utf8, size_t length, FrogletValue *out, const char *refusal);
/* A String result (borrowed) to a <lib>_string the caller frees; `result` may be NULL. */
int32_t fletllvm_lib_text_out(void *runtime, const FrogletValue *value, FletLlvmLibText *result);
/* A scalar parameter. */
FrogletValue fletllvm_lib_scalar_in_i64(int64_t value);
FrogletValue fletllvm_lib_scalar_in_u64(uint64_t value);
FrogletValue fletllvm_lib_scalar_in_f64(double value);
FrogletValue fletllvm_lib_scalar_in_bool(bool value);
/* A scalar result (borrowed) to `result`, of the C type `kind` names; `result` may be NULL. A value out of the
 * type's range fails as on the virtual machine (FLET2005). */
int32_t fletllvm_lib_scalar_out(void *runtime, const FrogletValue *value, int32_t kind, void *result);
/* An enum without payloads: its index in, checked against its `count` variants, and out. */
int32_t fletllvm_lib_enum_in(void *runtime, FletLlvmModule *mod, int32_t enum_index, int32_t value, FrogletValue *out,
    const char *refusal);
int32_t fletllvm_lib_enum_out(void *runtime, FletLlvmModule *mod, int32_t enum_index, const FrogletValue *value,
    int32_t *result);
/* A record of scalars: made from its fields (taken, then released), and one field read back (owned). */
int32_t fletllvm_lib_record_in(void *runtime, FletLlvmModule *mod, int32_t record_index, FrogletValue *fields,
    int32_t count, FrogletValue *out);
int32_t fletllvm_lib_record_field(void *runtime, FletLlvmModule *mod, int32_t record_index, const FrogletValue *record,
    int32_t field, FrogletValue *out);
/* A handle parameter: one of `types`, live and of this runtime; `out` gets the value, owned. */
int32_t fletllvm_lib_handle_in(void *runtime, uint32_t magic, void *handle, const uint32_t *types, int32_t count,
    const char *refusal, FrogletValue *out);
/* A handle result: the value (taken) in a new handle of type `type`; `result` may be NULL (the value is released). */
int32_t fletllvm_lib_handle_out(void *runtime, uint32_t magic, uint32_t type, FrogletValue *owned, void **result);
void *fletllvm_lib_handle_retain(uint32_t magic, void *handle);
void fletllvm_lib_handle_release(uint32_t magic, void *handle);
/* A Result return: Ok replaces *value with its payload (owned); Err records FLETLLVM_LIB_ERR with the payload's code
 * and text. */
int32_t fletllvm_lib_result(void *runtime, FrogletValue *value);
/* Releases a value the wrapper owns. */
void fletllvm_lib_release(FrogletValue *value);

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
