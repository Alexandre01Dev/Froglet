/* objects, idiomatic: the same two Vectors as structs on the stack, which is how C writes a value it does
   not keep. */
#include "froglet-rt.h"

typedef struct Vector {
    int64_t x;
    int64_t y;
} Vector;

static int64_t vector_dot(Vector self, Vector other, FrogletStatus *status) {
    return froglet_add_i64(
        froglet_mul_i64(self.x, other.x, status),
        froglet_mul_i64(self.y, other.y, status),
        status);
}

int64_t hand_written_kernel(int64_t iterations, FrogletStatus *status) {
    int64_t checksum = 0;
    for (int64_t index = 0; index < iterations; index++) {
        Vector a = { index % 97, index % 13 };
        Vector b = { index % 7, 3 };
        checksum = froglet_add_i64(checksum, vector_dot(a, b, status), status);
        if (froglet_failed(status))
            return 0;
    }
    return checksum;
}
