/* deque, idiomatic: a ring buffer of int64_t whose capacity is a power of two, doubled when full, with the
   runtime's checked arithmetic. A position is one mask away from its slot. */
#include "froglet-rt.h"
#include <string.h>

typedef struct Ring {
    int64_t *items;
    int64_t capacity;
    int64_t head;
    int64_t count;
} Ring;

static void ring_grow(Ring *ring) {
    int64_t grown = ring->capacity == 0 ? 4 : ring->capacity * 2;
    int64_t *items = (int64_t *)malloc((size_t)grown * sizeof(int64_t));
    for (int64_t index = 0; index < ring->count; index++)
        items[index] = ring->items[(ring->head + index) & (ring->capacity - 1)];
    free(ring->items);
    ring->items = items;
    ring->capacity = grown;
    ring->head = 0;
}

static void push_back(Ring *ring, int64_t value) {
    if (ring->count == ring->capacity)
        ring_grow(ring);
    ring->items[(ring->head + ring->count) & (ring->capacity - 1)] = value;
    ring->count++;
}

static void push_front(Ring *ring, int64_t value) {
    if (ring->count == ring->capacity)
        ring_grow(ring);
    ring->head = (ring->head - 1) & (ring->capacity - 1);
    ring->items[ring->head] = value;
    ring->count++;
}

static int64_t pop_front(Ring *ring) {
    int64_t value = ring->items[ring->head];
    ring->head = (ring->head + 1) & (ring->capacity - 1);
    ring->count--;
    return value;
}

static int64_t pop_back(Ring *ring) {
    ring->count--;
    return ring->items[(ring->head + ring->count) & (ring->capacity - 1)];
}

int64_t hand_written_kernel(int64_t iterations, FrogletStatus *status) {
    Ring queue = { NULL, 0, 0, 0 };
    int64_t checksum = 0;
    for (int64_t index = 0; index < iterations; index++) {
        push_back(&queue, index);
        if (froglet_rem_i64(index, 3, status) == 0)
            push_front(&queue, froglet_mul_i64(index, 2, status));
        if (queue.count > 64) {
            int64_t front = pop_front(&queue);
            int64_t back = pop_back(&queue);
            checksum = froglet_add_i64(checksum, froglet_sub_i64(front, froglet_rem_i64(back, 7, status), status), status);
        }
        if (froglet_failed(status))
            break;
    }
    while (queue.count > 0)
        checksum = froglet_add_i64(checksum, pop_front(&queue), status);
    free(queue.items);
    return froglet_failed(status) ? 0 : checksum;
}
