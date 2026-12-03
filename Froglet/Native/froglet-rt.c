/*
 * froglet-rt.c — the translation unit of the Froglet native runtime.
 *
 * Nearly all of the runtime is `static inline` in the header, because it is small, hot, and worth inlining
 * into the generated code: a retain is one increment and should not be a call. What has to live in exactly
 * one place lives here.
 */

#include "froglet-rt.h"

/*
 * The allocation counters. Defined here rather than in the header so the generated unit and the host
 * program share one pair, and compiled only when asked for, so a timing run and a measuring run are
 * different builds — a figure taken with the counters on would partly be a figure of the counters.
 */
#ifdef FROGLET_TRACK_ALLOCATIONS
FROGLET_RT_API FROGLET_RT_TLS uint64_t froglet_allocated_bytes = 0;
FROGLET_RT_API FROGLET_RT_TLS uint64_t froglet_live_cells = 0;
FROGLET_RT_API FROGLET_RT_TLS uint64_t froglet_reused_cells = 0;
#endif

/*
 * The cell pool. One set of free lists for the runtime, shared by the generated unit and the host, which is
 * why it is here and not in the header. One thread owns them, as the scheduler's contract already says; with
 * workers (FROGLET_RT_WORKERS) each thread has a set of its own.
 */
FROGLET_RT_API FROGLET_RT_TLS FrogletRecord *froglet_pool[FROGLET_POOL_CLASSES] = { 0 };
FROGLET_RT_API FROGLET_RT_TLS int32_t froglet_pool_depth[FROGLET_POOL_CLASSES] = { 0 };

/*
 * Hands every pooled cell back to the system. A host that is shutting a runtime down, or one measuring a
 * footprint, wants the pool empty; a program that is still running does not need to call this.
 */
FROGLET_RT_API void froglet_pool_drain(void) {
    for (int32_t class_index = 0; class_index < FROGLET_POOL_CLASSES; class_index++) {
        FrogletRecord *cell = froglet_pool[class_index];
        while (cell != NULL) {
            FrogletRecord *next = cell->header.pool_next;
            free(cell);
            cell = next;
        }
        froglet_pool[class_index] = NULL;
        froglet_pool_depth[class_index] = 0;
    }
}

/* ==== native-objects: releasing dead cells, and the cycle collector ======================================
 *
 * Reference counting frees everything that is not on a cycle, and the moment it becomes garbage. What it
 * cannot free is a group of cells that only point at each other: two objects whose fields name each other, a
 * closure whose captured cell holds the closure. FROGLET_SPEC.md §2.7 confines those to one partition — class
 * fields, mutable lists, capture cells — and this is the collector for it: Bacon and Rajan's synchronous
 * cycle collection ("Concurrent Cycle Collection in Reference Counted Systems", ECOOP 2001), by trial
 * deletion.
 *
 * A cell whose count drops without reaching zero might be what keeps a cycle alive, so it is remembered —
 * coloured purple and put in the root buffer — if it is a kind that can be on a cycle at all. When the buffer
 * fills, and when the unit's entry point returns, the collector subtracts every count that comes from inside
 * the subgraph reachable from those roots (mark gray); whatever is left with a count of zero is held only from
 * inside it (scan: white), anything with a count left is reachable from outside, and so is everything it
 * reaches (scan black, which puts the counts back); the white cells are freed. A cell that cannot be on a
 * cycle is never traversed: the collector releases it the ordinary way when a white cell holding it is freed.
 *
 * What makes "cannot be on a cycle" safe to decide statically is the type graph: the compiler marks a cell
 * cyclic when its type can reach itself through field, element and capture types (Any reaching everything),
 * which is a property every value of the type has. A cell marked acyclic therefore cannot reach back to
 * anything that reaches it, and leaving it out of the traversal leaves no count unaccounted for.
 *
 * Everything here runs on the runtime's one thread, as the rest of the runtime does.
 * --------------------------------------------------------------------------------------------------------- */

#include <stdio.h>

typedef struct FrogletNode {
    void *cell;
    uint8_t type;
} FrogletNode;

typedef struct FrogletNodes {
    FrogletNode *items;
    size_t count;
    size_t capacity;
} FrogletNodes;

/* Running out of memory inside the collector, half way through re-counting, leaves no consistent way back:
 * the counts are wrong until the pass finishes. That is the one place the runtime stops the process. */
