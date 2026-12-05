/*
 * froglet-rt-lib.h — the boundary of a Froglet library built by `frog build --lib`: the runtime a caller creates,
 * the error a call leaves behind, opaque handles, and strings crossing as UTF-8.
 *
 * It is part of CCMEL, the native runtime, but only a library's own translation unit includes it, after the
 * generated unit and before froglet-rt.c; the compiler writes the public header and the exported functions around
 * it (FletCLibrary.cs). Nothing here is visible from outside the library: the unit is compiled with
 * FROGLET_RT_PRIVATE, so every function below is static, and the public names are the generated wrappers'.
 *
 * The contract it keeps is the one Docs/froglet/c-abi.md states: every exported call returns a status, an error is
 * read from the runtime as a code and a UTF-8 message, nothing a caller passes is trusted (a null pointer, a handle
 * of another type, a released handle, bytes that are not UTF-8 are all FROGLET_LIB_MISUSE, never undefined
 * behaviour the library could have detected), and when the runtime is destroyed no cell is left alive.
 */

#ifndef FROGLET_RT_LIB_H
#define FROGLET_RT_LIB_H

#include "froglet-rt.h"

/* How a call ended; the public header names the same values <LIB>_OK, <LIB>_ERR, <LIB>_FAILED, <LIB>_MISUSE. */
#define FROGLET_LIB_OK 0
/* The function returned Result.Err: the error is the Err payload. */
#define FROGLET_LIB_ERR 1
/* The Froglet code failed: a `throw`, or a runtime error such as an overflow or running out of memory. */
#define FROGLET_LIB_FAILED 2
/* The caller broke the contract: a null pointer, a wrong or released handle, bytes that are not UTF-8. */
#define FROGLET_LIB_MISUSE 3

/* The code of every FROGLET_LIB_MISUSE (FLETC1517 in the diagnostic catalog). */
#define FROGLET_LIB_MISUSE_CODE "FLETC1517"

/* A handle that has been freed: a release of it again, or a use, is caught while the memory is still there. */
#define FROGLET_LIB_DEAD 0xDEADF00Du

typedef struct FrogletLibHandle FrogletLibHandle;

/*
 * The runtime: the library's one live set of globals, and the error the last call left. A runtime is single
 * threaded, as CCMEL is: its counts are not atomic and its pools are not locked, so a caller uses it from one
 * thread at a time.
 */
typedef struct FrogletLibRuntime {
    uint32_t magic;
    /* False when the module's top-level code failed: the runtime holds that error, and refuses every call. */
    bool started;
    /* The last error's code, "" after a call that succeeded. Codes are short: FLET2003, or a program's own. */
    char code[64];
    /* The last error's message as NUL-terminated UTF-8, owned; NULL means "". */
    char *message;
    /* The handles alive, so that destroying the runtime releases what they hold. */
    FrogletLibHandle *handles;
    /* The runtime's world (froglet-rt-mem.h): its heap, counters and limits, closed with the runtime. */
    FrogletWorld *world;
} FrogletLibRuntime;

/*
 * An opaque handle: a Froglet value the caller holds, with its own count. `type` is the index of its Froglet type in
 * the library's table of handle types, which is what a function checks a handle it is given against.
 */
struct FrogletLibHandle {
    uint32_t magic;
    uint32_t type;
    int64_t references;
    FrogletValue value;
    /* NULL once the runtime that made it is destroyed: the value is gone, the handle only waits for its release. */
    FrogletLibRuntime *runtime;
    FrogletLibHandle *previous;
    FrogletLibHandle *next;
};

/* The library's runtime while one exists: its globals are this translation unit's, so there is one at a time. */
FROGLET_MAYBE_UNUSED FROGLET_UNIT_STATE FrogletLibRuntime *froglet_lib_current;

/* ---- errors -------------------------------------------------------------------------------------------- */

static inline void froglet_lib_clear(FrogletLibRuntime *runtime) {
    runtime->code[0] = '\0';
    free(runtime->message);
    runtime->message = NULL;
}

