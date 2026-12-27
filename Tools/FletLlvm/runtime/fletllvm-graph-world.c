/* The self-hosted driver builds this translation unit only with the audited
 * standalone runtime. Keep the decision beside the actual domain settings:
 * an environment variable need not describe the active world. */
#include "fletllvm-allocator.h"

/* A closed prefix of heap allocations can be released at function exit
 * if this cannot change subsequent admissions. In a closed program without
 * quota or pooling every take makes exactly one request. Otherwise require
 * immediate reclamation of the proven ring in the original program. */
int32_t fletllvm_graph_immediate(int32_t closed) {
    const FrogletWorld *world = froglet_world_now;
    if (world == NULL || world->collecting || world->releasing)
        return 0;
    if (closed && world->quota == 0 && froglet_pool_capacity == 0)
        return 1;
    if (world->gc_adaptive || froglet_gc_threshold_now != 1 || world->roots.count != 0)
        return 0;
#if defined(FROGLET_SMALL_BLOCKS)
    return 1;
#else
    return froglet_pool_capacity == 0;
#endif
}
