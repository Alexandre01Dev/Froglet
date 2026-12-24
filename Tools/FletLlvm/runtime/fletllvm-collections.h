/* The collections the code knows the insides of: how each form of them holds its keys, values and elements, and what the
 * code calls on one whose form it knows. Included by fletllvm-full-rt.c, and by fletllvm-inline.c, whose functions clang
 * writes into the code that calls them: the short ones are in both, the long ones in the runtime alone.
 *
 * A form is a number the emitter works out (Kinds.typed): an element is 0 a value of any kind, 1 an Int, 2 a Float; a key
 * 0 a value of any kind, 1 an Int, 2 a Float, 3 a String. A map's is its key's plus 8 times its value's; a Set's its
 * key's plus 24. A key whose form is known goes by one word, the Int, the double's bits or the String's cell; a value by
 * two, its bits and its tag, of which an Int's or a Float's tag is not read. */
#ifndef FLETLLVM_COLLECTIONS_H
#define FLETLLVM_COLLECTIONS_H

#define FLETLLVM_KEY(FORM) ((FORM) & 7)
#define FLETLLVM_VALUE(FORM) ((FORM) >> 3)
#define FLETLLVM_SET_FORM 24

/* An entry of a table: its hash in 8 bytes, its key, its value; or, where the keys are all Ints or all Strings, the key in
 * 8 bytes and the value alone (a bare table: froglet-rt-text.h). */
#define FLETLLVM_TABLE(NAME, KEY, HASH_SIZE, KEY_SIZE, VALUE, VALUE_SIZE, CYCLIC) \
    { NAME, KEY, VALUE, (uint16_t)((HASH_SIZE) + (KEY_SIZE) + (VALUE_SIZE)), HASH_SIZE, \
      (uint16_t)((VALUE_SIZE) > 0 ? (HASH_SIZE) + (KEY_SIZE) : 0), CYCLIC }
#define FLETLLVM_TABLES(KEYS, VALUE, VALUE_SIZE, CYCLIC) \
    FLETLLVM_TABLE(KEYS "Any" FLETLLVM_CLOSE, FROGLET_MAP_ANY, 8, 16, VALUE, VALUE_SIZE, true), \
    FLETLLVM_TABLE(KEYS "Int" FLETLLVM_CLOSE, FROGLET_INTEGER, 0, 8, VALUE, VALUE_SIZE, CYCLIC), \
    FLETLLVM_TABLE(KEYS "Float" FLETLLVM_CLOSE, FROGLET_MAP_ANY, 8, 16, VALUE, VALUE_SIZE, CYCLIC), \
    FLETLLVM_TABLE(KEYS "String" FLETLLVM_CLOSE, FROGLET_MAP_TEXT, 0, 8, VALUE, VALUE_SIZE, CYCLIC), \
    { NULL, 0, 0, 0, 0, 0, false }, { NULL, 0, 0, 0, 0, 0, false }, { NULL, 0, 0, 0, 0, 0, false }, { NULL, 0, 0, 0, 0, 0, false }

static const FrogletMapDef fletllvm_tables[32] = {
#define FLETLLVM_CLOSE ", Any>"
    FLETLLVM_TABLES("Map<", FROGLET_MAP_ANY, 16, true),
#undef FLETLLVM_CLOSE
#define FLETLLVM_CLOSE ", Int>"
    FLETLLVM_TABLES("Map<", FROGLET_INTEGER, 8, false),
#undef FLETLLVM_CLOSE
#define FLETLLVM_CLOSE ", Float>"
    FLETLLVM_TABLES("Map<", FROGLET_FLOAT, 8, false),
#undef FLETLLVM_CLOSE
#define FLETLLVM_CLOSE ">"
    FLETLLVM_TABLES("Set<", FROGLET_NULL, 0, false)
#undef FLETLLVM_CLOSE
};
_Static_assert(sizeof(FrogletValue) == 16 && offsetof(FrogletValue, payload) == 0 && offsetof(FrogletMap, version) == 4 &&
    offsetof(FrogletMap, count) == 8 && offsetof(FrogletMap, entries) == 32, "FullWriter reads a table's entries in place");

