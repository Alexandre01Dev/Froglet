/* refs, idiomatic: a `ref` parameter is a pointer. */
#include "froglet-rt.h"

static void bump(int64_t *value, int64_t amount, FrogletStatus *status) {
    *value = froglet_add_i64(*value, amount, status);
}

int64_t hand_written_kernel(int64_t iterations, FrogletStatus *status) {
    int64_t total = 0;
    int64_t count = 0;
    for (int64_t index = 0; index < iterations; index++) {
        bump(&total, index % 97, status);
        bump(&count, 1, status);
        if (froglet_failed(status))
            return 0;
    }
    return froglet_add_i64(total, count, status);
}
