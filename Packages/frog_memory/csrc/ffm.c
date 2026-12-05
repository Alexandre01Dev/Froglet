/* ffm.c — the native half of the Froglet package frog_memory.
 *
 * frog-memory (csrc/fm/, a copy of its sources) calls its host back through C function pointers: a dispatcher, a
 * wake callback, an event callback, releasers and stop callbacks. Froglet's `extern` cannot hand a Froglet function
 * to C yet (Docs/froglet/ffi-ownership.md, "What extern cannot express yet"), so this file turns every callback
 * into a value Froglet comes to fetch:
 *
 *   - the dispatcher puts each job in a queue of its governor, with its thread tag; Froglet takes the jobs of its own
 *     thread (ffm_job_take) and runs them in two steps, fm_job_begin and fm_job_end, calling the Froglet releaser or
 *     stop function in between, on that thread;
 *   - the wake callback raises a flag (ffm_gov_woken, lowered by the next ffm_govern), so a pass asked by another
 *     thread (the system watcher, an account crossing its threshold) runs where Froglet runs it, and posts its jobs
 *     there;
 *   - events go into a ring of the last FFM_EVENTS, read with ffm_event_take;
 *   - releasers and stop callbacks are a placeholder that is never called: with a dispatcher and a non-zero thread
 *     tag, frog-memory only posts them. ffm_account_set_releaser and ffm_node_set_stop refuse tag 0, which frog-memory
 *     would call in place, on the thread of the pass.
 *
 * The rest adapts what `extern` cannot pass (a struct by pointer, a name in a struct) into scalars and flat records.
 * Every function takes and returns fixed-width types, so one Froglet declaration fits every platform.
 * Original code for this package.
 */
#include "fm/frog_memory.h"

#include <stdbool.h>
#include <stdint.h>
#include <stdlib.h>
#include <string.h>

#if defined(_WIN32)
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#define FFM_EXPORT __declspec(dllexport)
typedef SRWLOCK ffm_mutex;
#define FFM_MUTEX_INIT SRWLOCK_INIT
static void ffm_lock(ffm_mutex *m) { AcquireSRWLockExclusive(m); }
static void ffm_unlock(ffm_mutex *m) { ReleaseSRWLockExclusive(m); }
/* __declspec(thread) is MSVC's: MinGW gcc ignores it with only a -Wattributes warning, which would leave the
 * variable shared by every thread. gcc and clang take C11's _Thread_local on Windows too. */
#if defined(_MSC_VER) && !defined(__clang__)
#define FFM_TLS __declspec(thread)
#else
#define FFM_TLS _Thread_local
#endif
#else
#include <pthread.h>
#define FFM_EXPORT __attribute__((visibility("default")))
typedef pthread_mutex_t ffm_mutex;
#define FFM_MUTEX_INIT PTHREAD_MUTEX_INITIALIZER
static void ffm_lock(ffm_mutex *m) { pthread_mutex_lock(m); }
static void ffm_unlock(ffm_mutex *m) { pthread_mutex_unlock(m); }
#define FFM_TLS _Thread_local
#endif

#define FFM_GOVS 32    /* frog-memory has at most 16 governors at a time; a slot is freed after frog-memory's, so
                        * twice as many leaves room for a create while other threads are destroying */
#define FFM_JOBS 1024  /* posted and not yet taken, per governor; a job that does not fit is lost (FM_EV_JOB_LOST) */
#define FFM_EVENTS 256 /* the last events of a governor; older ones are dropped and counted */

typedef struct ffm_posted {
    uint32_t thread;
    fm_job job;
} ffm_posted;

typedef struct ffm_logged {
    fm_event ev;
    char name[FM_NAME_MAX];
} ffm_logged;

typedef struct ffm_gov_state {
    fm_gov gov; /* 0: a free slot */
    ffm_posted jobs[FFM_JOBS];
    int njobs;
    int64_t jobs_dropped;
    ffm_logged events[FFM_EVENTS];
    int first, nevents;
    int64_t events_dropped;
    int32_t woken;
    int32_t level;
    uint32_t resets; /* how many times ffm_govern reset the level */
} ffm_gov_state;

static ffm_mutex ffm_mu = FFM_MUTEX_INIT; /* one lock for the slots: every callback is short */
static ffm_gov_state ffm_states[FFM_GOVS];

static ffm_gov_state *ffm_find_locked(int64_t gov) {
    if (gov == 0) return NULL;
    for (int i = 0; i < FFM_GOVS; i++)
        if (ffm_states[i].gov == (fm_gov)gov) return &ffm_states[i];
    return NULL;
}