static inline FrogletMap *fletllvm_table_of(uint64_t cell) { return (FrogletMap *)(uintptr_t)cell; }

/* A value from its two words; a key from its word. */
static inline FrogletValue fletllvm_whole(uint64_t bits, uint64_t tag) {
    FrogletValue value = froglet_null();
    value.payload.bits = bits;
    value.kind = (uint8_t)tag;
    value.auxiliary = (uint8_t)(tag >> 8);
    value.variant = (uint16_t)(tag >> 16);
    return value;
}

static inline FrogletValue fletllvm_key_of(int32_t form, uint64_t word) {
    return fletllvm_whole(word, FLETLLVM_KEY(form) == 1 ? FROGLET_INTEGER : FLETLLVM_KEY(form) == 2 ? FROGLET_FLOAT : FROGLET_STRING);
}

/* In the runtime alone: a key that is not there added, a table made whole again, a buffer made longer. */
int64_t fletllvm_table_insert(uint64_t cell, int32_t form, uint64_t key, FrogletStatus *status);
void fletllvm_table_compact(uint64_t cell);
void fletllvm_table_thin(uint64_t cell);
void fletllvm_deque_room(uint64_t cell, FrogletStatus *status);
void fletllvm_fail_empty(FrogletStatus *status, int32_t what);

/* The entry of a key, an Int or a String as the form says, or -1. */
int64_t fletllvm_table_find(uint64_t cell, int32_t form, uint64_t key) {
    const FrogletMap *map = fletllvm_table_of(cell);
    if (FLETLLVM_KEY(form) == 1)
        return froglet_map_find_i64(map, &fletllvm_tables[form], (int64_t)key);
    return froglet_map_find_text(map, &fletllvm_tables[form], fletllvm_key_of(form, key));
}

/* The entry of an Int key: the one there is, or one added as froglet_map_insert_at adds it (`added`), in the one probe. -1 when
 * the table has no room for it, which fletllvm_table_insert makes. */
static inline FROGLET_ALWAYS_INLINE int64_t fletllvm_table_reach(FrogletMap *map, int32_t form, int64_t key, bool *added) {
    const FrogletMapDef *layout = &fletllvm_tables[form];
    size_t mask = (size_t)map->index_mask, position = froglet_map_position_i64(key) & mask, marker = SIZE_MAX;
    int32_t slot;
    *added = false;
    while ((slot = map->index[position]) != FROGLET_MAP_EMPTY) {
        if (FROGLET_LIKELY(slot >= 0)) {
            if (FROGLET_LIKELY(froglet_map_key_matches(map, layout, slot, key)))
                return slot;
        } else if (marker == SIZE_MAX) {
            marker = position;
        }
        position = (position + 1) & mask;
    }
    if (!froglet_map_roomy(map))
        return -1;
    if (marker == SIZE_MAX)
        map->index_filled++;
    else
        position = marker;
    slot = (int32_t)map->used++;
    map->index[position] = slot;
    map->count++;
    char *entry = froglet_map_entry_of(map, layout, slot);
    memcpy(entry, &key, 8);
    memset(entry + 8, 0, (size_t)layout->entry_size - 8);
    if (FROGLET_UNLIKELY(key == FROGLET_MAP_NO_KEY))
        map->odd = 1;
    *added = true;
    return slot;
}

/* The entry a store of that key writes the value of, added when it is new. Every store moves the version. */
int64_t fletllvm_table_slot(uint64_t cell, int32_t form, uint64_t key, FrogletStatus *status) {
    bool added;
    int64_t slot = FLETLLVM_KEY(form) == 1 ? fletllvm_table_reach(fletllvm_table_of(cell), form, (int64_t)key, &added)
                                           : fletllvm_table_find(cell, form, key);
    if (!FROGLET_LIKELY(slot >= 0))
        slot = fletllvm_table_insert(cell, form, key, status);
    froglet_map_touch(fletllvm_table_of(cell));
    return slot;
}