static void froglet_nodes_push(FrogletNodes *nodes, void *cell, uint8_t type) {
    if (nodes->count == nodes->capacity) {
        size_t grown = nodes->capacity < 64 ? 64 : nodes->capacity * 2;
        FrogletNode *items = (FrogletNode *)realloc(nodes->items, grown * sizeof(FrogletNode));
        if (items == NULL) {
            fputs("froglet-rt: out of memory in the cycle collector\n", stderr);
            abort();
        }
        nodes->items = items;
        nodes->capacity = grown;
    }
    nodes->items[nodes->count].cell = cell;
    nodes->items[nodes->count].type = type;
    nodes->count++;
}

static void froglet_nodes_free(FrogletNodes *nodes) {
    free(nodes->items);
    nodes->items = NULL;
    nodes->count = 0;
    nodes->capacity = 0;
}

/* The root buffer, and how full it may get before a collection runs. */
#define FROGLET_CYCLE_THRESHOLD 4096u

static FROGLET_RT_TLS FrogletNodes froglet_cycle_roots = { NULL, 0, 0 };
FROGLET_RT_API FROGLET_RT_TLS size_t froglet_cycle_root_count = 0;
static FROGLET_RT_TLS bool froglet_collecting = false;

#ifdef FROGLET_TRACK_ALLOCATIONS
FROGLET_RT_API FROGLET_RT_TLS uint64_t froglet_cycle_candidates = 0;
FROGLET_RT_API FROGLET_RT_TLS uint64_t froglet_cycle_collections = 0;
#define FROGLET_ON_CANDIDATE() do { froglet_cycle_candidates++; } while (0)
#define FROGLET_ON_COLLECTION() do { froglet_cycle_collections++; } while (0)
#else
#define FROGLET_ON_CANDIDATE() ((void)0)
#define FROGLET_ON_COLLECTION() ((void)0)
#endif

/* Every kind of cell keeps its count first, as an int32_t. */
static int32_t *froglet_count_of(void *cell) { return (int32_t *)cell; }

static uint8_t *froglet_state_of(void *cell, uint8_t type) {
    switch (type) {
        case FROGLET_RECORD:
        case FROGLET_ENUM:
        case FROGLET_ERROR: /* a boxed Error is a record-layout cell */
            return &((FrogletRecord *)cell)->header.collector;
        case FROGLET_LIST:
            return &((FrogletList *)cell)->collector;
        case FROGLET_OBJECT:
            return &((FrogletObject *)cell)->collector;
        case FROGLET_FUNCTION:
            return &((FrogletClosure *)cell)->collector;
        case FROGLET_MAP:
        case FROGLET_SET: /* a set is a map cell without values */
            return &((FrogletMap *)cell)->collector;
        case FROGLET_DEQUE:
            return &((FrogletDeque *)cell)->collector;
        case FROGLET_PRIORITY_QUEUE:
            return &((FrogletPriorityQueue *)cell)->collector;
        case FROGLET_SORTED_SET:
        case FROGLET_SORTED_MAP:
            return &((FrogletSortedTree *)cell)->collector;
        /* Never on a cycle — the backend refuses a persistent collection whose type could be — but a cell all the
         * same, with a colour byte of its own. */
        case FROGLET_SLOT_MAP:
            return &((FrogletSlotMap *)cell)->collector;
        case FROGLET_PERSISTENT_LIST:
            return &((FrogletPersistentList *)cell)->collector;
        case FROGLET_PERSISTENT_MAP:
            return &((FrogletPersistentMap *)cell)->collector;
        default:
            return &((FrogletCell *)cell)->collector;
    }
}

static uint8_t froglet_color(void *cell, uint8_t type) { return *froglet_state_of(cell, type) & FROGLET_COLOR_MASK; }

static void froglet_set_color(void *cell, uint8_t type, uint8_t color) {
    uint8_t *state = froglet_state_of(cell, type);
    *state = (uint8_t)((*state & ~FROGLET_COLOR_MASK) | color);
}

/*
 * Visits a cell's children. With `cyclic_only`, only the children that can be on a cycle — the ones trial
 * deletion counts; without it, the others — the ones a freed white cell still has to release normally.
 */
typedef void (*FrogletVisit)(void *context, void *cell, uint8_t type);

static void froglet_visit_value(FrogletValue value, bool cyclic_only, FrogletVisit visit, void *context) {
    if (!froglet_is_reference(value))
        return;
    bool cyclic = (value.auxiliary & FROGLET_AUX_CYCLIC) != 0;
    if (cyclic == cyclic_only)
        visit(context, value.payload.reference, value.kind);
}

