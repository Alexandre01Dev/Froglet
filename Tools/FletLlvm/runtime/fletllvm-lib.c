/*
 * fletllvm-lib.c — the runtime unit of a C library built by the Froglet-written frog (frog build --lib): the LLVM
 * backend's runtime (fletllvm-full-rt.c), CCMEL (froglet-rt.c, private to this unit) and the library boundary
 * (froglet-rt-lib.h, the C backend's own), with the conversions fletllvm-lib.h declares.
 *
 * One translation unit, so that the boundary reaches the state the runtime keeps per unit: the caught-error stack,
 * the type and method caches, the Result definitions. Built once per toolchain and cached, with -fPIC and
 * -fvisibility=hidden; the library's link then makes every symbol but its public functions local.
 */
#if !defined(_WIN32) && !defined(__APPLE__) && !defined(_GNU_SOURCE)
#define _GNU_SOURCE 1
#endif
#define FROGLET_RT_PRIVATE 1
/* The header of 8 bytes that the code of FullEmitter reads and writes (froglet-rt.h). */
#ifndef FROGLET_SHORT_CELLS
#define FROGLET_SHORT_CELLS 1
#endif
#ifndef FLETLLVM_NO_MAIN
#define FLETLLVM_NO_MAIN 1
#endif

#include "fletllvm-full-rt.c"
#include "froglet-rt-lib.h"
#include "fletllvm-lib.h"

/* The module of the live runtime: one at a time, as the runtime is (c-abi.md, "One runtime at a time"). */
static FletLlvmModule *fletllvm_lib_mod = NULL;

#define FLETLLVM_LIB_HANDLE_MAGIC(magic) ((magic) ^ 0x484E444Cu)

/* The caught-error stack of the call that just ended: a failed call can leave entries a catch would have popped. */
static void fletllvm_lib_reset_caught(void) {
    for (int32_t i = 0; i < fletllvm_caught_count; i++)
        froglet_release(&fletllvm_caught[i]);
    fletllvm_caught_count = 0;
}

/* The globals, the constants and the class fields' default values: every cell the module holds. */
static void fletllvm_lib_release_globals(void) {
    FletLlvmModule *mod = fletllvm_lib_mod;
    fletllvm_lib_reset_caught();
    fletllvm_keep_thrown(froglet_null());
#ifdef FLETLLVM_PAGE
    froglet_dom_release();
#endif
    if (mod == NULL)
        return;
    fletllvm_free_made_errors(mod);
    for (int32_t i = 0; i < mod->global_count; i++)
        froglet_release(&mod->globals[i]);
    for (int32_t i = 0; i < mod->const_count; i++)
        froglet_release(&mod->consts[i]);
    for (int32_t i = 0; i < mod->class_count; i++)
        for (int32_t f = 0; f < mod->classes[i].field_count && mod->classes[i].fields != NULL; f++)
            froglet_release(&mod->classes[i].fields[f].default_value);
    free(fletllvm_caught);
    fletllvm_caught = NULL;
    fletllvm_caught_capacity = 0;
}

/* The module's tables, once its cells are released; and the caches that remember it by address. */
static void fletllvm_lib_free_module(void) {
    FletLlvmModule *mod = fletllvm_lib_mod;
    fletllvm_lib_mod = NULL;
    if (mod == NULL)
        return;
    if (mod->const_cstrs != NULL)
        for (int32_t i = 0; i < mod->const_count; i++)
            free(mod->const_cstrs[i]);
    free(mod->const_cstrs);
    free(mod->type_tests);
    for (int32_t i = 0; mod->funcs != NULL && i < mod->func_count; i++)
        free(mod->funcs[i].params);
    for (int32_t i = 0; mod->classes != NULL && i < mod->class_count; i++) {
        free(mod->classes[i].fields);
        free(mod->classes[i].methods);
        free((void *)mod->classes[i].assignable);
        free(mod->classes[i].ref_offsets);
    }
    for (int32_t i = 0; mod->enums != NULL && i < mod->enum_count; i++) {
        free((void *)mod->enums[i].variant_names);
        free(mod->enums[i].variant_defs);
    }
    for (int32_t i = 0; mod->records != NULL && i < mod->record_count; i++) {
        free((void *)mod->records[i].field_names);
        free((void *)mod->records[i].field_types);
    }
    free((void *)mod->global_names);
    free(mod->globals);
    free(mod->consts);
    free(mod->funcs);
    free(mod->classes);
    free(mod->enums);
    free(mod->records);
    free((void *)mod->natives);
    free(mod);
    memset(fletllvm_type_cache, 0, sizeof fletllvm_type_cache);
    memset(fletllvm_method_cache, 0, sizeof fletllvm_method_cache);
    fletllvm_active_mod = NULL;
    fletllvm_result_defs = NULL;
    fletllvm_result_def_count = 0;
}

