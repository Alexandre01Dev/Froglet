/* What the runtime alone does with collections: the long operations of those whose form the code knows
 * (fletllvm-collections.h), and every property and method by its name, whatever holds the values. Included once by
 * fletllvm-full-rt.c. */

/* A function whose callees are written in it, so that the definition it gives them, a constant, is known in their code:
 * the sizes and the kinds it holds are then no loads, copies are moves and tests are made by the compiler. */
#define FLETLLVM_FLAT __attribute__((flatten))

/* ── Definitions ─────────────────────────────────────────────────────────────────────────────────────────────────── */

/* The elements of a collection other than a List, by form. */
static const FrogletListDef *const fletllvm_elements[3] = { &fletllvm_any_list_def, &fletllvm_i64_list_def, &fletllvm_f64_list_def };

#define FLETLLVM_QUEUE(NAME, ITEM, SIZE) \
    { NAME, ITEM, (uint16_t)(sizeof(FrogletQueueHead) + (SIZE)), (uint16_t)sizeof(FrogletQueueHead) }
static const FrogletQueueDef fletllvm_queues[3] = {
    FLETLLVM_QUEUE("PriorityQueue<Any>", &fletllvm_any_list_def, sizeof(FrogletValue)),
    FLETLLVM_QUEUE("PriorityQueue<Int>", &fletllvm_i64_list_def, 8),
    FLETLLVM_QUEUE("PriorityQueue<Float>", &fletllvm_f64_list_def, 8)
};

/* A PersistentMap whose keys are all Ints or all Strings, either in 8 bytes; fletllvm_any_persistent_map_def for every other. */
#define FLETLLVM_CHAMP(NAME, KEY, VALUE, VALUE_SIZE) { NAME, KEY, VALUE, 8 + (VALUE_SIZE), 0, 8 }
static const FrogletChampDef fletllvm_champs[2][3] = {
    { FLETLLVM_CHAMP("PersistentMap<Int, Any>", FROGLET_INTEGER, FROGLET_MAP_ANY, 16),
      FLETLLVM_CHAMP("PersistentMap<Int, Int>", FROGLET_INTEGER, FROGLET_INTEGER, 8),
      FLETLLVM_CHAMP("PersistentMap<Int, Float>", FROGLET_INTEGER, FROGLET_FLOAT, 8) },
    { FLETLLVM_CHAMP("PersistentMap<String, Any>", FROGLET_MAP_TEXT, FROGLET_MAP_ANY, 16),
      FLETLLVM_CHAMP("PersistentMap<String, Int>", FROGLET_MAP_TEXT, FROGLET_INTEGER, 8),
      FLETLLVM_CHAMP("PersistentMap<String, Float>", FROGLET_MAP_TEXT, FROGLET_FLOAT, 8) }
};

/* SortedSet and SortedMap: by what a map holds (0 to 2, 3 a set), then by key (Int, Float, String). One for which nothing
 * is known is made with the Int layout and takes that of its first key's kind while it has no node yet. */
#define FLETLLVM_SORTED(NAME, VALUE, VALUE_SIZE, CYCLIC) \
    { { NAME, FROGLET_INTEGER, VALUE, 8, VALUE_SIZE, CYCLIC }, { NAME, FROGLET_FLOAT, VALUE, 8, VALUE_SIZE, CYCLIC }, \
      { NAME, FROGLET_MAP_TEXT, VALUE, 8, VALUE_SIZE, CYCLIC } }
static const FrogletSortedDef fletllvm_sorteds[4][3] = {
    FLETLLVM_SORTED("SortedMap<Any>", FROGLET_MAP_ANY, 16, true), FLETLLVM_SORTED("SortedMap<Int>", FROGLET_INTEGER, 8, false),
    FLETLLVM_SORTED("SortedMap<Float>", FROGLET_FLOAT, 8, false), FLETLLVM_SORTED("SortedSet", FROGLET_NULL, 0, false)
};

static bool fletllvm_is_sorted(const FrogletValue *value) {
    return value->kind == FROGLET_SORTED_SET || value->kind == FROGLET_SORTED_MAP;
}

/* ── Values as a collection holds them ───────────────────────────────────────────────────────────────────────────── */

static const char fletllvm_misfit[] = "Internal error: a value of another kind for a collection that holds one.";

/* `value` written at `at` as a value of kind `kind`, with a count of its own when it is held whole. */
static bool fletllvm_part_write(uint8_t kind, char *at, FrogletValue value, FrogletStatus *status) {
    if (kind == FROGLET_MAP_ANY || (kind == FROGLET_STRING && value.kind == FROGLET_STRING)) {
        FrogletValue held = froglet_retain(value);
        memcpy(at, &held, sizeof held);
        return true;
    }
    if (kind == FROGLET_FLOAT && value.kind == FROGLET_INTEGER)
        value = froglet_from_f64((double)froglet_as_i64(value));
    if (value.kind != kind) {
        froglet_fail(status, FROGLET_FIELD_CONTRACT, fletllvm_misfit);
        return false;
    }
    memcpy(at, &value.payload.bits, 8);
    return true;
}

/* The same of an element of definition `definition`. */
static bool fletllvm_element_write(const FrogletListDef *definition, char *at, FrogletValue value, FrogletStatus *status) {
    return fletllvm_part_write(definition->holds_references ? FROGLET_MAP_ANY : definition->element_kind, at, value, status);
}

/* The value of kind `kind` at `at`, with a count of its own. */
static inline FrogletValue fletllvm_part(uint8_t kind, const char *at) { return froglet_retain(froglet_entry_part_boxed(kind, at)); }

/* ── Maps and sets ───────────────────────────────────────────────────────────────────────────────────────────────── */

FLETLLVM_FLAT int64_t fletllvm_table_insert(uint64_t cell, int32_t form, uint64_t key, FrogletStatus *status) {
    FrogletMap *map = fletllvm_table_of(cell);
    if (FLETLLVM_KEY(form) == 1)
        return froglet_map_insert_slot(map, &fletllvm_tables[form], froglet_hash_i64((int64_t)key), (int64_t)key, froglet_null(), status);
    FrogletValue text = fletllvm_key_of(form, key);
    return froglet_map_insert_slot(map, &fletllvm_tables[form], froglet_text_hash(froglet_as_text(text)), 0, text, status);
}

void fletllvm_table_compact(uint64_t cell) { froglet_map_compact(fletllvm_table_of(cell)); }
void fletllvm_table_thin(uint64_t cell) { froglet_map_thin(fletllvm_table_of(cell)); }

/* `remove`: whether the key was there. */
FLETLLVM_FLAT bool fletllvm_table_remove_any(uint64_t cell, int32_t form, uint64_t key) {
    FrogletMap *map = fletllvm_table_of(cell);
    if (FLETLLVM_KEY(form) != 1)
        return froglet_map_remove(map, froglet_map_find_text(map, map->definition, fletllvm_key_of(form, key)));
    if (form == FLETLLVM_SET_FORM + 1)
        return froglet_map_remove_i64(map, &fletllvm_tables[FLETLLVM_SET_FORM + 1], (int64_t)key);
    return froglet_map_remove_i64(map, map->definition, (int64_t)key);
}

/* The entry of a String or an Int in a table of keys of any kind, or -1: froglet_map_find_any's search, whose keys are
 * mostly the same cell or the same number. */
static int64_t fletllvm_map_find_simple(const FrogletMap *map, const FrogletMapDef *definition, FrogletValue key) {
    if (map->count == 0)
        return -1;
    uint32_t hash = key.kind == FROGLET_STRING ? froglet_hash_finish(froglet_text_hash(froglet_as_text(key))) : froglet_hash_value(key);
    size_t mask = (size_t)map->index_mask;
    for (size_t position = hash & mask;; position = (position + 1) & mask) {
        int32_t slot = map->index[position];
        if (slot == FROGLET_MAP_EMPTY)
            return -1;
        if (slot < 0)
            continue;
        const char *entry = froglet_map_entry_of(map, definition, slot);
        uint32_t stored;
        memcpy(&stored, entry, sizeof stored);
        if (stored != hash)
            continue;
        FrogletValue candidate;
        memcpy(&candidate, entry + definition->key_offset, sizeof candidate);
        if (candidate.kind == key.kind && (candidate.payload.bits == key.payload.bits ||
                (key.kind == FROGLET_STRING && froglet_text_equal(candidate, key))))
            return slot;
        if (candidate.kind != key.kind && froglet_equals(candidate, key))
            return slot;
    }
}

