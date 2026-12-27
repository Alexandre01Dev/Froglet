/* Private library unit, after froglet-rt.c. Keep the candidate queue, its
 * order, thresholds and budgets. At the point a slice is due, each counted
 * edge out of a closure must end in a scalar cell, or in a cell that holds
 * this same closure. No closure of the slice then owns another one, so the
 * owners of each can be counted by itself, in any order. This property must
 * hold for the entire slice before changing anything: a captured variable
 * may have been reassigned, even between two calls of the same closure. */
#if defined(FLETLLVM_FLAT_LISTS) || defined(FLETLLVM_PAGE) || !defined(FROGLET_RT_PRIVATE)
#error "Capture batches require a private library with the native candidate queue"
#endif

/* For the library's scheduling debt only. Public counters still record
 * every candidate and only actual collections. */
static FROGLET_RT_TLS uint64_t fletllvm_capture_batches;

static inline bool fletllvm_scalar_cell(const FrogletCell *cell) {
    return !cell->dynamic || !froglet_is_reference(cell->as.value);
}

static inline FrogletClosure *fletllvm_cell_closure(const FrogletCell *cell) {
    if (!cell->dynamic)
        return NULL;
    FrogletValue value = cell->as.value;
    return value.kind == FROGLET_FUNCTION && (value.auxiliary & FROGLET_AUX_CYCLIC) ?
        value.payload.reference : NULL;
}

static bool fletllvm_direct(const FrogletClosure *fn) {
    for (int32_t k = 0; k < fn->definition->capture_count; ++k) {
        const FrogletCell *cell = fn->captures[k];
        if (cell && !fletllvm_scalar_cell(cell) && fletllvm_cell_closure(cell) != fn)
            return false;
    }
    return true;
}

static inline FrogletClosure *fletllvm_root_closure(void *cell, uint8_t type) {
    return type == FROGLET_FUNCTION ? cell :
        type == FROGLET_CAPTURE_CELL ? fletllvm_cell_closure(cell) : NULL;
}

/* Alternating external cells may all hold the same wide closures. Validate
 * each wide closure once. No user code or allocation may run with a mark
 * set, and only purple roots have values which are safe to inspect. */
#define FLETLLVM_CHECKED 8u
_Static_assert(!(FLETLLVM_CHECKED & (FROGLET_BUFFERED | FROGLET_COLOR_MASK)), "capture mark overlaps collector bits");
static bool fletllvm_capture_slice(const FrogletNode *items, size_t count) {
    const FrogletClosure *last = NULL;
    size_t marked = 0, i = 0;
    for (; i < count; ++i) {
        void *cell = froglet_node_cell(items[i]);
        uint8_t type = froglet_node_type(items[i]);
        uint8_t state = *froglet_state_of(cell, type);
        int32_t refs = *froglet_count_of(cell);
        if (!(state & FROGLET_BUFFERED) || refs < 0)
            break;
        /* Black roots have already released their children or have been
         * settled by an earlier slice. Neither case starts a walk. */
        if ((state & FROGLET_COLOR_MASK) == FROGLET_BLACK)
            continue;
        if ((state & FROGLET_COLOR_MASK) != FROGLET_PURPLE || !refs)
            break;
        if (type == FROGLET_CAPTURE_CELL && fletllvm_scalar_cell(cell))
            continue;
        FrogletClosure *fn = fletllvm_root_closure(cell, type);
        if (!fn)
            break;
        if (fn != last && !(fn->collector & FLETLLVM_CHECKED)) {
            if (!fletllvm_direct(fn))
                break;
            if (fn->definition->capture_count > 8) {
                fn->collector |= FLETLLVM_CHECKED;
                ++marked;
            }
        }
        last = fn;
    }
    for (size_t k = 0; marked && k < i; ++k) {
        void *cell = froglet_node_cell(items[k]);
        uint8_t type = froglet_node_type(items[k]);
        if (froglet_color(cell, type) != FROGLET_PURPLE)
            continue;
        FrogletClosure *fn = fletllvm_root_closure(cell, type);
        if (fn && (fn->collector & FLETLLVM_CHECKED)) {
            fn->collector &= (uint8_t)~FLETLLVM_CHECKED;
            --marked;
        }
    }
    return i == count;
}

