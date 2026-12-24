#include <stdint.h>

/** A place on a map. */
typedef struct { double x, y; } Point;

/** Writes up to `capacity` points of a line. Returns how many. */
int load(Point *out, int capacity);
/** Moves every point. */
void move_all(Point *points, int count, double dx, double dy);
/** How far the last one is from the first. */
double length(const Point *points, int count);
/** Writes the first primes, up to as many as there is room for. */
int primes(int32_t *out, int max);
/** Halves one point: nothing says that there are several. */
void halve(Point *point, int times);

/** How far a point gets in n steps of its own size: one point, and a number. */
double reach(const Point *point, int n);
/** Doubles the `n` values: a count that comes first. */
void scale(int n, double *values);
/** The corners of a square of this side. */
void corners(Point out[4], double side);
/* C could write past it, and nothing says how many there are: left out. */
void every(Point *points, int stride);

/** A path is freed by its library, so it is an object, whatever comes after it. */
typedef struct { int steps; } Path;
Path *path_new(void);
void path_free(Path *path);
int path_walk(Path *path, int count);
