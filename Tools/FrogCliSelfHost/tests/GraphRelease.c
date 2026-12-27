/* A bounded step may leave a live, black candidate in the older part of
 * the queue. Its last owner can then disappear. Releasing the first field
 * can itself reach the threshold, while the parent still needs its storage. */
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include "fletllvm-lib.c"

void fletllvm_init_module(FletLlvmModule *module, FrogletStatus *status) { abort(); }
int32_t fletllvm_program_main(FletLlvmModule *module, FrogletStatus *status) { abort(); }

#define CHECK(expr) do { if (!(expr)) { fprintf(stderr, "%d: %s\n", __LINE__, #expr); exit(2); } } while (0)
static FrogletStatus status = FROGLET_OK;
static const FrogletRecordDef pair = {.name = "Pair", .field_count = 2, .cyclic = true, .number = 1234};
static const FrogletFunctionDef capture = {.name = "reader", .capture_count = 1};

static FrogletValue reader(FrogletCell *cell) {
    FrogletValue fn = froglet_closure_new(&capture, true, &status);
    CHECK(!froglet_failed(&status));
    froglet_closure_capture(fn, 0, cell);
    return fn;
}

static FrogletValue record(FrogletValue first, FrogletValue last) {
    FrogletValue v = froglet_record_new(&pair, &status);
    CHECK(!froglet_failed(&status));
    froglet_as_record(v)->fields[0] = froglet_retain(first);
    froglet_as_record(v)->fields[1] = froglet_retain(last);
    return v;
}

static FrogletValue container(const char *kind, FrogletValue child) {
    FrogletValue v = froglet_null();
    if (!strcmp(kind, "list")) {
        FrogletValue items[] = {child, child};
        fletllvm_create_list(items, 2, &v, &status);
    } else if (!strcmp(kind, "map")) {
        FrogletValue pairs[] = {froglet_from_i64(8), child, froglet_from_i64(19), child};
        fletllvm_create_map(pairs, 2, &v, &status);
    } else {
        CHECK(!strcmp(kind, "record") || !strcmp(kind, "tail"));
        v = record(child, child);
    }
    CHECK(!froglet_failed(&status) && (v.auxiliary & FROGLET_AUX_CYCLIC));
    return v;
}

int main(int argc, char **argv) {
    CHECK(argc == 3);
    int immediate = atoi(argv[2]);
    FrogletWorldConfig cfg = {.size = sizeof cfg, .gc_threshold = 4096};
    FrogletWorld *world = froglet_world_open(&cfg);
    CHECK(world);
    froglet_definitions[pair.number] = &pair;
    FrogletCell *n = froglet_cell_new(true, &status), *slot = froglet_cell_new(true, &status);
    CHECK(n && slot);
    FrogletValue child = reader(n), owner = reader(slot);
    FrogletValue box = container(argv[1], child);
    void *waiting = box.payload.reference;
    uint8_t kind = box.kind;
    if (!strcmp(argv[1], "tail")) {
        FrogletValue outer = record(froglet_null(), box);
        froglet_release(&box);
        froglet_move(&slot->as.value, outer);
    } else {
        froglet_cell_assign(slot, box);
        froglet_release(&box);
    }
    CHECK(world->roots.count == 1 && *froglet_count_of(waiting) == 1);
    CHECK(froglet_as_closure(child)->references == 3);
    /* Fill a full slice with live closures. The last one reaches the
     * waiting candidate via its variable. No collector state is forged. */
    FrogletValue other[FROGLET_GC_SLICE];
    for (size_t i = 0; i < FROGLET_GC_SLICE; ++i) {
        other[i] = i ? reader(n) : owner;
        FrogletValue copy = froglet_retain(other[i]);
        froglet_release(&copy);
    }
    CHECK(world->roots.count == 1 + FROGLET_GC_SLICE);
    CHECK(froglet_gc_step(1) == 1 && world->collections == 1);
    CHECK(froglet_node_cell(world->roots.items[0]) == waiting);
    CHECK(*froglet_count_of(waiting) == 1 && *froglet_state_of(waiting, kind) == FROGLET_BUFFERED);
    if (immediate) {
        cfg.gc_threshold = 2;
        froglet_world_configure(world, &cfg);
    }
    froglet_cell_assign(slot, froglet_from_i64(5));
    CHECK(froglet_as_closure(child)->references == 1);
    CHECK(world->collections == (immediate ? 2 : 1));
    CHECK(!world->candidates_dropped && !world->cycle_cells_freed);
    for (size_t i = 0; i < FROGLET_GC_SLICE; ++i)
        froglet_release(&other[i]);
    froglet_release(&child);
    froglet_cell_release(&slot);
    froglet_cell_release(&n);
    froglet_gc_collect();
    froglet_pool_drain();
    CHECK(!world->roots.count && !world->live_blocks && !world->bytes);
    CHECK(froglet_world_close(world, NULL, NULL) == 0);
    return 0;
}
