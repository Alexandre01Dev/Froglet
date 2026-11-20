/* optional, idiomatic: an optional Int is a flag and a value returned together by value. */
#include "froglet-rt.h"

typedef struct OptionalInt {
    bool has_value;
    int64_t value;
} OptionalInt;

static OptionalInt lookup(int64_t index) {
    if (index % 3 == 0)
        return (OptionalInt){ false, 0 };
    return (OptionalInt){ true, index % 97 };
}

int64_t hand_written_kernel(int64_t iterations, FrogletStatus *status) {
    int64_t checksum = 0;
    for (int64_t index = 0; index < iterations; index++) {
        OptionalInt found = lookup(index);
        checksum = froglet_add_i64(checksum, found.has_value ? found.value : 5, status);
        if (found.has_value)
            checksum = froglet_add_i64(checksum, 1, status);
        if (froglet_failed(status))
            return 0;
    }
    return checksum;
}
