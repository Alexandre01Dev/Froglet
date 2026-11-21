/* set-int, idiomatic: an open-addressing set of int64_t, linear probing on the same Fibonacci hash, doubled at
   three quarters full, and removal by backward shift, so no tombstone is ever left behind. */
#include "froglet-rt.h"

typedef struct Set {
    int64_t *keys;
    bool *used;
    int64_t capacity;
    int64_t count;
} Set;

static size_t slot_of(int64_t key, int64_t capacity) {
    return (size_t)(((uint64_t)key * 0x9E3779B97F4A7C15ull) >> 32) & (size_t)(capacity - 1);
}

static size_t set_find(const Set *set, int64_t key) {
    size_t slot = slot_of(key, set->capacity);
    while (set->used[slot] && set->keys[slot] != key)
        slot = (slot + 1) & (size_t)(set->capacity - 1);
    return slot;
}

static void set_grow(Set *set) {
    Set grown = { calloc((size_t)set->capacity * 2, sizeof(int64_t)), calloc((size_t)set->capacity * 2, sizeof(bool)),
        set->capacity * 2, set->count };
    for (int64_t index = 0; index < set->capacity; index++) {
        if (set->used[index]) {
            size_t slot = set_find(&grown, set->keys[index]);
            grown.keys[slot] = set->keys[index];
            grown.used[slot] = true;
        }
    }
    free(set->keys);
    free(set->used);
    *set = grown;
}

static bool set_add(Set *set, int64_t key) {
    size_t slot = set_find(set, key);
    if (set->used[slot])
        return false;
    set->keys[slot] = key;
    set->used[slot] = true;
    if (++set->count * 4 >= set->capacity * 3)
        set_grow(set);
    return true;
}

static void set_remove(Set *set, int64_t key) {
    size_t slot = set_find(set, key);
    if (!set->used[slot])
        return;
    size_t mask = (size_t)(set->capacity - 1);
    size_t hole = slot;
    for (size_t next = (hole + 1) & mask; set->used[next]; next = (next + 1) & mask) {
        size_t home = slot_of(set->keys[next], set->capacity);
        /* The entry at `next` may move into the hole when the hole lies between its home and it, cyclically. */
        if (((next - home) & mask) >= ((next - hole) & mask)) {
            set->keys[hole] = set->keys[next];
            set->used[hole] = true;
            hole = next;
        }
    }
    set->used[hole] = false;
    set->count--;
}

int64_t hand_written_kernel(int64_t iterations, FrogletStatus *status) {
    Set seen = { calloc(8, sizeof(int64_t)), calloc(8, sizeof(bool)), 8, 0 };
    int64_t checksum = 0;
    for (int64_t index = 0; index < iterations; index++) {
        int64_t value = froglet_rem_i64(froglet_mul_i64(index, 7919, status), 4096, status);
        if (set_add(&seen, value))
            checksum = froglet_add_i64(checksum, value, status);
        if (seen.used[set_find(&seen, froglet_div_i64(value, 2, status))])
            checksum = froglet_add_i64(checksum, 1, status);
        if (froglet_rem_i64(index, 5, status) == 0)
            set_remove(&seen, froglet_rem_i64(froglet_mul_i64(index, 31, status), 4096, status));
        if (froglet_failed(status))
            break;
    }
    for (int64_t index = 0; index < seen.capacity; index++) {
        if (seen.used[index])
            checksum = froglet_add_i64(checksum, seen.keys[index], status);
    }
    checksum = froglet_add_i64(checksum, seen.count, status);
    free(seen.keys);
    free(seen.used);
    return froglet_failed(status) ? 0 : checksum;
}