/* Records an error and returns `result`. A message that cannot be copied leaves the code alone, never a crash. */
static inline int32_t froglet_lib_error(FrogletLibRuntime *runtime, int32_t result, const char *code,
        const char *message, size_t length) {
    froglet_lib_clear(runtime);
    size_t code_length = code == NULL ? 0 : strlen(code);
    if (code_length >= sizeof runtime->code)
        code_length = sizeof runtime->code - 1;
    if (code_length > 0)
        memcpy(runtime->code, code, code_length);
    runtime->code[code_length] = '\0';
    if (message != NULL) {
        char *copy = (char *)malloc(length + 1);
        if (copy != NULL) {
            if (length > 0)
                memcpy(copy, message, length);
            copy[length] = '\0';
            runtime->message = copy;
        }
    }
    return result;
}

static inline int32_t froglet_lib_misuse(FrogletLibRuntime *runtime, const char *message) {
    return froglet_lib_error(runtime, FROGLET_LIB_MISUSE, FROGLET_LIB_MISUSE_CODE, message, strlen(message));
}

/* A failure the Froglet code reported through its status: a throw, or a runtime error. */
static inline int32_t froglet_lib_failed(FrogletLibRuntime *runtime, const FrogletStatus *status) {
    const char *message = status->message != NULL ? status->message : "";
    return froglet_lib_error(runtime, FROGLET_LIB_FAILED, status->code, message, strlen(message));
}

static inline const char *froglet_lib_code(const FrogletLibRuntime *runtime) {
    return runtime == NULL ? FROGLET_LIB_MISUSE_CODE : runtime->code;
}

static inline const char *froglet_lib_message(const FrogletLibRuntime *runtime) {
    if (runtime == NULL)
        return "The runtime is NULL.";
    return runtime->message != NULL ? runtime->message : "";
}

/*
 * The start of every exported call: a runtime that is the library's own and has started. What it refuses cannot be
 * recorded anywhere when the runtime itself is the problem, so the status alone says so then.
 */
static inline int32_t froglet_lib_enter(FrogletLibRuntime *runtime, uint32_t magic) {
    if (runtime == NULL || runtime->magic != magic || runtime != froglet_lib_current)
        return FROGLET_LIB_MISUSE;
    if (!runtime->started)
        return FROGLET_LIB_MISUSE;
    froglet_lib_clear(runtime);
    froglet_world_enter(runtime->world);
#ifdef FROGLET_FUEL
    /* Each exported call is a tick, as each root invocation of the IL tier resets its budget. */
    froglet_fuel_begin_tick();
#endif
    return FROGLET_LIB_OK;
}

/*
 * What an entry point does when it returns, after every exported call: the cycles the call left are collected, the
 * caught-error stack is reset, and error-class instances kept for the failure the call reported are let go. The
 * error itself has been copied into the runtime by then, so nothing it names is freed under the caller.
 */
static inline void froglet_lib_leave(void) {
    froglet_caught_count = 0;
    if (froglet_error_objects != NULL || froglet_error_objects_retired != NULL)
        froglet_error_objects_release();
    if (froglet_cycle_root_count != 0)
        froglet_gc_at_return();
    /* The pressure event, if the call crossed the mark; the host's handler runs here, between calls. */
    froglet_world_safe_point();
#ifdef FROGLET_FUEL
    froglet_fuel_end_tick();
#endif
}

/* ---- strings ------------------------------------------------------------------------------------------- */

/*
 * A String from `length` bytes of UTF-8, which need not end in a NUL and may contain one. Strict: an overlong form,
 * a surrogate, a code point above U+10FFFF or a truncated sequence is not UTF-8, and the call is refused rather
 * than given replacement characters the caller never wrote. The String is canonical, one byte a unit while every
 * unit fits, as every String the runtime builds is.
 *
 * Returns FROGLET_LIB_OK with `*out` owned, FROGLET_LIB_MISUSE for bytes that are not UTF-8 (or NULL with a length),
 * FROGLET_LIB_FAILED with `status` set when the String cannot be allocated.
 */
