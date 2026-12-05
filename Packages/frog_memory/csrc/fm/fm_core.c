/// @file fm_core.c
/// @brief Governor table, handles, nodes, accounts and hot path (`fm_account_add`).
#include "fm_internal.h"

#include <stdlib.h>
#include <string.h>

fm_g fm_govs[FM_MAX_GOVS];
FM_TLS uint32_t fm_tls_watcher;
static fm_mutex fm_table_mu = FM_MUTEX_INIT;
static uint32_t fm_gen_counter; /* atomic */
static int fm_table_ready;      /* under fm_table_mu */

static void fm_table_init_locked(void) {
    if (fm_table_ready) return;
    for (uint32_t i = 0; i < FM_MAX_GOVS; i++) {
        fm_mutex m = FM_MUTEX_INIT;
        fm_govs[i].mu = m;
    }
    fm_table_ready = 1;
}

uint32_t fm_next_gen(void) {
    for (;;) {
        uint32_t g = fm_ld32(&fm_gen_counter);
        uint32_t n = g + 1u;
        if (n == 0) n = 1;
        if (fm_cas32(&fm_gen_counter, g, n)) return n;
    }
}

uint32_t fm_abi_version(void) { return FM_ABI_VERSION; }

const char *fm_status_str(int32_t s) {
    switch (s) {
    case FM_OK: return "ok";
    case FM_PRESSURE: return "ok, governor woken";
    case FM_E_INVAL: return "invalid argument";
    case FM_E_HANDLE: return "invalid or destroyed handle";
    case FM_E_OVERFLOW: return "counter would overflow";
    case FM_E_LIMIT: return "hard limit would be exceeded";
    case FM_E_BUSY: return "governor pass already running";
    case FM_E_NOMEM: return "out of memory";
    case FM_E_FULL: return "table full";
    case FM_E_UNSUPPORTED: return "unsupported on this platform";
    case FM_E_STATE: return "invalid state";
    case FM_E_OS: return "operating system call failed";
    default: return "unknown status";
    }
}

void fm_copy_name(char dst[FM_NAME_MAX], const char *src) {
    size_t n = 0;
    if (src)
        while (n < FM_NAME_MAX - 1 && src[n]) n++;
    if (n) memcpy(dst, src, n);
    memset(dst + n, 0, FM_NAME_MAX - n);
}

fm_g *fm_gov_get(fm_gov h) {
    if (!fm_h_wellformed(h, FM_K_GOV) || fm_h_idx(h) != 0) return NULL;
    fm_g *g = &fm_govs[fm_h_gi(h)];
    return fm_ld32(&g->gen) == fm_h_gen(h) ? g : NULL;
}

fm_acc *fm_acc_at(fm_g *g, uint32_t idx) {
    fm_acc *c = (fm_acc *)fm_ldptr((void **)&g->chunk[idx / FM_ACC_CHUNK]);
    return c ? &c[idx % FM_ACC_CHUNK] : NULL;
}

/* Hot path: no shared write, no lock. */
static inline fm_acc *fm_acc_lookup(fm_account h, uint32_t *gi_out) {
    if (!fm_h_wellformed(h, FM_K_ACC)) return NULL;
    uint32_t idx = fm_h_idx(h);
    if (idx == 0) return NULL;
    uint32_t gi = fm_h_gi(h);
    fm_acc *a = fm_acc_at(&fm_govs[gi], idx);
    if (!a || fm_ld32(&a->gen) != fm_h_gen(h)) return NULL;
    *gi_out = gi;
    return a;
}

fm_acc *fm_acc_get_locked(fm_g *g, fm_account h) {
    if (!fm_h_wellformed(h, FM_K_ACC) || &fm_govs[fm_h_gi(h)] != g) return NULL;
    uint32_t idx = fm_h_idx(h);
    if (idx == 0 || idx >= g->acc_hw) return NULL;
    fm_acc *a = fm_acc_at(g, idx);
    return (a && a->gen == fm_h_gen(h)) ? a : NULL;
}

fm_nd *fm_node_get_locked(fm_g *g, fm_node h) {
    if (!fm_h_wellformed(h, FM_K_NODE) || &fm_govs[fm_h_gi(h)] != g) return NULL;
    uint32_t idx = fm_h_idx(h);
    if (idx == 0 || idx >= g->node_hw) return NULL;
    fm_nd *n = &g->nodes[idx];
    return n->gen == fm_h_gen(h) ? n : NULL;
}

