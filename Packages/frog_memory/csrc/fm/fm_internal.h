/// @file fm_internal.h
/// @brief Internal structures: governor table, nodes, accounts. Nothing here is part of the ABI.
#ifndef FM_INTERNAL_H
#define FM_INTERNAL_H

#include "frog_memory.h"
#include "fm_atomic.h"
#include "fm_platform.h"

#include <stddef.h>
#include <stdlib.h>
#include <stdint.h>

#define FM_MAX_GOVS 16u
#define FM_ACC_CHUNK 256u
#define FM_ACC_CHUNKS 256u
#define FM_MAX_ACCOUNTS (FM_ACC_CHUNK * FM_ACC_CHUNKS - 1u) /* index 0 is never used */
#define FM_MAX_NODES 65535u
#define FM_USAGE_MAX ((int64_t)1 << 62) /* beyond this, an addition is refused (FM_E_OVERFLOW) */
#define FM_I64_MAX INT64_MAX

/* Handle: gen (high 32 bits) | 0 (10 bits) | type (2) | governor (4) | index (16). */
#define FM_K_GOV 1u
#define FM_K_NODE 2u
#define FM_K_ACC 3u

static inline uint64_t fm_mk(uint32_t gen, uint32_t kind, uint32_t gi, uint32_t idx) {
    return ((uint64_t)gen << 32) | ((uint64_t)kind << 20) | ((uint64_t)gi << 16) | (uint64_t)idx;
}
static inline uint32_t fm_h_gen(uint64_t h) { return (uint32_t)(h >> 32); }
static inline uint32_t fm_h_kind(uint64_t h) { return (uint32_t)((h >> 20) & 3u); }
static inline uint32_t fm_h_gi(uint64_t h) { return (uint32_t)((h >> 16) & 15u); }
static inline uint32_t fm_h_idx(uint64_t h) { return (uint32_t)(h & 0xFFFFu); }
static inline int fm_h_wellformed(uint64_t h, uint32_t kind) {
    return fm_h_gen(h) != 0 && fm_h_kind(h) == kind && ((h >> 22) & 0x3FFu) == 0;
}

/* RUNNING: a releaser being called, in place during a pass (release_inline) or by fm_job_run; it does not expire.
 * BEGUN: a job taken by fm_job_begin, until fm_job_end; it expires like a posted job, from its begin. */
enum { FM_JOB_NONE = 0, FM_JOB_POSTED = 1, FM_JOB_RUNNING = 2, FM_JOB_BEGUN = 3 };

#if defined(_MSC_VER) && !defined(__clang__)
#define FM_ALIGN64 __declspec(align(64))
#define FM_TLS __declspec(thread)
#else
#define FM_TLS _Thread_local
#define FM_ALIGN64 __attribute__((aligned(64)))
#endif

/* 1 + index of the governor whose OS watcher is the current thread (0 otherwise). A watcher cannot stop
 * or destroy its governor from within itself: it would join itself. */
extern FM_TLS uint32_t fm_tls_watcher;

/* Size of fm_limits in ABI version 1: a larger structure (newer caller) is accepted. */
#define FM_LIMITS_V1_SIZE 24u
/* Size of the first fm_pressure_config (0.2.0); a larger structure (newer caller) is accepted. */
#define FM_PRESSURE_V1_SIZE 40u

/* Allocation-failure injection (tests and mutants only: builds with FM_FAIL_ALLOC). Every allocation of the
 * library goes through fm_malloc/fm_calloc/fm_realloc. With the hook, fm_fail_alloc_at = N makes the N-th
 * allocation from now fail (1 = the next one), and every one after it too if fm_fail_alloc_sticky is set. */
#if defined(FM_FAIL_ALLOC)
extern int32_t fm_fail_alloc_at;     /* atomic; 0 = off */
extern int32_t fm_fail_alloc_sticky; /* atomic */
extern int64_t fm_fail_alloc_count;  /* atomic: allocations refused so far */
void *fm_malloc(size_t n);
void *fm_calloc(size_t n, size_t size);
void *fm_realloc(void *p, size_t n);
#else
#define fm_malloc malloc
#define fm_calloc calloc
#define fm_realloc realloc
#endif

