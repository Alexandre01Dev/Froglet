/*
 * froglet-rt.c — the translation unit of the Froglet native runtime.
 *
 * Nearly all of the runtime is `static inline` in the header, because it is small, hot, and worth inlining
 * into the generated code: a retain is one increment and should not be a call. What has to live in exactly
 * one place lives here.
 */

#include "froglet-rt.h"

/*
 * The allocation counters. Defined here rather than in the header so the generated unit and the host
 * program share one pair, and compiled only when asked for, so a timing run and a measuring run are
 * different builds — a figure taken with the counters on would partly be a figure of the counters.
 */
#ifdef FROGLET_TRACK_ALLOCATIONS
uint64_t froglet_allocated_bytes = 0;
uint64_t froglet_live_cells = 0;
#endif

/*
 * The runtime's own version, so a generated unit and the runtime it was built against can be told apart
 * later. It also keeps this translation unit from being empty when the counters are compiled out, which ISO
 * C does not allow.
 */
const char *froglet_runtime_version(void) {
    return "froglet-rt 0.1";
}