/* The hash a map keeps of a key that is no String and no Int. An instance of a class with hashCode has the virtual machine's
 * own, so that equals runs on the same keys as there. */
static uint32_t fletllvm_key_hash(FrogletValue key, FrogletStatus *status) {
    if (key.kind == FROGLET_OBJECT && froglet_class_of(froglet_as_object(key))->hash_code != NULL)
        return froglet_hash_key_hooked(key, status);
    return froglet_hash_finish(fletllvm_hash_mix(key, status));
}

/* The entry that holds a key of this hash, or -1, also when a hook failed: two keys are one when == says so. */
static int64_t fletllvm_map_probe(const FrogletMap *map, const FrogletMapDef *definition, uint32_t hash, FrogletValue key, FrogletStatus *status) {
    if (froglet_failed(status) || map->count == 0)
        return -1;
    size_t mask = (size_t)map->index_mask;
    for (size_t position = hash & mask;; position = (position + 1) & mask) {
        int32_t slot = map->index[position];
        if (slot == FROGLET_MAP_EMPTY)
            return -1;
        if (slot < 0)
            continue;
        const char *entry = froglet_map_entry_of(map, definition, slot);
        uint32_t stored;
        memcpy(&stored, entry, sizeof stored);
        if (stored != hash)
            continue;
        FrogletValue candidate;
        memcpy(&candidate, entry + definition->key_offset, sizeof candidate);
        bool equal = fletllvm_equal(candidate, key, status);
        if (froglet_failed(status))
            return -1;
        if (equal)
            return slot;
    }
}

/* The entry of a key in a map or a set, or -1. */
static int64_t fletllvm_map_find(const FrogletMap *map, FrogletValue key, FrogletStatus *status) {
    const FrogletMapDef *definition = map->definition;
    int64_t number;
    if (definition->key_kind == FROGLET_INTEGER)
        return fletllvm_int_key(key, &number) ? froglet_map_find_i64(map, definition, number) : -1;
    if (froglet_map_text_keys(definition))
        return key.kind == FROGLET_STRING ? froglet_map_find_text(map, definition, key) : -1;
    if (key.kind == FROGLET_STRING || key.kind == FROGLET_INTEGER)
        return fletllvm_map_find_simple(map, definition, key);
    return fletllvm_map_probe(map, definition, fletllvm_key_hash(key, status), key, status);
}

/* A key or a value goes into a map. */
static inline void fletllvm_map_note(FrogletMap *map, FrogletValue value) {
    if (value.auxiliary & FROGLET_AUX_CYCLIC)
        map->quiet = 0;
}

/* The entry a store of a key writes, added when it is new. */
static int64_t fletllvm_map_store(FrogletMap *map, FrogletValue key, FrogletStatus *status) {
    const FrogletMapDef *definition = map->definition;
    int64_t number;
    fletllvm_map_note(map, key);
    if (definition->key_kind == FROGLET_INTEGER && fletllvm_int_key(key, &number))
        return froglet_map_store_slot_i64(map, definition, number, status);
    if (froglet_map_text_keys(definition) && key.kind == FROGLET_STRING)
        return froglet_map_store_slot_text(map, definition, key, status);
    if (definition->key_kind != FROGLET_MAP_ANY) {
        froglet_fail(status, FROGLET_FIELD_CONTRACT, fletllvm_misfit);
        return -1;
    }
    if (key.kind == FROGLET_STRING || key.kind == FROGLET_INTEGER)
        return froglet_map_store_slot_any(map, definition, key, status);
    uint32_t hash = fletllvm_key_hash(key, status);
    int64_t slot = fletllvm_map_probe(map, definition, hash, key, status);
    return slot >= 0 || froglet_failed(status) ? slot : froglet_map_insert_slot(map, definition, hash, 0, key, status);
}

/* The key and the value of entry `slot`, with counts of their own. */
static FrogletValue fletllvm_map_key(const FrogletMap *map, int64_t slot) {
    return fletllvm_part(map->definition->key_kind, froglet_map_entry(map, slot) + map->definition->key_offset);
}

static FrogletValue fletllvm_map_value(const FrogletMap *map, int64_t slot) {
    return fletllvm_part(map->definition->value_kind, froglet_map_entry(map, slot) + map->definition->value_offset);
}

/* A value stored in entry `slot`, in place of what it holds. */
static bool fletllvm_map_write(FrogletMap *map, int64_t slot, FrogletValue value, FrogletStatus *status) {
    const FrogletMapDef *definition = map->definition;
    char *at = froglet_map_entry(map, slot) + definition->value_offset;
    fletllvm_map_note(map, value);
    if (definition->value_kind == FROGLET_MAP_ANY) {
        froglet_assign((FrogletValue *)(void *)at, value);
        return true;
    }
    return fletllvm_part_write(definition->value_kind, at, value, status);
}

/* For a key of any kind, by its two words: its entry, or -1; the entry a store of it writes, the version moved; whether it
 * was there, and is not any more. An instance's hashCode and equals run, which may fail. */
int64_t fletllvm_table_seek(uint64_t cell, uint64_t bits, uint64_t tag, FrogletStatus *status) {
    return fletllvm_map_find(fletllvm_table_of(cell), fletllvm_whole(bits, tag), status);
}

int64_t fletllvm_table_open(uint64_t cell, uint64_t bits, uint64_t tag, FrogletStatus *status) {
    int64_t slot = fletllvm_map_store(fletllvm_table_of(cell), fletllvm_whole(bits, tag), status);
    froglet_map_touch(fletllvm_table_of(cell));
    return slot;
}

static void fletllvm_map_set(FrogletMap *map, FrogletValue key, FrogletValue value, FrogletStatus *status) {
    int64_t slot = fletllvm_map_store(map, key, status);
    if (!froglet_failed(status) && fletllvm_map_write(map, slot, value, status))
        /* Every store moves the version, a replaced value included (FletMap.Set), so a loop over the map fails. */
        froglet_map_touch(map);
}

/* A new map or set, quiet until something that can be on a cycle is stored in it (fletllvm_map_note). */
static FrogletValue fletllvm_new_map(const FrogletMapDef *definition, FrogletStatus *status) {
    FrogletValue made = froglet_map_new(definition, status);
    if (froglet_failed(status))
        return made;
    froglet_as_map(made)->quiet = 1;
    if (definition->value_kind == FROGLET_NULL)
        made.kind = FROGLET_SET;
    return made;
}

/* ── Deque and PriorityQueue ─────────────────────────────────────────────────────────────────────────────────────── */

void fletllvm_deque_room(uint64_t cell, FrogletStatus *status) {
    FrogletDeque *deque = fletllvm_deque_of(cell);
    froglet_deque_grow(deque, deque->definition, status);
}

FROGLET_SMALL void fletllvm_fail_empty(FrogletStatus *status, int32_t what) {
    static const char *const said[] = {
        "popFront() requires a non-empty Deque.", "popBack() requires a non-empty Deque.",
        "pop() requires a non-empty PriorityQueue.", "peek() requires a non-empty PriorityQueue.",
        "front requires a non-empty Deque.", "back requires a non-empty Deque.",
        "last requires a non-empty PersistentList.", "removeLast() requires a non-empty PersistentList."
    };
    froglet_fail(status, FROGLET_COLLECTION_EMPTY, said[what]);
}

static inline FROGLET_ALWAYS_INLINE void fletllvm_queue_put(FrogletPriorityQueue *queue, const FrogletQueueDef *definition,
        const FrogletValue *item, double priority, FrogletStatus *status) {
    char entry[sizeof(FrogletQueueHead) + sizeof(FrogletValue)];
    FrogletQueueHead head = { priority, 0 };
    memcpy(entry, &head, sizeof head);
    memcpy(entry + sizeof head, item, definition->item->element_size);
    if (definition->item->holds_references)
        froglet_retain(*item);
    if (!froglet_queue_push(queue, definition, entry, status) && definition->item->holds_references) {
        FrogletValue held = *item;
        froglet_release(&held);
    }
}

