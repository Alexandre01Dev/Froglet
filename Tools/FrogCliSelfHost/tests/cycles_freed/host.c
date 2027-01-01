#include "library.h"
#include <stdio.h>
#include <sys/resource.h>

int main(void) {
    library_runtime *runtime;
    int64_t total = 0;
    if (library_runtime_create(&runtime) != LIBRARY_OK || library_spin(runtime, &total) != LIBRARY_OK) return 1;
    struct rusage used;
    getrusage(RUSAGE_SELF, &used);
#ifdef __APPLE__
    used.ru_maxrss /= 1024;
#endif
    printf("total %lld, peak %ld KB\n", (long long)total, used.ru_maxrss);
    library_runtime_destroy(runtime);
    return 0;
}
