#include "loops.h"

int same_sum(const int *values, int count) {
    int sum = 0;
    while (count--) sum += *values++;
    return sum;
}
void reversed(const int *values, int *out, int count) {
    for (int i = 0; i < count; i++) out[count - 1 - i] = values[i];
}
uint32_t by_fours(const uint8_t *data, size_t len) {
    uint32_t sum = 0;
    while (len >= 4) {
        sum += (uint32_t)data[0] + data[1] * 2u + data[2] * 3u + data[3] * 4u;
        data += 4;
        len -= 4;
    }
    while (len--) sum += *data++;
    return sum;
}
void to_gray(const uint8_t *rgba, uint8_t *gray, size_t len) {
    size_t k = 0;
    for (size_t i = 0; i + 4 <= len; i += 4) gray[k++] = (uint8_t)((rgba[i] + rgba[i + 1] + rgba[i + 2]) / 3);
}
int rising(const int *values, int count) {
    int found = 0;
    for (int i = 0; i < count; i++)
        if (i + 1 < count && values[i + 1] > values[i]) found++;
    return found;
}
int without(const uint8_t *text, uint8_t *out, int count, int letter) {
    int made = 0;
    for (int i = 0; i < count; i++) {
        if (text[i] == letter) continue;
        if (text[i] == ' ') out[made++] = '_';
        else out[made++] = text[i];
    }
    return made;
}
void swap_pairs(int *values, int count) {
    for (int i = 0; i + 1 < count; i += 2) {
        int kept = values[i];
        values[i] = values[i + 1];
        values[i + 1] = kept;
    }
}
/* A block at a time, and four values with a macro, as zlib and xxHash have them. */
#define FOUR(at) do { sum += (uint32_t)at[0] + at[1] + at[2] + at[3]; at += 4; } while (0)
uint32_t by_blocks(const uint8_t *data, size_t len) {
    uint32_t sum = 1;
    while (len >= 16) {
        int n = 16 / 4;
        len -= 16;
        do {
            FOUR(data);
        } while (--n);
        sum %= 65521;
    }
    while (len >= 4) {
        FOUR(data);
        len -= 4;
    }
    while (len--) sum += *data++;
    return sum;
}
static int two_of(const uint8_t *first, const uint8_t *last) { return *first * 256 + *last; }
int ends_of(const uint8_t *data, size_t len) { return two_of(data, data + len - 1); }

float corners(const float *vertices, int count) {
    float sum = 0;
    for (int i = 0; i < count * 3; i++) sum += vertices[i];
    return sum;
}
double horner(const double *factors, int n, double x) {
    double made = 0;
    for (int i = n; i >= 0; i--) made = made * x + factors[i];
    return made;
}
double waves(const double *parts, int n) {
    double sum = 0;
    for (int i = 0; i < n; i++) sum += parts[i] * parts[n + i];
    return sum;
}
float half_way(const float *pairs, int count) {
    float sum = 0;
    for (int i = 0; i < count; i++) {
        sum += pairs[0] + pairs[1];
        pairs = pairs + 2;
    }
    return sum / 2;
}
int wide_sum(const uint8_t *bytes, int count) {
    const uint32_t *wide = (const uint32_t *)bytes;
    uint32_t sum = 0;
    for (int i = 0; i < count; i++) sum += wide[i];
    return (int)sum;
}

void grid_clear(int *cells, int size) {
    int all = size * size;
    for (int i = 0; i < all; i++) cells[i] = 0;
}
void rows_clear(int *cells, int n) {
    for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++) *cells++ = 0;
}
void both(const float *left, const float *right, float *out, int n) {
    int k = 0;
    for (int i = 0; i < n; i++) {
        out[k++] = left[i];
        out[k++] = right[i];
    }
}
size_t quoted(const uint8_t *src, uint8_t *dst, size_t len) {
    size_t made = 0;
    for (size_t i = 0; i < len; i++) {
        if (src[i] == '"') dst[made++] = '\\';
        dst[made++] = src[i];
    }
    return made;
}
void bits_of(const uint8_t *packed, uint8_t *bits, int count) {
    for (int i = 0; i < count; i++)
        for (int bit = 0; bit < 8; bit++) *bits++ = (packed[i] >> bit) & 1;
}
void sums_of(const int *values, int *sums, int count) {
    sums[0] = 0;
    for (int i = 0; i < count; i++) sums[i + 1] = sums[i] + values[i];
}
void twice(const float *values, float *out, int count) {
    for (int i = 0; i < count; i++) {
        out[i << 1] = values[i];
        out[(i << 1) + 1] = values[i];
    }
}
void sort_of(const int *values, int count, int *seen) {
    for (int i = 0; i < count; i++) seen[values[i]]++;
}
void squeeze(const uint8_t *source, uint8_t *dest, int inputSize) {
    for (int i = 0; i < inputSize; i++) dest[i] = source[i];
}