/* `add` of a Set: whether the key is new. */
bool fletllvm_table_add(uint64_t cell, int32_t form, uint64_t key, FrogletStatus *status) {
    bool added = false;
    int64_t slot = FLETLLVM_KEY(form) == 1 ? fletllvm_table_reach(fletllvm_table_of(cell), form, (int64_t)key, &added)
                                           : fletllvm_table_find(cell, form, key);
    if (slot >= 0 && !added)
        return false;
    if (slot < 0)
        fletllvm_table_insert(cell, form, key, status);
    froglet_map_touch(fletllvm_table_of(cell));
    return true;
}

bool fletllvm_table_remove_any(uint64_t cell, int32_t form, uint64_t key);

/* `remove`: whether the key was there (froglet_map_remove_i64, for a table that has no count on what it holds). */
bool fletllvm_table_remove(uint64_t cell, int32_t form, uint64_t key) {
    if (FLETLLVM_KEY(form) != 1 || FLETLLVM_VALUE(form) == 0)
        return fletllvm_table_remove_any(cell, form, key);
    FrogletMap *map = fletllvm_table_of(cell);
    const FrogletMapDef *layout = &fletllvm_tables[form];
    size_t mask = (size_t)map->index_mask, position = froglet_map_position_i64((int64_t)key) & mask;
    int32_t slot;
    while (true) {
        slot = map->index[position];
        if (slot == FROGLET_MAP_EMPTY)
            return false;
        if (slot >= 0 && froglet_map_key_matches(map, layout, slot, (int64_t)key))
            break;
        position = (position + 1) & mask;
    }
    froglet_map_unindex(map, position);
    froglet_map_clear_entry(map, layout, slot);
    map->count--;
    if (slot == map->used - 1) {
        map->used--;
        while (map->used > map->count && !froglet_map_alive(map, layout, map->used - 1))
            map->used--;
    }
    if ((map->used - map->count) * 2 > map->used)
        fletllvm_table_thin(cell);
    froglet_map_touch(map);
    return true;
}

/* The entry at a position in the order of iteration. */
int64_t fletllvm_table_nth(uint64_t cell, int64_t position) {
    const FrogletMap *map = fletllvm_table_of(cell);
    if (!FROGLET_LIKELY(map->used == map->count))
        fletllvm_table_compact(cell);
    return position;
}

/* A value of any kind stored in entry `slot` of a map of that form, in place of what it holds. */
void fletllvm_table_put(uint64_t cell, int32_t form, int64_t slot, uint64_t bits, uint64_t tag) {
    FrogletMap *map = fletllvm_table_of(cell);
    const FrogletMapDef *layout = &fletllvm_tables[form];
    FrogletValue value = fletllvm_whole(bits, tag);
    if (value.auxiliary & FROGLET_AUX_CYCLIC)
        map->quiet = 0;
    froglet_assign((FrogletValue *)(void *)(froglet_map_entry_of(map, layout, slot) + layout->value_offset), value);
}

/* ── List ─────────────────────────────────────────────────────────────────────────────────────────────────────────── */

_Static_assert(sizeof(FrogletList) == 48 && offsetof(FrogletList, version) == 4 && offsetof(FrogletList, count) == 8 &&
    offsetof(FrogletList, capacity) == 16 && offsetof(FrogletList, items) == 24 && offsetof(FrogletList, definition) == 32 &&
    offsetof(FrogletList, inline_capacity) == 40, "FullWriter writes a list in its frame");

/* A slice of a list whose elements take `size` bytes, from `start` to `end`, each null for that end of the list, or an Int
 * that counts from the end when it is below 0: a list at `place`, in the caller's frame, that has the other's elements. It
 * is never stored in, nor given room, and nothing changes the other while it is read (Frames.undisturbed). */
void fletllvm_slice_view(void *place, uint64_t cell, int64_t size, uint64_t start, uint64_t start_tag, uint64_t end, uint64_t end_tag) {
    const FrogletList *list = (const FrogletList *)(uintptr_t)cell;
    FrogletList *view = (FrogletList *)place;
    int64_t count = list->count;
    int64_t from = (uint8_t)start_tag == FROGLET_NULL ? 0 : (int64_t)start, to = (uint8_t)end_tag == FROGLET_NULL ? count : (int64_t)end;
    if (from < 0)
        from += count;
    if (to < 0)
        to += count;
    from = from < 0 ? 0 : from;
    to = to > count ? count : to;
    view->references = FROGLET_FRAME_COUNT;
    view->version = 0;
    view->count = to > from ? to - from : 0;
    view->capacity = view->count;
    view->items = (char *)list->items + (size_t)from * (size_t)size;
    view->definition = list->definition;
    view->inline_capacity = 0;
    view->collector = 0;
}