/// An account. The first cache line is the hot path (atomics); the rest is under the lock.
#if defined(_MSC_VER) && !defined(__clang__)
#pragma warning(push)
#pragma warning(disable : 4324) /* structure padded due to alignment: intended (one cache line) */
#endif
typedef struct FM_ALIGN64 fm_acc {
    int64_t usage;      /* atomic */
    int64_t peak;       /* atomic */
    int64_t trip;       /* atomic: beyond this, wake the governor */
    int64_t allow;      /* atomic: beyond this, try_add refuses */
    int64_t underflows; /* atomic */
    int64_t overflows;  /* atomic */
    int64_t refused;    /* atomic */
    uint32_t gen;       /* atomic; 0 = free */
    uint32_t pad0;
    /* --- cold, under the governor lock --- */
    uint32_t node;
    uint32_t thread;
    uint32_t next_free;
    int32_t cost;
    int32_t vis;
    uint32_t job_state;
    uint32_t pad1;
    fm_node job_node; /* node whose overrun requested the current job */
    fm_release_fn rel;
    void *rel_user;
    fm_probe_fn probe;
    void *probe_user;
    uint64_t ticket;
    uint64_t job_since; /* posted at, then begun at */
    int64_t job_ask;
    int64_t job_before; /* usage when the running job began */
    int64_t released;
    int64_t release_calls;
    int64_t underflows_seen;
    char name[FM_NAME_MAX];
} fm_acc;
#if defined(_MSC_VER) && !defined(__clang__)
#pragma warning(pop)
#endif

typedef struct fm_nd {
    uint32_t gen; /* under the lock; 0 = free */
    uint32_t parent;
    uint32_t depth;
    uint32_t thread;
    uint32_t next_free;
    uint32_t soft_pct;
    uint32_t share_pct;
    uint32_t over_soft;
    uint32_t over_hard;
    uint32_t stopped;
    uint32_t stop_job; /* FM_JOB_* */
    uint32_t victims;  /* stops requested for this hard limit crossing */
    int64_t hard;
    fm_stop_fn stop;
    void *stop_user;
    uint64_t stop_ticket;
    uint64_t stop_since;
    uint64_t hard_since;
    int64_t usage;
    int64_t peak;
    int64_t eff_hard;
    int64_t eff_soft;
    int64_t soft_overs;
    int64_t hard_overs;
    int64_t released;
    int64_t stops;
    int64_t stop_limit;
    fm_node stopped_by; /* node whose hard limit caused this one to be stopped */
    uint32_t caused;    /* victims still marked "stopped" because of this node */
    uint32_t pad2;
    char name[FM_NAME_MAX];
} fm_nd;

typedef struct fm_g {
    fm_mutex mu;
    uint32_t gen;       /* atomic; 0 = free */
    uint32_t dirty;     /* atomic */
    uint32_t governing; /* atomic */
    uint32_t pressure;  /* atomic: requested level, consumed by the pass */
    fm_acc *chunk[FM_ACC_CHUNKS];   /* atomic (read lock-free by the hot path) */
    void *chunk_raw[FM_ACC_CHUNKS];
    uint32_t acc_hw;    /* highest account index used + 1 */
    uint32_t acc_free;  /* head of the free list (0 = empty) */
    fm_nd *nodes;
    uint32_t node_cap;
    uint32_t node_hw;
    uint32_t node_free;
    uint32_t root;
    int64_t budget;
    fm_dispatch_fn dispatch;
    void *dispatch_user;
    fm_wake_fn wake;
    void *wake_user;
    fm_event_fn events;
    void *events_user;
    fm_clock_fn clock;
    void *clock_user;
    uint32_t job_timeout_ms;
    uint32_t stop_grace_ms;
    uint64_t next_ticket;
    struct fm_thread *watch;
    void *watch_state;
    fm_pressure_config pcfg; /* resolved: no 0 left, FM_PRESSURE_OFF for a rule turned off */
    uint32_t tree_epoch;     /* changes whenever a node is created or destroyed (subtree memos) */
} fm_g;

extern fm_g fm_govs[FM_MAX_GOVS];