/* Locks the governor of a node or account handle and checks that it is still alive. */
static fm_g *fm_lock_for(uint64_t h, uint32_t kind) {
    if (!fm_h_wellformed(h, kind)) return NULL;
    fm_g *g = &fm_govs[fm_h_gi(h)];
    if (fm_ld32(&g->gen) == 0) return NULL;
    fm_mutex_lock(&g->mu);
    if (g->gen == 0) {
        fm_mutex_unlock(&g->mu);
        return NULL;
    }
    return g;
}

uint64_t fm_clock_now(fm_clock_fn fn, void *user) { return fn ? fn(user) : fm_now_ms(); }

int64_t fm_acc_usage(const fm_acc *a) {
    int64_t u = fm_ld64_relaxed(&a->usage);
    if (u < 0) return 0;
    return u > FM_USAGE_MAX ? FM_USAGE_MAX : u;
}

int fm_is_under(const fm_g *g, uint32_t n, uint32_t anc) {
    for (uint32_t guard = 0; n != 0 && guard <= FM_MAX_NODES; guard++) {
        if (n == anc) return 1;
        n = g->nodes[n].parent;
    }
    return 0;
}

int fm_under_memo(const fm_g *g, uint32_t n, uint32_t anc, uint8_t *memo) {
    if (!memo) return fm_is_under(g, n, anc);
    uint32_t x = n;
    int res = 0;
    for (uint32_t guard = 0; x != 0 && guard <= FM_MAX_NODES; guard++) {
        if (x == anc) {
            res = 1;
            break;
        }
        if (memo[x]) {
            res = memo[x] == 1;
            break;
        }
        x = g->nodes[x].parent;
    }
    /* The path walked, up to where the answer was found, gets the same answer. */
    uint8_t v = res ? 1u : 2u;
    for (uint32_t y = n, guard = 0; y != 0 && y != x && guard <= FM_MAX_NODES; guard++) {
        memo[y] = v;
        y = g->nodes[y].parent;
    }
    if (x == anc && x != 0) memo[x] = 1;
    return res;
}

static int fm_valid_size(int64_t b) { return b >= 0 && b <= FM_BYTES_MAX; }

static int32_t fm_read_limits(const fm_limits *l, uint32_t *soft, int64_t *hard, uint32_t *share) {
    if (!l) {
        *soft = 80;
        *hard = 0;
        *share = 0;
        return FM_OK;
    }
    if (l->size < FM_LIMITS_V1_SIZE) return FM_E_INVAL;
    if (l->soft_pct > 100 || l->share_pct > 100 || l->reserved != 0 || !fm_valid_size(l->hard_bytes))
        return FM_E_INVAL;
    *soft = l->soft_pct ? l->soft_pct : 80;
    *hard = l->hard_bytes;
    *share = l->share_pct;
    return FM_OK;
}

static uint32_t fm_node_alloc(fm_g *g) {
    if (g->node_free) {
        uint32_t i = g->node_free;
        g->node_free = g->nodes[i].next_free;
        return i;
    }
    if (g->node_hw >= FM_MAX_NODES + 1u) return 0;
    if (g->node_hw >= g->node_cap) {
        uint32_t cap = g->node_cap ? g->node_cap * 2u : 16u;
        if (cap > FM_MAX_NODES + 1u) cap = FM_MAX_NODES + 1u;
        fm_nd *n = (fm_nd *)fm_realloc(g->nodes, (size_t)cap * sizeof(fm_nd));
        if (!n) return 0;
        memset(n + g->node_cap, 0, (size_t)(cap - g->node_cap) * sizeof(fm_nd));
        g->nodes = n;
        g->node_cap = cap;
    }
    return g->node_hw++;
}

static void fm_node_init(fm_nd *n, uint32_t parent, uint32_t depth, const char *name, uint32_t thread) {
    memset(n, 0, sizeof *n);
    n->gen = fm_next_gen();
    n->parent = parent;
    n->depth = depth;
    n->thread = thread;
    n->soft_pct = 80;
    fm_copy_name(n->name, name);
}

/* ---------------- Governor ---------------- */

#if defined(FM_FAIL_ALLOC)
/* Allocation-failure injection (FM_FAIL_ALLOC builds: tests and mutants). */
int32_t fm_fail_alloc_at;
int32_t fm_fail_alloc_sticky;
int64_t fm_fail_alloc_count;