/* ---- the callbacks frog-memory calls ---- */

static void ffm_dispatch(void *user, uint32_t thread, fm_job job) {
    ffm_gov_state *s = (ffm_gov_state *)user;
    ffm_lock(&ffm_mu);
    /* A job for a target already queued replaces it: the older one expired (its ticket is stale), and a tag that
     * nobody drains must not fill the queue with them. */
    for (int i = 0; i < s->njobs; i++) {
        if (s->jobs[i].job.target != job.target) continue;
        s->jobs[i].thread = thread;
        s->jobs[i].job = job;
        ffm_unlock(&ffm_mu);
        return;
    }
    if (s->njobs < FFM_JOBS) {
        s->jobs[s->njobs].thread = thread;
        s->jobs[s->njobs].job = job;
        s->njobs++;
    } else {
        s->jobs_dropped++;
    }
    ffm_unlock(&ffm_mu);
}

static void ffm_wake(void *user, fm_gov gov) {
    (void)gov;
    ffm_gov_state *s = (ffm_gov_state *)user;
    ffm_lock(&ffm_mu);
    s->woken = 1;
    ffm_unlock(&ffm_mu);
}

static void ffm_event(void *user, const fm_event *e) {
    ffm_gov_state *s = (ffm_gov_state *)user;
    ffm_lock(&ffm_mu);
    if (s->nevents == FFM_EVENTS) { /* keep the newest */
        s->first = (s->first + 1) % FFM_EVENTS;
        s->nevents--;
        s->events_dropped++;
    }
    ffm_logged *slot = &s->events[(s->first + s->nevents) % FFM_EVENTS];
    memcpy(&slot->ev, e, e->size < sizeof slot->ev ? e->size : sizeof slot->ev);
    slot->ev.size = sizeof slot->ev;
    memset(slot->name, 0, sizeof slot->name);
    strncpy(slot->name, e->name ? e->name : "", FM_NAME_MAX - 1);
    s->nevents++;
    if (e->type == FM_EV_PRESSURE) s->level = e->level;
    ffm_unlock(&ffm_mu);
}

/* Placeholders: frog-memory needs a function to know an account has a releaser and a node a stop. They are only
 * posted (non-zero tag, dispatcher set), never called; were one called, it gives nothing back. */
static int64_t ffm_posted_release(void *user, fm_account account, int64_t max_bytes) {
    (void)user;
    (void)account;
    (void)max_bytes;
    return 0;
}
static void ffm_posted_stop(void *user, fm_node node, int64_t usage, int64_t hard_limit) {
    (void)user;
    (void)node;
    (void)usage;
    (void)hard_limit;
}

/* ---- governors ---- */

FFM_EXPORT int32_t ffm_gov_create(int64_t budget, int64_t *out) {
    *out = 0;
    fm_gov g = 0;
    int32_t r = fm_gov_create(budget, &g);
    if (r != FM_OK) return r;
    ffm_lock(&ffm_mu);
    ffm_gov_state *s = NULL;
    for (int i = 0; i < FFM_GOVS && !s; i++)
        if (ffm_states[i].gov == 0) s = &ffm_states[i];
    if (s) {
        memset(s, 0, sizeof *s);
        s->gov = g;
    }
    ffm_unlock(&ffm_mu);
    if (!s) { /* cannot happen: frog-memory itself has 16 slots */
        fm_gov_destroy(g);
        return FM_E_FULL;
    }
    fm_gov_set_dispatcher(g, ffm_dispatch, s);
    fm_gov_set_wake(g, ffm_wake, s);
    fm_gov_set_events(g, ffm_event, s);
    *out = (int64_t)g;
    return FM_OK;
}

FFM_EXPORT int32_t ffm_gov_destroy(int64_t gov) {
    int32_t r = fm_gov_destroy((fm_gov)gov);
    if (r != FM_OK) return r;
    ffm_lock(&ffm_mu);
    ffm_gov_state *s = ffm_find_locked(gov);
    if (s) memset(s, 0, sizeof *s);
    ffm_unlock(&ffm_mu);
    return FM_OK;
}

/* 1 if a pass was asked since the last ffm_govern (which lowers the flag), 0 if not, FM_E_HANDLE for an unknown
 * governor. */
FFM_EXPORT int32_t ffm_gov_woken(int64_t gov) {
    ffm_lock(&ffm_mu);
    ffm_gov_state *s = ffm_find_locked(gov);
    int32_t r = s ? s->woken : FM_E_HANDLE;
    ffm_unlock(&ffm_mu);
    return r;
}

