#include "points.h"
#include <stdlib.h>

int load(Point *out, int capacity) {
    int made = capacity < 5 ? capacity : 5;
    for (int k = 0; k < made; k++) out[k] = (Point){k, 2 * k};
    return made;
}
void move_all(Point *points, int count, double dx, double dy) {
    for (int k = 0; k < count; k++) { points[k].x += dx; points[k].y += dy; }
}
double length(const Point *points, int count) { return count == 0 ? 0 : points[count - 1].x - points[0].x; }
int primes(int32_t *out, int max) {
    int made = 0;
    for (int n = 2; made < max; n++) {
        int k = 0;
        while (k < made && n % out[k] != 0) k++;
        if (k == made) out[made++] = n;
    }
    return made;
}
void halve(Point *point, int times) { while (times-- > 0) { point->x /= 2; point->y /= 2; } }
double reach(const Point *point, int n) { return point->x * n; }
void scale(int n, double *values) { while (n-- > 0) values[n] *= 2; }
void corners(Point out[4], double side) { for (int k = 0; k < 4; k++) out[k] = (Point){ k % 2 * side, k / 2 * side }; }
void every(Point *points, int stride) { points[stride].x = 0; }
Path *path_new(void) { return calloc(1, sizeof(Path)); }
void path_free(Path *path) { free(path); }
int path_walk(Path *path, int count) { return path->steps += count; }
