/* A host that calls page.flet's library as a browser calls a page's logic, and reads its world's counters. */
#include <stdio.h>
#include <string.h>

#include "page.h"

static page_runtime *runtime;

static FrogletMemoryStats now(void) {
    FrogletMemoryStats stats;
    memset(&stats, 0, sizeof stats);
    stats.size = sizeof stats;
    page_memory_stats(runtime, &stats);
    return stats;
}

/* `calls` calls that each leave `rings` cycles: the collections, the most bytes held after a call, and what is held
 * once the host collected at rest, beside what was held before the first call. */
static void many(const char *name, int64_t calls, int64_t rings, int64_t length) {
    page_memory_collect(runtime, 0);
    FrogletMemoryStats before = now();
    uint64_t most = 0;
    int64_t made = 0;
    for (int64_t i = 0; i < calls; i++) {
        if (page_call(runtime, rings, length, &made) != 0)
            printf("a call failed: %s\n", page_error_message(runtime));
        uint64_t bytes = now().bytes;
        if (bytes > most)
            most = bytes;
    }
    FrogletMemoryStats after = now();
    page_memory_collect(runtime, 0);
    FrogletMemoryStats rested = now();
    printf("%s before=%llu most=%llu rested=%llu collections=%llu freed=%llu\n", name, (unsigned long long)before.bytes,
        (unsigned long long)most, (unsigned long long)rested.bytes,
        (unsigned long long)(after.collections - before.collections),
        (unsigned long long)(rested.cycle_cells_freed - before.cycle_cells_freed));
}

int main(void) {
    if (page_runtime_create(&runtime) != 0)
        return 1;
    many("small", 1000, 3, 2);
    many("small-long", 200000, 1, 2);
    page_keep(runtime, 200000);
    many("large", 10000, 20, 2);
    many("large-long", 200000, 1, 2);
    many("click", 1, 1, 5000);
    FrogletWorldConfig config;
    memset(&config, 0, sizeof config);
    config.size = sizeof config;
    config.quota_bytes = now().bytes + 400000;
    page_memory_configure(runtime, &config);
    many("quota", 10000, 20, 2);
    page_runtime_destroy(runtime);
    return 0;
}