/*
 * A sorted collection's counted keys, values and separators, node by node. A separator counts the String it
 * copies, so a dead tree's separators are released with its keys; a key or a separator is never on a cycle —
 * an Int or a String — and only a value of any kind can be.
 */
static void froglet_visit_sorted(FrogletSortedNode *node, const FrogletSortedDef *definition, bool cyclic_only,
        FrogletVisit visit, void *context) {
    bool keys = froglet_sorted_counted_keys(definition);
    if (node->leaf) {
        bool values = froglet_sorted_counted_values(definition);
        for (int32_t index = 0; index < node->count; index++) {
            FrogletValue part;
            if (keys) {
                memcpy(&part, froglet_sorted_key(node, definition, index), sizeof part);
                froglet_visit_value(part, cyclic_only, visit, context);
            }
            if (values) {
                memcpy(&part, froglet_sorted_value(node, definition, index), sizeof part);
                froglet_visit_value(part, cyclic_only, visit, context);
            }
        }
        return;
    }
    for (int32_t index = 0; index < node->count; index++) {
        if (keys && index + 1 < node->count) {
            FrogletValue separator;
            memcpy(&separator, froglet_sorted_key(node, definition, index), sizeof separator);
            froglet_visit_value(separator, cyclic_only, visit, context);
        }
        froglet_visit_sorted(froglet_sorted_children(node, definition)[index], definition, cyclic_only, visit, context);
    }
}

/* A sorted collection's nodes given back, nothing more: their counts have been dealt with. */
static void froglet_free_sorted_nodes(FrogletSortedNode *node, const FrogletSortedDef *definition) {
    if (!node->leaf) {
        for (int32_t index = 0; index < node->count; index++)
            froglet_free_sorted_nodes(froglet_sorted_children(node, definition)[index], definition);
    }
    free(node);
}

static void froglet_visit_children(
        void *cell, uint8_t type, bool cyclic_only, FrogletVisit visit, void *context) {
    switch (type) {
        case FROGLET_RECORD:
        case FROGLET_ENUM:
        case FROGLET_ERROR: /* a boxed Error is a record-layout cell */ {
            FrogletRecord *record = (FrogletRecord *)cell;
            if (record->header.definition->slots != NULL)
                return;
            for (int32_t index = 0; index < record->header.field_count; index++)
                froglet_visit_value(record->fields[index], cyclic_only, visit, context);
            return;
        }
        case FROGLET_LIST: {
            FrogletList *list = (FrogletList *)cell;
            if (!list->definition->holds_references)
                return;
            for (int64_t index = 0; index < list->count; index++)
                froglet_visit_value(((FrogletValue *)list->items)[index], cyclic_only, visit, context);
            return;
        }
        case FROGLET_OBJECT: {
            FrogletObject *object = (FrogletObject *)cell;
            const FrogletClassDef *klass = object->klass;
            for (uint16_t index = 0; index < klass->reference_count; index++) {
                FrogletValue field;
                memcpy(&field, (char *)object + klass->reference_offsets[index], sizeof field);
                froglet_visit_value(field, cyclic_only, visit, context);
            }
            return;
        }
        case FROGLET_FUNCTION: {
            FrogletClosure *closure = (FrogletClosure *)cell;
            for (int32_t index = 0; index < closure->definition->capture_count; index++) {
                FrogletCell *capture = closure->captures[index];
                if (capture != NULL && capture->dynamic == cyclic_only)
                    visit(context, capture, FROGLET_CAPTURE_CELL);
            }
            return;
        }
        case FROGLET_DEQUE: {
            FrogletDeque *deque = (FrogletDeque *)cell;
            if (!deque->definition->holds_references)
                return;
            for (int64_t position = 0; position < deque->count; position++) {
                FrogletValue item;
                memcpy(&item, froglet_deque_at(deque, deque->definition, position), sizeof item);
                froglet_visit_value(item, cyclic_only, visit, context);
            }
            return;
        }
        case FROGLET_SLOT_MAP: {
            FrogletSlotMap *slots = (FrogletSlotMap *)cell;
            if (!slots->definition->holds_references)
                return;
            for (int64_t position = 0; position < slots->count; position++) {
                FrogletValue item;
                memcpy(&item, froglet_slots_at(slots, slots->definition, position), sizeof item);
                froglet_visit_value(item, cyclic_only, visit, context);
            }
            return;
        }
        case FROGLET_PRIORITY_QUEUE: {
            FrogletPriorityQueue *queue = (FrogletPriorityQueue *)cell;
            const FrogletQueueDef *definition = queue->definition;
            if (!definition->item->holds_references)
                return;
            for (int64_t index = 0; index < queue->count; index++) {
                FrogletValue item;
                memcpy(&item, froglet_queue_entry(queue->entries, definition, index) + definition->item_offset,
                    sizeof item);
                froglet_visit_value(item, cyclic_only, visit, context);
            }
            return;
        }
        case FROGLET_SORTED_SET:
        case FROGLET_SORTED_MAP: {
            FrogletSortedTree *tree = (FrogletSortedTree *)cell;
            if (tree->root != NULL)
                froglet_visit_sorted(tree->root, tree->definition, cyclic_only, visit, context);
            return;
        }
        case FROGLET_SET: /* a set is a map cell without values: its keys are visited below */
        case FROGLET_MAP: {
            /* A live entry's key and value, when the layout counts them: Strings and values of any kind. */
            FrogletMap *map = (FrogletMap *)cell;
            const FrogletMapDef *definition = map->definition;
            bool keys = froglet_map_counted(definition->key_kind);
            bool values = froglet_map_counted(definition->value_kind);
            if (!keys && !values)
                return;
            for (int64_t slot = 0; slot < map->used; slot++) {
                if (froglet_map_entry_hash(map, slot) == 0)
                    continue;
                if (keys)
                    froglet_visit_value(*froglet_map_key_value(map, slot), cyclic_only, visit, context);
                if (values)
                    froglet_visit_value(*froglet_map_value_value(map, slot), cyclic_only, visit, context);
            }
            return;
        }
        default: {
            FrogletCell *capture = (FrogletCell *)cell;
            if (capture->dynamic)
                froglet_visit_value(capture->as.value, cyclic_only, visit, context);
            return;
        }
    }
}

