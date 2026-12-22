#include "memory.h"
#include <stdio.h>
#ifdef __APPLE__
#include <mach/mach.h>
int64_t resident(void) {
    struct mach_task_basic_info info;
    mach_msg_type_number_t count = MACH_TASK_BASIC_INFO_COUNT;
    return task_info(mach_task_self(), MACH_TASK_BASIC_INFO, (task_info_t)&info, &count) == KERN_SUCCESS ? (int64_t)info.resident_size / 1024 : 0;
}
#else
int64_t resident(void) {
    long size = 0, pages = 0;
    FILE *file = fopen("/proc/self/statm", "r");
    if (file == NULL) return 0;
    if (fscanf(file, "%ld %ld", &size, &pages) != 2) pages = 0;
    fclose(file);
    return (int64_t)pages * 4;
}
#endif