/* push(item, priority), the item held as the form says. */
FLETLLVM_FLAT void fletllvm_queue_push_any(uint64_t cell, int32_t form, uint64_t bits, uint64_t tag, double priority, FrogletStatus *status) {
    FrogletPriorityQueue *queue = (FrogletPriorityQueue *)(uintptr_t)cell;
    FrogletValue item = fletllvm_whole(bits, tag);
    if (!froglet_queue_priority_ok(priority, status))
        return;
    if (form == 0)
        fletllvm_queue_put(queue, &fletllvm_queues[0], &item, priority, status);
    else
        fletllvm_queue_put(queue, &fletllvm_queues[1], &item, priority, status);
}

/* pop(), or peek() without `take`: the item of the lowest priority, the earliest of those, with a count of its own. */
FLETLLVM_FLAT void fletllvm_queue_first_any(uint64_t cell, int32_t form, bool take, FrogletValue *out, FrogletStatus *status) {
    FrogletPriorityQueue *queue = (FrogletPriorityQueue *)(uintptr_t)cell;
    if (queue->count == 0) {
        fletllvm_fail_empty(status, take ? 2 : 3);
        return;
    }
    if (form == 0) {
        memcpy(out, froglet_queue_root_item(queue, &fletllvm_queues[0]), sizeof *out);
        froglet_retain(*out);
        if (take)
            froglet_queue_drop_root(queue, &fletllvm_queues[0]);
    } else {
        memcpy(&out->payload.bits, froglet_queue_root_item(queue, &fletllvm_queues[1]), 8);
        if (take)
            froglet_queue_drop_root(queue, &fletllvm_queues[1]);
    }
}

/* ── PersistentList ──────────────────────────────────────────────────────────────────────────────────────────────── */

FROGLET_SMALL void fletllvm_fail_vector_index(FrogletStatus *status) {
    froglet_fail(status, FROGLET_LIST_INDEX, "PersistentList index must be an Int within bounds.");
}

/* `add`, or `set` at an index, below 0 from the end: the new list, with a count of its own. `last`: the receiver is given back
 * right after, so what it alone holds is written in place (froglet_vector_set_reuse). */
FLETLLVM_FLAT uint64_t fletllvm_vector_add(uint64_t cell, int32_t form, uint64_t bits, uint64_t tag, bool last, FrogletStatus *status) {
    FrogletPersistentList *list = (FrogletPersistentList *)(uintptr_t)cell;
    FrogletValue whole = froglet_collection_value(list, FROGLET_PERSISTENT_LIST), item = fletllvm_whole(bits, tag);
    if (form == 0) {
        froglet_retain(item);
        return (last ? froglet_vector_add_reuse(whole, list->definition, &item, status)
                     : froglet_vector_add(list, list->definition, &item, status)).payload.bits;
    }
    if (last && list->references == 1 && list->tail != NULL && list->tail->references == 1 &&
            list->tail->count < list->tail->room) {
        ((uint64_t *)(void *)froglet_vector_elements(list->tail))[list->tail->count++] = bits;
        list->count++;
        list->references++;
        return cell;
    }
    return (last ? froglet_vector_add_reuse(whole, list->definition, &item, status)
                 : froglet_vector_add(list, list->definition, &item, status)).payload.bits;
}

FLETLLVM_FLAT uint64_t fletllvm_vector_set(uint64_t cell, int32_t form, int64_t index, uint64_t bits, uint64_t tag, bool last, FrogletStatus *status) {
    FrogletPersistentList *list = (FrogletPersistentList *)(uintptr_t)cell;
    FrogletValue whole = froglet_collection_value(list, FROGLET_PERSISTENT_LIST), item = fletllvm_whole(bits, tag);
    if (index < 0)
        index += list->count;
    if (index < 0 || index >= list->count) {
        fletllvm_fail_vector_index(status);
        return 0;
    }
    if (form != 0)
        return (last ? froglet_vector_set_reuse(whole, list->definition, index, &item, status)
                     : froglet_vector_set(list, list->definition, index, &item, status)).payload.bits;
    froglet_retain(item);
    return (last ? froglet_vector_set_reuse(whole, list->definition, index, &item, status)
                 : froglet_vector_set(list, list->definition, index, &item, status)).payload.bits;
}

/* An index as the program writes it, below 0 from the end; -1 when nothing is there. */
static int64_t fletllvm_index_within(FrogletValue index, int64_t count) {
    if (index.kind != FROGLET_INTEGER)
        return -1;
    int64_t at = froglet_as_i64(index);
    if (at < 0)
        at += count;
    return at >= 0 && at < count ? at : -1;
}

/* ── PersistentMap ───────────────────────────────────────────────────────────────────────────────────────────────── */

static inline FROGLET_ALWAYS_INLINE uint64_t fletllvm_champ_put(FrogletPersistentMap *map, const FrogletChampDef *layout,
        const FrogletValue *key, const FrogletValue *value, bool last, FrogletStatus *status) {
    char entry[2 * sizeof(FrogletValue)];
    memcpy(entry, key, layout->value_offset);
    memcpy(entry + layout->value_offset, value, (size_t)(layout->entry_size - layout->value_offset));
    froglet_champ_entry_retain(layout, entry);
    FrogletValue made = last ? froglet_champ_set_reuse(froglet_collection_value(map, FROGLET_PERSISTENT_MAP), layout, entry, status)
                             : froglet_champ_set(map, layout, entry, status);
    return made.payload.bits;
}

static inline FROGLET_ALWAYS_INLINE uint64_t fletllvm_champ_drop(FrogletPersistentMap *map, const FrogletChampDef *layout,
        const FrogletValue *key, bool last, FrogletStatus *status) {
    return (last ? froglet_champ_remove_reuse(froglet_collection_value(map, FROGLET_PERSISTENT_MAP), layout, key, status)
                 : froglet_champ_remove(map, layout, key, status)).payload.bits;
}

/* CALL with LAYOUT the constant definition of the form: 1 an Int key, 3 a String's, with a value of any kind, an Int's or
 * a Float's; the compiler writes the code of each. */
#define FLETLLVM_BY_CHAMP(FORM, CALL) \
    switch (FORM) { \
    case 1: { const FrogletChampDef *const LAYOUT = &fletllvm_champs[0][0]; CALL; } break; \
    case 9: { const FrogletChampDef *const LAYOUT = &fletllvm_champs[0][1]; CALL; } break; \
    case 17: { const FrogletChampDef *const LAYOUT = &fletllvm_champs[0][2]; CALL; } break; \
    case 3: { const FrogletChampDef *const LAYOUT = &fletllvm_champs[1][0]; CALL; } break; \
    case 11: { const FrogletChampDef *const LAYOUT = &fletllvm_champs[1][1]; CALL; } break; \
    default: { const FrogletChampDef *const LAYOUT = &fletllvm_champs[1][2]; CALL; } break; \
    }

/* `set`: the new map, with a count of its own; `last` as in fletllvm_vector_add. */
FLETLLVM_FLAT uint64_t fletllvm_champ_set(uint64_t cell, int32_t form, uint64_t word, uint64_t bits, uint64_t tag, bool last, FrogletStatus *status) {
    FrogletPersistentMap *map = (FrogletPersistentMap *)(uintptr_t)cell;
    FrogletValue key = fletllvm_key_of(form, word), value = fletllvm_whole(bits, tag);
    FLETLLVM_BY_CHAMP(form, return fletllvm_champ_put(map, LAYOUT, &key, &value, last, status));
    return 0;
}

/* `remove`, the same. */
FLETLLVM_FLAT uint64_t fletllvm_champ_remove(uint64_t cell, int32_t form, uint64_t word, bool last, FrogletStatus *status) {
    FrogletPersistentMap *map = (FrogletPersistentMap *)(uintptr_t)cell;
    FrogletValue key = fletllvm_key_of(form, word);
    FLETLLVM_BY_CHAMP(form, return fletllvm_champ_drop(map, LAYOUT, &key, last, status));
    return 0;
}