/* Gives a cell's memory back, nothing more: its counts have been dealt with by whoever calls this. */
static void froglet_free_cell(void *cell, uint8_t type) {
    switch (type) {
        case FROGLET_RECORD:
        case FROGLET_ENUM:
        case FROGLET_ERROR: /* a boxed Error is a record-layout cell */
            froglet_cell_give_back(cell, froglet_cell_size(((FrogletRecord *)cell)->header.definition));
            return;
        case FROGLET_LIST: {
            FrogletList *list = (FrogletList *)cell;
            if (list->items != (void *)(list + 1))
                free(list->items);
            froglet_cell_give_back(list, froglet_list_block_size(list->definition, list->inline_capacity));
            return;
        }
        case FROGLET_OBJECT:
            froglet_cell_give_back(cell, ((FrogletObject *)cell)->klass->cell_size);
            return;
        case FROGLET_FUNCTION:
            froglet_cell_give_back(cell,
                froglet_closure_size(((FrogletClosure *)cell)->definition->capture_count));
            return;
        case FROGLET_MAP:
        case FROGLET_SET:
            /* NULL already when the map's count reached zero while it was listed; froglet_release_map. */
            free(((FrogletMap *)cell)->entries);
            froglet_cell_give_back(cell, sizeof(FrogletMap));
            return;
        /* The same for the other collections: their storage is NULL already if they died while listed. */
        case FROGLET_DEQUE:
            free(((FrogletDeque *)cell)->items);
            froglet_cell_give_back(cell, sizeof(FrogletDeque));
            return;
        case FROGLET_PRIORITY_QUEUE:
            free(((FrogletPriorityQueue *)cell)->entries);
            froglet_cell_give_back(cell, sizeof(FrogletPriorityQueue));
            return;
        case FROGLET_SORTED_SET:
        case FROGLET_SORTED_MAP: {
            FrogletSortedTree *tree = (FrogletSortedTree *)cell;
            if (tree->root != NULL)
                froglet_free_sorted_nodes(tree->root, tree->definition);
            froglet_cell_give_back(cell, sizeof(FrogletSortedTree));
            return;
        }
        case FROGLET_SLOT_MAP:
            froglet_slots_free_storage((FrogletSlotMap *)cell);
            froglet_cell_give_back(cell, sizeof(FrogletSlotMap));
            return;
        /* A persistent collection only ever reaches here having died while listed: its nodes are gone already. */
        case FROGLET_PERSISTENT_LIST:
            froglet_cell_give_back(cell, sizeof(FrogletPersistentList));
            return;
        case FROGLET_PERSISTENT_MAP:
            free(((FrogletPersistentMap *)cell)->flattened);
            froglet_cell_give_back(cell, sizeof(FrogletPersistentMap));
            return;
        default:
            froglet_cell_give_back(cell, sizeof(FrogletCell));
            return;
    }
}

