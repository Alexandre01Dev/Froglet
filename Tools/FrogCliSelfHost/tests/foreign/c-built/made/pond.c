#include "../pond.h"

int64_t pond_area(int64_t side) { return side * side * SCALE; }

const char *pond_name(void) { return "the pond"; }