static int fm_fail_now(void) {
    for (;;) {
        int32_t at = __atomic_load_n(&fm_fail_alloc_at, __ATOMIC_ACQUIRE);
        if (at <= 0) return 0;
        if (at == 1) {
            if (!__atomic_load_n(&fm_fail_alloc_sticky, __ATOMIC_ACQUIRE) &&
                !__atomic_compare_exchange_n(&fm_fail_alloc_at, &at, 0, 0, __ATOMIC_ACQ_REL, __ATOMIC_ACQUIRE))
                continue;
            __atomic_fetch_add(&fm_fail_alloc_count, 1, __ATOMIC_RELAXED);
            return 1;
        }
        if (__atomic_compare_exchange_n(&fm_fail_alloc_at, &at, at - 1, 0, __ATOMIC_ACQ_REL, __ATOMIC_ACQUIRE))
            return 0;
    }
}
void *fm_malloc(size_t n) { return fm_fail_now() ? NULL : malloc(n); }
void *fm_calloc(size_t n, size_t size) { return fm_fail_now() ? NULL : calloc(n, size); }
void *fm_realloc(void *p, size_t n) { return fm_fail_now() ? NULL : realloc(p, n); }
#endif

int32_t fm_gov_create(int64_t budget_bytes, fm_gov *out) {
    if (!out || !fm_valid_size(budget_bytes)) return FM_E_INVAL;
    *out = 0;
    fm_mutex_lock(&fm_table_mu);
    fm_table_init_locked();
    fm_g *g = NULL;
    for (uint32_t i = 0; i < FM_MAX_GOVS; i++)
        if (fm_ld32(&fm_govs[i].gen) == 0) {
            g = &fm_govs[i];
            break;
        }
    if (!g) {
        fm_mutex_unlock(&fm_table_mu);
        return FM_E_FULL;
    }
    fm_mutex_lock(&g->mu);
    /* The lock, the generation and the atomics read lock-free (chunk pointers, already null) stay in place. */
    memset((char *)g + offsetof(fm_g, chunk_raw), 0, sizeof *g - offsetof(fm_g, chunk_raw));
    fm_st32(&g->dirty, 0);
    fm_st32(&g->governing, 0);
    fm_st32(&g->pressure, 0);
    g->node_hw = 1; /* index 0 reserved */
    uint32_t r = fm_node_alloc(g);
    if (!r) {
        fm_mutex_unlock(&g->mu);
        fm_mutex_unlock(&fm_table_mu);
        return FM_E_NOMEM;
    }
    fm_node_init(&g->nodes[r], 0, 0, "app", 0);
    g->root = r;
    g->budget = budget_bytes;
    g->nodes[r].hard = budget_bytes;
    g->acc_hw = 1;
    g->job_timeout_ms = 5000;
    g->stop_grace_ms = 1000;
    fm_pressure_resolve(NULL, &g->pcfg);
    fm_st32(&g->gen, fm_next_gen());
    *out = fm_g_handle(g);
    fm_mutex_unlock(&g->mu);
    fm_mutex_unlock(&fm_table_mu);
    return FM_OK;
}

int32_t fm_gov_destroy(fm_gov h) {
    fm_g *g0 = fm_gov_get(h);
    if (!g0) return FM_E_HANDLE;
    if (fm_tls_watcher == fm_h_gi(h) + 1u) return FM_E_STATE; /* from its own watcher */
    /* The watcher first, with no lock held: its thread may take the governor's and the table's locks. */
    fm_watch_stop_locked_gov(g0);
    fm_mutex_lock(&fm_table_mu);
    fm_g *g = fm_gov_get(h);
    if (!g) {
        fm_mutex_unlock(&fm_table_mu);
        return FM_E_HANDLE;
    }
    fm_mutex_lock(&g->mu);
    fm_st32(&g->gen, 0);
    for (uint32_t c = 0; c < FM_ACC_CHUNKS; c++) {
        if (g->chunk[c]) {
            for (uint32_t i = 0; i < FM_ACC_CHUNK; i++) fm_st32(&g->chunk[c][i].gen, 0);
        }
        fm_stptr((void **)&g->chunk[c], NULL);
        free(g->chunk_raw[c]);
        g->chunk_raw[c] = NULL;
    }
    free(g->nodes);
    g->nodes = NULL;
    g->node_cap = g->node_hw = 0;
    fm_mutex_unlock(&g->mu);
    fm_mutex_unlock(&fm_table_mu);
    return FM_OK;
}