/* A pass. The wake flag is lowered first: this pass is the one that was asked for (frog-memory raises it again if
 * another is needed). The pressure level is reset too, so that after the pass ffm_gov_level says what this pass took
 * into account (FM_EV_PRESSURE sets it): a system signal is one-shot, consumed by the next pass, and re-sent by the
 * watcher while the pressure lasts. When no pass ran (another thread's is running), the level is put back, unless
 * another ffm_govern has reset it since (the running pass's level is then the one to keep). */
FFM_EXPORT int32_t ffm_govern(int64_t gov) {
    ffm_lock(&ffm_mu);
    ffm_gov_state *s = ffm_find_locked(gov);
    int32_t before = FM_PRESSURE_NONE;
    uint32_t mine = 0;
    if (s) {
        before = s->level;
        mine = ++s->resets;
        s->woken = 0;
        s->level = FM_PRESSURE_NONE;
    }
    ffm_unlock(&ffm_mu);
    int32_t r = fm_govern((fm_gov)gov);
    if (r == FM_E_BUSY) {
        ffm_lock(&ffm_mu);
        s = ffm_find_locked(gov);
        if (s && s->resets == mine && s->level == FM_PRESSURE_NONE) s->level = before;
        ffm_unlock(&ffm_mu);
    }
    return r;
}

/* The pressure level the last ffm_govern took into account, FM_PRESSURE_NONE if none. */
FFM_EXPORT int32_t ffm_gov_level(int64_t gov) {
    ffm_lock(&ffm_mu);
    ffm_gov_state *s = ffm_find_locked(gov);
    int32_t r = s ? s->level : FM_E_HANDLE;
    ffm_unlock(&ffm_mu);
    return r;
}

FFM_EXPORT int32_t ffm_gov_set_pressure(int64_t gov, int64_t refire_ms, int64_t low, int64_t moderate, int64_t critical,
                                        int64_t psi_some_low, int64_t psi_full_moderate, int64_t psi_full_critical,
                                        int64_t cgroup_low, int64_t cgroup_moderate) {
    if (refire_ms < 0 || refire_ms > UINT32_MAX) return FM_E_INVAL;
    const int64_t v[9] = {low, moderate, critical, psi_some_low, psi_full_moderate, psi_full_critical, cgroup_low,
                          cgroup_moderate, 0};
    for (int i = 0; i < 8; i++)
        if (v[i] < INT32_MIN || v[i] > INT32_MAX) return FM_E_INVAL;
    fm_pressure_config c;
    memset(&c, 0, sizeof c);
    c.size = sizeof c;
    c.refire_ms = (uint32_t)refire_ms;
    c.release_low_pct = (int32_t)low;
    c.release_moderate_pct = (int32_t)moderate;
    c.release_critical_pct = (int32_t)critical;
    c.psi_some_low = (int32_t)psi_some_low;
    c.psi_full_moderate = (int32_t)psi_full_moderate;
    c.psi_full_critical = (int32_t)psi_full_critical;
    c.cgroup_low_pct = (int32_t)cgroup_low;
    c.cgroup_moderate_pct = (int32_t)cgroup_moderate;
    return fm_gov_set_pressure((fm_gov)gov, &c);
}

/* ---- nodes and accounts ---- */

FFM_EXPORT int32_t ffm_node_create(int64_t parent, const char *name, int64_t hard, int64_t soft_pct, int64_t share_pct,
                                   int64_t thread, int64_t *out) {
    *out = 0;
    if (soft_pct < 0 || soft_pct > 100 || share_pct < 0 || share_pct > 100 || thread < 0 || thread > UINT32_MAX)
        return FM_E_INVAL;
    fm_limits l;
    memset(&l, 0, sizeof l);
    l.size = sizeof l;
    l.hard_bytes = hard;
    l.soft_pct = (uint32_t)soft_pct;
    l.share_pct = (uint32_t)share_pct;
    fm_node n = 0;
    int32_t r = fm_node_create((fm_node)parent, name, &l, (uint32_t)thread, &n);
    *out = (int64_t)n;
    return r;
}

FFM_EXPORT int32_t ffm_node_set_limits(int64_t node, int64_t hard, int64_t soft_pct, int64_t share_pct) {
    if (soft_pct < 0 || soft_pct > 100 || share_pct < 0 || share_pct > 100) return FM_E_INVAL;
    fm_limits l;
    memset(&l, 0, sizeof l);
    l.size = sizeof l;
    l.hard_bytes = hard;
    l.soft_pct = (uint32_t)soft_pct;
    l.share_pct = (uint32_t)share_pct;
    return fm_node_set_limits((fm_node)node, &l);
}

