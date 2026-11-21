/* priority-queue, idiomatic: a binary min-heap of (priority, sequence, item) entries, the sequence breaking ties
   first in first out, as Froglet's queue does; doubled when full, with the runtime's checked arithmetic. */
#include "froglet-rt.h"

typedef struct Entry {
    double priority;
    int64_t sequence;
    int64_t item;
} Entry;

typedef struct Heap {
    Entry *entries;
    int64_t capacity;
    int64_t count;
    int64_t next_sequence;
} Heap;

static int precedes(const Entry *left, const Entry *right) {
    return left->priority < right->priority ||
        (left->priority == right->priority && left->sequence < right->sequence);
}

static void heap_push(Heap *heap, int64_t item, double priority) {
    if (heap->count == heap->capacity) {
        heap->capacity = heap->capacity == 0 ? 4 : heap->capacity * 2;
        heap->entries = (Entry *)realloc(heap->entries, (size_t)heap->capacity * sizeof(Entry));
    }
    Entry entry = { priority, heap->next_sequence++, item };
    int64_t index = heap->count++;
    while (index > 0) {
        int64_t parent = (index - 1) >> 1;
        if (!precedes(&entry, &heap->entries[parent]))
            break;
        heap->entries[index] = heap->entries[parent];
        index = parent;
    }
    heap->entries[index] = entry;
}

static int64_t heap_pop(Heap *heap) {
    int64_t result = heap->entries[0].item;
    int64_t last = --heap->count;
    Entry moved = heap->entries[last];
    int64_t index = 0;
    while (1) {
        int64_t child = index * 2 + 1;
        if (child >= last)
            break;
        if (child + 1 < last && precedes(&heap->entries[child + 1], &heap->entries[child]))
            child++;
        if (!precedes(&heap->entries[child], &moved))
            break;
        heap->entries[index] = heap->entries[child];
        index = child;
    }
    if (last > 0)
        heap->entries[index] = moved;
    if (heap->count == 0)
        heap->next_sequence = 0;
    return result;
}

int64_t hand_written_kernel(int64_t iterations, FrogletStatus *status) {
    Heap queue = { NULL, 0, 0, 0 };
    int64_t checksum = 0;
    int64_t seed = 12345;
    for (int64_t index = 0; index < iterations; index++) {
        seed = froglet_rem_i64(froglet_add_i64(froglet_mul_i64(seed, 1103515245, status), 12345, status),
            2147483648LL, status);
        heap_push(&queue, index, (double)froglet_rem_i64(seed, 1000, status));
        if (queue.count > 128)
            checksum = froglet_add_i64(checksum, heap_pop(&queue), status);
        if (froglet_failed(status))
            break;
    }
    while (queue.count > 0)
        checksum = froglet_add_i64(checksum, froglet_rem_i64(heap_pop(&queue), 1000, status), status);
    free(queue.entries);
    return froglet_failed(status) ? 0 : checksum;
}