#define FM_GOV_LOCK(h)                                                                                               \
    fm_g *g = fm_gov_get(h);                                                                                         \
    if (!g) return FM_E_HANDLE;                                                                                      \
    fm_mutex_lock(&g->mu);                                                                                           \
    if (fm_ld32(&g->gen) != fm_h_gen(h)) {                                                                           \
        fm_mutex_unlock(&g->mu);                                                                                     \
        return FM_E_HANDLE;                                                                                          \
    }

int32_t fm_gov_root(fm_gov h, fm_node *out) {
    if (!out) return FM_E_INVAL;
    *out = 0;
    FM_GOV_LOCK(h);
    *out = fm_nd_handle(g, g->root);
    fm_mutex_unlock(&g->mu);
    return FM_OK;
}

int32_t fm_gov_set_budget(fm_gov h, int64_t b) {
    if (!fm_valid_size(b)) return FM_E_INVAL;
    FM_GOV_LOCK(h);
    g->budget = b;
    g->nodes[g->root].hard = b;
    fm_mutex_unlock(&g->mu);
    fm_wake_gov(fm_h_gi(h));
    return FM_OK;
}

int32_t fm_gov_set_dispatcher(fm_gov h, fm_dispatch_fn fn, void *user) {
    FM_GOV_LOCK(h);
    g->dispatch = fn;
    g->dispatch_user = user;
    fm_mutex_unlock(&g->mu);
    return FM_OK;
}

int32_t fm_gov_set_wake(fm_gov h, fm_wake_fn fn, void *user) {
    FM_GOV_LOCK(h);
    g->wake = fn;
    g->wake_user = user;
    fm_mutex_unlock(&g->mu);
    return FM_OK;
}

int32_t fm_gov_set_events(fm_gov h, fm_event_fn fn, void *user) {
    FM_GOV_LOCK(h);
    g->events = fn;
    g->events_user = user;
    fm_mutex_unlock(&g->mu);
    return FM_OK;
}

int32_t fm_gov_set_clock(fm_gov h, fm_clock_fn fn, void *user) {
    FM_GOV_LOCK(h);
    g->clock = fn;
    g->clock_user = user;
    fm_mutex_unlock(&g->mu);
    return FM_OK;
}

int32_t fm_gov_set_timeouts(fm_gov h, uint32_t job_timeout_ms, uint32_t stop_grace_ms) {
    FM_GOV_LOCK(h);
    g->job_timeout_ms = job_timeout_ms;
    g->stop_grace_ms = stop_grace_ms;
    fm_mutex_unlock(&g->mu);
    return FM_OK;
}

int32_t fm_gov_set_pressure(fm_gov h, const fm_pressure_config *config) {
    fm_pressure_config r;
    if (fm_pressure_resolve(config, &r) != FM_OK) return FM_E_INVAL;
    FM_GOV_LOCK(h);
    g->pcfg = r;
    fm_mutex_unlock(&g->mu);
    return FM_OK;
}

int32_t fm_gov_get_pressure(fm_gov h, fm_pressure_config *out) {
    if (!out || out->size < 2u * sizeof(uint32_t)) return FM_E_INVAL;
    uint32_t want = out->size;
    FM_GOV_LOCK(h);
    fm_pressure_config r = g->pcfg;
    fm_mutex_unlock(&g->mu);
    r.size = want < sizeof r ? want : (uint32_t)sizeof r;
    memcpy(out, &r, r.size);
    return FM_OK;
}

/* Wake: at most once between two passes (`dirty` flag). */
void fm_wake_gov(uint32_t gi) {
    fm_g *g = &fm_govs[gi];
    /* Read first: while a wake is pending, the cache line stays shared between threads. */
    if (fm_ld32(&g->dirty) != 0 || fm_xchg32(&g->dirty, 1u) != 0) return;
    fm_mutex_lock(&g->mu);
    fm_wake_fn fn = g->wake;
    void *user = g->wake_user;
    uint32_t gen = g->gen;
    fm_mutex_unlock(&g->mu);
    if (fn && gen) fn(user, fm_mk(gen, FM_K_GOV, gi, 0));
}

int32_t fm_os_pressure(fm_gov h, int32_t level) {
    if (level < FM_PRESSURE_NONE || level > FM_PRESSURE_CRITICAL) return FM_E_INVAL;
    fm_g *g = fm_gov_get(h);
    if (!g) return FM_E_HANDLE;
    if (level == FM_PRESSURE_NONE) return FM_OK;
    for (;;) {
        uint32_t cur = fm_ld32(&g->pressure);
        if (cur >= (uint32_t)level || fm_cas32(&g->pressure, cur, (uint32_t)level)) break;
    }
    fm_mutex_lock(&g->mu);
    int has_wake = g->wake != NULL;
    fm_mutex_unlock(&g->mu);
    if (has_wake) {
        fm_wake_gov(fm_h_gi(h));
        return FM_OK;
    }
    int32_t r = fm_govern(h);
    return r == FM_E_BUSY ? FM_OK : r; /* the running pass or the next one will pick it up */
}

