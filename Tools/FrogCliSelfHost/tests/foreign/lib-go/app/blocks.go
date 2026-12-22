package main

/*
#cgo CFLAGS: -I${SRCDIR}/../out
#include "club.h"

static uint64_t live_blocks(void) {
    static club_runtime *runtime;
    if (runtime == NULL) club_runtime_shared(&runtime);
    FrogletMemoryStats stats = { .size = sizeof stats };
    club_memory_collect(runtime, 0);
    club_memory_trim(runtime, 0);
    club_memory_stats(runtime, &stats);
    return stats.live_blocks;
}
*/
import "C"

// liveBlocks is how much the library holds.
func liveBlocks() int64 { return int64(C.live_blocks()) }
