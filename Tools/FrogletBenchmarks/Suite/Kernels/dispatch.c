/* dispatch, idiomatic: an interface is a table of function pointers; each shape is a heap object whose
   first member points at its class's table, and every call goes through it. */
#include "froglet-rt.h"

typedef struct Shape Shape;

typedef struct ShapeClass {
    int64_t (*area)(const Shape *self, FrogletStatus *status);
} ShapeClass;

struct Shape {
    const ShapeClass *klass;
    int64_t first;
    int64_t second;
};

static int64_t square_area(const Shape *self, FrogletStatus *status) {
    return froglet_mul_i64(self->first, self->first, status);
}

static int64_t rect_area(const Shape *self, FrogletStatus *status) {
    return froglet_mul_i64(self->first, self->second, status);
}

static const ShapeClass square_class = { square_area };
static const ShapeClass rect_class = { rect_area };

int64_t hand_written_kernel(int64_t iterations, FrogletStatus *status) {
    Shape *shapes[64];
    for (int64_t index = 0; index < 64; index++) {
        Shape *shape = (Shape *)malloc(sizeof(Shape));
        if (index % 2 == 0) {
            *shape = (Shape){ &square_class, index % 13, 0 };
        } else {
            *shape = (Shape){ &rect_class, index % 7, index % 11 };
        }
        shapes[index] = shape;
    }
    int64_t checksum = 0;
    int64_t passes = iterations / 64;
    for (int64_t pass = 0; pass < passes; pass++) {
        for (int64_t index = 0; index < 64; index++)
            checksum = froglet_add_i64(checksum, shapes[index]->klass->area(shapes[index], status), status);
        if (froglet_failed(status))
            break;
    }
    for (int64_t index = 0; index < 64; index++)
        free(shapes[index]);
    return froglet_failed(status) ? 0 : checksum;
}
