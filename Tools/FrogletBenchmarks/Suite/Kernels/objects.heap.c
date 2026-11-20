/* objects, runtime-shaped: every Vector is a heap object, allocated by its constructor and freed after its
   last use, as two class instances per iteration are in Froglet and in C#. */
#include "froglet-rt.h"

static void *(*volatile heap_allocate)(size_t) = malloc;
static void (*volatile heap_free)(void *) = free;

typedef struct Vector {
    int64_t x;
    int64_t y;
} Vector;

static Vector *vector_new(int64_t x, int64_t y) {
    Vector *self = (Vector *)heap_allocate(sizeof(Vector));
    self->x = x;
    self->y = y;
    return self;
}

static int64_t vector_dot(const Vector *self, const Vector *other, FrogletStatus *status) {
    return froglet_add_i64(
        froglet_mul_i64(self->x, other->x, status),
        froglet_mul_i64(self->y, other->y, status),
        status);
}

int64_t hand_written_kernel(int64_t iterations, FrogletStatus *status) {
    int64_t checksum = 0;
    for (int64_t index = 0; index < iterations; index++) {
        Vector *a = vector_new(index % 97, index % 13);
        Vector *b = vector_new(index % 7, 3);
        checksum = froglet_add_i64(checksum, vector_dot(a, b, status), status);
        heap_free(a);
        heap_free(b);
        if (froglet_failed(status))
            return 0;
    }
    return checksum;
}