/* A color the collector does not use, only within one batch. */
#define FLETLLVM_DEAD 2u

static inline bool fletllvm_mark(void *cell, uint8_t type, uint8_t from, uint8_t to) {
    if (froglet_color(cell, type) != from)
        return false;
    froglet_set_color(cell, type, to);
    return true;
}

/* A closure and the cells that hold it, counted as one: each count they have,
 * less the ones they give each other, is an owner from outside. None left:
 * nothing can read or write them again. Only then are counts lowered. Each
 * dead cell stays in the captures of one dead closure, which returns it. */
static bool fletllvm_unowned(FrogletClosure *fn, size_t *waiting) {
    int64_t owners = fn->references;
    for (int32_t k = 0; k < fn->definition->capture_count; ++k) {
        FrogletCell *cell = fn->captures[k];
        if (!cell || !cell->dynamic)
            continue;
        bool first = fletllvm_mark(cell, FROGLET_CAPTURE_CELL, FROGLET_GRAY, FROGLET_BLACK);
        /* Subtract one captured edge per occurrence. Each distinct
         * self cell contributes its count less its one edge back to fn. */
        if (fletllvm_cell_closure(cell) == fn)
            owners += (first ? cell->references - 1 : 0) - 1;
    }
    froglet_set_color(fn, FROGLET_FUNCTION, FROGLET_BLACK);
    if (owners)
        return false;
    froglet_set_color(fn, FROGLET_FUNCTION, FLETLLVM_DEAD);
    *waiting += (fn->collector & FROGLET_BUFFERED) != 0;
    for (int32_t k = 0; k < fn->definition->capture_count; ++k) {
        FrogletCell *cell = fn->captures[k];
        if (!cell || !cell->dynamic)
            continue;
        if (fletllvm_cell_closure(cell) == fn ? !fletllvm_mark(cell, FROGLET_CAPTURE_CELL, FROGLET_BLACK, FLETLLVM_DEAD) :
                --cell->references != 0)
            fn->captures[k] = NULL;
        else {
            froglet_set_color(cell, FROGLET_CAPTURE_CELL, FLETLLVM_DEAD);
            *waiting += (cell->collector & FROGLET_BUFFERED) != 0;
        }
    }
    return true;
}

