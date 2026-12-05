/* tally — a small C library the frog bind tests bind: an opaque handle opened through an out-parameter and
   closed by one function, arrays with their length, out-parameters, a struct by value, an owned string, an enum,
   defines, a static inline function, a function-like macro, and two constructs frog bind must skip and report. */
#ifndef TALLY_H
#define TALLY_H

#include <stddef.h>
#include <stdint.h>

#define TALLY_VERSION "1.2.0"
#define TALLY_MAX_VALUES 1000
#define TALLY_BIG 5000000000LL
#define TALLY_RATIO 0.25

typedef enum tally_status { TALLY_OK = 0, TALLY_FULL = 1, TALLY_EMPTY = 2, TALLY_MISUSE = 21 } tally_status;

typedef struct tally tally;

typedef struct tally_stats {
    int32_t count;
    int64_t sum;
    double mean;
} tally_stats;

int tally_open(const char *name, tally **out);
void tally_close(tally *t);
int tally_add(tally *t, const int64_t *values, size_t count);
int64_t tally_sum(tally *t);
tally_stats tally_stats_of(tally *t);
int tally_min_max(tally *t, int64_t *min, int64_t *max);
const char *tally_name(tally *t);
char *tally_describe(tally *t);
void tally_string_free(char *text);

static inline int64_t tally_twice(int64_t value) { return value * 2; }
#define TALLY_SQUARE(x) ((x) * (x))

int tally_printf(tally *t, const char *format, ...);
int tally_each(tally *t, void (*visit)(int64_t value));

#endif
