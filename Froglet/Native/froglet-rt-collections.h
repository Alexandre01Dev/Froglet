/*
 * froglet-rt-collections.h — the collections beside List and Map for the Froglet native runtime: Set, Deque,
 * PriorityQueue, SortedSet, SortedMap, PersistentList, PersistentMap and SlotMap.
 *
 * Included at the end of froglet-rt-text.h, so lists, maps, strings and the display machinery are in scope.
 * FletCCompiler splices it into the header it embeds, as it does froglet-rt-text.h.
 *
 * The rules are the virtual machine's, member by member, because each of these is a FletDeque, a FletSet, a
 * FletSortedTable… with an observable behaviour: the order iteration and display walk, which operations move
 * the version a `for` loop checks (FLET2504), the handles a SlotMap gives out, the order ties pop from a
 * PriorityQueue. Each section names the class it reproduces.
 *
 * Every collection is a reference-counted cell with its count first, pooled by size like every other cell,
 * and holds its elements by type as a List does: an Int is an int64_t, a record of scalars its value struct, a
 * String or an object a counted FrogletValue. The element's storage is the FrogletListDef the List of the same
 * element type uses, so displaying, releasing and tracing an element is one piece of code for all of them.
 *
 * A mutable collection that can hold a reference can be on a reference cycle; the cycle collector
 * (froglet-rt.c) traces it like a list, and the emitter marks a cell FROGLET_AUX_CYCLIC exactly when its type
 * can reach itself (CObjectModel). A persistent collection's nodes are shared between its versions, so one node's
 * count of an element stands for every version that shares it, and trial deletion, which counts edges per cell,
 * could not account for it. A persistent value therefore never carries FROGLET_AUX_CYCLIC: the collector neither
 * lists it nor subtracts what its nodes hold, so a cell it holds is always seen as alive. A cycle that runs through a
 * persistent collection is never collected; nothing is ever freed early.
 *
 * Definitions are passed to the operations by the generated code, which knows them statically: clang then
 * folds the element size and offsets into constants, and a push of an Int is a store, not a memcpy.
 */

#ifndef FROGLET_RT_COLLECTIONS_H
#define FROGLET_RT_COLLECTIONS_H

#define FROGLET_COLLECTION_EMPTY "FLET2507"
#define FROGLET_COLLECTION_ARGUMENT "FLET3002"

/* The value of a collection cell just made, with the count of one its maker hands over. */
static inline FrogletValue froglet_collection_value(void *cell, uint8_t kind) {
    FrogletValue value = froglet_null();
    value.payload.reference = cell;
    value.kind = kind;
    return value;
}

/* The same for one that can be on a cycle when `cyclic`, as its definition says. */
static inline FrogletValue froglet_collection_marked(void *cell, uint8_t kind, bool cyclic) {
    FrogletValue value = froglet_collection_value(cell, kind);
    value.auxiliary = cyclic ? FROGLET_AUX_CYCLIC : 0u;
    return value;
}

/* A version moves as .NET's unchecked `Version++` does: it wraps rather than overflowing. */
static inline void froglet_version_touch(int32_t *version) {
    *version = (int32_t)((uint32_t)*version + 1u);
}

/* Gives back a count taken of an element, leaving the element where it lies: another holder still has it there. */
static inline void froglet_element_drop_count(const FrogletListDef *definition, const char *at) {
    if (definition->holds_references) {
        froglet_release_child(froglet_element_lent(definition, at));
    }
}

/* Releases a counted element where it lies and empties it. */
static inline void froglet_element_release(const FrogletListDef *definition, char *at) {
    if (definition->holds_references) {
        FrogletValue value = froglet_element_lent(definition, at);
        froglet_place_clear(at, froglet_element_tag(definition));
        froglet_release_child(value);
    }
}

/* Puts the element at `from`, whose count goes with it, where another lies; what was there is let go last, as nothing of
 * the collection is read after that. */
static inline void froglet_element_replace(const FrogletListDef *definition, char *at, const char *from) {
    FrogletValue old = definition->holds_references ? froglet_element_lent(definition, at) : froglet_null();
    memcpy(at, from, definition->element_size);
    froglet_release_child(old);
}

/* ------------------------------------------------------------------------------------------------------
 * Deque<T>: FletDeque.
 *
 * A ring buffer whose capacity is a power of two — 4, then doubling, as FletDeque grows — so a logical
 * position is one mask away from its slot. Pushing or popping at either end, indexing and every indexed write
 * move the version; `clear` only when there was something to clear.
 * ------------------------------------------------------------------------------------------------------ */

typedef struct FrogletDeque {
    int32_t references;
    int32_t version;
    const FrogletListDef *definition;
    int64_t count;
    /* Zero before the first push, a power of two after it. */
    int32_t capacity;
    uint8_t collector;
    /* Not in one word with the capacity, which took a quarter more time: each push reads one after a pop has written the other. */
    int64_t head;
    char *items;
} FrogletDeque;

static inline FrogletDeque *froglet_as_deque(FrogletValue value) { return (FrogletDeque *)value.payload.reference; }

static inline FrogletValue froglet_deque_new(const FrogletListDef *definition, FrogletStatus *status) {
    froglet_family_used(FROGLET_DEQUE, &froglet_family_deque);
    FrogletDeque *deque = (FrogletDeque *)froglet_cell_take(sizeof(FrogletDeque), definition->name, status);
    if (deque == NULL)
        return froglet_null();
    deque->references = 1;
    deque->version = 0;
    deque->definition = definition;
    deque->count = 0;
    deque->capacity = 0;
    deque->head = 0;
    deque->items = NULL;
    deque->collector = 0;
    return froglet_collection_marked(deque, FROGLET_DEQUE, definition->cyclic);
}

/* The element at a logical position, 0 being the front. The caller checked the position. */
static inline char *froglet_deque_at(const FrogletDeque *deque, const FrogletListDef *definition, int64_t position) {
    return deque->items + (size_t)((deque->head + position) & (deque->capacity - 1)) * definition->element_size;
}

/* Doubles a full buffer, where it is if the system can: of the elements only the shorter part of a ring that goes round
 * the end moves, to where the new half continues it. */
FROGLET_MAYBE_UNUSED static bool froglet_deque_grow(FrogletDeque *deque, const FrogletListDef *definition,
        FrogletStatus *status) {
    int64_t grown = deque->capacity == 0 ? 4 : (int64_t)deque->capacity * 2;
    size_t element = definition->element_size;
    if (grown > (int64_t)(SIZE_MAX / 2 / (element == 0 ? 1 : element)) || grown > INT32_MAX) {
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A Froglet deque could not grow.");
        return false;
    }
    char *items = (char *)froglet_mem_realloc(deque->items, (size_t)grown * element);
    if (items == NULL) {
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A Froglet deque could not grow.");
        return false;
    }
    FROGLET_ON_ALLOCATE((size_t)grown * element);
    int64_t round = deque->head, before = deque->capacity - deque->head;
    if (round <= before) {
        memcpy(items + (size_t)deque->capacity * element, items, (size_t)round * element);
    } else {
        memcpy(items + (size_t)(grown - before) * element, items + (size_t)deque->head * element, (size_t)before * element);
        deque->head = grown - before;
    }
    deque->items = items;
    deque->capacity = (int32_t)grown;
    return true;
}

static inline bool froglet_deque_reserve_one(FrogletDeque *deque, const FrogletListDef *definition,
        FrogletStatus *status) {
    if (FROGLET_LIKELY(deque->count < deque->capacity))
        return true;
    return froglet_deque_grow(deque, definition, status);
}

/* The slot a push at the back writes, after froglet_deque_reserve_one; froglet_deque_pushed counts it. */
static inline char *froglet_deque_back_slot(const FrogletDeque *deque, const FrogletListDef *definition) {
    return froglet_deque_at(deque, definition, deque->count);
}

/* The slot a push at the front writes, after froglet_deque_reserve_one: the head moves back onto it. */
static inline char *froglet_deque_front_slot(FrogletDeque *deque, const FrogletListDef *definition) {
    deque->head = (deque->head - 1) & (deque->capacity - 1);
    return deque->items + (size_t)deque->head * definition->element_size;
}

/* Counts the element a push wrote, and moves the version. */
static inline void froglet_deque_pushed(FrogletDeque *deque) {
    deque->count++;
    froglet_version_touch(&deque->version);
}

/*
 * Drops the front element once the caller has read it out. A deque of references lets go of the count the
 * slot held, which the reader took a count of its own beside.
 */
static inline void froglet_deque_drop_front(FrogletDeque *deque, const FrogletListDef *definition) {
    froglet_element_release(definition, deque->items + (size_t)deque->head * definition->element_size);
    deque->head = (deque->head + 1) & (deque->capacity - 1);
    deque->count--;
    froglet_version_touch(&deque->version);
}

/* FletDeque also moves an emptied deque's head back to slot zero; where the ring starts is not observable, so the
 * native one leaves it where it is and spares every pop the test. */
static inline void froglet_deque_drop_back(FrogletDeque *deque, const FrogletListDef *definition) {
    froglet_element_release(definition, froglet_deque_at(deque, definition, deque->count - 1));
    deque->count--;
    froglet_version_touch(&deque->version);
}

static inline void froglet_deque_clear(FrogletDeque *deque, const FrogletListDef *definition) {
    if (deque->count == 0)
        return;
    FrogletDeque held = *deque;
    deque->count = 0;
    deque->head = 0;
    froglet_version_touch(&deque->version);
    if (!definition->holds_references)
        return;
    /* Empty before anything it held is let go: the end of an object of another language can call the program back, which can
     * use this deque. Its block is put back when nothing has given it another. */
    deque->items = NULL;
    deque->capacity = 0;
    for (int64_t position = 0; position < held.count; position++)
        froglet_element_release(definition, froglet_deque_at(&held, definition, position));
    if (deque->items != NULL) {
        froglet_mem_free(held.items);
        return;
    }
    deque->items = held.items;
    deque->capacity = held.capacity;
}

FROGLET_MAYBE_UNUSED static void froglet_release_deque(FrogletDeque *deque) {
    const FrogletListDef *definition = deque->definition;
    if (definition->holds_references) {
        int64_t count = deque->count;
        deque->count = 0;
        for (int64_t position = 0; position < count; position++)
            froglet_element_release(definition, froglet_deque_at(deque, definition, position));
    }
    froglet_mem_free(deque->items);
    deque->items = NULL;
    deque->capacity = 0;
    deque->count = 0;
    /* Left for the cycle collector to free when it still lists the deque. */
    if (deque->collector & FROGLET_BUFFERED) {
        deque->collector = FROGLET_BUFFERED | FROGLET_BLACK;
        return;
    }
    froglet_cell_give_back(deque, sizeof(FrogletDeque));
}

/* ------------------------------------------------------------------------------------------------------
 * PriorityQueue<T>: FletPriorityQueue.
 *
 * A binary min-heap of entries ordered by (priority, sequence): the lowest priority pops first, and ties pop
 * in insertion order, because every push takes the next number of a per-queue counter. The counter starts
 * again at zero whenever the queue empties, by pops or by `clear`, so two runs that push the same items pop
 * them identically — the property replays and lockstep simulations rely on. A priority is a double compared
 * as Froglet's `<` compares two numbers; NaN is refused at the push with FLET3002.
 *
 * The queue is not iterable and has no version. It displays in pop order, each item with its priority.
 * ------------------------------------------------------------------------------------------------------ */

/* How a queue's entries are laid out: an entry starts with FrogletQueueHead, its item follows. */
typedef struct FrogletQueueDef {
    const char *name;
    /* How an item is stored: as the List of the item's type stores its elements. */
    const FrogletListDef *item;
    uint16_t entry_size;
    uint16_t item_offset;
} FrogletQueueDef;

typedef struct FrogletQueueHead {
    double priority;
    int64_t sequence;
} FrogletQueueHead;

typedef struct FrogletPriorityQueue {
    int32_t references;
    int32_t capacity;
    const FrogletQueueDef *definition;
    int64_t count;
    int64_t next_sequence;
    char *entries;
    uint8_t collector;
} FrogletPriorityQueue;

static inline FrogletPriorityQueue *froglet_as_queue(FrogletValue value) {
    return (FrogletPriorityQueue *)value.payload.reference;
}

static inline FrogletValue froglet_queue_new(const FrogletQueueDef *definition, FrogletStatus *status) {
    froglet_family_used(FROGLET_PRIORITY_QUEUE, &froglet_family_queue);
    FrogletPriorityQueue *queue = (FrogletPriorityQueue *)froglet_cell_take(sizeof(FrogletPriorityQueue), definition->name, status);
    if (queue == NULL)
        return froglet_null();
    queue->references = 1;
    queue->definition = definition;
    queue->count = 0;
    queue->capacity = 0;
    queue->next_sequence = 0;
    queue->entries = NULL;
    queue->collector = 0;
    return froglet_collection_marked(queue, FROGLET_PRIORITY_QUEUE, definition->item->cyclic);
}

static inline char *froglet_queue_entry(char *entries, const FrogletQueueDef *definition, int64_t index) {
    return entries + (size_t)index * definition->entry_size;
}

/* The item of the entry that pops next. The caller checked the queue is not empty. */
static inline char *froglet_queue_root_item(const FrogletPriorityQueue *queue, const FrogletQueueDef *definition) {
    return queue->entries + definition->item_offset;
}

static inline bool froglet_queue_precedes(const char *left, const char *right) {
    FrogletQueueHead a;
    FrogletQueueHead b;
    memcpy(&a, left, sizeof a);
    memcpy(&b, right, sizeof b);
    return a.priority < b.priority || (a.priority == b.priority && a.sequence < b.sequence);
}

/* PriorityQueuePush's check: FLET3002 for NaN, the one double that has no place in the order. */
static inline bool froglet_queue_priority_ok(double priority, FrogletStatus *status) {
    if (FROGLET_LIKELY(!isnan(priority)))
        return true;
    froglet_fail(status, FROGLET_COLLECTION_ARGUMENT, "push priority must be an Int or a Float other than NaN.");
    return false;
}

FROGLET_MAYBE_UNUSED static bool froglet_queue_grow(FrogletPriorityQueue *queue, const FrogletQueueDef *definition,
        FrogletStatus *status) {
    int64_t grown = queue->capacity == 0 ? 4 : (int64_t)queue->capacity * 2;
    if (grown > (int64_t)(SIZE_MAX / 2 / definition->entry_size) || grown > INT32_MAX) {
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A Froglet priority queue could not grow.");
        return false;
    }
    char *entries = (char *)froglet_mem_realloc(queue->entries, (size_t)grown * definition->entry_size);
    if (entries == NULL) {
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A Froglet priority queue could not grow.");
        return false;
    }
    FROGLET_ON_ALLOCATE((size_t)grown * definition->entry_size);
    queue->entries = entries;
    queue->capacity = (int32_t)grown;
    return true;
}

/*
 * Pushes an entry the caller built — its priority and its item written, the item's count, if it has one,
 * handed over — stamping its sequence here and sifting it up into place.
 */
static inline bool froglet_queue_push(FrogletPriorityQueue *queue, const FrogletQueueDef *definition, void *entry,
        FrogletStatus *status) {
    if (queue->count == queue->capacity && !froglet_queue_grow(queue, definition, status))
        return false;
    FrogletQueueHead head;
    memcpy(&head, entry, sizeof head);
    head.sequence = queue->next_sequence++;
    memcpy(entry, &head, sizeof head);
    int64_t index = queue->count++;
    while (index > 0) {
        int64_t parent = (index - 1) >> 1;
        char *above = froglet_queue_entry(queue->entries, definition, parent);
        if (!froglet_queue_precedes((const char *)entry, above))
            break;
        memcpy(froglet_queue_entry(queue->entries, definition, index), above, definition->entry_size);
        index = parent;
    }
    memcpy(froglet_queue_entry(queue->entries, definition, index), entry, definition->entry_size);
    return true;
}

/*
 * Takes the root out of a heap of `count` entries, leaving `count - 1`: the last entry sifts down from the
 * root. It never moves while the hole does, because every write lands below its position.
 */
static inline void froglet_queue_sift_out(char *entries, const FrogletQueueDef *definition, int64_t count) {
    int64_t last = count - 1;
    if (last == 0)
        return;
    const char *moved = froglet_queue_entry(entries, definition, last);
    int64_t index = 0;
    while (true) {
        int64_t child = index * 2 + 1;
        if (child >= last)
            break;
        if (child + 1 < last && froglet_queue_precedes(froglet_queue_entry(entries, definition, child + 1),
                froglet_queue_entry(entries, definition, child)))
            child++;
        if (!froglet_queue_precedes(froglet_queue_entry(entries, definition, child), moved))
            break;
        memcpy(froglet_queue_entry(entries, definition, index), froglet_queue_entry(entries, definition, child),
            definition->entry_size);
        index = child;
    }
    memcpy(froglet_queue_entry(entries, definition, index), moved, definition->entry_size);
}

/* `pop` once the caller has read the root's item: the queue lets go of its count of it, and the heap closes. */
static inline void froglet_queue_drop_root(FrogletPriorityQueue *queue, const FrogletQueueDef *definition) {
    froglet_element_release(definition->item, queue->entries + definition->item_offset);
    froglet_queue_sift_out(queue->entries, definition, queue->count);
    queue->count--;
    if (queue->count == 0)
        queue->next_sequence = 0;
}

static inline void froglet_queue_clear(FrogletPriorityQueue *queue, const FrogletQueueDef *definition) {
    if (queue->count == 0)
        return;
    FrogletPriorityQueue held = *queue;
    queue->count = 0;
    queue->next_sequence = 0;
    if (!definition->item->holds_references)
        return;
    /* As froglet_deque_clear. */
    queue->entries = NULL;
    queue->capacity = 0;
    for (int64_t index = 0; index < held.count; index++)
        froglet_element_release(definition->item,
            froglet_queue_entry(held.entries, definition, index) + definition->item_offset);
    if (queue->entries != NULL) {
        froglet_mem_free(held.entries);
        return;
    }
    queue->entries = held.entries;
    queue->capacity = held.capacity;
}

FROGLET_MAYBE_UNUSED static void froglet_release_queue(FrogletPriorityQueue *queue) {
    const FrogletQueueDef *definition = queue->definition;
    if (definition->item->holds_references) {
        int64_t count = queue->count;
        queue->count = 0;
        for (int64_t index = 0; index < count; index++)
            froglet_element_release(definition->item,
                froglet_queue_entry(queue->entries, definition, index) + definition->item_offset);
    }
    froglet_mem_free(queue->entries);
    queue->entries = NULL;
    queue->capacity = 0;
    queue->count = 0;
    if (queue->collector & FROGLET_BUFFERED) {
        queue->collector = FROGLET_BUFFERED | FROGLET_BLACK;
        return;
    }
    froglet_cell_give_back(queue, sizeof(FrogletPriorityQueue));
}

/* ------------------------------------------------------------------------------------------------------
 * Set<T>: FletSet.
 *
 * A map cell whose entries have a key and no value: the native Map's compact ordered table, its hashing and
 * its probing, unchanged. Insertion order is what iteration and display walk; `add` moves the version only
 * when the value was new, `remove` only when it was there, `clear` only when the set was not empty.
 * ------------------------------------------------------------------------------------------------------ */

static inline FrogletValue froglet_set_new(const FrogletMapDef *definition, FrogletStatus *status) {
    FrogletValue value = froglet_map_new(definition, status);
    if (value.kind == FROGLET_MAP)
        value.kind = FROGLET_SET;
    return value;
}

/* 1 when the value was added, 0 when it was already there, -1 on failure. */
static inline int froglet_set_added(FrogletMap *set, int64_t before, int64_t slot) {
    if (slot < 0)
        return -1;
    if (set->count == before)
        return 0;
    froglet_map_touch(set);
    return 1;
}

static inline int froglet_set_add_i64(FrogletMap *set, const FrogletMapDef *definition, int64_t value,
        FrogletStatus *status) {
    int64_t before = set->count;
    return froglet_set_added(set, before, froglet_map_store_slot_i64(set, definition, value, status));
}

static inline int froglet_set_add_text(FrogletMap *set, const FrogletMapDef *definition, FrogletValue value,
        FrogletStatus *status) {
    int64_t before = set->count;
    return froglet_set_added(set, before, froglet_map_store_slot_text(set, definition, value, status));
}

