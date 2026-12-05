/// @file fm_govern.c
/// @brief The governor pass (`fm_govern`) and the execution of posted jobs (`fm_job_run`).
///
/// A pass, under the governor lock except during calls to the host:
///  1. dropping of posted jobs that are too old;
///  2. probes (`usage()`), called with no lock held;
///  3. per-node sums and effective limits; soft limit crossings;
///  4. system pressure: an extra deficit on the root (10, 25 or 50 % of usage);
///  5. releases, from deepest to shallowest nodes, candidates sorted by
///     (hidden first, cheap first, largest first), until each deficit is covered;
///  6. new sums; hard limit crossings; last-resort stop;
///  7. new wake thresholds (`trip`) and hard limit shares (`allow`) per account;
///  8. outside the lock: jobs posted to the dispatcher, stops in place, events.
#include "fm_internal.h"

#include <stdlib.h>
#include <string.h>

typedef struct fm_evrec {
    fm_event ev;
    char name[FM_NAME_MAX];
} fm_evrec;

enum { FM_POST_DISPATCH = 1, FM_POST_STOP = 2 };

typedef struct fm_post {
    uint32_t kind;
    uint32_t thread;
    fm_job job;
    fm_stop_fn stop;
    void *user;
    fm_node node;
    int64_t usage;
    int64_t hard;
} fm_post;

typedef struct fm_pass {
    fm_g *g;
    uint32_t gen;
    uint64_t now;
    fm_evrec *ev;
    size_t nev, cev;
    fm_post *post;
    size_t npost, cpost;
    /* per-node-index arrays, of size hw */
    uint32_t hw;
    int64_t *usage, *bound, *credit, *minsoft, *minhard;
    uint32_t *nacc;
    uint32_t *order; /* live nodes, increasing depth */
    uint32_t norder;
    uint8_t *memo;   /* subtree memo (fm_under_memo), zeroed before each use */
} fm_pass;

static int64_t sat_add(int64_t a, int64_t b) { return (a > FM_I64_MAX - b) ? FM_I64_MAX : a + b; }

static void ev_push(fm_pass *p, uint32_t type, fm_node node, fm_account acc, int64_t bytes, int64_t limit,
                    int32_t level, const char *name) {
    if (p->nev == p->cev) {
        size_t c = p->cev ? p->cev * 2 : 16;
        fm_evrec *n = (fm_evrec *)fm_realloc(p->ev, c * sizeof *n);
        if (!n) return; /* out of memory: the event is lost, the pass continues */
        p->ev = n;
        p->cev = c;
    }
    fm_evrec *r = &p->ev[p->nev++];
    memset(r, 0, sizeof *r);
    r->ev.size = sizeof(fm_event);
    r->ev.type = type;
    r->ev.time_ms = p->now;
    r->ev.node = node;
    r->ev.account = acc;
    r->ev.bytes = bytes;
    r->ev.limit = limit;
    r->ev.level = level;
    fm_copy_name(r->name, name);
}

static int post_push(fm_pass *p, const fm_post *x) {
    if (p->npost == p->cpost) {
        size_t c = p->cpost ? p->cpost * 2 : 8;
        fm_post *n = (fm_post *)fm_realloc(p->post, c * sizeof *n);
        if (!n) return 0;
        p->post = n;
        p->cpost = c;
    }
    p->post[p->npost++] = *x;
    return 1;
}

static void pass_free_arrays(fm_pass *p) {
    free(p->usage);
    free(p->bound);
    free(p->credit);
    free(p->minsoft);
    free(p->minhard);
    free(p->nacc);
    free(p->order);
    free(p->memo);
    p->usage = p->bound = p->credit = p->minsoft = p->minhard = NULL;
    p->nacc = p->order = NULL;
    p->memo = NULL;
    p->hw = 0;
}

static int pass_arrays(fm_pass *p) {
    uint32_t hw = p->g->node_hw;
    if (hw <= p->hw && p->usage) return 1;
    int64_t *old_credit = p->credit;
    uint32_t old_hw = p->hw;
    p->credit = NULL;
    pass_free_arrays(p);
    size_t n = hw ? hw : 1;
    p->usage = (int64_t *)fm_calloc(n, sizeof(int64_t));
    p->bound = (int64_t *)fm_calloc(n, sizeof(int64_t));
    p->credit = (int64_t *)fm_calloc(n, sizeof(int64_t));
    p->minsoft = (int64_t *)fm_calloc(n, sizeof(int64_t));
    p->minhard = (int64_t *)fm_calloc(n, sizeof(int64_t));
    p->nacc = (uint32_t *)fm_calloc(n, sizeof(uint32_t));
    p->order = (uint32_t *)fm_calloc(n, sizeof(uint32_t));
    p->memo = (uint8_t *)fm_calloc(n, 1);
    if (!p->usage || !p->bound || !p->credit || !p->minsoft || !p->minhard || !p->nacc || !p->order || !p->memo) {
        free(old_credit);
        pass_free_arrays(p);
        return 0;
    }
    if (old_credit) memcpy(p->credit, old_credit, (size_t)old_hw * sizeof(int64_t));
    free(old_credit);
    p->hw = hw;
    return 1;
}

