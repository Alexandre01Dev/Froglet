#include "copies.h"
#include <stdio.h>
#include <string.h>

#define CHECK(test) do { if (!(test)) { fprintf(stderr, "line %d: %s\n", __LINE__, #test); return 1; } } while (0)
int main(void) {
    for (int i = 0; i < 128; ++i) {
        copies_runtime *rt = NULL;
        int64_t n;
        CHECK(!copies_runtime_create(&rt));
        CHECK(!copies_repeatType(rt, &n) && n == 115);
        CHECK(!copies_registerPair(rt, i, &n) && n == 8);
        for (int k = 0; k < i * 2; ++k)
            CHECK(!copies_old(rt, k, &n) && !n);
        CHECK(!copies_old(rt, i * 2, &n) && n == 2 * (i + 2));
        CHECK(!copies_old(rt, i * 2 + 1, &n) && n == 2 * (i - 2));
        if (!i) {
            FrogletMemoryStats before = {.size = sizeof before}, after = {.size = sizeof after};
            for (int j = 0; j < 1025; ++j) {
                CHECK(copies_reject(rt, 256 + j, &n) == COPIES_FAILED);
                CHECK(!strcmp(copies_error_code(rt), "FLET2005"));
                CHECK(copies_incomplete(rt, j % 2, &n) == COPIES_FAILED);
                CHECK(!strcmp(copies_error_code(rt), "Panic"));
                CHECK(!copies_exercise(rt, &n) && n == 261);
                if (!j) CHECK(!copies_memory_stats(rt, &before));
            }
            CHECK(!copies_memory_stats(rt, &after));
            CHECK(after.live_blocks - after.pooled_cells == before.live_blocks - before.pooled_cells);
        }
        if (i == 127) CHECK(!copies_discard(rt));
        copies_runtime_destroy(rt);
    }
    puts("128 lives, old copies revoked, stable block count");
    return 0;
}
