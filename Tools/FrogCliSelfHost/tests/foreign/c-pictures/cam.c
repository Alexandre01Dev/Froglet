#include "cam.h"

static Picture last = { 1920, 1080, { 9, 8, 7 } };

const Picture *camera_last(void) {
    last.pixels[1920 * 1080 * 3 - 1] = 200;
    return &last;
}

int64_t light(const Picture *picture) {
    int64_t sum = 0;
    for (int k = 0; k < 1920 * 1080 * 3; k++) sum += picture->pixels[k];
    return sum;
}

void paint(Picture *picture, int by) {
    for (int k = 0; k < 1920 * 1080 * 3; k++) picture->pixels[k] = (uint8_t)by;
}

Shape shape_make(int from) {
    Shape shape = { { { { from, from + 0.5f } }, { { from + 1, 0 } }, { { from + 2, 0 } } }, { { 1, 2, 3 }, { 4, 5, 6 } }, "shape" };
    return shape;
}

int shape_sum(const Shape *shape) {
    int sum = 0;
    for (int k = 0; k < 2; k++)
        for (int j = 0; j < 3; j++) sum += shape->grid[k][j];
    return sum + (int)shape->corners[2].at[0];
}
