/* Full-language runtime bridge for FletLlvm (Tools/FletLlvm), built on top of Froglet/Native/froglet-rt.h.
 *
 * Every Froglet value crosses between LLVM IR and this runtime by pointer (FrogletValue *), so the ABI is
 * identical on Windows MSVC, Linux System V and macOS ARM64 with zero struct-by-value differences.
 *
 * All 82 bytecode opcodes (FROGLET_SPEC.md §15.9) are supported: scalars, strings, lists, maps, all standard
 * collections, records, enums, classes/inheritance/structs/methods, closures/upvalues/cells, references,
 * try/catch/throw, futures/async, type checks/casts, and the full standard library (including std.cli, std.env,
 * std.fs, std.process, std.math, std.json, std.toUtf8/fromUtf8, std.now, std.sleep).
 */
#ifndef FLETLLVM_FULL_RT_H
#define FLETLLVM_FULL_RT_H

#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>
#include "fletllvm-release.h"
#include "fletllvm-extern.h"
#ifndef FROGLET_SHORT_CELLS
#include "fletllvm-older.h"
#endif

#ifdef __cplusplus
extern "C" {
#endif

typedef struct FletLlvmModule FletLlvmModule;
typedef struct FletLlvmClosure FletLlvmClosure;
typedef struct FletLlvmCell FletLlvmCell;

/* Uniform calling convention for every LLVM-emitted Froglet function. */
typedef void (*FletLlvmFn)(
    FletLlvmModule *mod,
    FletLlvmClosure *env,
    FrogletValue *args,
    int32_t argc,
    FrogletValue *ret,
    FrogletStatus *status);

/* A function's direct entry (FullEmitter's directSymbolOf): called only by generated code, which knows its type. */
typedef void (*FletLlvmDirect)(void);

/* What a method call site remembers (fletllvm-full-rt.c); fletllvm_no_method before its first call. */
typedef struct FletLlvmMethodEntry FletLlvmMethodEntry;
extern const FletLlvmMethodEntry fletllvm_no_method;

/* ── Module metadata registration (called once by @fletllvm_init_module) ─────────────────────────────────── */

void fletllvm_mod_init(FletLlvmModule *mod,
    int32_t global_count, int32_t const_count, int32_t func_count,
    int32_t class_count, int32_t enum_count, int32_t record_count,
    int32_t native_count, FrogletStatus *status);

void fletllvm_mod_set_global_name(FletLlvmModule *mod, int32_t index, const char *name);
void fletllvm_mod_set_native(FletLlvmModule *mod, int32_t index, const char *name);
void fletllvm_mod_set_const_null(FletLlvmModule *mod, int32_t index);
void fletllvm_mod_set_const_bool(FletLlvmModule *mod, int32_t index, bool value);
void fletllvm_mod_set_const_i64(FletLlvmModule *mod, int32_t index, int64_t value);
void fletllvm_mod_set_const_f64(FletLlvmModule *mod, int32_t index, double value);
void fletllvm_mod_set_const_str(FletLlvmModule *mod, int32_t index, const char *utf8, int64_t byte_len, FrogletStatus *status);
void fletllvm_mod_set_const_length(FletLlvmModule *mod, int32_t index, double value, int32_t unit);
void fletllvm_mod_set_const_length_unit(FletLlvmModule *mod, int32_t index, int32_t unit);

void fletllvm_mod_set_func(FletLlvmModule *mod, int32_t index, FletLlvmFn fn, const char *name,
    int32_t param_count, int32_t capture_count, const char *return_type);
void fletllvm_mod_set_direct(FletLlvmModule *mod, int32_t index, FletLlvmDirect direct);
void fletllvm_mod_set_func_param(FletLlvmModule *mod, int32_t func_index, int32_t param_index,
    const char *name, const char *type_name, bool is_ref);

void fletllvm_mod_set_class(FletLlvmModule *mod, int32_t index, int32_t id, const char *name,
    int32_t base_id, bool is_struct, bool is_error,
    int32_t field_count, int32_t method_count, int32_t assignable_count);
void fletllvm_mod_set_class_field(FletLlvmModule *mod, int32_t class_index, int32_t field_index,
    const char *name, const char *type_name, bool is_readonly, int32_t default_const_kind,
    int64_t default_i64, double default_f64, const char *default_str, int64_t default_str_len, FrogletStatus *status);
void fletllvm_mod_set_class_method(FletLlvmModule *mod, int32_t class_index, int32_t method_index,
    const char *name, int32_t function_id, int32_t param_count);
void fletllvm_mod_set_class_assignable(FletLlvmModule *mod, int32_t class_index, int32_t idx, const char *name);

void fletllvm_mod_set_enum(FletLlvmModule *mod, int32_t index, int32_t id, const char *name, int32_t variant_count);
void fletllvm_mod_set_enum_variant(FletLlvmModule *mod, int32_t enum_index, int32_t variant_index, const char *name);

void fletllvm_mod_set_record(FletLlvmModule *mod, int32_t index, int32_t id, const char *name, int32_t field_count);
void fletllvm_mod_set_record_key(FletLlvmModule *mod, int32_t index, const char *key);
void fletllvm_mod_set_record_field(FletLlvmModule *mod, int32_t record_index, int32_t field_index,
    const char *name, const char *type_name);

/* ── Value lifecycle & globals/constants ─────────────────────────────────────────────────────────────────── */

void fletllvm_val_init_null(FrogletValue *slot);
void fletllvm_val_release(FrogletValue *slot);
void fletllvm_val_assign(FrogletValue *dst, const FrogletValue *src);
void fletllvm_val_move(FrogletValue *dst, FrogletValue *src);
void fletllvm_val_copy(FletLlvmModule *mod, const FrogletValue *src, FrogletValue *dst, FrogletStatus *status);
/* The slow halves of the reference counting the generated code inlines (FullEmitter's emitValueHelpers). */
void fletllvm_release_parts(void *cell, uint8_t kind, uint8_t auxiliary);

void fletllvm_load_const(FletLlvmModule *mod, int32_t index, FrogletValue *dst);
void fletllvm_load_global(FletLlvmModule *mod, int32_t slot, FrogletValue *dst);
void fletllvm_store_global(FletLlvmModule *mod, int32_t slot, const FrogletValue *src);

/* ── Arithmetic, comparison, boolean ─────────────────────────────────────────────────────────────────────── */

uint64_t fletllvm_text_join(uint64_t a, uint64_t b, FrogletTextBuffer *into, FrogletStatus *status);
uint64_t fletllvm_text_append(uint64_t a, uint64_t b, int64_t spare, FrogletTextBuffer *into, FrogletStatus *status);
uint64_t fletllvm_text_join_int(uint64_t a, int64_t value, FrogletTextBuffer *into, FrogletStatus *status);
uint64_t fletllvm_text_append_int(uint64_t a, int64_t value, int64_t spare, FrogletTextBuffer *into, FrogletStatus *status);
void fletllvm_op_add(const FrogletValue *a, const FrogletValue *b, FrogletValue *out, FrogletStatus *status);
void fletllvm_op_sub(const FrogletValue *a, const FrogletValue *b, FrogletValue *out, FrogletStatus *status);
void fletllvm_op_mul(const FrogletValue *a, const FrogletValue *b, FrogletValue *out, FrogletStatus *status);
void fletllvm_op_div(const FrogletValue *a, const FrogletValue *b, FrogletValue *out, FrogletStatus *status);
void fletllvm_op_rem(const FrogletValue *a, const FrogletValue *b, FrogletValue *out, FrogletStatus *status);
void fletllvm_op_neg(const FrogletValue *a, FrogletValue *out, FrogletStatus *status);
void fletllvm_op_not(const FrogletValue *a, FrogletValue *out);
bool fletllvm_same(FletLlvmModule *mod, uint64_t payload_a, uint64_t tag_a, uint64_t payload_b, uint64_t tag_b);
bool fletllvm_same_or_fail(FletLlvmModule *mod, uint64_t payload_a, uint64_t tag_a, uint64_t payload_b, uint64_t tag_b, FrogletStatus *status);
void fletllvm_op_eq(FletLlvmModule *mod, const FrogletValue *a, const FrogletValue *b, FrogletValue *out);
void fletllvm_op_ne(FletLlvmModule *mod, const FrogletValue *a, const FrogletValue *b, FrogletValue *out);
void fletllvm_op_lt(const FrogletValue *a, const FrogletValue *b, FrogletValue *out, FrogletStatus *status);
void fletllvm_op_le(const FrogletValue *a, const FrogletValue *b, FrogletValue *out, FrogletStatus *status);
void fletllvm_op_gt(const FrogletValue *a, const FrogletValue *b, FrogletValue *out, FrogletStatus *status);
void fletllvm_op_ge(const FrogletValue *a, const FrogletValue *b, FrogletValue *out, FrogletStatus *status);
void fletllvm_op_to_bool(const FrogletValue *a, FrogletValue *out);
bool fletllvm_is_truthy(const FrogletValue *a);
bool fletllvm_truth(uint64_t payload, uint64_t tag);

/* ── Type checks, casts, throw/catch ─────────────────────────────────────────────────────────────────────── */

void fletllvm_check_type(FletLlvmModule *mod, FrogletValue *val, int32_t type_const_idx, FrogletStatus *status);
void fletllvm_type_is(FletLlvmModule *mod, const FrogletValue *val, int32_t type_const_idx, FrogletValue *out);
bool fletllvm_is_type(FletLlvmModule *mod, uint64_t payload, uint64_t tag, int32_t type_const_idx);
void fletllvm_cast_type(FletLlvmModule *mod, const FrogletValue *val, int32_t type_const_idx, FrogletValue *out, FrogletStatus *status);
/* `site`: the instruction that makes the Error, its number in the module (fletllvm-places.h). The three that take none are
 * those of the code an earlier frog wrote. */
void fletllvm_create_error(const FrogletValue *args, int32_t argc, FrogletValue *out, FrogletStatus *status);
void fletllvm_create_error_at(const FrogletValue *args, int32_t argc, int32_t site, FrogletValue *out, FrogletStatus *status);
void fletllvm_constant_error_at(FletLlvmModule *mod, int32_t code, int32_t message, int32_t site, FrogletValue *out, FrogletStatus *status);
void fletllvm_throw_constant_at(FletLlvmModule *mod, int32_t code, int32_t message, int32_t site, FrogletStatus *status);
void fletllvm_failed_at(const FrogletStatus *status, int32_t site);
void fletllvm_program_places(const char *places, const char *files);
void fletllvm_throw(const FrogletValue *val, FrogletStatus *status);
void fletllvm_rethrow(FrogletStatus *status);
void fletllvm_leave_catch(void);
bool fletllvm_catch(FletLlvmModule *mod, int32_t type, int32_t kept, FrogletStatus *status, FrogletValue *out);
void fletllvm_constant_error(FletLlvmModule *mod, int32_t code, int32_t message, FrogletValue *out, FrogletStatus *status);
void fletllvm_throw_constant(FletLlvmModule *mod, int32_t code, int32_t message, FrogletStatus *status);
void fletllvm_error_text(FletLlvmModule *mod, uint64_t payload, uint64_t tag, int32_t name, int32_t which, FrogletValue *out, FrogletStatus *status);

/* ── References (ref parameters & lvalues) ───────────────────────────────────────────────────────────────── */

void fletllvm_ref_local(FrogletValue *slot, FrogletValue *out, FrogletStatus *status);
void fletllvm_ref_global(FletLlvmModule *mod, int32_t slot, FrogletValue *out, FrogletStatus *status);
void fletllvm_ref_upvalue(FrogletCell *cell, FrogletValue *out, FrogletStatus *status);
void fletllvm_ref_field(FletLlvmModule *mod, const FrogletValue *obj, int32_t field_idx, int32_t class_id, FrogletValue *out, FrogletStatus *status);
void fletllvm_ref_index(const FrogletValue *container, const FrogletValue *index, FrogletValue *out, FrogletStatus *status);
void fletllvm_ref_load(FletLlvmModule *mod, const FrogletValue *ref_val, FrogletValue *out, FrogletStatus *status);
void fletllvm_ref_store(FletLlvmModule *mod, const FrogletValue *ref_val, const FrogletValue *val, FrogletStatus *status);

/* ── Closures & upvalue cells ────────────────────────────────────────────────────────────────────────────── */

void fletllvm_fresh_local_cell(FrogletValue *slot, FrogletStatus *status);
void fletllvm_fresh_global_cell(FletLlvmModule *mod, int32_t slot, FrogletStatus *status);
void fletllvm_load_cell(const FrogletValue *slot, FrogletValue *out);
void fletllvm_store_cell(FrogletValue *slot, const FrogletValue *val);
void fletllvm_make_closure(FletLlvmModule *mod, int32_t func_id, FletLlvmClosure *outer_env,
    FrogletValue *locals, const int32_t *cap_sources, const int32_t *cap_indexes, int32_t cap_count,
    FrogletValue *out, FrogletStatus *status);
void fletllvm_store_upvalue(FrogletCell *cell, const FrogletValue *val);
void fletllvm_call_value(FletLlvmModule *mod, const FrogletValue *callee,
    FrogletValue *args, int32_t argc, FrogletValue *ret, FrogletStatus *status);

/* ── Objects, records, enums ─────────────────────────────────────────────────────────────────────────────── */

void fletllvm_create_object(FletLlvmModule *mod, int32_t class_id, FrogletValue *out, FrogletStatus *status);
/* A new cell whose fields the caller writes at once, before anything else runs; 0 when it failed. */
int64_t fletllvm_new_object(FletLlvmModule *mod, int32_t class_id, FrogletStatus *status);
int64_t fletllvm_new_record(FletLlvmModule *mod, int32_t record_id, FrogletStatus *status);
int64_t fletllvm_new_variant(FletLlvmModule *mod, int32_t enum_id, int32_t variant_idx, int32_t payload_count, FrogletStatus *status);
void fletllvm_get_field(FletLlvmModule *mod, const FrogletValue *obj, int32_t field_idx, int32_t class_id, FrogletValue *out, FrogletStatus *status);
void fletllvm_set_field(FletLlvmModule *mod, const FrogletValue *obj, int32_t field_idx, int32_t class_id, const FrogletValue *val, bool initializing, FrogletStatus *status);
void fletllvm_call_method(FletLlvmModule *mod, const FrogletValue *receiver, int32_t name_const_idx,
    FrogletValue *args, int32_t argc, FrogletValue *ret, FrogletStatus *status);
FletLlvmDirect fletllvm_method_miss(FletLlvmModule *mod, uint64_t payload, uint64_t tag, int32_t name_idx, int32_t argc,
    const FletLlvmMethodEntry **site);

void fletllvm_make_enum(FletLlvmModule *mod, int32_t enum_id, int32_t variant_idx,
    const FrogletValue *payloads, int32_t payload_count, FrogletValue *out, FrogletStatus *status);
void fletllvm_is_enum_variant(const FrogletValue *val, int32_t enum_id, int32_t variant_idx, FrogletValue *out);
void fletllvm_get_enum_payload(const FrogletValue *val, int32_t index, FrogletValue *out, FrogletStatus *status);

void fletllvm_make_record(FletLlvmModule *mod, int32_t record_id,
    const FrogletValue *fields, int32_t field_count, FrogletValue *out, FrogletStatus *status);
void fletllvm_copy_record(FletLlvmModule *mod, const FrogletValue *rec, FrogletValue *out, FrogletStatus *status);
void fletllvm_get_record_field(FletLlvmModule *mod, const FrogletValue *rec, int32_t field_idx, int32_t record_id, FrogletValue *out, FrogletStatus *status);
void fletllvm_update_record_field(FletLlvmModule *mod, const FrogletValue *rec, int32_t field_idx, int32_t record_id, const FrogletValue *val, FrogletValue *out, FrogletStatus *status);

/* ── Lists, maps, collections, indexing, slicing, iteration ──────────────────────────────────────────────── */

void fletllvm_create_list(const FrogletValue *items, int32_t count, FrogletValue *out, FrogletStatus *status);
void fletllvm_create_map(const FrogletValue *pairs, int32_t pair_count, FrogletValue *out, FrogletStatus *status);
void fletllvm_create_collection(int32_t kind_tag, FrogletValue *out, FrogletStatus *status);
void fletllvm_create_typed(int32_t kind_tag, int32_t form, FrogletValue *out, FrogletStatus *status);
void fletllvm_create_collection_from(int32_t kind_tag, const FrogletValue *source, FrogletValue *out, FrogletStatus *status);
void fletllvm_list_get(const FrogletValue *container, const FrogletValue *index, FrogletValue *out, FrogletStatus *status);
void fletllvm_list_set(const FrogletValue *container, const FrogletValue *index, const FrogletValue *val, FrogletStatus *status);
void fletllvm_list_item(const FrogletValue *container, const FrogletValue *index, const FrogletValue *version, FrogletValue *out, FrogletStatus *status);
void fletllvm_list_add(FletLlvmModule *mod, const FrogletValue *receiver, int32_t name_const_idx,
    FrogletValue *args, int32_t argc, FrogletValue *out, FrogletStatus *status);
void fletllvm_get_index(const FrogletValue *container, const FrogletValue *index, FrogletValue *out, FrogletStatus *status);
void fletllvm_set_index(const FrogletValue *container, const FrogletValue *index, const FrogletValue *val, FrogletStatus *status);
void fletllvm_slice_list(const FrogletValue *container, const FrogletValue *start, const FrogletValue *end, const FrogletValue *step, FrogletValue *out, FrogletStatus *status);
void fletllvm_iter_version(const FrogletValue *container, FrogletValue *out, FrogletStatus *status);
void fletllvm_iter_count(const FrogletValue *container, const FrogletValue *version, FrogletValue *out, FrogletStatus *status);
void fletllvm_iter_item(const FrogletValue *container, const FrogletValue *index, const FrogletValue *version, FrogletValue *out, FrogletStatus *status);
void fletllvm_iter_value(const FrogletValue *container, const FrogletValue *index, const FrogletValue *version, FrogletValue *out, FrogletStatus *status);
void fletllvm_fail_element(uint64_t list, uint64_t tag, int64_t index, int32_t writes, FrogletStatus *status);
void fletllvm_fail_item(uint64_t list, uint64_t tag, int64_t index, int64_t version, FrogletStatus *status);
void fletllvm_fail_place(uint64_t collection, uint64_t tag, uint64_t key, uint64_t key_tag, FrogletStatus *status);
void fletllvm_fail_key(uint64_t key, uint64_t tag, FrogletStatus *status);
void fletllvm_fail_key_plain(uint64_t key, uint64_t tag, FrogletStatus *status);
void fletllvm_check_range_step(const FrogletValue *step, FrogletStatus *status);

/* ── Natives, properties, native methods, futures ────────────────────────────────────────────────────────── */

void fletllvm_call_native(FletLlvmModule *mod, int32_t native_idx,
    const FrogletValue *args, int32_t argc, FrogletValue *out, FrogletStatus *status);
/* A function of a native library, by its descriptor in the program's extern file. */
void fletllvm_call_extern(FletLlvmModule *mod, FletLlvmExtern *function,
    const FrogletValue *args, int32_t argc, FrogletValue *out, FrogletStatus *status);
void fletllvm_get_native_prop(FletLlvmModule *mod, const FrogletValue *receiver, int32_t name_const_idx,
    FrogletValue *out, FrogletStatus *status);
/* What a String, a Map or a number is asked most, called with the words of its operands: a String is its cell, a Map's
 * key its two words. Each does what fletllvm_call_native_method, fletllvm_get_index or fletllvm_call_native does; a
 * new String is given as its cell, and one that fails gives 0. */
bool fletllvm_text_has(uint64_t text, uint64_t part);
bool fletllvm_text_has_start(uint64_t text, uint64_t part);
bool fletllvm_text_has_end(uint64_t text, uint64_t part);
int64_t fletllvm_text_find(uint64_t text, uint64_t part, int64_t from);
int64_t fletllvm_text_unit(uint64_t text, int64_t at, FrogletStatus *status);
int64_t fletllvm_text_part(uint64_t text, int64_t from, int64_t count, FrogletTextBuffer *into, FrogletStatus *status);
int64_t fletllvm_text_rest(uint64_t text, int64_t from, FrogletTextBuffer *into, FrogletStatus *status);
int64_t fletllvm_text_trim(uint64_t text, FrogletTextBuffer *into, FrogletStatus *status);
int64_t fletllvm_text_cased(uint64_t text, int32_t upper, FrogletTextBuffer *into, FrogletStatus *status);
int64_t fletllvm_text_replaced(uint64_t text, uint64_t search, uint64_t replacement, FrogletTextBuffer *into, FrogletStatus *status);
int64_t fletllvm_text_at(uint64_t text, int64_t at, FrogletStatus *status);
int64_t fletllvm_text_padded(uint64_t text, int64_t width, uint64_t fill, int32_t at_start, FrogletStatus *status);
int64_t fletllvm_text_repeated(uint64_t text, int64_t count, FrogletStatus *status);
int64_t fletllvm_text_fixed(double value, int64_t digits, FrogletStatus *status);
int64_t fletllvm_text_of_int(int64_t value, FrogletTextBuffer *into, FrogletStatus *status);
int64_t fletllvm_text_of_real(double value, FrogletStatus *status);
int64_t fletllvm_text_of_bool(int64_t value, FrogletStatus *status);
int64_t fletllvm_int_of_real(double value, FrogletStatus *status);
/* Where the map keeps the key's value, of a key that runs none of the program's code; for get, a null when it has no
 * such key. */
const FrogletValue *fletllvm_map_get(uint64_t map, uint64_t payload, uint64_t tag);
const FrogletValue *fletllvm_map_at(uint64_t map, uint64_t payload, uint64_t tag, FrogletStatus *status);
bool fletllvm_map_has(uint64_t map, uint64_t payload, uint64_t tag);
void fletllvm_fail_pop(FrogletStatus *status);
void fletllvm_fail_index(FrogletStatus *status);
double fletllvm_math_sin(double x);
double fletllvm_math_cos(double x);
double fletllvm_math_tan(double x);
double fletllvm_math_exp(double x);
double fletllvm_math_log(double x);
double fletllvm_math_log10(double x);
double fletllvm_math_floor(double x);
double fletllvm_math_ceil(double x);
double fletllvm_math_round(double x);
double fletllvm_math_atan2(double x, double y);
double fletllvm_math_pow(double x, double y);
double fletllvm_math_hypot(double x, double y);
/* A List whose elements are never part of a cycle (Kinds.flet): the collector does not look at it. */
void fletllvm_create_plain_list(const FrogletValue *items, int32_t count, FrogletValue *out, FrogletStatus *status);
void fletllvm_call_native_method(FletLlvmModule *mod, const FrogletValue *receiver, int32_t name_const_idx,
    FrogletValue *args, int32_t argc, FrogletValue *out, FrogletStatus *status);
void fletllvm_append_children(const FrogletValue *parent, const FrogletValue *child, FrogletStatus *status);

void fletllvm_future_create(FrogletValue *out, FrogletStatus *status);
void fletllvm_future_complete(const FrogletValue *future, const FrogletValue *val, FrogletStatus *status);
void fletllvm_future_completed(const FrogletValue *val, int32_t is_err, FrogletValue *out, FrogletStatus *status);
void fletllvm_future_waits(const FrogletValue *future, const FrogletValue *what, int32_t how, FrogletValue *out, FrogletStatus *status);
void fletllvm_future_then(FletLlvmModule *mod, const FrogletValue *future, const FrogletValue *cb, FrogletStatus *status);
void fletllvm_future_await(FletLlvmModule *mod, const FrogletValue *future, const FrogletValue *cb, const FrogletValue *task, FrogletStatus *status);

/* ── Program entry points emitted by FullEmitter.flet ────────────────────────────────────────────────────── */

/* Last: the numbers of the module's classes, records and enums, in that order (NULL: none), and the cells of the enum
 * values that hold nothing. */
#if defined(FROGLET_SHORT_CELLS)
/* By another name, so that code written for the other header does not link with this runtime. */
#define fletllvm_mod_types fletllvm_mod_numbered_types
#endif
void fletllvm_mod_types(FletLlvmModule *mod, const int32_t *orders, FrogletStatus *status);
void fletllvm_mod_places(FletLlvmModule *mod, const uint32_t *tags, int32_t total, FrogletStatus *status);
void fletllvm_init_module(FletLlvmModule *mod, FrogletStatus *status);
int32_t fletllvm_program_main(FletLlvmModule *mod, FrogletStatus *status);
void fletllvm_entry_gave(FrogletValue *given, FrogletStatus *status);
int32_t fletllvm_entry_code(void);
void fletllvm_on_uncaught(void (*handlers)(FletLlvmModule *mod, FrogletStatus *status));
int32_t fletllvm_uncaught(FrogletStatus *status, FrogletValue *out);
void fletllvm_uncaught_end(FrogletStatus *status, FrogletValue *error);
int64_t fletllvm_chosen_entry(int64_t count);
void fletllvm_program_grants(const char *text, int64_t length, FrogletStatus *status);
FletLlvmModule *fletllvm_module_alloc(void);

#ifdef __cplusplus
}
#endif

#endif /* FLETLLVM_FULL_RT_H */
