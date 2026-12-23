/* The native library of tests/Extern.sh: a function for each type an extern carries, and some that misbehave. */
#include <math.h>
#include <stdint.h>
#include <stdlib.h>
#include <stdio.h>
#include <string.h>

static int32_t freed = 0, open_count = 0;

#ifndef WITHOUT_ADD
int32_t tools_add(int32_t a, int32_t b) { return a + b; }
#endif
int64_t tools_negate(int64_t value) { return -value; }
uint32_t tools_next(uint32_t value) { return value + 1u; }
uint64_t tools_twice(uint64_t value) { return value * 2u; }
uint64_t tools_large(void) { return UINT64_MAX; }
uint8_t tools_not(uint8_t value) { return value ? 0 : 7; }
float tools_tenth(float value) { return value / 10.0f; }
double tools_third(double value) { return value / 3.0; }

char *tools_greet(const char *name) {
    if (name == NULL)
        return NULL;
    char *text = malloc(strlen(name) + 8);
    snprintf(text, strlen(name) + 8, "Hello, %s", name);
    return text;
}
void tools_free(void *text) { free(text); freed++; }
int32_t tools_freed(void) { return freed; }
const char *tools_label(int32_t which) { return which == 0 ? NULL : "caf\xC3\xA9 \xFF"; }

double tools_sum32(const float *values, size_t count) {
    double total = 0.0;
    for (size_t i = 0; i < count; i++)
        total += values[i];
    return total;
}
double tools_sum64(const double *values, size_t count) {
    double total = 0.0;
    for (size_t i = 0; i < count; i++)
        total += values[i];
    return total;
}
void tools_scale(double *values, size_t count) {
    for (size_t i = 0; i < count; i++)
        values[i] *= 2.0;
}
void tools_steps(int32_t *out, int32_t count) {
    for (int32_t i = 0; i < count; i++)
        out[i] = i * -10;
}
void tools_bits(uint32_t *out, int32_t count) {
    for (int32_t i = 0; i < count; i++)
        out[i] = UINT32_MAX - (uint32_t)i;
}
void tools_waves(float *out, int32_t count) {
    for (int32_t i = 0; i < count; i++)
        out[i] = 0.5f * (float)i;
}

void *tools_open(int32_t value) {
    int32_t *box = malloc(sizeof(int32_t));
    *box = value;
    open_count++;
    return box;
}
int32_t tools_read(void *box) { return *(int32_t *)box; }
void tools_close(void *box) { free(box); open_count--; }
int32_t tools_opened(void) { return open_count; }
void *tools_nothing(void) { return NULL; }
