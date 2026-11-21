/* slot-map, idiomatic: a generational slot map of int64_t — a dense value array, per-slot generations, dense
   positions and a free list — with swap-remove; handles pack the generation above the slot, as Froglet's do. */
#include "froglet-rt.h"

typedef struct Slots {
    int64_t *values;
    int32_t *slot_of_value;
    int64_t count;
    int64_t value_capacity;
    uint32_t *generations;
    int32_t *dense;
    int32_t *next_free;
    int64_t slot_count;
    int64_t slot_capacity;
    int32_t free_head;
} Slots;

static int64_t slots_insert(Slots *slots, int64_t value) {
    if (slots->count == slots->value_capacity) {
        slots->value_capacity = slots->value_capacity == 0 ? 4 : slots->value_capacity * 2;
        slots->values = (int64_t *)realloc(slots->values, (size_t)slots->value_capacity * sizeof(int64_t));
        slots->slot_of_value = (int32_t *)realloc(slots->slot_of_value, (size_t)slots->value_capacity * sizeof(int32_t));
    }
    int64_t slot;
    if (slots->free_head >= 0) {
        slot = slots->free_head;
        slots->free_head = slots->next_free[slot];
    } else {
        if (slots->slot_count == slots->slot_capacity) {
            slots->slot_capacity = slots->slot_capacity == 0 ? 4 : slots->slot_capacity * 2;
            slots->generations = (uint32_t *)realloc(slots->generations, (size_t)slots->slot_capacity * sizeof(uint32_t));
            slots->dense = (int32_t *)realloc(slots->dense, (size_t)slots->slot_capacity * sizeof(int32_t));
            slots->next_free = (int32_t *)realloc(slots->next_free, (size_t)slots->slot_capacity * sizeof(int32_t));
        }
        slot = slots->slot_count++;
        slots->generations[slot] = 1;
    }
    slots->values[slots->count] = value;
    slots->slot_of_value[slots->count] = (int32_t)slot;
    slots->dense[slot] = (int32_t)slots->count;
    slots->count++;
    return (int64_t)((uint64_t)slots->generations[slot] << 32 | (uint32_t)slot);
}

static int64_t slots_resolve(const Slots *slots, int64_t handle) {
    int64_t slot = (int64_t)(uint32_t)handle;
    uint32_t generation = (uint32_t)((uint64_t)handle >> 32);
    return handle > 0 && slot < slots->slot_count && slots->generations[slot] == generation && slots->dense[slot] >= 0
        ? slot : -1;
}

static void slots_remove(Slots *slots, int64_t handle) {
    int64_t slot = slots_resolve(slots, handle);
    if (slot < 0)
        return;
    int64_t position = slots->dense[slot];
    int64_t last = --slots->count;
    if (position != last) {
        slots->values[position] = slots->values[last];
        int32_t moved = slots->slot_of_value[last];
        slots->slot_of_value[position] = moved;
        slots->dense[moved] = (int32_t)position;
    }
    if (slots->generations[slot] == 0x7FFFFFFFu) {
        slots->dense[slot] = -2;
        return;
    }
    slots->generations[slot]++;
    slots->dense[slot] = -1;
    slots->next_free[slot] = slots->free_head;
    slots->free_head = (int32_t)slot;
}

int64_t hand_written_kernel(int64_t iterations, FrogletStatus *status) {
    Slots slots = { 0 };
    slots.free_head = -1;
    int64_t *handles = (int64_t *)malloc((size_t)(iterations > 0 ? iterations : 1) * sizeof(int64_t));
    int64_t handle_count = 0;
    int64_t oldest = 0;
    int64_t checksum = 0;
    for (int64_t index = 0; index < iterations; index++) {
        handles[handle_count++] = slots_insert(&slots, index);
        int64_t probe = handles[froglet_rem_i64(froglet_mul_i64(index, 7, status), handle_count, status)];
        int64_t slot = slots_resolve(&slots, probe);
        if (slot >= 0)
            checksum = froglet_add_i64(checksum, slots.values[slots.dense[slot]], status);
        if (slots.count > 1024)
            slots_remove(&slots, handles[oldest++]);
        if (froglet_failed(status))
            break;
    }
    for (int64_t position = 0; position < slots.count; position++)
        checksum = froglet_add_i64(checksum, slots.values[position], status);
    checksum = froglet_add_i64(checksum, slots.count, status);
    free(handles);
    free(slots.values);
    free(slots.slot_of_value);
    free(slots.generations);
    free(slots.dense);
    free(slots.next_free);
    return froglet_failed(status) ? 0 : checksum;
}
