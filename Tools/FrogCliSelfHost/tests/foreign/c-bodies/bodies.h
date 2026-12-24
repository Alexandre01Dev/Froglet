/* What frog has to see in the bodies of bodies.c, where the names and the types say nothing or say something else. */
#ifndef BODIES_H
#define BODIES_H
#include <stddef.h>
#include <stdint.h>

/* Texts that C gives and that nobody may free, beside a function that frees texts. */
char *own_greet(const char *name);
void own_free(char *text);
char *own_error(int code);
char *own_place(void);
char *own_ending(const char *path);
char *own_pick(int id);
char *own_name(int id);

/* Texts that C keeps, each in its own way. */
void keep_or(const char *text);
void keep_rest(const char *text);
void keep_found(const char *text);
void keep_through(const char *text);
void keep_field(const char *text);
void keep_old(const char *text, int unused);
void keep_last(const char *text);
void keep_wide(const char *text);
void keep_deep(const char *text, int depth);
void keep_atomic(const double *values, int count);
const char *kept(int at);
double kept_sum(void);
void stir(void);

/* Numbers that are not the length of the list beside them. */
double path_length(const float *points, int count);
double diagonal(const double *m, int n);
int bits_set(const uint8_t *bitmap, int num_bits);
long sum_bytes(const int16_t *samples, size_t size);
double grid_sum(const double *cells, int cell_size, int cells_x, int cells_y);
int second_row(const uint8_t *pixels, int height, int stride_in_bytes);
int pack(const char *src, char *dest, int srcSize, int destSize);
void fib(int n, long *out);

/* What a struct of the body holds is gone with it. */
int text_size(const char *path, int *size);
int squeeze(uint8_t *dest, size_t dest_size, const uint8_t *src, size_t src_size);
uint32_t checksum(const uint8_t *data, size_t size);
/* A state of its own, which functions fill through other names of it, and a block that is made and freed. */
int count_runs(const uint8_t *data, int size);
int count_marks(const uint8_t *data, int size);
long megabytes(void);
/* Not so when what is made stays in a list by one of its fields. */
int keep_linked(const char *text);
const char *linked(void);
typedef struct Style {
    const char *name;
    int size;
} Style;
void set_style(const Style *style);
const char *style_name(void);
void node_add(const char *name);

/* What only a block that C made has. */
void eat_boxed(char *text);
int length_before(const char *text);
#endif
