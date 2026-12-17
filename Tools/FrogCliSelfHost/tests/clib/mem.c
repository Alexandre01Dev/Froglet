/* The memory functions of a library: create_with, stats, configure, collect, trim, on_pressure (c-abi.md, "Memory").
 * Only what both frogs must agree on is printed: statuses and what the contract fixes. */
#include "mem.h"

#include <stdio.h>
#include <string.h>

static void pressure(void *context, uint64_t bytes, uint64_t quota) {
    (void)context; (void)bytes; (void)quota;
}

int main(void) {
    mem_runtime *runtime = NULL;
    printf("create_with NULL: status %d\n", (int)mem_runtime_create_with(&runtime, NULL));
    int64_t length = 0;
    printf("fill: status %d, %lld\n", (int)mem_fill(runtime, 1000, &length), (long long)length);
    FrogletMemoryStats stats;
    memset(&stats, 0, sizeof stats);
    stats.size = (uint32_t)sizeof stats;
    printf("stats: status %d, size kept: %s, allocations counted: %s\n", (int)mem_memory_stats(runtime, &stats),
        stats.size == sizeof stats ? "yes" : "no", stats.allocations > 0 ? "yes" : "no");
    printf("stats NULL: status %d\n", (int)mem_memory_stats(runtime, NULL));
    mem_memory_collect(runtime, 0);
    mem_memory_trim(runtime, 0);
    printf("collect and trim: returned\n");
    printf("on_pressure: status %d\n", (int)mem_memory_on_pressure(runtime, pressure, NULL));
    printf("stats of a NULL runtime: status %d\n", (int)mem_memory_stats(NULL, &stats));
    mem_runtime_destroy(runtime);
    return 0;
}