/* ---------------- Nodes ---------------- */

int32_t fm_node_create(fm_node parent, const char *name, const fm_limits *limits, uint32_t thread, fm_node *out) {
    if (!out) return FM_E_INVAL;
    *out = 0;
    uint32_t soft, share;
    int64_t hard;
    int32_t r = fm_read_limits(limits, &soft, &hard, &share);
    if (r != FM_OK) return r;
    fm_g *g = fm_lock_for(parent, FM_K_NODE);
    if (!g) return FM_E_HANDLE;
    fm_nd *p = fm_node_get_locked(g, parent);
    if (!p) {
        fm_mutex_unlock(&g->mu);
        return FM_E_HANDLE;
    }
    uint32_t pidx = fm_h_idx(parent);
    uint32_t depth = p->depth + 1u;
    uint32_t i = fm_node_alloc(g); /* may move g->nodes: p is no longer valid */
    if (!i) {
        fm_mutex_unlock(&g->mu);
        return g->node_hw >= FM_MAX_NODES + 1u ? FM_E_FULL : FM_E_NOMEM;
    }
    fm_node_init(&g->nodes[i], pidx, depth, name, thread);
    g->tree_epoch++;
    g->nodes[i].soft_pct = soft;
    g->nodes[i].hard = hard;
    g->nodes[i].share_pct = share;
    *out = fm_nd_handle(g, i);
    fm_mutex_unlock(&g->mu);
    return FM_OK;
}

static void fm_acc_free_locked(fm_g *g, uint32_t idx) {
    fm_acc *a = fm_acc_at(g, idx);
    if (!a) return;
    fm_st32(&a->gen, 0);
    a->rel = NULL;
    a->probe = NULL;
    a->job_state = FM_JOB_NONE;
    a->next_free = g->acc_free;
    g->acc_free = idx;
}

int32_t fm_node_destroy(fm_node h) {
    fm_g *g = fm_lock_for(h, FM_K_NODE);
    if (!g) return FM_E_HANDLE;
    fm_nd *n = fm_node_get_locked(g, h);
    if (!n) {
        fm_mutex_unlock(&g->mu);
        return FM_E_HANDLE;
    }
    uint32_t idx = fm_h_idx(h);
    if (idx == g->root) {
        fm_mutex_unlock(&g->mu);
        return FM_E_STATE;
    }
    g->tree_epoch++;
    /* Which nodes are in the subtree, before anything is freed (the walk reads the parents). */
    uint8_t *mark = (uint8_t *)fm_calloc(g->node_hw, 1);
    if (mark) {
        for (uint32_t i = 1; i < g->node_hw; i++)
            if (g->nodes[i].gen) fm_under_memo(g, i, idx, mark);
        for (uint32_t i = 1; i < g->acc_hw; i++) {
            fm_acc *a = fm_acc_at(g, i);
            if (a && a->gen && a->node < g->node_hw && mark[a->node] == 1) fm_acc_free_locked(g, i);
        }
        for (uint32_t i = 1; i < g->node_hw; i++)
            if (mark[i] == 1 && g->nodes[i].gen) {
                g->nodes[i].gen = 0;
                g->nodes[i].next_free = g->node_free;
                g->node_free = i;
            }
        free(mark);
    } else {
        /* Out of memory: the accounts, then the nodes one by one, each time a leaf of the subtree. */
        for (uint32_t i = 1; i < g->acc_hw; i++) {
            fm_acc *a = fm_acc_at(g, i);
            if (a && a->gen && fm_is_under(g, a->node, idx)) fm_acc_free_locked(g, i);
        }
        for (;;) {
            uint32_t leaf = 0;
            for (uint32_t i = 1; i < g->node_hw && !leaf; i++) {
                if (!g->nodes[i].gen || !fm_is_under(g, i, idx)) continue;
                int has_child = 0;
                for (uint32_t j = 1; j < g->node_hw; j++)
                    if (g->nodes[j].gen && g->nodes[j].parent == i) { has_child = 1; break; }
                if (!has_child) leaf = i;
            }
            if (!leaf) break;
            g->nodes[leaf].gen = 0;
            g->nodes[leaf].next_free = g->node_free;
            g->node_free = leaf;
        }
    }
    fm_mutex_unlock(&g->mu);
    return FM_OK;
}

