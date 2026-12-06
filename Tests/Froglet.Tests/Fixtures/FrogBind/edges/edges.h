/* edges — every construct frog bind decides about in a C header, each once: what binds, what a rule changes, what
   is skipped and why. Never compiled into a library: the tests read it, check the binding and compare every file
   frog bind writes with the expected one. */
#ifndef EDGES_H
#define EDGES_H

#include <stdarg.h>
#include <stddef.h>
#include <stdint.h>
#include "edges_config.h"

/* ── macros ── */
#define EDGES_TEXT "tab\there \"quoted\" back\\slash \x41\101 é"
#define EDGES_WITH_NUL "a\0b"
#define EDGES_TRANSIENT ((void (*)(void *))-1)
#define EDGES_NULL ((void *)0)
#define EDGES_HALF 0.5f
#define EDGES_THOUSAND 1E3
#define EDGES_UNSIGNED 4000000000u
#define EDGES_HUGE 18000000000000000000ULL
#define EDGES_NEGATIVE (-7)
#define EDGES_SHIFTED (EDGES_NEGATIVE + (1 << 4))
#define EDGES_LONG 3L
#define EDGES_ALIAS edges_open
#define EDGES_TRUE ((_Bool)1)
#define EDGES_RUNTIME edges_counter
#define EDGES_THIRD (1.0 / 3)
#define EDGES_NAME edges_name
#define EDGES_BROKEN + +
#define EDGES_MAX(a, b) ((a) > (b) ? (a) : (b))
#define EDGES_EMPTY

/* ── enums ── */
enum edges_mode { EDGES_MODE_A = 1, EDGES_MODE_B, EDGES_MODE_C = EDGES_MODE_B + 10 };
typedef enum { EDGES_FLAG_HIGH = 0x80000000u } edges_flags;
typedef enum edges_mode edges_mode;

/* ── records ── */
typedef struct edges_point { int32_t x; int32_t y; } edges_point;
typedef struct edges_sample { uint8_t tag; int16_t level; uint32_t count; float ratio; _Bool on; long wide; } edges_sample;
typedef union edges_number { int32_t i; float f; } edges_number;
typedef struct edges_bits { unsigned low : 3; unsigned high : 5; } edges_bits;
typedef struct edges_line { edges_point from; edges_point to; } edges_line;
typedef struct edges_label { const char *text; } edges_label;
struct edges_unnamed_field { int32_t value; };

/* ── handles ── */
typedef struct edges_db edges_db;
typedef struct edges_ctx edges_ctx;
typedef struct edges_two edges_two;
typedef struct edges_ruled edges_ruled;

int edges_open(const char *path, edges_db **out);
void edges_close(edges_db *db);
edges_db *edges_db_dup(edges_db *db);
edges_db *edges_db_parent(edges_db *db);
edges_db *edges_db_root(edges_db *db);
edges_db *edges_db_new(void);

edges_two *edges_two_get(void);
void edges_two_free(edges_two *two);
void edges_two_destroy(edges_two *two);

edges_ctx *edges_ctx_current(void);
int edges_ctx_fill(edges_ctx **out);

edges_ruled *edges_ruled_make(void);
void edges_ruled_finish(edges_ruled *ruled);
void edges_ruled_release(edges_ruled *ruled);

/* ── strings and buffers ── */
char *edges_db_label(edges_db *db);
char *edges_db_title(edges_db *db);
char *edges_db_name(edges_db *db);
void edges_string_free(char *text);
const unsigned char *edges_db_text(edges_db *db);
unsigned char *edges_db_pixels(edges_db *db);
void *edges_db_userdata(edges_db *db);
void edges_fill(uint8_t *buffer, size_t size);
void edges_bytes(const void *data, size_t size);
void edges_read(char *buffer, int size);
void edges_sum(const double *values, int count, double *total);
int edges_names(char **names);
int edges_points(const edges_point *points, size_t count);

/* ── scalars and records by value ── */
edges_point edges_point_add(edges_point a, edges_point b);
edges_sample edges_sample_get(int8_t a, uint16_t b, int64_t c, uint64_t d, long e, unsigned long f, double g, _Bool h);
edges_number edges_number_get(void);
edges_bits edges_bits_get(void);
edges_line edges_line_get(void);
edges_label edges_label_get(void);
edges_mode edges_mode_next(edges_mode mode);
size_t edges_size(ptrdiff_t difference, intptr_t pointer, uintptr_t address);
int edges_keywords(int fun, int type, int);
void edges_nothing(void);

/* ── what cannot cross ── */
int edges_log(const char *format, ...);
int edges_vlog(const char *format, va_list arguments);
int edges_each(edges_db *db, void (*visit)(int64_t value));
int edges_hook(void (**hook)(void));
int edges_skipped_by_rule(void);
int edges_renamed(int value);

/* ── without a symbol ── */
static inline int edges_twice(int value) { return value * 2; }
static int edges_private(void) { return 7; }

extern int edges_counter;
extern const char *edges_name;
extern const char edges_version[];

#if EDGES_FEATURE
int edges_feature(void);
#endif

#endif