/* Sort key (depth << 16 | index): depth and index fit in 16 bits (FM_MAX_NODES). */
static int cmp_u32(const void *x, const void *y) {
    uint32_t a = *(const uint32_t *)x, b = *(const uint32_t *)y;
    return a < b ? -1 : (a > b);
}

/* Per-node sums, effective limits, order by depth. Lock held. */
static void compute(fm_pass *p) {
    fm_g *g = p->g;
    uint32_t hw = p->hw;
    memset(p->usage, 0, (size_t)hw * sizeof(int64_t));
    memset(p->nacc, 0, (size_t)hw * sizeof(uint32_t));
    /* Each account onto its own node, then each node onto its parent, deepest first: O(accounts + nodes),
     * whatever the depth. */
    for (uint32_t i = 1; i < g->acc_hw; i++) {
        fm_acc *a = fm_acc_at(g, i);
        if (!a || !a->gen || a->node == 0 || a->node >= hw) continue;
        p->usage[a->node] = sat_add(p->usage[a->node], fm_acc_usage(a));
        if (a->probe == NULL) p->nacc[a->node]++;
    }
    p->norder = 0;
    for (uint32_t i = 1; i < hw; i++)
        if (g->nodes[i].gen) p->order[p->norder++] = (g->nodes[i].depth << 16) | i;
    qsort(p->order, p->norder, sizeof(uint32_t), cmp_u32);
    for (uint32_t k = 0; k < p->norder; k++) p->order[k] &= 0xFFFFu;
    for (uint32_t k = p->norder; k-- > 0;) {
        uint32_t i = p->order[k];
        uint32_t par = g->nodes[i].parent;
        if (i == g->root || par == 0 || par >= hw) continue;
        p->usage[par] = sat_add(p->usage[par], p->usage[i]);
        p->nacc[par] += p->nacc[i];
    }
    for (uint32_t k = 0; k < p->norder; k++) {
        uint32_t i = p->order[k];
        fm_nd *n = &g->nodes[i];
        n->usage = p->usage[i];
        if (g->budget == 0) {
            n->eff_hard = n->eff_soft = 0;
            p->bound[i] = 0;
            continue;
        }
        int64_t eff;
        if (i == g->root) {
            eff = g->budget;
        } else {
            int64_t pb = (n->parent && n->parent < hw) ? p->bound[n->parent] : g->budget;
            int64_t cand = FM_I64_MAX;
            if (n->hard > 0) cand = n->hard;
            if (n->share_pct > 0) {
                int64_t s = fm_pct(pb, n->share_pct);
                if (s < cand) cand = s;
            }
            eff = (cand == FM_I64_MAX) ? 0 : (cand < pb ? cand : pb);
        }
        n->eff_hard = eff;
        n->eff_soft = eff ? fm_pct(eff, n->soft_pct) : 0;
        int64_t pb2 = (i != g->root && n->parent && n->parent < hw) ? p->bound[n->parent] : g->budget;
        p->bound[i] = eff ? eff : pb2;
        if (p->usage[i] > n->peak) n->peak = p->usage[i];
    }
}

static void credit_up(fm_pass *p, uint32_t node, int64_t bytes) {
    fm_g *g = p->g;
    for (uint32_t n = node, guard = 0; n != 0 && n < p->hw && guard <= FM_MAX_NODES; guard++) {
        p->credit[n] = sat_add(p->credit[n], bytes);
        n = g->nodes[n].parent;
    }
}

typedef struct fm_cand {
    uint32_t idx;
    int32_t vis, cost;
    int64_t usage;
} fm_cand;

static int cmp_cand(const void *x, const void *y) {
    const fm_cand *a = (const fm_cand *)x, *b = (const fm_cand *)y;
    if (a->vis != b->vis) return a->vis < b->vis ? -1 : 1;    /* hidden first */
    if (a->cost != b->cost) return a->cost < b->cost ? -1 : 1; /* cheap first */
    if (a->usage != b->usage) return a->usage > b->usage ? -1 : 1; /* largest first */
    return a->idx < b->idx ? -1 : (a->idx > b->idx);
}

