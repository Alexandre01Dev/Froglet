/* strings, idiomatic: the label is formatted with snprintf into a buffer on the stack, and nothing is
   allocated — what C does with a string it reads once and drops. */
#include "froglet-rt.h"
#include <stdio.h>
#include <string.h>

int64_t hand_written_kernel(int64_t iterations, FrogletStatus *status) {
    int64_t checksum = 0;
    for (int64_t index = 0; index < iterations; index++) {
        char label[32];
        int length = snprintf(label, sizeof label, "frog%lld:%lld",
            (long long)(index % 1000), (long long)(index % 7));
        checksum = froglet_add_i64(checksum, length, status);
        if (memchr(label, '7', (size_t)length) != NULL)
            checksum = froglet_add_i64(checksum, 1, status);
        if (froglet_failed(status))
            return 0;
    }
    return checksum;
}