/* ── The runtime's life ── */

int32_t fletllvm_lib_runtime_create(uint32_t magic, void **runtime, const FrogletWorldConfig *config) {
    if (runtime == NULL)
        return FROGLET_LIB_MISUSE;
    *runtime = NULL;
    FrogletLibRuntime *created = froglet_lib_runtime_new(magic);
    if (created == NULL)
        return FROGLET_LIB_FAILED;
    *runtime = created;
    if (froglet_lib_current != NULL)
        return froglet_lib_misuse(created, "A runtime of this library is alive already: destroy it first. "
            "The library's globals are its runtime's, so there is one runtime at a time.");
    froglet_lib_current = created;
    /* The world opens once the runtime is this library's one: opening makes it the current world. */
    created->world = froglet_world_open(config);
    if (created->world == NULL)
        return froglet_lib_fail_text(created, FROGLET_OUT_OF_MEMORY, "The runtime's world could not be opened.");
#ifdef FROGLET_FUEL
    froglet_fuel_begin_tick();
#endif
    FletLlvmModule *mod = fletllvm_module_alloc();
    if (mod == NULL)
        return froglet_lib_fail_text(created, FROGLET_OUT_OF_MEMORY, "The module could not be allocated.");
    fletllvm_lib_mod = mod;
    FrogletStatus status = FROGLET_OK;
    fletllvm_init_module(mod, &status);
    if (status.code == NULL) {
        fletllvm_bind_results(mod);
        fletllvm_mark_error_classes(mod);
        /* The module's top-level code: its globals' initialisers. No entry function is called. */
        fletllvm_program_main(mod, &status);
    }
    if (status.code == NULL)
        froglet_futures_settle(&status);
    if (status.code != NULL) {
        int32_t failed = froglet_lib_failed(created, &status);
        fletllvm_lib_leave(FROGLET_LIB_OK);
        return failed;
    }
    created->started = true;
    fletllvm_lib_leave(FROGLET_LIB_OK);
    return FROGLET_LIB_OK;
}

void fletllvm_lib_runtime_destroy(uint32_t magic, void *runtime) {
    FrogletLibRuntime *state = (FrogletLibRuntime *)runtime;
    if (state == NULL || state->magic != magic)
        return;
#ifdef FLETLLVM_PAGE
    /* A call of this runtime is waiting for the host's answer: it would come back to a runtime that is gone. */
    if (fletllvm_page_asking)
        return;
#endif
    if (state == froglet_lib_current) {
        froglet_lib_runtime_free(state, fletllvm_lib_release_globals);
        fletllvm_lib_free_module();
        return;
    }
    froglet_lib_clear(state);
    state->magic = FROGLET_LIB_DEAD;
    free(state);
}

const char *fletllvm_lib_error_code(uint32_t magic, const void *runtime) {
    const FrogletLibRuntime *state = (const FrogletLibRuntime *)runtime;
    return state != NULL && state->magic == magic ? froglet_lib_code(state) : FROGLET_LIB_MISUSE_CODE;
}

const char *fletllvm_lib_error_message(uint32_t magic, const void *runtime) {
    const FrogletLibRuntime *state = (const FrogletLibRuntime *)runtime;
    if (state == NULL || state->magic != magic)
        return "The runtime is NULL, or not one this library created.";
    if (!state->started && state->code[0] == '\0')
        return "The runtime did not start.";
    return froglet_lib_message(state);
}

void fletllvm_lib_string_free(FletLlvmLibText *text) {
    if (text == NULL)
        return;
    free(text->utf8);
    text->utf8 = NULL;
    text->length = 0;
}

int32_t fletllvm_lib_memory_stats(uint32_t magic, const void *runtime, FrogletMemoryStats *stats) {
    const FrogletLibRuntime *state = (const FrogletLibRuntime *)runtime;
    if (state == NULL || state->magic != magic || state->world == NULL || stats == NULL)
        return FROGLET_LIB_MISUSE;
    return froglet_world_stats(state->world, stats) ? FROGLET_LIB_OK : FROGLET_LIB_MISUSE;
}

