/* Exercise groups split across slices, including duplicate captures which
 * the current frontend normally merges. Compare each slice with the ordinary
 * implementation, and independently check the owners and the final balance. */
#include <stdio.h>
#include <stdlib.h>
#include <stdint.h>

#define CHECK(expr) do { if (!(expr)) { fprintf(stderr, "%d: %s\n", __LINE__, #expr); exit(2); } } while (0)
static uintptr_t watched;
static unsigned asks, deny, walks;
static void *resize(void *p, size_t n) {
    if (watched && (uintptr_t)p == watched) {
        ++asks;
        if (deny && asks == 1) return NULL;
        watched = 0;
    }
    return realloc(p, n);
}
#define realloc(p, n) resize((p), (n))
#define FROGLET_TRACE_COLLECTION_BEGIN(n) (++walks)
#define FROGLET_TRACE_COLLECTION_END() ((void)0)
#define FROGLET_GC_SLICE 4u
#include "fletllvm-lib.c"
#undef realloc

/* There is no guest module in this fixture. */
void fletllvm_init_module(FletLlvmModule *module, FrogletStatus *status) { abort(); }
int32_t fletllvm_program_main(FletLlvmModule *module, FrogletStatus *status) { abort(); }

static FrogletCell *fresh(bool dynamic) {
    FrogletStatus status = FROGLET_OK;
    FrogletCell *cell = froglet_cell_new(dynamic, &status);
    CHECK(cell && !froglet_failed(&status));
    return cell;
}

static FrogletValue closure(FrogletCell *x, FrogletCell *y, FrogletCell *number, FrogletCell *typed) {
    static FrogletFunctionDef definition = {.name = "group", .capture_count = 8};
    FrogletStatus status = FROGLET_OK;
    FrogletValue fn = froglet_closure_new(&definition, true, &status);
    CHECK(!froglet_failed(&status));
    FrogletCell *args[] = {x, number, x, typed, y, x, number, NULL};
    for (int i = 0; i < 8; ++i) froglet_closure_capture(fn, i, args[i]);
    return fn;
}

static void mutual(void) {
    FrogletCell *x = fresh(true), *y = fresh(true);
    FrogletValue a = closure(x, NULL, NULL, NULL), b = closure(y, NULL, NULL, NULL);
    froglet_cell_assign(x, b);
    froglet_cell_assign(y, a);
    froglet_release(&a);
    froglet_release(&b);
    froglet_cell_release(&x);
    froglet_cell_release(&y);
}

static void take_slice(FrogletWorld *world, size_t limit) {
    size_t before = world->roots.count;
#ifdef FLETLLVM_CAPTURES
    uint64_t freed = fletllvm_settle(world, limit);
#else
    uint64_t freed = froglet_collect_some(world, limit);
#endif
    watched = 0;
    CHECK(world->roots.count < before && world->roots.count == froglet_cycle_root_count);
    CHECK(!world->candidates_dropped && !world->spare.count && !world->garbage.count);
    CHECK(world->collections == walks);
    uint64_t digest = 1;
    for (size_t i = 0; i < world->roots.count; ++i) {
        FrogletNode root = world->roots.items[i];
        void *cell = froglet_node_cell(root);
        uint8_t type = froglet_node_type(root);
        uint8_t state = *froglet_state_of(cell, type);
        CHECK(!(state & ~(FROGLET_COLOR_MASK | FROGLET_BUFFERED)));
        CHECK((state & FROGLET_BUFFERED) && ((state & FROGLET_COLOR_MASK) == FROGLET_PURPLE ||
                                            (state & FROGLET_COLOR_MASK) == FROGLET_BLACK));
        digest = digest * 83u + type + 256u * state + 65536u * (uint64_t)*froglet_count_of(cell);
    }
    printf("%zu %llu %llu %llu %llu %llu %llu %llu %u\n", world->roots.count, (unsigned long long)freed,
           (unsigned long long)world->cycle_cells_freed, (unsigned long long)world->gc_last_walked,
           (unsigned long long)world->gc_bytes_after, (unsigned long long)world->live_blocks,
           (unsigned long long)world->bytes, (unsigned long long)digest, asks);
}

static void slice(FrogletWorld *world) { take_slice(world, FROGLET_GC_SLICE); }

/* Alternating external cells all hold one of three wide closures. A black
 * list precedes them. If the last cell holds a list instead, validation
 * must fail without leaving a mark on any previously checked closure. */