static inline int froglet_set_add_any(FrogletMap *set, const FrogletMapDef *definition, FrogletValue value,
        FrogletStatus *status) {
    int64_t before = set->count;
    return froglet_set_added(set, before, froglet_map_store_slot_any(set, definition, value, status));
}

/* ------------------------------------------------------------------------------------------------------
 * SortedSet<T> and SortedMap<K, V>: FletSortedTable, FletSortedSet, FletSortedMap.
 *
 * The same B+tree as the virtual machine's, node for node: every entry in a leaf, branches holding separator
 * keys, children and each child's entry count; nodes of up to 64 keys or children, split when they overflow
 * (the last leaf keeping all but one key when keys arrive in ascending order), and on removal borrowing from a
 * sibling or merging with one so every node but the root stays half full. Leaves are linked, so iteration is
 * O(1) a key through a cursor, and the counts make the key at a position O(log n) to find.
 *
 * Keys are Ints or Strings — the virtual machine's two families, numbers and Strings, the native backend holding
 * the first as Int keys only — compared as integers or ordinally. A String key is a counted value, and so is a
 * separator that copies one: a branch keeps its own count of every separator, so a key removed from its leaf
 * stays alive while a separator still names it. Values are a map's: Int, Float and Bool as scalars, a String
 * or a value of any kind counted.
 *
 * SortedMap's `set` and indexed store move the version on every store, a new key or a replaced value; a
 * SortedSet's `add` only when the value was new; `remove` only when the key was there; `clear` only when the
 * collection was not empty. An empty collection has no node at all until its first key.
 * ------------------------------------------------------------------------------------------------------ */

#define FROGLET_SORTED_ORDER 64
/* The keys the only leaf of a small tree first has room for: about twice as many each time it is full, then as any leaf. */
#define FROGLET_SORTED_FIRST_ROOM 6
#define FROGLET_SORTED_MINIMUM (FROGLET_SORTED_ORDER / 2)

/* Ordinal order of two strings, by UTF-16 code unit and then by length: string.CompareOrdinal's sign. */
static inline int froglet_text_compare(const FrogletString *a, const FrogletString *b) {
    if (a == b)
        return 0;
    int64_t shorter = a->length < b->length ? a->length : b->length;
    if (!a->wide && !b->wide) {
        int order = shorter > 0 ? memcmp(froglet_text_bytes(a), froglet_text_bytes(b), (size_t)shorter) : 0;
        if (order != 0)
            return order < 0 ? -1 : 1;
    } else {
        for (int64_t index = 0; index < shorter; index++) {
            uint16_t left = froglet_text_unit(a, index);
            uint16_t right = froglet_text_unit(b, index);
            if (left != right)
                return left < right ? -1 : 1;
        }
    }
    return a->length < b->length ? -1 : a->length > b->length ? 1 : 0;
}

typedef struct FrogletSortedDef {
    const char *name;
    /* FROGLET_INTEGER, FROGLET_FLOAT, FROGLET_STRING or FROGLET_MAP_TEXT. */
    uint8_t key_kind;
    /* FROGLET_NULL for a SortedSet; for a SortedMap a map's value kinds. */
    uint8_t value_kind;
    uint16_t key_size;
    uint16_t value_size;
    /* As FrogletMapDef's. */
    bool cyclic;
} FrogletSortedDef;

typedef struct FrogletSortedNode FrogletSortedNode;

/*
 * A node. Its arrays follow the header: a leaf's keys (one more than the order, so it can overflow by one
 * before it splits) and values; a branch's separators, children and children's counts.
 */
struct FrogletSortedNode {
    int32_t count;
    bool leaf;
    /* The keys a leaf has room for, and how far after its first key its values start. */
    uint8_t room;
    uint16_t values;
    int64_t total;
    FrogletSortedNode *next;
    FrogletSortedNode *previous;
};

typedef struct FrogletSortedTree {
    int32_t references;
    int32_t version;
    const FrogletSortedDef *definition;
    /* NULL until the first key. */
    FrogletSortedNode *root;
    FrogletSortedNode *first;
    FrogletSortedNode *last;
    /* The sequential cursor: the position, leaf and slot of the last key read by position, at this version. */
    int64_t cursor_index;
    FrogletSortedNode *cursor_leaf;
    int32_t cursor_version;
    int16_t cursor_slot;
    uint8_t collector;
} FrogletSortedTree;

static inline FrogletSortedTree *froglet_as_sorted(FrogletValue value) {
    return (FrogletSortedTree *)value.payload.reference;
}

static inline char *froglet_sorted_key(FrogletSortedNode *node, const FrogletSortedDef *definition, int64_t index) {
    return (char *)(node + 1) + (size_t)index * definition->key_size;
}

static inline char *froglet_sorted_value(FrogletSortedNode *node, const FrogletSortedDef *definition, int64_t index) {
    return (char *)(node + 1) + node->values + (size_t)index * definition->value_size;
}

static inline FrogletSortedNode **froglet_sorted_children(FrogletSortedNode *node, const FrogletSortedDef *definition) {
    return (FrogletSortedNode **)(void *)((char *)(node + 1) + (size_t)FROGLET_SORTED_ORDER * definition->key_size);
}

static inline int64_t *froglet_sorted_sizes(FrogletSortedNode *node, const FrogletSortedDef *definition) {
    return (int64_t *)(void *)(froglet_sorted_children(node, definition) + FROGLET_SORTED_ORDER + 1);
}

/* Of a leaf with room for so many keys, or, for 0, of a branch. */
static inline size_t froglet_sorted_node_size(const FrogletSortedDef *definition, int room) {
    return room > 0
        ? sizeof(FrogletSortedNode) + (size_t)room * (definition->key_size + definition->value_size)
        : sizeof(FrogletSortedNode) + (size_t)FROGLET_SORTED_ORDER * definition->key_size +
            (size_t)(FROGLET_SORTED_ORDER + 1) * (sizeof(FrogletSortedNode *) + sizeof(int64_t));
}

static inline int64_t froglet_sorted_count(const FrogletSortedTree *tree) {
    return tree->root == NULL ? 0 : tree->root->total;
}

static inline bool froglet_sorted_counted_keys(const FrogletSortedDef *definition) {
    return definition->key_kind == FROGLET_STRING || definition->key_kind == FROGLET_MAP_TEXT;
}

static inline bool froglet_sorted_counted_values(const FrogletSortedDef *definition) {
    return definition->value_kind == FROGLET_STRING || definition->value_kind == FROGLET_MAP_ANY;
}

/*
 * The order of two keys where they lie. Floats are ordered as double.CompareTo orders them, which is FletKeyOrder's
 * order: -0.0 and 0.0 are one key, and NaN — never stored, since storing one fails — is below every number, so a
 * lookup of NaN finds nothing.
 */
static inline int froglet_sorted_compare(const FrogletSortedDef *definition, const void *left, const void *right) {
    if (definition->key_kind == FROGLET_INTEGER) {
        int64_t a;
        int64_t b;
        memcpy(&a, left, sizeof a);
        memcpy(&b, right, sizeof b);
        return (a > b) - (a < b);
    }
    if (definition->key_kind == FROGLET_FLOAT) {
        double a;
        double b;
        memcpy(&a, left, sizeof a);
        memcpy(&b, right, sizeof b);
        if (a < b)
            return -1;
        if (a > b)
            return 1;
        if (a == b)
            return 0;
        return isnan(a) ? (isnan(b) ? 0 : -1) : 1;
    }
    /* A String's cell comes first in a FrogletValue too. */
    const FrogletString *a;
    const FrogletString *b;
    memcpy(&a, left, sizeof a);
    memcpy(&b, right, sizeof b);
    return froglet_text_compare(a, b);
}

/* Takes a count of a key that is about to be stored in a second place; an Int key has none. */
static inline void froglet_sorted_retain_key(const FrogletSortedDef *definition, const void *key) {
    if (froglet_sorted_counted_keys(definition))
        (void)froglet_retain(froglet_part_read(definition->key_kind, (const char *)key));
}

static inline void froglet_sorted_release_key(const FrogletSortedDef *definition, char *key) {
    if (froglet_sorted_counted_keys(definition)) {
        FrogletValue value = froglet_part_read(definition->key_kind, key);
        froglet_part_put(definition->key_kind, key, froglet_null());
        froglet_release_child(value);
    }
}

static inline void froglet_sorted_release_value(const FrogletSortedDef *definition, char *at) {
    if (froglet_sorted_counted_values(definition)) {
        FrogletValue value;
        memcpy(&value, at, sizeof value);
        FrogletValue empty = froglet_null();
        memcpy(at, &empty, sizeof empty);
        froglet_release_child(value);
    }
}

/* A separator written over another: the branch takes a count of the new key and lets go of the old one. */
static inline void froglet_sorted_set_separator(FrogletSortedNode *branch, const FrogletSortedDef *definition,
        int64_t index, const void *key) {
    froglet_sorted_retain_key(definition, key);
    froglet_sorted_release_key(definition, froglet_sorted_key(branch, definition, index));
    memcpy(froglet_sorted_key(branch, definition, index), key, definition->key_size);
}

static inline FrogletValue froglet_sorted_new(const FrogletSortedDef *definition, uint8_t kind, FrogletStatus *status) {
    froglet_family_used(kind, kind == FROGLET_SORTED_SET ? &froglet_family_sorted_set : &froglet_family_sorted_map);
    FrogletSortedTree *tree = (FrogletSortedTree *)froglet_cell_take(sizeof(FrogletSortedTree), definition->name, status);
    if (tree == NULL)
        return froglet_null();
    tree->references = 1;
    tree->version = 0;
    tree->definition = definition;
    tree->root = NULL;
    tree->first = NULL;
    tree->last = NULL;
    tree->cursor_index = -1;
    tree->cursor_leaf = NULL;
    tree->cursor_slot = 0;
    tree->cursor_version = 0;
    tree->collector = 0;
    return froglet_collection_marked(tree, kind, definition->cyclic);
}

/* A leaf with room for so many keys, or, for 0, a branch. */
static inline FrogletSortedNode *froglet_sorted_node_new(const FrogletSortedDef *definition, int room,
        FrogletStatus *status) {
    size_t size = froglet_sorted_node_size(definition, room);
    FrogletSortedNode *node = (FrogletSortedNode *)froglet_mem_calloc(1, size);
    if (node == NULL) {
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A Froglet sorted collection could not grow.");
        return NULL;
    }
    FROGLET_ON_ALLOCATE(size);
    node->leaf = room > 0;
    node->room = (uint8_t)room;
    node->values = (uint16_t)((size_t)room * definition->key_size);
    return node;
}

/* The first position whose key is not below the probe. */
static inline int64_t froglet_sorted_lower_bound(FrogletSortedNode *node, const FrogletSortedDef *definition,
        int64_t count, const void *probe) {
    int64_t low = 0;
    int64_t high = count;
    while (low < high) {
        int64_t middle = (low + high) >> 1;
        if (froglet_sorted_compare(definition, froglet_sorted_key(node, definition, middle), probe) < 0)
            low = middle + 1;
        else
            high = middle;
    }
    return low;
}

/* The first position whose key is above the probe: in a branch, the child that holds it. */
static inline int64_t froglet_sorted_upper_bound(FrogletSortedNode *node, const FrogletSortedDef *definition,
        int64_t count, const void *probe) {
    int64_t low = 0;
    int64_t high = count;
    while (low < high) {
        int64_t middle = (low + high) >> 1;
        if (froglet_sorted_compare(definition, froglet_sorted_key(node, definition, middle), probe) <= 0)
            low = middle + 1;
        else
            high = middle;
    }
    return low;
}

static inline FrogletSortedNode *froglet_sorted_find_leaf(const FrogletSortedTree *tree,
        const FrogletSortedDef *definition, const void *key) {
    FrogletSortedNode *node = tree->root;
    while (!node->leaf)
        node = froglet_sorted_children(node, definition)[froglet_sorted_upper_bound(node, definition, node->count - 1, key)];
    return node;
}

/* The slot of a key in its leaf, or -1 with *leaf NULL when it is not there. */
static inline int64_t froglet_sorted_find(const FrogletSortedTree *tree, const FrogletSortedDef *definition,
        const void *key, FrogletSortedNode **leaf) {
    *leaf = NULL;
    if (froglet_sorted_count(tree) == 0)
        return -1;
    FrogletSortedNode *found = froglet_sorted_find_leaf(tree, definition, key);
    int64_t index = froglet_sorted_lower_bound(found, definition, found->count, key);
    if (index < found->count && froglet_sorted_compare(definition, froglet_sorted_key(found, definition, index), key) == 0) {
        *leaf = found;
        return index;
    }
    return -1;
}

/* `contains` and `containsKey`. */
static inline bool froglet_sorted_contains(const FrogletSortedTree *tree, const FrogletSortedDef *definition,
        const void *key) {
    FrogletSortedNode *leaf;
    return froglet_sorted_find(tree, definition, key, &leaf) >= 0;
}

/* The value a key maps to, where it lies, or NULL when the key is not there. */
static inline char *froglet_sorted_lookup(const FrogletSortedTree *tree, const FrogletSortedDef *definition,
        const void *key) {
    FrogletSortedNode *leaf;
    int64_t index = froglet_sorted_find(tree, definition, key, &leaf);
    return index < 0 ? NULL : froglet_sorted_value(leaf, definition, index);
}

typedef struct FrogletSortedSplit {
    FrogletSortedNode *right;
    /* The separator moving up, with the count it carries. */
    char separator[16];
    /* The value another was stored over, let go once the tree is whole: that can call the program back, which can use the tree. */
    FrogletValue old;
} FrogletSortedSplit;

FROGLET_MAYBE_UNUSED static int64_t froglet_sorted_sum_sizes(FrogletSortedNode *branch, const FrogletSortedDef *definition) {
    int64_t total = 0;
    for (int32_t index = 0; index < branch->count; index++)
        total += froglet_sorted_sizes(branch, definition)[index];
    return total;
}

/*
 * Splits a leaf that overflowed. A split normally halves it; when keys arrive in ascending order — an append to
 * the last leaf — the left leaf keeps all but one key, so a sequential load fills its leaves. The separator is
 * the right leaf's first key, which the parent takes a count of.
 */
FROGLET_MAYBE_UNUSED static bool froglet_sorted_split_leaf(FrogletSortedTree *tree, FrogletSortedNode *leaf,
        const FrogletSortedDef *definition, bool appending, FrogletSortedSplit *split, FrogletStatus *status) {
    FrogletSortedNode *right = froglet_sorted_node_new(definition, FROGLET_SORTED_ORDER + 1, status);
    if (right == NULL)
        return false;
    int32_t keep = appending ? leaf->count - 1 : leaf->count / 2;
    right->count = leaf->count - keep;
    memcpy(froglet_sorted_key(right, definition, 0), froglet_sorted_key(leaf, definition, keep),
        (size_t)right->count * definition->key_size);
    if (definition->value_size > 0)
        memcpy(froglet_sorted_value(right, definition, 0), froglet_sorted_value(leaf, definition, keep),
            (size_t)right->count * definition->value_size);
    leaf->count = keep;
    leaf->total = keep;
    right->total = right->count;
    right->next = leaf->next;
    right->previous = leaf;
    if (leaf->next != NULL)
        leaf->next->previous = right;
    else
        tree->last = right;
    leaf->next = right;
    split->right = right;
    memcpy(split->separator, froglet_sorted_key(right, definition, 0), definition->key_size);
    froglet_sorted_retain_key(definition, split->separator);
    return true;
}

/* Splits a branch that overflowed: the separator between the halves moves up, its count with it. */
FROGLET_MAYBE_UNUSED static bool froglet_sorted_split_branch(FrogletSortedNode *branch, const FrogletSortedDef *definition,
        FrogletSortedSplit *split, FrogletStatus *status) {
    FrogletSortedNode *right = froglet_sorted_node_new(definition, 0, status);
    if (right == NULL)
        return false;
    int32_t keep = branch->count / 2;
    right->count = branch->count - keep;
    memcpy(split->separator, froglet_sorted_key(branch, definition, keep - 1), definition->key_size);
    memcpy(froglet_sorted_children(right, definition), froglet_sorted_children(branch, definition) + keep,
        (size_t)right->count * sizeof(FrogletSortedNode *));
    memcpy(froglet_sorted_sizes(right, definition), froglet_sorted_sizes(branch, definition) + keep,
        (size_t)right->count * sizeof(int64_t));
    memcpy(froglet_sorted_key(right, definition, 0), froglet_sorted_key(branch, definition, keep),
        (size_t)(right->count - 1) * definition->key_size);
    branch->count = keep;
    branch->total = froglet_sorted_sum_sizes(branch, definition);
    right->total = froglet_sorted_sum_sizes(right, definition);
    split->right = right;
    return true;
}

/*
 * Stores a key below a node: -1 on failure, 0 when the key was there, 1 when it was added. A new key is
 * written with the value at `value` — whose count, if it has one, the tree takes; a key already there gets
 * the value when `replace`, its old one in `split->old`, and otherwise the caller keeps it. `split->right` is set when
 * the node split.
 */
FROGLET_MAYBE_UNUSED static int froglet_sorted_insert(FrogletSortedTree *tree, FrogletSortedNode *node, const FrogletSortedDef *definition,
        const void *key, const void *value, bool replace, FrogletSortedSplit *split, FrogletStatus *status) {
    split->right = NULL;
    split->old = froglet_null();
    if (node->leaf) {
        int64_t index = froglet_sorted_lower_bound(node, definition, node->count, key);
        if (index < node->count && froglet_sorted_compare(definition, froglet_sorted_key(node, definition, index), key) == 0) {
            if (replace && definition->value_size > 0) {
                if (froglet_sorted_counted_values(definition))
                    memcpy(&split->old, froglet_sorted_value(node, definition, index), sizeof split->old);
                memcpy(froglet_sorted_value(node, definition, index), value, definition->value_size);
            }
            return 0;
        }
        memmove(froglet_sorted_key(node, definition, index + 1), froglet_sorted_key(node, definition, index),
            (size_t)(node->count - index) * definition->key_size);
        memcpy(froglet_sorted_key(node, definition, index), key, definition->key_size);
        froglet_sorted_retain_key(definition, key);
        if (definition->value_size > 0) {
            memmove(froglet_sorted_value(node, definition, index + 1), froglet_sorted_value(node, definition, index),
                (size_t)(node->count - index) * definition->value_size);
            memcpy(froglet_sorted_value(node, definition, index), value, definition->value_size);
        }
        node->count++;
        node->total = node->count;
        if (node->count > FROGLET_SORTED_ORDER &&
                !froglet_sorted_split_leaf(tree, node, definition, node->next == NULL && index == node->count - 1, split,
                    status))
            return -1;
        return 1;
    }

    int64_t child = froglet_sorted_upper_bound(node, definition, node->count - 1, key);
    FrogletSortedSplit below;
    int added = froglet_sorted_insert(tree, froglet_sorted_children(node, definition)[child], definition, key, value,
        replace, &below, status);
    split->old = below.old;
    if (added < 0)
        return -1;
    if (added > 0) {
        froglet_sorted_sizes(node, definition)[child]++;
        node->total++;
    }
    if (below.right == NULL)
        return added;

    FrogletSortedNode **children = froglet_sorted_children(node, definition);
    int64_t *sizes = froglet_sorted_sizes(node, definition);
    memmove(froglet_sorted_key(node, definition, child + 1), froglet_sorted_key(node, definition, child),
        (size_t)(node->count - 1 - child) * definition->key_size);
    memmove(children + child + 2, children + child + 1, (size_t)(node->count - child - 1) * sizeof *children);
    memmove(sizes + child + 2, sizes + child + 1, (size_t)(node->count - child - 1) * sizeof *sizes);
    memcpy(froglet_sorted_key(node, definition, child), below.separator, definition->key_size);
    children[child + 1] = below.right;
    sizes[child] = children[child]->total;
    sizes[child + 1] = below.right->total;
    node->count++;
    if (node->count > FROGLET_SORTED_ORDER && !froglet_sorted_split_branch(node, definition, split, status))
        return -1;
    return added;
}