/* The place of a key's value, or NULL. */
FLETLLVM_FLAT void *fletllvm_champ_find(uint64_t cell, int32_t form, uint64_t word) {
    const FrogletPersistentMap *map = (const FrogletPersistentMap *)(uintptr_t)cell;
    FrogletValue key = fletllvm_key_of(form, word);
    char *entry = NULL;
    FLETLLVM_BY_CHAMP(form, entry = froglet_champ_find(map, LAYOUT, &key));
    return entry == NULL ? NULL : entry + 8;
}

/* What a PersistentMap answers by name, `m`; false when it has no such method. */
static bool fletllvm_champ_method(const FrogletValue *receiver, const char *m, const FrogletValue *args, int32_t argc,
        FrogletValue *out, FrogletStatus *status) {
    FrogletPersistentMap *map = froglet_as_champ(*receiver);
    const FrogletChampDef *definition = map->definition;
    FrogletValue room, made;
    if ((argc == 2 && strcmp(m, "set") == 0) || (argc == 1 && strcmp(m, "remove") == 0)) {
        const FrogletValue *key = fletllvm_champ_key(definition, &args[0], &room);
        char entry[2 * sizeof(FrogletValue)];
        if (argc == 2 && key == NULL) {
            froglet_fail(status, FROGLET_FIELD_CONTRACT, fletllvm_misfit);
            return true;
        }
        if (argc == 2) {
            memcpy(entry, key, definition->value_offset);
            if (!fletllvm_part_write(definition->value_kind, entry + definition->value_offset, args[1], status))
                return true;
            if (froglet_champ_counted_keys(definition))
                froglet_retain(*key);
        }
        FrogletStatus *outer = fletllvm_keys_status;
        fletllvm_keys_status = status;
        made = argc == 2 ? froglet_champ_set(map, definition, entry, status)
            : key == NULL ? froglet_retain(*receiver) : froglet_champ_remove(map, definition, key, status);
        fletllvm_keys_status = outer;
        fletllvm_persistent_made(made, out, status);
        return true;
    }
    bool has = argc == 1 && strcmp(m, "containsKey") == 0;
    if (!has && !((argc == 1 || argc == 2) && strcmp(m, "get") == 0))
        return false;
    const char *at = fletllvm_persistent_find(map, &args[0], status);
    if (has)
        froglet_move(out, froglet_from_bool(at != NULL));
    else
        froglet_move(out, at != NULL ? fletllvm_part(definition->value_kind, at) : argc == 2 ? froglet_retain(args[1]) : froglet_null());
    return true;
}

/* ── SortedSet and SortedMap ─────────────────────────────────────────────────────────────────────────────────────── */

/* CALL with LAYOUT the constant definition of the form: key 1 an Int, 2 a Float, 3 a String, value 0 to 2, or 3 a set. */
#define FLETLLVM_BY_SORTED_KEY(V, K, CALL) \
    switch (K) { \
    case 1: { const FrogletSortedDef *const LAYOUT = &fletllvm_sorteds[V][0]; CALL; } break; \
    case 2: { const FrogletSortedDef *const LAYOUT = &fletllvm_sorteds[V][1]; CALL; } break; \
    default: { const FrogletSortedDef *const LAYOUT = &fletllvm_sorteds[V][2]; CALL; } break; \
    }
#define FLETLLVM_BY_SORTED(FORM, CALL) \
    switch (FLETLLVM_VALUE(FORM)) { \
    case 0: FLETLLVM_BY_SORTED_KEY(0, FLETLLVM_KEY(FORM), CALL) break; \
    case 1: FLETLLVM_BY_SORTED_KEY(1, FLETLLVM_KEY(FORM), CALL) break; \
    case 2: FLETLLVM_BY_SORTED_KEY(2, FLETLLVM_KEY(FORM), CALL) break; \
    default: FLETLLVM_BY_SORTED_KEY(3, FLETLLVM_KEY(FORM), CALL) break; \
    }

/* FLET2508: a key a sorted collection cannot order with those it holds. */
FROGLET_SMALL static bool fletllvm_fail_unordered(FrogletStatus *status, const FrogletValue *container, const FrogletValue *key) {
    char *text = fletllvm_display(*key);
    fletllvm_fail_saying(status, "FLET2508", "A %s orders numbers or Strings, one kind per collection, and cannot hold '%s' %s here.",
        fletllvm_collection_name(container->kind), fletllvm_runtime_type_name(fletllvm_active_mod, key), text != NULL ? text : "?");
    free(text);
    return false;
}

static inline FrogletSortedTree *fletllvm_tree(uint64_t cell) { return (FrogletSortedTree *)(uintptr_t)cell; }

/* The place of a key's value in a map, or NULL. */
FLETLLVM_FLAT void *fletllvm_sorted_find_any(uint64_t cell, int32_t form, uint64_t word) {
    FrogletValue key = fletllvm_key_of(form, word);
    FLETLLVM_BY_SORTED(form, return froglet_sorted_lookup(fletllvm_tree(cell), LAYOUT, &key));
    return NULL;
}

FLETLLVM_FLAT bool fletllvm_sorted_has_any(uint64_t cell, int32_t form, uint64_t word) {
    FrogletValue key = fletllvm_key_of(form, word);
    FLETLLVM_BY_SORTED(form, return froglet_sorted_contains(fletllvm_tree(cell), LAYOUT, &key));
    return false;
}

/* A key and its value stored in a map; a key added to a set, whether it is new. */
FLETLLVM_FLAT bool fletllvm_sorted_put_any(uint64_t cell, int32_t form, uint64_t word, uint64_t bits, uint64_t tag, FrogletStatus *status) {
    FrogletValue key = fletllvm_key_of(form, word), value = fletllvm_whole(bits, tag);
    if (FLETLLVM_KEY(form) == 2 && isnan(froglet_as_f64(key))) {
        FrogletValue tree = froglet_collection_value(fletllvm_tree(cell), FLETLLVM_VALUE(form) == 3 ? FROGLET_SORTED_SET : FROGLET_SORTED_MAP);
        return fletllvm_fail_unordered(status, &tree, &key);
    }
    if (FLETLLVM_VALUE(form) == 3) {
        FLETLLVM_BY_SORTED_KEY(3, FLETLLVM_KEY(form), return froglet_sorted_set_add(fletllvm_tree(cell), LAYOUT, &key, status) > 0);
        return false;
    }
    if (FLETLLVM_VALUE(form) == 0) {
        froglet_retain(value);
        bool stored = false;
        FLETLLVM_BY_SORTED_KEY(0, FLETLLVM_KEY(form), stored = froglet_sorted_map_set(fletllvm_tree(cell), LAYOUT, &key, &value, status));
        if (!stored)
            froglet_release(&value);
        return stored;
    }
    FLETLLVM_BY_SORTED_KEY(1, FLETLLVM_KEY(form), return froglet_sorted_map_set(fletllvm_tree(cell), LAYOUT, &key, &value, status));
    return false;
}

FLETLLVM_FLAT bool fletllvm_sorted_remove_any(uint64_t cell, int32_t form, uint64_t word) {
    FrogletValue key = fletllvm_key_of(form, word);
    FLETLLVM_BY_SORTED(form, return froglet_sorted_remove(fletllvm_tree(cell), LAYOUT, &key));
    return false;
}

/* The place of the greatest key not above `key`, or with `up` the least not below it, or NULL. */
FLETLLVM_FLAT void *fletllvm_sorted_near_any(uint64_t cell, int32_t form, uint64_t word, bool up) {
    FrogletValue key = fletllvm_key_of(form, word);
    if (up)
        FLETLLVM_BY_SORTED(form, return froglet_sorted_ceiling(fletllvm_tree(cell), LAYOUT, &key));
    FLETLLVM_BY_SORTED(form, return froglet_sorted_floor(fletllvm_tree(cell), LAYOUT, &key));
    return NULL;
}

/* The place of the key at a position within bounds. */
FLETLLVM_FLAT void *fletllvm_sorted_nth(uint64_t cell, int32_t form, int64_t position) {
    FLETLLVM_BY_SORTED(form, return froglet_sorted_key_at(fletllvm_tree(cell), LAYOUT, position));
    return NULL;
}

int64_t fletllvm_sorted_length(uint64_t cell) { return froglet_sorted_count(fletllvm_tree(cell)); }

