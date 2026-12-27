/* The runtime's unit, and what the test asks of it. The descriptors of the variants belong to every thread of the library:
 * whole when its tables are read, and not written again. */
#include <stdint.h>
#include <stdlib.h>

/* The tracking case has a single idle host and no children. Its pointers
 * are all distinct, except for row.slots, which aliases the record's slots. */
static uintptr_t watched[4096];
static size_t used;
static void probe_free(void *ptr) {
    if (ptr != NULL) {
        for (size_t i = 0; i < used; ++i)
            if (watched[i] == (uintptr_t)ptr) {
                watched[i] = watched[--used];
                break;
            }
    }
    free(ptr);
}
#define free(ptr) probe_free(ptr)
#include "fletllvm-lib.c"
#undef free
#include "probe.h"

static FrogletRecordDef *probe_before;

static FletLlvmModule *probe_module(void) { return fletllvm_lib.module; }

static void track(const void *p) {
    if (!p)
        return;
    if (used == sizeof watched / sizeof *watched)
        exit(11);
    for (size_t i = 0; i < used; ++i)
        if (watched[i] == (uintptr_t)p)
            exit(12);
    watched[used++] = (uintptr_t)p;
}

int probe_track(void) {
    FletLlvmModule *mod = probe_module();
    int rows = 0, parts = 0;
    if (used)
        return 1;
    for (int32_t i = 0; i < mod->enum_count; ++i) {
        FletLlvmEnumDesc *e = &mod->enums[i];
        track(e->arities);
        for (int32_t v = 0; v < e->variant_count; ++v) {
            if (!e->variant_defs[v].field_count)
                continue;
            /* Also exercise the optional runtime type tables when omitted. */
            if (!e->types || !e->types[v])
                fletllvm_mod_set_enum_type(mod, i, v, 0, "Int");
            if (!e->types || !e->types[v])
                return 2;
            track(e->types[v]);
            ++parts;
        }
        track(e->types);
    }
    for (int32_t i = 0; i < mod->record_count; ++i) {
        FletLlvmRecordDesc *r = &mod->records[i];
        if (!strcmp(r->name, "Point")) {
            if (!r->slots)
                fletllvm_mod_set_record_row(mod, i, 2);
            if (!r->types)
                fletllvm_mod_set_record_type(mod, i, 0, "Int");
            if (!r->slots || r->slots != r->row.slots || !r->types)
                return 3;
            ++rows;
        }
        track(r->slots);
        track(r->types);
    }
    return !rows || parts < 6;
}

int probe_remaining(void) {
    if (used)
        fprintf(stderr, "%zu metadata allocations not returned\n", used);
    return used != 0;
}

int probe_unset(void) {
    FletLlvmModule *mod = probe_module();
    int unset = 0, checked = 0;
    static const struct { const char *name, *variant; int arity; } expected[] = {
        {"Step", "Idle", 0}, {"Step", "Moved", 1}, {"Step", "Named", 2},
        {"Step", "Failed", 1}, {"Step", "Loose", 1}, {"Wide", "None", 0}, {"Wide", "Row", 33},
        {"Sent", "Nothing", 0}, {"Sent", "Pair", 2}
    };
    size_t count = 0, at = 0;
    for (int32_t i = 0; i < mod->enum_count; i++)
        count += (size_t)mod->enums[i].variant_count;
    free(probe_before);
    probe_before = calloc(count + 1, sizeof *probe_before);
    for (int32_t i = 0; i < mod->enum_count; i++)
        for (int32_t v = 0; v < mod->enums[i].variant_count; v++) {
            FletLlvmEnumDesc *e = &mod->enums[i];
            int32_t arity = e->arities != NULL ? e->arities[v] : 0;
            for (size_t k = 0; k < sizeof expected / sizeof *expected; ++k)
                if (!strcmp(e->name, expected[k].name) && !strcmp(e->variant_names[v], expected[k].variant)) {
                    if (expected[k].arity != arity)
                        ++unset;
                    checked |= 1 << k;
                }
            memcpy(&probe_before[at++], &e->variant_defs[v], sizeof *probe_before);
            if (e->variant_defs[v].field_count == arity)
                continue;
            fprintf(stderr, "loaded: %s.%s holds %d parts, its descriptor says %d\n", e->name, e->variant_names[v], (int)arity,
                (int)e->variant_defs[v].field_count);
            unset++;
        }
    return unset + (checked != 511);
}

int probe_written(void) {
    FletLlvmModule *mod = probe_module();
    int written = 0;
    size_t at = 0;
    for (int32_t i = 0; i < mod->enum_count; i++)
        for (int32_t v = 0; v < mod->enums[i].variant_count; v++)
            if (memcmp(&probe_before[at++], &mod->enums[i].variant_defs[v], sizeof *probe_before) != 0) {
                fprintf(stderr, "written after the load: %s.%s\n", mod->enums[i].name, mod->enums[i].variant_names[v]);
                written++;
            }
    return written;
}

#ifndef FROGLET_RT_WORKERS
/* The library runs on the caller's thread here. */
int probe_refused(void) {
    FletLlvmModule *mod = probe_module();
    int wrong = 0;
    froglet_world_enter(fletllvm_lib.world);
    for (int32_t i = 0; i < mod->enum_count; i++)
        for (int32_t v = 0; v < mod->enums[i].variant_count; v++)
            for (int32_t given = 0; given < 4; given++) {
                int32_t arity = mod->enums[i].arities != NULL ? mod->enums[i].arities[v] : 0;
                if (arity > 3)
                    continue;
                FrogletValue parts[4] = { froglet_from_i64(1), froglet_from_i64(2), froglet_from_i64(3), froglet_from_i64(4) };
                FrogletValue made = froglet_null();
                FrogletStatus status = FROGLET_OK;
                fletllvm_make_enum(mod, i, v, parts, given, &made, &status);
                wrong += (status.code == NULL) != (given == arity);
                wrong += status.code != NULL && strcmp(status.code, "FLET2005") != 0;
                froglet_release(&made);
                status = FROGLET_OK;
                int64_t cell = fletllvm_new_variant(mod, i, v, given, &status);
                wrong += (status.code == NULL) != (given == arity) || (cell == 0) != (given != arity);
                wrong += status.code != NULL && strcmp(status.code, "FLET2005") != 0;
                if (cell != 0) {
                    FrogletRecord *record = (FrogletRecord *)(intptr_t)cell;
                    for (int32_t p = 0; p < given; p++)
                        froglet_record_set_part(record, p, froglet_null());
                    made = froglet_null();
                    made.kind = FROGLET_ENUM;
                    made.variant = (uint16_t)v;
                    made.payload.reference = record;
                    froglet_release(&made);
                }
            }
    return wrong;
}
#endif