/* Makes the only leaf of a tree, there or not yet, one with room for another key. */
FROGLET_MAYBE_UNUSED static bool froglet_sorted_grow_leaf(FrogletSortedTree *tree, const FrogletSortedDef *definition,
        FrogletStatus *status) {
    FrogletSortedNode *leaf = tree->root;
    int room = leaf == NULL ? FROGLET_SORTED_FIRST_ROOM : leaf->room * 2 + 2;
    FrogletSortedNode *larger = froglet_sorted_node_new(definition,
        room > FROGLET_SORTED_MINIMUM ? FROGLET_SORTED_ORDER + 1 : room, status);
    if (larger == NULL)
        return false;
    if (leaf != NULL) {
        larger->count = leaf->count;
        larger->total = leaf->total;
        memcpy(froglet_sorted_key(larger, definition, 0), froglet_sorted_key(leaf, definition, 0),
            (size_t)leaf->count * definition->key_size);
        if (definition->value_size > 0)
            memcpy(froglet_sorted_value(larger, definition, 0), froglet_sorted_value(leaf, definition, 0),
                (size_t)leaf->count * definition->value_size);
        froglet_mem_free(leaf);
    }
    tree->root = tree->first = tree->last = larger;
    tree->cursor_leaf = NULL;
    return true;
}

/* Stores a key into the tree, as froglet_sorted_insert does below a node, growing a root when it splits. `old`: the value it
 * was stored over, or null, for the caller to let go last. */
FROGLET_MAYBE_UNUSED static int froglet_sorted_store(FrogletSortedTree *tree, const FrogletSortedDef *definition, const void *key,
        const void *value, bool replace, FrogletValue *old, FrogletStatus *status) {
    if ((tree->root == NULL || (tree->root->leaf && tree->root->count == tree->root->room)) &&
            !froglet_sorted_grow_leaf(tree, definition, status))
        return -1;
    FrogletSortedSplit split;
    int added = froglet_sorted_insert(tree, tree->root, definition, key, value, replace, &split, status);
    *old = split.old;
    if (added < 0)
        return -1;
    if (added > 0)
        tree->cursor_leaf = NULL;
    if (split.right != NULL) {
        FrogletSortedNode *root = froglet_sorted_node_new(definition, 0, status);
        if (root == NULL)
            return -1;
        froglet_sorted_children(root, definition)[0] = tree->root;
        froglet_sorted_children(root, definition)[1] = split.right;
        froglet_sorted_sizes(root, definition)[0] = tree->root->total;
        froglet_sorted_sizes(root, definition)[1] = split.right->total;
        memcpy(froglet_sorted_key(root, definition, 0), split.separator, definition->key_size);
        root->count = 2;
        root->total = tree->root->total + split.right->total;
        tree->root = root;
    }
    return added;
}

/* SortedMap's `set` and indexed store: every store moves the version. `value`'s count is handed over. */
static inline bool froglet_sorted_map_set(FrogletSortedTree *tree, const FrogletSortedDef *definition,
        const void *key, const void *value, FrogletStatus *status) {
    FrogletValue old;
    if (froglet_sorted_store(tree, definition, key, value, true, &old, status) < 0)
        return false;
    froglet_version_touch(&tree->version);
    froglet_release_child(old);
    return true;
}

/* SortedSet's `add`: 1 when the value was new, which alone moves the version; 0 when it was there; -1. */
static inline int froglet_sorted_set_add(FrogletSortedTree *tree, const FrogletSortedDef *definition,
        const void *key, FrogletStatus *status) {
    FrogletValue none;
    int added = froglet_sorted_store(tree, definition, key, NULL, false, &none, status);
    if (added > 0)
        froglet_version_touch(&tree->version);
    return added;
}

FROGLET_MAYBE_UNUSED static void froglet_sorted_borrow_left(FrogletSortedNode *parent, const FrogletSortedDef *definition, int64_t child,
        FrogletSortedNode *left, FrogletSortedNode *node) {
    int64_t *sizes = froglet_sorted_sizes(parent, definition);
    if (node->leaf) {
        memmove(froglet_sorted_key(node, definition, 1), froglet_sorted_key(node, definition, 0),
            (size_t)node->count * definition->key_size);
        memcpy(froglet_sorted_key(node, definition, 0), froglet_sorted_key(left, definition, left->count - 1),
            definition->key_size);
        if (definition->value_size > 0) {
            memmove(froglet_sorted_value(node, definition, 1), froglet_sorted_value(node, definition, 0),
                (size_t)node->count * definition->value_size);
            memcpy(froglet_sorted_value(node, definition, 0), froglet_sorted_value(left, definition, left->count - 1),
                definition->value_size);
        }
        left->count--;
        node->count++;
        left->total = left->count;
        node->total = node->count;
        froglet_sorted_set_separator(parent, definition, child - 1, froglet_sorted_key(node, definition, 0));
        sizes[child - 1]--;
        sizes[child]++;
        return;
    }
    FrogletSortedNode **children = froglet_sorted_children(node, definition);
    int64_t *nodeSizes = froglet_sorted_sizes(node, definition);
    int64_t moved = froglet_sorted_sizes(left, definition)[left->count - 1];
    memmove(children + 1, children, (size_t)node->count * sizeof *children);
    memmove(nodeSizes + 1, nodeSizes, (size_t)node->count * sizeof *nodeSizes);
    memmove(froglet_sorted_key(node, definition, 1), froglet_sorted_key(node, definition, 0),
        (size_t)(node->count - 1) * definition->key_size);
    children[0] = froglet_sorted_children(left, definition)[left->count - 1];
    nodeSizes[0] = moved;
    /* The parent's separator moves down and the left sibling's last one moves up, each with its count. */
    memcpy(froglet_sorted_key(node, definition, 0), froglet_sorted_key(parent, definition, child - 1),
        definition->key_size);
    memcpy(froglet_sorted_key(parent, definition, child - 1), froglet_sorted_key(left, definition, left->count - 2),
        definition->key_size);
    left->count--;
    node->count++;
    left->total -= moved;
    node->total += moved;
    sizes[child - 1] -= moved;
    sizes[child] += moved;
}

FROGLET_MAYBE_UNUSED static void froglet_sorted_borrow_right(FrogletSortedNode *parent, const FrogletSortedDef *definition, int64_t child,
        FrogletSortedNode *node, FrogletSortedNode *right) {
    int64_t *sizes = froglet_sorted_sizes(parent, definition);
    if (node->leaf) {
        memcpy(froglet_sorted_key(node, definition, node->count), froglet_sorted_key(right, definition, 0),
            definition->key_size);
        if (definition->value_size > 0)
            memcpy(froglet_sorted_value(node, definition, node->count), froglet_sorted_value(right, definition, 0),
                definition->value_size);
        node->count++;
        memmove(froglet_sorted_key(right, definition, 0), froglet_sorted_key(right, definition, 1),
            (size_t)(right->count - 1) * definition->key_size);
        if (definition->value_size > 0)
            memmove(froglet_sorted_value(right, definition, 0), froglet_sorted_value(right, definition, 1),
                (size_t)(right->count - 1) * definition->value_size);
        right->count--;
        right->total = right->count;
        node->total = node->count;
        froglet_sorted_set_separator(parent, definition, child, froglet_sorted_key(right, definition, 0));
        sizes[child]++;
        sizes[child + 1]--;
        return;
    }
    FrogletSortedNode **giverChildren = froglet_sorted_children(right, definition);
    int64_t *giverSizes = froglet_sorted_sizes(right, definition);
    int64_t moved = giverSizes[0];
    froglet_sorted_children(node, definition)[node->count] = giverChildren[0];
    froglet_sorted_sizes(node, definition)[node->count] = moved;
    memcpy(froglet_sorted_key(node, definition, node->count - 1), froglet_sorted_key(parent, definition, child),
        definition->key_size);
    memcpy(froglet_sorted_key(parent, definition, child), froglet_sorted_key(right, definition, 0), definition->key_size);
    memmove(giverChildren, giverChildren + 1, (size_t)(right->count - 1) * sizeof *giverChildren);
    memmove(giverSizes, giverSizes + 1, (size_t)(right->count - 1) * sizeof *giverSizes);
    memmove(froglet_sorted_key(right, definition, 0), froglet_sorted_key(right, definition, 1),
        (size_t)(right->count - 2) * definition->key_size);
    right->count--;
    node->count++;
    right->total -= moved;
    node->total += moved;
    sizes[child] += moved;
    sizes[child + 1] -= moved;
}

/* Merges the child at `position + 1` into the one at `position`, and drops the separator between them. */
FROGLET_MAYBE_UNUSED static void froglet_sorted_merge(FrogletSortedTree *tree, FrogletSortedNode *parent, const FrogletSortedDef *definition,
        int64_t position) {
    FrogletSortedNode **parentChildren = froglet_sorted_children(parent, definition);
    int64_t *parentSizes = froglet_sorted_sizes(parent, definition);
    FrogletSortedNode *left = parentChildren[position];
    FrogletSortedNode *right = parentChildren[position + 1];
    if (left->leaf) {
        memcpy(froglet_sorted_key(left, definition, left->count), froglet_sorted_key(right, definition, 0),
            (size_t)right->count * definition->key_size);
        if (definition->value_size > 0)
            memcpy(froglet_sorted_value(left, definition, left->count), froglet_sorted_value(right, definition, 0),
                (size_t)right->count * definition->value_size);
        left->count += right->count;
        left->total = left->count;
        left->next = right->next;
        if (right->next != NULL)
            right->next->previous = left;
        else
            tree->last = left;
        /* A leaf merge drops the separator: the parent lets go of its count. */
        froglet_sorted_release_key(definition, froglet_sorted_key(parent, definition, position));
    } else {
        /* A branch merge moves the separator down into the left branch, its count with it. */
        memcpy(froglet_sorted_key(left, definition, left->count - 1), froglet_sorted_key(parent, definition, position),
            definition->key_size);
        memcpy(froglet_sorted_key(left, definition, left->count), froglet_sorted_key(right, definition, 0),
            (size_t)(right->count - 1) * definition->key_size);
        memcpy(froglet_sorted_children(left, definition) + left->count, froglet_sorted_children(right, definition),
            (size_t)right->count * sizeof(FrogletSortedNode *));
        memcpy(froglet_sorted_sizes(left, definition) + left->count, froglet_sorted_sizes(right, definition),
            (size_t)right->count * sizeof(int64_t));
        left->count += right->count;
        left->total += right->total;
    }
    froglet_mem_free(right);
    parentSizes[position] += parentSizes[position + 1];
    memmove(froglet_sorted_key(parent, definition, position), froglet_sorted_key(parent, definition, position + 1),
        (size_t)(parent->count - 2 - position) * definition->key_size);
    memmove(parentChildren + position + 1, parentChildren + position + 2,
        (size_t)(parent->count - position - 2) * sizeof *parentChildren);
    memmove(parentSizes + position + 1, parentSizes + position + 2,
        (size_t)(parent->count - position - 2) * sizeof *parentSizes);
    parent->count--;
}

FROGLET_MAYBE_UNUSED static void froglet_sorted_rebalance(FrogletSortedTree *tree, FrogletSortedNode *parent,
        const FrogletSortedDef *definition, int64_t child) {
    FrogletSortedNode **children = froglet_sorted_children(parent, definition);
    FrogletSortedNode *node = children[child];
    FrogletSortedNode *left = child > 0 ? children[child - 1] : NULL;
    FrogletSortedNode *right = child + 1 < parent->count ? children[child + 1] : NULL;
    if (left != NULL && left->count > FROGLET_SORTED_MINIMUM)
        froglet_sorted_borrow_left(parent, definition, child, left, node);
    else if (right != NULL && right->count > FROGLET_SORTED_MINIMUM)
        froglet_sorted_borrow_right(parent, definition, child, node, right);
    else if (left != NULL)
        froglet_sorted_merge(tree, parent, definition, child - 1);
    else if (right != NULL)
        froglet_sorted_merge(tree, parent, definition, child);
}

/* `old`: the value it had, which the caller lets go once the tree is whole. A key is a String at most, whose end calls nothing. */
FROGLET_MAYBE_UNUSED static bool froglet_sorted_remove_below(FrogletSortedTree *tree, FrogletSortedNode *node,
        const FrogletSortedDef *definition, const void *key, FrogletValue *old) {
    if (node->leaf) {
        int64_t index = froglet_sorted_lower_bound(node, definition, node->count, key);
        if (index >= node->count || froglet_sorted_compare(definition, froglet_sorted_key(node, definition, index), key) != 0)
            return false;
        froglet_sorted_release_key(definition, froglet_sorted_key(node, definition, index));
        memmove(froglet_sorted_key(node, definition, index), froglet_sorted_key(node, definition, index + 1),
            (size_t)(node->count - index - 1) * definition->key_size);
        if (definition->value_size > 0) {
            if (froglet_sorted_counted_values(definition))
                memcpy(old, froglet_sorted_value(node, definition, index), sizeof *old);
            memmove(froglet_sorted_value(node, definition, index), froglet_sorted_value(node, definition, index + 1),
                (size_t)(node->count - index - 1) * definition->value_size);
        }
        node->count--;
        node->total = node->count;
        return true;
    }
    int64_t child = froglet_sorted_upper_bound(node, definition, node->count - 1, key);
    if (!froglet_sorted_remove_below(tree, froglet_sorted_children(node, definition)[child], definition, key, old))
        return false;
    froglet_sorted_sizes(node, definition)[child]--;
    node->total--;
    if (froglet_sorted_children(node, definition)[child]->count < FROGLET_SORTED_MINIMUM)
        froglet_sorted_rebalance(tree, node, definition, child);
    return true;
}

/* `remove`: whether the key was there; the version moves only then. */
static inline bool froglet_sorted_remove(FrogletSortedTree *tree, const FrogletSortedDef *definition, const void *key) {
    FrogletValue old = froglet_null();
    if (froglet_sorted_count(tree) == 0 || !froglet_sorted_remove_below(tree, tree->root, definition, key, &old))
        return false;
    if (!tree->root->leaf && tree->root->count == 1) {
        FrogletSortedNode *only = froglet_sorted_children(tree->root, definition)[0];
        froglet_mem_free(tree->root);
        tree->root = only;
    }
    tree->cursor_leaf = NULL;
    froglet_version_touch(&tree->version);
    froglet_release_child(old);
    return true;
}

/* Frees a node and everything below it, letting go of the keys, values and separators it counts. */
FROGLET_MAYBE_UNUSED static void froglet_sorted_free_node(FrogletSortedNode *node, const FrogletSortedDef *definition) {
    if (node->leaf) {
        for (int32_t index = 0; index < node->count; index++) {
            froglet_sorted_release_key(definition, froglet_sorted_key(node, definition, index));
            if (definition->value_size > 0)
                froglet_sorted_release_value(definition, froglet_sorted_value(node, definition, index));
        }
    } else {
        for (int32_t index = 0; index < node->count; index++) {
            if (index + 1 < node->count)
                froglet_sorted_release_key(definition, froglet_sorted_key(node, definition, index));
            froglet_sorted_free_node(froglet_sorted_children(node, definition)[index], definition);
        }
    }
    froglet_mem_free(node);
}

/* `clear`: everything dropped, and the version moved only when there was something to drop. */
static inline void froglet_sorted_clear(FrogletSortedTree *tree, const FrogletSortedDef *definition) {
    if (froglet_sorted_count(tree) == 0)
        return;
    FrogletSortedNode *root = tree->root;
    tree->root = tree->first = tree->last = NULL;
    tree->cursor_leaf = NULL;
    froglet_version_touch(&tree->version);
    froglet_sorted_free_node(root, definition);
}

/* `first` and `last`, the smallest and largest key, where they lie. The caller checked the tree is not empty. */
static inline char *froglet_sorted_first(const FrogletSortedTree *tree, const FrogletSortedDef *definition) {
    FrogletSortedNode *leaf = tree->first;
    while (leaf->count == 0)
        leaf = leaf->next;
    return froglet_sorted_key(leaf, definition, 0);
}

static inline char *froglet_sorted_last(const FrogletSortedTree *tree, const FrogletSortedDef *definition) {
    FrogletSortedNode *leaf = tree->last;
    while (leaf->count == 0)
        leaf = leaf->previous;
    return froglet_sorted_key(leaf, definition, leaf->count - 1);
}

/* `floor`: the greatest key not above the probe, where it lies, or NULL. */
static inline char *froglet_sorted_floor(const FrogletSortedTree *tree, const FrogletSortedDef *definition,
        const void *key) {
    if (froglet_sorted_count(tree) == 0)
        return NULL;
    FrogletSortedNode *leaf = froglet_sorted_find_leaf(tree, definition, key);
    int64_t index = froglet_sorted_upper_bound(leaf, definition, leaf->count, key) - 1;
    if (index >= 0)
        return froglet_sorted_key(leaf, definition, index);
    FrogletSortedNode *previous = leaf->previous;
    while (previous != NULL && previous->count == 0)
        previous = previous->previous;
    return previous == NULL ? NULL : froglet_sorted_key(previous, definition, previous->count - 1);
}

/* `ceiling`: the least key not below the probe, where it lies, or NULL. */
static inline char *froglet_sorted_ceiling(const FrogletSortedTree *tree, const FrogletSortedDef *definition,
        const void *key) {
    if (froglet_sorted_count(tree) == 0)
        return NULL;
    FrogletSortedNode *leaf = froglet_sorted_find_leaf(tree, definition, key);
    int64_t index = froglet_sorted_lower_bound(leaf, definition, leaf->count, key);
    if (index < leaf->count)
        return froglet_sorted_key(leaf, definition, index);
    FrogletSortedNode *next = leaf->next;
    while (next != NULL && next->count == 0)
        next = next->next;
    return next == NULL ? NULL : froglet_sorted_key(next, definition, 0);
}

/*
 * The key at a position in ascending order, where it lies; the caller checked the position. A read right
 * after the previous one advances the cursor along the leaves in O(1), as GetKeyAt does; any other position
 * is found through the counts.
 */
static inline char *froglet_sorted_key_at(FrogletSortedTree *tree, const FrogletSortedDef *definition, int64_t index) {
    if (tree->cursor_leaf != NULL && tree->cursor_version == tree->version && index == tree->cursor_index + 1) {
        tree->cursor_slot++;
        while (tree->cursor_slot >= tree->cursor_leaf->count) {
            tree->cursor_leaf = tree->cursor_leaf->next;
            tree->cursor_slot = 0;
        }
    } else {
        FrogletSortedNode *node = tree->root;
        int64_t remaining = index;
        while (!node->leaf) {
            int64_t *sizes = froglet_sorted_sizes(node, definition);
            int32_t child = 0;
            while (remaining >= sizes[child])
                remaining -= sizes[child++];
            node = froglet_sorted_children(node, definition)[child];
        }
        tree->cursor_leaf = node;
        tree->cursor_slot = (int16_t)remaining;
    }
    tree->cursor_index = index;
    tree->cursor_version = tree->version;
    return froglet_sorted_key(tree->cursor_leaf, definition, tree->cursor_slot);
}

/* The value beside the key the cursor reads, for an entry read by position. */
static inline char *froglet_sorted_cursor_value(const FrogletSortedTree *tree, const FrogletSortedDef *definition) {
    return froglet_sorted_value(tree->cursor_leaf, definition, tree->cursor_slot);
}

/*
 * The value of the entry at a position, where it lies; the caller checked the position. Right after the key at
 * the same position was read (for (key, value in sorted)), the cursor is already there; otherwise it moves as
 * froglet_sorted_key_at moves it.
 */
static inline char *froglet_sorted_value_at(FrogletSortedTree *tree, const FrogletSortedDef *definition, int64_t index) {
    if (tree->cursor_leaf == NULL || tree->cursor_version != tree->version || index != tree->cursor_index)
        (void)froglet_sorted_key_at(tree, definition, index);
    return froglet_sorted_cursor_value(tree, definition);
}

FROGLET_MAYBE_UNUSED static void froglet_release_sorted(FrogletSortedTree *tree) {
    if (tree->root != NULL) {
        FrogletSortedNode *root = tree->root;
        tree->root = tree->first = tree->last = NULL;
        froglet_sorted_free_node(root, tree->definition);
    }
    tree->cursor_leaf = NULL;
    if (tree->collector & FROGLET_BUFFERED) {
        tree->collector = FROGLET_BUFFERED | FROGLET_BLACK;
        return;
    }
    froglet_cell_give_back(tree, sizeof(FrogletSortedTree));
}

/* ------------------------------------------------------------------------------------------------------
 * Element reading and comparing, for the persistent collections' equality and hashing.
 * ------------------------------------------------------------------------------------------------------ */