/* ── Deque ── the elements of 8 bytes, Ints or Floats, then those of any kind ─────────────────────────────────────── */

_Static_assert(offsetof(FrogletDeque, version) == 4 && offsetof(FrogletDeque, count) == 16 && offsetof(FrogletDeque, capacity) == 24 &&
    offsetof(FrogletDeque, head) == 32 && offsetof(FrogletDeque, items) == 40, "FullWriter reads a deque in place");

static inline FrogletDeque *fletllvm_deque_of(uint64_t cell) { return (FrogletDeque *)(uintptr_t)cell; }

/* A capacity read by an instruction of its own. It lies between two numbers that change with each push and each pop, and one
 * load of it and its neighbour waits for the store that has just written the neighbour (twice the time, on Apple's cores). */
static inline int64_t fletllvm_alone(const int64_t *capacity) { return *(const volatile int64_t *)capacity; }

/* Room for one more at an end, whose place the caller writes. */
void *fletllvm_deque_push(uint64_t cell, int32_t form, int32_t back, FrogletStatus *status) {
    FrogletDeque *deque = fletllvm_deque_of(cell);
    int64_t capacity = fletllvm_alone(&deque->capacity);
    if (!FROGLET_LIKELY(deque->count < capacity)) {
        fletllvm_deque_room(cell, status);
        if (froglet_failed(status))
            return NULL;
        capacity = deque->capacity;
    }
    size_t size = form == 0 ? sizeof(FrogletValue) : 8;
    if (!back)
        deque->head = (deque->head - 1) & (capacity - 1);
    int64_t at = back ? (deque->head + deque->count) & (capacity - 1) : deque->head;
    deque->count++;
    froglet_version_touch(&deque->version);
    return deque->items + (size_t)at * size;
}

/* The place of the element an end gives, which is taken out: the caller reads it at once, with the count it had. */
void *fletllvm_deque_pop(uint64_t cell, int32_t form, int32_t back, FrogletStatus *status) {
    FrogletDeque *deque = fletllvm_deque_of(cell);
    if (!FROGLET_LIKELY(deque->count > 0)) {
        fletllvm_fail_empty(status, back ? 1 : 0);
        return NULL;
    }
    size_t size = form == 0 ? sizeof(FrogletValue) : 8;
    int64_t capacity = fletllvm_alone(&deque->capacity);
    deque->count--;
    int64_t at = back ? (deque->head + deque->count) & (capacity - 1) : deque->head;
    if (!back)
        deque->head = (deque->head + 1) & (capacity - 1);
    froglet_version_touch(&deque->version);
    return deque->items + (size_t)at * size;
}

/* The place of the element at a position from the front, within bounds. */
void *fletllvm_deque_at(uint64_t cell, int32_t form, int64_t position) {
    const FrogletDeque *deque = fletllvm_deque_of(cell);
    return deque->items + (size_t)((deque->head + position) & (fletllvm_alone(&deque->capacity) - 1)) * (form == 0 ? sizeof(FrogletValue) : 8);
}

/* ── PersistentList and SlotMap ── where an element lies ──────────────────────────────────────────────────────────── */

/* The definitions of elements of those sizes alone, for the functions that need no more of one. */
static const FrogletListDef fletllvm_words = { "Int", FROGLET_INTEGER, sizeof(int64_t), NULL, false, false };
static const FrogletListDef fletllvm_wholes = { "Any", FROGLET_INTEGER, sizeof(FrogletValue), NULL, true, true };