int32_t fletllvm_lib_memory_configure(uint32_t magic, void *runtime, const FrogletWorldConfig *config) {
    FrogletLibRuntime *state = (FrogletLibRuntime *)runtime;
    if (state == NULL || state->magic != magic || state->world == NULL || config == NULL)
        return FROGLET_LIB_MISUSE;
    froglet_world_configure(state->world, config);
    return FROGLET_LIB_OK;
}

uint64_t fletllvm_lib_memory_collect(uint32_t magic, void *runtime, uint64_t budget_ns) {
    FrogletLibRuntime *state = (FrogletLibRuntime *)runtime;
    if (state == NULL || state->magic != magic || state->world == NULL || state != froglet_lib_current)
        return UINT64_MAX;
    FrogletWorld *previous = froglet_world_enter(state->world);
    uint64_t left;
    if (budget_ns == 0) {
        froglet_gc_collect();
        left = froglet_cycle_root_count;
    } else {
        left = froglet_gc_step(budget_ns);
    }
    froglet_world_safe_point();
    froglet_world_enter(previous);
    return left;
}

uint64_t fletllvm_lib_memory_trim(uint32_t magic, void *runtime, uint64_t max_bytes) {
    FrogletLibRuntime *state = (FrogletLibRuntime *)runtime;
    if (state == NULL || state->magic != magic || state->world == NULL || state != froglet_lib_current)
        return UINT64_MAX;
    return froglet_world_trim(state->world, max_bytes);
}

int32_t fletllvm_lib_memory_on_pressure(uint32_t magic, void *runtime,
        void (*handler)(void *context, uint64_t bytes, uint64_t quota), void *context) {
    FrogletLibRuntime *state = (FrogletLibRuntime *)runtime;
    if (state == NULL || state->magic != magic || state->world == NULL)
        return FROGLET_LIB_MISUSE;
    froglet_world_set_pressure_handler(state->world, handler, context);
    return FROGLET_LIB_OK;
}

uint64_t fletllvm_lib_live_cells(void) {
#ifdef FROGLET_TRACK_ALLOCATIONS
    return froglet_live_cells;
#else
    return 0;
#endif
}

/* ── One exported call ── */

FletLlvmModule *fletllvm_lib_enter(uint32_t magic, void *runtime, int32_t *outcome) {
#ifdef FLETLLVM_PAGE
    if (fletllvm_page_asking) {
        *outcome = FROGLET_LIB_MISUSE;
        return NULL;
    }
    froglet_dom_document_id = 0;
#endif
    *outcome = froglet_lib_enter((FrogletLibRuntime *)runtime, magic);
    if (*outcome != FROGLET_LIB_OK)
        return NULL;
    fletllvm_active_mod = fletllvm_lib_mod;
    return fletllvm_lib_mod;
}

int32_t fletllvm_lib_leave(int32_t outcome) {
    fletllvm_lib_reset_caught();
    froglet_lib_leave();
    return outcome;
}

int32_t fletllvm_lib_failed(void *runtime, const FrogletStatus *status) {
    return froglet_lib_failed((FrogletLibRuntime *)runtime, status);
}

int32_t fletllvm_lib_misuse(void *runtime, const char *message) {
    return froglet_lib_misuse((FrogletLibRuntime *)runtime, message);
}

int32_t fletllvm_lib_text_in(void *runtime, const char *utf8, size_t length, FrogletValue *out, const char *refusal) {
    FrogletStatus status = FROGLET_OK;
    switch (froglet_lib_text_from_utf8(utf8, length, out, &status)) {
    case FROGLET_LIB_OK:
        return FROGLET_LIB_OK;
    case FROGLET_LIB_MISUSE:
        return froglet_lib_misuse((FrogletLibRuntime *)runtime, refusal);
    default:
        return froglet_lib_failed((FrogletLibRuntime *)runtime, &status);
    }
}

int32_t fletllvm_lib_text_out(void *runtime, const FrogletValue *value, FletLlvmLibText *result) {
    if (value->kind != FROGLET_STRING)
        return froglet_lib_fail_text((FrogletLibRuntime *)runtime, FROGLET_KIND_MISMATCH,
            "The function's result is not a String.");
    if (result == NULL)
        return FROGLET_LIB_OK;
    size_t length = 0;
    char *utf8 = froglet_lib_text_to_utf8(*value, &length);
    if (utf8 == NULL)
        return froglet_lib_fail_text((FrogletLibRuntime *)runtime, FROGLET_OUT_OF_MEMORY,
            "The result could not be encoded as UTF-8.");
    result->utf8 = utf8;
    result->length = length;
    return FROGLET_LIB_OK;
}

