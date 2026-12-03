/* Measures a Froglet --lib at rest: resident and private memory after creating the runtime, after one call, after a
 * pause, after <lib>_memory_trim and after destroying the runtime. Built by measure.ps1 / measure.sh with:
 *   -I out -DLIBHEADER="<page.h>" -DRT=page_runtime -DCREATE=page_runtime_create -DDESTROY=page_runtime_destroy
 *   -DCALL=page_load -DWORK=200000 -DTRIM=page_memory_trim
 * Prints one line: "<label>=<resident KiB>/<private KiB>" for each step. */
#if !defined(_WIN32)
#define _POSIX_C_SOURCE 200809L
#endif
#include LIBHEADER
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#if defined(_WIN32)
#include <windows.h>
#include <psapi.h>
static void measure(long *resident, long *private_bytes) {
    PROCESS_MEMORY_COUNTERS_EX counters;
    memset(&counters, 0, sizeof counters);
    GetProcessMemoryInfo(GetCurrentProcess(), (PROCESS_MEMORY_COUNTERS *)&counters, sizeof counters);
    *resident = (long)(counters.WorkingSetSize / 1024);
    *private_bytes = (long)(counters.PrivateUsage / 1024);
}
static void pause_ms(unsigned ms) { Sleep(ms); }
#else
#include <time.h>
static long smaps_kib(const char *key) {
    FILE *file = fopen("/proc/self/smaps_rollup", "r");
    char line[256];
    long value = 0;
    size_t length = strlen(key);
    while (file != NULL && fgets(line, sizeof line, file) != NULL)
        if (strncmp(line, key, length) == 0)
            value += atol(line + length);
    if (file != NULL)
        fclose(file);
    return value;
}
static void measure(long *resident, long *private_bytes) {
    *resident = smaps_kib("Rss:");
    *private_bytes = smaps_kib("Private_Dirty:") + smaps_kib("Private_Clean:");
}
static void pause_ms(unsigned ms) {
    struct timespec pause = { (time_t)(ms / 1000u), (long)(ms % 1000u) * 1000000L };
    nanosleep(&pause, NULL);
}
#endif

static void at(const char *label) {
    long resident = 0, private_bytes = 0;
    measure(&resident, &private_bytes);
    printf("%s=%ld/%ld ", label, resident, private_bytes);
}

int main(void) {
    at("start");
    RT *runtime = NULL;
    if (CREATE(&runtime) != 0)
        return 1;
    at("created");
    int64_t out = 0;
    if (CALL(runtime, WORK, &out) != 0)
        return 2;
    at("called");
    pause_ms(300);
    at("rest");
    TRIM(runtime, 0);
    at("trimmed");
    DESTROY(runtime);
    at("destroyed");
    printf("\n");
    return 0;
}