/* Writes `key` as the tree's layout holds keys into `buffer` (a FrogletValue's room). `storing`: the key is about to be
 * stored, so an empty tree with no node takes the layout of the key's kind, and one that cannot be is a failure. Else false, with
 * nothing reported, when a probe cannot be in the tree. */
static bool fletllvm_sorted_key(const FrogletValue *container, const FrogletValue *key, bool storing, char *buffer,
        FrogletStatus *status) {
    FrogletSortedTree *tree = froglet_as_sorted(*container);
    int family = key->kind == FROGLET_INTEGER ? 0 : key->kind == FROGLET_FLOAT ? 1 : key->kind == FROGLET_STRING ? 2 : -1;
    if (family < 0 || (family == 1 && isnan(froglet_as_f64(*key))))
        return storing && fletllvm_fail_unordered(status, container, key);
    if (storing && tree->root == NULL)
        tree->definition = &fletllvm_sorteds[(tree->definition - &fletllvm_sorteds[0][0]) / 3][family];
    uint8_t held = tree->definition->key_kind;
    if (held == FROGLET_MAP_TEXT || key->kind == FROGLET_STRING) {
        if (held != FROGLET_MAP_TEXT || key->kind != FROGLET_STRING)
            return storing && fletllvm_fail_unordered(status, container, key);
        memcpy(buffer, key, sizeof *key);
        return true;
    }
    if (held == FROGLET_FLOAT) {
        double number = key->kind == FROGLET_FLOAT ? froglet_as_f64(*key) : (double)froglet_as_i64(*key);
        memcpy(buffer, &number, sizeof number);
        return true;
    }
    int64_t integer;
    if (!fletllvm_int_key(*key, &integer)) {
        if (storing)
            froglet_fail(status, "FLET2005", "This SortedSet or SortedMap holds Int keys.");
        return false;
    }
    memcpy(buffer, &integer, sizeof integer);
    return true;
}

/* A probe for the order of a tree's keys rather than for one of them: among Ints, a Float between two of them is the
 * next one, or the one before. */
static bool fletllvm_sorted_bound(const FrogletValue *container, const FrogletValue *key, bool next, char *buffer, FrogletStatus *status) {
    FrogletValue bound = *key;
    if (key->kind == FROGLET_FLOAT && froglet_as_sorted(*container)->definition->key_kind == FROGLET_INTEGER) {
        double number = next ? ceil(froglet_as_f64(*key)) : floor(froglet_as_f64(*key));
        if (!isnan(number))
            bound = froglet_from_i64(number >= 9223372036854775808.0 ? INT64_MAX : number < -9223372036854775808.0 ? INT64_MIN : (int64_t)number);
    }
    return fletllvm_sorted_key(container, &bound, false, buffer, status);
}

/* `range(from, to)`: a PersistentList of the keys from `from` on that come before `to`. */
static void fletllvm_sorted_range(const FrogletValue *container, const FrogletValue *from, const FrogletValue *to, FrogletValue *out, FrogletStatus *status) {
    FrogletSortedTree *tree = froglet_as_sorted(*container);
    int first = froglet_sort_family(*from);
    int held = tree->root == NULL ? first : tree->definition->key_kind == FROGLET_MAP_TEXT ? 2 : 1;
    if (first == 0 || first != froglet_sort_family(*to) || first != held) {
        fletllvm_fail_saying(status, "FLET2508", "A %s range needs two bounds of its own key kind, all numbers or all Strings.",
            fletllvm_collection_name(container->kind));
        return;
    }
    FrogletValue made = froglet_vector_new(&fletllvm_any_list_def, status);
    char start[sizeof(FrogletValue)], end[sizeof(FrogletValue)];
    if (froglet_failed(status) || froglet_sorted_count(tree) == 0 || !fletllvm_sorted_bound(container, from, true, start, status) ||
            !fletllvm_sorted_bound(container, to, true, end, status)) {
        fletllvm_persistent_made(made, out, status);
        return;
    }
    const FrogletSortedDef *definition = tree->definition;
    FrogletSortedNode *leaf = froglet_sorted_find_leaf(tree, definition, start);
    bool more = true;
    for (int64_t index = froglet_sorted_lower_bound(leaf, definition, leaf->count, start); more && leaf != NULL; leaf = leaf->next, index = 0) {
        for (; more && index < leaf->count; index++) {
            const char *at = froglet_sorted_key(leaf, definition, index);
            if (froglet_sorted_compare(definition, at, end) >= 0) {
                more = false;
                continue;
            }
            FrogletValue key = fletllvm_part(definition->key_kind, at);
            more = froglet_vector_append_owned(froglet_as_vector(made), &fletllvm_any_list_def, (const char *)&key, status);
            if (!more)
                froglet_release(&key);
        }
    }
    fletllvm_persistent_made(made, out, status);
}

static bool fletllvm_sorted_property(const FrogletValue *receiver, const char *prop, FrogletValue *out,
        FrogletStatus *status) {
    FrogletSortedTree *tree = froglet_as_sorted(*receiver);
    const FrogletSortedDef *definition = tree->definition;
    int64_t count = froglet_sorted_count(tree);
    if (strcmp(prop, "length") == 0 || strcmp(prop, "count") == 0) {
        froglet_move(out, froglet_from_i64(count));
    } else if (strcmp(prop, "isEmpty") == 0) {
        froglet_move(out, froglet_from_bool(count == 0));
    } else if (strcmp(prop, "first") == 0 || strcmp(prop, "last") == 0) {
        if (count == 0) {
            /* The virtual machine's words: "first requires a non-empty SortedMap.", and so on. */
            char message[64];
            snprintf(message, sizeof message, "%s requires a non-empty %s.", prop,
                receiver->kind == FROGLET_SORTED_MAP ? "SortedMap" : "SortedSet");
            fletllvm_fail_with(status, FROGLET_COLLECTION_EMPTY, fletllvm_copied(message));
            return true;
        }
        const char *at = prop[0] == 'f' ? froglet_sorted_first(tree, definition) : froglet_sorted_last(tree, definition);
        froglet_move(out, fletllvm_part(definition->key_kind, at));
    } else {
        return false;
    }
    return true;
}

static bool fletllvm_sorted_method(const FrogletValue *receiver, const char *m, const FrogletValue *args, int32_t argc,
        FrogletValue *out, FrogletStatus *status) {
    FrogletSortedTree *tree = froglet_as_sorted(*receiver);
    bool map = receiver->kind == FROGLET_SORTED_MAP;
    char key[sizeof(FrogletValue)];
    if (argc == 0 && strcmp(m, "clear") == 0) {
        froglet_sorted_clear(tree, tree->definition);
        froglet_move(out, froglet_null());
        return true;
    }
    if (argc == 1 && !map && strcmp(m, "add") == 0) {
        if (!fletllvm_sorted_key(receiver, &args[0], true, key, status))
            return true;
        int added = froglet_sorted_set_add(tree, tree->definition, key, status);
        if (added >= 0)
            froglet_move(out, froglet_from_bool(added > 0));
        return true;
    }
    if (argc == 2 && map && strcmp(m, "set") == 0) {
        char value[sizeof(FrogletValue)];
        if (!fletllvm_sorted_key(receiver, &args[0], true, key, status) ||
                !fletllvm_part_write(tree->definition->value_kind, value, args[1], status))
            return true;
        if (froglet_sorted_map_set(tree, tree->definition, key, value, status))
            froglet_assign(out, args[1]);
        else if (tree->definition->value_kind == FROGLET_MAP_ANY)
            froglet_release((FrogletValue *)(void *)value);
        return true;
    }
    if (argc == 2 && strcmp(m, "range") == 0) {
        fletllvm_sorted_range(receiver, &args[0], &args[1], out, status);
        return true;
    }
    bool is_contains = strcmp(m, map ? "containsKey" : "contains") == 0;
    bool is_remove = strcmp(m, "remove") == 0;
    bool is_get = map && strcmp(m, "get") == 0;
    bool is_floor = strcmp(m, "floor") == 0;
    bool is_ceiling = strcmp(m, "ceiling") == 0;
    if (!(argc == 1 && (is_contains || is_remove || is_floor || is_ceiling)) && !(is_get && (argc == 1 || argc == 2)))
        return false;
    if (!(is_floor || is_ceiling ? fletllvm_sorted_bound(receiver, &args[0], is_ceiling, key, status)
            : fletllvm_sorted_key(receiver, &args[0], false, key, status))) {
        if (!froglet_failed(status))
            froglet_move(out, is_contains || is_remove ? froglet_from_bool(false) : argc == 2 ? froglet_retain(args[1]) : froglet_null());
        return true;
    }
    const FrogletSortedDef *definition = tree->definition;
    if (is_contains) {
        froglet_move(out, froglet_from_bool(froglet_sorted_contains(tree, definition, key)));
    } else if (is_remove) {
        froglet_move(out, froglet_from_bool(froglet_sorted_remove(tree, definition, key)));
    } else if (is_get) {
        const char *at = froglet_sorted_lookup(tree, definition, key);
        froglet_move(out, at != NULL ? fletllvm_part(definition->value_kind, at) : argc == 2 ? froglet_retain(args[1]) : froglet_null());
    } else {
        const char *at = is_floor ? froglet_sorted_floor(tree, definition, key) : froglet_sorted_ceiling(tree, definition, key);
        froglet_move(out, at == NULL ? froglet_null() : fletllvm_part(definition->key_kind, at));
    }
    return true;
}