_Static_assert(offsetof(FrogletPersistentList, count) == 16 && offsetof(FrogletPersistentMap, count) == 16 &&
    offsetof(FrogletPriorityQueue, count) == 16 && offsetof(FrogletSlotMap, count) == 16 && offsetof(FrogletSlotMap, version) == 4 &&
    offsetof(FrogletSortedTree, version) == 4, "FullWriter reads a collection's length in place");

/* Element `index` of a PersistentList, within bounds. */
void *fletllvm_vector_at(uint64_t cell, int32_t form, int64_t index) {
    return froglet_vector_at((const FrogletPersistentList *)(uintptr_t)cell, form == 0 ? &fletllvm_wholes : &fletllvm_words, index);
}

/* The value a handle names, or NULL when it is stale. */
void *fletllvm_slots_find(uint64_t cell, int32_t form, int64_t handle) {
    return froglet_slots_find((const FrogletSlotMap *)(uintptr_t)cell, form == 0 ? &fletllvm_wholes : &fletllvm_words, handle);
}

void fletllvm_queue_push_any(uint64_t cell, int32_t form, uint64_t bits, uint64_t tag, double priority, FrogletStatus *status);
void fletllvm_queue_first_any(uint64_t cell, int32_t form, bool take, FrogletValue *out, FrogletStatus *status);
int64_t fletllvm_slots_insert_any(uint64_t cell, int32_t form, uint64_t bits, uint64_t tag, FrogletStatus *status);
bool fletllvm_slots_remove_any(uint64_t cell, int32_t form, int64_t handle);
void *fletllvm_sorted_find_any(uint64_t cell, int32_t form, uint64_t word);
bool fletllvm_sorted_has_any(uint64_t cell, int32_t form, uint64_t word);
bool fletllvm_sorted_put_any(uint64_t cell, int32_t form, uint64_t word, uint64_t bits, uint64_t tag, FrogletStatus *status);
bool fletllvm_sorted_remove_any(uint64_t cell, int32_t form, uint64_t word);
void *fletllvm_sorted_near_any(uint64_t cell, int32_t form, uint64_t word, bool up);

/* `insert`: the new value's handle. */
int64_t fletllvm_slots_insert(uint64_t cell, int32_t form, uint64_t bits, uint64_t tag, FrogletStatus *status) {
    FrogletSlotMap *slots = (FrogletSlotMap *)(uintptr_t)cell;
    int64_t slot = slots->free_head, count = slots->count;
    if (form == 0 || slot < 0 || count == fletllvm_alone(&slots->value_capacity))
        return fletllvm_slots_insert_any(cell, form, bits, tag, status);
    slots->free_head = slots->next_free[slot];
    slots->slot_of_value[count] = (int32_t)slot;
    slots->dense_positions[slot] = (int32_t)count;
    slots->count = count + 1;
    froglet_version_touch(&slots->version);
    ((uint64_t *)(void *)slots->values)[count] = bits;
    return froglet_slots_handle(slots->generations[slot], slot);
}

bool fletllvm_slots_remove(uint64_t cell, int32_t form, int64_t handle) {
    if (form == 0)
        return fletllvm_slots_remove_any(cell, form, handle);
    return froglet_slots_remove((FrogletSlotMap *)(uintptr_t)cell, &fletllvm_words, handle);
}

/* ── PriorityQueue of words ──────────────────────────────────────────────────────────────────────────────────────── */

typedef struct FletLlvmQueued {
    double priority;
    int64_t sequence;
    uint64_t item;
} FletLlvmQueued;
_Static_assert(sizeof(FrogletQueueHead) == 16 && offsetof(FletLlvmQueued, sequence) == offsetof(FrogletQueueHead, sequence) &&
    offsetof(FletLlvmQueued, item) == sizeof(FrogletQueueHead), "an entry of fletllvm_queues[1]");

/* push(item, priority), as froglet_queue_push has it: the new entry goes up past those of a greater priority alone, since it
 * is the last of its own. */
