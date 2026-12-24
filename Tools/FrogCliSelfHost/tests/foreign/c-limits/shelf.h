#ifndef SHELF_H
#define SHELF_H
#include <stdint.h>
/** The part of the program that only thing.c knows. */
void store_curve(const double *values, int count);
double stored_sum(void);
#endif