int32_t fm_node_set_limits(fm_node h, const fm_limits *limits) {
    uint32_t soft, share;
    int64_t hard;
    if (!limits) return FM_E_INVAL;
    int32_t r = fm_read_limits(limits, &soft, &hard, &share);
    if (r != FM_OK) return r;
    fm_g *g = fm_lock_for(h, FM_K_NODE);
    if (!g) return FM_E_HANDLE;
    fm_nd *n = fm_node_get_locked(g, h);
    if (!n) {
        fm_mutex_unlock(&g->mu);
        return FM_E_HANDLE;
    }
    n->soft_pct = soft;
    n->share_pct = share;
    if (fm_h_idx(h) == g->root) {
        g->budget = hard;
        n->share_pct = 0;
    }
    n->hard = hard;
    fm_mutex_unlock(&g->mu);
    fm_wake_gov(fm_h_gi(h));
    return FM_OK;
}

int32_t fm_node_set_stop(fm_node h, fm_stop_fn fn, void *user) {
    fm_g *g = fm_lock_for(h, FM_K_NODE);
    if (!g) return FM_E_HANDLE;
    fm_nd *n = fm_node_get_locked(g, h);
    if (!n) {
        fm_mutex_unlock(&g->mu);
        return FM_E_HANDLE;
    }
    n->stop = fn;
    n->stop_user = user;
    fm_mutex_unlock(&g->mu);
    return FM_OK;
}

int32_t fm_node_get_stats(fm_node h, fm_node_stats *out) {
    if (!out || out->size < 2u * sizeof(uint32_t)) return FM_E_INVAL;
    fm_g *g = fm_lock_for(h, FM_K_NODE);
    if (!g) return FM_E_HANDLE;
    fm_nd *n = fm_node_get_locked(g, h);
    if (!n) {
        fm_mutex_unlock(&g->mu);
        return FM_E_HANDLE;
    }
    uint32_t idx = fm_h_idx(h);
    fm_node_stats s;
    memset(&s, 0, sizeof s);
    s.size = out->size < sizeof s ? out->size : (uint32_t)sizeof s;
    s.depth = n->depth;
    int64_t sum = 0;
    uint8_t *memo = (uint8_t *)fm_calloc(g->node_hw, 1); /* NULL: the slower walk */
    for (uint32_t i = 1; i < g->acc_hw; i++) {
        fm_acc *a = fm_acc_at(g, i);
        if (!a || !a->gen || !fm_under_memo(g, a->node, idx, memo)) continue;
        if (a->node == idx) s.accounts++;
        int64_t u = fm_acc_usage(a);
        sum = (sum > FM_I64_MAX - u) ? FM_I64_MAX : sum + u;
    }
    free(memo);
    for (uint32_t i = 1; i < g->node_hw; i++)
        if (g->nodes[i].gen && g->nodes[i].parent == idx && i != idx) s.children++;
    s.usage = sum;
    s.peak = n->peak > sum ? n->peak : sum;
    s.hard_limit = n->eff_hard;
    s.soft_limit = n->eff_soft;
    s.soft_overs = n->soft_overs;
    s.hard_overs = n->hard_overs;
    s.released = n->released;
    s.stops = n->stops;
    s.parent = n->parent ? fm_nd_handle(g, n->parent) : 0;
    memcpy(s.name, n->name, FM_NAME_MAX);
    fm_mutex_unlock(&g->mu);
    memcpy(out, &s, s.size);
    return FM_OK;
}

/* ---------------- Accounts ---------------- */

static uint32_t fm_acc_alloc(fm_g *g) {
    if (g->acc_free) {
        uint32_t i = g->acc_free;
        g->acc_free = fm_acc_at(g, i)->next_free;
        return i;
    }
    if (g->acc_hw > FM_MAX_ACCOUNTS) return 0;
    uint32_t i = g->acc_hw;
    uint32_t c = i / FM_ACC_CHUNK;
    if (!g->chunk[c]) {
        void *raw = fm_calloc(1, (size_t)FM_ACC_CHUNK * sizeof(fm_acc) + 64u);
        if (!raw) return 0;
        uintptr_t p = ((uintptr_t)raw + 63u) & ~(uintptr_t)63u;
        g->chunk_raw[c] = raw;
        fm_stptr((void **)&g->chunk[c], (void *)p);
    }
    g->acc_hw++;
    return i;
}