void fletllvm_queue_push(uint64_t cell, int32_t form, uint64_t bits, uint64_t tag, double priority, FrogletStatus *status) {
    FrogletPriorityQueue *queue = (FrogletPriorityQueue *)(uintptr_t)cell;
    int64_t index = queue->count;
    if (form == 0 || isnan(priority) || index == fletllvm_alone(&queue->capacity)) {
        fletllvm_queue_push_any(cell, form, bits, tag, priority, status);
        return;
    }
    FletLlvmQueued *entries = (FletLlvmQueued *)(void *)queue->entries;
    FletLlvmQueued entry = { priority, queue->next_sequence++, bits };
    queue->count = index + 1;
    while (index > 0) {
        int64_t parent = (index - 1) >> 1;
        if (!(priority < entries[parent].priority))
            break;
        entries[index] = entries[parent];
        index = parent;
    }
    entries[index] = entry;
}

static inline bool fletllvm_goes_first(const FletLlvmQueued *a, const FletLlvmQueued *b) {
    return a->priority < b->priority || (a->priority == b->priority && a->sequence < b->sequence);
}

/* pop(), or peek() without `take`: the item of the lowest priority, the earliest of those (froglet_queue_sift_out). */
void fletllvm_queue_first(uint64_t cell, int32_t form, bool take, FrogletValue *out, FrogletStatus *status) {
    FrogletPriorityQueue *queue = (FrogletPriorityQueue *)(uintptr_t)cell;
    int64_t last = queue->count - 1;
    if (form == 0 || last < 0) {
        fletllvm_queue_first_any(cell, form, take, out, status);
        return;
    }
    FletLlvmQueued *entries = (FletLlvmQueued *)(void *)queue->entries;
    out->payload.bits = entries[0].item;
    if (!take)
        return;
    queue->count = last;
    if (last == 0) {
        queue->next_sequence = 0;
        return;
    }
    FletLlvmQueued moved = entries[last];
    int64_t index = 0, child = 1;
    while (child < last) {
        if (child + 1 < last && fletllvm_goes_first(&entries[child + 1], &entries[child]))
            child++;
        if (!fletllvm_goes_first(&entries[child], &moved))
            break;
        entries[index] = entries[child];
        index = child;
        child = index * 2 + 1;
    }
    entries[index] = moved;
}

/* ── SortedSet and SortedMap of Int or Float keys ────────────────────────────────────────────────────────────────── */

/* How many of `count` keys in order are below `probe`, or with `through` not above it. The comparisons choose no branch, which
 * nothing could foretell. A Float probe that is NaN is above no key (froglet_sorted_compare). */
static inline FROGLET_ALWAYS_INLINE int64_t fletllvm_sorted_below(const char *keys, int64_t count, bool real, uint64_t word, bool through) {
    const uint64_t *base = (const uint64_t *)(const void *)keys;
    double probe, key;
    memcpy(&probe, &word, 8);
#define FLETLLVM_BELOW(AT) (memcpy(&key, (AT), 8), real ? (through ? key <= probe : key < probe) \
        : (through ? (int64_t)*(AT) <= (int64_t)word : (int64_t)*(AT) < (int64_t)word))
    while (count > 1) {
        int64_t half = count >> 1;
        base = __builtin_unpredictable(FLETLLVM_BELOW(base + half - 1)) ? base + half : base;
        count -= half;
    }
    return (base - (const uint64_t *)(const void *)keys) + (count == 1 && FLETLLVM_BELOW(base));
#undef FLETLLVM_BELOW
}

#define FLETLLVM_WORD_KEYS(FORM) (FLETLLVM_KEY(FORM) == 1 || FLETLLVM_KEY(FORM) == 2)
#define FLETLLVM_REAL_KEYS(FORM) (FLETLLVM_KEY(FORM) == 2)
/* A definition of keys of one word, for the places in a node; those of a leaf's values need its value's size too. */
static const FrogletSortedDef fletllvm_word_keys = { "SortedSet", FROGLET_INTEGER, FROGLET_NULL, 8, 0, false };

static inline char *fletllvm_leaf_value(FrogletSortedNode *leaf, int32_t form, int64_t index) {
    return froglet_sorted_key(leaf, &fletllvm_word_keys, FROGLET_SORTED_ORDER + 1) + (size_t)index * (FLETLLVM_VALUE(form) == 0 ? 16 : 8);
}

