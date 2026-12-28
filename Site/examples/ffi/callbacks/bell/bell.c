#include <stdint.h>
/* Calls `ring` for each hour, during the call. */
void each_hour(int32_t from, int32_t to, void (*ring)(int32_t hour)) {
    for (int32_t h = from; h <= to; h++) ring(h);
}
static void (*kept)(int32_t);
/* Keeps `ring`, to call it later. */
void on_bell(void (*ring)(int32_t hour)) { kept = ring; }
void strike(int32_t hour) { if (kept) kept(hour); }