int32_t fm_account_create(fm_node node, const char *name, uint32_t thread, fm_account *out) {
    if (!out) return FM_E_INVAL;
    *out = 0;
    fm_g *g = fm_lock_for(node, FM_K_NODE);
    if (!g) return FM_E_HANDLE;
    if (!fm_node_get_locked(g, node)) {
        fm_mutex_unlock(&g->mu);
        return FM_E_HANDLE;
    }
    uint32_t i = fm_acc_alloc(g);
    if (!i) {
        fm_mutex_unlock(&g->mu);
        return g->acc_hw > FM_MAX_ACCOUNTS ? FM_E_FULL : FM_E_NOMEM;
    }
    fm_acc *a = fm_acc_at(g, i);
    if (!a) { /* impossible: fm_acc_alloc created the chunk */
        fm_mutex_unlock(&g->mu);
        return FM_E_NOMEM;
    }
    /* The slot is free (gen = 0): the hot path does not write it. The atomics are cleanly reset to zero. */
    fm_st64(&a->usage, 0);
    fm_st64(&a->peak, 0);
    fm_st64(&a->trip, FM_I64_MAX);
    fm_st64(&a->allow, FM_I64_MAX);
    fm_st64(&a->underflows, 0);
    fm_st64(&a->overflows, 0);
    fm_st64(&a->refused, 0);
    a->node = fm_h_idx(node);
    a->thread = thread;
    a->next_free = 0;
    a->cost = FM_COST_CHEAP;
    a->vis = FM_HIDDEN;
    a->job_state = FM_JOB_NONE;
    a->job_node = 0;
    a->rel = NULL;
    a->rel_user = NULL;
    a->probe = NULL;
    a->probe_user = NULL;
    a->ticket = 0;
    a->job_since = 0;
    a->job_ask = 0;
    a->released = 0;
    a->release_calls = 0;
    a->underflows_seen = 0;
    fm_copy_name(a->name, name);
    /* Thresholds: the budget may already be tight; the next pass recomputes them, until then wake quickly. */
    if (g->budget > 0) fm_st64(&a->trip, 0);
    fm_st32(&a->gen, fm_next_gen());
    *out = fm_acc_handle(g, i);
    fm_mutex_unlock(&g->mu);
    return FM_OK;
}

int32_t fm_account_destroy(fm_account h) {
    fm_g *g = fm_lock_for(h, FM_K_ACC);
    if (!g) return FM_E_HANDLE;
    if (!fm_acc_get_locked(g, h)) {
        fm_mutex_unlock(&g->mu);
        return FM_E_HANDLE;
    }
    fm_acc_free_locked(g, fm_h_idx(h));
    fm_mutex_unlock(&g->mu);
    return FM_OK;
}

int32_t fm_account_add(fm_account h, int64_t bytes) {
    uint32_t gi;
    fm_acc *a = fm_acc_lookup(h, &gi);
    if (!a) return FM_E_HANDLE;
    if (bytes < 0 || bytes > FM_BYTES_MAX) return FM_E_INVAL;
    int64_t old = fm_add64(&a->usage, bytes);
    int64_t v = (int64_t)((uint64_t)old + (uint64_t)bytes);
    /* Beyond 2^62, or old value wrapped by several concurrent huge additions (< -2^62). */
    if (old > FM_USAGE_MAX - bytes || old < -FM_USAGE_MAX) {
        fm_add64(&a->usage, -bytes);
        fm_add64(&a->overflows, 1);
        return FM_E_OVERFLOW;
    }
    fm_peak_bump(a, v);
    if (v > fm_ld64_relaxed(&a->trip)) {
        fm_wake_gov(gi);
        return FM_PRESSURE;
    }
    return FM_OK;
}

int32_t fm_account_sub(fm_account h, int64_t bytes) {
    uint32_t gi;
    fm_acc *a = fm_acc_lookup(h, &gi);
    if (!a) return FM_E_HANDLE;
    if (bytes < 0 || bytes > FM_BYTES_MAX) return FM_E_INVAL;
    int64_t old = fm_add64(&a->usage, -bytes);
    if (old < bytes) {
        /* More subtractions than additions: count the bug and clamp to 0 without overwriting a concurrent addition. */
        fm_add64(&a->underflows, 1);
        int64_t cur = fm_ld64_relaxed(&a->usage);
        while (cur < 0 && !fm_cas64(&a->usage, &cur, 0)) {
        }
    }
    return FM_OK;
}

