/* Two Froglet libraries in one process, each with its own runtime, globals and pool (c-abi.md, "@symbol"). */
#include "one.h"
#include "two.h"

#include <stdio.h>

int main(void) {
    one_runtime *first = NULL;
    two_runtime *second = NULL;
    printf("create: %d %d\n", (int)one_runtime_create(&first), (int)two_runtime_create(&second));
    int64_t a = 0, b = 0;
    one_which(first, &a);
    two_which(second, &b);
    one_which(first, &a);
    two_which(second, &b);
    printf("one %lld, two %lld\n", (long long)a, (long long)b);
    one_status status = one_which((one_runtime *)(void *)second, &a);
    printf("a runtime of the other library: status %d\n", (int)status);
    one_runtime_destroy(first);
    two_runtime_destroy(second);
    return 0;
}