/* Whether two stored elements are equal as FletValue.Equals compares them: records field by field where they lie. */
static inline bool froglet_elements_equal(const FrogletListDef *definition, const char *a, const char *b) {
    if (definition->element_kind == FROGLET_RECORD)
        return froglet_typed_payload_equals(definition->record, a, b);
    if (definition->holds_references)
        return froglet_equals(froglet_element_lent(definition, a), froglet_element_lent(definition, b));
    FrogletFieldSlot slot = { 0, definition->element_kind, NULL };
    return froglet_equals(froglet_slot_read_at(a, &slot), froglet_slot_read_at(b, &slot));
}

FROGLET_MAYBE_UNUSED static uint64_t froglet_hash_mix(FrogletValue value);
FROGLET_MAYBE_UNUSED static uint64_t froglet_hash_members(const FrogletRecordDef *definition, const char *members);

/* A stored element's hash, consistent with froglet_elements_equal. */
static inline uint64_t froglet_element_hash(const FrogletListDef *definition, const char *at) {
    if (definition->element_kind == FROGLET_RECORD)
        return froglet_hash_members(definition->record, at);
    if (definition->holds_references)
        return froglet_hash_mix(froglet_element_lent(definition, at));
    FrogletFieldSlot slot = { 0, definition->element_kind, NULL };
    return froglet_hash_mix(froglet_slot_read_at(at, &slot));
}

/* ------------------------------------------------------------------------------------------------------
 * PersistentList<T>: FletPersistentList.
 *
 * Clojure's persistent vector: a 32-way trie of shared nodes and a tail of up to 32 elements kept out of it, so
 * `add` copies at most the tail and the path to it, `set` the path to one element, and reading an element walks
 * log32 n levels. Every node is reference counted: a new list takes a count of each node it shares with the
 * list it was made from, and a node is freed, with what it holds, when the last list using it goes.
 *
 * A persistent list is a value: it compares and hashes by its elements, in order. Its version never moves.
 * One node's count of an element stands for every list that shares the node. In a program where a persistent collection
 * can be on a cycle (froglet_persistent_cycles), a node that holds values of any kind, or leads to one that does, is
 * therefore a cell of its own for the cycle collector: each list and each node above holds a count of it. A node whose
 * count drops without reaching zero is remembered, as any cell is: the list that let go of it may have been what kept a
 * cycle through it alive.
 * ------------------------------------------------------------------------------------------------------ */

#define FROGLET_VECTOR_BITS 5
#define FROGLET_VECTOR_WIDTH 32
#define FROGLET_VECTOR_MASK 31

typedef struct FrogletVectorNode FrogletVectorNode;

/* A node: a leaf's elements, or a branch's children, follow the header. */
struct FrogletVectorNode {
    int32_t references;
    /* A leaf's elements in use; a branch keeps NULL in the children it does not have. */
    uint8_t count;
    /* The elements a leaf has room for: 32, or fewer where it is a tail. */
    uint8_t room;
    /* 0 a branch, 1 a leaf, 2 one whose elements are values of any kind. */
    uint8_t leaf;
    /* The cycle collector's state. */
    uint8_t collector;
};

typedef struct FrogletPersistentList {
    int32_t references;
    int32_t reserved;
    const FrogletListDef *definition;
    int64_t count;
    int32_t shift;
    uint8_t collector;
    /* NULL while every element is in the tail. */
    FrogletVectorNode *root;
    /* NULL for the empty list. */
    FrogletVectorNode *tail;
} FrogletPersistentList;

static inline FrogletPersistentList *froglet_as_vector(FrogletValue value) {
    return (FrogletPersistentList *)value.payload.reference;
}

static inline char *froglet_vector_elements(FrogletVectorNode *node) { return (char *)(node + 1); }

static inline FrogletVectorNode **froglet_vector_children(FrogletVectorNode *node) {
    return (FrogletVectorNode **)(void *)(node + 1);
}

/* The room a tail of so many elements is given: 3, 7 or 15, which with the header fill a block of a power of two, or 32. */
static inline int froglet_vector_room(int count) {
    return count <= 3 ? 3 : count <= 7 ? 7 : count <= 15 ? 15 : FROGLET_VECTOR_WIDTH;
}

/* A leaf with room for so many elements, none in it yet, or, for 0, a branch without a child. */
static inline FrogletVectorNode *froglet_vector_node_new(const FrogletListDef *definition, int room,
        FrogletStatus *status) {
    size_t size = sizeof(FrogletVectorNode) +
        (room > 0 ? (size_t)room * definition->element_size : FROGLET_VECTOR_WIDTH * sizeof(FrogletVectorNode *));
    FrogletVectorNode *node = (FrogletVectorNode *)froglet_mem_alloc(size);
    if (node == NULL) {
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A Froglet persistent list could not be allocated.");
        return NULL;
    }
    FROGLET_ON_ALLOCATE(size);
    node->references = 1;
    node->count = 0;
    node->room = (uint8_t)room;
    node->leaf = room == 0 ? 0 : definition->holds_references ? 2 : 1;
    node->collector = 0;
    if (room == 0)
        memset(node + 1, 0, FROGLET_VECTOR_WIDTH * sizeof(FrogletVectorNode *));
    return node;
}

static inline FrogletVectorNode *froglet_vector_node_retain(FrogletVectorNode *node) {
    if (node != NULL)
        node->references++;
    return node;
}

/* Lets go of a node; the last list using it frees it, and what it holds. */
FROGLET_MAYBE_UNUSED static void froglet_vector_node_release(FrogletVectorNode *node, const FrogletListDef *definition) {
    if (node == NULL)
        return;
    if (--node->references > 0) {
        if (definition->holds_references && froglet_persistent_cycles)
            froglet_cycle_note(node, FROGLET_VECTOR_NODE);
        return;
    }
    if (node->leaf) {
        if (definition->holds_references) {
            for (int index = 0; index < node->count; index++)
                froglet_element_release(definition, froglet_vector_elements(node) + (size_t)index * definition->element_size);
        }
    } else {
        for (int index = 0; index < FROGLET_VECTOR_WIDTH; index++)
            froglet_vector_node_release(froglet_vector_children(node)[index], definition);
    }
    /* One the collector still lists is freed by it. */
    if (node->collector & FROGLET_BUFFERED) {
        node->collector = FROGLET_BUFFERED | FROGLET_BLACK;
        return;
    }
    froglet_mem_free(node);
}

/* A copy of a node for a new list to change, with room for `more` elements after a leaf's own: the copy takes its own
 * count of everything it holds. */
FROGLET_MAYBE_UNUSED static FrogletVectorNode *froglet_vector_node_copy(FrogletVectorNode *node, const FrogletListDef *definition,
        int more, FrogletStatus *status) {
    int room = node != NULL && node->leaf ? froglet_vector_room(node->count + more) : 0;
    FrogletVectorNode *copy = froglet_vector_node_new(definition, room, status);
    if (copy == NULL || node == NULL)
        return copy;
    copy->count = node->count;
    if (node->leaf) {
        memcpy(froglet_vector_elements(copy), froglet_vector_elements(node), (size_t)node->count * definition->element_size);
        if (definition->holds_references) {
            for (int index = 0; index < node->count; index++) {
                FrogletValue element;
                memcpy(&element, froglet_vector_elements(node) + (size_t)index * sizeof(FrogletValue), sizeof element);
                (void)froglet_retain(element);
            }
        }
    } else {
        for (int index = 0; index < FROGLET_VECTOR_WIDTH; index++)
            froglet_vector_children(copy)[index] = froglet_vector_node_retain(froglet_vector_children(node)[index]);
    }
    return copy;
}

static inline FrogletValue froglet_vector_cell(const FrogletListDef *definition, int64_t count, int32_t shift,
        FrogletVectorNode *root, FrogletVectorNode *tail, FrogletStatus *status) {
    FrogletPersistentList *list = (FrogletPersistentList *)froglet_cell_take(sizeof(FrogletPersistentList), definition->name, status);
    if (list == NULL) {
        froglet_vector_node_release(root, definition);
        froglet_vector_node_release(tail, definition);
        return froglet_null();
    }
    list->references = 1;
    list->reserved = 0;
    list->definition = definition;
    list->count = count;
    list->shift = shift;
    list->root = root;
    list->tail = tail;
    list->collector = 0;
    return froglet_collection_marked(list, FROGLET_PERSISTENT_LIST, definition->holds_references && froglet_persistent_cycles);
}

static inline FrogletValue froglet_vector_new(const FrogletListDef *definition, FrogletStatus *status) {
    froglet_family_used(FROGLET_PERSISTENT_LIST, &froglet_family_vector);
    return froglet_vector_cell(definition, 0, FROGLET_VECTOR_BITS, NULL, NULL, status);
}

static inline int64_t froglet_vector_tail_offset(int64_t count) {
    return count < FROGLET_VECTOR_WIDTH ? 0 : ((count - 1) >> FROGLET_VECTOR_BITS) << FROGLET_VECTOR_BITS;
}

/* The element at a position, where it lies. The caller checked the position. */
static inline char *froglet_vector_at(const FrogletPersistentList *list, const FrogletListDef *definition,
        int64_t index) {
    if (index >= froglet_vector_tail_offset(list->count))
        return froglet_vector_elements(list->tail) + (size_t)(index & FROGLET_VECTOR_MASK) * definition->element_size;
    FrogletVectorNode *node = list->root;
    for (int32_t level = list->shift; level > 0; level -= FROGLET_VECTOR_BITS)
        node = froglet_vector_children(node)[(index >> level) & FROGLET_VECTOR_MASK];
    return froglet_vector_elements(node) + (size_t)(index & FROGLET_VECTOR_MASK) * definition->element_size;
}

/* A path of new branches down to a leaf, for a tail pushed below an empty branch. */
FROGLET_MAYBE_UNUSED static FrogletVectorNode *froglet_vector_new_path(const FrogletListDef *definition, int32_t level,
        FrogletVectorNode *node, FrogletStatus *status) {
    if (level == 0)
        return node;
    FrogletVectorNode *branch = froglet_vector_node_new(definition, 0, status);
    if (branch == NULL) {
        froglet_vector_node_release(node, definition);
        return NULL;
    }
    froglet_vector_children(branch)[0] = froglet_vector_new_path(definition, level - FROGLET_VECTOR_BITS, node, status);
    return branch;
}

/* The path to the new last leaf, copied, with the full tail hung at its end. Takes the tail's count. */
FROGLET_MAYBE_UNUSED static FrogletVectorNode *froglet_vector_push_tail(const FrogletListDef *definition, int64_t count, int32_t level,
        FrogletVectorNode *parent, FrogletVectorNode *tail, FrogletStatus *status) {
    FrogletVectorNode *copy = froglet_vector_node_copy(parent, definition, 0, status);
    if (copy == NULL) {
        froglet_vector_node_release(tail, definition);
        return NULL;
    }
    int64_t child = ((count - 1) >> level) & FROGLET_VECTOR_MASK;
    FrogletVectorNode **children = froglet_vector_children(copy);
    FrogletVectorNode *inserted;
    if (level == FROGLET_VECTOR_BITS) {
        inserted = tail;
    } else if (children[child] != NULL) {
        inserted = froglet_vector_push_tail(definition, count, level - FROGLET_VECTOR_BITS, children[child], tail, status);
    } else {
        inserted = froglet_vector_new_path(definition, level - FROGLET_VECTOR_BITS, tail, status);
    }
    if (inserted == NULL) {
        froglet_vector_node_release(copy, definition);
        return NULL;
    }
    froglet_vector_node_release(children[child], definition);
    children[child] = inserted;
    return copy;
}

/* `add`: a new list with the element appended; `element`'s count, if it has one, is handed over. */
FROGLET_MAYBE_UNUSED static FrogletValue froglet_vector_add(const FrogletPersistentList *list, const FrogletListDef *definition,
        const void *element, FrogletStatus *status) {
    int64_t count = list->count;
    if (count - froglet_vector_tail_offset(count) < FROGLET_VECTOR_WIDTH) {
        FrogletVectorNode *tail = list->tail == NULL
            ? froglet_vector_node_new(definition, froglet_vector_room(1), status)
            : froglet_vector_node_copy(list->tail, definition, 1, status);
        if (tail == NULL) {
            froglet_element_release(definition, (char *)(uintptr_t)element);
            return froglet_null();
        }
        memcpy(froglet_vector_elements(tail) + (size_t)tail->count * definition->element_size, element,
            definition->element_size);
        tail->count++;
        return froglet_vector_cell(definition, count + 1, list->shift, froglet_vector_node_retain(list->root), tail,
            status);
    }
    /* The tail is full: it goes into the tree and a new one starts. */
    FrogletVectorNode *full = froglet_vector_node_retain(list->tail);
    FrogletVectorNode *root;
    int32_t shift = list->shift;
    if ((count >> FROGLET_VECTOR_BITS) > ((int64_t)1 << shift)) {
        root = froglet_vector_node_new(definition, 0, status);
        if (root == NULL) {
            froglet_vector_node_release(full, definition);
            froglet_element_release(definition, (char *)(uintptr_t)element);
            return froglet_null();
        }
        froglet_vector_children(root)[0] = froglet_vector_node_retain(list->root);
        froglet_vector_children(root)[1] = froglet_vector_new_path(definition, shift, full, status);
        shift += FROGLET_VECTOR_BITS;
    } else {
        root = froglet_vector_push_tail(definition, count, shift, list->root, full, status);
    }
    FrogletVectorNode *tail = froglet_vector_node_new(definition, froglet_vector_room(1), status);
    if (root == NULL || tail == NULL || froglet_failed(status)) {
        froglet_vector_node_release(root, definition);
        froglet_vector_node_release(tail, definition);
        froglet_element_release(definition, (char *)(uintptr_t)element);
        return froglet_null();
    }
    memcpy(froglet_vector_elements(tail), element, definition->element_size);
    tail->count = 1;
    return froglet_vector_cell(definition, count + 1, shift, root, tail, status);
}

/* The path to an element copied, the element replaced. */
FROGLET_MAYBE_UNUSED static FrogletVectorNode *froglet_vector_assoc(const FrogletListDef *definition, int32_t level, FrogletVectorNode *node,
        int64_t index, const void *element, FrogletStatus *status) {
    FrogletVectorNode *copy = froglet_vector_node_copy(node, definition, 0, status);
    if (copy == NULL)
        return NULL;
    if (level == 0) {
        char *at = froglet_vector_elements(copy) + (size_t)(index & FROGLET_VECTOR_MASK) * definition->element_size;
        froglet_element_release(definition, at);
        memcpy(at, element, definition->element_size);
        return copy;
    }
    int64_t child = (index >> level) & FROGLET_VECTOR_MASK;
    FrogletVectorNode *replaced = froglet_vector_assoc(definition, level - FROGLET_VECTOR_BITS,
        froglet_vector_children(copy)[child], index, element, status);
    if (replaced == NULL) {
        froglet_vector_node_release(copy, definition);
        return NULL;
    }
    froglet_vector_node_release(froglet_vector_children(copy)[child], definition);
    froglet_vector_children(copy)[child] = replaced;
    return copy;
}

/* `set`: a new list with one element replaced; the position was checked, and `element`'s count is handed over. */
FROGLET_MAYBE_UNUSED static FrogletValue froglet_vector_set(const FrogletPersistentList *list, const FrogletListDef *definition,
        int64_t index, const void *element, FrogletStatus *status) {
    if (index >= froglet_vector_tail_offset(list->count)) {
        FrogletVectorNode *tail = froglet_vector_node_copy(list->tail, definition, 0, status);
        if (tail == NULL) {
            froglet_element_release(definition, (char *)(uintptr_t)element);
            return froglet_null();
        }
        char *at = froglet_vector_elements(tail) + (size_t)(index & FROGLET_VECTOR_MASK) * definition->element_size;
        froglet_element_release(definition, at);
        memcpy(at, element, definition->element_size);
        return froglet_vector_cell(definition, list->count, list->shift, froglet_vector_node_retain(list->root), tail,
            status);
    }
    FrogletVectorNode *root = froglet_vector_assoc(definition, list->shift, list->root, index, element, status);
    if (root == NULL) {
        froglet_element_release(definition, (char *)(uintptr_t)element);
        return froglet_null();
    }
    return froglet_vector_cell(definition, list->count, list->shift, root, froglet_vector_node_retain(list->tail),
        status);
}

/*
 * Reuse in place. `current = current.set(i, x)` makes a new version and drops the old one at once; when the
 * local held the only count of the old list, nothing else can ever read it, so writing into it gives the same
 * answer as copying it and freeing the original. The emitter calls the `_reuse` forms only for that shape (the
 * receiver lent by a counted local the result is stored back into, nothing else on the stack lending it); here a
 * count of 1 on the list confirms nobody else holds it, and a node is written in place only when its own count is
 * 1 too. A node another version shares is copied as before, and the copy replaces it in the list, which gives
 * back that one count. The result is the same list with one more count, which the store into the local takes
 * back when it lets go of the old value.
 */

/* Makes the node at *slot this list's own, copying it if another version shares it. */
static inline FrogletVectorNode *froglet_vector_node_own(FrogletVectorNode **slot, const FrogletListDef *definition,
        FrogletStatus *status) {
    FrogletVectorNode *node = *slot;
    if (node->references == 1)
        return node;
    FrogletVectorNode *copy = froglet_vector_node_copy(node, definition, 0, status);
    if (copy == NULL)
        return NULL;
    /* First, so that the collector, which the release may start, finds the list whole. */
    *slot = copy;
    froglet_vector_node_release(node, definition);
    return copy;
}

/* `set` on a list the caller is about to drop; the position was checked, and `element`'s count is handed over. */
FROGLET_MAYBE_UNUSED static FrogletValue froglet_vector_set_reuse(FrogletValue value, const FrogletListDef *definition,
        int64_t index, const void *element, FrogletStatus *status) {
    FrogletPersistentList *list = froglet_as_vector(value);
    if (list->references != 1)
        return froglet_vector_set(list, definition, index, element, status);
    FrogletVectorNode *leaf;
    if (index >= froglet_vector_tail_offset(list->count)) {
        leaf = froglet_vector_node_own(&list->tail, definition, status);
    } else {
        FrogletVectorNode **slot = &list->root;
        leaf = NULL;
        for (int32_t level = list->shift; ; level -= FROGLET_VECTOR_BITS) {
            FrogletVectorNode *node = froglet_vector_node_own(slot, definition, status);
            if (node == NULL || level == 0) {
                leaf = node;
                break;
            }
            slot = &froglet_vector_children(node)[(index >> level) & FROGLET_VECTOR_MASK];
        }
    }
    /* A copy that failed leaves the list as it was, every node it holds still equal to the one it replaced. */
    if (leaf == NULL) {
        froglet_element_release(definition, (char *)(uintptr_t)element);
        return froglet_null();
    }
    char *at = froglet_vector_elements(leaf) + (size_t)(index & FROGLET_VECTOR_MASK) * definition->element_size;
    froglet_element_release(definition, at);
    memcpy(at, element, definition->element_size);
    list->references++;
    return value;
}

/* Room for one more element in a tail that is this list's own and has fewer than 32: where there is none, its elements move
 * to a larger one. */
static inline bool froglet_vector_tail_reserve(FrogletPersistentList *list, const FrogletListDef *definition,
        FrogletStatus *status) {
    FrogletVectorNode *tail = list->tail;
    if (tail->count < tail->room)
        return true;
    /* A list with a tree is a long one, whose next tails will be filled too. */
    FrogletVectorNode *larger = froglet_vector_node_new(definition,
        list->root != NULL ? FROGLET_VECTOR_WIDTH : froglet_vector_room(tail->count + 1), status);
    if (larger == NULL)
        return false;
    larger->count = tail->count;
    memcpy(froglet_vector_elements(larger), froglet_vector_elements(tail), (size_t)tail->count * definition->element_size);
    list->tail = larger;
    /* One the collector still lists is freed by it: it holds nothing any more. */
    if (tail->collector & FROGLET_BUFFERED) {
        tail->references = 0;
        tail->count = 0;
        tail->collector = FROGLET_BUFFERED | FROGLET_BLACK;
    } else {
        froglet_mem_free(tail);
    }
    return true;
}

/* `add` on a list the caller is about to drop. In place while the tail has room; a full tail takes the copying
 * path, once in 32 adds. `element`'s count is handed over. */
