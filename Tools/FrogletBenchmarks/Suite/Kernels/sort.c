/* sort, idiomatic: the same Lomuto quicksort on a growable int64_t array, filled from the same generator. */
#include "froglet-rt.h"

static int64_t partition(int64_t *values, int64_t low, int64_t high) {
    int64_t pivot = values[high];
    int64_t i = low;
    for (int64_t j = low; j < high; j++) {
        if (values[j] < pivot) {
            int64_t swap = values[i];
            values[i] = values[j];
            values[j] = swap;
            i++;
        }
    }
    int64_t last = values[i];
    values[i] = values[high];
    values[high] = last;
    return i;
}

static void quicksort(int64_t *values, int64_t low, int64_t high) {
    if (low < high) {
        int64_t middle = partition(values, low, high);
        quicksort(values, low, middle - 1);
        quicksort(values, middle + 1, high);
    }
}

int64_t hand_written_kernel(int64_t iterations, FrogletStatus *status) {
    int64_t capacity = 4, count = 0;
    int64_t *values = (int64_t *)malloc((size_t)capacity * sizeof(int64_t));
    int64_t seed = 12345;
    for (int64_t index = 0; index < iterations; index++) {
        seed = froglet_rem_i64(
            froglet_add_i64(froglet_mul_i64(seed, 1103515245, status), 12345, status), 2147483648LL, status);
        if (count == capacity) {
            capacity *= 2;
            values = (int64_t *)realloc(values, (size_t)capacity * sizeof(int64_t));
        }
        values[count++] = seed % 100000;
    }
    quicksort(values, 0, count - 1);
    int64_t checksum = 0;
    for (int64_t position = 0; position < count; position++)
        checksum = froglet_add_i64(checksum, froglet_mul_i64(values[position], position % 7 + 1, status), status);
    free(values);
    return froglet_failed(status) ? 0 : checksum;
}