FrogletValue fletllvm_lib_scalar_in_i64(int64_t value) { return froglet_from_i64(value); }
FrogletValue fletllvm_lib_scalar_in_u64(uint64_t value) { return froglet_from_i64((int64_t)value); }
FrogletValue fletllvm_lib_scalar_in_f64(double value) { return froglet_from_f64(value); }
FrogletValue fletllvm_lib_scalar_in_bool(bool value) { return froglet_from_bool(value); }

int32_t fletllvm_lib_scalar_out(void *runtime, const FrogletValue *value, int32_t kind, void *result) {
    FrogletLibRuntime *state = (FrogletLibRuntime *)runtime;
    FrogletStatus status = FROGLET_OK;
    if (kind == FLETLLVM_LIB_BOOL) {
        if (value->kind != FROGLET_BOOL)
            return froglet_lib_fail_text(state, FROGLET_KIND_MISMATCH, "The function's result is not a Bool.");
        if (result != NULL)
            *(bool *)result = froglet_as_bool(*value);
        return FROGLET_LIB_OK;
    }
    if (kind == FLETLLVM_LIB_F64 || kind == FLETLLVM_LIB_F32) {
        /* A Float may be an Integer the virtual machine never widened. */
        if (value->kind != FROGLET_FLOAT && value->kind != FROGLET_INTEGER)
            return froglet_lib_fail_text(state, FROGLET_KIND_MISMATCH, "The function's result is not a Float.");
        double number = value->kind == FROGLET_INTEGER ? (double)froglet_as_i64(*value) : froglet_as_f64(*value);
        if (kind == FLETLLVM_LIB_F32) {
            float narrow = froglet_narrow_f32(number, &status);
            if (status.code != NULL)
                return froglet_lib_failed(state, &status);
            if (result != NULL)
                *(float *)result = narrow;
        } else if (result != NULL) {
            *(double *)result = number;
        }
        return FROGLET_LIB_OK;
    }
    if (value->kind != FROGLET_INTEGER)
        return froglet_lib_fail_text(state, FROGLET_KIND_MISMATCH, "The function's result is not an integer.");
    int64_t whole = froglet_as_i64(*value);
    switch (kind) {
    case FLETLLVM_LIB_I64: if (result != NULL) *(int64_t *)result = whole; return FROGLET_LIB_OK;
    case FLETLLVM_LIB_U64: if (result != NULL) *(uint64_t *)result = (uint64_t)whole; return FROGLET_LIB_OK;
    default: break;
    }
#define FLETLLVM_LIB_NARROW(KIND, SUFFIX, TYPE) \
    case KIND: { TYPE narrow = froglet_narrow_##SUFFIX(whole, &status); \
        if (status.code != NULL) return froglet_lib_failed(state, &status); \
        if (result != NULL) *(TYPE *)result = narrow; return FROGLET_LIB_OK; }
    switch (kind) {
    FLETLLVM_LIB_NARROW(FLETLLVM_LIB_I8, i8, int8_t)
    FLETLLVM_LIB_NARROW(FLETLLVM_LIB_I16, i16, int16_t)
    FLETLLVM_LIB_NARROW(FLETLLVM_LIB_I32, i32, int32_t)
    FLETLLVM_LIB_NARROW(FLETLLVM_LIB_U8, u8, uint8_t)
    FLETLLVM_LIB_NARROW(FLETLLVM_LIB_U16, u16, uint16_t)
    FLETLLVM_LIB_NARROW(FLETLLVM_LIB_U32, u32, uint32_t)
    default: break;
    }
#undef FLETLLVM_LIB_NARROW
    return froglet_lib_fail_text(state, FROGLET_KIND_MISMATCH, "The function's result has no C type.");
}

