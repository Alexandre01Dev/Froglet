/* An export named like a function of an imported module: the C caller gets the library's own (c-abi.md, "What is
 * exported"), told apart by the value returned. */
#include "clash.h"

#include <stdio.h>

int main(void) {
    clash_runtime *runtime = NULL;
    if (clash_runtime_create(&runtime) != CLASH_OK)
        return 1;
    int64_t value = 0;
    printf("score(21): status %d, %lld\n", (int)clash_score(runtime, 21, &value), (long long)value);
    printf("viaHelper(21): status %d, %lld\n", (int)clash_viaHelper(runtime, 21, &value), (long long)value);
    clash_runtime_destroy(runtime);
    return 0;
}