FROGLET_MAYBE_UNUSED static FrogletValue froglet_vector_add_reuse(FrogletValue value, const FrogletListDef *definition,
        const void *element, FrogletStatus *status) {
    FrogletPersistentList *list = froglet_as_vector(value);
    int64_t count = list->count;
    if (list->references != 1 || list->tail == NULL || count - froglet_vector_tail_offset(count) >= FROGLET_VECTOR_WIDTH)
        return froglet_vector_add(list, definition, element, status);
    if (froglet_vector_node_own(&list->tail, definition, status) == NULL || !froglet_vector_tail_reserve(list, definition, status)) {
        froglet_element_release(definition, (char *)(uintptr_t)element);
        return froglet_null();
    }
    FrogletVectorNode *tail = list->tail;
    memcpy(froglet_vector_elements(tail) + (size_t)tail->count * definition->element_size, element,
        definition->element_size);
    tail->count++;
    list->count = count + 1;
    list->references++;
    return value;
}

/* The leaf holding a position below the tail. */
static inline FrogletVectorNode *froglet_vector_leaf_for(const FrogletPersistentList *list, int64_t index) {
    FrogletVectorNode *node = list->root;
    for (int32_t level = list->shift; level > 0; level -= FROGLET_VECTOR_BITS)
        node = froglet_vector_children(node)[(index >> level) & FROGLET_VECTOR_MASK];
    return node;
}

/* The path to the last leaf copied without it, or NULL where a branch would be left empty. */
FROGLET_MAYBE_UNUSED static FrogletVectorNode *froglet_vector_pop_tail(const FrogletListDef *definition, int64_t count, int32_t level,
        FrogletVectorNode *node, bool *failed, FrogletStatus *status) {
    int64_t child = ((count - 2) >> level) & FROGLET_VECTOR_MASK;
    if (level > FROGLET_VECTOR_BITS) {
        FrogletVectorNode *popped = froglet_vector_pop_tail(definition, count, level - FROGLET_VECTOR_BITS,
            froglet_vector_children(node)[child], failed, status);
        if (*failed)
            return NULL;
        if (popped == NULL && child == 0)
            return NULL;
        FrogletVectorNode *copy = froglet_vector_node_copy(node, definition, 0, status);
        if (copy == NULL) {
            froglet_vector_node_release(popped, definition);
            *failed = true;
            return NULL;
        }
        froglet_vector_node_release(froglet_vector_children(copy)[child], definition);
        froglet_vector_children(copy)[child] = popped;
        return copy;
    }
    if (child == 0)
        return NULL;
    FrogletVectorNode *copy = froglet_vector_node_copy(node, definition, 0, status);
    if (copy == NULL) {
        *failed = true;
        return NULL;
    }
    froglet_vector_node_release(froglet_vector_children(copy)[child], definition);
    froglet_vector_children(copy)[child] = NULL;
    return copy;
}

/* `removeLast`: a new list without its last element. The caller checked the list is not empty. */
FROGLET_MAYBE_UNUSED static FrogletValue froglet_vector_remove_last(const FrogletPersistentList *list, const FrogletListDef *definition,
        FrogletStatus *status) {
    int64_t count = list->count;
    if (count == 1)
        return froglet_vector_new(definition, status);
    if (count - froglet_vector_tail_offset(count) > 1) {
        FrogletVectorNode *tail = froglet_vector_node_copy(list->tail, definition, 0, status);
        if (tail == NULL)
            return froglet_null();
        tail->count--;
        froglet_element_release(definition, froglet_vector_elements(tail) + (size_t)tail->count * definition->element_size);
        return froglet_vector_cell(definition, count - 1, list->shift, froglet_vector_node_retain(list->root), tail,
            status);
    }
    /* The tail held one element: the last leaf of the tree becomes the tail. */
    FrogletVectorNode *tail = froglet_vector_node_retain(froglet_vector_leaf_for(list, count - 2));
    bool failed = false;
    FrogletVectorNode *root = froglet_vector_pop_tail(definition, count, list->shift, list->root, &failed, status);
    if (failed) {
        froglet_vector_node_release(tail, definition);
        return froglet_null();
    }
    int32_t shift = list->shift;
    if (shift > FROGLET_VECTOR_BITS && root != NULL && froglet_vector_children(root)[1] == NULL) {
        FrogletVectorNode *only = froglet_vector_node_retain(froglet_vector_children(root)[0]);
        froglet_vector_node_release(root, definition);
        root = only;
        shift -= FROGLET_VECTOR_BITS;
    }
    return froglet_vector_cell(definition, count - 1, shift, root, tail, status);
}

/*
 * Appends to a list nothing else holds yet — the one being built from a source — in place: every node of it is
 * its own, so there is nothing to copy. `element`'s count, if it has one, is handed over.
 */
FROGLET_MAYBE_UNUSED static bool froglet_vector_append_owned(FrogletPersistentList *list, const FrogletListDef *definition,
        const void *element, FrogletStatus *status) {
    if (list->tail == NULL && (list->tail = froglet_vector_node_new(definition, froglet_vector_room(1), status)) == NULL)
        return false;
    if (list->tail->count == FROGLET_VECTOR_WIDTH) {
        FrogletVectorNode *full = list->tail;
        int64_t count = list->count;
        if (list->root != NULL && (count >> FROGLET_VECTOR_BITS) > ((int64_t)1 << list->shift)) {
            FrogletVectorNode *root = froglet_vector_node_new(definition, 0, status);
            if (root == NULL)
                return false;
            froglet_vector_children(root)[0] = list->root;
            froglet_vector_children(root)[1] = froglet_vector_new_path(definition, list->shift, full, status);
            list->root = root;
            list->shift += FROGLET_VECTOR_BITS;
        } else {
            /* Down the path to the new leaf, making the branches it lacks. */
            if (list->root == NULL && (list->root = froglet_vector_node_new(definition, 0, status)) == NULL)
                return false;
            FrogletVectorNode *node = list->root;
            for (int32_t level = list->shift; level > FROGLET_VECTOR_BITS; level -= FROGLET_VECTOR_BITS) {
                FrogletVectorNode **slot = &froglet_vector_children(node)[((count - 1) >> level) & FROGLET_VECTOR_MASK];
                if (*slot == NULL && (*slot = froglet_vector_node_new(definition, 0, status)) == NULL)
                    return false;
                node = *slot;
            }
            froglet_vector_children(node)[((count - 1) >> FROGLET_VECTOR_BITS) & FROGLET_VECTOR_MASK] = full;
        }
        if ((list->tail = froglet_vector_node_new(definition, FROGLET_VECTOR_WIDTH, status)) == NULL)
            return false;
    }
    if (!froglet_vector_tail_reserve(list, definition, status))
        return false;
    memcpy(froglet_vector_elements(list->tail) + (size_t)list->tail->count * definition->element_size, element,
        definition->element_size);
    list->tail->count++;
    list->count++;
    return true;
}

/* A persistent list of a List's elements, in order: `PersistentList<T>(list)`. */
FROGLET_MAYBE_UNUSED static FrogletValue froglet_vector_from_list(const FrogletList *source, const FrogletListDef *definition,
        FrogletStatus *status) {
    FrogletValue value = froglet_vector_new(definition, status);
    if (froglet_failed(status))
        return value;
    FrogletPersistentList *list = froglet_as_vector(value);
    for (int64_t index = 0; index < source->count; index++) {
        const char *at = (const char *)source->items + (size_t)index * definition->element_size;
        if (definition->holds_references)
            (void)froglet_retain(froglet_element_lent(definition, at));
        if (!froglet_vector_append_owned(list, definition, at, status)) {
            froglet_element_drop_count(definition, at);
            break;
        }
    }
    return value;
}

/* `contains`: whether an element equal to the one at `element` is in the list. */
FROGLET_MAYBE_UNUSED static bool froglet_vector_contains(const FrogletPersistentList *list, const FrogletListDef *definition,
        const void *element) {
    for (int64_t index = 0; index < list->count; index++) {
        if (froglet_elements_equal(definition, froglet_vector_at(list, definition, index), (const char *)element))
            return true;
    }
    return false;
}

FROGLET_MAYBE_UNUSED static void froglet_release_vector(FrogletPersistentList *list) {
    FrogletVectorNode *root = list->root, *tail = list->tail;
    list->root = NULL;
    list->tail = NULL;
    froglet_vector_node_release(root, list->definition);
    froglet_vector_node_release(tail, list->definition);
    if (list->collector & FROGLET_BUFFERED) {
        list->collector = FROGLET_BUFFERED | FROGLET_BLACK;
        return;
    }
    froglet_cell_give_back(list, sizeof(FrogletPersistentList));
}

/* ------------------------------------------------------------------------------------------------------
 * PersistentMap<K, V>: FletPersistentMap.
 *
 * A CHAMP trie — a compressed hash array mapped prefix tree — reproduced node for node, because it decides the
 * order a persistent map is iterated and displayed in: each node keeps its entries in bitmap order, then its
 * children in bitmap order; two keys whose fragments meet move down together into a new child; a child left with
 * one entry by a removal gives it back to its parent; keys whose whole hash is equal share a collision node, in
 * the order they arrived. The hash is the virtual machine's to the bit: FletValue.GetHashCode — an Int hashes
 * as .NET hashes its double, a String by FNV-1a over its UTF-16 code units — through MurmurHash3's finaliser.
 *
 * Keys are Ints or Strings, or values of any kind whose definition says how they hash and which are equal; values are
 * a map's. Nodes are shared between maps and counted like a persistent list's.
 * Reading by position, which a `for` loop does, goes through the map's entries flattened in iteration order once,
 * on the first such read: the map never changes, so the flattening never goes stale.
 * ------------------------------------------------------------------------------------------------------ */

typedef struct FrogletChampDef {
    const char *name;
    /* FROGLET_INTEGER, FROGLET_STRING, FROGLET_MAP_TEXT or FROGLET_MAP_ANY. */
    uint8_t key_kind;
    /* A map's value kinds. */
    uint8_t value_kind;
    uint16_t entry_size;
    uint16_t key_offset;
    uint16_t value_offset;
    /* For FROGLET_MAP_ANY keys, FletValue.GetHashCode and FletValue.Equals; NULL for the other kinds. */
    uint32_t (*hash)(FrogletValue key);
    bool (*equals)(FrogletValue left, FrogletValue right);
} FrogletChampDef;

typedef struct FrogletChampNode FrogletChampNode;

/* A node: its children's pointers, then its entries, follow the header. A collision node has no bitmaps. */
struct FrogletChampNode {
    int32_t references;
    int16_t data_count;
    int16_t node_count;
    uint32_t data_map;
    uint32_t node_map;
    /* The shared hash of a collision node's keys; a bitmap node's is unused. */
    uint32_t hash;
    uint8_t collision;
    /* The cycle collector's state, and how an entry lies, for it alone: its size and the place of its value, both in words
     * of 8 bytes, 8 times the second, then 64 when the key is counted, and 128 when the value is. */
    uint8_t collector;
    uint8_t shape;
};

typedef struct FrogletPersistentMap {
    int32_t references;
    int32_t reserved;
    const FrogletChampDef *definition;
    int64_t count;
    /* NULL for the empty map. */
    FrogletChampNode *root;
    /* The entries in iteration order, made by the first read by position. */
    char **flattened;
    uint8_t collector;
} FrogletPersistentMap;

static inline FrogletPersistentMap *froglet_as_champ(FrogletValue value) {
    return (FrogletPersistentMap *)value.payload.reference;
}

static inline FrogletChampNode **froglet_champ_nodes(FrogletChampNode *node) {
    return (FrogletChampNode **)(void *)(node + 1);
}

static inline char *froglet_champ_entry(FrogletChampNode *node, const FrogletChampDef *definition, int64_t index) {
    return (char *)(froglet_champ_nodes(node) + node->node_count) + (size_t)index * definition->entry_size;
}

static inline bool froglet_champ_counted_keys(const FrogletChampDef *definition) {
    return froglet_map_counted(definition->key_kind);
}

static inline bool froglet_champ_counted_values(const FrogletChampDef *definition) {
    return definition->value_kind == FROGLET_STRING || definition->value_kind == FROGLET_MAP_ANY;
}

/* The murmur finaliser of FletHashing.Finalize. */
static inline uint32_t froglet_murmur_finalize(uint32_t hash) {
    hash ^= hash >> 16;
    hash *= 0x85EBCA6Bu;
    hash ^= hash >> 13;
    hash *= 0xC2B2AE35u;
    hash ^= hash >> 16;
    return hash;
}

/* FletValue.GetHashCode of a String: FNV-1a over each UTF-16 code unit's two bytes, finalised. */
static inline uint32_t froglet_dotnet_text_hash(const FrogletString *text) {
    uint32_t hash = 2166136261u;
    for (int64_t index = 0; index < text->length; index++) {
        uint16_t unit = froglet_text_unit(text, index);
        hash = (hash ^ (uint8_t)unit) * 16777619u;
        hash = (hash ^ (uint8_t)(unit >> 8)) * 16777619u;
    }
    return froglet_murmur_finalize(hash);
}

/* .NET's double.GetHashCode: the two zeros have one hash, and every NaN. */
static inline uint32_t froglet_dotnet_float_hash(double number) {
    uint64_t bits;
    memcpy(&bits, &number, sizeof bits);
    if (number == 0 || number != number)
        bits &= 0x7FF0000000000000ull;
    return (uint32_t)bits ^ (uint32_t)(bits >> 32);
}

/* FletValue.GetHashCode of an Int: that of its value as a double. */
static inline uint32_t froglet_dotnet_integer_hash(int64_t value) {
    return froglet_dotnet_float_hash((double)value);
}

/* FletPersistentMap.Hash of the key where it lies. */
static inline uint32_t froglet_champ_hash(const FrogletChampDef *definition, const void *key) {
    if (definition->key_kind == FROGLET_INTEGER) {
        int64_t integer;
        memcpy(&integer, key, sizeof integer);
        return froglet_murmur_finalize(froglet_dotnet_integer_hash(integer));
    }
    FrogletValue boxed = froglet_part_read(definition->key_kind, (const char *)key);
    return froglet_murmur_finalize(definition->hash != NULL ? definition->hash(boxed)
        : froglet_dotnet_text_hash(froglet_as_text(boxed)));
}

static inline bool froglet_champ_keys_equal(const FrogletChampDef *definition, const void *a, const void *b) {
    if (definition->key_kind == FROGLET_INTEGER) {
        int64_t x;
        int64_t y;
        memcpy(&x, a, sizeof x);
        memcpy(&y, b, sizeof y);
        return x == y;
    }
    FrogletValue x = froglet_part_read(definition->key_kind, (const char *)a);
    FrogletValue y = froglet_part_read(definition->key_kind, (const char *)b);
    return definition->equals != NULL ? definition->equals(x, y) : froglet_text_equal(x, y);
}

static inline uint32_t froglet_champ_fragment(uint32_t hash, int32_t shift) { return (hash >> shift) & 31u; }

static inline int32_t froglet_champ_index(uint32_t map, uint32_t bit) {
    return (int32_t)__builtin_popcount(map & (bit - 1u));
}

FROGLET_MAYBE_UNUSED static FrogletChampNode *froglet_champ_node_new(const FrogletChampDef *definition, int32_t data_count,
        int32_t node_count, FrogletStatus *status) {
    size_t size = sizeof(FrogletChampNode) + (size_t)node_count * sizeof(FrogletChampNode *) +
        (size_t)data_count * definition->entry_size;
    FrogletChampNode *node = (FrogletChampNode *)froglet_mem_calloc(1, size);
    if (node == NULL) {
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A Froglet persistent map could not be allocated.");
        return NULL;
    }
    FROGLET_ON_ALLOCATE(size);
    node->references = 1;
    if (froglet_persistent_cycles)
        node->shape = (uint8_t)(definition->entry_size / 8u | definition->value_offset / 8u << 3 |
            (froglet_champ_counted_keys(definition) ? 64u : 0u) | (froglet_champ_counted_values(definition) ? 128u : 0u));
    node->data_count = (int16_t)data_count;
    node->node_count = (int16_t)node_count;
    return node;
}

/* Takes a count of everything an entry holds, for a second node that copies it. */
static inline void froglet_champ_entry_retain(const FrogletChampDef *definition, const char *entry) {
    if (froglet_champ_counted_keys(definition))
        (void)froglet_retain(froglet_part_read(definition->key_kind, entry + definition->key_offset));
    if (froglet_champ_counted_values(definition))
        (void)froglet_retain(froglet_part_read(definition->value_kind, entry + definition->value_offset));
}

/* Gives back the counts taken of an entry that stays where it lies, in a node another map still uses. */
static inline void froglet_champ_entry_drop_counts(const FrogletChampDef *definition, const char *entry) {
    if (froglet_champ_counted_keys(definition))
        froglet_release_child(froglet_part_read(definition->key_kind, entry + definition->key_offset));
    if (froglet_champ_counted_values(definition))
        froglet_release_child(froglet_part_read(definition->value_kind, entry + definition->value_offset));
}

static inline void froglet_champ_entry_release(const FrogletChampDef *definition, char *entry) {
    FrogletValue part;
    FrogletValue empty = froglet_null();
    if (froglet_champ_counted_keys(definition)) {
        part = froglet_part_read(definition->key_kind, entry + definition->key_offset);
        froglet_part_put(definition->key_kind, entry + definition->key_offset, empty);
        froglet_release_child(part);
    }
    if (froglet_champ_counted_values(definition)) {
        memcpy(&part, entry + definition->value_offset, sizeof part);
        memcpy(entry + definition->value_offset, &empty, sizeof empty);
        froglet_release_child(part);
    }
}

/* `set` of a key already there replaces its value alone: 1 stays 1 when 1.0 is set. `entry` takes the key it finds, with
 * a count of its own. Two equal Ints or Strings are the same key. */
static inline void froglet_champ_keep_key(const FrogletChampDef *definition, const char *existing, char *entry) {
    if (definition->equals == NULL)
        return;
    FrogletValue kept;
    FrogletValue given;
    memcpy(&kept, existing + definition->key_offset, sizeof kept);
    memcpy(&given, entry + definition->key_offset, sizeof given);
    (void)froglet_retain(kept);
    memcpy(entry + definition->key_offset, &kept, sizeof kept);
    froglet_release_child(given);
}

/* Whether a map of this layout can hold what leads back to it: a value of any kind. */
static inline bool froglet_champ_cyclic(const FrogletChampDef *definition) {
    return froglet_persistent_cycles && (definition->key_kind == FROGLET_MAP_ANY || definition->value_kind == FROGLET_MAP_ANY);
}

FROGLET_MAYBE_UNUSED static void froglet_champ_node_release(FrogletChampNode *node, const FrogletChampDef *definition) {
    if (node == NULL)
        return;
    if (--node->references > 0) {
        if (froglet_champ_cyclic(definition))
            froglet_cycle_note(node, FROGLET_CHAMP_NODE);
        return;
    }
    for (int32_t index = 0; index < node->data_count; index++)
        froglet_champ_entry_release(definition, froglet_champ_entry(node, definition, index));
    for (int32_t index = 0; index < node->node_count; index++)
        froglet_champ_node_release(froglet_champ_nodes(node)[index], definition);
    if (node->collector & FROGLET_BUFFERED) {
        node->collector = FROGLET_BUFFERED | FROGLET_BLACK;
        return;
    }
    froglet_mem_free(node);
}

/*
 * A new node built from another's parts: `data` entries copied from `source`'s with one left out (`skip`) and
 * one put in (`insert` at `insert_at`, its counts handed over), `nodes` children likewise. The copied parts are
 * retained; the new node holds a count of each.
 */