/* ---- releasing a dead cell -------------------------------------------------------------------------------
 * A cell whose count reached zero gives back the counts it holds, which may kill more cells. They are queued
 * rather than freed by recursion, so a long chain of objects is freed in a loop instead of overflowing the
 * stack in the one place a program has already finished with the data. */

static FROGLET_RT_TLS FrogletNodes froglet_dying = { NULL, 0, 0 };
static FROGLET_RT_TLS bool froglet_releasing = false;

static void froglet_release_slot(FrogletValue *slot) {
    FrogletValue value = *slot;
    *slot = froglet_null();
    froglet_release_child(value);
}

static void froglet_finish_dead(void *cell, uint8_t type) {
    switch (type) {
        case FROGLET_OBJECT: {
            FrogletObject *object = (FrogletObject *)cell;
            const FrogletClassDef *klass = object->klass;
            for (uint16_t index = 0; index < klass->reference_count; index++) {
                FrogletValue field;
                memcpy(&field, (char *)object + klass->reference_offsets[index], sizeof field);
                FrogletValue empty = froglet_null();
                memcpy((char *)object + klass->reference_offsets[index], &empty, sizeof empty);
                froglet_release_child(field);
            }
            break;
        }
        case FROGLET_FUNCTION: {
            FrogletClosure *closure = (FrogletClosure *)cell;
            for (int32_t index = 0; index < closure->definition->capture_count; index++)
                froglet_cell_release(&closure->captures[index]);
            break;
        }
        default: {
            FrogletCell *capture = (FrogletCell *)cell;
            if (capture->dynamic)
                froglet_release_slot(&capture->as.value);
            break;
        }
    }

    /* A cell the collector still lists is freed by the collector, which would otherwise hold a pointer to
     * memory already handed to someone else. */
    uint8_t *state = froglet_state_of(cell, type);
    if (*state & FROGLET_BUFFERED) {
        *state = FROGLET_BUFFERED | FROGLET_BLACK;
        return;
    }
    froglet_free_cell(cell, type);
}

static void froglet_queue_dead(void *cell, uint8_t type) {
    froglet_nodes_push(&froglet_dying, cell, type);
    if (froglet_releasing)
        return;
    froglet_releasing = true;
    while (froglet_dying.count > 0) {
        FrogletNode node = froglet_dying.items[--froglet_dying.count];
        froglet_finish_dead(node.cell, node.type);
    }
    froglet_releasing = false;
}

FROGLET_RT_API void froglet_release_dead(FrogletValue value) {
    switch (value.kind) {
        case FROGLET_OBJECT:
        case FROGLET_FUNCTION:
            froglet_queue_dead(value.payload.reference, value.kind);
            return;
        case FROGLET_LIST:
            froglet_release_list(froglet_as_list(value));
            return;
        case FROGLET_RECORD:
        case FROGLET_ENUM:
        case FROGLET_ERROR: /* a boxed Error is a record-layout cell */
            froglet_release_cell(froglet_as_record(value));
            return;
        case FROGLET_STRING:
        case FROGLET_MAP:
            froglet_release_text_or_map(value);
            return;
        default:
            if (FROGLET_IS_COLLECTION_KIND(value.kind))
                froglet_release_collection(value);
            return;
    }
}

FROGLET_RT_API void froglet_cell_dead(FrogletCell *cell) {
    froglet_queue_dead(cell, FROGLET_CAPTURE_CELL);
}

/* ---- the root buffer ------------------------------------------------------------------------------------ */