uint32_t fm_next_gen(void);
fm_g *fm_gov_get(fm_gov h);                      /* lock-free; NULL if invalid */
fm_acc *fm_acc_at(fm_g *g, uint32_t idx);        /* lock-free */
fm_acc *fm_acc_get_locked(fm_g *g, fm_account h);/* lock held; NULL if invalid */
fm_nd *fm_node_get_locked(fm_g *g, fm_node h);   /* lock held; NULL if invalid */
uint64_t fm_clock_now(fm_clock_fn fn, void *user); /* lock-free */
int64_t fm_acc_usage(const fm_acc *a);           /* usage read, clamped to [0, FM_USAGE_MAX] */
static inline void fm_peak_bump(fm_acc *a, int64_t v) {
    int64_t p = fm_ld64_relaxed(&a->peak);
    while (v > p && !fm_cas64(&a->peak, &p, v)) {
    }
}
void fm_wake_gov(uint32_t gi);
void fm_copy_name(char dst[FM_NAME_MAX], const char *src);
static inline fm_gov fm_g_handle(fm_g *g) { return fm_mk(fm_ld32(&g->gen), FM_K_GOV, (uint32_t)(g - fm_govs), 0); }
static inline fm_node fm_nd_handle(fm_g *g, uint32_t i) { return fm_mk(g->nodes[i].gen, FM_K_NODE, (uint32_t)(g - fm_govs), i); }
static inline fm_account fm_acc_handle(fm_g *g, uint32_t i) { return fm_mk(fm_ld32(&fm_acc_at(g, i)->gen), FM_K_ACC, (uint32_t)(g - fm_govs), i); }
/* 1 if node `anc` is `n` or one of its ancestors. Lock held. */
int fm_is_under(const fm_g *g, uint32_t n, uint32_t anc);
/* The same with a memo of node_hw bytes, zeroed for each `anc` (0 unknown, 1 under, 2 not): every node is walked
 * once over all the queries, O(nodes) in all instead of O(depth) each. A null memo falls back to fm_is_under.
 * Valid while the tree does not change (tree_epoch). Lock held. */
int fm_under_memo(const fm_g *g, uint32_t n, uint32_t anc, uint8_t *memo);
/* (a * pct) / 100 without overflow, for a >= 0 and pct <= 100. */
static inline int64_t fm_pct(int64_t a, uint32_t pct) { return (a / 100) * (int64_t)pct + ((a % 100) * (int64_t)pct) / 100; }

/* fm_os_*.c */
void fm_watch_stop_locked_gov(fm_g *g); /* called by fm_gov_destroy */

/* fm_parse.c: pure parsers for Linux text files (tested on all platforms). */
int fm_parse_psi(const char *text, int32_t *some_avg10_x100, int32_t *full_avg10_x100);
int fm_parse_cgroup_path(const char *text, char *out, size_t cap);
int fm_parse_cg_events(const char *text, int64_t *high, int64_t *max, int64_t *oom_kill);
int fm_parse_i64_or_max(const char *text, int64_t *out); /* "max" → -1 */
int fm_parse_kb_field(const char *text, const char *key, int64_t *out_bytes);
/* `cfg`: resolved settings (fm_pressure_resolve), or NULL for the defaults. */
int32_t fm_level_from(const fm_pressure_config *cfg, int32_t some10, int32_t full10, int64_t current, int64_t high,
                      int64_t max, int64_t d_high, int64_t d_max, int64_t d_oom);
/* Checks `in` (NULL = every default) and writes the resolved settings to `out`. FM_OK or FM_E_INVAL. */
int32_t fm_pressure_resolve(const fm_pressure_config *in, fm_pressure_config *out);
int fm_parse_decimal(const char *s, int64_t max, int64_t *out);

/* fm_os_linux.c: one pressure sample, readable with fake roots (tests). */
typedef struct fm_lin_prev {
    int have;
    int64_t high, max, oom;
} fm_lin_prev;
int32_t fm_linux_sample(const char *proc_root, const char *cgroup_root, fm_lin_prev *prev,
                        const fm_pressure_config *cfg);
int32_t fm_linux_proc_memory(const char *proc_root, fm_process_memory *out);
int fm_read_text(const char *path, char *buf, size_t cap);

#endif
