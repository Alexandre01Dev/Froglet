// What this compiler alone knows: frog reads the other branch, and says so instead of calling with the wrong types.
#ifndef TOLD_H
#define TOLD_H
#if __has_attribute(aligned)
#define LIMB 64
typedef double load_t;
typedef struct Range {
    double low, high, extra;
} Range;
#else
#define LIMB 32
typedef int load_t;
typedef struct Range {
    double low, high;
} Range;
#endif
load_t machine_load(void);
Range machine_range(void);
int plain(void);
#endif