static uint64_t fletllvm_settle(FrogletWorld *world, size_t limit) {
    if (!world || world->collecting || world->releasing || !world->roots.count)
        return 0;
    FrogletNodes roots = world->roots;
    size_t first = limit < roots.count ? roots.count - limit : 0;
    if (fletllvm_collection_requested || !fletllvm_capture_slice(roots.items + first, roots.count - first))
        return fletllvm_original_collect(world, limit);
    /* The only request to the system, and the one the original makes. When it
     * is refused the original takes the whole queue. Never ask twice: another
     * answer would choose another slice. */
    if (!froglet_nodes_reserve(world, &world->spare, first)) {
        if (!fletllvm_capture_slice(roots.items, first))
            return fletllvm_original_collect(world, SIZE_MAX);
        first = 0;
    }

    world->collecting = true;
    world->roots = world->spare;
    world->roots.count = first;
    if (first)
        memcpy(world->roots.items, roots.items, first * sizeof(FrogletNode));
    world->spare = (FrogletNodes){0};
    froglet_cycle_root_count = first;

    /* Zero counts return storage at once: children have gone already. Gray
     * is a temporary mark for counting distinct cells for the next threshold:
     * captures can be shared, or buffered in either part of this slice. */
    size_t live = 0, dead = 0, waiting = 0;
    uint64_t freed = 0, seen = 0;
    for (size_t i = first; i < roots.count; ++i) {
        FrogletNode root = roots.items[i];
        void *cell = froglet_node_cell(root);
        uint8_t type = froglet_node_type(root);
        uint8_t *state = froglet_state_of(cell, type);
        *state &= (uint8_t)~FROGLET_BUFFERED;
        uint8_t color = *state & FROGLET_COLOR_MASK;
        if (color == FROGLET_BLACK && !*froglet_count_of(cell)) {
            froglet_free_cell(cell, type);
            ++freed;
        }
        if (color != FROGLET_PURPLE)
            continue;
        roots.items[live++] = root;
        froglet_set_color(cell, type, FROGLET_GRAY);
        ++seen;
        FrogletClosure *fn = type == FROGLET_FUNCTION ? cell : fletllvm_cell_closure(cell);
        if (!fn || (fn != cell && froglet_color(fn, FROGLET_FUNCTION) == FROGLET_GRAY))
            continue;
        if (fn != cell) {
            froglet_set_color(fn, FROGLET_FUNCTION, FROGLET_GRAY);
            ++seen;
        }
        for (int32_t k = 0; k < fn->definition->capture_count; ++k) {
            FrogletCell *part = fn->captures[k];
            if (part && part->dynamic && froglet_color(part, FROGLET_CAPTURE_CELL) != FROGLET_GRAY) {
                froglet_set_color(part, FROGLET_CAPTURE_CELL, FROGLET_GRAY);
                ++seen;
            }
        }
    }
    /* Dead closures take the places of the roots already seen. */
    for (size_t i = 0; i < live; ++i) {
        void *cell = froglet_node_cell(roots.items[i]);
        uint8_t type = froglet_node_type(roots.items[i]);
        FrogletClosure *fn = type == FROGLET_FUNCTION ? cell : fletllvm_cell_closure(cell);
        if (fn && froglet_color(fn, FROGLET_FUNCTION) == FROGLET_GRAY && fletllvm_unowned(fn, &waiting))
            roots.items[dead++] = froglet_node(fn, FROGLET_FUNCTION);
        fletllvm_mark(cell, type, FROGLET_GRAY, FROGLET_BLACK);
    }
    if (waiting) {
        /* All processed roots have lost BUFFERED. Find the oldest of
         * the remaining dead entries and compact only that suffix. */
        size_t kept = first;
        while (waiting && kept) {
            FrogletNode root = world->roots.items[--kept];
            if (froglet_color(froglet_node_cell(root), froglet_node_type(root)) == FLETLLVM_DEAD)
                --waiting;
        }
        for (size_t i = kept + 1; i < first; ++i) {
            FrogletNode root = world->roots.items[i];
            if (froglet_color(froglet_node_cell(root), froglet_node_type(root)) != FLETLLVM_DEAD)
                world->roots.items[kept++] = root;
        }
        world->roots.count = froglet_cycle_root_count = kept;
    }
    if (dead) {
        /* Scalars and storage only. No user code can run here. */
        uint64_t before = freed;
        for (size_t i = 0; i < dead; ++i) {
            FrogletClosure *fn = froglet_node_cell(roots.items[i]);
            for (int32_t k = 0; k < fn->definition->capture_count; ++k) {
                FrogletCell *part = fn->captures[k];
                if (part && part->dynamic) {
                    froglet_free_cell(part, FROGLET_CAPTURE_CELL);
                    ++freed;
                } else {
                    froglet_cell_release(&fn->captures[k]);
                }
            }
            froglet_free_cell(fn, FROGLET_FUNCTION);
            ++freed;
        }
        world->cycle_cells_freed += freed - before;
    }
    world->gc_last_walked = seen;
    roots.count = 0;
    world->spare = roots;
    froglet_nodes_trim(world, &world->work, FROGLET_GC_RESERVE_ENTRIES);
    froglet_nodes_trim(world, &world->garbage, FROGLET_GC_RESERVE_ENTRIES);
    froglet_nodes_trim(world, &world->dying, FROGLET_GC_RESERVE_ENTRIES / 4u);
    froglet_nodes_trim(world, &world->spare, FROGLET_GC_RESERVE_ENTRIES);
    if (!world->roots.count)
        world->gc_bytes_after = world->bytes;
    ++fletllvm_capture_batches;
    world->collecting = false;
    return freed;
}