/* Calls an account's releaser, in place, lock released. Returns 0 if the governor has disappeared. */
static int release_inline(fm_pass *p, uint32_t idx, fm_node target, int64_t ask, int64_t *got_out) {
    fm_g *g = p->g;
    fm_acc *a = fm_acc_at(g, idx);
    fm_account h = fm_acc_handle(g, idx);
    fm_release_fn fn = a->rel;
    void *user = a->rel_user;
    fm_probe_fn probe = a->probe;
    void *probe_user = a->probe_user;
    int64_t before = fm_acc_usage(a);
    a->job_state = FM_JOB_RUNNING;
    a->job_node = target;
    a->ticket = ++g->next_ticket; /* a job posted earlier for this account becomes stale */
    fm_mutex_unlock(&g->mu);
    int64_t r = fn(user, h, ask);
    int64_t probed = -1;
    if (probe) {
        probed = probe(probe_user, h);
        if (probed < 0) probed = 0;
        if (probed > FM_USAGE_MAX) probed = FM_USAGE_MAX;
    }
    fm_mutex_lock(&g->mu);
    if (g->gen != p->gen) return 0;
    int64_t got = r < 0 ? 0 : (r > before ? before : r);
    a = fm_acc_get_locked(g, h);
    if (a) {
        if (probed >= 0 && a->probe == probe) fm_st64(&a->usage, probed);
        int64_t measured = before - fm_acc_usage(a);
        if (measured > got) got = measured;
        a->job_state = FM_JOB_NONE;
        a->released = sat_add(a->released, got);
        a->release_calls++;
        ev_push(p, FM_EV_RELEASE, target, h, got, ask, 0, a->name);
    }
    *got_out = got;
    return 1;
}

/* `memo`: zeroed for `node`, or NULL. Lock held, tree unchanged since it was zeroed. */
static int any_pending_under(fm_g *g, uint32_t node, uint8_t *memo) {
    for (uint32_t i = 1; i < g->acc_hw; i++) {
        fm_acc *a = fm_acc_at(g, i);
        if (a && a->gen && a->job_state != FM_JOB_NONE && fm_under_memo(g, a->node, node, memo)) return 1;
    }
    for (uint32_t i = 1; i < g->node_hw; i++)
        if (g->nodes[i].gen && g->nodes[i].stop_job != FM_JOB_NONE && fm_under_memo(g, i, node, memo)) return 1;
    return 0;
}

/* Releases for a node in deficit. Returns 0 if the governor has disappeared. */
static int release_for(fm_pass *p, uint32_t ni, int64_t need) {
    fm_g *g = p->g;
    fm_node nh = fm_nd_handle(g, ni);
    size_t ncand = 0;
    fm_cand *c = (fm_cand *)fm_malloc(((size_t)g->acc_hw + 1u) * sizeof *c);
    if (!c) return 1;
    uint8_t *memo = p->hw >= g->node_hw ? p->memo : NULL;
    if (memo) memset(memo, 0, p->hw);
    uint32_t epoch = g->tree_epoch;
    for (uint32_t i = 1; i < g->acc_hw; i++) {
        fm_acc *a = fm_acc_at(g, i);
        if (!a || !a->gen || !a->rel || a->job_state != FM_JOB_NONE) continue;
        int64_t u = fm_acc_usage(a);
        if (u <= 0 || !fm_under_memo(g, a->node, ni, memo)) continue;
        c[ncand].idx = i;
        c[ncand].vis = a->vis;
        c[ncand].cost = a->cost;
        c[ncand].usage = u;
        ncand++;
    }
    qsort(c, ncand, sizeof *c, cmp_cand);
    for (size_t k = 0; k < ncand && need > 0; k++) {
        if (!fm_node_get_locked(g, nh)) break; /* the node was destroyed by a releaser */
        fm_acc *a = fm_acc_at(g, c[k].idx);
        if (!a || !a->gen || !a->rel || a->job_state != FM_JOB_NONE) continue;
        int64_t u = fm_acc_usage(a);
        /* A releaser may have changed the tree (and pass_arrays then reallocated p->memo, which only happens when
         * a node was created): the memo holds only while the tree has not changed. */
        if (g->tree_epoch != epoch) memo = NULL;
        if (u <= 0 || !fm_under_memo(g, a->node, ni, memo)) continue;
        int64_t ask = need < u ? need : u;
        uint32_t anode = a->node;
        if (a->thread != 0) {
            fm_account ah = fm_acc_handle(g, c[k].idx);
            if (!g->dispatch) {
                ev_push(p, FM_EV_NO_DISPATCHER, nh, ah, u, ask, 0, a->name);
                continue;
            }
            fm_post x;
            memset(&x, 0, sizeof x);
            a->ticket = ++g->next_ticket;
            a->job_state = FM_JOB_POSTED;
            a->job_since = p->now;
            a->job_ask = ask;
            a->job_node = nh;
            x.kind = FM_POST_DISPATCH;
            x.thread = a->thread;
            x.job.target = ah;
            x.job.ticket = a->ticket;
            if (!post_push(p, &x)) {
                a->job_state = FM_JOB_NONE;
                continue;
            }
            credit_up(p, anode, ask);
            need -= ask;
        } else {
            int64_t got = 0;
            if (!release_inline(p, c[k].idx, nh, ask, &got)) {
                free(c);
                return 0;
            }
            if (!pass_arrays(p)) break;
            fm_nd *n = fm_node_get_locked(g, nh);
            if (n) n->released = sat_add(n->released, got);
            credit_up(p, anode, got);
            need -= got;
        }
    }
    free(c);
    return 1;
}

