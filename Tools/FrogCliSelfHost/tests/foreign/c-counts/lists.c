#include "lists.h"
#include <stdlib.h>
#include <string.h>

void vec_add(float *out, const float *a, const float *b, int n) { for (int i = 0; i < n; i++) out[i] = a[i] + b[i]; }
double dot(const double *a, const double *b, int n) { double sum = 0; for (int i = 0; i < n; i++) sum += a[i] * b[i]; return sum; }
void copy_bytes(uint8_t *to, const uint8_t *from, size_t size) { memcpy(to, from, size); }
void copy_text(char *to, const char *text, size_t n) { strncpy(to, text, n); }
int pack(const char *src, char *dst, int srcSize, int dstCapacity) {
    if (srcSize > dstCapacity) return -1;
    memcpy(dst, src, srcSize);
    return srcSize;
}
int encrypt(const unsigned char *in, int inlen, const unsigned char *key, int keylen, unsigned char *out, int out_size) {
    int made = inlen < out_size ? inlen : out_size;
    for (int i = 0; i < made; i++) out[i] = in[i] ^ key[i % keylen];
    return made;
}
int sum_of(int n, const int *values) { int sum = 0; while (n-- > 0) sum += values[n]; return sum; }
void square(int n, double *x) { while (n-- > 0) x[n] *= x[n]; }
int64_t sum_bytes(const int32_t *samples, size_t nbytes) { int64_t sum = 0; for (size_t i = 0; i < nbytes / 4; i++) sum += samples[i]; return sum; }
int text_width(const char *text, int fontSize) { return (int)strlen(text) * fontSize; }
int say(const char *text, int count) { return (int)strlen(text) * count; }
int cache_of(const char *name, size_t capacity) { return name[0] == 'f' ? (int)capacity : 0; }
int find(const char *text, const char *word, int max_len) {
    const char *at = strstr(text, word);
    return at == NULL || at - text > max_len ? -1 : (int)(at - text);
}
int count_letters(const char *text, size_t length) { int n = 0; for (size_t i = 0; i < length; i++) n += text[i] != 0; return n; }
int get_integer(const char *name, int n, int *value) { *value = (int)strlen(name) + n; return n == 0; }
int after(const Frog *frog, int n) { return frog->step * n; }
int join_all(const char **parts, int count) { int n = 0; for (int i = 0; i < count; i++) n += (int)strlen(parts[i]); return n; }
int join(const char *const *words, int count) { return join_all((const char **)words, count); }
int until_null(const char *const *words) { int n = 0; while (words[n] != NULL) n++; return n; }
struct Node { int value; };
Node *node_new(int value) { Node *node = malloc(sizeof *node); node->value = value; return node; }
void node_free(Node *node) { free(node); }
int node_value(const Node *node) { return node->value; }
int node_sum(Node **nodes, int count) { int n = 0; for (int i = 0; i < count; i++) n += nodes[i]->value; return n; }
void node_replace(Node **node, void (*each)(int step, void *user), void *user) {
    each(1, user);
    Node *other = node_new((*node)->value * 10);
    node_free(*node);
    *node = other;
    each(2, user);
}
void double_all(int *values, int count, void (*each)(int value, void *user), void *user) {
    for (int i = 0; i < count; i++) { each(values[i], user); values[i] *= 2; }
}
void fill_all(uint8_t *bytes, size_t count, void (*each)(int at, void *user), void *user) {
    for (size_t i = 0; i < count; i++) { each((int)i, user); bytes[i] = 7; }
}
int squeeze(uint8_t *dest, size_t *dest_length, const uint8_t *source, size_t source_length) {
    size_t room = *dest_length, made = 0;
    for (size_t i = 0; i < source_length && made < room; i++) if (source[i] != 0) dest[made++] = source[i];
    *dest_length = made;
    return 0;
}
static void copy_words(uint8_t *to, const uint8_t *from, int size) {
    while (size >= 8) { memcpy(to, from, 8); to += 8; from += 8; size -= 8; }
    while (size-- > 0) *to++ = *from++;
}
int unpack_all(const uint8_t *source, int source_size, void *output, int maxout) {
    int size = source_size < maxout ? source_size : maxout;
    copy_words(output, source, size);
    return size;
}
int pack_into(const uint8_t *src, uint8_t *dst, int srcSize, int dstCapacity) { return unpack_all(src, srcSize, dst, dstCapacity); }
void minmax(const int *values, int n, int *low, int *high) {
    *low = *high = n > 0 ? values[0] : 0;
    for (int i = 1; i < n; i++) { if (values[i] < *low) *low = values[i]; if (values[i] > *high) *high = values[i]; }
}
#define BATCH 2
static unsigned long check_words(unsigned long crc, const uint8_t *buf, size_t len) {
    while (len >= 3 * BATCH) {
        for (size_t i = 0; i < BATCH; i++) crc += buf[i] + buf[i + BATCH] + buf[i + 2 * BATCH];
        buf += 3 * BATCH;
        len -= 3 * BATCH;
    }
    while (len--) crc += *buf++;
    return crc;
}
unsigned long check_sum(unsigned long crc, const uint8_t *buf, unsigned len) { return check_words(crc, buf, len); }
int board_sum(const uint8_t *cells, int size) {
    int n = size, sum = 0;
    for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) sum += cells[y * n + x];
    return sum;
}
