/* slices, optimised: the window is read and dropped, never kept or written, so it is a pointer into the
   list and a length — no copy at all. */
#include "froglet-rt.h"

int64_t hand_written_kernel(int64_t iterations, FrogletStatus *status) {
    int64_t values[64];
    for (int64_t index = 0; index < 64; index++)
        values[index] = index * 3 % 17;
    int64_t checksum = 0;
    for (int64_t pass = 0; pass < iterations; pass++) {
        const int64_t *window = values + pass % 16;
        int64_t length = 32;
        checksum = froglet_add_i64(
            checksum, froglet_add_i64(froglet_add_i64(window[0], window[length - 1], status), length, status),
            status);
        if (froglet_failed(status))
            return 0;
    }
    return checksum;
}