typedef struct ffm_node_figures {
    int64_t status, depth, usage, peak, hard_limit, soft_limit, soft_overs, hard_overs, released, stops, accounts,
        children, parent;
} ffm_node_figures;

static FFM_TLS char ffm_name[FM_NAME_MAX];

FFM_EXPORT ffm_node_figures ffm_node_stats(int64_t node) {
    ffm_node_figures f;
    memset(&f, 0, sizeof f);
    fm_node_stats s;
    memset(&s, 0, sizeof s);
    s.size = sizeof s;
    f.status = fm_node_get_stats((fm_node)node, &s);
    if (f.status != FM_OK) return f;
    f.depth = s.depth;
    f.usage = s.usage;
    f.peak = s.peak;
    f.hard_limit = s.hard_limit;
    f.soft_limit = s.soft_limit;
    f.soft_overs = s.soft_overs;
    f.hard_overs = s.hard_overs;
    f.released = s.released;
    f.stops = s.stops;
    f.accounts = s.accounts;
    f.children = s.children;
    f.parent = (int64_t)s.parent;
    memcpy(ffm_name, s.name, FM_NAME_MAX);
    ffm_name[FM_NAME_MAX - 1] = 0;
    return f;
}

typedef struct ffm_account_figures {
    int64_t status, thread, usage, peak, released, release_calls, underflows, overflows, refused, node;
} ffm_account_figures;

FFM_EXPORT ffm_account_figures ffm_account_stats(int64_t account) {
    ffm_account_figures f;
    memset(&f, 0, sizeof f);
    fm_account_stats s;
    memset(&s, 0, sizeof s);
    s.size = sizeof s;
    f.status = fm_account_get_stats((fm_account)account, &s);
    if (f.status != FM_OK) return f;
    f.thread = s.thread;
    f.usage = s.usage;
    f.peak = s.peak;
    f.released = s.released;
    f.release_calls = s.release_calls;
    f.underflows = s.underflows;
    f.overflows = s.overflows;
    f.refused = s.refused;
    f.node = (int64_t)s.node;
    memcpy(ffm_name, s.name, FM_NAME_MAX);
    ffm_name[FM_NAME_MAX - 1] = 0;
    return f;
}

/* The name read by the last ffm_node_stats, ffm_account_stats or ffm_event_take of this thread. */
FFM_EXPORT const char *ffm_last_name(void) { return ffm_name; }

/* on: the account gets a releaser that Froglet runs on the account's thread; off: none. Tag 0 is refused. */
FFM_EXPORT int32_t ffm_account_set_releaser(int64_t account, bool on, int64_t cost, int64_t visibility) {
    if (cost < INT32_MIN || cost > INT32_MAX || visibility < INT32_MIN || visibility > INT32_MAX) return FM_E_INVAL;
    if (on) {
        ffm_account_figures f = ffm_account_stats(account);
        if (f.status != FM_OK) return (int32_t)f.status;
        if (f.thread == 0) return FM_E_INVAL;
    }
    return fm_account_set_releaser((fm_account)account, on ? ffm_posted_release : NULL, NULL, (int32_t)cost,
                                   (int32_t)visibility);
}

/* on: the node gets a stop that Froglet runs on the node's thread; off: none. The node's tag is not in its figures,
 * so the Froglet side, which created the node, refuses tag 0 (the root's). */
FFM_EXPORT int32_t ffm_node_set_stop(int64_t node, bool on) {
    return fm_node_set_stop((fm_node)node, on ? ffm_posted_stop : NULL, NULL);
}

/* ---- jobs ---- */

/* Takes the oldest job posted for `thread`: 1 and the job, 0 if there is none, FM_E_HANDLE for an unknown governor. */
FFM_EXPORT int32_t ffm_job_take(int64_t gov, int64_t thread, int64_t *target, int64_t *ticket) {
    *target = 0;
    *ticket = 0;
    ffm_lock(&ffm_mu);
    ffm_gov_state *s = ffm_find_locked(gov);
    int32_t r = s ? 0 : FM_E_HANDLE;
    for (int i = 0; s && i < s->njobs; i++) {
        if ((int64_t)s->jobs[i].thread != thread) continue;
        *target = (int64_t)s->jobs[i].job.target;
        *ticket = (int64_t)s->jobs[i].job.ticket;
        memmove(&s->jobs[i], &s->jobs[i + 1], (size_t)(s->njobs - i - 1) * sizeof s->jobs[0]);
        s->njobs--;
        r = 1;
        break;
    }
    ffm_unlock(&ffm_mu);
    return r;
}