/* ── SlotMap ─────────────────────────────────────────────────────────────────────────────────────────────────────── */

/* `insert`: the new value's handle. */
FLETLLVM_FLAT int64_t fletllvm_slots_insert_any(uint64_t cell, int32_t form, uint64_t bits, uint64_t tag, FrogletStatus *status) {
    FrogletSlotMap *slots = (FrogletSlotMap *)(uintptr_t)cell;
    int64_t handle = form == 0 ? froglet_slots_insert(slots, &fletllvm_wholes, status) : froglet_slots_insert(slots, &fletllvm_words, status);
    if (froglet_failed(status))
        return 0;
    if (form != 0)
        ((uint64_t *)(void *)slots->values)[slots->count - 1] = bits;
    else
        ((FrogletValue *)(void *)slots->values)[slots->count - 1] = froglet_retain(fletllvm_whole(bits, tag));
    return handle;
}

FLETLLVM_FLAT bool fletllvm_slots_remove_any(uint64_t cell, int32_t form, int64_t handle) {
    return froglet_slots_remove((FrogletSlotMap *)(uintptr_t)cell, form == 0 ? &fletllvm_wholes : &fletllvm_words, handle);
}

/* The virtual machine's failure for a handle that names no value. */
FROGLET_SMALL static void fletllvm_fail_stale(FrogletStatus *status, const FrogletValue *handle) {
    char *text = fletllvm_display(*handle);
    fletllvm_fail_saying(status, FROGLET_SLOT_STALE, "SlotMap has no live value for handle '%s': it was removed, or never issued.",
        text != NULL ? text : "?");
    free(text);
}

/* The value a handle names stored again: whether it is live. */
static bool fletllvm_slots_write(FrogletSlotMap *slots, FrogletValue handle, FrogletValue value, FrogletStatus *status) {
    char *at = handle.kind == FROGLET_INTEGER ? froglet_slots_find(slots, slots->definition, froglet_as_i64(handle)) : NULL;
    if (at == NULL)
        return false;
    char held[sizeof(FrogletValue)];
    if (!fletllvm_element_write(slots->definition, held, value, status))
        return true;
    froglet_element_release(slots->definition, at);
    memcpy(at, held, slots->definition->element_size);
    froglet_version_touch(&slots->version);
    return true;
}

static bool fletllvm_slots_method(const FrogletValue *receiver, const char *m, const FrogletValue *args, int32_t argc,
        FrogletValue *out, FrogletStatus *status) {
    FrogletSlotMap *slots = froglet_as_slots(*receiver);
    const FrogletListDef *definition = slots->definition;
    int64_t handle = argc >= 1 && args[0].kind == FROGLET_INTEGER ? froglet_as_i64(args[0]) : 0;
    if (argc == 0 && strcmp(m, "clear") == 0) {
        froglet_slots_clear(slots, definition);
        froglet_move(out, froglet_null());
    } else if (argc == 1 && strcmp(m, "insert") == 0) {
        char held[sizeof(FrogletValue)];
        if (!fletllvm_element_write(definition, held, args[0], status))
            return true;
        int64_t made = froglet_slots_insert(slots, definition, status);
        if (froglet_failed(status)) {
            froglet_element_release(definition, held);
            return true;
        }
        memcpy(froglet_slots_at(slots, definition, slots->count - 1), held, definition->element_size);
        froglet_move(out, froglet_from_i64(made));
    } else if (argc == 1 && strcmp(m, "get") == 0) {
        const char *at = froglet_slots_find(slots, definition, handle);
        froglet_move(out, at == NULL ? froglet_null() : froglet_element_owned(definition, at, status));
    } else if (argc == 1 && strcmp(m, "contains") == 0) {
        froglet_move(out, froglet_from_bool(froglet_slots_resolve(slots, handle) >= 0));
    } else if (argc == 1 && strcmp(m, "remove") == 0) {
        froglet_move(out, froglet_from_bool(froglet_slots_remove(slots, definition, handle)));
    } else if (argc == 2 && strcmp(m, "set") == 0) {
        froglet_move(out, froglet_from_bool(fletllvm_slots_write(slots, args[0], args[1], status)));
    } else if (argc == 1 && strcmp(m, "handleAt") == 0) {
        if (args[0].kind != FROGLET_INTEGER || handle < 0 || handle >= slots->count)
            froglet_fail(status, FROGLET_LIST_INDEX, "handleAt index must be an Int within the SlotMap's length.");
        else
            froglet_move(out, froglet_from_i64(froglet_slots_handle_at(slots, handle)));
    } else {
        return false;
    }
    return true;
}

/* ── PersistentList, PriorityQueue and Deque by name ─────────────────────────────────────────────────────────────── */

static bool fletllvm_vector_method(const FrogletValue *receiver, const char *m, const FrogletValue *args, int32_t argc,
        FrogletValue *out, FrogletStatus *status) {
    const FrogletPersistentList *list = froglet_as_vector(*receiver);
    const FrogletListDef *definition = list->definition;
    char held[sizeof(FrogletValue)];
    if (argc == 1 && strcmp(m, "add") == 0) {
        if (fletllvm_element_write(definition, held, args[0], status))
            froglet_move(out, froglet_vector_add(list, definition, held, status));
    } else if (argc == 2 && strcmp(m, "set") == 0) {
        int64_t index = fletllvm_index_within(args[0], list->count);
        if (index < 0)
            fletllvm_fail_vector_index(status);
        else if (fletllvm_element_write(definition, held, args[1], status))
            froglet_move(out, froglet_vector_set(list, definition, index, held, status));
    } else if (argc == 1 && strcmp(m, "get") == 0) {
        int64_t index = fletllvm_index_within(args[0], list->count);
        if (index < 0)
            fletllvm_fail_vector_index(status);
        else
            froglet_move(out, froglet_element_owned(definition, froglet_vector_at(list, definition, index), status));
    } else if (argc == 1 && strcmp(m, "contains") == 0) {
        bool found = false;
        for (int64_t index = 0; index < list->count && !found && !froglet_failed(status); index++) {
            FrogletValue element = froglet_element_owned(definition, froglet_vector_at(list, definition, index), status);
            found = !froglet_failed(status) && fletllvm_equal(element, args[0], status);
            froglet_release(&element);
        }
        froglet_move(out, froglet_from_bool(found));
    } else if (argc == 0 && strcmp(m, "removeLast") == 0) {
        if (list->count == 0)
            fletllvm_fail_empty(status, 7);
        else
            froglet_move(out, froglet_vector_remove_last(list, definition, status));
    } else {
        return false;
    }
    return true;
}

