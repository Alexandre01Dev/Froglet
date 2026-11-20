/* slices, runtime-shaped: a slice is a new list — a heap array the window is copied into, freed after use. */
#include "froglet-rt.h"
#include <string.h>

static void *(*volatile heap_allocate)(size_t) = malloc;
static void (*volatile heap_free)(void *) = free;

int64_t hand_written_kernel(int64_t iterations, FrogletStatus *status) {
    int64_t values[64];
    for (int64_t index = 0; index < 64; index++)
        values[index] = index * 3 % 17;
    int64_t checksum = 0;
    for (int64_t pass = 0; pass < iterations; pass++) {
        int64_t start = pass % 16;
        int64_t length = 32;
        int64_t *window = (int64_t *)heap_allocate((size_t)length * sizeof(int64_t));
        memcpy(window, values + start, (size_t)length * sizeof(int64_t));
        checksum = froglet_add_i64(
            checksum, froglet_add_i64(froglet_add_i64(window[0], window[length - 1], status), length, status),
            status);
        heap_free(window);
        if (froglet_failed(status))
            return 0;
    }
    return checksum;
}