/* How many jobs wait for `thread` (any thread: -1). */
FFM_EXPORT int64_t ffm_jobs_waiting(int64_t gov, int64_t thread) {
    ffm_lock(&ffm_mu);
    ffm_gov_state *s = ffm_find_locked(gov);
    int64_t n = s ? 0 : FM_E_HANDLE;
    for (int i = 0; s && i < s->njobs; i++) n += thread < 0 || (int64_t)s->jobs[i].thread == thread;
    ffm_unlock(&ffm_mu);
    return n;
}

typedef struct ffm_job_figures {
    int64_t status, kind, target, node, max_bytes, usage, hard_limit;
} ffm_job_figures;

FFM_EXPORT ffm_job_figures ffm_job_begin(int64_t target, int64_t ticket) {
    ffm_job_figures f;
    memset(&f, 0, sizeof f);
    fm_job job = {(uint64_t)target, (uint64_t)ticket};
    fm_job_info i;
    memset(&i, 0, sizeof i);
    i.size = sizeof i;
    f.status = fm_job_begin(job, &i);
    if (f.status != FM_OK) return f;
    f.kind = i.kind;
    f.target = (int64_t)i.target;
    f.node = (int64_t)i.node;
    f.max_bytes = i.max_bytes;
    f.usage = i.usage;
    f.hard_limit = i.hard_limit;
    return f;
}

FFM_EXPORT int32_t ffm_job_end(int64_t target, int64_t ticket, int64_t released) {
    fm_job job = {(uint64_t)target, (uint64_t)ticket};
    return fm_job_end(job, released);
}

/* ---- events ---- */

typedef struct ffm_event_figures {
    int64_t found, type, time_ms, node, account, bytes, limit, level;
} ffm_event_figures;

/* The oldest event kept (found = 1, its name in ffm_last_name), or found = 0. */
FFM_EXPORT ffm_event_figures ffm_event_take(int64_t gov) {
    ffm_event_figures f;
    memset(&f, 0, sizeof f);
    ffm_lock(&ffm_mu);
    ffm_gov_state *s = ffm_find_locked(gov);
    if (s && s->nevents > 0) {
        ffm_logged *e = &s->events[s->first];
        f.found = 1;
        f.type = e->ev.type;
        f.time_ms = (int64_t)e->ev.time_ms;
        f.node = (int64_t)e->ev.node;
        f.account = (int64_t)e->ev.account;
        f.bytes = e->ev.bytes;
        f.limit = e->ev.limit;
        f.level = e->ev.level;
        memcpy(ffm_name, e->name, FM_NAME_MAX);
        s->first = (s->first + 1) % FFM_EVENTS;
        s->nevents--;
    }
    ffm_unlock(&ffm_mu);
    return f;
}

/* Events dropped because nobody read them in time (the ring keeps the last FFM_EVENTS), and jobs lost because the
 * queue was full. */
FFM_EXPORT int64_t ffm_events_dropped(int64_t gov) {
    ffm_lock(&ffm_mu);
    ffm_gov_state *s = ffm_find_locked(gov);
    int64_t n = s ? s->events_dropped : FM_E_HANDLE;
    ffm_unlock(&ffm_mu);
    return n;
}

FFM_EXPORT int64_t ffm_jobs_dropped(int64_t gov) {
    ffm_lock(&ffm_mu);
    ffm_gov_state *s = ffm_find_locked(gov);
    int64_t n = s ? s->jobs_dropped : FM_E_HANDLE;
    ffm_unlock(&ffm_mu);
    return n;
}

/* ---- the process, the thread ---- */

typedef struct ffm_process_figures {
    int64_t status, private_bytes, working_set, peak_working_set, rss, pss, footprint;
} ffm_process_figures;

FFM_EXPORT ffm_process_figures ffm_process_memory(void) {
    ffm_process_figures f;
    memset(&f, 0, sizeof f);
    fm_process_memory m;
    memset(&m, 0, sizeof m);
    m.size = sizeof m;
    f.status = fm_process_memory_read(&m);
    f.private_bytes = m.private_bytes;
    f.working_set = m.working_set;
    f.peak_working_set = m.peak_working_set;
    f.rss = m.rss;
    f.pss = m.pss;
    f.footprint = m.footprint;
    return f;
}

/* An identifier of the calling OS thread, to check where a callback ran. */
FFM_EXPORT int64_t ffm_thread_id(void) {
#if defined(_WIN32)
    return (int64_t)GetCurrentThreadId();
#else
    static FFM_TLS char here;
    return (int64_t)(intptr_t)&here;
#endif
}
