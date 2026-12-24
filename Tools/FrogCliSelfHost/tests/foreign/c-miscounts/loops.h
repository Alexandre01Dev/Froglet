/* What the loops of loops.c show of the number beside a list: that it is its length, or that it is not. */
#ifndef LOOPS_H
#define LOOPS_H
#include <stddef.h>
#include <stdint.h>

/* It is: a list takes its place. */
int same_sum(const int *values, int count);
void reversed(const int *values, int *out, int count);
uint32_t by_fours(const uint8_t *data, size_t len);
void to_gray(const uint8_t *rgba, uint8_t *gray, size_t len);
int rising(const int *values, int count);
int without(const uint8_t *text, uint8_t *out, int count, int letter);
void swap_pairs(int *values, int count);
uint32_t by_blocks(const uint8_t *data, size_t len);
int ends_of(const uint8_t *data, size_t len);
int index_of(const int *values, int count, int value);
void fill(int *values, int count, int value);
typedef struct Spot { float x, y; } Spot;
float across(const Spot *spots, int count);
float area(const Spot *spots, int count);
void turned(int *values, int count);
void remove_at(int *values, int count, int at);

/* It is not, and C only reads: both are given. */
float corners(const float *vertices, int count);
double horner(const double *factors, int n, double x);
double waves(const double *parts, int n);
float half_way(const float *pairs, int count);
int wide_sum(const uint8_t *bytes, int count);

/* It is not, and C writes: no list says how much room it needs. */
void grid_clear(int *cells, int size);
void rows_clear(int *cells, int n);
void both(const float *left, const float *right, float *out, int n);
size_t quoted(const uint8_t *src, uint8_t *dst, size_t len);
void bits_of(const uint8_t *packed, uint8_t *bits, int count);
void sums_of(const int *values, int *sums, int count);
void twice(const float *values, float *out, int count);
void sort_of(const int *values, int count, int *seen);
void squeeze(const uint8_t *source, uint8_t *dest, int inputSize);
void upper(const uint8_t *src, uint8_t *dst, size_t len);
void frame(uint8_t *out, const uint8_t *data, size_t len);
void concat(const float *left, const float *right, float *out, int n);
void insert_first(int *values, int count, int value);
void insert_at(int *values, int count, int at, int value);
int hex_two(const uint8_t *data, uint8_t *out, size_t len);
void gain(float *samples, int count, int channels, float by);
void louder(float *samples, int count, int channels, float by);
#endif
