#include "shelf.h"
static const double *curve;
static int points;
static const char *last;
/* Another function has this name in thing.c, where it copies. */
static void keep(const char *text) { last = text; }
void store_curve(const double *values, int count) {
    curve = values;
    points = count;
    keep("nothing");
}
double stored_sum(void) {
    double sum = 0;
    for (int k = 0; k < points; k++)
        sum += curve[k];
    return last == 0 ? -1 : sum;
}