static inline int32_t froglet_lib_text_from_utf8(const char *utf8, size_t length, FrogletValue *out,
        FrogletStatus *status) {
    *out = froglet_null();
    if (length == 0) {
        *out = froglet_text_empty();
        return FROGLET_LIB_OK;
    }
    if (utf8 == NULL)
        return FROGLET_LIB_MISUSE;
    const uint8_t *bytes = (const uint8_t *)utf8;
    int64_t units = 0;
    int wide = 0;
    for (int pass = 0; pass < 2; pass++) {
        FrogletString *text = NULL;
        if (pass == 1) {
            text = froglet_text_allocate(units, wide, status);
            if (text == NULL)
                return FROGLET_LIB_FAILED;
        }
        int64_t unit = 0;
        size_t index = 0;
        while (index < length) {
            uint32_t lead = bytes[index];
            uint32_t point;
            size_t size;
            if (lead < 0x80u) {
                point = lead;
                size = 1;
            } else if (lead >= 0xC2u && lead <= 0xDFu) {
                point = lead & 0x1Fu;
                size = 2;
            } else if (lead >= 0xE0u && lead <= 0xEFu) {
                point = lead & 0x0Fu;
                size = 3;
            } else if (lead >= 0xF0u && lead <= 0xF4u) {
                point = lead & 0x07u;
                size = 4;
            } else {
                return FROGLET_LIB_MISUSE;
            }
            if (size > length - index)
                return FROGLET_LIB_MISUSE;
            for (size_t next = 1; next < size; next++) {
                uint32_t continuation = bytes[index + next];
                if ((continuation & 0xC0u) != 0x80u)
                    return FROGLET_LIB_MISUSE;
                point = (point << 6) | (continuation & 0x3Fu);
            }
            /* Overlong forms, surrogates and points past Unicode's end are not UTF-8. */
            if ((size == 3 && point < 0x800u) || (size == 4 && (point < 0x10000u || point > 0x10FFFFu)) ||
                    (point >= 0xD800u && point <= 0xDFFFu))
                return FROGLET_LIB_MISUSE;
            index += size;
            if (pass == 0) {
                units += point >= 0x10000u ? 2 : 1;
                if (point > 0xFFu)
                    wide = 1;
                if (units > FROGLET_TEXT_MAX_LENGTH) {
                    froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A Froglet string would exceed the longest string.");
                    return FROGLET_LIB_FAILED;
                }
                continue;
            }
            if (point >= 0x10000u) {
                point -= 0x10000u;
                froglet_text_wide_units(text)[unit++] = (uint16_t)(0xD800u + (point >> 10));
                froglet_text_wide_units(text)[unit++] = (uint16_t)(0xDC00u + (point & 0x3FFu));
            } else if (wide) {
                froglet_text_wide_units(text)[unit++] = (uint16_t)point;
            } else {
                froglet_text_bytes(text)[unit++] = (uint8_t)point;
            }
        }
        if (pass == 1) {
            text->length = units;
            *out = froglet_from_text(text);
        }
    }
    return FROGLET_LIB_OK;
}

/*
 * A String as `malloc`ed UTF-8 with a NUL after its `*length` bytes, encoded as .NET encodes one and as `print`
 * writes it: a lone surrogate becomes U+FFFD. Returns NULL when out of memory.
 */
