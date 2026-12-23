#include <stddef.h>
#include <stdint.h>
/* Functions that write through a pointer, whose header does not say how far: each is left out, with the reason. */
void darken(uint8_t *pixels, int width, int height);
void blur(float *image, int width, int height);
void color_name(int color, char *out);
void axpy(double *y, double k, const double *x, int n);
void squares(const int *in, int n, int *out);
int parse(const char *text, int *values, int *count);
void grow(double x[], double by);
void rows_of(int rows, double (*cells)[3]);
size_t read_all(void *to, size_t size, size_t count);
int split(const char *line, char **out, int max);
void node_list(struct Node **out, int count);
void every(double *x __attribute__((counted_by(2 * n))), int n);
void paint(int color, uint8_t *data);

/** A place. What follows it is offered: one value, or a list. */
typedef struct { double x, y; } Point;
void where(Point *at, double *angle);
void shout(char *text);
double trace(const double *m, int rows, int columns);
void matrix(float m[16]);
void load(Point *points, int *sizes, int count);
void mark(int *items, const Point *points, int count);
void spread(Point *points);