/* Last-resort stop: the node itself if it has a stop callback, otherwise the largest descendant that has one. */
static uint32_t pick_victim(fm_pass *p, uint32_t ni, uint8_t *memo) {
    fm_g *g = p->g;
    if (g->nodes[ni].stop && !g->nodes[ni].stopped) return ni;
    uint32_t best = 0;
    int64_t bu = -1;
    for (uint32_t k = 0; k < p->norder; k++) {
        uint32_t j = p->order[k];
        if (j == ni || !g->nodes[j].gen || !g->nodes[j].stop || g->nodes[j].stopped) continue;
        if (g->nodes[j].stop_job != FM_JOB_NONE || !fm_under_memo(g, j, ni, memo)) continue;
        if (p->usage[j] > bu) {
            bu = p->usage[j];
            best = j;
        }
    }
    return best;
}

static void hard_and_stop(fm_pass *p) {
    fm_g *g = p->g;
    for (uint32_t k = p->norder; k-- > 0;) {
        uint32_t i = p->order[k];
        fm_nd *n = &g->nodes[i];
        int64_t u = p->usage[i];
        if (n->eff_soft == 0 || u <= n->eff_soft) {
            if (n->over_soft) ev_push(p, FM_EV_SOFT_CLEAR, fm_nd_handle(g, i), 0, u, n->eff_soft, 0, n->name);
            n->over_soft = 0;
            if (n->caused) { /* under the soft limit: the stops it caused are re-armed */
                fm_node me = fm_nd_handle(g, i);
                for (uint32_t j = 1; j < g->node_hw; j++)
                    if (g->nodes[j].gen && g->nodes[j].stopped && g->nodes[j].stopped_by == me) g->nodes[j].stopped = 0;
                n->caused = 0;
            }
        }
        if (!(n->eff_hard > 0 && u > n->eff_hard)) {
            n->over_hard = 0;
            n->hard_since = 0;
            n->victims = 0;
            continue;
        }
        if (!n->over_hard) {
            n->over_hard = 1;
            n->hard_overs++;
            n->hard_since = p->now;
            ev_push(p, FM_EV_HARD_OVER, fm_nd_handle(g, i), 0, u, n->eff_hard, 0, n->name);
        }
        /* Grace period: posted releases are in flight, or a victim has just been stopped in the
         * subtree (by this node or by a descendant, in this pass or a previous one). */
        /* No host call in this loop: the tree does not change, one memo serves both walks. */
        uint8_t *memo = p->hw >= g->node_hw ? p->memo : NULL;
        if (memo) memset(memo, 0, p->hw);
        if (p->now - n->hard_since < g->stop_grace_ms && (n->victims || any_pending_under(g, i, memo))) continue;
        uint32_t v = pick_victim(p, i, memo);
        if (!v) continue;
        fm_nd *vn = &g->nodes[v];
        fm_node vh = fm_nd_handle(g, v);
        vn->stopped = 1;
        vn->stopped_by = fm_nd_handle(g, i);
        n->caused++;
        vn->stops++;
        vn->stop_limit = n->eff_hard;
        if (v != i) n->stops++;
        /* For the node and all its ancestors: a victim has just been stopped, the next one will wait for the delay. */
        for (uint32_t a = i, guard = 0; a != 0 && guard <= FM_MAX_NODES; guard++) {
            g->nodes[a].victims++;
            g->nodes[a].hard_since = p->now;
            a = (a == g->root) ? 0 : g->nodes[a].parent;
        }
        ev_push(p, FM_EV_STOP, vh, 0, p->usage[v], n->eff_hard, 0, vn->name);
        fm_post x;
        memset(&x, 0, sizeof x);
        if (vn->thread == 0) {
            x.kind = FM_POST_STOP;
            x.stop = vn->stop;
            x.user = vn->stop_user;
            x.node = vh;
            x.usage = p->usage[v];
            x.hard = n->eff_hard;
            post_push(p, &x);
        } else if (g->dispatch) {
            vn->stop_ticket = ++g->next_ticket;
            vn->stop_job = FM_JOB_POSTED;
            vn->stop_since = p->now;
            x.kind = FM_POST_DISPATCH;
            x.thread = vn->thread;
            x.job.target = vh;
            x.job.ticket = vn->stop_ticket;
            if (!post_push(p, &x)) vn->stop_job = FM_JOB_NONE;
        } else {
            ev_push(p, FM_EV_NO_DISPATCHER, vh, 0, p->usage[v], n->eff_hard, 0, vn->name);
        }
    }
}