static inline char *froglet_lib_text_to_utf8(FrogletValue value, size_t *length) {
    const FrogletString *text = froglet_as_text(value);
    size_t bytes = 0;
    for (int pass = 0; pass < 2; pass++) {
        uint8_t *out = NULL;
        if (pass == 1) {
            out = (uint8_t *)malloc(bytes + 1);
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
            uint8_t encoded[4];
            size_t size;
            if (point < 0x80u) {
                encoded[0] = (uint8_t)point;
                size = 1;
            } else if (point < 0x800u) {
                encoded[0] = (uint8_t)(0xC0u | (point >> 6));
                encoded[1] = (uint8_t)(0x80u | (point & 0x3Fu));
                size = 2;
            } else if (point < 0x10000u) {
                encoded[0] = (uint8_t)(0xE0u | (point >> 12));
                encoded[1] = (uint8_t)(0x80u | ((point >> 6) & 0x3Fu));
                encoded[2] = (uint8_t)(0x80u | (point & 0x3Fu));
                size = 3;
            } else {
                encoded[0] = (uint8_t)(0xF0u | (point >> 18));
                encoded[1] = (uint8_t)(0x80u | ((point >> 12) & 0x3Fu));
                encoded[2] = (uint8_t)(0x80u | ((point >> 6) & 0x3Fu));
                encoded[3] = (uint8_t)(0x80u | (point & 0x3Fu));
                size = 4;
            }
            if (pass == 1)
                memcpy(out + at, encoded, size);
            at += size;
        }
        if (pass == 0) {
            bytes = at;
            continue;
        }
        out[at] = '\0';
        *length = at;
        return (char *)out;
    }
    return NULL;
}

/*
 * The text of an Err payload or a thrown value, as `str` gives it — a String's own text, an Error's message — copied
 * into the runtime as the error message. `code` is the Error's code, or "" for any other payload.
 */
static inline int32_t froglet_lib_error_value(FrogletLibRuntime *runtime, int32_t result, const char *code,
        FrogletValue payload) {
    FrogletStatus status = FROGLET_OK;
    FrogletValue text = payload.kind == FROGLET_STRING ? froglet_retain(payload)
        : froglet_text_display_value(payload, &status);
    if (status.code != NULL) {
        froglet_release(&text);
        return froglet_lib_failed(runtime, &status);
    }
    size_t length = 0;
    char *utf8 = froglet_lib_text_to_utf8(text, &length);
    froglet_release(&text);
    int32_t recorded = froglet_lib_error(runtime, result, code, utf8 != NULL ? utf8 : "", utf8 != NULL ? length : 0);
    free(utf8);
    return recorded;
}

/* A failure the library itself detects, with a literal message. */
static inline int32_t froglet_lib_fail_text(FrogletLibRuntime *runtime, const char *code, const char *message) {
    return froglet_lib_error(runtime, FROGLET_LIB_FAILED, code, message, strlen(message));
}

/*
 * A Result's Err: an Error payload gives its own code and message, as a catch clause would read them; any other
 * payload gives "" and its text.
 */
static inline int32_t froglet_lib_err(FrogletLibRuntime *runtime, FrogletValue payload) {
    if (payload.kind == FROGLET_ERROR || (payload.kind == FROGLET_OBJECT && froglet_is_error_value(payload))) {
        FrogletStatus status = FROGLET_OK;
        froglet_error_value error = froglet_error_unbox(payload, &status);
        if (status.code == NULL && error.code != NULL) {
            const char *message = error.message != NULL ? error.message : "";
            return froglet_lib_error(runtime, FROGLET_LIB_ERR, error.code, message, strlen(message));
        }
    }
    return froglet_lib_error_value(runtime, FROGLET_LIB_ERR, "", payload);
}

/* ---- handles ------------------------------------------------------------------------------------------- */

/* A handle holding `owned`, whose count it takes; NULL, with the value released, when out of memory. */
static inline FrogletLibHandle *froglet_lib_handle_new(FrogletLibRuntime *runtime, uint32_t magic, uint32_t type,
        FrogletValue owned) {
    FrogletLibHandle *handle = (FrogletLibHandle *)malloc(sizeof(FrogletLibHandle));
    if (handle == NULL) {
        froglet_release(&owned);
        return NULL;
    }
    handle->magic = magic;
    handle->type = type;
    handle->references = 1;
    handle->value = owned;
    handle->runtime = runtime;
    handle->previous = NULL;
    handle->next = runtime->handles;
    if (runtime->handles != NULL)
        runtime->handles->previous = handle;
    runtime->handles = handle;
    return handle;
}

