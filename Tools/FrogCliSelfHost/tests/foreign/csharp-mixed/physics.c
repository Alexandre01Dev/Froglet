#include "physics.h"

double mean(const double *values, int count) {
    double total = 0;
    for (int k = 0; k < count; k++)
        total += values[k];
    return count == 0 ? 0 : total / count;
}