int32_t fletllvm_lib_enum_in(void *runtime, FletLlvmModule *mod, int32_t enum_index, int32_t value, FrogletValue *out,
        const char *refusal) {
    if (enum_index < 0 || enum_index >= mod->enum_count)
        return froglet_lib_fail_text((FrogletLibRuntime *)runtime, FROGLET_KIND_MISMATCH, "Unknown enum.");
    if (value < 0 || value >= mod->enums[enum_index].variant_count)
        return froglet_lib_misuse((FrogletLibRuntime *)runtime, refusal);
    FrogletStatus status = FROGLET_OK;
    fletllvm_make_enum(mod, enum_index, value, NULL, 0, out, &status);
    return status.code != NULL ? froglet_lib_failed((FrogletLibRuntime *)runtime, &status) : FROGLET_LIB_OK;
}

int32_t fletllvm_lib_enum_out(void *runtime, FletLlvmModule *mod, int32_t enum_index, const FrogletValue *value,
        int32_t *result) {
    if (enum_index >= 0 && enum_index < mod->enum_count && value->kind == FROGLET_ENUM) {
        FletLlvmEnumDesc *e = &mod->enums[enum_index];
        const FrogletRecordDef *definition = froglet_definition_of(froglet_as_record(*value));
        if (e->variant_defs != NULL && definition >= e->variant_defs && definition < e->variant_defs + e->variant_count) {
            if (result != NULL)
                *result = (int32_t)(definition - e->variant_defs);
            return FROGLET_LIB_OK;
        }
    }
    return froglet_lib_fail_text((FrogletLibRuntime *)runtime, FROGLET_KIND_MISMATCH,
        "The function's result is not the enum it declares.");
}

int32_t fletllvm_lib_record_in(void *runtime, FletLlvmModule *mod, int32_t record_index, FrogletValue *fields,
        int32_t count, FrogletValue *out) {
    FrogletStatus status = FROGLET_OK;
    fletllvm_make_record(mod, record_index, fields, count, out, &status);
    for (int32_t i = 0; i < count; i++)
        froglet_release(&fields[i]);
    return status.code != NULL ? froglet_lib_failed((FrogletLibRuntime *)runtime, &status) : FROGLET_LIB_OK;
}

int32_t fletllvm_lib_record_field(void *runtime, FletLlvmModule *mod, int32_t record_index, const FrogletValue *record,
        int32_t field, FrogletValue *out) {
    if (record_index < 0 || record_index >= mod->record_count || record->kind != FROGLET_RECORD ||
            froglet_definition_of(froglet_as_record(*record)) != &mod->records[record_index].rt_def ||
            field < 0 || field >= froglet_definition_of(froglet_as_record(*record))->field_count)
        return froglet_lib_fail_text((FrogletLibRuntime *)runtime, FROGLET_KIND_MISMATCH,
            "The function's result is not the record it declares.");
    froglet_assign(out, froglet_record_part(froglet_as_record(*record), field));
    return FROGLET_LIB_OK;
}

int32_t fletllvm_lib_handle_in(void *runtime, uint32_t magic, void *handle, const uint32_t *types, int32_t count,
        const char *refusal, FrogletValue *out) {
    FrogletLibRuntime *state = (FrogletLibRuntime *)runtime;
    int32_t checked = froglet_lib_handle_check(state, (const FrogletLibHandle *)handle,
        FLETLLVM_LIB_HANDLE_MAGIC(magic), types, count, refusal);
    if (checked != FROGLET_LIB_OK)
        return checked;
    froglet_assign(out, ((FrogletLibHandle *)handle)->value);
    return FROGLET_LIB_OK;
}

int32_t fletllvm_lib_handle_out(void *runtime, uint32_t magic, uint32_t type, FrogletValue *owned, void **result) {
    if (result == NULL) {
        froglet_release(owned);
        return FROGLET_LIB_OK;
    }
    FrogletValue value = *owned;
    *owned = froglet_null();
    FrogletLibHandle *handle = froglet_lib_handle_new((FrogletLibRuntime *)runtime, FLETLLVM_LIB_HANDLE_MAGIC(magic),
        type, value);
    if (handle == NULL)
        return froglet_lib_fail_text((FrogletLibRuntime *)runtime, FROGLET_OUT_OF_MEMORY,
            "A handle could not be allocated.");
    *result = handle;
    return FROGLET_LIB_OK;
}

void *fletllvm_lib_handle_retain(uint32_t magic, void *handle) {
    return froglet_lib_handle_retain((FrogletLibHandle *)handle, FLETLLVM_LIB_HANDLE_MAGIC(magic));
}

void fletllvm_lib_handle_release(uint32_t magic, void *handle) {
    froglet_lib_handle_release((FrogletLibHandle *)handle, FLETLLVM_LIB_HANDLE_MAGIC(magic));
}

