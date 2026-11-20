/* control, idiomatic: for loops with continue and break, a switch for the literal match, and the ternary
   operator for the if-expression. */
#include "froglet-rt.h"

int64_t hand_written_kernel(int64_t iterations, FrogletStatus *status) {
    int64_t checksum = 0;
    for (int64_t i = 0; i < iterations; i++) {
        if (i % 11 == 0)
            continue;
        int64_t bucket;
        switch (i % 4) {
        case 0: bucket = 3; break;
        case 1: bucket = 5; break;
        case 2: bucket = 7; break;
        default: bucket = 11; break;
        }
        checksum = froglet_add_i64(checksum, i % 2 == 0 ? bucket : froglet_sub_i64(0, bucket, status), status);
        for (int64_t j = 0; j < 10; j += 3) {
            if (j > 6)
                break;
            checksum = froglet_add_i64(checksum, j, status);
        }
        if (froglet_failed(status))
            return 0;
    }
    return checksum;
}