static void set_trips(fm_pass *p) {
    fm_g *g = p->g;
    for (uint32_t k = 0; k < p->norder; k++) {
        uint32_t i = p->order[k];
        fm_nd *n = &g->nodes[i];
        int64_t u = p->usage[i];
        int64_t div = p->nacc[i] ? (int64_t)p->nacc[i] : 1;
        int64_t ps = n->eff_soft > 0 ? (u < n->eff_soft ? (n->eff_soft - u) / div : 0) : FM_I64_MAX;
        int64_t ph = n->eff_hard > 0 ? (u < n->eff_hard ? (n->eff_hard - u) / div : 0) : FM_I64_MAX;
        uint32_t par = n->parent;
        if (i != g->root && par && par < p->hw) {
            if (p->minsoft[par] < ps) ps = p->minsoft[par];
            if (p->minhard[par] < ph) ph = p->minhard[par];
        }
        p->minsoft[i] = ps;
        p->minhard[i] = ph;
    }
    for (uint32_t i = 1; i < g->acc_hw; i++) {
        fm_acc *a = fm_acc_at(g, i);
        if (!a || !a->gen || a->node >= p->hw) continue;
        int64_t u = fm_acc_usage(a);
        fm_st64(&a->trip, sat_add(u, p->minsoft[a->node]));
        fm_st64(&a->allow, sat_add(u, p->minhard[a->node]));
    }
}

static void expire_jobs(fm_pass *p) {
    fm_g *g = p->g;
    for (uint32_t i = 1; i < g->acc_hw; i++) {
        fm_acc *a = fm_acc_at(g, i);
        if (!a || !a->gen) continue;
        int64_t uf = fm_ld64_relaxed(&a->underflows);
        if (uf != a->underflows_seen) { /* subtractions beyond usage since the last pass: caller bug */
            ev_push(p, FM_EV_UNDERFLOW, fm_nd_handle(g, a->node), fm_acc_handle(g, i), uf - a->underflows_seen, 0, 0,
                    a->name);
            a->underflows_seen = uf;
        }
        if (a->job_state != FM_JOB_POSTED && a->job_state != FM_JOB_BEGUN) continue;
        /* A job begun on another thread after this pass read its clock is younger than the pass: not expired. */
        if (p->now < a->job_since || p->now - a->job_since < g->job_timeout_ms) continue;
        a->job_state = FM_JOB_NONE;
        a->ticket = ++g->next_ticket;
        ev_push(p, FM_EV_JOB_LOST, a->job_node, fm_acc_handle(g, i), 0, a->job_ask, 0, a->name);
    }
    for (uint32_t i = 1; i < g->node_hw; i++) {
        fm_nd *n = &g->nodes[i];
        if (!n->gen || n->stop_job != FM_JOB_POSTED || p->now - n->stop_since < g->job_timeout_ms) continue;
        n->stop_job = FM_JOB_NONE;
        n->stop_ticket = ++g->next_ticket;
        ev_push(p, FM_EV_JOB_LOST, fm_nd_handle(g, i), 0, 0, 0, 0, n->name);
    }
}

typedef struct fm_probe_call {
    fm_account h;
    fm_probe_fn fn;
    void *user;
    int64_t v;
} fm_probe_call;

/* Probes, lock released. Returns 0 if the governor has disappeared. */
static int run_probes(fm_pass *p) {
    fm_g *g = p->g;
    size_t n = 0;
    for (uint32_t i = 1; i < g->acc_hw; i++) {
        fm_acc *a = fm_acc_at(g, i);
        if (a && a->gen && a->probe) n++;
    }
    if (!n) return 1;
    fm_probe_call *pc = (fm_probe_call *)fm_malloc(n * sizeof *pc);
    if (!pc) return 1;
    size_t k = 0;
    for (uint32_t i = 1; i < g->acc_hw && k < n; i++) {
        fm_acc *a = fm_acc_at(g, i);
        if (!a || !a->gen || !a->probe) continue;
        pc[k].h = fm_acc_handle(g, i);
        pc[k].fn = a->probe;
        pc[k].user = a->probe_user;
        k++;
    }
    fm_mutex_unlock(&g->mu);
    for (size_t j = 0; j < k; j++) {
        int64_t v = pc[j].fn(pc[j].user, pc[j].h);
        pc[j].v = v < 0 ? 0 : (v > FM_USAGE_MAX ? FM_USAGE_MAX : v);
    }
    fm_mutex_lock(&g->mu);
    if (g->gen != p->gen) {
        free(pc);
        return 0;
    }
    for (size_t j = 0; j < k; j++) {
        fm_acc *a = fm_acc_get_locked(g, pc[j].h);
        if (!a || a->probe != pc[j].fn) continue;
        fm_st64(&a->usage, pc[j].v);
        fm_peak_bump(a, pc[j].v);
    }
    free(pc);
    return 1;
}