FROGLET_MAYBE_UNUSED static FrogletChampNode *froglet_champ_rebuild(const FrogletChampDef *definition, FrogletChampNode *source,
        uint32_t data_map, uint32_t node_map, int32_t skip_data, int32_t insert_data_at, const char *insert_data,
        int32_t skip_node, int32_t insert_node_at, FrogletChampNode *insert_node, FrogletStatus *status) {
    int32_t data_count = source->data_count - (skip_data >= 0 ? 1 : 0) + (insert_data != NULL ? 1 : 0);
    int32_t node_count = source->node_count - (skip_node >= 0 ? 1 : 0) + (insert_node != NULL ? 1 : 0);
    FrogletChampNode *node = froglet_champ_node_new(definition, data_count, node_count, status);
    if (node == NULL) {
        if (insert_data != NULL)
            froglet_champ_entry_release(definition, (char *)(uintptr_t)insert_data);
        froglet_champ_node_release(insert_node, definition);
        return NULL;
    }
    node->data_map = data_map;
    node->node_map = node_map;
    node->hash = source->hash;
    node->collision = source->collision;
    int32_t written = 0;
    for (int32_t read = 0; read <= source->data_count; read++) {
        if (insert_data != NULL && written == insert_data_at) {
            memcpy(froglet_champ_entry(node, definition, written++), insert_data, definition->entry_size);
        }
        if (read == source->data_count)
            break;
        if (read == skip_data)
            continue;
        const char *entry = froglet_champ_entry(source, definition, read);
        froglet_champ_entry_retain(definition, entry);
        memcpy(froglet_champ_entry(node, definition, written++), entry, definition->entry_size);
    }
    written = 0;
    for (int32_t read = 0; read <= source->node_count; read++) {
        if (insert_node != NULL && written == insert_node_at)
            froglet_champ_nodes(node)[written++] = insert_node;
        if (read == source->node_count)
            break;
        if (read == skip_node)
            continue;
        FrogletChampNode *child = froglet_champ_nodes(source)[read];
        child->references++;
        froglet_champ_nodes(node)[written++] = child;
    }
    return node;
}

/* Pair: two entries whose keys meet on every fragment down to `shift`, moved into new nodes. Takes their counts. */
FROGLET_MAYBE_UNUSED static FrogletChampNode *froglet_champ_pair(const FrogletChampDef *definition, const char *first, uint32_t first_hash,
        const char *second, uint32_t second_hash, int32_t shift, FrogletStatus *status) {
    if (shift >= 32) {
        FrogletChampNode *collision = froglet_champ_node_new(definition, 2, 0, status);
        if (collision == NULL)
            return NULL;
        collision->collision = 1;
        collision->hash = first_hash;
        memcpy(froglet_champ_entry(collision, definition, 0), first, definition->entry_size);
        memcpy(froglet_champ_entry(collision, definition, 1), second, definition->entry_size);
        return collision;
    }
    uint32_t fragment1 = froglet_champ_fragment(first_hash, shift);
    uint32_t fragment2 = froglet_champ_fragment(second_hash, shift);
    if (fragment1 != fragment2) {
        FrogletChampNode *node = froglet_champ_node_new(definition, 2, 0, status);
        if (node == NULL)
            return NULL;
        node->data_map = (1u << fragment1) | (1u << fragment2);
        bool ordered = fragment1 < fragment2;
        memcpy(froglet_champ_entry(node, definition, 0), ordered ? first : second, definition->entry_size);
        memcpy(froglet_champ_entry(node, definition, 1), ordered ? second : first, definition->entry_size);
        return node;
    }
    FrogletChampNode *child = froglet_champ_pair(definition, first, first_hash, second, second_hash, shift + 5, status);
    if (child == NULL)
        return NULL;
    FrogletChampNode *node = froglet_champ_node_new(definition, 0, 1, status);
    if (node == NULL) {
        /* The caller gives the two entries' counts back: only the nodes made for them go. */
        while (child != NULL) {
            FrogletChampNode *below = child->node_count > 0 ? froglet_champ_nodes(child)[0] : NULL;
            froglet_mem_free(child);
            child = below;
        }
        return NULL;
    }
    node->node_map = 1u << fragment1;
    froglet_champ_nodes(node)[0] = child;
    return node;
}

/* The entry holding a key, where it lies, or NULL. */
FROGLET_MAYBE_UNUSED static char *froglet_champ_find(const FrogletPersistentMap *map, const FrogletChampDef *definition, const void *key) {
    FrogletChampNode *node = map->root;
    if (node == NULL)
        return NULL;
    uint32_t hash = froglet_champ_hash(definition, key);
    for (int32_t shift = 0;; shift += 5) {
        if (node->collision) {
            for (int32_t index = 0; index < node->data_count; index++) {
                char *entry = froglet_champ_entry(node, definition, index);
                if (froglet_champ_keys_equal(definition, entry + definition->key_offset, key))
                    return entry;
            }
            return NULL;
        }
        uint32_t bit = 1u << froglet_champ_fragment(hash, shift);
        if (node->data_map & bit) {
            char *entry = froglet_champ_entry(node, definition, froglet_champ_index(node->data_map, bit));
            return froglet_champ_keys_equal(definition, entry + definition->key_offset, key) ? entry : NULL;
        }
        if (!(node->node_map & bit))
            return NULL;
        node = froglet_champ_nodes(node)[froglet_champ_index(node->node_map, bit)];
    }
}

/*
 * Set below a node: the new node, with `entry` — whose counts are handed over — stored; NULL on failure, with
 * `entry`'s counts let go. `*added` is set when the key was new.
 */
FROGLET_MAYBE_UNUSED static FrogletChampNode *froglet_champ_set_below(const FrogletChampDef *definition, FrogletChampNode *node,
        const char *entry, uint32_t hash, int32_t shift, bool *added, FrogletStatus *status) {
    const char *key = entry + definition->key_offset;
    if (node->collision) {
        for (int32_t index = 0; index < node->data_count; index++) {
            const char *existing = froglet_champ_entry(node, definition, index);
            if (froglet_champ_keys_equal(definition, existing + definition->key_offset, key)) {
                froglet_champ_keep_key(definition, existing, (char *)(uintptr_t)entry);
                return froglet_champ_rebuild(definition, node, 0, 0, index, index, entry, -1, -1, NULL, status);
            }
        }
        *added = true;
        return froglet_champ_rebuild(definition, node, 0, 0, -1, node->data_count, entry, -1, -1, NULL, status);
    }
    uint32_t bit = 1u << froglet_champ_fragment(hash, shift);
    if (node->data_map & bit) {
        int32_t index = froglet_champ_index(node->data_map, bit);
        const char *existing = froglet_champ_entry(node, definition, index);
        if (froglet_champ_keys_equal(definition, existing + definition->key_offset, key)) {
            froglet_champ_keep_key(definition, existing, (char *)(uintptr_t)entry);
            return froglet_champ_rebuild(definition, node, node->data_map, node->node_map, index, index, entry, -1, -1,
                NULL, status);
        }
        /* Two keys on one fragment: both move down into a new child. */
        *added = true;
        froglet_champ_entry_retain(definition, existing);
        FrogletChampNode *child = froglet_champ_pair(definition, existing,
            froglet_champ_hash(definition, existing + definition->key_offset), entry, hash, shift + 5, status);
        if (child == NULL) {
            froglet_champ_entry_drop_counts(definition, existing);
            froglet_champ_entry_release(definition, (char *)(uintptr_t)entry);
            return NULL;
        }
        uint32_t node_map = node->node_map | bit;
        return froglet_champ_rebuild(definition, node, node->data_map & ~bit, node_map, index, -1, NULL, -1,
            froglet_champ_index(node_map, bit), child, status);
    }
    if (node->node_map & bit) {
        int32_t index = froglet_champ_index(node->node_map, bit);
        FrogletChampNode *child = froglet_champ_set_below(definition, froglet_champ_nodes(node)[index], entry, hash,
            shift + 5, added, status);
        if (child == NULL)
            return NULL;
        return froglet_champ_rebuild(definition, node, node->data_map, node->node_map, -1, -1, NULL, index, index, child,
            status);
    }
    *added = true;
    uint32_t data_map = node->data_map | bit;
    return froglet_champ_rebuild(definition, node, data_map, node->node_map, -1, froglet_champ_index(data_map, bit),
        entry, -1, -1, NULL, status);
}

static inline FrogletValue froglet_champ_cell(const FrogletChampDef *definition, int64_t count, FrogletChampNode *root,
        FrogletStatus *status) {
    FrogletPersistentMap *map = (FrogletPersistentMap *)froglet_cell_take(sizeof(FrogletPersistentMap), definition->name, status);
    if (map == NULL) {
        froglet_champ_node_release(root, definition);
        return froglet_null();
    }
    map->references = 1;
    map->reserved = 0;
    map->definition = definition;
    map->count = count;
    map->root = root;
    map->flattened = NULL;
    map->collector = 0;
    return froglet_collection_marked(map, FROGLET_PERSISTENT_MAP, froglet_champ_cyclic(definition));
}

static inline FrogletValue froglet_champ_new(const FrogletChampDef *definition, FrogletStatus *status) {
    froglet_family_used(FROGLET_PERSISTENT_MAP, &froglet_family_champ);
    return froglet_champ_cell(definition, 0, NULL, status);
}

/* `set`: a new map with the key bound to the value; `entry` holds both, with their counts handed over. */
FROGLET_MAYBE_UNUSED static FrogletValue froglet_champ_set(const FrogletPersistentMap *map, const FrogletChampDef *definition,
        const char *entry, FrogletStatus *status) {
    uint32_t hash = froglet_champ_hash(definition, entry + definition->key_offset);
    if (map->root == NULL) {
        FrogletChampNode *root = froglet_champ_node_new(definition, 1, 0, status);
        if (root == NULL) {
            froglet_champ_entry_release(definition, (char *)(uintptr_t)entry);
            return froglet_null();
        }
        root->data_map = 1u << froglet_champ_fragment(hash, 0);
        memcpy(froglet_champ_entry(root, definition, 0), entry, definition->entry_size);
        return froglet_champ_cell(definition, 1, root, status);
    }
    bool added = false;
    FrogletChampNode *root = froglet_champ_set_below(definition, map->root, entry, hash, 0, &added, status);
    if (root == NULL)
        return froglet_null();
    return froglet_champ_cell(definition, map->count + (added ? 1 : 0), root, status);
}

/*
 * `set` below a node this map may own (the reuse in place described at froglet_vector_set_reuse). A node with a
 * count of 1 has its entry replaced, or its child swapped, where it lies; a shared node, or one whose shape
 * changes (an entry added, two keys meeting), goes through froglet_champ_set_below and comes back new. The
 * caller lets go of `node` when what comes back is another node. NULL on failure, with `node` unchanged.
 */
FROGLET_MAYBE_UNUSED static FrogletChampNode *froglet_champ_set_in_place(const FrogletChampDef *definition,
        FrogletChampNode *node, const char *entry, uint32_t hash, int32_t shift, bool *added, FrogletStatus *status) {
    if (node->references != 1)
        return froglet_champ_set_below(definition, node, entry, hash, shift, added, status);
    const char *key = entry + definition->key_offset;
    int32_t found = -1;
    if (node->collision) {
        for (int32_t index = 0; index < node->data_count && found < 0; index++) {
            if (froglet_champ_keys_equal(definition, froglet_champ_entry(node, definition, index) + definition->key_offset, key))
                found = index;
        }
    } else {
        uint32_t bit = 1u << froglet_champ_fragment(hash, shift);
        if (node->data_map & bit) {
            int32_t index = froglet_champ_index(node->data_map, bit);
            if (froglet_champ_keys_equal(definition, froglet_champ_entry(node, definition, index) + definition->key_offset, key))
                found = index;
        } else if (node->node_map & bit) {
            int32_t index = froglet_champ_index(node->node_map, bit);
            FrogletChampNode *child = froglet_champ_nodes(node)[index];
            FrogletChampNode *replaced = froglet_champ_set_in_place(definition, child, entry, hash, shift + 5, added, status);
            if (replaced == NULL)
                return NULL;
            if (replaced != child) {
                froglet_champ_nodes(node)[index] = replaced;
                froglet_champ_node_release(child, definition);
            }
            return node;
        }
    }
    if (found < 0)
        return froglet_champ_set_below(definition, node, entry, hash, shift, added, status);
    char *at = froglet_champ_entry(node, definition, found);
    froglet_champ_keep_key(definition, at, (char *)(uintptr_t)entry);
    froglet_champ_entry_release(definition, at);
    memcpy(at, entry, definition->entry_size);
    return node;
}

/* `set` on a map the caller is about to drop (see froglet_vector_set_reuse); `entry`'s counts are handed over. */
FROGLET_MAYBE_UNUSED static FrogletValue froglet_champ_set_reuse(FrogletValue value, const FrogletChampDef *definition,
        const char *entry, FrogletStatus *status) {
    FrogletPersistentMap *map = froglet_as_champ(value);
    if (map->references != 1 || map->root == NULL)
        return froglet_champ_set(map, definition, entry, status);
    bool added = false;
    uint32_t hash = froglet_champ_hash(definition, entry + definition->key_offset);
    FrogletChampNode *root = froglet_champ_set_in_place(definition, map->root, entry, hash, 0, &added, status);
    if (root == NULL)
        return froglet_null();
    if (root != map->root) {
        FrogletChampNode *old = map->root;
        map->root = root;
        froglet_champ_node_release(old, definition);
    }
    if (added)
        map->count++;
    /* The order read by position is the old map's. */
    froglet_mem_free(map->flattened);
    map->flattened = NULL;
    map->references++;
    return value;
}

/* Whether a node holds exactly one entry and no child: its parent inlines it. */
static inline bool froglet_champ_single(const FrogletChampNode *node) {
    return node->node_count == 0 && node->data_count == 1;
}

/*
 * Remove below a node: the new node, or the same one with a count of its own taken when the key was not there.
 * NULL on failure.
 */
FROGLET_MAYBE_UNUSED static FrogletChampNode *froglet_champ_remove_below(const FrogletChampDef *definition, FrogletChampNode *node,
        const void *key, uint32_t hash, int32_t shift, bool *removed, FrogletStatus *status) {
    if (node->collision) {
        for (int32_t index = 0; index < node->data_count; index++) {
            if (froglet_champ_keys_equal(definition, froglet_champ_entry(node, definition, index) + definition->key_offset,
                    key)) {
                *removed = true;
                return froglet_champ_rebuild(definition, node, 0, 0, index, -1, NULL, -1, -1, NULL, status);
            }
        }
        node->references++;
        return node;
    }
    uint32_t bit = 1u << froglet_champ_fragment(hash, shift);
    if (node->data_map & bit) {
        int32_t index = froglet_champ_index(node->data_map, bit);
        if (!froglet_champ_keys_equal(definition, froglet_champ_entry(node, definition, index) + definition->key_offset,
                key)) {
            node->references++;
            return node;
        }
        *removed = true;
        return froglet_champ_rebuild(definition, node, node->data_map & ~bit, node->node_map, index, -1, NULL, -1, -1,
            NULL, status);
    }
    if (!(node->node_map & bit)) {
        node->references++;
        return node;
    }
    int32_t index = froglet_champ_index(node->node_map, bit);
    FrogletChampNode *child = froglet_champ_remove_below(definition, froglet_champ_nodes(node)[index], key, hash,
        shift + 5, removed, status);
    if (child == NULL)
        return NULL;
    if (!*removed) {
        froglet_champ_node_release(child, definition);
        node->references++;
        return node;
    }
    if (froglet_champ_single(child)) {
        /* The canonical form: a child left with one entry gives it back to its parent. */
        char single[64];
        const char *entry = froglet_champ_entry(child, definition, 0);
        memcpy(single, entry, definition->entry_size);
        froglet_champ_entry_retain(definition, single);
        froglet_champ_node_release(child, definition);
        uint32_t data_map = node->data_map | bit;
        return froglet_champ_rebuild(definition, node, data_map, node->node_map & ~bit, -1,
            froglet_champ_index(data_map, bit), single, index, -1, NULL, status);
    }
    return froglet_champ_rebuild(definition, node, node->data_map, node->node_map, -1, -1, NULL, index, index, child,
        status);
}

/* `remove`: a new map without the key — the same map, with a count of its own, when the key was absent. */
FROGLET_MAYBE_UNUSED static FrogletValue froglet_champ_remove(FrogletPersistentMap *map, const FrogletChampDef *definition, const void *key,
        FrogletStatus *status) {
    if (map->root == NULL) {
        map->references++;
        return froglet_collection_marked(map, FROGLET_PERSISTENT_MAP, froglet_champ_cyclic(definition));
    }
    bool removed = false;
    FrogletChampNode *root = froglet_champ_remove_below(definition, map->root, key,
        froglet_champ_hash(definition, key), 0, &removed, status);
    if (root == NULL)
        return froglet_null();
    if (!removed) {
        froglet_champ_node_release(root, definition);
        map->references++;
        return froglet_collection_marked(map, FROGLET_PERSISTENT_MAP, froglet_champ_cyclic(definition));
    }
    if (map->count == 1) {
        froglet_champ_node_release(root, definition);
        root = NULL;
    }
    return froglet_champ_cell(definition, map->count - 1, root, status);
}

/*
 * `remove` below a node this map may own (see froglet_champ_set_in_place). From a node with a count of 1 the entry
 * is taken out where it lies and the later ones move down over it, which is the node froglet_champ_rebuild would
 * have made; a shared node goes through froglet_champ_remove_below, and so does the parent of a child left with one
 * entry, which the canonical form moves up into it. What comes back is `node`, holding no new count, or a new node
 * the caller puts in its place, letting go of `node`. NULL on failure.
 */
FROGLET_MAYBE_UNUSED static FrogletChampNode *froglet_champ_remove_in_place(const FrogletChampDef *definition,
        FrogletChampNode *node, const void *key, uint32_t hash, int32_t shift, bool *removed, FrogletStatus *status) {
    if (node->references != 1) {
        FrogletChampNode *result = froglet_champ_remove_below(definition, node, key, hash, shift, removed, status);
        /* The key was not there: the same node comes back with a count of its own, which this caller does not take. */
        if (result == node)
            node->references--;
        /* A copy that failed took nothing out. */
        if (result == NULL)
            *removed = false;
        return result;
    }
    int32_t found = -1;
    if (node->collision) {
        for (int32_t index = 0; index < node->data_count && found < 0; index++) {
            if (froglet_champ_keys_equal(definition, froglet_champ_entry(node, definition, index) + definition->key_offset, key))
                found = index;
        }
    } else {
        uint32_t bit = 1u << froglet_champ_fragment(hash, shift);
        if (node->data_map & bit) {
            int32_t index = froglet_champ_index(node->data_map, bit);
            if (froglet_champ_keys_equal(definition, froglet_champ_entry(node, definition, index) + definition->key_offset, key)) {
                found = index;
                node->data_map &= ~bit;
            }
        } else if (node->node_map & bit) {
            int32_t index = froglet_champ_index(node->node_map, bit);
            FrogletChampNode *child = froglet_champ_nodes(node)[index];
            FrogletChampNode *replaced = froglet_champ_remove_in_place(definition, child, key, hash, shift + 5, removed,
                status);
            if (replaced == NULL)
                return NULL;
            if (replaced != child) {
                froglet_champ_nodes(node)[index] = replaced;
                froglet_champ_node_release(child, definition);
            }
            if (*removed && froglet_champ_single(replaced)) {
                /* The canonical form, as in froglet_champ_remove_below: the child's one entry moves up. */
                char single[64];
                memcpy(single, froglet_champ_entry(replaced, definition, 0), definition->entry_size);
                froglet_champ_entry_retain(definition, single);
                uint32_t data_map = node->data_map | bit;
                return froglet_champ_rebuild(definition, node, data_map, node->node_map & ~bit, -1,
                    froglet_champ_index(data_map, bit), single, index, -1, NULL, status);
            }
            return node;
        }
    }
    if (found < 0)
        return node;
    char *at = froglet_champ_entry(node, definition, found);
    froglet_champ_entry_release(definition, at);
    memmove(at, at + definition->entry_size, (size_t)(node->data_count - 1 - found) * definition->entry_size);
    node->data_count--;
    *removed = true;
    return node;
}

/* `remove` on a map the caller is about to drop (see froglet_vector_set_reuse). */
FROGLET_MAYBE_UNUSED static FrogletValue froglet_champ_remove_reuse(FrogletValue value, const FrogletChampDef *definition,
        const void *key, FrogletStatus *status) {
    FrogletPersistentMap *map = froglet_as_champ(value);
    if (map->references != 1 || map->root == NULL)
        return froglet_champ_remove(map, definition, key, status);
    bool removed = false;
    FrogletChampNode *root = froglet_champ_remove_in_place(definition, map->root, key,
        froglet_champ_hash(definition, key), 0, &removed, status);
    if (root == NULL && !removed)
        return froglet_null();
    if (root == NULL) {
        /* No memory to move a child's last entry up, after the key was taken out in place: the map is one shorter. */
        map->count--;
        froglet_mem_free(map->flattened);
        map->flattened = NULL;
        return froglet_null();
    }
    if (root != map->root) {
        FrogletChampNode *old = map->root;
        map->root = root;
        froglet_champ_node_release(old, definition);
    }
    if (removed) {
        if (--map->count == 0) {
            map->root = NULL;
            froglet_champ_node_release(root, definition);
        }
        /* The order read by position is the old map's. */
        froglet_mem_free(map->flattened);
        map->flattened = NULL;
    }
    map->references++;
    return value;
}

