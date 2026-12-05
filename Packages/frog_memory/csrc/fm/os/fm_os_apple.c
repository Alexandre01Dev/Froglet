/// @file fm_os_apple.c
/// @brief macOS and iOS: memory pressure `dispatch_source` (macOS), `task_info` (phys_footprint).
/// iOS: `didReceiveMemoryWarning` arrives in the host's code, which calls `fm_os_pressure`.
#if defined(__APPLE__)
#include "../fm_internal.h"

#include <TargetConditionals.h>
#include <dispatch/dispatch.h>
#include <mach/mach.h>
#include <stdlib.h>
#include <string.h>

int fm_read_text(const char *path, char *buf, size_t cap) {
    (void)path;
    if (cap) buf[0] = 0;
    return 0;
}

int32_t fm_process_memory_read(fm_process_memory *out) {
    if (!out || out->size < 2u * sizeof(uint32_t)) return FM_E_INVAL;
    task_vm_info_data_t vm;
    mach_msg_type_number_t count = TASK_VM_INFO_COUNT;
    if (task_info(mach_task_self(), TASK_VM_INFO, (task_info_t)&vm, &count) != KERN_SUCCESS) return FM_E_OS;
    fm_process_memory m;
    memset(&m, 0, sizeof m);
    m.footprint = (int64_t)vm.phys_footprint;
    m.rss = (int64_t)vm.resident_size;
    m.peak_working_set = (int64_t)vm.resident_size_peak;
    m.private_bytes = (int64_t)vm.internal;
    m.size = out->size < sizeof m ? out->size : (uint32_t)sizeof m;
    memcpy(out, &m, m.size);
    return FM_OK;
}

int32_t fm_bench_hard_limit(int64_t bytes, uint32_t flags) {
    if (bytes <= 0 || bytes > FM_BYTES_MAX || (flags & ~FM_BENCH_CGROUP)) return FM_E_INVAL;
    return FM_E_UNSUPPORTED; /* RLIMIT_DATA is not enforced by XNU */
}

#if TARGET_OS_OSX
typedef struct fm_mac_watch {
    fm_gov gov;
    dispatch_source_t src;
    dispatch_semaphore_t done;
} fm_mac_watch;

static void on_pressure(void *ctx) {
    fm_mac_watch *w = (fm_mac_watch *)ctx;
    unsigned long d = dispatch_source_get_data(w->src);
    fm_tls_watcher = fm_h_gi(w->gov) + 1u; /* the handler must not cancel its own source and wait for it */
    if (d & DISPATCH_MEMORYPRESSURE_CRITICAL)
        fm_os_pressure(w->gov, FM_PRESSURE_CRITICAL);
    else if (d & DISPATCH_MEMORYPRESSURE_WARN)
        fm_os_pressure(w->gov, FM_PRESSURE_MODERATE);
    fm_tls_watcher = 0;
}

static void on_cancel(void *ctx) { dispatch_semaphore_signal(((fm_mac_watch *)ctx)->done); }

static fm_mutex watch_mu = FM_MUTEX_INIT;

int32_t fm_os_watch_start(fm_gov gov, uint32_t period_ms) {
    (void)period_ms;
    fm_g *g = fm_gov_get(gov);
    if (!g) return FM_E_HANDLE;
    fm_mutex_lock(&watch_mu);
    if (g->watch_state) {
        fm_mutex_unlock(&watch_mu);
        return FM_E_STATE;
    }
    fm_mac_watch *w = (fm_mac_watch *)fm_calloc(1, sizeof *w);
    if (!w) {
        fm_mutex_unlock(&watch_mu);
        return FM_E_NOMEM;
    }
    w->gov = gov;
    w->done = dispatch_semaphore_create(0);
    w->src = dispatch_source_create(DISPATCH_SOURCE_TYPE_MEMORYPRESSURE, 0,
                                    DISPATCH_MEMORYPRESSURE_WARN | DISPATCH_MEMORYPRESSURE_CRITICAL,
                                    dispatch_get_global_queue(QOS_CLASS_UTILITY, 0));
    if (!w->src || !w->done) {
        free(w);
        fm_mutex_unlock(&watch_mu);
        return FM_E_OS;
    }
    dispatch_set_context(w->src, w);
    dispatch_source_set_event_handler_f(w->src, on_pressure);
    dispatch_source_set_cancel_handler_f(w->src, on_cancel);
    dispatch_resume(w->src);
    g->watch_state = w;
    fm_mutex_unlock(&watch_mu);
    return FM_OK;
}

static void stop_watch(fm_g *g) {
    fm_mutex_lock(&watch_mu);
    fm_mac_watch *w = (fm_mac_watch *)g->watch_state;
    g->watch_state = NULL;
    fm_mutex_unlock(&watch_mu);
    if (!w) return;
    dispatch_source_cancel(w->src);
    dispatch_semaphore_wait(w->done, DISPATCH_TIME_FOREVER); /* no handler in flight anymore */
    dispatch_release(w->src);
    dispatch_release(w->done);
    free(w);
}

int32_t fm_os_watch_stop(fm_gov gov) {
    fm_g *g = fm_gov_get(gov);
    if (!g) return FM_E_HANDLE;
    if (fm_tls_watcher == fm_h_gi(gov) + 1u) return FM_E_STATE;
    stop_watch(g);
    return FM_OK;
}

void fm_watch_stop_locked_gov(fm_g *g) { stop_watch(g); }
#else
int32_t fm_os_watch_start(fm_gov gov, uint32_t period_ms) {
    (void)period_ms;
    return fm_gov_get(gov) ? FM_E_UNSUPPORTED : FM_E_HANDLE;
}
int32_t fm_os_watch_stop(fm_gov gov) { return fm_gov_get(gov) ? FM_OK : FM_E_HANDLE; }
void fm_watch_stop_locked_gov(fm_g *g) { (void)g; }
#endif
#endif

typedef int fm_os_apple_not_empty; /* translation unit never empty (ISO C) */