static void wide(int refuse, int mixed) {
    enum { WIDTH = 400, COUNT = 1536, WAYS = 3 };
    static const FrogletFunctionDef definition = {.name = "wide", .capture_count = WIDTH};
    FrogletWorldConfig cfg = {.size = sizeof cfg, .gc_threshold = 65536, .gc_idle_only = 1};
    FrogletWorld *world = froglet_world_open(&cfg);
    CHECK(world);
    walks = asks = 0;
    deny = refuse;
    FrogletStatus status = FROGLET_OK;
    FrogletValue list = froglet_list_new(&fletllvm_any_list_def, 17, &status);
    CHECK(!froglet_failed(&status));
    FrogletList *items = froglet_as_list(list);
    for (int i = 0; i < 17; ++i) ((FrogletValue *)items->items)[i] = froglet_from_i64(i);
    items->count = 17;
    FrogletValue copy = froglet_retain(list);
    froglet_release(&copy);
    froglet_release(&list);
    CHECK(world->roots.count == 1 && items->collector == FROGLET_BUFFERED);
    FrogletCell *parts[WIDTH], *holders[COUNT];
    FrogletValue action[WAYS];
    for (int i = 0; i < WIDTH; ++i) parts[i] = fresh(true);
    for (int i = 0; i < WAYS; ++i) {
        action[i] = froglet_closure_new(&definition, true, &status);
        CHECK(!froglet_failed(&status));
        for (int k = 0; k < WIDTH; ++k) froglet_closure_capture(action[i], k, parts[k]);
    }
    if (mixed) list = froglet_list_new(&fletllvm_any_list_def, 0, &status);
    CHECK(!froglet_failed(&status));
    for (int i = 0; i < COUNT; ++i) {
        FrogletCell *part = holders[i] = fresh(true);
        froglet_cell_assign(part, mixed && i == COUNT - 1 ? list : action[i % WAYS]);
        froglet_cell_retain(part);
        froglet_cell_release(&part);
    }
    CHECK(world->roots.count == COUNT + 1);
#ifdef FLETLLVM_CAPTURES
    CHECK(fletllvm_capture_slice(world->roots.items, world->roots.count) == !mixed);
    for (int i = 0; i < WAYS; ++i) CHECK(froglet_as_closure(action[i])->collector == 0);
#endif
    CHECK(world->roots.count - 256 > world->spare.capacity);
    watched = (uintptr_t)world->spare.items;
    take_slice(world, 256);
    CHECK(asks == 1 && world->roots.count == (refuse ? 0 : COUNT + 1 - 256));
    if (world->roots.count) take_slice(world, SIZE_MAX);
    for (int i = 0; i < WAYS; ++i) CHECK(froglet_as_closure(action[i])->collector == 0);
    for (int i = 0; i < WIDTH; ++i) CHECK(parts[i]->references == WAYS + 1);
    for (int i = 0; i < COUNT; ++i) froglet_cell_release(&holders[i]);
    for (int i = 0; i < WAYS; ++i) froglet_release(&action[i]);
    for (int i = 0; i < WIDTH; ++i) froglet_cell_release(&parts[i]);
    froglet_release(&list);
    if (world->roots.count) take_slice(world, SIZE_MAX);
#ifdef FLETLLVM_CAPTURES
    CHECK(walks == (unsigned)mixed);
#endif
    froglet_pool_drain();
    CHECK(!world->live_blocks && !world->bytes && !world->cycle_cells_freed);
    CHECK(!froglet_world_close(world, NULL, NULL));
}

static void run(int n, int order, int paired, int refuse) {
    FrogletWorldConfig cfg = {.size = sizeof cfg, .gc_threshold = 65536, .gc_idle_only = 1};
    FrogletWorld *world = froglet_world_open(&cfg);
    CHECK(world);
    asks = walks = 0;
    deny = refuse;
    if (paired) mutual();
    FrogletCell *number = fresh(true), *typed = fresh(false);
    froglet_cell_assign(number, froglet_from_i64(73));
    enum { MAX = 513 };
    FrogletCell *x[MAX], *y[MAX];
    FrogletValue f[MAX];
    for (int i = 0; i < n; ++i) {
        x[i] = fresh(true);
        y[i] = fresh(true);
        f[i] = closure(x[i], y[i], number, typed);
        froglet_cell_assign(x[i], f[i]);
        froglet_cell_assign(y[i], f[i]);
    }
    /* Two different external owners: one directly, one via the cell. */
    FrogletValue kept = froglet_retain(f[0]);
    FrogletCell *holder = x[n - 1];
    froglet_cell_retain(holder);
    froglet_cell_release(&number);
    froglet_cell_release(&typed);
    for (int step = 0; step < 3; ++step) {
        for (int k = 0; k < n; ++k) {
            int i = step == 1 ? n - k - 1 : k;
            switch ((step + order) % 3) {
                case 0: froglet_release(&f[i]); break;
                case 1: froglet_cell_release(&x[i]); break;
                case 2: froglet_cell_release(&y[i]); break;
            }
        }
    }
    /* Already dead, still buffered. No child may be read from it. */
    FrogletCell *last = fresh(true), *alias = last;
    froglet_cell_retain(last);
    froglet_cell_release(&last);
    froglet_cell_release(&alias);
    CHECK(world->roots.count == (size_t)(3 * n + 2 + paired * 4));
    bool growth = world->roots.count - FROGLET_GC_SLICE > world->spare.capacity;
    if (growth) watched = (uintptr_t)world->spare.items;
    while (world->roots.count) slice(world);
    CHECK(asks == (unsigned)growth);
    CHECK(world->cycle_cells_freed == (uint64_t)(3 * (n - 2) + paired * 4));
    CHECK(froglet_as_closure(kept)->references == 3 && holder->references == 4);
    FrogletCell *shared = froglet_as_closure(kept)->captures[1];
    CHECK(shared == froglet_as_closure(holder->as.value)->captures[6] && shared->references == 4);
    CHECK(froglet_as_i64(shared->as.value) == 73);
    froglet_release(&kept);
    while (world->roots.count) slice(world);
    CHECK(shared->references == 2 && holder->references == 4);
    froglet_cell_release(&holder);
    while (world->roots.count) slice(world);
    CHECK(world->cycle_cells_freed == (uint64_t)(3 * n + paired * 4 + 1));
#ifdef FLETLLVM_CAPTURES
    CHECK(walks == (unsigned)paired);
#else
    CHECK(walks > 0);
#endif
    froglet_pool_drain();
    CHECK(!world->live_blocks && !world->bytes);
    CHECK(!froglet_world_close(world, NULL, NULL));
}

int main(void) {
    for (int order = 0; order < 3; ++order)
        for (int paired = 0; paired <= 1; ++paired) {
            for (int n = 2; n <= 24; ++n) run(n, order, paired, 0);
            run(513, order, paired, 0);
            run(513, order, paired, 1);
        }
    for (int refuse = 0; refuse <= 1; ++refuse)
        for (int mixed = 0; mixed <= 1; ++mixed) wide(refuse, mixed);
    return 0;
}