/* push(item, priority), pop() and peek() of the lowest priority, earliest first. */
static bool fletllvm_queue_method(const FrogletValue *receiver, const char *m, const FrogletValue *args, int32_t argc,
        FrogletValue *out, FrogletStatus *status) {
    FrogletPriorityQueue *queue = froglet_as_queue(*receiver);
    const FrogletQueueDef *definition = queue->definition;
    if (argc == 2 && strcmp(m, "push") == 0) {
        double priority = args[1].kind == FROGLET_INTEGER ? (double)froglet_as_i64(args[1])
            : args[1].kind == FROGLET_FLOAT ? froglet_as_f64(args[1]) : NAN;
        char entry[sizeof(FrogletQueueHead) + sizeof(FrogletValue)];
        FrogletQueueHead head = { priority, 0 };
        memcpy(entry, &head, sizeof head);
        if (froglet_queue_priority_ok(priority, status) &&
                fletllvm_element_write(definition->item, entry + definition->item_offset, args[0], status) &&
                !froglet_queue_push(queue, definition, entry, status))
            froglet_element_release(definition->item, entry + definition->item_offset);
        froglet_move(out, froglet_null());
    } else if (argc == 0 && (strcmp(m, "pop") == 0 || strcmp(m, "peek") == 0)) {
        if (queue->count == 0) {
            fletllvm_fail_empty(status, m[1] == 'o' ? 2 : 3);
        } else {
            froglet_move(out, froglet_element_owned(definition->item, froglet_queue_root_item(queue, definition), status));
            if (m[1] == 'o')
                froglet_queue_drop_root(queue, definition);
        }
    } else if (argc == 0 && strcmp(m, "clear") == 0) {
        froglet_queue_clear(queue, definition);
        froglet_move(out, froglet_null());
    } else {
        return false;
    }
    return true;
}

/* ── Making one ──────────────────────────────────────────────────────────────────────────────────────────────────── */

/* A new, empty collection: `kind_tag` is its kind's number in the bytecode (17 a Set to 24 a SlotMap, 7 a Map), `form` how
 * it holds what it holds; 0 when nothing is known of it. */
static inline __attribute__((always_inline)) void fletllvm_create_known(int32_t kind_tag, int32_t form, FrogletValue *out, FrogletStatus *status) {
    int32_t key = FLETLLVM_KEY(form), value = FLETLLVM_VALUE(form);
    switch (kind_tag) {
    case 7: froglet_move(out, fletllvm_new_map(&fletllvm_tables[form], status)); break;
    case 17: froglet_move(out, fletllvm_new_map(&fletllvm_tables[FLETLLVM_SET_FORM + key], status)); break;
    case 18: froglet_move(out, froglet_deque_new(fletllvm_elements[form], status)); break;
    case 19: froglet_move(out, froglet_queue_new(&fletllvm_queues[form], status)); break;
    case 20: froglet_move(out, froglet_vector_new(fletllvm_elements[form], status)); break;
    case 21: froglet_move(out, froglet_champ_new(key == 0 ? &fletllvm_any_persistent_map_def : &fletllvm_champs[key == 3][value], status)); break;
    case 22: froglet_move(out, froglet_sorted_new(&fletllvm_sorteds[3][key == 0 ? 0 : key - 1], FROGLET_SORTED_SET, status)); break;
    case 23: froglet_move(out, froglet_sorted_new(&fletllvm_sorteds[value][key == 0 ? 0 : key - 1], FROGLET_SORTED_MAP, status)); break;
    case 24: froglet_move(out, froglet_slots_new(fletllvm_elements[form], status)); break;
    default: fletllvm_fail_saying(status, "FLET9016", "CreateCollection names a kind (%d) that no collection has.", (int)kind_tag);
    }
}

void fletllvm_create_typed(int32_t kind_tag, int32_t form, FrogletValue *out, FrogletStatus *status) {
    fletllvm_create_known(kind_tag, form, out, status);
}

/* One function for each kind, which the code calls (FullWriter.creator): a program that names no other of these holds nothing of the
 * other kinds. */
#define FLETLLVM_CREATE(KIND) \
    void fletllvm_create_kind_##KIND(int32_t form, FrogletValue *out, FrogletStatus *status) { fletllvm_create_known(KIND, form, out, status); }
FLETLLVM_CREATE(7) FLETLLVM_CREATE(17) FLETLLVM_CREATE(18) FLETLLVM_CREATE(19) FLETLLVM_CREATE(20) FLETLLVM_CREATE(21) FLETLLVM_CREATE(22)
FLETLLVM_CREATE(23) FLETLLVM_CREATE(24)

void fletllvm_create_collection(int32_t kind_tag, FrogletValue *out, FrogletStatus *status) {
    fletllvm_create_typed(kind_tag, 0, out, status);
}

FROGLET_SMALL static void fletllvm_fail_source(FrogletStatus *status, const char *kind, const FrogletValue *source) {
    fletllvm_fail_saying(status, "FLET2503", "A %s cannot be built from a value of type '%s'.", kind, fletllvm_runtime_type_name(fletllvm_active_mod, source));
}

/* A collection built from a source, `PersistentList<T>(list)` or `PersistentMap<K, V>(map)`, of the form `form`. */
static inline __attribute__((always_inline)) void fletllvm_create_known_from(int32_t kind_tag, int32_t form, const FrogletValue *source,
        FrogletValue *out, FrogletStatus *status) {
    if (kind_tag == 20) {
        if (source->kind == FROGLET_PERSISTENT_LIST) {
            froglet_assign(out, *source);
            return;
        }
        if (source->kind != FROGLET_LIST && source->kind != FROGLET_DEQUE && source->kind != FROGLET_SET) {
            fletllvm_fail_source(status, "PersistentList", source);
            return;
        }
        /* Its elements, in a list held as the new one's are. */
        const FrogletListDef *definition = fletllvm_elements[form];
        int64_t count = source->kind == FROGLET_LIST ? froglet_as_list(*source)->count
            : source->kind == FROGLET_DEQUE ? froglet_as_deque(*source)->count : froglet_as_map(*source)->count;
        FrogletValue items = froglet_list_new(definition, count, status);
        for (int64_t i = 0; i < count && !froglet_failed(status); i++) {
            FrogletList *list = froglet_as_list(items);
            FrogletValue element = source->kind == FROGLET_LIST ? fletllvm_element(froglet_as_list(*source), i, status)
                : source->kind == FROGLET_DEQUE
                    ? froglet_element_owned(froglet_as_deque(*source)->definition,
                          froglet_deque_at(froglet_as_deque(*source), froglet_as_deque(*source)->definition, i), status)
                    : fletllvm_map_key(froglet_as_map(*source), froglet_map_iteration_slot(froglet_as_map(*source), i));
            if (!froglet_failed(status) &&
                    fletllvm_element_write(definition, (char *)list->items + (size_t)i * definition->element_size, element, status))
                list->count++;
            froglet_release(&element);
        }
        if (!froglet_failed(status))
            froglet_move(out, froglet_vector_from_list(froglet_as_list(items), definition, status));
        froglet_release(&items);
        return;
    }
    if (kind_tag == 21) {
        if (source->kind == FROGLET_PERSISTENT_MAP) {
            froglet_assign(out, *source);
            return;
        }
        if (source->kind != FROGLET_MAP) {
            fletllvm_fail_source(status, "PersistentMap", source);
            return;
        }
        FrogletMap *map = froglet_as_map(*source);
        FrogletValue made = froglet_null();
        fletllvm_create_kind_21(form, &made, status);
        for (int64_t i = 0; i < map->count && !froglet_failed(status); i++) {
            int64_t slot = froglet_map_iteration_slot(map, i);
            FrogletValue pair[2] = { fletllvm_map_key(map, slot), fletllvm_map_value(map, slot) };
            FrogletValue next = froglet_null();
            fletllvm_champ_method(&made, "set", pair, 2, &next, status);
            froglet_release(&pair[0]);
            froglet_release(&pair[1]);
            froglet_move(&made, next);
        }
        froglet_move(out, made);
        return;
    }
    froglet_fail(status, "FLET9032", "Collection bytecode names a kind or a source count that no collection accepts.");
}

void fletllvm_create_typed_from(int32_t kind_tag, int32_t form, const FrogletValue *source, FrogletValue *out, FrogletStatus *status) {
    fletllvm_create_known_from(kind_tag, form, source, out, status);
}

