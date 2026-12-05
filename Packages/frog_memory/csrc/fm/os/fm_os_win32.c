/// @file fm_os_win32.c
/// @brief Windows: `CreateMemoryResourceNotification`, `GetProcessMemoryInfo`, Job Object for benchmarks.
#if defined(_WIN32)
#ifndef PSAPI_VERSION
#define PSAPI_VERSION 2 /* K32GetProcessMemoryInfo, in kernel32: no psapi.lib */
#endif
#include "../fm_internal.h"

#include <psapi.h>
#include <stdlib.h>
#include <string.h>

int fm_read_text(const char *path, char *buf, size_t cap) {
    (void)path;
    if (cap) buf[0] = 0;
    return 0;
}

int32_t fm_process_memory_read(fm_process_memory *out) {
    if (!out || out->size < 2u * sizeof(uint32_t)) return FM_E_INVAL;
    PROCESS_MEMORY_COUNTERS_EX pmc;
    memset(&pmc, 0, sizeof pmc);
    pmc.cb = sizeof pmc;
    if (!GetProcessMemoryInfo(GetCurrentProcess(), (PROCESS_MEMORY_COUNTERS *)&pmc, sizeof pmc)) return FM_E_OS;
    fm_process_memory m;
    memset(&m, 0, sizeof m);
    m.private_bytes = (int64_t)pmc.PrivateUsage;
    m.working_set = (int64_t)pmc.WorkingSetSize;
    m.peak_working_set = (int64_t)pmc.PeakWorkingSetSize;
    m.size = out->size < sizeof m ? out->size : (uint32_t)sizeof m;
    memcpy(out, &m, m.size);
    return FM_OK;
}

int32_t fm_bench_hard_limit(int64_t bytes, uint32_t flags) {
    if (bytes <= 0 || bytes > FM_BYTES_MAX || (flags & ~FM_BENCH_CGROUP)) return FM_E_INVAL;
    if (flags & FM_BENCH_CGROUP) return FM_E_UNSUPPORTED;
    HANDLE job = CreateJobObjectW(NULL, NULL);
    if (!job) return FM_E_OS;
    JOBOBJECT_EXTENDED_LIMIT_INFORMATION li;
    memset(&li, 0, sizeof li);
    li.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_PROCESS_MEMORY;
    li.ProcessMemoryLimit = (SIZE_T)bytes;
    if (!SetInformationJobObject(job, JobObjectExtendedLimitInformation, &li, sizeof li) ||
        !AssignProcessToJobObject(job, GetCurrentProcess())) {
        CloseHandle(job);
        return FM_E_OS;
    }
    /* The handle stays open until the process ends: closing the job does not lift the limit, but we keep it. */
    return FM_OK;
}

typedef struct fm_win_watch {
    fm_gov gov;
    HANDLE low;
} fm_win_watch;

/* Delay before the notification is read again: the governor's refire_ms, read under its lock. */
static uint32_t watch_refire_ms(fm_gov gov) {
    fm_g *g = &fm_govs[fm_h_gi(gov)];
    fm_mutex_lock(&g->mu);
    uint32_t ms = g->pcfg.refire_ms;
    fm_mutex_unlock(&g->mu);
    return ms;
}

static void watch_main(fm_thread *self, void *arg) {
    fm_win_watch *w = (fm_win_watch *)arg;
    fm_tls_watcher = fm_h_gi(w->gov) + 1u;
    HANDLE hs[2];
    hs[0] = (HANDLE)fm_thread_stop_handle(self);
    hs[1] = w->low;
    for (;;) {
        DWORD r = WaitForMultipleObjects(2, hs, FALSE, INFINITE);
        if (r != WAIT_OBJECT_0 + 1) break; /* stop or error */
        fm_os_pressure(w->gov, FM_PRESSURE_MODERATE);
        /* The notification stays signaled as long as memory is low: wait before reading it again. */
        if (fm_thread_wait(self, watch_refire_ms(w->gov))) break;
    }
}

static fm_mutex watch_mu = FM_MUTEX_INIT;

int32_t fm_os_watch_start(fm_gov gov, uint32_t period_ms) {
    (void)period_ms;
    fm_g *g = fm_gov_get(gov);
    if (!g) return FM_E_HANDLE;
    fm_mutex_lock(&watch_mu);
    if (g->watch) {
        fm_mutex_unlock(&watch_mu);
        return FM_E_STATE;
    }
    fm_win_watch *w = (fm_win_watch *)fm_calloc(1, sizeof *w);
    if (!w) {
        fm_mutex_unlock(&watch_mu);
        return FM_E_NOMEM;
    }
    w->gov = gov;
    w->low = CreateMemoryResourceNotification(LowMemoryResourceNotification);
    fm_thread *t = w->low ? fm_thread_start(watch_main, w) : NULL;
    if (!t) {
        if (w->low) CloseHandle(w->low);
        free(w);
        fm_mutex_unlock(&watch_mu);
        return FM_E_OS;
    }
    g->watch = t;
    g->watch_state = w;
    fm_mutex_unlock(&watch_mu);
    return FM_OK;
}

static void stop_watch(fm_g *g) {
    fm_mutex_lock(&watch_mu);
    fm_thread *t = g->watch;
    fm_win_watch *w = (fm_win_watch *)g->watch_state;
    g->watch = NULL;
    g->watch_state = NULL;
    fm_mutex_unlock(&watch_mu);
    if (t) fm_thread_stop(t);
    if (w) {
        CloseHandle(w->low);
        free(w);
    }
}

int32_t fm_os_watch_stop(fm_gov gov) {
    fm_g *g = fm_gov_get(gov);
    if (!g) return FM_E_HANDLE;
    if (fm_tls_watcher == fm_h_gi(gov) + 1u) return FM_E_STATE; /* the watcher does not join itself */
    stop_watch(g);
    return FM_OK;
}

void fm_watch_stop_locked_gov(fm_g *g) { stop_watch(g); }
#endif

typedef int fm_os_win32_not_empty; /* translation unit never empty (ISO C) */
