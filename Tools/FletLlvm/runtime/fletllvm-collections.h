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

/* An entry of a table: its hash in 8 bytes, its key, its value. */
#define FLETLLVM_TABLE(NAME, KEY, KEY_SIZE, VALUE, VALUE_SIZE, CYCLIC) \
    { NAME, KEY, VALUE, (uint16_t)(8 + (KEY_SIZE) + (VALUE_SIZE)), 8, (uint16_t)((VALUE_SIZE) > 0 ? 8 + (KEY_SIZE) : 0), CYCLIC }
#define FLETLLVM_TABLES(KEYS, VALUE, VALUE_SIZE, CYCLIC) \
    FLETLLVM_TABLE(KEYS "Any" FLETLLVM_CLOSE, FROGLET_MAP_ANY, 16, VALUE, VALUE_SIZE, true), \
    FLETLLVM_TABLE(KEYS "Int" FLETLLVM_CLOSE, FROGLET_INTEGER, 8, VALUE, VALUE_SIZE, CYCLIC), \
    FLETLLVM_TABLE(KEYS "Float" FLETLLVM_CLOSE, FROGLET_MAP_ANY, 16, VALUE, VALUE_SIZE, CYCLIC), \
    FLETLLVM_TABLE(KEYS "String" FLETLLVM_CLOSE, FROGLET_STRING, 16, VALUE, VALUE_SIZE, CYCLIC), \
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
void fletllvm_deque_room(uint64_t cell, FrogletStatus *status);
void fletllvm_fail_empty(FrogletStatus *status, int32_t what);

/* The entry of a key, an Int or a String as the form says, or -1. */
int64_t fletllvm_table_find(uint64_t cell, int32_t form, uint64_t key) {
    const FrogletMap *map = fletllvm_table_of(cell);
    if (FLETLLVM_KEY(form) == 1)
        return froglet_map_find_i64(map, &fletllvm_tables[form], (int64_t)key);
    return froglet_map_find_text(map, &fletllvm_tables[form], fletllvm_key_of(form, key));
}

/* The entry a store of that key writes the value of, added when it is new. Every store moves the version. */
int64_t fletllvm_table_slot(uint64_t cell, int32_t form, uint64_t key, FrogletStatus *status) {
    int64_t slot = fletllvm_table_find(cell, form, key);
    if (!FROGLET_LIKELY(slot >= 0))
        slot = fletllvm_table_insert(cell, form, key, status);
    froglet_map_touch(fletllvm_table_of(cell));
    return slot;
}

/* `add` of a Set: whether the key is new. */
bool fletllvm_table_add(uint64_t cell, int32_t form, uint64_t key, FrogletStatus *status) {
    if (fletllvm_table_find(cell, form, key) >= 0)
        return false;
    fletllvm_table_insert(cell, form, key, status);
    froglet_map_touch(fletllvm_table_of(cell));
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

/* ── Deque ── the elements of 8 bytes, Ints or Floats, then those of any kind ─────────────────────────────────────── */

_Static_assert(offsetof(FrogletDeque, version) == 4 && offsetof(FrogletDeque, count) == 16 && offsetof(FrogletDeque, capacity) == 24 &&
    offsetof(FrogletDeque, head) == 32 && offsetof(FrogletDeque, items) == 40, "FullWriter reads a deque in place");

static inline FrogletDeque *fletllvm_deque_of(uint64_t cell) { return (FrogletDeque *)(uintptr_t)cell; }

/* Room for one more at an end, whose place the caller writes. */
void *fletllvm_deque_push(uint64_t cell, int32_t form, int32_t back, FrogletStatus *status) {
    FrogletDeque *deque = fletllvm_deque_of(cell);
    if (!FROGLET_LIKELY(deque->count < deque->capacity)) {
        fletllvm_deque_room(cell, status);
        if (froglet_failed(status))
            return NULL;
    }
    size_t size = form == 0 ? sizeof(FrogletValue) : 8;
    if (!back)
        deque->head = (deque->head - 1) & (deque->capacity - 1);
    int64_t at = back ? (deque->head + deque->count) & (deque->capacity - 1) : deque->head;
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
    deque->count--;
    int64_t at = back ? (deque->head + deque->count) & (deque->capacity - 1) : deque->head;
    if (!back)
        deque->head = (deque->head + 1) & (deque->capacity - 1);
    froglet_version_touch(&deque->version);
    return deque->items + (size_t)at * size;
}

/* The place of the element at a position from the front, within bounds. */
void *fletllvm_deque_at(uint64_t cell, int32_t form, int64_t position) {
    const FrogletDeque *deque = fletllvm_deque_of(cell);
    return deque->items + (size_t)((deque->head + position) & (deque->capacity - 1)) * (form == 0 ? sizeof(FrogletValue) : 8);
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

/* The value at a position in the order of iteration, within bounds. */
void *fletllvm_slots_at(uint64_t cell, int32_t form, int64_t position) {
    return froglet_slots_at((const FrogletSlotMap *)(uintptr_t)cell, form == 0 ? &fletllvm_wholes : &fletllvm_words, position);
}

#endif