int32_t fletllvm_lib_result(void *runtime, FrogletValue *value) {
    FrogletLibRuntime *state = (FrogletLibRuntime *)runtime;
    if (value->kind == FROGLET_ENUM) {
        FrogletRecord *record = froglet_as_record(*value);
        const char *name = froglet_definition_of(record) != NULL ? froglet_definition_of(record)->name : NULL;
        FrogletValue payload = froglet_definition_of(record)->field_count > 0 ? froglet_record_part(record, 0) : froglet_null();
        if (name != NULL && strcmp(name, "Ok") == 0) {
            FrogletValue ok = froglet_retain(payload);
            froglet_release(value);
            *value = ok;
            return FROGLET_LIB_OK;
        }
        if (name != NULL && strcmp(name, "Err") == 0)
            return froglet_lib_err(state, payload);
    }
    return froglet_lib_fail_text(state, FROGLET_KIND_MISMATCH, "The function returned a value that is not a Result.");
}

void fletllvm_lib_release(FrogletValue *value) {
    froglet_release(value);
}

#ifdef FLETLLVM_PAGE
/* ── The four functions a page's host calls. Everything they are given is checked: it may be wrong ── */

int32_t fletllvm_lib_dom_attach(uint32_t magic, void *runtime, FrogletDomHostFn host, void *context) {
    int32_t outcome;
    if (fletllvm_lib_enter(magic, runtime, &outcome) == NULL)
        return outcome;
    froglet_dom_host = host;
    froglet_dom_context = host != NULL ? context : NULL;
    return fletllvm_lib_leave(FROGLET_LIB_OK);
}

static int32_t fletllvm_lib_no_listener(void *runtime) {
    return fletllvm_lib_leave(fletllvm_lib_misuse(runtime, "The listener is not one this runtime handed the host."));
}

int32_t fletllvm_lib_dom_dispatch(uint32_t magic, void *runtime, int64_t listener, int64_t event) {
    int32_t outcome;
    FrogletStatus status = FROGLET_OK;
    FletLlvmModule *mod = fletllvm_lib_enter(magic, runtime, &outcome);
    if (mod == NULL)
        return outcome;
    if (!froglet_dom_listener_held(listener))
        return fletllvm_lib_no_listener(runtime);
    FrogletValue argument = froglet_dom_handle(event, 3);
    fletllvm_page_run(mod, listener, &argument, event != 0 ? 1 : 0, &status);
    if (status.code != NULL)
        outcome = fletllvm_lib_failed(runtime, &status);
    return fletllvm_lib_leave(outcome);
}

int32_t fletllvm_lib_dom_message(uint32_t magic, void *runtime, int64_t listener, const char *channel,
        size_t channel_length, const char *payload, size_t payload_length) {
    int32_t outcome;
    FrogletStatus status = FROGLET_OK;
    FrogletValue given[2] = { froglet_null(), froglet_null() };
    FletLlvmModule *mod = fletllvm_lib_enter(magic, runtime, &outcome);
    if (mod == NULL)
        return outcome;
    if (!froglet_dom_listener_held(listener))
        return fletllvm_lib_no_listener(runtime);
    outcome = fletllvm_lib_text_in(runtime, channel, channel_length, &given[0],
        "The channel is not UTF-8 (or is NULL with a length).");
    if (outcome == FROGLET_LIB_OK)
        outcome = fletllvm_lib_text_in(runtime, payload, payload_length, &given[1],
            "The payload is not UTF-8 (or is NULL with a length).");
    if (outcome == FROGLET_LIB_OK) {
        fletllvm_page_run(mod, listener, given, 2, &status);
        if (status.code != NULL)
            outcome = fletllvm_lib_failed(runtime, &status);
    }
    froglet_release(&given[0]);
    froglet_release(&given[1]);
    return fletllvm_lib_leave(outcome);
}

int32_t fletllvm_lib_dom_forget(uint32_t magic, void *runtime, int64_t listener) {
    int32_t outcome;
    if (fletllvm_lib_enter(magic, runtime, &outcome) == NULL)
        return outcome;
    if (!froglet_dom_forget_listener(listener))
        return fletllvm_lib_no_listener(runtime);
    return fletllvm_lib_leave(FROGLET_LIB_OK);
}
#endif

/* CCMEL, private to this unit. */
#include "froglet-rt.c"
