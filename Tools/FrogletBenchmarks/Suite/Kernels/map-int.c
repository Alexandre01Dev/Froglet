/* map-int, idiomatic: an open-addressing hash table of int64_t keys and values, linear probing, doubled at
   three quarters full. One probe finds the slot that containsKey, the read and the write all use. */
#include "froglet-rt.h"
#include <string.h>

typedef struct Entry {
    int64_t key;
    int64_t value;
    bool used;
} Entry;

typedef struct Table {
    Entry *entries;
    int64_t capacity;
    int64_t count;
} Table;

static size_t slot_of(int64_t key, int64_t capacity) {
    return (size_t)(((uint64_t)key * 0x9E3779B97F4A7C15ull) >> 32) & (size_t)(capacity - 1);
}

static Entry *table_find(Table *table, int64_t key) {
    size_t slot = slot_of(key, table->capacity);
    while (table->entries[slot].used && table->entries[slot].key != key)
        slot = (slot + 1) & (size_t)(table->capacity - 1);
    return &table->entries[slot];
}

static void table_grow(Table *table) {
    Entry *old = table->entries;
    int64_t old_capacity = table->capacity;
    table->capacity *= 2;
    table->entries = (Entry *)calloc((size_t)table->capacity, sizeof(Entry));
    for (int64_t index = 0; index < old_capacity; index++) {
        if (old[index].used)
            *table_find(table, old[index].key) = old[index];
    }
    free(old);
}

int64_t hand_written_kernel(int64_t iterations, FrogletStatus *status) {
    Table counts = { (Entry *)calloc(8, sizeof(Entry)), 8, 0 };
    for (int64_t index = 0; index < iterations; index++) {
        int64_t key = froglet_rem_i64(froglet_mul_i64(index, 7, status), 1024, status);
        Entry *entry = table_find(&counts, key);
        if (entry->used) {
            entry->value = froglet_add_i64(entry->value, 1, status);
        } else {
            *entry = (Entry){ key, 1, true };
            if (++counts.count * 4 >= counts.capacity * 3)
                table_grow(&counts);
        }
        if (froglet_failed(status))
            break;
    }
    int64_t checksum = 0;
    for (int64_t index = 0; index < counts.capacity; index++) {
        if (counts.entries[index].used)
            checksum = froglet_add_i64(
                checksum, froglet_mul_i64(counts.entries[index].key, counts.entries[index].value, status), status);
    }
    checksum = froglet_add_i64(checksum, counts.count, status);
    free(counts.entries);
    return froglet_failed(status) ? 0 : checksum;
}
