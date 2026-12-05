/// @file fm_os_other.c
/// @brief Platforms without a watcher or process memory reading: everything returns `FM_E_UNSUPPORTED`.
#if !defined(_WIN32) && !defined(__linux__) && !defined(__APPLE__)
#include "../fm_internal.h"

int fm_read_text(const char *path, char *buf, size_t cap) {
    (void)path;
    if (cap) buf[0] = 0;
    return 0;
}
int32_t fm_process_memory_read(fm_process_memory *out) { return out ? FM_E_UNSUPPORTED : FM_E_INVAL; }
int32_t fm_bench_hard_limit(int64_t bytes, uint32_t flags) {
    (void)flags;
    return bytes > 0 ? FM_E_UNSUPPORTED : FM_E_INVAL;
}
int32_t fm_os_watch_start(fm_gov gov, uint32_t period_ms) {
    (void)period_ms;
    return fm_gov_get(gov) ? FM_E_UNSUPPORTED : FM_E_HANDLE;
}
int32_t fm_os_watch_stop(fm_gov gov) { return fm_gov_get(gov) ? FM_OK : FM_E_HANDLE; }
void fm_watch_stop_locked_gov(fm_g *g) { (void)g; }
#endif

typedef int fm_os_other_not_empty; /* translation unit never empty (ISO C) */