void fletllvm_create_kind_20_from(int32_t form, const FrogletValue *source, FrogletValue *out, FrogletStatus *status) {
    fletllvm_create_known_from(20, form, source, out, status);
}

void fletllvm_create_kind_21_from(int32_t form, const FrogletValue *source, FrogletValue *out, FrogletStatus *status) {
    fletllvm_create_known_from(21, form, source, out, status);
}

void fletllvm_create_collection_from(int32_t kind_tag, const FrogletValue *source, FrogletValue *out, FrogletStatus *status) {
    fletllvm_create_typed_from(kind_tag, 0, source, out, status);
}

/* ── Going through one ───────────────────────────────────────────────────────────────────────────────────────────── */

/* How many a loop over the collection goes through, and its version; false when it is not one. */
static inline __attribute__((always_inline)) bool fletllvm_iterable_known(const FrogletValue *container, int64_t *count, int64_t *version) {
    *version = 0;
    switch (container->kind) {
    case FROGLET_LIST: *count = froglet_as_list(*container)->count; *version = froglet_as_list(*container)->version; return true;
    case FROGLET_MAP:
    case FROGLET_SET: *count = froglet_as_map(*container)->count; *version = froglet_as_map(*container)->version; return true;
    case FROGLET_DEQUE: *count = froglet_as_deque(*container)->count; *version = froglet_as_deque(*container)->version; return true;
    case FROGLET_SLOT_MAP: *count = froglet_as_slots(*container)->count; *version = froglet_as_slots(*container)->version; return true;
    case FROGLET_SORTED_SET:
    case FROGLET_SORTED_MAP:
        *count = froglet_sorted_count(froglet_as_sorted(*container));
        *version = froglet_as_sorted(*container)->version;
        return true;
    case FROGLET_PERSISTENT_LIST: *count = froglet_as_vector(*container)->count; return true;
    case FROGLET_PERSISTENT_MAP: *count = froglet_as_champ(*container)->count; return true;
    case FROGLET_STRING: *count = froglet_as_text(*container)->length; return true;
    default: return false;
    }
}

static bool fletllvm_iterable(const FrogletValue *container, int64_t *count, int64_t *version) {
    return FROGLET_IS_FAMILY_KIND(container->kind) ? fletllvm_family_of(container->kind)->iterable(container, count, version)
        : fletllvm_iterable_known(container, count, version);
}

/* The count when the version is still the one the loop started with; -1 after a failure. */
static int64_t fletllvm_iterated(const FrogletValue *container, const FrogletValue *version, FrogletStatus *status) {
    int64_t count, now;
    if (!fletllvm_iterable(container, &count, &now)) {
        fletllvm_fail_kind(status, container, "is not iterable.");
        return -1;
    }
    if (now != froglet_as_i64(*version)) {
        froglet_fail(status, "FLET2504", "A collection cannot be modified while it is being iterated.");
        return -1;
    }
    return count;
}

void fletllvm_iter_version(const FrogletValue *container, FrogletValue *out, FrogletStatus *status) {
    int64_t count, version;
    if (fletllvm_iterable(container, &count, &version))
        froglet_move(out, froglet_from_i64(version));
    else
        fletllvm_fail_kind(status, container, "is not iterable.");
}

void fletllvm_iter_count(const FrogletValue *container, const FrogletValue *version, FrogletValue *out, FrogletStatus *status) {
    int64_t count = fletllvm_iterated(container, version, status);
    if (count >= 0)
        froglet_move(out, froglet_from_i64(count));
}

/* The element, or a map's key, at a position. */
static inline __attribute__((always_inline)) void fletllvm_item_known(const FrogletValue *container, const FrogletValue *index,
        const FrogletValue *version, FrogletValue *out, FrogletStatus *status) {
    const uint8_t kind = container->kind;
    int64_t count = fletllvm_iterated(container, version, status), at = froglet_as_i64(*index);
    if (count < 0)
        return;
    if (kind == FROGLET_LIST || kind == FROGLET_STRING) {
        fletllvm_get_index(container, index, out, status);
        return;
    }
    if (at < 0 || at >= count) {
        froglet_fail(status, "FLET9022", "Collection bytecode contains an invalid iteration index.");
        return;
    }
    switch (kind) {
    case FROGLET_MAP:
    case FROGLET_SET: {
        FrogletMap *map = froglet_as_map(*container);
        froglet_move(out, fletllvm_map_key(map, froglet_map_iteration_slot(map, at)));
        return;
    }
    case FROGLET_DEQUE: {
        const FrogletDeque *deque = froglet_as_deque(*container);
        froglet_move(out, froglet_element_owned(deque->definition, froglet_deque_at(deque, deque->definition, at), status));
        return;
    }
    case FROGLET_SLOT_MAP: {
        const FrogletSlotMap *slots = froglet_as_slots(*container);
        froglet_move(out, froglet_element_owned(slots->definition, froglet_slots_at(slots, slots->definition, at), status));
        return;
    }
    case FROGLET_PERSISTENT_LIST: {
        const FrogletPersistentList *list = froglet_as_vector(*container);
        froglet_move(out, froglet_element_owned(list->definition, froglet_vector_at(list, list->definition, at), status));
        return;
    }
    case FROGLET_PERSISTENT_MAP: {
        FrogletPersistentMap *map = froglet_as_champ(*container);
        const char *entry = froglet_champ_entry_at(map, map->definition, at, status);
        if (entry != NULL)
            froglet_move(out, fletllvm_part(map->definition->key_kind, entry + map->definition->key_offset));
        return;
    }
    case FROGLET_SORTED_SET:
    case FROGLET_SORTED_MAP: {
        FrogletSortedTree *tree = froglet_as_sorted(*container);
        froglet_move(out, fletllvm_part(tree->definition->key_kind, froglet_sorted_key_at(tree, tree->definition, at)));
        return;
    }
    default: fletllvm_fail_kind(status, container, "is not iterable.");
    }
}

void fletllvm_iter_item(const FrogletValue *container, const FrogletValue *index, const FrogletValue *version, FrogletValue *out, FrogletStatus *status) {
    if (FROGLET_IS_FAMILY_KIND(container->kind))
        fletllvm_family_of(container->kind)->item(container, index, version, out, status);
    else
        fletllvm_item_known(container, index, version, out, status);
}

/* A map's value at a position. */
static inline __attribute__((always_inline)) void fletllvm_value_known(const FrogletValue *container, const FrogletValue *index,
        const FrogletValue *version, FrogletValue *out, FrogletStatus *status) {
    const uint8_t kind = container->kind;
    if (kind != FROGLET_MAP && kind != FROGLET_SORTED_MAP && kind != FROGLET_PERSISTENT_MAP) {
        fletllvm_fail_kind(status, container, "has no values to iterate: for (key, value in \xE2\x80\xA6) takes a Map, SortedMap or PersistentMap.");
        return;
    }
    int64_t count = fletllvm_iterated(container, version, status), at = froglet_as_i64(*index);
    if (count < 0)
        return;
    if (at < 0 || at >= count) {
        froglet_fail(status, "FLET9022", "Collection bytecode contains an invalid iteration index.");
        return;
    }
    if (kind == FROGLET_MAP) {
        FrogletMap *map = froglet_as_map(*container);
        froglet_move(out, fletllvm_map_value(map, froglet_map_iteration_slot(map, at)));
    } else if (kind == FROGLET_SORTED_MAP) {
        FrogletSortedTree *tree = froglet_as_sorted(*container);
        froglet_move(out, fletllvm_part(tree->definition->value_kind, froglet_sorted_value_at(tree, tree->definition, at)));
    } else {
        FrogletPersistentMap *map = froglet_as_champ(*container);
        const char *entry = froglet_champ_entry_at(map, map->definition, at, status);
        if (entry != NULL)
            froglet_move(out, fletllvm_part(map->definition->value_kind, entry + map->definition->value_offset));
    }
}

void fletllvm_iter_value(const FrogletValue *container, const FrogletValue *index, const FrogletValue *version, FrogletValue *out, FrogletStatus *status) {
    if (FROGLET_IS_FAMILY_KIND(container->kind))
        fletllvm_family_of(container->kind)->value(container, index, version, out, status);
    else
        fletllvm_value_known(container, index, version, out, status);
}
