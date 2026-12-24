// Structs that hold their data.
#ifndef CAM_H
#define CAM_H
#include <stdint.h>
typedef struct Picture {
    int width, height;
    uint8_t pixels[1920 * 1080 * 3];
} Picture;
typedef struct Corner {
    float at[2];
} Corner;
typedef struct Shape {
    Corner corners[3];
    int16_t grid[2][3];
    char name[8];
} Shape;

/// The last picture: it stays the camera's.
const Picture *camera_last(void);
/// The sum of the pixels.
int64_t light(const Picture *picture);
/// Every pixel takes the value `by`.
void paint(Picture *picture, int by);
Shape shape_make(int from);
int shape_sum(const Shape *shape);
#endif
