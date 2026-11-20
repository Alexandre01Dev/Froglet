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
uint64_t froglet_reused_cells = 0;
#endif

/*
 * The cell pool. One set of free lists for the runtime, shared by the generated unit and the host, which is
 * why it is here and not in the header. One thread owns them, as the scheduler's contract already says.
 */
FrogletRecord *froglet_pool[FROGLET_POOL_CLASSES] = { 0 };
int32_t froglet_pool_depth[FROGLET_POOL_CLASSES] = { 0 };

/*
 * Hands every pooled cell back to the system. A host that is shutting a runtime down, or one measuring a
 * footprint, wants the pool empty; a program that is still running does not need to call this.
 */
void froglet_pool_drain(void) {
    for (int32_t class_index = 0; class_index < FROGLET_POOL_CLASSES; class_index++) {
        FrogletRecord *cell = froglet_pool[class_index];
        while (cell != NULL) {
            FrogletRecord *next = cell->header.pool_next;
            free(cell);
            cell = next;
        }
        froglet_pool[class_index] = NULL;
        froglet_pool_depth[class_index] = 0;
    }
}

/*
 * The runtime's own version, so a generated unit and the runtime it was built against can be told apart
 * later. It also keeps this translation unit from being empty when the counters are compiled out, which ISO
 * C does not allow.
 */
const char *froglet_runtime_version(void) {
    return "froglet-rt 0.1";
}
