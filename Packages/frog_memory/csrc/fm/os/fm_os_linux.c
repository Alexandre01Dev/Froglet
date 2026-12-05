/// @file fm_os_linux.c
/// @brief Linux (except Android for the watcher): PSI `/proc/pressure/memory`, cgroup v2 (`memory.events`,
/// `memory.current`, `memory.high`, `memory.max`), `smaps_rollup`, `setrlimit` and `memory.max` for benchmarks.
#if defined(__linux__)
#ifndef _GNU_SOURCE
#define _GNU_SOURCE
#endif
#include "../fm_internal.h"

#include <errno.h>
#include <fcntl.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/resource.h>
#include <unistd.h>

int fm_read_text(const char *path, char *buf, size_t cap) {
    if (cap == 0) return 0;
    buf[0] = 0;
    int fd = open(path, O_RDONLY | O_CLOEXEC);
    if (fd < 0) return 0;
    size_t n = 0;
    while (n + 1 < cap) {
        ssize_t r = read(fd, buf + n, cap - 1 - n);
        if (r < 0 && errno == EINTR) continue;
        if (r <= 0) break;
        n += (size_t)r;
    }
    close(fd);
    buf[n] = 0;
    return n > 0;
}

static int cg_dir(const char *proc_root, const char *cgroup_root, char *out, size_t cap) {
    char p[512], text[1024], rel[384];
    snprintf(p, sizeof p, "%s/self/cgroup", proc_root);
    if (!fm_read_text(p, text, sizeof text) || !fm_parse_cgroup_path(text, rel, sizeof rel)) return 0;
    int n = snprintf(out, cap, "%s%s", cgroup_root, rel);
    return n > 0 && (size_t)n < cap;
}

int32_t fm_linux_sample(const char *proc_root, const char *cgroup_root, fm_lin_prev *prev,
                        const fm_pressure_config *cfg) {
    char p[640], text[1024], dir[512];
    int32_t some = 0, full = 0;
    snprintf(p, sizeof p, "%s/pressure/memory", proc_root);
    if (fm_read_text(p, text, sizeof text)) fm_parse_psi(text, &some, &full);
    int64_t cur = 0, high = 0, max = 0, dh = 0, dm = 0, doom = 0;
    if (cg_dir(proc_root, cgroup_root, dir, sizeof dir)) {
        /* The cgroup may have its own PSI: the higher of the two counts. */
        int32_t s2 = 0, f2 = 0;
        snprintf(p, sizeof p, "%s/memory.pressure", dir);
        if (fm_read_text(p, text, sizeof text) && fm_parse_psi(text, &s2, &f2)) {
            if (s2 > some) some = s2;
            if (f2 > full) full = f2;
        }
        snprintf(p, sizeof p, "%s/memory.current", dir);
        if (fm_read_text(p, text, sizeof text)) fm_parse_i64_or_max(text, &cur);
        snprintf(p, sizeof p, "%s/memory.high", dir);
        if (fm_read_text(p, text, sizeof text)) fm_parse_i64_or_max(text, &high);
        snprintf(p, sizeof p, "%s/memory.max", dir);
        if (fm_read_text(p, text, sizeof text)) fm_parse_i64_or_max(text, &max);
        int64_t eh, em, eo;
        snprintf(p, sizeof p, "%s/memory.events", dir);
        if (prev && fm_read_text(p, text, sizeof text) && fm_parse_cg_events(text, &eh, &em, &eo)) {
            if (prev->have) {
                dh = eh - prev->high;
                dm = em - prev->max;
                doom = eo - prev->oom;
            }
            prev->have = 1;
            prev->high = eh;
            prev->max = em;
            prev->oom = eo;
        }
    }
    return fm_level_from(cfg, some, full, cur, high, max, dh, dm, doom);
}

int32_t fm_linux_proc_memory(const char *proc_root, fm_process_memory *out) {
    char p[512];
    static char text[8192];
    static fm_mutex mu = FM_MUTEX_INIT;
    fm_process_memory m;
    memset(&m, 0, sizeof m);
    int ok = 0;
    fm_mutex_lock(&mu);
    snprintf(p, sizeof p, "%s/self/smaps_rollup", proc_root);
    if (fm_read_text(p, text, sizeof text)) {
        int64_t pc = 0, pd = 0;
        ok |= fm_parse_kb_field(text, "Rss:", &m.rss);
        fm_parse_kb_field(text, "Pss:", &m.pss);
        fm_parse_kb_field(text, "Private_Clean:", &pc);
        fm_parse_kb_field(text, "Private_Dirty:", &pd);
        m.private_bytes = pc + pd;
    }
    snprintf(p, sizeof p, "%s/self/status", proc_root);
    if (fm_read_text(p, text, sizeof text)) {
        fm_parse_kb_field(text, "VmHWM:", &m.peak_working_set);
        if (!m.rss) ok |= fm_parse_kb_field(text, "VmRSS:", &m.rss);
    }
    fm_mutex_unlock(&mu);
    if (!ok) return FM_E_OS;
    m.size = out->size < sizeof m ? out->size : (uint32_t)sizeof m;
    memcpy(out, &m, m.size);
    return FM_OK;
}

