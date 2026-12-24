#include "loops.h"
#include <ctype.h>
#include <stdio.h>
#include <string.h>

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
/* `value` is what is looked for, not how many `values` there are. */
int index_of(const int *values, int count, int value) {
    for (int i = 0; i < count; i++)
        if (values[i] == value) return i;
    return -1;
}
void fill(int *values, int count, int value) {
    for (int i = 0; i < count; i++) values[i] = value;
}
float across(const Spot *spots, int count) {
    float sum = 0;
    for (const Spot *spot = spots; spot < &spots[count]; spot++) sum += spot->x;
    return sum;
}
float area(const Spot *spots, int count) {
    float sum = 0;
    for (int i = 0, last = count - 1; i < count; last = i++) sum += spots[last].x * spots[i].y - spots[i].x * spots[last].y;
    return sum / 2;
}
void turned(int *values, int count) {
    for (int i = 0; i < count / 2; i++) {
        int kept = values[i];
        values[i] = values[count - 1 - i];
        values[count - 1 - i] = kept;
    }
}
void remove_at(int *values, int count, int at) {
    memmove(values + at, values + at + 1, (count - at - 1) * sizeof(int));
    values[count - 1] = 0;
}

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
void upper(const uint8_t *src, uint8_t *dst, size_t len) {
    size_t i;
    for (i = 0; i < len; i++) dst[i] = (uint8_t)toupper(src[i]);
    dst[i] = 0;
}
void frame(uint8_t *out, const uint8_t *data, size_t len) {
    out[0] = 0x7e;
    memcpy(out + 1, data, len);
}
void concat(const float *left, const float *right, float *out, int n) {
    memcpy(out, left, n * sizeof(float));
    memcpy(out + n, right, n * sizeof(float));
}
void insert_first(int *values, int count, int value) {
    for (int i = count; i > 0; i--) values[i] = values[i - 1];
    values[0] = value;
}
void insert_at(int *values, int count, int at, int value) {
    memmove(values + at + 1, values + at, (count - at) * sizeof(int));
    values[at] = value;
}
int hex_two(const uint8_t *data, uint8_t *out, size_t len) {
    int made = 0;
    for (size_t i = 0; i < len; i++) made += snprintf((char *)out + made, 3, "%02x", data[i]);
    return made;
}
void gain(float *samples, int count, int channels, float by) {
    count *= channels;
    for (int i = 0; i < count; i++) samples[i] *= by;
}
void louder(float *samples, int count, int channels, float by) {
    int total = count;
    total *= channels;
    for (int i = 0; i < total; i++) samples[i] *= by;
}