FROGLET_RT_API void froglet_cycle_candidate(void *cell, uint8_t type) {
    uint8_t *state = froglet_state_of(cell, type);
    if ((*state & FROGLET_COLOR_MASK) == FROGLET_PURPLE)
        return;
    bool buffered = (*state & FROGLET_BUFFERED) != 0;
    *state = FROGLET_BUFFERED | FROGLET_PURPLE;
    if (buffered)
        return;
    FROGLET_ON_CANDIDATE();
    froglet_nodes_push(&froglet_cycle_roots, cell, type);
    froglet_cycle_root_count = froglet_cycle_roots.count;
    /* Never from inside a release or a collection: both are half way through changing counts. */
    if (froglet_cycle_roots.count >= FROGLET_CYCLE_THRESHOLD && !froglet_collecting && !froglet_releasing)
        froglet_collect_cycles();
}

/* ---- trial deletion ------------------------------------------------------------------------------------- */

typedef struct FrogletPass {
    FrogletNodes stack;
} FrogletPass;

/* Mark gray: every count from inside the subgraph is subtracted, once per edge. */
static void froglet_gray_child(void *context, void *cell, uint8_t type) {
    FrogletPass *pass = (FrogletPass *)context;
    (*froglet_count_of(cell))--;
    if (froglet_color(cell, type) != FROGLET_GRAY) {
        froglet_set_color(cell, type, FROGLET_GRAY);
        froglet_nodes_push(&pass->stack, cell, type);
    }
}

static void froglet_mark_gray(FrogletPass *pass, void *cell, uint8_t type) {
    if (froglet_color(cell, type) == FROGLET_GRAY)
        return;
    froglet_set_color(cell, type, FROGLET_GRAY);
    froglet_nodes_push(&pass->stack, cell, type);
    while (pass->stack.count > 0) {
        FrogletNode node = pass->stack.items[--pass->stack.count];
        froglet_visit_children(node.cell, node.type, true, froglet_gray_child, pass);
    }
}

/* Scan black: a cell still counted from outside, and everything it reaches, gets its counts back. */
static void froglet_black_child(void *context, void *cell, uint8_t type) {
    FrogletPass *pass = (FrogletPass *)context;
    (*froglet_count_of(cell))++;
    if (froglet_color(cell, type) != FROGLET_BLACK) {
        froglet_set_color(cell, type, FROGLET_BLACK);
        froglet_nodes_push(&pass->stack, cell, type);
    }
}

static void froglet_scan_black(void *cell, uint8_t type) {
    FrogletPass pass = { { NULL, 0, 0 } };
    froglet_set_color(cell, type, FROGLET_BLACK);
    froglet_nodes_push(&pass.stack, cell, type);
    while (pass.stack.count > 0) {
        FrogletNode node = pass.stack.items[--pass.stack.count];
        froglet_visit_children(node.cell, node.type, true, froglet_black_child, &pass);
    }
    froglet_nodes_free(&pass.stack);
}

static void froglet_push_child(void *context, void *cell, uint8_t type) {
    froglet_nodes_push(&((FrogletPass *)context)->stack, cell, type);
}

/* Scan: gray cells with a count left are live; the rest turn white, and so may what they reach. */
static void froglet_scan(FrogletPass *pass, void *cell, uint8_t type) {
    froglet_nodes_push(&pass->stack, cell, type);
    while (pass->stack.count > 0) {
        FrogletNode node = pass->stack.items[--pass->stack.count];
        if (froglet_color(node.cell, node.type) != FROGLET_GRAY)
            continue;
        if (*froglet_count_of(node.cell) > 0) {
            froglet_scan_black(node.cell, node.type);
            continue;
        }
        froglet_set_color(node.cell, node.type, FROGLET_WHITE);
        froglet_visit_children(node.cell, node.type, true, froglet_push_child, pass);
    }
}

/* Collect white: every white cell not in the buffer is garbage held only from inside the cycle. */
typedef struct FrogletWhite {
    FrogletNodes stack;
    FrogletNodes garbage;
} FrogletWhite;

static void froglet_white_child(void *context, void *cell, uint8_t type) {
    froglet_nodes_push(&((FrogletWhite *)context)->stack, cell, type);
}

static void froglet_collect_white(FrogletWhite *white, void *cell, uint8_t type) {
    froglet_nodes_push(&white->stack, cell, type);
    while (white->stack.count > 0) {
        FrogletNode node = white->stack.items[--white->stack.count];
        uint8_t *state = froglet_state_of(node.cell, node.type);
        if ((*state & FROGLET_COLOR_MASK) != FROGLET_WHITE || (*state & FROGLET_BUFFERED))
            continue;
        *state = FROGLET_BLACK;
        froglet_nodes_push(&white->garbage, node.cell, node.type);
        froglet_visit_children(node.cell, node.type, true, froglet_white_child, white);
    }
}

