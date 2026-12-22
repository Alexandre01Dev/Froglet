/* Two Froglet libraries that both hold Rust: neither knows of the other. */
#include "lake.h"
#include "sea.h"

#include <stdio.h>

int main(void) {
    sea_runtime *sea = NULL;
    lake_runtime *lake = NULL;
    double height = 0;
    int64_t words = 0, away = 0, boats = 0;
    printf("started: %d %d\n", (int)sea_runtime_create(&sea), (int)lake_runtime_create(&lake));
    printf("tide: %d %g\n", (int)sea_tide(sea, 0, &height), height);
    printf("words: %d %lld\n", (int)sea_wordsOf(sea, "one two  three", 14, &words), (long long)words);
    printf("distance: %d %lld\n", (int)sea_distance(sea, 3, 10, &away), (long long)away);
    printf("boats: %d %lld\n", (int)lake_boats(lake, "Kim Lou", 7, &boats), (long long)boats);
    lake_runtime_destroy(lake);
    printf("after the lake: %d %lld\n", (int)sea_wordsOf(sea, "one", 3, &words), (long long)words);
    sea_runtime_destroy(sea);
    return 0;
}
