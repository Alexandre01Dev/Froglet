/* calls, idiomatic: the same doubly recursive fib, with the overflow checks Froglet's arithmetic performs. */
#include "froglet-rt.h"

static int64_t fib(int64_t n, FrogletStatus *status) {
    if (n < 2)
        return n;
    return froglet_add_i64(
        fib(froglet_sub_i64(n, 1, status), status),
        fib(froglet_sub_i64(n, 2, status), status),
        status);
}

int64_t hand_written_kernel(int64_t iterations, FrogletStatus *status) {
    int64_t checksum = 0;
    for (int64_t index = 0; index < iterations; index++) {
        checksum = froglet_add_i64(checksum, fib(10 + index % 8, status), status);
        if (froglet_failed(status))
            return 0;
    }
    return checksum;
}