FROGLET_MAYBE_UNUSED static void froglet_champ_flatten_node(FrogletChampNode *node, const FrogletChampDef *definition, char **out,
        int64_t *written) {
    for (int32_t index = 0; index < node->data_count; index++)
        out[(*written)++] = froglet_champ_entry(node, definition, index);
    for (int32_t index = 0; index < node->node_count; index++)
        froglet_champ_flatten_node(froglet_champ_nodes(node)[index], definition, out, written);
}

/* The entry at an iteration position, where it lies. The caller checked the position. */
static inline char *froglet_champ_entry_at(FrogletPersistentMap *map, const FrogletChampDef *definition, int64_t index,
        FrogletStatus *status) {
    if (map->flattened == NULL) {
        char **flattened = (char **)froglet_mem_alloc((size_t)map->count * sizeof(char *));
        if (flattened == NULL) {
            froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A Froglet persistent map could not be iterated.");
            return NULL;
        }
        FROGLET_ON_ALLOCATE((size_t)map->count * sizeof(char *));
        int64_t written = 0;
        froglet_champ_flatten_node(map->root, definition, flattened, &written);
        map->flattened = flattened;
    }
    return map->flattened[index];
}

/* A persistent map of a Map's entries, in the Map's order: `PersistentMap<K, V>(map)`. */
FROGLET_MAYBE_UNUSED static FrogletValue froglet_champ_from_map(FrogletMap *source, const FrogletMapDef *sourceDefinition,
        const FrogletChampDef *definition, FrogletStatus *status) {
    FrogletValue value = froglet_champ_new(definition, status);
    for (int64_t slot = 0; slot < source->used && !froglet_failed(status); slot++) {
        if (!froglet_map_alive(source, sourceDefinition, slot))
            continue;
        const char *from = froglet_map_entry(source, slot);
        char entry[64];
        memset(entry, 0, sizeof entry);
        memcpy(entry + definition->key_offset, from + sourceDefinition->key_offset,
            (size_t)(definition->value_offset - definition->key_offset));
        memcpy(entry + definition->value_offset, from + sourceDefinition->value_offset,
            (size_t)(definition->entry_size - definition->value_offset));
        froglet_champ_entry_retain(definition, entry);
        FrogletValue next = froglet_champ_set(froglet_as_champ(value), definition, entry, status);
        froglet_release(&value);
        value = next;
    }
    return value;
}

FROGLET_MAYBE_UNUSED static void froglet_release_champ(FrogletPersistentMap *map) {
    FrogletChampNode *root = map->root;
    map->root = NULL;
    froglet_champ_node_release(root, map->definition);
    froglet_mem_free(map->flattened);
    map->flattened = NULL;
    if (map->collector & FROGLET_BUFFERED) {
        map->collector = FROGLET_BUFFERED | FROGLET_BLACK;
        return;
    }
    froglet_cell_give_back(map, sizeof(FrogletPersistentMap));
}

/* `range(from, to)` of a SortedSet or a SortedMap: its keys from `from`, inclusive, to `to`, exclusive, in order,
 * as a PersistentList of them, stored as `keys` lays them out. */
FROGLET_MAYBE_UNUSED static FrogletValue froglet_sorted_range(const FrogletSortedTree *tree,
        const FrogletSortedDef *definition, const void *from, const void *to, const FrogletListDef *keys,
        FrogletStatus *status) {
    FrogletValue value = froglet_vector_new(keys, status);
    if (froglet_failed(status) || froglet_sorted_count(tree) == 0)
        return value;
    FrogletSortedNode *leaf = froglet_sorted_find_leaf(tree, definition, from);
    int64_t index = froglet_sorted_lower_bound(leaf, definition, leaf->count, from);
    for (; leaf != NULL; leaf = leaf->next, index = 0) {
        for (; index < leaf->count; index++) {
            const char *key = froglet_sorted_key(leaf, definition, index);
            if (froglet_sorted_compare(definition, key, to) >= 0)
                return value;
            froglet_sorted_retain_key(definition, key);
            if (!froglet_vector_append_owned(froglet_as_vector(value), keys, key, status)) {
                /* The count just taken goes back; the key itself stays where it is, in the tree. */
                if (froglet_sorted_counted_keys(definition)) {
                    FrogletValue taken;
                    memcpy(&taken, key, sizeof taken);
                    froglet_release_child(taken);
                }
                return value;
            }
        }
    }
    return value;
}

/* ------------------------------------------------------------------------------------------------------
 * SlotMap<T>: FletSlotMap.
 *
 * Generational handles over a dense array of values, reproduced exactly, because a handle is an Int a program
 * sees: the slot in the low 32 bits, the slot's generation — from 1, so no handle is 0 — in the 31 above. A
 * removal moves the last value into the hole and pushes the slot on a free list with its generation moved on; an
 * insertion takes the free list's head first, else a new slot; a slot at the last generation retires instead of
 * wrapping. `clear` frees the slots in dense order. Iteration is the dense order. Every insertion, replacement and
 * removal moves the version; `clear` only when there was something to clear.
 * ------------------------------------------------------------------------------------------------------ */

#define FROGLET_SLOT_RETIRED INT32_MIN
#define FROGLET_SLOT_LAST_GENERATION 0x7FFFFFFFu
#define FROGLET_SLOT_STALE "FLET2509"

/* A slot: a handle is checked, and its value found, by reading it alone. */
typedef struct FrogletSlot {
    uint32_t generation;
    /* The dense position of its value; negative when it has none (froglet_slots_marked, FROGLET_SLOT_RETIRED). */
    int32_t position;
} FrogletSlot;

/* A free slot holds the next free one, -1 at the end of the list, with the top bit set; a slot number has less than 31 bits. */
static inline int32_t froglet_slots_marked(int32_t next) { return (int32_t)((uint32_t)next | 0x80000000u); }
static inline int32_t froglet_slots_unmarked(int32_t position) { return (int32_t)((uint32_t)position << 1) >> 1; }

typedef struct FrogletSlotMap {
    int32_t references;
    int32_t version;
    const FrogletListDef *definition;
    /* The values, dense, and the slot of each. */
    int64_t count;
    int32_t value_capacity;
    /* The slots handed out. There is room for the next power of two, four at least. */
    int32_t slot_count;
    char *values;
    int32_t *slot_of_value;
    FrogletSlot *slots;
    int32_t free_head;
    uint8_t collector;
} FrogletSlotMap;

static inline FrogletSlotMap *froglet_as_slots(FrogletValue value) { return (FrogletSlotMap *)value.payload.reference; }

static inline FrogletValue froglet_slots_new(const FrogletListDef *definition, FrogletStatus *status) {
    froglet_family_used(FROGLET_SLOT_MAP, &froglet_family_slots);
    FrogletSlotMap *slots = (FrogletSlotMap *)froglet_cell_take(sizeof(FrogletSlotMap), definition->name, status);
    if (slots == NULL)
        return froglet_null();
    memset(slots, 0, sizeof *slots);
    slots->references = 1;
    slots->definition = definition;
    slots->free_head = -1;
    return froglet_collection_marked(slots, FROGLET_SLOT_MAP, definition->cyclic);
}

/* The value at a dense position, in iteration order. The caller checked the position. */
static inline char *froglet_slots_at(const FrogletSlotMap *slots, const FrogletListDef *definition, int64_t position) {
    return slots->values + (size_t)position * definition->element_size;
}

static inline int64_t froglet_slots_handle(uint32_t generation, int64_t slot) {
    return (int64_t)((uint64_t)generation << 32 | (uint32_t)slot);
}

/* The slot a live handle names, or -1 for a stale one: TryResolve. */
static inline int64_t froglet_slots_resolve(const FrogletSlotMap *slots, int64_t handle) {
    int64_t slot = (int64_t)(uint32_t)(handle & 0xFFFFFFFF);
    uint32_t generation = (uint32_t)((uint64_t)handle >> 32);
    if (handle > 0 && slot < slots->slot_count && generation != 0 && slots->slots[slot].generation == generation &&
            slots->slots[slot].position >= 0)
        return slot;
    return -1;
}

/* The value a live handle names, where it lies, or NULL. */
static inline char *froglet_slots_find(const FrogletSlotMap *slots, const FrogletListDef *definition, int64_t handle) {
    int64_t slot = froglet_slots_resolve(slots, handle);
    return slot < 0 ? NULL : froglet_slots_at(slots, definition, slots->slots[slot].position);
}

FROGLET_MAYBE_UNUSED static bool froglet_slots_grow(void **array, int64_t capacity, size_t element, FrogletStatus *status) {
    void *grown = froglet_mem_realloc(*array, (size_t)capacity * element);
    if (grown == NULL) {
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A Froglet slot map could not grow.");
        return false;
    }
    FROGLET_ON_ALLOCATE((size_t)capacity * element);
    *array = grown;
    return true;
}

/*
 * Makes room for one more value and takes its slot — the free list's head first — returning the handle, with the
 * slot's dense position written. The caller writes the value at froglet_slots_at(count - 1). -1 on failure.
 */
static inline int64_t froglet_slots_insert(FrogletSlotMap *slots, const FrogletListDef *definition,
        FrogletStatus *status) {
    if (slots->count == slots->value_capacity) {
        int64_t grown = slots->value_capacity == 0 ? 4 : (int64_t)slots->value_capacity * 2;
        if (grown > INT32_MAX || !froglet_slots_grow((void **)&slots->values, grown, definition->element_size, status) ||
                !froglet_slots_grow((void **)&slots->slot_of_value, grown, sizeof(int32_t), status))
            return -1;
        slots->value_capacity = (int32_t)grown;
    }
    int64_t slot;
    if (slots->free_head >= 0) {
        slot = slots->free_head;
        slots->free_head = froglet_slots_unmarked(slots->slots[slot].position);
    } else {
        slot = slots->slot_count;
        if (slot == 0 || (slot >= 4 && (slot & (slot - 1)) == 0)) {
            int64_t grown = slot == 0 ? 4 : slot * 2;
            if (grown > INT32_MAX || !froglet_slots_grow((void **)&slots->slots, grown, sizeof(FrogletSlot), status))
                return -1;
        }
        slots->slot_count++;
        slots->slots[slot].generation = 1;
    }
    slots->slot_of_value[slots->count] = (int32_t)slot;
    slots->slots[slot].position = (int32_t)slots->count;
    slots->count++;
    froglet_version_touch(&slots->version);
    return froglet_slots_handle(slots->slots[slot].generation, slot);
}

/* Release: the generation moves on and the slot goes on the free list, or retires at the last generation. */
static inline void froglet_slots_release_slot(FrogletSlotMap *slots, int64_t slot) {
    FrogletSlot *held = &slots->slots[slot];
    if (held->generation == FROGLET_SLOT_LAST_GENERATION) {
        held->position = FROGLET_SLOT_RETIRED;
        return;
    }
    held->generation++;
    held->position = froglet_slots_marked(slots->free_head);
    slots->free_head = (int32_t)slot;
}

/* `remove`: whether the handle was live; its value goes, the last one moving into the hole. */
static inline bool froglet_slots_remove(FrogletSlotMap *slots, const FrogletListDef *definition, int64_t handle) {
    int64_t slot = froglet_slots_resolve(slots, handle);
    if (slot < 0)
        return false;
    int64_t position = slots->slots[slot].position;
    int64_t last = slots->count - 1;
    /* Let go last, for what that calls can use this slot map (froglet_deque_clear). */
    FrogletValue old = definition->holds_references
        ? froglet_element_lent(definition, froglet_slots_at(slots, definition, position)) : froglet_null();
    if (position != last) {
        memcpy(froglet_slots_at(slots, definition, position), froglet_slots_at(slots, definition, last),
            definition->element_size);
        int32_t moved = slots->slot_of_value[last];
        slots->slot_of_value[position] = moved;
        slots->slots[moved].position = (int32_t)position;
    }
    slots->count--;
    froglet_slots_release_slot(slots, slot);
    froglet_version_touch(&slots->version);
    froglet_release_child(old);
    return true;
}

/* `handleAt`: the handle of the value at a dense position. The caller checked the position. */
static inline int64_t froglet_slots_handle_at(const FrogletSlotMap *slots, int64_t position) {
    int64_t slot = slots->slot_of_value[position];
    return froglet_slots_handle(slots->slots[slot].generation, slot);
}

static inline void froglet_slots_clear(FrogletSlotMap *slots, const FrogletListDef *definition) {
    if (slots->count == 0)
        return;
    for (int64_t position = 0; position < slots->count; position++)
        froglet_slots_release_slot(slots, slots->slot_of_value[position]);
    FrogletSlotMap held = *slots;
    slots->count = 0;
    froglet_version_touch(&slots->version);
    if (!definition->holds_references)
        return;
    /* As froglet_deque_clear. */
    slots->values = NULL;
    slots->value_capacity = 0;
    for (int64_t position = 0; position < held.count; position++)
        froglet_element_release(definition, froglet_slots_at(&held, definition, position));
    if (slots->values != NULL) {
        froglet_mem_free(held.values);
        return;
    }
    slots->values = held.values;
    slots->value_capacity = held.value_capacity;
}

static inline void froglet_slots_free_storage(FrogletSlotMap *slots) {
    froglet_mem_free(slots->values);
    froglet_mem_free(slots->slot_of_value);
    froglet_mem_free(slots->slots);
    slots->values = NULL;
    slots->slot_of_value = NULL;
    slots->slots = NULL;
}

FROGLET_MAYBE_UNUSED static void froglet_release_slots(FrogletSlotMap *slots) {
    const FrogletListDef *definition = slots->definition;
    if (definition->holds_references) {
        int64_t count = slots->count;
        slots->count = 0;
        for (int64_t position = 0; position < count; position++)
            froglet_element_release(definition, froglet_slots_at(slots, definition, position));
    }
    slots->count = 0;
    froglet_slots_free_storage(slots);
    if (slots->collector & FROGLET_BUFFERED) {
        slots->collector = FROGLET_BUFFERED | FROGLET_BLACK;
        return;
    }
    froglet_cell_give_back(slots, sizeof(FrogletSlotMap));
}

/* ------------------------------------------------------------------------------------------------------
 * What every collection answers alike.
 * ------------------------------------------------------------------------------------------------------ */

static inline int64_t froglet_collection_count(FrogletValue value) {
    switch (value.kind) {
        case FROGLET_SET:
            return froglet_as_map(value)->count;
        case FROGLET_DEQUE:
            return froglet_as_deque(value)->count;
        case FROGLET_PRIORITY_QUEUE:
            return froglet_as_queue(value)->count;
        case FROGLET_SORTED_SET:
        case FROGLET_SORTED_MAP:
            return froglet_sorted_count(froglet_as_sorted(value));
        case FROGLET_PERSISTENT_LIST:
            return froglet_as_vector(value)->count;
        case FROGLET_PERSISTENT_MAP:
            return froglet_as_champ(value)->count;
        case FROGLET_SLOT_MAP:
            return froglet_as_slots(value)->count;
        default:
            return 0;
    }
}

static inline const void *froglet_collection_definition(FrogletValue value) {
    switch (value.kind) {
        /* A record field typed List<String> or Map<String, Int> checks its list's or map's layout too. */
        case FROGLET_LIST:
            return froglet_as_list(value)->definition;
        case FROGLET_MAP:
        case FROGLET_SET:
            return froglet_as_map(value)->definition;
        case FROGLET_DEQUE:
            return froglet_as_deque(value)->definition;
        case FROGLET_PRIORITY_QUEUE:
            return froglet_as_queue(value)->definition;
        case FROGLET_SORTED_SET:
        case FROGLET_SORTED_MAP:
            return froglet_as_sorted(value)->definition;
        case FROGLET_PERSISTENT_LIST:
            return froglet_as_vector(value)->definition;
        case FROGLET_PERSISTENT_MAP:
            return froglet_as_champ(value)->definition;
        case FROGLET_SLOT_MAP:
            return froglet_as_slots(value)->definition;
        default:
            return NULL;
    }
}

static inline bool froglet_map_def_matches(FrogletValue value, const void *expected) {
    const FrogletMapDef *have = froglet_as_map(value)->definition;
    const FrogletMapDef *want = (const FrogletMapDef *)expected;
    return have != NULL && want != NULL &&
        have->key_kind == want->key_kind && have->value_kind == want->value_kind &&
        have->entry_size == want->entry_size && have->key_offset == want->key_offset &&
        have->value_offset == want->value_offset;
}

/*
 * Reading a collection out of a dynamic value: the kind and the layout are checked, as froglet_expect_map
 * checks a map's, and the value is the collection itself, borrowed from the slot it was read from.
 */
static inline FrogletValue froglet_expect_collection(FrogletValue value, uint8_t kind, const void *definition,
        FrogletStatus *status) {
    if (value.kind != kind) {
        froglet_fail(status, FROGLET_KIND_MISMATCH, "A Froglet value of the wrong kind reached a typed slot.");
        return froglet_null();
    }
    const void *actual = froglet_collection_definition(value);
    if (actual != definition) {
        if (kind == FROGLET_DEQUE) {
            const FrogletListDef *have = (const FrogletListDef *)actual;
            const FrogletListDef *want = (const FrogletListDef *)definition;
            if (have != NULL && want != NULL &&
                    have->element_kind == want->element_kind &&
                    have->element_size == want->element_size &&
                    have->record == want->record &&
                    have->holds_references == want->holds_references)
                return value;
        }
        froglet_fail(status, FROGLET_KIND_MISMATCH, "A Froglet value of the wrong kind reached a typed slot.");
        return froglet_null();
    }
    return value;
}

/* Frees a collection whose count reached zero. Written once in each family's own function (froglet-rt.c), where the kind
 * is known and only its case is left; so are froglet_display_known and what froglet-rt.c has of the kind. */
static inline FROGLET_ALWAYS_INLINE void froglet_release_known(FrogletValue value) {
    switch (value.kind) {
        case FROGLET_SET:
            froglet_release_map(froglet_as_map(value));
            return;
        case FROGLET_DEQUE:
            froglet_release_deque(froglet_as_deque(value));
            return;
        case FROGLET_PRIORITY_QUEUE:
            froglet_release_queue(froglet_as_queue(value));
            return;
        case FROGLET_SORTED_SET:
        case FROGLET_SORTED_MAP:
            froglet_release_sorted(froglet_as_sorted(value));
            return;
        case FROGLET_PERSISTENT_LIST:
            froglet_release_vector(froglet_as_vector(value));
            return;
        case FROGLET_PERSISTENT_MAP:
            froglet_release_champ(froglet_as_champ(value));
            return;
        case FROGLET_SLOT_MAP:
            froglet_release_slots(froglet_as_slots(value));
            return;
        default:
            return;
    }
}

/* A stored element that is not a record, as the dynamic value it is. */
static inline FrogletValue froglet_element_boxed(const FrogletListDef *definition, const char *at) {
    if (definition->holds_references)
        return froglet_element_lent(definition, at);
    FrogletFieldSlot slot = { 0, definition->element_kind, NULL };
    return froglet_slot_read_at(at, &slot);
}

/* A map value stored by kind — a scalar or a counted value — as the dynamic value it is. */
static inline FrogletValue froglet_entry_part_boxed(uint8_t kind, const char *at) {
    if (froglet_map_counted(kind))
        return froglet_part_read(kind, at);
    FrogletFieldSlot slot = { 0, kind, NULL };
    return froglet_slot_read_at(at, &slot);
}

/*
 * Structural equality of two persistent collections of the same kind, as FletValue.Equals compares them: two lists
 * element by element in order, two maps key by key whatever their order, each value compared to the value the
 * other map holds for the key. Two layouts can hold equal values — an Int and a Float of the same magnitude are
 * equal — so a mixed comparison reads both as dynamic values.
 */