/* The leaf a key is in, or would be. */
static inline FrogletSortedNode *fletllvm_sorted_leaf(const FrogletSortedTree *tree, int32_t form, uint64_t word) {
    FrogletSortedNode *node = tree->root;
    while (!node->leaf)
        node = froglet_sorted_children(node, &fletllvm_word_keys)[
            fletllvm_sorted_below((const char *)(node + 1), node->count - 1, FLETLLVM_REAL_KEYS(form), word, true)];
    return node;
}

static inline bool fletllvm_sorted_is(const FrogletSortedNode *leaf, int32_t form, int64_t index, uint64_t word) {
    if (index >= leaf->count)
        return false;
    const char *at = (const char *)(leaf + 1) + (size_t)index * 8;
    int64_t key;
    double real, probe;
    memcpy(&key, at, 8);
    memcpy(&real, at, 8);
    memcpy(&probe, &word, 8);
    return FLETLLVM_REAL_KEYS(form) ? real == probe : key == (int64_t)word;
}

/* The place of a key's value in a map, or NULL. */
void *fletllvm_sorted_find(uint64_t cell, int32_t form, uint64_t word) {
    const FrogletSortedTree *tree = (const FrogletSortedTree *)(uintptr_t)cell;
    if (!FLETLLVM_WORD_KEYS(form))
        return fletllvm_sorted_find_any(cell, form, word);
    if (tree->root == NULL)
        return NULL;
    FrogletSortedNode *leaf = fletllvm_sorted_leaf(tree, form, word);
    int64_t index = fletllvm_sorted_below((const char *)(leaf + 1), leaf->count, FLETLLVM_REAL_KEYS(form), word, false);
    return fletllvm_sorted_is(leaf, form, index, word) ? fletllvm_leaf_value(leaf, form, index) : NULL;
}

bool fletllvm_sorted_has(uint64_t cell, int32_t form, uint64_t word) {
    if (!FLETLLVM_WORD_KEYS(form))
        return fletllvm_sorted_has_any(cell, form, word);
    return fletllvm_sorted_find(cell, form, word) != NULL;
}

/* A key and its value stored in a map; a key added to a set, whether it is new. What makes a leaf split, and a value a map
 * holds whole, are the runtime's. */
bool fletllvm_sorted_put(uint64_t cell, int32_t form, uint64_t word, uint64_t bits, uint64_t tag, FrogletStatus *status) {
    FrogletSortedTree *tree = (FrogletSortedTree *)(uintptr_t)cell;
    FrogletSortedNode *path[8], *node = tree->root;
    int64_t taken[8];
    int32_t depth = 0;
    double real;
    memcpy(&real, &word, 8);
    if (!FLETLLVM_WORD_KEYS(form) || FLETLLVM_VALUE(form) == 0 || node == NULL || (FLETLLVM_REAL_KEYS(form) && isnan(real)))
        return fletllvm_sorted_put_any(cell, form, word, bits, tag, status);
    while (!node->leaf) {
        if (depth == 8)
            return fletllvm_sorted_put_any(cell, form, word, bits, tag, status);
        path[depth] = node;
        taken[depth] = fletllvm_sorted_below((const char *)(node + 1), node->count - 1, FLETLLVM_REAL_KEYS(form), word, true);
        node = froglet_sorted_children(node, &fletllvm_word_keys)[taken[depth++]];
    }
    int64_t count = node->count, index = fletllvm_sorted_below((const char *)(node + 1), count, FLETLLVM_REAL_KEYS(form), word, false);
    bool map = FLETLLVM_VALUE(form) != 3;
    if (fletllvm_sorted_is(node, form, index, word)) {
        if (map) {
            memcpy(fletllvm_leaf_value(node, form, index), &bits, 8);
            froglet_version_touch(&tree->version);
        }
        return map;
    }
    if (count >= FROGLET_SORTED_ORDER)
        return fletllvm_sorted_put_any(cell, form, word, bits, tag, status);
    char *key = froglet_sorted_key(node, &fletllvm_word_keys, index);
    memmove(key + 8, key, (size_t)(count - index) * 8);
    memcpy(key, &word, 8);
    if (map) {
        char *value = fletllvm_leaf_value(node, form, index);
        memmove(value + 8, value, (size_t)(count - index) * 8);
        memcpy(value, &bits, 8);
    }
    node->count++;
    node->total = node->count;
    while (depth > 0) {
        node = path[--depth];
        froglet_sorted_sizes(node, &fletllvm_word_keys)[taken[depth]]++;
        node->total++;
    }
    tree->cursor_leaf = NULL;
    froglet_version_touch(&tree->version);
    return true;
}

