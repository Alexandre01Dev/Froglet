#ifndef LISTS_H
#define LISTS_H
#include <stddef.h>
#include <stdint.h>

/** out[i] = a[i] + b[i]: three lists and one count. */
void vec_add(float *out, const float *a, const float *b, int n);
double dot(const double *a, const double *b, int n);
void copy_bytes(uint8_t *to, const uint8_t *from, size_t size);
void copy_text(char *to, const char *text, size_t n);
/** Each pointer has its own count, which its name says. */
int pack(const char *src, char *dst, int srcSize, int dstCapacity);
int encrypt(const unsigned char *in, int inlen, const unsigned char *key, int keylen, unsigned char *out, int out_size);
/** A count that comes first, and one that the header writes in the brackets. */
int sum_of(int n, const int *values);
void square(int n, double x[n]);
int64_t sum_bytes(const int32_t *samples, size_t nbytes);

/* A number after a text that does not say its length stays one. */
int text_width(const char *text, int fontSize);
int say(const char *text, int count);
int cache_of(const char *name, size_t capacity);
int find(const char *text, const char *word, int max_len);
int count_letters(const char *text, size_t length);
/** The text, a place, and one value: `n` is no length of either. */
int get_integer(const char *name, int n, int *value);

typedef struct { int step; } Frog;
/** Where the frog is after `n` jumps. */
int after(const Frog *frog, int n);

/** Texts and objects behind pointers. */
int join(const char *const *words, int count);
int join_all(const char **parts, int count);
int until_null(const char *const *words);
typedef struct Node Node;
Node *node_new(int value);
void node_free(Node *node);
int node_value(const Node *node);
int node_sum(Node **nodes, int count);
/** Puts another node there. */
void node_replace(Node **node, void (*each)(int step, void *user), void *user);

/** Tells `each` of every number, then doubles it. */
void double_all(int *values, int count, void (*each)(int value, void *user), void *user);
void fill_all(uint8_t *bytes, size_t count, void (*each)(int at, void *user), void *user);
/** As zlib does: `length` says how much room there is, then how much was written. */
int squeeze(uint8_t *dest, size_t *dest_length, const uint8_t *source, size_t source_length);
/** In steps of eight bytes; the room has no name in common with where it is; and what is written there is said beside it. */
int unpack_all(const uint8_t *source, int source_size, void *output, int maxout);
int pack_into(const uint8_t *src, uint8_t *dst, int srcSize, int dstCapacity);
void minmax(const int *values, int n, int *low, int *high);
/** As zlib's crc32 does: three places at a time, a fixed number of bytes apart. */
unsigned long check_sum(unsigned long crc, const uint8_t *buf, unsigned len);
/** A board of `size` by `size`, so that `size` does not count its cells, under another name in the body either. */
int board_sum(const uint8_t *cells, int size);
#endif
