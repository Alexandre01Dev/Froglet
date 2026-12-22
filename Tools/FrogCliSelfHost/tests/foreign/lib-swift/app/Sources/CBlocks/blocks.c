#include "CBlocks.h"
#include <pthread.h>
#include <stddef.h>

// The library's own header says what this is (FrogletMemoryStats).
typedef struct { uint32_t size, allocator; uint64_t bytes, peak_bytes, allocations, live_blocks, others[12]; } Stats;
int32_t club_runtime_shared(void **runtime);
uint64_t club_memory_collect(void *runtime, uint64_t budget_ns);
uint64_t club_memory_trim(void *runtime, uint64_t max_bytes);
int32_t club_memory_stats(const void *runtime, Stats *stats);

int64_t live_blocks(void) {
    static void *runtime;
    if (runtime == NULL) club_runtime_shared(&runtime);
    Stats stats = { .size = sizeof stats };
    club_memory_collect(runtime, 0);
    club_memory_trim(runtime, 0);
    club_memory_stats(runtime, &stats);
    return (int64_t)stats.live_blocks;
}

typedef struct { void (*body)(void *); void *context; } Work;

static void *run(void *given) {
    Work *work = given;
    work->body(work->context);
    return NULL;
}

void on_a_thread(void (*body)(void *), void *context) {
    Work work = { body, context };
    pthread_t thread;
    pthread_create(&thread, NULL, run, &work);
    pthread_join(thread, NULL);
}