int32_t fm_process_memory_read(fm_process_memory *out) {
    if (!out || out->size < 2u * sizeof(uint32_t)) return FM_E_INVAL;
    return fm_linux_proc_memory("/proc", out);
}

int32_t fm_bench_hard_limit(int64_t bytes, uint32_t flags) {
    if (bytes <= 0 || bytes > FM_BYTES_MAX || (flags & ~FM_BENCH_CGROUP)) return FM_E_INVAL;
    if (flags & FM_BENCH_CGROUP) {
        char dir[512], p[640];
        if (!cg_dir("/proc", "/sys/fs/cgroup", dir, sizeof dir)) return FM_E_OS;
        snprintf(p, sizeof p, "%s/memory.max", dir);
        int fd = open(p, O_WRONLY | O_CLOEXEC);
        if (fd < 0) return FM_E_OS;
        char v[32];
        int n = snprintf(v, sizeof v, "%lld", (long long)bytes);
        ssize_t w = write(fd, v, (size_t)n);
        close(fd);
        return w == n ? FM_OK : FM_E_OS;
    }
    struct rlimit rl;
    rl.rlim_cur = (rlim_t)bytes;
    rl.rlim_max = (rlim_t)bytes;
    return setrlimit(RLIMIT_DATA, &rl) == 0 ? FM_OK : FM_E_OS;
}

#if defined(__ANDROID__)
/* Android: onTrimMemory arrives in the host's code, which calls fm_os_pressure. */
int32_t fm_os_watch_start(fm_gov gov, uint32_t period_ms) {
    (void)period_ms;
    return fm_gov_get(gov) ? FM_E_UNSUPPORTED : FM_E_HANDLE;
}
int32_t fm_os_watch_stop(fm_gov gov) { return fm_gov_get(gov) ? FM_OK : FM_E_HANDLE; }
void fm_watch_stop_locked_gov(fm_g *g) { (void)g; }
#else
typedef struct fm_lin_watch {
    fm_gov gov;
    uint32_t period;
    fm_lin_prev prev;
    int32_t last;
    uint64_t last_fire;
} fm_lin_watch;

/* The governor's settings, copied under its lock (the watcher is stopped before the governor is destroyed). */
static void watch_config(fm_gov gov, fm_pressure_config *out) {
    fm_g *g = &fm_govs[fm_h_gi(gov)];
    fm_mutex_lock(&g->mu);
    *out = g->pcfg;
    fm_mutex_unlock(&g->mu);
}

static void watch_main(fm_thread *self, void *arg) {
    fm_lin_watch *w = (fm_lin_watch *)arg;
    fm_tls_watcher = fm_h_gi(w->gov) + 1u;
    while (!fm_thread_wait(self, w->period)) {
        fm_pressure_config cfg;
        watch_config(w->gov, &cfg);
        int32_t lvl = fm_linux_sample("/proc", "/sys/fs/cgroup", &w->prev, &cfg);
        uint64_t now = fm_now_ms();
        if (lvl > FM_PRESSURE_NONE && (lvl > w->last || now - w->last_fire >= cfg.refire_ms)) {
            fm_os_pressure(w->gov, lvl);
            w->last_fire = now;
        }
        w->last = lvl;
    }
}

static fm_mutex watch_mu = FM_MUTEX_INIT;

int32_t fm_os_watch_start(fm_gov gov, uint32_t period_ms) {
    fm_g *g = fm_gov_get(gov);
    if (!g) return FM_E_HANDLE;
    fm_mutex_lock(&watch_mu);
    if (g->watch) {
        fm_mutex_unlock(&watch_mu);
        return FM_E_STATE;
    }
    fm_lin_watch *w = (fm_lin_watch *)fm_calloc(1, sizeof *w);
    if (!w) {
        fm_mutex_unlock(&watch_mu);
        return FM_E_NOMEM;
    }
    w->gov = gov;
    w->period = period_ms ? period_ms : 1000u;
    fm_linux_sample("/proc", "/sys/fs/cgroup", &w->prev, NULL); /* baseline for the event counters */
    fm_thread *t = fm_thread_start(watch_main, w);
    if (!t) {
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
    void *w = g->watch_state;
    g->watch = NULL;
    g->watch_state = NULL;
    fm_mutex_unlock(&watch_mu);
    if (t) fm_thread_stop(t);
    free(w);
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
#endif

typedef int fm_os_linux_not_empty; /* translation unit never empty (ISO C) */
