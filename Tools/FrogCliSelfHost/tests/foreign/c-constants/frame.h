// Constants, types and structs that a compiler reads by C's own rules.
#ifndef FRAME_H
#define FRAME_H
#include <stdint.h>
// A macro is its text: FRAME is 16 + 4 * 2.
#define HEADER 16 + 4
#define FRAME HEADER * 2
#define TWICE(x) ((x) * 2)
#define WIDTH TWICE(HEADER)
// Unsigned: -1 is 4294967295.
#define IS_BELOW (-1 < 0u)
#define ALL_BITS (-1 / 1u)
#define STEP 0.1f
#define HALF (-(.5f))
#define NAMED "frame " NAME_END
#define NAME_END "one"
#define SMALLEST (-9 >> 1)

// The conditions of `#if` are computed in 64 bits.
#if 0xFFFFFFFF + 1 == 4294967296 && -1 < 0
#define WIDE_IF 1
#else
#define WIDE_IF 0
#endif
#if 1 || 1 / 0
#define SHORT_IF 1
#else
#define SHORT_IF 0
#endif
#if defined(__SIZEOF_INT128__)
#define LIMB_BITS 64
typedef double load_t;
typedef struct Range {
    double low, high, extra;
} Range;
#else
#define LIMB_BITS 32
typedef int load_t;
typedef struct Range {
    double low, high;
} Range;
#endif
#if __has_builtin(__builtin_popcountll)
enum { LANES = 8 };
#else
enum { LANES = 1 };
#endif

int frame(void);
int width(void);
int is_below(void);
int64_t all_bits(void);
double step(void);
int smallest(void);
load_t machine_load(void);
Range machine_range(void);
int conditions(void);
#endif