/* `remove`: whether the key was there. A leaf left with too few keys is the runtime's. */
bool fletllvm_sorted_remove(uint64_t cell, int32_t form, uint64_t word) {
    FrogletSortedTree *tree = (FrogletSortedTree *)(uintptr_t)cell;
    FrogletSortedNode *path[8], *node = tree->root;
    int64_t taken[8];
    int32_t depth = 0;
    if (!FLETLLVM_WORD_KEYS(form) || FLETLLVM_VALUE(form) == 0)
        return fletllvm_sorted_remove_any(cell, form, word);
    if (node == NULL)
        return false;
    while (!node->leaf) {
        if (depth == 8)
            return fletllvm_sorted_remove_any(cell, form, word);
        path[depth] = node;
        taken[depth] = fletllvm_sorted_below((const char *)(node + 1), node->count - 1, FLETLLVM_REAL_KEYS(form), word, true);
        node = froglet_sorted_children(node, &fletllvm_word_keys)[taken[depth++]];
    }
    int64_t count = node->count, index = fletllvm_sorted_below((const char *)(node + 1), count, FLETLLVM_REAL_KEYS(form), word, false);
    if (!fletllvm_sorted_is(node, form, index, word))
        return false;
    if (depth > 0 && count <= FROGLET_SORTED_MINIMUM)
        return fletllvm_sorted_remove_any(cell, form, word);
    char *key = froglet_sorted_key(node, &fletllvm_word_keys, index);
    memmove(key, key + 8, (size_t)(count - index - 1) * 8);
    if (FLETLLVM_VALUE(form) != 3) {
        char *value = fletllvm_leaf_value(node, form, index);
        memmove(value, value + 8, (size_t)(count - index - 1) * 8);
    }
    node->count--;
    node->total = node->count;
    while (depth > 0) {
        node = path[--depth];
        froglet_sorted_sizes(node, &fletllvm_word_keys)[taken[depth]]--;
        node->total--;
    }
    tree->cursor_leaf = NULL;
    froglet_version_touch(&tree->version);
    return true;
}

/* The place of the greatest key not above `key`, or with `up` the least not below it, or NULL. */
void *fletllvm_sorted_near(uint64_t cell, int32_t form, uint64_t word, bool up) {
    const FrogletSortedTree *tree = (const FrogletSortedTree *)(uintptr_t)cell;
    if (!FLETLLVM_WORD_KEYS(form))
        return fletllvm_sorted_near_any(cell, form, word, up);
    double real;
    memcpy(&real, &word, 8);
    if (tree->root == NULL || (FLETLLVM_REAL_KEYS(form) && isnan(real)))
        return NULL;
    FrogletSortedNode *leaf = fletllvm_sorted_leaf(tree, form, word);
    int64_t index = fletllvm_sorted_below((const char *)(leaf + 1), leaf->count, FLETLLVM_REAL_KEYS(form), word, !up) - (up ? 0 : 1);
    if (index < 0 || index >= leaf->count) {
        /* The next leaf that holds something, that way. */
        do
            leaf = up ? leaf->next : leaf->previous;
        while (leaf != NULL && leaf->count == 0);
        if (leaf == NULL)
            return NULL;
        index = up ? 0 : leaf->count - 1;
    }
    return froglet_sorted_key(leaf, &fletllvm_word_keys, index);
}

/* The value at a position in the order of iteration, within bounds. */
void *fletllvm_slots_at(uint64_t cell, int32_t form, int64_t position) {
    return froglet_slots_at((const FrogletSlotMap *)(uintptr_t)cell, form == 0 ? &fletllvm_wholes : &fletllvm_words, position);
}

#endif