static void deliver(fm_pass *p, fm_event_fn evfn, void *evuser, fm_dispatch_fn dfn, void *duser) {
    for (size_t i = 0; i < p->npost; i++) {
        fm_post *x = &p->post[i];
        if (x->kind == FM_POST_DISPATCH && dfn)
            dfn(duser, x->thread, x->job);
        else if (x->kind == FM_POST_STOP && x->stop)
            x->stop(x->user, x->node, x->usage, x->hard);
    }
    if (evfn)
        for (size_t i = 0; i < p->nev; i++) {
            p->ev[i].ev.name = p->ev[i].name;
            evfn(evuser, &p->ev[i].ev);
        }
}

static int32_t govern_once(fm_gov h) {
    fm_g *g = fm_gov_get(h);
    if (!g) return FM_E_HANDLE;
    if (!fm_cas32(&g->governing, 0u, 1u)) return FM_E_BUSY;
    fm_st32(&g->dirty, 0u);
    fm_pass p;
    memset(&p, 0, sizeof p);
    p.g = g;
    p.gen = fm_h_gen(h);
    int32_t ret = FM_OK;
    fm_mutex_lock(&g->mu);
    fm_clock_fn clk = g->clock;
    void *clk_user = g->clock_user;
    fm_mutex_unlock(&g->mu);
    p.now = fm_clock_now(clk, clk_user); /* the host clock is called with no lock held */
    fm_mutex_lock(&g->mu);
    if (g->gen != p.gen) {
        fm_mutex_unlock(&g->mu);
        fm_st32(&g->governing, 0u);
        return FM_E_HANDLE;
    }
    expire_jobs(&p);
    if (!run_probes(&p)) goto gone;
    if (!pass_arrays(&p)) {
        ret = FM_E_NOMEM;
        goto unlock;
    }
    compute(&p);

    /* Soft limit crossings (before release). */
    for (uint32_t k = 0; k < p.norder; k++) {
        uint32_t i = p.order[k];
        fm_nd *n = &g->nodes[i];
        if (n->eff_soft > 0 && p.usage[i] > n->eff_soft && !n->over_soft) {
            n->over_soft = 1;
            n->soft_overs++;
            ev_push(&p, FM_EV_SOFT_OVER, fm_nd_handle(g, i), 0, p.usage[i], n->eff_soft, 0, n->name);
        }
    }

    /* Jobs already posted: they count as released for their ancestors. */
    for (uint32_t i = 1; i < g->acc_hw; i++) {
        fm_acc *a = fm_acc_at(g, i);
        if (a && a->gen && a->job_state != FM_JOB_NONE) credit_up(&p, a->node, a->job_ask);
    }

    uint32_t level = fm_xchg32(&g->pressure, 0u);
    int64_t extra = 0;
    if (level > FM_PRESSURE_CRITICAL) level = FM_PRESSURE_CRITICAL;
    if (level) {
        const int32_t pct[4] = {0, g->pcfg.release_low_pct, g->pcfg.release_moderate_pct,
                                g->pcfg.release_critical_pct};
        extra = pct[level] > 0 ? fm_pct(p.usage[g->root], (uint32_t)pct[level]) : 0;
        ev_push(&p, FM_EV_PRESSURE, fm_nd_handle(g, g->root), 0, p.usage[g->root], extra, (int32_t)level, "app");
    }

    /* Releases, from deepest to shallowest: a page releases before its window looks elsewhere. */
    {
        uint32_t norder = p.norder;
        fm_node *todo = (fm_node *)fm_malloc(((size_t)norder + 1u) * sizeof *todo);
        int64_t *deficit = (int64_t *)fm_malloc(((size_t)norder + 1u) * sizeof *deficit);
        size_t nt = 0;
        if (todo && deficit) {
            for (uint32_t k = norder; k-- > 0;) {
                uint32_t i = p.order[k];
                fm_nd *n = &g->nodes[i];
                int64_t d = (n->eff_soft > 0 && p.usage[i] > n->eff_soft) ? p.usage[i] - n->eff_soft : 0;
                if (i == g->root) d = sat_add(d, extra);
                if (d <= 0) continue;
                todo[nt] = fm_nd_handle(g, i);
                deficit[nt] = d;
                nt++;
            }
            for (size_t t = 0; t < nt; t++) {
                if (!fm_node_get_locked(g, todo[t])) continue;
                uint32_t i = fm_h_idx(todo[t]);
                int64_t need = deficit[t] - (i < p.hw ? p.credit[i] : 0);
                if (need <= 0) continue;
                if (!release_for(&p, i, need)) {
                    free(todo);
                    free(deficit);
                    goto gone;
                }
            }
        }
        free(todo);
        free(deficit);
    }

    if (!pass_arrays(&p)) {
        ret = FM_E_NOMEM;
        goto unlock;
    }
    compute(&p);
    hard_and_stop(&p);
    set_trips(&p);

unlock : {
    fm_event_fn evfn = g->events;
    void *evuser = g->events_user;
    fm_dispatch_fn dfn = g->dispatch;
    void *duser = g->dispatch_user;
    fm_mutex_unlock(&g->mu);
    deliver(&p, evfn, evuser, dfn, duser);
}
    pass_free_arrays(&p);
    free(p.ev);
    free(p.post);
    fm_st32(&g->governing, 0u);
    return ret;

gone:
    /* The governor was destroyed during a call to the host (forbidden, but harmless here). */
    fm_mutex_unlock(&g->mu);
    pass_free_arrays(&p);
    free(p.ev);
    free(p.post);
    fm_st32(&g->governing, 0u);
    return FM_E_HANDLE;
}

