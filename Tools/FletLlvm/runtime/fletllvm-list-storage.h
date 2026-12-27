/* Private to fletllvm-lib.c. LibWriter.provesPlainLists checks every writer
 * in this domain. A list can hold numbers, text and null, never another
 * list or a cyclic value. Reference counts alone decide all lifetimes.
 *
 * A host can lower its quota or inject an allocation failure between calls.
 * The reference ABI delays returning some blocks to the allocator. Preserve
 * their charge, pool order and return dates. At count zero the ordinary
 * release path has already dropped every element and freed external storage.
 * Only the header and its inline allocation can still be outstanding.
 * No tracing, trial decrements, element inspection or graph traversal here. */
static FrogletNodes fletllvm_list_storage;
static uint64_t fletllvm_list_returns;

/* Guarantee the same initial capacity as the reference root buffer. */
#define FLET_LIST_RESERVE 1024u
static bool fletllvm_list_open(FrogletWorld *world) {
    size_t room = world->gc_threshold < FLET_LIST_RESERVE ? (size_t)world->gc_threshold : FLET_LIST_RESERVE;
    return froglet_nodes_reserve(world, &fletllvm_list_storage, room);
}

static uint64_t fletllvm_list_return(size_t limit) {
    FrogletWorld *world = froglet_world_now;
    FrogletNodes *pending = &fletllvm_list_storage;
    if (pending->count == 0 || world == NULL || world->releasing || world->collecting)
        return 0;
    /* A budgeted return takes the newest slice, in insertion order. */
    size_t first = limit < pending->count ? pending->count - limit : 0;
    uint64_t released = 0;
    for (size_t i = first; i < pending->count; i++) {
        FrogletList *list = (FrogletList *)froglet_node_cell(pending->items[i]);
        list->collector = 0;
        if (list->references == 0) {
            froglet_cell_give_back(list, froglet_list_block_size(list->definition, list->inline_capacity));
            released++;
        }
    }
    world->gc_last_walked = pending->count - first - released;
    pending->count = first;
    if (first == 0) {
        world->gc_bytes_after = world->bytes;
        froglet_nodes_trim(world, pending, FLET_LIST_RESERVE);
    }
    fletllvm_list_returns++;
    return released;
}

/* A conservative cycle tag can also reach this path for scalar arrays.
 * The reference ABI never queues unboxed numbers. Text by address and
 * lists of tagged scalar values follow the same schedule as Any. */
static bool fletllvm_list_leaf(const FrogletListDef *form) {
    if (form == &fletllvm_plain_list_def ||
            (form->holds_references == FROGLET_BY_ADDRESS && form->element_tag == FROGLET_STRING))
        return true;
    if (form->holds_references) {
        fputs("Internal error: unexpected list in a flat list library.\n", stderr);
        abort();
    }
    return false;
}

/* A reference was dropped but at least one other owner remains. For
 * short lists even the reference ABI never delays storage of a leaf. */
static void fletllvm_list_dropped(void *cell, uint8_t type) {
    FrogletWorld *world = froglet_world_now;
    FrogletList *list = (FrogletList *)cell;
    if (world == NULL || type != FROGLET_LIST) {
        /* This contradicts the whole-module proof. A collector walk here
         * could release blocks that are still in the private queue. */
        fputs("Internal error: unexpected cell in a flat list library.\n", stderr);
        abort();
    }
    if (list->definition != &fletllvm_any_list_def && !fletllvm_list_leaf(list->definition))
        return;
    if (list->count <= 16 || (list->collector & FROGLET_BUFFERED))
        return;
    FrogletNodes *pending = &fletllvm_list_storage;
    if (!froglet_nodes_push(pending, list, FROGLET_LIST)) {
        world->candidates_dropped++;
        return;
    }
    /* A second partial drop can now stop in froglet_cycle_note. A final
     * drop still releases all elements and marks the empty block black. */
    list->collector = FROGLET_BUFFERED | FROGLET_PURPLE;
    if ((pending->count >= froglet_gc_threshold_now || world->bytes >= world->gc_bytes_next) &&
            !world->releasing && !world->collecting) {
        size_t count = pending->count;
        uint64_t before = world->bytes;
        uint64_t released = fletllvm_list_return(SIZE_MAX);
        froglet_gc_adapt(world, count, released);
        froglet_gc_measure(world, before);
    }
}

static void fletllvm_list_step(uint64_t budget) {
    if (budget == 0) {
        fletllvm_list_return(SIZE_MAX);
        return;
    }
    uint64_t start = froglet_now_ns();
    while (fletllvm_list_storage.count && !froglet_world_now->releasing && !froglet_world_now->collecting) {
        fletllvm_list_return(FROGLET_GC_SLICE);
        if (froglet_now_ns() - start >= budget)
            break;
    }
}

/* Preserve the order: trim first, return storage on pressure even in
 * idle-only mode, then notify the host. A callback may re-enter or close. */
static void fletllvm_list_safe_point(void) {
    FrogletWorld *world = froglet_world_now;
    if (world == NULL || !world->pressure_pending || world->releasing || world->collecting ||
            !fletllvm_list_storage.count) {
        froglet_world_safe_point();
        return;
    }
    world->pressure_pending = false;
    froglet_world_safe_point();
    fletllvm_list_return(SIZE_MAX);
    if (world->pressure_handler != NULL)
        world->pressure_handler(world->pressure_context, world->bytes, world->quota);
}

/* Called by froglet_lib_leave after retiring the error objects. A large
 * live list can postpone later returns. Keep that debt even though the
 * list's elements no longer have to be visited to establish liveness. */
static void fletllvm_list_leave(void) {
    FrogletWorld *world = froglet_world_now;
    FrogletNodes *pending = &fletllvm_list_storage;
    if (!pending->count) {
        froglet_world_safe_point();
        return;
    }
    bool grown = froglet_gc_has_grown();
    if (fletllvm_lib_owed > FLET_LIB_WALK && !grown) {
        fletllvm_lib_owed -= FLET_LIB_WALK;
        fletllvm_list_safe_point();
        return;
    }
    bool due = !world->gc_idle_only && (world->gc_last_walked <= FROGLET_GC_CALL_WALK || grown);
    if (!due && !world->pressure_pending) {
        froglet_world_safe_point();
        return;
    }
    uint64_t life = fletllvm_lib.life, returns = fletllvm_list_returns, items = 0;
    for (size_t i = 0; i < pending->count; i++)
        items += (uint64_t)((FrogletList *)froglet_node_cell(pending->items[i]))->count;
    if (due)
        fletllvm_list_step(world->gc_budget_ns);
    fletllvm_list_safe_point();
    if (fletllvm_lib.world != NULL && life == fletllvm_lib.life && returns != fletllvm_list_returns)
        fletllvm_lib_owed = items + world->gc_last_walked;
}
