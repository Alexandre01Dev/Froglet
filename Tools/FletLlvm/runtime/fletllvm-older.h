/* What a program written by an older frog calls, in the shape it calls it: that frog compiles this runtime without
 * FROGLET_SHORT_CELLS, and builds the next frog with it (Tools/FrogCliSelfHost/selfcompile.sh). Included twice by
 * fletllvm-full-rt: at the top of the .h, where the functions of today that such a program calls with other parameters take another
 * name, and at the end of the .c, where the older ones are. */
#ifndef FLETLLVM_OLDER_H
#define FLETLLVM_OLDER_H
#define fletllvm_text_join fletllvm_text_join_into
#define fletllvm_text_append fletllvm_text_append_into
#define fletllvm_text_part fletllvm_text_part_into
#define fletllvm_text_rest fletllvm_text_rest_into
#define fletllvm_text_trim fletllvm_text_trim_into
#define fletllvm_text_of_int fletllvm_text_of_int_into
#define fletllvm_store_upvalue fletllvm_store_captured
#define fletllvm_ref_upvalue fletllvm_ref_captured
#endif

#ifdef FLETLLVM_OLDER_BODIES
#undef fletllvm_text_join
#undef fletllvm_text_append
#undef fletllvm_text_part
#undef fletllvm_text_rest
#undef fletllvm_text_trim
#undef fletllvm_text_of_int
#undef fletllvm_store_upvalue
#undef fletllvm_ref_upvalue

uint64_t fletllvm_text_join(uint64_t a, uint64_t b, FrogletStatus *status) {
    return fletllvm_text_join_into(a, b, NULL, status);
}

uint64_t fletllvm_text_append(uint64_t a, uint64_t b, int64_t spare, FrogletStatus *status) {
    return fletllvm_text_append_into(a, b, spare, NULL, status);
}

int64_t fletllvm_text_part(uint64_t text, int64_t from, int64_t count, FrogletStatus *status) {
    return fletllvm_text_part_into(text, from, count, NULL, status);
}

int64_t fletllvm_text_rest(uint64_t text, int64_t from, FrogletStatus *status) {
    return fletllvm_text_rest_into(text, from, NULL, status);
}

int64_t fletllvm_text_trim(uint64_t text, FrogletStatus *status) {
    return fletllvm_text_trim_into(text, NULL, status);
}

int64_t fletllvm_text_of_int(int64_t value, FrogletStatus *status) {
    return fletllvm_text_of_int_into(value, NULL, status);
}

/* The cell of captured variable `index` of the closure `env`, or NULL. */
static FrogletCell *fletllvm_captured(FletLlvmClosure *env, int32_t index) {
    FrogletClosure *closure = (FrogletClosure *)env;
    return closure != NULL && index >= 0 && index < closure->definition->capture_count ? closure->captures[index] : NULL;
}

void fletllvm_load_upvalue(FletLlvmClosure *env, int32_t index, FrogletValue *out) {
    FrogletCell *cell = fletllvm_captured(env, index);
    if (cell != NULL)
        fletllvm_load_cell(&cell->as.value, out);
    else
        froglet_move(out, froglet_null());
}

void fletllvm_store_upvalue(FletLlvmClosure *env, int32_t index, const FrogletValue *val) {
    FrogletCell *cell = fletllvm_captured(env, index);
    if (cell != NULL)
        fletllvm_store_captured(cell, val);
}

void fletllvm_ref_upvalue(FletLlvmClosure *env, int32_t index, FrogletValue *out, FrogletStatus *status) {
    fletllvm_ref_captured(fletllvm_captured(env, index), out, status);
}

void fletllvm_catch_status(FletLlvmModule *mod, int32_t type, FrogletStatus *status, FrogletValue *out, bool *matched) {
    FrogletValue error = froglet_null();
    *matched = fletllvm_catch(mod, type, 1, status, &error);
    if (*matched)
        froglet_move(out, error);
}
#endif