/* A freed white cell still holds counts on its acyclic children, which trial deletion never touched. */
static void froglet_release_acyclic(void *context, void *cell, uint8_t type) {
    (void)context;
    if (type == FROGLET_CAPTURE_CELL) {
        FrogletCell *capture = (FrogletCell *)cell;
        froglet_cell_release(&capture);
        return;
    }
    FrogletValue value = froglet_null();
    value.payload.reference = cell;
    value.kind = type;
    froglet_release_child(value);
}

/* A profiler's view of a collection (froglet-tracy.h, an instrumented build only); nothing otherwise. */
#ifndef FROGLET_TRACE_COLLECTION_BEGIN
#define FROGLET_TRACE_COLLECTION_BEGIN(roots) ((void)0)
#define FROGLET_TRACE_COLLECTION_END() ((void)0)
#endif

FROGLET_RT_API void froglet_collect_cycles(void) {
    if (froglet_collecting || froglet_releasing || froglet_cycle_roots.count == 0)
        return;
    froglet_collecting = true;
    FROGLET_ON_COLLECTION();
    FROGLET_TRACE_COLLECTION_BEGIN(froglet_cycle_roots.count);

    /* The buffer is taken whole: cells released while this runs are remembered in a fresh one. */
    FrogletNodes roots = froglet_cycle_roots;
    froglet_cycle_roots = (FrogletNodes){ NULL, 0, 0 };
    froglet_cycle_root_count = 0;

    FrogletPass pass = { { NULL, 0, 0 } };

    /* Mark roots: a purple root with a count is traced; anything else leaves the buffer, and a black one
     * whose count reached zero meanwhile — released while listed — is freed now. */
    size_t kept = 0;
    for (size_t index = 0; index < roots.count; index++) {
        FrogletNode root = roots.items[index];
        uint8_t *state = froglet_state_of(root.cell, root.type);
        if ((*state & FROGLET_COLOR_MASK) == FROGLET_PURPLE && *froglet_count_of(root.cell) > 0) {
            froglet_mark_gray(&pass, root.cell, root.type);
            roots.items[kept++] = root;
            continue;
        }
        *state &= (uint8_t)~FROGLET_BUFFERED;
        if ((*state & FROGLET_COLOR_MASK) == FROGLET_BLACK && *froglet_count_of(root.cell) == 0)
            froglet_free_cell(root.cell, root.type);
    }
    roots.count = kept;

    for (size_t index = 0; index < roots.count; index++)
        froglet_scan(&pass, roots.items[index].cell, roots.items[index].type);

    FrogletWhite white = { { NULL, 0, 0 }, { NULL, 0, 0 } };
    for (size_t index = 0; index < roots.count; index++) {
        FrogletNode root = roots.items[index];
        *froglet_state_of(root.cell, root.type) &= (uint8_t)~FROGLET_BUFFERED;
        froglet_collect_white(&white, root.cell, root.type);
    }

    /* Each garbage cell lets go of its acyclic children the ordinary way, then its memory goes back. The
     * cyclic children need nothing: they are garbage too, or live cells whose count already lost this edge. */
    froglet_releasing = true;
    for (size_t index = 0; index < white.garbage.count; index++) {
        FrogletNode node = white.garbage.items[index];
        froglet_visit_children(node.cell, node.type, false, froglet_release_acyclic, NULL);
    }
    while (froglet_dying.count > 0) {
        FrogletNode node = froglet_dying.items[--froglet_dying.count];
        froglet_finish_dead(node.cell, node.type);
    }
    froglet_releasing = false;
    for (size_t index = 0; index < white.garbage.count; index++)
        froglet_free_cell(white.garbage.items[index].cell, white.garbage.items[index].type);

    froglet_nodes_free(&white.stack);
    froglet_nodes_free(&white.garbage);
    froglet_nodes_free(&pass.stack);
    froglet_nodes_free(&roots);
    FROGLET_TRACE_COLLECTION_END();
    froglet_collecting = false;
}

/* ==== end native-objects ================================================================================== */

/*
 * The runtime's own version, so a generated unit and the runtime it was built against can be told apart
 * later. It also keeps this translation unit from being empty when the counters are compiled out, which ISO
 * C does not allow.
 */
FROGLET_RT_API const char *froglet_runtime_version(void) {
    return "froglet-rt 0.1";
}