int32_t fm_account_try_add(fm_account h, int64_t bytes) {
    uint32_t gi;
    fm_acc *a = fm_acc_lookup(h, &gi);
    if (!a) return FM_E_HANDLE;
    if (bytes < 0 || bytes > FM_BYTES_MAX) return FM_E_INVAL;
    int64_t cur = fm_ld64_relaxed(&a->usage);
    for (;;) {
        int64_t base = cur < 0 ? 0 : cur;
        if (base > FM_USAGE_MAX - bytes) {
            fm_add64(&a->overflows, 1);
            return FM_E_OVERFLOW;
        }
        if (base + bytes > fm_ld64_relaxed(&a->allow)) {
            fm_add64(&a->refused, 1);
            fm_wake_gov(gi);
            return FM_E_LIMIT;
        }
        if (fm_cas64(&a->usage, &cur, base + bytes)) break;
    }
    int64_t v = (cur < 0 ? 0 : cur) + bytes;
    fm_peak_bump(a, v);
    if (v > fm_ld64_relaxed(&a->trip)) {
        fm_wake_gov(gi);
        return FM_PRESSURE;
    }
    return FM_OK;
}

int32_t fm_account_set(fm_account h, int64_t bytes) {
    uint32_t gi;
    fm_acc *a = fm_acc_lookup(h, &gi);
    if (!a) return FM_E_HANDLE;
    if (bytes < 0 || bytes > FM_BYTES_MAX) return FM_E_INVAL;
    fm_st64(&a->usage, bytes);
    fm_peak_bump(a, bytes);
    if (bytes > fm_ld64_relaxed(&a->trip)) {
        fm_wake_gov(gi);
        return FM_PRESSURE;
    }
    return FM_OK;
}

int32_t fm_account_set_probe(fm_account h, fm_probe_fn fn, void *user) {
    fm_g *g = fm_lock_for(h, FM_K_ACC);
    if (!g) return FM_E_HANDLE;
    fm_acc *a = fm_acc_get_locked(g, h);
    if (!a) {
        fm_mutex_unlock(&g->mu);
        return FM_E_HANDLE;
    }
    a->probe = fn;
    a->probe_user = user;
    fm_mutex_unlock(&g->mu);
    return FM_OK;
}

int32_t fm_account_set_releaser(fm_account h, fm_release_fn fn, void *user, int32_t cost, int32_t vis) {
    if (cost != FM_COST_CHEAP && cost != FM_COST_EXPENSIVE) return FM_E_INVAL;
    if (vis != FM_HIDDEN && vis != FM_VISIBLE) return FM_E_INVAL;
    fm_g *g = fm_lock_for(h, FM_K_ACC);
    if (!g) return FM_E_HANDLE;
    fm_acc *a = fm_acc_get_locked(g, h);
    if (!a) {
        fm_mutex_unlock(&g->mu);
        return FM_E_HANDLE;
    }
    a->rel = fn;
    a->rel_user = user;
    a->cost = cost;
    a->vis = vis;
    fm_mutex_unlock(&g->mu);
    return FM_OK;
}

int32_t fm_account_get_stats(fm_account h, fm_account_stats *out) {
    if (!out || out->size < 2u * sizeof(uint32_t)) return FM_E_INVAL;
    fm_g *g = fm_lock_for(h, FM_K_ACC);
    if (!g) return FM_E_HANDLE;
    fm_acc *a = fm_acc_get_locked(g, h);
    if (!a) {
        fm_mutex_unlock(&g->mu);
        return FM_E_HANDLE;
    }
    fm_account_stats s;
    memset(&s, 0, sizeof s);
    s.size = out->size < sizeof s ? out->size : (uint32_t)sizeof s;
    s.thread = a->thread;
    s.usage = fm_acc_usage(a);
    s.peak = fm_ld64_relaxed(&a->peak);
    s.released = a->released;
    s.release_calls = a->release_calls;
    s.underflows = fm_ld64_relaxed(&a->underflows);
    s.overflows = fm_ld64_relaxed(&a->overflows);
    s.refused = fm_ld64_relaxed(&a->refused);
    s.node = fm_nd_handle(g, a->node);
    memcpy(s.name, a->name, FM_NAME_MAX);
    fm_mutex_unlock(&g->mu);
    memcpy(out, &s, s.size);
    return FM_OK;
}
