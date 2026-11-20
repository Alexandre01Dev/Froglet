/* map-string, idiomatic: an open-addressing table keyed by strings hashed with FNV-1a. Each key is formatted
   into a stack buffer to be looked up, and copied to the heap only when it is inserted. */
#include "froglet-rt.h"
#include <stdio.h>
#include <string.h>

typedef struct Entry {
    char *key;
    int64_t key_length;
    uint64_t hash;
    int64_t value;
} Entry;

typedef struct Table {
    Entry *entries;
    int64_t capacity;
    int64_t count;
} Table;

static uint64_t fnv1a(const char *bytes, int64_t length) {
    uint64_t hash = 0xcbf29ce484222325ull;
    for (int64_t index = 0; index < length; index++) {
        hash ^= (unsigned char)bytes[index];
        hash *= 0x100000001b3ull;
    }
    return hash;
}

static Entry *table_find(Table *table, const char *key, int64_t length, uint64_t hash) {
    size_t mask = (size_t)(table->capacity - 1);
    size_t slot = (size_t)hash & mask;
    while (table->entries[slot].key != NULL) {
        Entry *entry = &table->entries[slot];
        if (entry->hash == hash && entry->key_length == length && memcmp(entry->key, key, (size_t)length) == 0)
            break;
        slot = (slot + 1) & mask;
    }
    return &table->entries[slot];
}

static void table_grow(Table *table) {
    Entry *old = table->entries;
    int64_t old_capacity = table->capacity;
    table->capacity *= 2;
    table->entries = (Entry *)calloc((size_t)table->capacity, sizeof(Entry));
    for (int64_t index = 0; index < old_capacity; index++) {
        if (old[index].key != NULL)
            *table_find(table, old[index].key, old[index].key_length, old[index].hash) = old[index];
    }
    free(old);
}

int64_t hand_written_kernel(int64_t iterations, FrogletStatus *status) {
    Table totals = { (Entry *)calloc(8, sizeof(Entry)), 8, 0 };
    for (int64_t index = 0; index < iterations; index++) {
        char key[24];
        int64_t length = snprintf(key, sizeof key, "k%lld", (long long)(index % 256));
        uint64_t hash = fnv1a(key, length);
        Entry *entry = table_find(&totals, key, length, hash);
        if (entry->key != NULL) {
            entry->value = froglet_add_i64(entry->value, index % 7, status);
        } else {
            char *copy = (char *)malloc((size_t)length + 1);
            memcpy(copy, key, (size_t)length + 1);
            *entry = (Entry){ copy, length, hash, index % 7 };
            if (++totals.count * 4 >= totals.capacity * 3)
                table_grow(&totals);
        }
        if (froglet_failed(status))
            break;
    }
    int64_t checksum = 0;
    for (int64_t index = 0; index < totals.capacity; index++) {
        Entry *entry = &totals.entries[index];
        if (entry->key != NULL) {
            checksum = froglet_add_i64(checksum, froglet_mul_i64(entry->value, entry->key_length, status), status);
            free(entry->key);
        }
    }
    checksum = froglet_add_i64(checksum, totals.count, status);
    free(totals.entries);
    return froglet_failed(status) ? 0 : checksum;
}
