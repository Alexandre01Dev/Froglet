/* methods, idiomatic: the class is a struct and its methods are functions taking a pointer to it. */
#include "froglet-rt.h"

typedef struct Counter {
    int64_t value;
    int64_t steps;
} Counter;

static int64_t counter_add(Counter *self, int64_t amount, FrogletStatus *status) {
    self->value = froglet_add_i64(self->value, amount, status);
    self->steps = froglet_add_i64(self->steps, 1, status);
    return self->value;
}

static void counter_reset(Counter *self) {
    self->value = 0;
}

int64_t hand_written_kernel(int64_t iterations, FrogletStatus *status) {
    Counter counter = { 0, 0 };
    int64_t checksum = 0;
    for (int64_t index = 0; index < iterations; index++) {
        counter_add(&counter, index % 97, status);
        if (counter.value > 100000) {
            checksum = froglet_add_i64(checksum, counter.value, status);
            counter_reset(&counter);
        }
        if (froglet_failed(status))
            return 0;
    }
    return froglet_add_i64(froglet_add_i64(checksum, counter.value, status), counter.steps, status);
}
