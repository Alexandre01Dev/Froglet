/* map-int, optimised: every key is below 1024, which a C programmer who read the program would notice, so
   the map becomes two arrays indexed by the key — no hashing and no probing. */
#include "froglet-rt.h"
#include <string.h>

int64_t hand_written_kernel(int64_t iterations, FrogletStatus *status) {
    int64_t counts[1024];
    bool present[1024];
    memset(counts, 0, sizeof counts);
    memset(present, 0, sizeof present);
    int64_t count = 0;
    for (int64_t index = 0; index < iterations; index++) {
        int64_t key = froglet_rem_i64(froglet_mul_i64(index, 7, status), 1024, status);
        if (present[key]) {
            counts[key] = froglet_add_i64(counts[key], 1, status);
        } else {
            present[key] = true;
            counts[key] = 1;
            count++;
        }
        if (froglet_failed(status))
            return 0;
    }
    int64_t checksum = 0;
    for (int64_t key = 0; key < 1024; key++) {
        if (present[key])
            checksum = froglet_add_i64(checksum, froglet_mul_i64(key, counts[key], status), status);
    }
    return froglet_add_i64(checksum, count, status);
}