int32_t fm_govern(fm_gov h) {
    int32_t r = govern_once(h);
    if (r == FM_E_BUSY || r == FM_E_HANDLE) return r;
    fm_g *g = fm_gov_get(h);
    if (!g) return r;
    /* What happened during the pass must not be lost: a wake got FM_E_BUSY, pressure was
     * signaled after it was read. Wake the host again; without a wake callback, run the pass again. */
    for (int again = 0; again < 3; again++) {
        fm_mutex_lock(&g->mu);
        int has_wake = g->wake != NULL && g->gen == fm_h_gen(h);
        fm_mutex_unlock(&g->mu);
        int pending_pressure = fm_ld32(&g->pressure) != 0;
        if (has_wake) {
            if (fm_xchg32(&g->dirty, 0u) != 0 || pending_pressure) fm_wake_gov(fm_h_gi(h));
            break;
        }
        if (!pending_pressure) break;
        int32_t r2 = govern_once(h);
        if (r2 < 0) break;
    }
    return r;
}

/* A job in two steps, so that a host without C callbacks can run the work itself between them (fm_job_begin,
 * fm_job_end); fm_job_run is the two steps around the registered callback. begin takes the job (it is no longer
 * posted), so a second begin of the same job is stale. */
static int32_t job_begin(fm_job job, fm_job_info *info, fm_release_fn *rel, fm_stop_fn *stop, void **user,
                         int two_steps) {
    uint32_t kind = fm_h_kind(job.target);
    if (kind != FM_K_ACC && kind != FM_K_NODE) return FM_E_HANDLE;
    if (!fm_h_wellformed(job.target, kind)) return FM_E_HANDLE;
    fm_g *g = &fm_govs[fm_h_gi(job.target)];
    uint32_t gen = fm_ld32(&g->gen);
    if (!gen) return FM_E_HANDLE;
    fm_mutex_lock(&g->mu);
    if (g->gen != gen) {
        fm_mutex_unlock(&g->mu);
        return FM_E_HANDLE;
    }
    if (kind == FM_K_NODE) {
        fm_nd *n = fm_node_get_locked(g, job.target);
        if (!n || n->stop_job != FM_JOB_POSTED || n->stop_ticket != job.ticket) {
            fm_mutex_unlock(&g->mu);
            return FM_E_HANDLE;
        }
        n->stop_job = FM_JOB_NONE;
        info->kind = FM_JOB_STOP;
        info->target = job.target;
        info->node = job.target;
        info->max_bytes = 0;
        info->usage = n->usage;
        info->hard_limit = n->stop_limit;
        *stop = n->stop;
        *user = n->stop_user;
        fm_mutex_unlock(&g->mu);
        return FM_OK;
    }
    fm_acc *a = fm_acc_get_locked(g, job.target);
    if (!a || a->job_state != FM_JOB_POSTED || a->ticket != job.ticket) {
        fm_mutex_unlock(&g->mu);
        return FM_E_HANDLE;
    }
    if (two_steps) {
        /* The begin time, for the expiry: the host clock is called with no lock held, then the job is checked again
         * (another begin, a pass that expired it or the account's destruction may have come in between). */
        fm_clock_fn clk = g->clock;
        void *clk_user = g->clock_user;
        fm_mutex_unlock(&g->mu);
        uint64_t now = fm_clock_now(clk, clk_user);
        fm_mutex_lock(&g->mu);
        a = g->gen == gen ? fm_acc_get_locked(g, job.target) : NULL;
        if (!a || a->job_state != FM_JOB_POSTED || a->ticket != job.ticket) {
            fm_mutex_unlock(&g->mu);
            return FM_E_HANDLE;
        }
        a->job_state = FM_JOB_BEGUN;
        a->job_since = now;
    } else {
        a->job_state = FM_JOB_RUNNING; /* fm_job_run: the releaser runs now, as on a pass; it does not expire */
    }
    a->job_before = fm_acc_usage(a);
    info->kind = FM_JOB_RELEASE;
    info->target = job.target;
    info->node = a->job_node;
    info->max_bytes = a->job_ask;
    info->usage = a->job_before;
    info->hard_limit = 0;
    *rel = a->rel;
    *user = a->rel_user;
    fm_mutex_unlock(&g->mu);
    return FM_OK;
}