static inline FROGLET_ALWAYS_INLINE bool froglet_persistent_equals(FrogletValue left, FrogletValue right) {
    if (left.payload.reference == right.payload.reference)
        return true;
    if (left.kind == FROGLET_PERSISTENT_LIST) {
        const FrogletPersistentList *a = froglet_as_vector(left);
        const FrogletPersistentList *b = froglet_as_vector(right);
        if (a->count != b->count)
            return false;
        bool same = a->definition == b->definition;
        bool records = a->definition->element_kind == FROGLET_RECORD || b->definition->element_kind == FROGLET_RECORD;
        if (!same && records)
            return a->count == 0;
        for (int64_t index = 0; index < a->count; index++) {
            const char *x = froglet_vector_at(a, a->definition, index);
            const char *y = froglet_vector_at(b, b->definition, index);
            if (same ? !froglet_elements_equal(a->definition, x, y)
                     : !froglet_equals(froglet_element_boxed(a->definition, x), froglet_element_boxed(b->definition, y)))
                return false;
        }
        return true;
    }
    FrogletPersistentMap *a = froglet_as_champ(left);
    FrogletPersistentMap *b = froglet_as_champ(right);
    if (a->count != b->count)
        return false;
    if (a->count == 0)
        return true;
    if (a->definition->key_kind != b->definition->key_kind)
        return false;
    FrogletStatus status = FROGLET_OK;
    for (int64_t index = 0; index < a->count; index++) {
        const char *entry = froglet_champ_entry_at(a, a->definition, index, &status);
        if (entry == NULL)
            return false;
        const char *other = froglet_champ_find(b, b->definition, entry + a->definition->key_offset);
        if (other == NULL ||
                !froglet_equals(froglet_entry_part_boxed(a->definition->value_kind, entry + a->definition->value_offset),
                    froglet_entry_part_boxed(b->definition->value_kind, other + b->definition->value_offset)))
            return false;
    }
    return true;
}

/* A persistent collection's hash, consistent with froglet_persistent_equals: in order for a list, summed for a map. */
static inline FROGLET_ALWAYS_INLINE uint64_t froglet_persistent_hash(FrogletValue value) {
    if (value.kind == FROGLET_PERSISTENT_LIST) {
        const FrogletPersistentList *list = froglet_as_vector(value);
        uint64_t hash = 0x9E3779B97F4A7C15ull ^ (uint64_t)list->count;
        for (int64_t index = 0; index < list->count; index++) {
            hash = (hash ^ froglet_element_hash(list->definition, froglet_vector_at(list, list->definition, index))) *
                0x9E3779B97F4A7C15ull;
            hash ^= hash >> 29;
        }
        return hash;
    }
    FrogletPersistentMap *map = froglet_as_champ(value);
    const FrogletChampDef *definition = map->definition;
    uint64_t sum = (uint64_t)map->count;
    FrogletStatus status = FROGLET_OK;
    for (int64_t index = 0; index < map->count; index++) {
        const char *entry = froglet_champ_entry_at(map, definition, index, &status);
        if (entry == NULL)
            break;
        uint64_t pair = (froglet_hash_mix(froglet_entry_part_boxed(definition->key_kind, entry + definition->key_offset)) ^
            0x51ed270b2a1d4c3bull) * 0x9E3779B97F4A7C15ull;
        pair ^= froglet_hash_mix(froglet_entry_part_boxed(definition->value_kind, entry + definition->value_offset));
        sum += pair * 0xff51afd7ed558ccdull;
    }
    return sum;
}

/* ------------------------------------------------------------------------------------------------------
 * Display, as FletValue.FormatSequence, FormatEntries and FormatPriorityQueue render these: `Set{a, b}`,
 * `Deque[a, b]`, `PriorityQueue[item: priority, …]` in pop order, with the budgets of every display.
 * ------------------------------------------------------------------------------------------------------ */

/* Opens a sequence, or writes the marker of one already being displayed. */
static inline bool froglet_display_open(FrogletDisplay *display, const void *cell, const char *open, const char *close) {
    if (!froglet_display_enter(display, cell)) {
        froglet_display_append(display, open, (int64_t)strlen(open));
        froglet_display_append(display, "...", 3);
        froglet_display_append(display, close, (int64_t)strlen(close));
        return false;
    }
    froglet_display_append(display, open, (int64_t)strlen(open));
    return true;
}

static inline void froglet_display_close(FrogletDisplay *display, const char *close) {
    if (!display->limited)
        froglet_display_append(display, close, (int64_t)strlen(close));
    froglet_display_leave(display);
}

/* The separator before an element, false once the display has run out of budget. */
static inline bool froglet_display_next(FrogletDisplay *display, bool *first) {
    if (display->limited)
        return false;
    if (!*first)
        froglet_display_append(display, ", ", 2);
    *first = false;
    return !display->limited;
}

FROGLET_MAYBE_UNUSED static void froglet_display_queue(FrogletDisplay *display, const FrogletPriorityQueue *queue, int depth) {
    if (!froglet_display_open(display, queue, "PriorityQueue[", "]"))
        return;
    const FrogletQueueDef *definition = queue->definition;
    /* A heap's array order means nothing to a reader: a copy is emptied root by root, which is pop order. */
    char *heap = NULL;
    if (queue->count > 0) {
        heap = (char *)froglet_mem_alloc((size_t)queue->count * definition->entry_size);
        if (heap == NULL) {
            froglet_fail(display->status, FROGLET_OUT_OF_MEMORY, "A Froglet display could not be built.");
            froglet_display_leave(display);
            return;
        }
        memcpy(heap, queue->entries, (size_t)queue->count * definition->entry_size);
    }
    bool first = true;
    char *root = (char *)froglet_mem_alloc(definition->entry_size);
    for (int64_t remaining = queue->count; remaining > 0 && root != NULL; remaining--) {
        if (!froglet_display_next(display, &first))
            break;
        memcpy(root, heap, definition->entry_size);
        froglet_queue_sift_out(heap, definition, remaining);
        froglet_display_element(display, definition->item, root + definition->item_offset, depth + 1);
        if (display->limited)
            break;
        /* `": " + FormatPriority(priority)` is one append in FormatPriorityQueue, so it is one here: a display
         * that runs out of budget cuts it whole or not at all, at the same character. */
        FrogletQueueHead head;
        memcpy(&head, root, sizeof head);
        char text[40] = { ':', ' ' };
        int length = froglet_format_f64(head.priority, text + 2);
        froglet_display_append(display, text, length + 2);
    }
    froglet_mem_free(root);
    froglet_mem_free(heap);
    froglet_display_close(display, "]");
}

/* A collection of this file, displayed. */
static inline FROGLET_ALWAYS_INLINE void froglet_display_known(FrogletDisplay *display, FrogletValue value, int depth) {
    switch (value.kind) {
        case FROGLET_SET: {
            const FrogletMap *set = froglet_as_map(value);
            if (!froglet_display_open(display, set, "Set{", "}"))
                return;
            bool first = true;
            for (int64_t slot = 0; slot < set->used; slot++) {
                if (!froglet_map_alive(set, set->definition, slot))
                    continue;
                if (!froglet_display_next(display, &first))
                    break;
                froglet_display_entry_part(display, set->definition->key_kind,
                    froglet_map_entry(set, slot) + set->definition->key_offset, depth + 1);
            }
            froglet_display_close(display, "}");
            return;
        }
        case FROGLET_DEQUE: {
            const FrogletDeque *deque = froglet_as_deque(value);
            if (!froglet_display_open(display, deque, "Deque[", "]"))
                return;
            bool first = true;
            for (int64_t position = 0; position < deque->count; position++) {
                if (!froglet_display_next(display, &first))
                    break;
                froglet_display_element(display, deque->definition, froglet_deque_at(deque, deque->definition, position),
                    depth + 1);
            }
            froglet_display_close(display, "]");
            return;
        }
        case FROGLET_PRIORITY_QUEUE:
            froglet_display_queue(display, froglet_as_queue(value), depth);
            return;
        case FROGLET_SLOT_MAP: {
            const FrogletSlotMap *slots = froglet_as_slots(value);
            if (!froglet_display_open(display, slots, "SlotMap[", "]"))
                return;
            bool first = true;
            for (int64_t position = 0; position < slots->count; position++) {
                if (!froglet_display_next(display, &first))
                    break;
                froglet_display_element(display, slots->definition, froglet_slots_at(slots, slots->definition, position),
                    depth + 1);
            }
            froglet_display_close(display, "]");
            return;
        }
        case FROGLET_PERSISTENT_LIST: {
            const FrogletPersistentList *list = froglet_as_vector(value);
            if (!froglet_display_open(display, list, "PersistentList[", "]"))
                return;
            bool first = true;
            for (int64_t index = 0; index < list->count; index++) {
                if (!froglet_display_next(display, &first))
                    break;
                froglet_display_element(display, list->definition, froglet_vector_at(list, list->definition, index),
                    depth + 1);
            }
            froglet_display_close(display, "]");
            return;
        }
        case FROGLET_PERSISTENT_MAP: {
            /* FormatEntries in the trie's iteration order. */
            FrogletPersistentMap *map = froglet_as_champ(value);
            const FrogletChampDef *definition = map->definition;
            if (!froglet_display_open(display, map, "PersistentMap{", "}"))
                return;
            bool first = true;
            for (int64_t index = 0; index < map->count; index++) {
                if (!froglet_display_next(display, &first))
                    break;
                const char *entry = froglet_champ_entry_at(map, definition, index, display->status);
                if (entry == NULL)
                    break;
                froglet_display_entry_part(display, definition->key_kind, entry + definition->key_offset, depth + 1);
                if (display->limited)
                    break;
                froglet_display_append(display, ": ", 2);
                if (!display->limited)
                    froglet_display_entry_part(display, definition->value_kind, entry + definition->value_offset,
                        depth + 1);
            }
            froglet_display_close(display, "}");
            return;
        }
        case FROGLET_SORTED_SET:
        case FROGLET_SORTED_MAP: {
            /* FormatSequence for a SortedSet, FormatEntries for a SortedMap: ascending key order. */
            const FrogletSortedTree *tree = froglet_as_sorted(value);
            const FrogletSortedDef *definition = tree->definition;
            bool map = value.kind == FROGLET_SORTED_MAP;
            if (!froglet_display_open(display, tree, map ? "SortedMap{" : "SortedSet{", "}"))
                return;
            bool first = true;
            for (FrogletSortedNode *leaf = tree->first; leaf != NULL && !display->limited; leaf = leaf->next) {
                for (int32_t index = 0; index < leaf->count; index++) {
                    if (!froglet_display_next(display, &first))
                        break;
                    froglet_display_entry_part(display, definition->key_kind,
                        froglet_sorted_key(leaf, definition, index), depth + 1);
                    if (!map)
                        continue;
                    if (display->limited)
                        break;
                    froglet_display_append(display, ": ", 2);
                    if (!display->limited)
                        froglet_display_entry_part(display, definition->value_kind,
                            froglet_sorted_value(leaf, definition, index), depth + 1);
                }
            }
            froglet_display_close(display, "}");
            return;
        }
        default:
            froglet_fail(display->status, FROGLET_DISPLAY_FAILED, "The native runtime cannot display this value.");
            return;
    }
}

/* Any of them; froglet_display_value comes here for their kinds. */
FROGLET_MAYBE_UNUSED static void froglet_display_collection(FrogletDisplay *display, FrogletValue value, int depth) {
    if (FROGLET_IS_FAMILY_KIND(value.kind)) {
        froglet_family_of(value.kind)->display(display, value, depth);
        return;
    }
    value.kind = FROGLET_SET;
    froglet_display_known(display, value, depth);
}

/* ------------------------------------------------------------------------------------------------------
 * List.sort: FletListSort.
 *
 * In place, ascending and stable. Without a comparator the values are ordered as FletKeyOrder orders sorted keys:
 * numbers among themselves, exactly (an Int and a Float by value), or Strings among themselves, by UTF-16 code unit;
 * anything else, a NaN, or numbers mixed with Strings fails FLET2508 before anything moves. With one, `compare(a, b)`
 * answers negative when a goes first, positive when b does, zero for a tie; an answer that is not an Int is FLET3002,
 * and a comparator that changes the List it is sorting fails FLET2504 as soon as it returns.
 *
 * The loop is the virtual machine's, pair for pair, so a comparator with side effects observes the same calls: a
 * bottom-up merge sort over a copy, runs of width 1, 2, 4… merged left to right, each merge calling
 * compare(left, right) and taking the left value unless the answer is positive. The copy is written back once, on
 * success, so a failure leaves the List as it was; the version moves on every success, an empty List's included.
 * A List of Ints in their natural order is sorted in place by qsort: equal Ints cannot be told apart, so stability
 * is not observable there.
 * ------------------------------------------------------------------------------------------------------ */

#define FROGLET_SORT_UNORDERED "FLET2508"

/* An Int against a Float, exactly: FletKeyOrder.CompareIntegerToFloat. */
static inline int froglet_sort_compare_i64_f64(int64_t integer, double value) {
    if (value >= 9.2233720368547758e18)
        return -1;
    if (value < -9.2233720368547758e18)
        return 1;
    int64_t truncated = (int64_t)value;
    if (integer != truncated)
        return integer < truncated ? -1 : 1;
    double fraction = value - (double)truncated;
    return fraction > 0 ? -1 : fraction < 0 ? 1 : 0;
}

/* The natural order's family of a value: 1 a number, 2 a String, 0 nothing sort() can order (a NaN included). */
static inline int froglet_sort_family(FrogletValue value) {
    if (value.kind == FROGLET_INTEGER)
        return 1;
    if (value.kind == FROGLET_FLOAT)
        return isnan(froglet_as_f64(value)) ? 0 : 1;
    return value.kind == FROGLET_STRING ? 2 : 0;
}

/* Two values of one family in the natural order: FletKeyOrder.Compare. -0.0 and 0.0 tie. */
static inline int froglet_sort_natural_compare(FrogletValue a, FrogletValue b) {
    if (a.kind == FROGLET_STRING)
        return froglet_text_compare(froglet_as_text(a), froglet_as_text(b));
    if (a.kind == FROGLET_INTEGER && b.kind == FROGLET_INTEGER) {
        int64_t x = froglet_as_i64(a);
        int64_t y = froglet_as_i64(b);
        return (x > y) - (x < y);
    }
    if (a.kind == FROGLET_FLOAT && b.kind == FROGLET_FLOAT) {
        double x = froglet_as_f64(a);
        double y = froglet_as_f64(b);
        return (x > y) - (x < y);
    }
    return a.kind == FROGLET_INTEGER
        ? froglet_sort_compare_i64_f64(froglet_as_i64(a), froglet_as_f64(b))
        : -froglet_sort_compare_i64_f64(froglet_as_i64(b), froglet_as_f64(a));
}

/* An element where it lies, as a value: borrowed for a counted one, a fresh cell for a record (owned is set). */
static inline FrogletValue froglet_sort_element(const FrogletListDef *definition, const char *at, bool *owned) {
    *owned = false;
    if (definition->element_kind == FROGLET_RECORD) {
        *owned = true;
        return froglet_inline_record_read(definition->record, at);
    }
    if (definition->holds_references)
        return froglet_element_lent(definition, at);
    FrogletFieldSlot slot = { 0, definition->element_kind, NULL };
    return froglet_slot_read_at(at, &slot);
}

FROGLET_MAYBE_UNUSED static int froglet_sort_i64_order(const void *left, const void *right) {
    int64_t a;
    int64_t b;
    memcpy(&a, left, sizeof a);
    memcpy(&b, right, sizeof b);
    return (a > b) - (a < b);
}

typedef struct FrogletSortRun {
    FrogletList *list;
    const FrogletListDef *definition;
    FrogletClosure *compare;
    int32_t version;
    FrogletStatus *status;
} FrogletSortRun;

/* compare(left, right) <= 0, which takes the left value; false with *failed set when the comparator failed. */
FROGLET_MAYBE_UNUSED static bool froglet_sort_takes_left(FrogletSortRun *run, const char *left, const char *right, bool *failed) {
    bool left_owned;
    bool right_owned;
    FrogletValue a = froglet_sort_element(run->definition, left, &left_owned);
    FrogletValue b = froglet_sort_element(run->definition, right, &right_owned);
    if (run->compare == NULL) {
        int order = froglet_sort_natural_compare(a, b);
        if (left_owned)
            froglet_release(&a);
        if (right_owned)
            froglet_release(&b);
        return order <= 0;
    }
    /* The comparator may drop the List's own hold on an element (list.clear()): each argument is held for the call. */
    if (!left_owned)
        a = froglet_retain(a);
    if (!right_owned)
        b = froglet_retain(b);
    FrogletValue arguments[2] = { a, b };
    FrogletValue answer = run->compare->definition->invoke(run->compare, arguments, run->status);
    froglet_release(&a);
    froglet_release(&b);
    int64_t order = 0;
    if (froglet_failed(run->status)) {
        *failed = true;
    } else if (run->list->version != run->version) {
        froglet_fail(run->status, FROGLET_LIST_MODIFIED, "The List changed while sort was ordering it.");
        *failed = true;
    } else if (answer.kind != FROGLET_INTEGER) {
        froglet_fail(run->status, FROGLET_COLLECTION_ARGUMENT, "A sort comparator returns an Int.");
        *failed = true;
    } else {
        order = froglet_as_i64(answer);
    }
    froglet_release(&answer);
    return order <= 0;
}

/* list.sort() with has_compare false, list.sort(compare) with it true. */
FROGLET_MAYBE_UNUSED static void froglet_list_sort(FrogletValue list_value, FrogletValue compare, bool has_compare,
        FrogletStatus *status) {
    FrogletList *list = froglet_as_list(list_value);
    const FrogletListDef *definition = list->definition;
    int64_t count = list->count;
    size_t size = definition->element_size;
    FrogletClosure *closure = NULL;
    if (has_compare) {
        closure = froglet_function_target(compare, 2, status);
        if (closure == NULL)
            return;
    } else if (definition->element_kind == FROGLET_INTEGER && !definition->holds_references) {
        if (count > 1)
            qsort(list->items, (size_t)count, sizeof(int64_t), froglet_sort_i64_order);
        froglet_list_touch(list);
        return;
    } else {
        int family = 0;
        for (int64_t index = 0; index < count; index++) {
            bool owned;
            FrogletValue value = froglet_sort_element(definition, (const char *)list->items + (size_t)index * size, &owned);
            int this_family = froglet_sort_family(value);
            if (owned)
                froglet_release(&value);
            if (this_family == 0 || (index > 0 && this_family != family)) {
                froglet_fail(status, FROGLET_SORT_UNORDERED,
                    "sort() orders numbers or Strings, one kind per List; give sort a comparator.");
                return;
            }
            family = this_family;
        }
    }
    if (count < 2) {
        froglet_list_touch(list);
        return;
    }

    size_t bytes = (size_t)count * size;
    char *scratch = (char *)froglet_mem_alloc(bytes * 2);
    if (scratch == NULL) {
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A sort could not allocate its scratch space.");
        return;
    }
    /* The comparator may drop the last other hold on the List or on itself: both are held until the sort is over. */
    list_value = froglet_retain(list_value);
    if (has_compare)
        compare = froglet_retain(compare);
    memcpy(scratch, list->items, bytes);
    char *source = scratch;
    char *target = scratch + bytes;
    FrogletSortRun run = { list, definition, closure, list->version, status };
    bool failed = false;
    for (int64_t width = 1; width < count && !failed; width *= 2) {
        for (int64_t start = 0; start < count && !failed; start += 2 * width) {
            int64_t middle = start + width < count ? start + width : count;
            int64_t high = start + 2 * width < count ? start + 2 * width : count;
            int64_t left = start;
            int64_t right = middle;
            int64_t next = start;
            while (left < middle && right < high) {
                bool take_left = froglet_sort_takes_left(&run, source + (size_t)left * size,
                    source + (size_t)right * size, &failed);
                if (failed)
                    break;
                memcpy(target + (size_t)next++ * size, source + (size_t)(take_left ? left++ : right++) * size, size);
            }
            if (failed)
                break;
            if (left < middle)
                memcpy(target + (size_t)next * size, source + (size_t)left * size, (size_t)(middle - left) * size);
            next += middle - left;
            if (right < high)
                memcpy(target + (size_t)next * size, source + (size_t)right * size, (size_t)(high - right) * size);
        }
        char *swap = source;
        source = target;
        target = swap;
    }
    if (!failed) {
        memcpy(list->items, source, bytes);
        froglet_list_touch(list);
    }
    froglet_mem_free(scratch);
    if (has_compare)
        froglet_release(&compare);
    froglet_release(&list_value);
}

#endif /* FROGLET_RT_COLLECTIONS_H */