static inline FrogletLibHandle *froglet_lib_handle_retain(FrogletLibHandle *handle, uint32_t magic) {
    if (handle == NULL || handle->magic != magic)
        return NULL;
    handle->references++;
    return handle;
}

static inline void froglet_lib_handle_unlink(FrogletLibHandle *handle) {
    FrogletLibRuntime *runtime = handle->runtime;
    if (runtime == NULL)
        return;
    if (handle->previous != NULL)
        handle->previous->next = handle->next;
    else
        runtime->handles = handle->next;
    if (handle->next != NULL)
        handle->next->previous = handle->previous;
    handle->runtime = NULL;
    handle->previous = NULL;
    handle->next = NULL;
}

static inline void froglet_lib_handle_release(FrogletLibHandle *handle, uint32_t magic) {
    if (handle == NULL || handle->magic != magic)
        return;
    if (--handle->references > 0)
        return;
    bool alive = handle->runtime != NULL;
    froglet_lib_handle_unlink(handle);
    if (alive) {
        froglet_release(&handle->value);
        froglet_lib_leave();
    }
    handle->magic = FROGLET_LIB_DEAD;
    free(handle);
}

/*
 * Whether `handle` may be passed where a parameter expects one of `types`, its Froglet type or a subclass of it. The
 * refusal names the parameter and the type expected.
 */
static inline int32_t froglet_lib_handle_check(FrogletLibRuntime *runtime, const FrogletLibHandle *handle,
        uint32_t magic, const uint32_t *types, int32_t count, const char *refusal) {
    if (handle == NULL || handle->magic != magic)
        return froglet_lib_misuse(runtime, refusal);
    if (handle->runtime != runtime)
        return froglet_lib_misuse(runtime, "A handle was passed after the runtime that made it was destroyed.");
    for (int32_t index = 0; index < count; index++)
        if (handle->type == types[index])
            return FROGLET_LIB_OK;
    return froglet_lib_misuse(runtime, refusal);
}

/* ---- the runtime's life -------------------------------------------------------------------------------- */

static inline FrogletLibRuntime *froglet_lib_runtime_new(uint32_t magic) {
    FrogletLibRuntime *runtime = (FrogletLibRuntime *)calloc(1, sizeof(FrogletLibRuntime));
    if (runtime == NULL)
        return NULL;
    runtime->magic = magic;
    runtime->started = false;
    runtime->message = NULL;
    runtime->handles = NULL;
    runtime->world = NULL;
    return runtime;
}

/*
 * The end of a runtime: what its handles hold is released (the handles themselves wait for their release, which
 * then only frees them), then the globals, then the cycles and the error objects left, then the pool.
 */
static inline void froglet_lib_runtime_free(FrogletLibRuntime *runtime, void (*release_globals)(void)) {
    while (runtime->handles != NULL) {
        FrogletLibHandle *handle = runtime->handles;
        froglet_lib_handle_unlink(handle);
        froglet_release(&handle->value);
    }
    if (release_globals != NULL)
        release_globals();
    froglet_lib_leave();
    /* Twice: the first retires what the last call kept, the second frees what was retired. */
    froglet_error_objects_release();
    froglet_error_objects_release();
    froglet_mem_free(froglet_caught_errors);
    froglet_caught_errors = NULL;
    froglet_caught_capacity = 0;
    froglet_caught_count = 0;
    froglet_pool_drain();
    /* The world goes last: what is still alive in it now is a leak, reported with FROGLET_LEAK_REPORT set, and
     * with mimalloc its heap is given back whole. */
    if (runtime->world != NULL)
        froglet_world_close(runtime->world, NULL, NULL);
    runtime->world = NULL;
    froglet_lib_clear(runtime);
    runtime->magic = FROGLET_LIB_DEAD;
    if (froglet_lib_current == runtime)
        froglet_lib_current = NULL;
    free(runtime);
}

#endif