/* The second step of a release: counts what came back (the answer, at most the usage at begin, or the measured
 * drop if larger), emits FM_EV_RELEASE and wakes the governor. `state` is the one its begin set: BEGUN for
 * fm_job_end, RUNNING for fm_job_run. fm_job_end cannot end a running job, so a releaser called in place by a pass
 * (release_inline, RUNNING too) cannot be ended by a guessed ticket. */
static int32_t job_end_release(fm_job job, int64_t r, uint32_t state) {
    fm_g *g = &fm_govs[fm_h_gi(job.target)];
    uint32_t gen = fm_ld32(&g->gen);
    if (!gen) return FM_E_HANDLE;
    fm_mutex_lock(&g->mu);
    int alive = g->gen == gen;
    fm_acc *a = alive ? fm_acc_get_locked(g, job.target) : NULL;
    if (!a || a->ticket != job.ticket || a->job_state != state) {
        fm_mutex_unlock(&g->mu);
        /* An account destroyed during its job (by its own releaser, say) took its usage away, which no destroy
         * wakes the governor for: a pass re-evaluates the deficit, as after a release. */
        if (alive && !a) fm_wake_gov(fm_h_gi(job.target));
        return FM_E_HANDLE;
    }
    int64_t before = a->job_before;
    int64_t got = r < 0 ? 0 : (r > before ? before : r);
    int64_t measured = before - fm_acc_usage(a);
    if (measured > got) got = measured;
    a->job_state = FM_JOB_NONE;
    a->released = sat_add(a->released, got);
    a->release_calls++;
    fm_node target = a->job_node;
    fm_nd *n = fm_node_get_locked(g, target);
    if (n) n->released = sat_add(n->released, got);
    fm_evrec rec;
    memset(&rec, 0, sizeof rec);
    rec.ev.size = sizeof(fm_event);
    rec.ev.type = FM_EV_RELEASE;
    rec.ev.time_ms = 0; /* read outside the lock, further down */
    rec.ev.node = target;
    rec.ev.account = job.target;
    rec.ev.bytes = got;
    rec.ev.limit = a->job_ask;
    memcpy(rec.name, a->name, FM_NAME_MAX);
    fm_event_fn evfn = g->events;
    void *evuser = g->events_user;
    fm_clock_fn clk = g->clock;
    void *clk_user = g->clock_user;
    fm_mutex_unlock(&g->mu);
    if (evfn) {
        rec.ev.time_ms = fm_clock_now(clk, clk_user);
        rec.ev.name = rec.name;
        evfn(evuser, &rec.ev);
    }
    fm_wake_gov(fm_h_gi(job.target)); /* a pass re-evaluates the deficit */
    return FM_OK;
}

int32_t fm_job_begin(fm_job job, fm_job_info *info) {
    if (!info || info->size < sizeof(fm_job_info)) return FM_E_INVAL;
    fm_release_fn rel = NULL;
    fm_stop_fn stop = NULL;
    void *user = NULL;
    return job_begin(job, info, &rel, &stop, &user, 1);
}

int32_t fm_job_end(fm_job job, int64_t released) {
    uint32_t kind = fm_h_kind(job.target);
    if (kind == FM_K_NODE && fm_h_wellformed(job.target, kind)) return FM_OK; /* a stop has nothing to count */
    if (kind != FM_K_ACC || !fm_h_wellformed(job.target, kind)) return FM_E_HANDLE;
    return job_end_release(job, released, FM_JOB_BEGUN);
}

int32_t fm_job_run(fm_job job) {
    fm_job_info info;
    memset(&info, 0, sizeof info);
    info.size = sizeof info;
    fm_release_fn rel = NULL;
    fm_stop_fn stop = NULL;
    void *user = NULL;
    int32_t r = job_begin(job, &info, &rel, &stop, &user, 0);
    if (r != FM_OK) return r;
    if (info.kind == FM_JOB_STOP) {
        if (stop) stop(user, job.target, info.usage, info.hard_limit);
        return FM_OK;
    }
    int64_t got = rel ? rel(user, job.target, info.max_bytes) : 0;
    job_end_release(job, got, FM_JOB_RUNNING); /* the account or the governor may be gone: the job is over either way */
    return FM_OK;
}
