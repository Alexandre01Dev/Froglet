/* structs, idiomatic: a struct value copied on assignment and on a by-value call, mutated through a pointer
   by its method — exactly C's own semantics for a struct. */
#include "froglet-rt.h"

typedef struct Vec2 {
    int64_t x;
    int64_t y;
} Vec2;

static void vec2_translate(Vec2 *self, int64_t dx, int64_t dy, FrogletStatus *status) {
    self->x = froglet_add_i64(self->x, dx, status);
    self->y = froglet_add_i64(self->y, dy, status);
}

static Vec2 moved(Vec2 value, FrogletStatus *status) {
    vec2_translate(&value, 1, 2, status);
    return value;
}

int64_t hand_written_kernel(int64_t iterations, FrogletStatus *status) {
    Vec2 position = { 0, 0 };
    int64_t checksum = 0;
    for (int64_t index = 0; index < iterations; index++) {
        Vec2 copy = position;
        vec2_translate(&copy, index % 3, 1, status);
        position = moved(copy, status);
        if (position.x > 10000)
            position.x = 0;
        if (position.y > 10000)
            position.y = 0;
        checksum = froglet_add_i64(checksum, froglet_add_i64(position.x, position.y, status), status);
        if (froglet_failed(status))
            return 0;
    }
    return checksum;
}
