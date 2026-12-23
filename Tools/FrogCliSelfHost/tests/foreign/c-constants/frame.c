#include "frame.h"

int frame(void) { return FRAME; }
int width(void) { return WIDTH; }
int is_below(void) { return IS_BELOW; }
int64_t all_bits(void) { return ALL_BITS; }
double step(void) { return STEP; }
int smallest(void) { return SMALLEST; }
load_t machine_load(void) { return 0.75; }
Range machine_range(void) { return (Range){ 1, 2, 3 }; }
int conditions(void) { return WIDE_IF * 1000 + SHORT_IF * 100 + LANES + LIMB_BITS; }
