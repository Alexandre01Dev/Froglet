/* exceptions, idiomatic: C has no exceptions, so the failure is an error code the caller tests — the shape a
   C programmer gives this program. */
#include "froglet-rt.h"
#include <string.h>

static int64_t check(int64_t value, const char **error, FrogletStatus *status) {
    if (value % 50 == 0) {
        *error = "BAD_VALUE";
        return 0;
    }
    return froglet_mul_i64(value, 2, status);
}

int64_t hand_written_kernel(int64_t iterations, FrogletStatus *status) {
    int64_t checksum = 0;
    for (int64_t index = 0; index < iterations; index++) {
        const char *error = NULL;
        int64_t value = check(index % 1000, &error, status);
        if (error != NULL) {
            if (strcmp(error, "BAD_VALUE") == 0)
                checksum = froglet_add_i64(checksum, 9, status);
        } else {
            checksum = froglet_add_i64(checksum, value, status);
        }
        if (froglet_failed(status))
            return 0;
    }
    return checksum;
}
