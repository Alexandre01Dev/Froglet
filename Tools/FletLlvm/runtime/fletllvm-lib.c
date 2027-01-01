/*
 * fletllvm-lib.c — the runtime unit of a C library built by the Froglet-written frog (frog build --lib): the LLVM
 * backend's runtime (fletllvm-full-rt.c), CCMEL (froglet-rt.c, private to this unit) and the library boundary, whose
 * errors and texts are froglet-rt-lib.h's, the C backend's own, with the conversions fletllvm-lib.h declares.
 *
 * One translation unit, so that the boundary reaches the state the runtime keeps per unit: the caught-error stack,
 * the type and method caches, the Result definitions. Built once per toolchain and cached, with -fPIC and
 * -fvisibility=hidden; the library's link then makes every symbol but its public functions local.
 *
 * With FROGLET_RT_WORKERS, for a module that starts workers, that state is each thread's own: the library then has a
 * thread that runs all its code ("The thread of the library", below).
 */
#if !defined(_WIN32) && !defined(__APPLE__) && !defined(_GNU_SOURCE)
#define _GNU_SOURCE 1
#endif
#define FROGLET_RT_PRIVATE 1
/* The header of 8 bytes that the code of FullEmitter reads and writes (froglet-rt.h). */
#ifndef FROGLET_SHORT_CELLS
#define FROGLET_SHORT_CELLS 1
#endif
#ifndef FLETLLVM_NO_MAIN
#define FLETLLVM_NO_MAIN 1
#endif

#include <stdatomic.h>
#if defined(_WIN32)
#include <winsock2.h> /* before <windows.h>, as in fletllvm-full-rt.c */
#include <windows.h>
#else
#include <pthread.h>
#endif

#ifdef FLETLLVM_FLAT_LISTS
#if defined(FROGLET_RT_WORKERS) || defined(FLETLLVM_PAGE)
#error "Flat list storage requires a single, private library domain"
#endif
/* Only the reference-count inline helpers take this path. Keep the
 * collector itself, including its entry points and tracing, unchanged. */
#define froglet_cycle_candidate fletllvm_list_dropped
/* There is only one deferred block queue. No graph can reach the
 * collector, and releasing a list never recurses into another list. */
#undef FROGLET_GC_RESERVE_ENTRIES
#define FROGLET_GC_RESERVE_ENTRIES 0u
#endif
#include "fletllvm-full-rt.c"
#ifdef FLETLLVM_FLAT_LISTS
#undef froglet_cycle_candidate
static void fletllvm_list_leave(void);
#define froglet_world_safe_point fletllvm_list_leave
#endif
#include "froglet-rt-lib.h"
#ifdef FLETLLVM_FLAT_LISTS
#undef froglet_world_safe_point
#endif
#include "fletllvm-lib.h"
/* CCMEL, private to this unit. */
#ifdef FROGLET_RT_WORKERS
/* The library joins every thread and closes its world before returning.
 * A thread-exit destructor would retain a key into an unloadable image. */
#define FROGLET_RT_NO_THREAD_EXIT 1
struct FrogletWorkerShared;
struct FrogletChannelShared;
static bool fletllvm_crew_start(struct FrogletWorkerShared *);
static void fletllvm_crew_timer(double);
static FrogletClosure *fletllvm_crew_callback(FrogletValue, int32_t, FrogletStatus *);
static void fletllvm_crew_close(struct FrogletChannelShared *);
static FrogletValue fletllvm_crew_result(struct FrogletWorkerShared *, FrogletStatus *);
static FrogletValue fletllvm_crew_join(FrogletValue, FrogletStatus *);
static FrogletValue fletllvm_crew_receive(FrogletValue, FrogletStatus *);
static void fletllvm_crew_send(FrogletValue, FrogletValue, int64_t, FrogletStatus *);
/* The native implementation has no shutdown hook. Keep its definitions
 * intact and redirect just the spawn, timer and blocking dispatch sites.
 * Unexpected operands must break the build, never select detached threads. */
#define FLET_START_FrogletWorkerShared froglet_thread_start(FrogletWorkerShared
#define FLET_START_worker fletllvm_crew_start(worker
#define froglet_thread_start(a) FLET_START_##a)
#define FLET_TIMER_double froglet_workers_wait(double
#define FLET_TIMER_wait fletllvm_crew_timer(wait
#define froglet_workers_wait(a) FLET_TIMER_##a)
#define FLET_CALL_ending froglet_function_target(ending
#define FLET_CALL_closure froglet_function_target(closure
#define FLET_CALL_posted fletllvm_crew_callback(posted
#define froglet_function_target(a, ...) FLET_CALL_##a, __VA_ARGS__)
#define FLET_JOIN_FrogletValue froglet_worker_join_blocking(FrogletValue
#define FLET_JOIN_receiver fletllvm_crew_join(receiver
#define froglet_worker_join_blocking(a, ...) FLET_JOIN_##a, __VA_ARGS__)
#define FLET_RECV_FrogletValue froglet_channel_receive_blocking(FrogletValue
#define FLET_RECV_receiver fletllvm_crew_receive(receiver
#define froglet_channel_receive_blocking(a, ...) FLET_RECV_##a, __VA_ARGS__)
#define FLET_SEND_FrogletValue froglet_channel_send_blocking(FrogletValue
#define FLET_SEND_receiver fletllvm_crew_send(receiver
#define froglet_channel_send_blocking(a, ...) FLET_SEND_##a, __VA_ARGS__)
#define FLET_CLOSE_FrogletChannelShared froglet_channel_shared_close(FrogletChannelShared
#define FLET_CLOSE_channel fletllvm_crew_close(channel
#define FLET_CLOSE_idle fletllvm_crew_close(idle
#define froglet_channel_shared_close(a) FLET_CLOSE_##a)
#define FLET_RESULT_FrogletWorkerShared froglet_worker_take_result(FrogletWorkerShared
#define FLET_RESULT_worker fletllvm_crew_result(worker
#define froglet_worker_take_result(a, ...) FLET_RESULT_##a, __VA_ARGS__)
#endif
#if defined(FLETLLVM_NONEMPTY) || defined(FLETLLVM_CAPTURES)
/* Only callers in the audited private unit. Its declaration and definition
 * start with FrogletWorld. An unknown first argument must fail the build. */
#if defined(__clang__) || defined(__GNUC__)
__attribute__((noinline))
#endif
static uint64_t fletllvm_original_collect(FrogletWorld *, size_t);
static uint64_t fletllvm_settle(FrogletWorld *, size_t);
#define FLET_SETTLE_FrogletWorld fletllvm_original_collect(FrogletWorld
#define FLET_SETTLE_world fletllvm_settle(world
#define FLET_SETTLE_froglet_world_now fletllvm_settle(froglet_world_now
#define froglet_collect_some(a, ...) FLET_SETTLE_##a, __VA_ARGS__)
/* The worker's final request precedes the close of its domain. Preserve
 * the function definition and check this call at its original position. */
#define FLET_FINISH_void froglet_collect_cycles(void)
#define FLET_FINISH_ ((void)fletllvm_settle(froglet_world_now, SIZE_MAX))
#define froglet_collect_cycles(arg) FLET_FINISH_##arg
#endif
#include "fletllvm-allocator.h"
#if defined(FLETLLVM_NONEMPTY) || defined(FLETLLVM_CAPTURES)
#undef froglet_collect_cycles
#undef FLET_FINISH_
#undef FLET_FINISH_void
#undef froglet_collect_some
#undef FLET_SETTLE_FrogletWorld
#undef FLET_SETTLE_world
#undef FLET_SETTLE_froglet_world_now
#ifdef FLETLLVM_CAPTURES
#include "fletllvm-captures.h"
#else
/* Exactly the side-effect-free early return of froglet_collect_some.
 * The TLS count can be temporarily suppressed while paying down the
 * library's scheduling debt. Only the domain's actual queue is decisive. */
static uint64_t fletllvm_settle(FrogletWorld *world, size_t limit) {
    if (!world || world->collecting || world->releasing || !world->roots.count)
        return 0;
    return fletllvm_original_collect(world, limit);
}
#endif
#endif
#ifdef FROGLET_RT_WORKERS
#undef froglet_thread_start
#undef froglet_workers_wait
#undef froglet_function_target
#undef FLET_CALL_ending
#undef FLET_CALL_closure
#undef FLET_CALL_posted
#undef froglet_worker_join_blocking
#undef froglet_channel_receive_blocking
#undef froglet_channel_send_blocking
#undef froglet_channel_shared_close
#undef froglet_worker_take_result
#undef FLET_CLOSE_FrogletChannelShared
#undef FLET_CLOSE_channel
#undef FLET_CLOSE_idle
#undef FLET_RESULT_FrogletWorkerShared
#undef FLET_RESULT_worker
#undef FLET_START_FrogletWorkerShared
#undef FLET_START_worker
#undef FLET_TIMER_double
#undef FLET_TIMER_wait
#undef FLET_JOIN_FrogletValue
#undef FLET_JOIN_receiver
#undef FLET_RECV_FrogletValue
#undef FLET_RECV_receiver
#undef FLET_SEND_FrogletValue
#undef FLET_SEND_receiver
#include "fletllvm-lib-workers.h"
#endif

/* A caller's line to the library: where its calls leave their error. */
typedef struct FletLibView {
    /* First: the functions of froglet-rt-lib.h write the error there. */
    FrogletLibRuntime base;
    /* The life of the library it was made for; 0 when that one did not start. */
    uint64_t life;
    /* The calls it is in, one inside the other: destroyed meanwhile, it goes with the last. */
    int32_t calls;
    bool gone;
} FletLibView;

/* The library: its globals, its memory and the objects its callers hold. One in a process, or none. */
static struct {
    FletLlvmModule *module;
    FrogletWorld *world;
    /* Which start this is: an object of an earlier one holds nothing. */
    uint64_t life;
    /* The runtimes that use it: it stops with the last, unless runtime_shared started or joined it. */
    int64_t views;
    _Atomic bool stays;
    /* The calls it is in, one inside the other, and whether it stops when they end. */
    int32_t running;
    bool ending;
    bool starting, stopping;
} fletllvm_lib;

/* ── What the outside holds ──
 * A number in place of an address: a slot's place, how many times that place was given, and a mark of this library. What
 * was let go, what another library made and what nobody made are told from it, and never followed. It has 47 bits, as an
 * address has: some languages keep a pointer in a number of 53. */

#define FLET_LIB_PLACES 4096u /* in a block */
#define FLET_LIB_BLOCKS 4096u
#define FLET_LIB_RESTING 1024u /* places let go that wait before the first of them is given again */
#define FLET_LIB_VIEW UINT32_MAX /* the type of a runtime */
_Static_assert(sizeof(void *) == 8, "a number of 47 bits is written as a pointer");

typedef struct FletLibSlot {
    /* How many times the place was given, times 2^32, and its owners now: any thread changes it. The rest belongs to the
     * thread that is in the library. */
    _Atomic uint64_t state;
    FrogletValue value;
    uint32_t type;
    /* The place, from 1, that follows in the list this one is in: let go, or resting. */
    uint32_t next;
    uint64_t life;
} FletLibSlot;

static _Atomic(FletLibSlot *) fletllvm_lib_blocks[FLET_LIB_BLOCKS];
static uint32_t fletllvm_lib_places;
static uint32_t fletllvm_lib_resting_first, fletllvm_lib_resting_last, fletllvm_lib_resting;
static _Atomic uint32_t fletllvm_lib_let_go;

/* A runtime's mark is never an object's. */
static uint64_t fletllvm_lib_mark(uint32_t magic, bool runtime) {
    return (runtime ? 64u : 1u) + (magic >> 3) % 63u;
}

static FletLibSlot *fletllvm_lib_slot_at(uint32_t place) {
    FletLibSlot *block = atomic_load_explicit(&fletllvm_lib_blocks[place / FLET_LIB_PLACES], memory_order_acquire);
    return block == NULL ? NULL : &block[place % FLET_LIB_PLACES];
}

/* The slot a number names and which giving of its place it was, or NULL. */
static FletLibSlot *fletllvm_lib_slot_of(uint32_t magic, bool runtime, const void *number, uint32_t *place, uint32_t *uses) {
    uint64_t bits = (uint64_t)(uintptr_t)number;
    *place = (uint32_t)(bits & 0xFFFFFFu) - 1u;
    *uses = (uint32_t)(bits >> 24) & 0xFFFFu;
    if (bits >> 40 != fletllvm_lib_mark(magic, runtime) || *place >= FLET_LIB_PLACES * FLET_LIB_BLOCKS)
        return NULL;
    return fletllvm_lib_slot_at(*place);
}

static bool fletllvm_lib_is_held(const FletLibSlot *slot, uint32_t uses) {
    uint64_t state = atomic_load_explicit(&slot->state, memory_order_acquire);
    return state >> 32 == uses && (uint32_t)state != 0;
}

/* One owner more, or one less: false when nobody holds the slot as `uses` says. `*last`: nobody does any more. */
static bool fletllvm_lib_own(FletLibSlot *slot, uint32_t uses, int32_t more, bool *last) {
    uint64_t state = atomic_load_explicit(&slot->state, memory_order_relaxed);
    do {
        if (state >> 32 != uses || (uint32_t)state == 0 || (more > 0 && (uint32_t)state >= INT32_MAX))
            return false;
        *last = more < 0 && (uint32_t)state == 1;
    } while (!atomic_compare_exchange_weak_explicit(&slot->state, &state, more > 0 ? state + 1 : state - 1,
        memory_order_acq_rel, memory_order_relaxed));
    return true;
}

static void fletllvm_lib_rest(uint32_t place, FletLibSlot *slot) {
    slot->value = froglet_null();
    slot->next = 0;
    /* A stale number must never match a later giving of this slot. */
    if ((atomic_load_explicit(&slot->state, memory_order_relaxed) >> 32) == 0xFFFFu)
        return;
    if (fletllvm_lib_resting == 0)
        fletllvm_lib_resting_first = place + 1;
    else
        fletllvm_lib_slot_at(fletllvm_lib_resting_last - 1)->next = place + 1;
    fletllvm_lib_resting_last = place + 1;
    fletllvm_lib_resting++;
}

/* A new number, whose one owner is the caller, or NULL when there is no more room; `value` is taken either way. */
static void *fletllvm_lib_give(uint32_t magic, bool runtime, FrogletValue value, uint32_t type, uint64_t life) {
    /* The low 24 bits encode place + 1, with zero reserved. */
    bool full = fletllvm_lib_places == FLET_LIB_PLACES * FLET_LIB_BLOCKS - 1u;
    if (fletllvm_lib_resting <= FLET_LIB_RESTING && !full && fletllvm_lib_places % FLET_LIB_PLACES == 0) {
        FletLibSlot *block = (FletLibSlot *)calloc(FLET_LIB_PLACES, sizeof *block);
        if (block != NULL)
            atomic_store_explicit(&fletllvm_lib_blocks[fletllvm_lib_places / FLET_LIB_PLACES], block, memory_order_release);
        full = block == NULL;
    }
    uint32_t place;
    if (fletllvm_lib_resting > (full ? 0 : FLET_LIB_RESTING)) {
        place = fletllvm_lib_resting_first - 1;
        fletllvm_lib_resting_first = fletllvm_lib_slot_at(place)->next;
        fletllvm_lib_resting--;
    } else if (!full) {
        place = fletllvm_lib_places++;
    } else {
        froglet_release(&value);
        return NULL;
    }
    FletLibSlot *slot = fletllvm_lib_slot_at(place);
    slot->value = value;
    slot->type = type;
    slot->next = 0;
    slot->life = life;
    uint64_t uses = (atomic_load_explicit(&slot->state, memory_order_relaxed) >> 32) + 1;
    atomic_store_explicit(&slot->state, uses << 32 | 1u, memory_order_release);
    return (void *)(uintptr_t)(fletllvm_lib_mark(magic, runtime) << 40 | uses << 24 | (place + 1u));
}

/* Leaves a slot that nobody owns any more to the next sweep, from any thread, without waiting. */
static void fletllvm_lib_leave(uint32_t place, FletLibSlot *slot) {
    uint32_t first = atomic_load_explicit(&fletllvm_lib_let_go, memory_order_relaxed);
    do {
        slot->next = first;
    } while (!atomic_compare_exchange_weak_explicit(&fletllvm_lib_let_go, &first, place + 1, memory_order_release,
        memory_order_relaxed));
}

static void fletllvm_lib_end_view(FletLibView *view);

/* Releases what the objects let go since the last time held. Before a call, and after it. */
static void fletllvm_lib_sweep(void) {
    flet_release_forgotten();
    if (atomic_load_explicit(&fletllvm_lib_let_go, memory_order_relaxed) == 0)
        return;
    uint32_t next = atomic_exchange_explicit(&fletllvm_lib_let_go, 0, memory_order_acquire);
    while (next != 0) {
        uint32_t place = next - 1;
        FletLibSlot *slot = fletllvm_lib_slot_at(place);
        next = slot->next;
        FrogletValue value = slot->value;
        uint32_t type = slot->type;
        fletllvm_lib_rest(place, slot);
        if (type == FLET_LIB_VIEW)
            fletllvm_lib_end_view((FletLibView *)value.payload.reference);
        else
            froglet_release(&value);
    }
}

/* ── Who is in the library ──
 * One thread at a time; the others wait. The thread that is in it comes in again, from a function of the caller. */

#if defined(_WIN32)
static SRWLOCK fletllvm_lib_gate = SRWLOCK_INIT;
#define FLET_LIB_SHUT() AcquireSRWLockExclusive(&fletllvm_lib_gate)
#define FLET_LIB_TRY() (TryAcquireSRWLockExclusive(&fletllvm_lib_gate) != 0)
#define FLET_LIB_OPEN() ReleaseSRWLockExclusive(&fletllvm_lib_gate)
#define FLET_LIB_THREAD() ((uintptr_t)GetCurrentThreadId())
#else
static pthread_mutex_t fletllvm_lib_gate = PTHREAD_MUTEX_INITIALIZER;
#define FLET_LIB_SHUT() pthread_mutex_lock(&fletllvm_lib_gate)
#define FLET_LIB_TRY() (pthread_mutex_trylock(&fletllvm_lib_gate) == 0)
#define FLET_LIB_OPEN() pthread_mutex_unlock(&fletllvm_lib_gate)
#define FLET_LIB_THREAD() ((uintptr_t)pthread_self())
#endif

static _Atomic uintptr_t fletllvm_lib_inside; /* 0: nobody */
static _Atomic uintptr_t fletllvm_lib_latest; /* the last thread that was */
static int32_t fletllvm_lib_depth;

/* ── The thread of the library ── */

typedef void (*FletLibErrand)(void *with);

#ifdef FROGLET_RT_WORKERS
/* The runtime's state is its thread's (froglet-rt-workers.h). A thread of the library's own holds it, from its start to its
 * end; the thread that is in the library has it run what it asks for, and runs meanwhile what it is asked: the functions of
 * the caller, which are called where they were given. One of the two works at a time. */
typedef struct FletLibAsked {
    FletLibErrand run;
    void *with;
    bool done;
} FletLibAsked;

static FrogletLock fletllvm_lib_turn = FROGLET_LOCK_STATIC;
static FrogletCond fletllvm_lib_news;
static bool fletllvm_lib_news_made;
static FletLibAsked *fletllvm_lib_asked[2]; /* of the caller, of the library's thread */
static _Atomic uintptr_t fletllvm_lib_home;
static bool fletllvm_lib_home_ends;
static FletLibThread fletllvm_lib_host;

/* Has the other side run something, and runs what that side asks for until it is done. */
static void fletllvm_lib_ask(int32_t whom, FletLibErrand run, void *with) {
    FletLibAsked asked = { run, with, false };
    froglet_lock(&fletllvm_lib_turn);
    fletllvm_lib_asked[whom] = &asked;
    froglet_cond_broadcast(&fletllvm_lib_news);
    while (!asked.done) {
        FletLibAsked *mine = fletllvm_lib_asked[1 - whom];
        if (mine == NULL) {
            froglet_cond_wait(&fletllvm_lib_news, &fletllvm_lib_turn);
            continue;
        }
        fletllvm_lib_asked[1 - whom] = NULL;
        froglet_unlock(&fletllvm_lib_turn);
        mine->run(mine->with);
        froglet_lock(&fletllvm_lib_turn);
        mine->done = true;
        froglet_cond_broadcast(&fletllvm_lib_news);
    }
    froglet_unlock(&fletllvm_lib_turn);
}

static void fletllvm_lib_live(void) {
    froglet_lock(&fletllvm_lib_turn);
    while (!fletllvm_lib_home_ends) {
        FletLibAsked *mine = fletllvm_lib_asked[1];
        if (mine == NULL) {
            froglet_cond_wait(&fletllvm_lib_news, &fletllvm_lib_turn);
            continue;
        }
        fletllvm_lib_asked[1] = NULL;
        froglet_unlock(&fletllvm_lib_turn);
        mine->run(mine->with);
        froglet_lock(&fletllvm_lib_turn);
        mine->done = true;
        froglet_cond_broadcast(&fletllvm_lib_news);
    }
    fletllvm_lib_home_ends = false;
    atomic_store_explicit(&fletllvm_lib_home, 0, memory_order_relaxed);
    froglet_cond_broadcast(&fletllvm_lib_news);
    froglet_unlock(&fletllvm_lib_turn);
}

#if defined(_WIN32)
static DWORD WINAPI fletllvm_lib_thread(LPVOID nothing) {
    (void)nothing;
    atomic_store_explicit(&fletllvm_lib_home, FLET_LIB_THREAD(), memory_order_relaxed);
    fletllvm_lib_live();
    return 0;
}
#else
static void *fletllvm_lib_thread(void *nothing) {
    atomic_store_explicit(&fletllvm_lib_home, FLET_LIB_THREAD(), memory_order_relaxed);
    fletllvm_lib_live();
    return nothing;
}
#endif

/* Starts the library's thread when it has none. */
static bool fletllvm_lib_settle(void) {
    if (!fletllvm_lib_news_made) {
        froglet_cond_init(&fletllvm_lib_news);
        fletllvm_lib_news_made = true;
    }
    if (atomic_load_explicit(&fletllvm_lib_home, memory_order_relaxed) != 0)
        return true;
    /* Until the thread says who it is, nobody else is it. */
    atomic_store_explicit(&fletllvm_lib_home, 1, memory_order_relaxed);
    bool started = fletllvm_thread_begin(&fletllvm_lib_host, fletllvm_lib_thread, NULL);
    if (!started)
        atomic_store_explicit(&fletllvm_lib_home, 0, memory_order_relaxed);
    return started;
}

/* Ends it, once the library has stopped: another start has another thread, with a runtime as new. */
static void fletllvm_lib_unsettle(void) {
    froglet_lock(&fletllvm_lib_turn);
    fletllvm_lib_home_ends = true;
    froglet_cond_broadcast(&fletllvm_lib_news);
    froglet_unlock(&fletllvm_lib_turn);
    fletllvm_thread_join(fletllvm_lib_host);
}

static bool fletllvm_lib_at_home(void) {
    return atomic_load_explicit(&fletllvm_lib_home, memory_order_relaxed) == FLET_LIB_THREAD();
}

/* `run`, on the library's thread. False when there is none: the machine gives no more threads. */
static bool fletllvm_lib_inside_do(FletLibErrand run, void *with) {
    if (fletllvm_lib_at_home()) {
        run(with);
        return true;
    }
    if (!fletllvm_lib_settle())
        return false;
    fletllvm_lib_ask(1, run, with);
    /* A pressure callback can close the world and start a new one. The
     * worker is still waiting for that callback to return: only the outer
     * request can wait for the worker itself to exit. */
    if (fletllvm_lib_depth == 1 && fletllvm_lib.module == NULL && fletllvm_lib.running == 0)
        fletllvm_lib_unsettle();
    return true;
}
#else
static bool fletllvm_lib_at_home(void) {
    return false;
}

static bool fletllvm_lib_inside_do(FletLibErrand run, void *with) {
    run(with);
    return true;
}
#endif

/* A function of the caller's that the program holds. Once it does no more, the function waits here to be released out of the
 * library: what that runs may call it again. */
typedef struct FletLibGiven {
    FletLlvmLibFunction function;
    const FletLlvmLibType *type;
    uint32_t magic;
    struct FletLibGiven *next;
} FletLibGiven;

static FletLibGiven *fletllvm_lib_given_back;

static FletLibGiven *fletllvm_lib_take_back(void) {
    FletLibGiven *first = fletllvm_lib_given_back;
    fletllvm_lib_given_back = NULL;
    return first;
}

static void fletllvm_lib_drop_all(FletLibGiven *given) {
    while (given != NULL) {
        FletLibGiven *next = given->next;
        fletllvm_lib_function_drop(&given->function);
        free(given);
        given = next;
    }
}

/* Runs `run` in the library: once nobody else is, on the thread that holds its state. */
static bool fletllvm_lib_do(FletLibErrand run, void *with) {
#ifdef FROGLET_RT_WORKERS
    /* A child cannot enter its own parent's domain through an extern.
     * The parent may be joining it while holding the library gate. */
    if (fletllvm_crew_self != NULL)
        return false;
#endif
    uintptr_t own = FLET_LIB_THREAD();
    bool comes = atomic_load_explicit(&fletllvm_lib_inside, memory_order_relaxed) != own && !fletllvm_lib_at_home();
    if (comes) {
        FLET_LIB_SHUT();
        atomic_store_explicit(&fletllvm_lib_inside, own, memory_order_relaxed);
    }
    fletllvm_lib_depth++;
    bool done = fletllvm_lib_inside_do(run, with);
    fletllvm_lib_depth--;
    if (comes) {
        FletLibGiven *given = fletllvm_lib_take_back();
        atomic_store_explicit(&fletllvm_lib_latest, own, memory_order_relaxed);
        atomic_store_explicit(&fletllvm_lib_inside, 0, memory_order_relaxed);
        FLET_LIB_OPEN();
        fletllvm_lib_drop_all(given);
    }
    return done;
}

/* ── The runtime's life ── */

/* What froglet_lib_leave does at the end of a call, but that it does not look for cycles each time when that is long. To find
 * those a call left, the collector walks all that the cells it was told of reach: a method of an object that holds a million
 * others would cost what a million do. A walk that found next to nothing is made up for by the calls that follow,
 * FLET_LIB_WALK cells each, before there is another; a buffer that fills up is collected all the same
 * (froglet_cycle_candidate), and so is a library that grew by a quarter (froglet_gc_has_grown). */
#define FLET_LIB_WALK 16u
static uint64_t fletllvm_lib_owed;

#ifdef FLETLLVM_FLAT_LISTS
#include "fletllvm-list-storage.h"
#endif

/* Private to this library, under the entry lock. Only the outermost call
 * can rely on a complete release at return. An earlier call may have left
 * work pending or requested that collection be deferred. In either case
 * the original body (-1) preserves the next admissions and their order. */
int32_t fletllvm_lib_graph_storage(FletLlvmModule *mod, int32_t class_id, int32_t count) {
    const FrogletWorld *world = froglet_world_now;
    if (world == NULL || world != fletllvm_lib.world || fletllvm_lib.running != 1 ||
        fletllvm_lib.starting || fletllvm_lib.stopping ||
        world->roots.count != 0 || world->collecting || world->releasing ||
        world->gc_idle_only || world->gc_budget_ns != 0 || fletllvm_lib_owed > FLET_LIB_WALK ||
        world->gc_last_walked > FROGLET_GC_CALL_WALK)
        return -1;
    /* A walk triggered by growth can change the next threshold even if
     * the call leaves no roots. Stay away from the boundary. */
    if (world->gc_bytes_next <= world->bytes || world->gc_bytes_next - world->bytes <= (uint64_t)count * 4096u)
        return -1;
    if (froglet_oom_catchable)
        return 1;
    /* A later memory_configure can change the quota or enable injection.
     * Warm a pool or drain one whose capacity was reduced. Otherwise a
     * balanced take/return leaves its depth unchanged. */
    int32_t slot = froglet_pool_class(mod->classes[class_id].rt_def.cell_size);
    if (slot >= FROGLET_POOL_CLASSES)
        return 0;
    int32_t depth = froglet_pool_depth[slot];
    return depth > froglet_pool_capacity || (froglet_pool_capacity > 0 && depth < count);
}

static inline uint64_t fletllvm_lib_passes(const FrogletWorld *world) {
#ifdef FLETLLVM_CAPTURES
    return world->collections + fletllvm_capture_batches;
#else
    return world->collections;
#endif
}

static void fletllvm_lib_ends(void) {
    const FrogletWorld *world = fletllvm_lib.world;
    uint64_t life = fletllvm_lib.life;
    if (froglet_cycle_root_count == 0) {
        froglet_lib_leave();
        return;
    }
    if (fletllvm_lib_owed > FLET_LIB_WALK && !froglet_gc_has_grown()) {
        fletllvm_lib_owed -= FLET_LIB_WALK;
        froglet_cycle_root_count = 0;
        froglet_lib_leave();
        if (fletllvm_lib.world != NULL && life == fletllvm_lib.life)
            froglet_cycle_root_count = world->roots.count;
        return;
    }
    uint64_t passes = fletllvm_lib_passes(world), freed = world->cycle_cells_freed, walked = 0;
    /* The collector counts the cells that can be on a cycle: what else a list or a map holds is walked too. */
    for (size_t k = 0; k < world->roots.count; k++) {
        FrogletNode root = world->roots.items[k];
        uint8_t type = froglet_node_type(root);
        if (type == FROGLET_LIST)
            walked += (uint64_t)((const FrogletList *)froglet_node_cell(root))->count;
        else if (type == FROGLET_MAP || type == FROGLET_SET)
            walked += (uint64_t)((const FrogletMap *)froglet_node_cell(root))->count;
    }
    froglet_lib_leave();
    /* A pressure handler can destroy the last view or even start a new life. */
    if (fletllvm_lib.world != NULL && life == fletllvm_lib.life && fletllvm_lib_passes(world) != passes) {
        walked += world->gc_last_walked;
        fletllvm_lib_owed = (world->cycle_cells_freed - freed) * 4u < walked ? walked : 0;
    }
}

/* The caught-error stack of the call that just ended: a failed call can leave entries a catch would have popped. */
static void fletllvm_lib_reset_caught(int32_t count) {
    for (int32_t i = count; i < fletllvm_caught_count; i++)
        froglet_release(&fletllvm_caught[i]);
    if (fletllvm_caught_count > count)
        fletllvm_caught_count = count;
}

/* The globals, the constants and the class fields' default values: every cell the module holds. */
static void fletllvm_lib_release_globals(void) {
    FletLlvmModule *mod = fletllvm_lib.module;
    /* What waits for its time or its turn is of this life, as is what the last Error thrown holds. */
    froglet_futures_release();
    fletllvm_lib_reset_caught(0);
    fletllvm_drop_thrown(fletllvm_take_thrown());
#ifdef FLETLLVM_PAGE
    froglet_dom_release();
#endif
    if (mod == NULL)
        return;
    fletllvm_free_made_errors(mod);
    for (int32_t i = 0; mod->globals != NULL && i < mod->global_count; i++)
        froglet_release(&mod->globals[i]);
    for (int32_t i = 0; mod->consts != NULL && i < mod->const_count; i++)
        froglet_release(&mod->consts[i]);
    for (int32_t i = 0; mod->classes != NULL && i < mod->class_count; i++)
        for (int32_t f = 0; f < mod->classes[i].field_count && mod->classes[i].fields != NULL; f++)
            froglet_release(&mod->classes[i].fields[f].default_value);
    free(fletllvm_caught);
    fletllvm_caught = NULL;
    fletllvm_caught_capacity = 0;
}

/* What the classes answer their methods' names with (fletllvm_method_entry): the call sites keep the addresses of these from
 * one life of the library to the next, whose classes have the same numbers. */
static FletLlvmMethodEntry **fletllvm_lib_entries;

static void fletllvm_lib_keep_entries(const FletLlvmModule *mod) {
    if (fletllvm_lib_entries == NULL && mod->classes != NULL)
        fletllvm_lib_entries = (FletLlvmMethodEntry **)calloc((size_t)mod->class_count + 1, sizeof *fletllvm_lib_entries);
    for (int32_t i = 0; fletllvm_lib_entries != NULL && mod->classes != NULL && i < mod->class_count; i++)
        fletllvm_lib_entries[i] = mod->classes[i].entries;
}

static void fletllvm_lib_find_entries(FletLlvmModule *mod) {
    for (int32_t i = 0; fletllvm_lib_entries != NULL && i < mod->class_count; i++)
        mod->classes[i].entries = fletllvm_lib_entries[i];
}

/* The module's tables, once its cells are released; and the caches that remember it by address. */
static void fletllvm_lib_free_module(FletLlvmModule *mod) {
#ifdef FROGLET_RT_WORKERS
    /* All children have returned, including their thread-local cleanup. */
    fletllvm_main_mod = NULL;
    froglet_kept_texts_free();
#endif
    fletllvm_lib_keep_entries(mod);
    if (mod->const_cstrs != NULL)
        for (int32_t i = 0; i < mod->const_count; i++)
            free(mod->const_cstrs[i]);
    free(mod->const_cstrs);
    free(mod->type_tests);
    for (int32_t i = 0; mod->funcs != NULL && i < mod->func_count; i++)
        free(mod->funcs[i].params);
    for (int32_t i = 0; mod->classes != NULL && i < mod->class_count; i++) {
        free(mod->classes[i].fields);
        free(mod->classes[i].methods);
        free((void *)mod->classes[i].assignable);
        free(mod->classes[i].ref_offsets);
    }
    for (int32_t i = 0; mod->enums != NULL && i < mod->enum_count; i++) {
        const FletLlvmEnumDesc *e = &mod->enums[i];
        for (int32_t v = 0; e->types != NULL && v < e->variant_count; v++)
            free(e->types[v]);
        free(e->types);
        free(e->arities);
        free((void *)mod->enums[i].variant_names);
        free(mod->enums[i].variant_defs);
    }
    for (int32_t i = 0; mod->records != NULL && i < mod->record_count; i++) {
        free(mod->records[i].slots);
        free(mod->records[i].types);
        free((void *)mod->records[i].field_names);
        free((void *)mod->records[i].field_types);
    }
    free((void *)mod->global_names);
    free(mod->globals);
    free(mod->consts);
    free(mod->funcs);
    free(mod->classes);
    free(mod->enums);
    free(mod->records);
    free((void *)mod->natives);
    free(mod->native_ids);
    free(mod->method_ids);
    free(mod->enum_cells);
    free(mod);
    memset(fletllvm_type_cache, 0, sizeof fletllvm_type_cache);
    memset(fletllvm_method_cache, 0, sizeof fletllvm_method_cache);
    fletllvm_active_mod = NULL;
    fletllvm_result_defs = NULL;
    fletllvm_result_def_count = 0;
    fletllvm_fory_forget();
}

/* The end of the library: what its objects hold is released (their numbers wait for their release), then its globals, then
 * the cycles and the error objects left, then its memory. */
static void fletllvm_lib_stop(void) {
    fletllvm_lib.stopping = true;
    /* No callback may read a partially dismantled module or create a
     * handle after its slot has already been swept. */
    flet_forget_callbacks();
#ifdef FROGLET_RT_WORKERS
    fletllvm_crew_stop();
#endif
    for (uint32_t place = 0; place < fletllvm_lib_places; place++) {
        FletLibSlot *slot = fletllvm_lib_slot_at(place);
        FrogletValue value = slot->value;
        if (slot->life == fletllvm_lib.life) {
            slot->value = froglet_null();
            slot->life = 0;
            froglet_release(&value);
        }
    }
    fletllvm_lib_release_globals();
    fletllvm_lib_owed = 0;
    froglet_lib_leave();
    /* Twice: the first retires what the last call kept, the second frees what was retired. */
    froglet_error_objects_release();
    froglet_error_objects_release();
    froglet_mem_free(froglet_caught_errors);
    froglet_caught_errors = NULL;
    froglet_caught_capacity = 0;
    froglet_caught_count = 0;
#ifdef FLETLLVM_FLAT_LISTS
    fletllvm_list_return(SIZE_MAX);
    froglet_nodes_release(fletllvm_lib.world, &fletllvm_list_storage);
    fletllvm_list_returns = 0;
#endif
    froglet_pool_drain();
    /* The world goes last: what is still alive in it now is a leak, reported with FROGLET_LEAK_REPORT set. */
    froglet_world_close(fletllvm_lib.world, NULL, NULL);
    fletllvm_lib_free_module(fletllvm_lib.module);
    fletllvm_lib.module = NULL;
    fletllvm_lib.world = NULL;
    fletllvm_lib.stays = false;
    fletllvm_lib.ending = false;
    fletllvm_lib.stopping = false;
#ifdef FROGLET_RT_WORKERS
    atomic_store(&fletllvm_crew_closing, false);
#endif
}

/* A sweep can retire the last private view. Its caller may still need the
 * world, including when another slot follows the view in that same sweep. */
static void fletllvm_lib_finish(void) {
    if (fletllvm_lib.ending && !fletllvm_lib.stopping && fletllvm_lib.running == 0 && fletllvm_lib.views == 0 &&
            !fletllvm_lib.stays && fletllvm_lib.module != NULL)
        fletllvm_lib_stop();
}

/* An object released in a sweep or at the end of a call can run foreign
 * code. Even if it destroys the last view, the world must outlive the
 * entire release, including the native queue that called the destructor. */
static void fletllvm_lib_done(void) {
    fletllvm_lib.running--;
    fletllvm_lib_finish();
}

#ifndef FROGLET_RT_WORKERS
static bool fletllvm_lib_inside_callback(void) {
    return atomic_load_explicit(&fletllvm_lib_inside, memory_order_relaxed) == FLET_LIB_THREAD();
}

/* A retained C callback can arrive between calls to the library. It has
 * no runtime view of its own. Pin the world until the shim has converted
 * and released the result, even if the callback destroys the last view. */
static bool fletllvm_lib_pin_callback(FletKept *place, uintptr_t number) {
    bool outside = !fletllvm_lib_inside_callback();
    if (__atomic_load_n(&place->state, __ATOMIC_ACQUIRE) != number)
        return false;
    if (outside) {
        /* A retained C function may run at exit on a thread other than
         * the one that registered it. Never wait on that thread: the
         * library could be inside C waiting for it to return. */
        bool owner = flet_callback_mine(place);
        if (owner)
            FLET_LIB_SHUT();
        else if (!(number & FLET_CALLBACK_KEEP) || !FLET_LIB_TRY())
            return false;
        if (__atomic_load_n(&place->state, __ATOMIC_ACQUIRE) != number || (!owner && !place->stays)) {
            FLET_LIB_OPEN();
            return false;
        }
        atomic_store_explicit(&fletllvm_lib_inside, FLET_LIB_THREAD(), memory_order_relaxed);
        froglet_world_enter(fletllvm_lib.world);
        fletllvm_active_mod = fletllvm_lib.module;
    }
#ifdef FROGLET_FUEL
    if (!fletllvm_lib.running && !fletllvm_lib.starting)
        froglet_fuel_begin_tick();
#endif
    fletllvm_lib_depth++;
    fletllvm_lib.running++;
    return true;
}

static void fletllvm_lib_unpin_callback(void) {
    if (fletllvm_lib.running == 1 && !fletllvm_lib.starting) {
        fletllvm_lib_reset_caught(0);
        fletllvm_lib_sweep();
        fletllvm_drop_thrown(fletllvm_take_thrown());
        fletllvm_lib_ends();
    }
    fletllvm_lib_done();
    if (--fletllvm_lib_depth == 0) {
        FletLibGiven *given = fletllvm_lib_take_back();
        atomic_store_explicit(&fletllvm_lib_latest, FLET_LIB_THREAD(), memory_order_relaxed);
        atomic_store_explicit(&fletllvm_lib_inside, 0, memory_order_relaxed);
        FLET_LIB_OPEN();
        fletllvm_lib_drop_all(given);
    }
}
#endif

#ifdef FROGLET_RT_WORKERS
/* Serialize a child's invalidation and publication with a host restarting
 * or destroying the same runtime. Never wait for a child under this lock. */
static FrogletLock fletllvm_lib_retiring = FROGLET_LOCK_STATIC;

static void fletllvm_lib_retire_views(void) {
    if (fletllvm_lib.module == NULL || fletllvm_lib.stays || fletllvm_lib.stopping || fletllvm_lib.starting)
        return;
    froglet_lock(&fletllvm_lib_retiring);
    froglet_unlock(&fletllvm_lib_retiring);
    froglet_world_enter(fletllvm_lib.world);
    fletllvm_lib.running++;
    fletllvm_lib_sweep();
    fletllvm_lib_done();
}
#endif

/* Starts the library: its memory, then the module's top-level code, its globals' initialisers. No entry function is
 * called. The error goes to `view`. */
static int32_t fletllvm_lib_start(FletLibView *view, const FrogletWorldConfig *config) {
    static uint64_t lives;
    fletllvm_lib.world = froglet_world_open(config);
    if (fletllvm_lib.world == NULL)
        return froglet_lib_fail_text(&view->base, FROGLET_OUT_OF_MEMORY, "The runtime's world could not be opened.");
#ifdef FLETLLVM_FLAT_LISTS
    if (!fletllvm_list_open(fletllvm_lib.world)) {
        froglet_world_close(fletllvm_lib.world, NULL, NULL);
        fletllvm_lib.world = NULL;
        return froglet_lib_fail_text(&view->base, FROGLET_OUT_OF_MEMORY, "The runtime's world could not be opened.");
    }
#endif
    FletLlvmModule *mod = fletllvm_module_alloc();
    if (mod == NULL) {
#ifdef FLETLLVM_FLAT_LISTS
        froglet_nodes_release(fletllvm_lib.world, &fletllvm_list_storage);
#endif
        froglet_world_close(fletllvm_lib.world, NULL, NULL);
        fletllvm_lib.world = NULL;
        return froglet_lib_fail_text(&view->base, FROGLET_OUT_OF_MEMORY, "The module could not be allocated.");
    }
    fletllvm_lib.module = mod;
    fletllvm_lib.life = ++lives;
    fletllvm_lib_owed = 0;
    fletllvm_lib.views = 0;
#ifdef FROGLET_FUEL
    froglet_fuel_begin_tick();
#endif
    FrogletStatus status = FROGLET_OK;
#ifdef FLETLLVM_PAGE
    uint64_t mark = froglet_futures_mark();
#endif
    fletllvm_init_module(mod, &status);
    if (status.code == NULL) {
        fletllvm_lib_find_entries(mod);
        fletllvm_bind_results(mod);
        fletllvm_mark_error_classes(mod);
#ifdef FROGLET_RT_WORKERS
        fletllvm_main_mod = mod;
        froglet_workers_program(&fletllvm_worker_program);
#endif
        fletllvm_program_main(mod, &status);
    }
    /* A page never waits: what its top-level code left goes on after its host's first call. */
#ifdef FLETLLVM_PAGE
    if (status.code == NULL)
        fletllvm_page_go_on(mark, &status);
#else
    if (status.code == NULL)
        froglet_futures_settle(&status);
#endif
    if (status.code != NULL) {
        int32_t failed = froglet_lib_failed(&view->base, &status);
        fletllvm_lib_stop();
        return failed;
    }
    fletllvm_lib_reset_caught(0);
    froglet_lib_leave();
    fletllvm_lib_owed = 0;
    return FROGLET_LIB_OK;
}

typedef struct FletLibStart {
    uint32_t magic;
    void **runtime;
    const FrogletWorldConfig *config;
    bool shared;
    int32_t outcome;
} FletLibStart;

static void fletllvm_lib_begin(void *with) {
    FletLibStart *asked = (FletLibStart *)with;
#ifdef FROGLET_RT_WORKERS
    fletllvm_lib_retire_views();
#endif
    FletLibView *view = (FletLibView *)calloc(1, sizeof *view);
    if (view == NULL)
        return;
    FrogletValue held = froglet_null();
    held.payload.reference = view;
    void *number = fletllvm_lib_give(asked->magic, true, held, FLET_LIB_VIEW, 0);
    if (number == NULL) {
        free(view);
        return;
    }
    if (fletllvm_lib.stopping || fletllvm_lib.starting) {
        asked->outcome = froglet_lib_misuse(&view->base, "The library is starting or shutting down.");
    } else if (fletllvm_lib.module == NULL) {
        fletllvm_lib.starting = true;
        asked->outcome = fletllvm_lib_start(view, asked->config);
        fletllvm_lib.starting = false;
    } else if (!asked->shared) {
        asked->outcome = froglet_lib_misuse(&view->base, "A runtime of this library is alive already: destroy it first. "
            "The library's globals are its runtime's, so there is one runtime at a time.");
    } else {
        asked->outcome = FROGLET_LIB_OK;
    }
    if (asked->outcome == FROGLET_LIB_OK) {
        view->life = fletllvm_lib.life;
        fletllvm_lib.views++;
        fletllvm_lib.stays = fletllvm_lib.stays || asked->shared;
        /* A shared view may have joined during the last private call. */
        fletllvm_lib.ending = false;
    }
    /* Initializers can call foreign functions. Publish even an error view
     * only once the initializer no longer needs it. */
    *asked->runtime = number;
}

int32_t fletllvm_lib_runtime_create(uint32_t magic, void **runtime, const FrogletWorldConfig *config) {
    if (runtime == NULL)
        return FROGLET_LIB_MISUSE;
    *runtime = NULL;
    FletLibStart asked = { magic, runtime, config, false, FROGLET_LIB_FAILED };
    fletllvm_lib_do(fletllvm_lib_begin, &asked);
    return asked.outcome;
}

int32_t fletllvm_lib_runtime_shared(uint32_t magic, void **runtime) {
    if (runtime == NULL)
        return FROGLET_LIB_MISUSE;
    *runtime = NULL;
    FletLibStart asked = { magic, runtime, NULL, true, FROGLET_LIB_FAILED };
    fletllvm_lib_do(fletllvm_lib_begin, &asked);
    return asked.outcome;
}

/* The memory of a runtime the caller holds, or NULL. */
static FletLibView *fletllvm_lib_view(uint32_t magic, const void *runtime) {
    uint32_t place, uses;
    FletLibSlot *slot = fletllvm_lib_slot_of(magic, true, runtime, &place, &uses);
    return slot != NULL && fletllvm_lib_is_held(slot, uses) ? (FletLibView *)slot->value.payload.reference : NULL;
}

static bool fletllvm_lib_is_live(const FletLibView *view) {
    return view != NULL && !fletllvm_lib.stopping && fletllvm_lib.module != NULL && view->life == fletllvm_lib.life;
}

static void fletllvm_lib_free_view(FletLibView *view) {
    froglet_lib_clear(&view->base);
    free(view);
}

typedef struct FletLibEnd {
    uint32_t magic;
    void *runtime;
} FletLibEnd;

static void fletllvm_lib_end(void *with) {
    const FletLibEnd *asked = (const FletLibEnd *)with;
    uint32_t place, uses;
    bool last;
    FletLibSlot *slot = fletllvm_lib_slot_of(asked->magic, true, asked->runtime, &place, &uses);
    if (slot == NULL)
        return;
    if (!fletllvm_lib_own(slot, uses, -1, &last)) {
#ifdef FROGLET_RT_WORKERS
        /* A child may have invalidated this view between host calls. */
        fletllvm_lib_retire_views();
#endif
        return;
    }
    FletLibView *view = (FletLibView *)slot->value.payload.reference;
    fletllvm_lib_rest(place, slot);
    fletllvm_lib_end_view(view);
    fletllvm_lib_finish();
}

static void fletllvm_lib_end_view(FletLibView *view) {
    if (fletllvm_lib_is_live(view) && --fletllvm_lib.views == 0 && !fletllvm_lib.stays) {
        /* A callback may free the host context as soon as destroy returns,
         * before the pending pressure event of the outer call. */
        froglet_world_set_pressure_handler(fletllvm_lib.world, NULL, NULL);
#ifdef FLETLLVM_PAGE
        /* And before the next question of the page that is in that call: its host is not asked again (FLET3301). */
        froglet_dom_host = NULL;
        froglet_dom_context = NULL;
#endif
        fletllvm_lib.ending = true;
    }
    if (view->calls > 0)
        view->gone = true;
    else
        fletllvm_lib_free_view(view);
}

void fletllvm_lib_runtime_destroy(uint32_t magic, void *runtime) {
    FletLibEnd asked = { magic, runtime };
    uint32_t place, uses;
    bool last;
    FletLibSlot *slot = fletllvm_lib_slot_of(magic, true, runtime, &place, &uses);
    if (slot == NULL)
        return;
#ifdef FROGLET_RT_WORKERS
    /* A child cannot wait for the domain it runs in to join it. */
    if (fletllvm_crew_self != NULL) {
        froglet_lock(&fletllvm_lib_retiring);
        if (fletllvm_lib_own(slot, uses, -1, &last))
            fletllvm_lib_leave(place, slot);
        froglet_unlock(&fletllvm_lib_retiring);
        return;
    }
#endif
    if (!fletllvm_lib.stays) {
        fletllvm_lib_do(fletllvm_lib_end, &asked);
        return;
    }
    /* Nothing stops with it: a collector's thread lets go of its runtime without waiting for the call that is running. */
    if (fletllvm_lib_own(slot, uses, -1, &last))
        fletllvm_lib_leave(place, slot);
}

const char *fletllvm_lib_error_code(uint32_t magic, const void *runtime) {
    const FletLibView *view = fletllvm_lib_view(magic, runtime);
    return view != NULL ? froglet_lib_code(&view->base) : FROGLET_LIB_MISUSE_CODE;
}

const char *fletllvm_lib_error_message(uint32_t magic, const void *runtime) {
    const FletLibView *view = fletllvm_lib_view(magic, runtime);
    return view != NULL ? froglet_lib_message(&view->base) : "The runtime is NULL, or not one this library created.";
}

void fletllvm_lib_string_free(FletLlvmLibText *text) {
    if (text == NULL)
        return;
    free(text->utf8);
    text->utf8 = NULL;
    text->length = 0;
}

int32_t fletllvm_lib_string_set(FletLlvmLibText *text, const char *bytes, size_t length) {
    if (text == NULL || (bytes == NULL && length > 0) || length > (size_t)INT32_MAX)
        return FROGLET_LIB_MISUSE;
    char *copy = (char *)malloc(length + 1);
    if (copy == NULL)
        return FROGLET_LIB_FAILED;
    if (length > 0)
        memcpy(copy, bytes, length);
    copy[length] = '\0';
    fletllvm_lib_string_free(text);
    text->utf8 = copy;
    text->length = length;
    return FROGLET_LIB_OK;
}

/* ── Memory ── */

typedef struct FletLibMemory {
    uint32_t magic;
    const void *runtime;
    FrogletMemoryStats *stats;
    const FrogletWorldConfig *config;
    void (*handler)(void *context, uint64_t bytes, uint64_t quota);
    void *context;
    uint64_t amount;
    uint64_t answer;
    int32_t outcome;
} FletLibMemory;

/* Only resolve a number under the gate. While this thread waited another
 * caller could have destroyed its view and started an unrelated world. */
static bool fletllvm_lib_memory_enter(const FletLibMemory *asked, bool sweep) {
    if (!fletllvm_lib_is_live(fletllvm_lib_view(asked->magic, asked->runtime)))
        return false;
    froglet_world_enter(fletllvm_lib.world);
    fletllvm_lib.running++;
    if (sweep)
        fletllvm_lib_sweep();
    return true;
}

static void fletllvm_lib_read_stats(void *with) {
    FletLibMemory *asked = (FletLibMemory *)with;
    if (!fletllvm_lib_memory_enter(asked, true))
        return;
    if (froglet_world_stats(fletllvm_lib.world, asked->stats))
        asked->outcome = FROGLET_LIB_OK;
    fletllvm_lib_done();
}

int32_t fletllvm_lib_memory_stats(uint32_t magic, const void *runtime, FrogletMemoryStats *stats) {
    FletLibMemory asked = { .magic = magic, .runtime = runtime, .stats = stats, .outcome = FROGLET_LIB_MISUSE };
    if (runtime != NULL && stats != NULL)
        fletllvm_lib_do(fletllvm_lib_read_stats, &asked);
    return asked.outcome;
}

static void fletllvm_lib_set_config(void *with) {
    FletLibMemory *asked = (FletLibMemory *)with;
    if (!fletllvm_lib_memory_enter(asked, false))
        return;
    froglet_world_configure(fletllvm_lib.world, asked->config);
    asked->outcome = FROGLET_LIB_OK;
    fletllvm_lib_done();
}

int32_t fletllvm_lib_memory_configure(uint32_t magic, void *runtime, const FrogletWorldConfig *config) {
    FletLibMemory asked = { .magic = magic, .runtime = runtime, .config = config, .outcome = FROGLET_LIB_MISUSE };
    if (runtime != NULL && config != NULL)
        fletllvm_lib_do(fletllvm_lib_set_config, &asked);
    return asked.outcome;
}

static void fletllvm_lib_collect(void *with) {
    FletLibMemory *asked = (FletLibMemory *)with;
    if (!fletllvm_lib_memory_enter(asked, true))
        return;
#ifdef FLETLLVM_CAPTURES
    bool prior = fletllvm_collection_requested;
    fletllvm_collection_requested = true;
#endif
#ifdef FLETLLVM_FLAT_LISTS
    if (fletllvm_list_storage.count != 0) {
        fletllvm_list_step(asked->amount);
        asked->answer = fletllvm_list_storage.count;
    } else
#endif
    if (asked->amount == 0) {
        froglet_gc_collect();
        asked->answer = froglet_cycle_root_count;
    } else {
        asked->answer = froglet_gc_step(asked->amount);
    }
#ifdef FLETLLVM_CAPTURES
    fletllvm_collection_requested = prior;
#endif
    if (fletllvm_lib.running == 1) {
#ifdef FLETLLVM_FLAT_LISTS
        fletllvm_list_safe_point();
#else
        froglet_world_safe_point();
#endif
    }
    fletllvm_lib_done();
}

uint64_t fletllvm_lib_memory_collect(uint32_t magic, void *runtime, uint64_t budget_ns) {
    FletLibMemory asked = { .magic = magic, .runtime = runtime, .amount = budget_ns, .answer = UINT64_MAX };
    if (runtime != NULL)
        fletllvm_lib_do(fletllvm_lib_collect, &asked);
    return asked.answer;
}

static void fletllvm_lib_give_back(void *with) {
    FletLibMemory *asked = (FletLibMemory *)with;
    if (!fletllvm_lib_memory_enter(asked, true))
        return;
#ifdef FLETLLVM_FLAT_LISTS
    if (fletllvm_list_storage.count != 0) {
        FrogletWorld *world = fletllvm_lib.world;
        uint64_t before = world->bytes;
        froglet_pool_drain();
        if (asked->amount == 0 || before - world->bytes < asked->amount)
            fletllvm_list_return(SIZE_MAX);
        froglet_pool_drain();
        froglet_release_to_system(world);
        asked->answer = before - world->bytes;
    } else
#endif
        asked->answer = froglet_world_trim(fletllvm_lib.world, asked->amount);
    fletllvm_lib_done();
}

uint64_t fletllvm_lib_memory_trim(uint32_t magic, void *runtime, uint64_t max_bytes) {
    FletLibMemory asked = { .magic = magic, .runtime = runtime, .amount = max_bytes, .answer = UINT64_MAX };
    if (runtime != NULL)
        fletllvm_lib_do(fletllvm_lib_give_back, &asked);
    return asked.answer;
}

/* The host's handler, called where its call came from. */
static FletLibMemory fletllvm_lib_pressure;

#ifdef FROGLET_RT_WORKERS
static void fletllvm_lib_tell_pressure(void *with) {
    const FletLibMemory *now = (const FletLibMemory *)with;
    now->handler(now->context, now->amount, now->answer);
}
#endif

static void fletllvm_lib_on_pressure(void *context, uint64_t bytes, uint64_t quota) {
    FletLibMemory now = *(const FletLibMemory *)context;
    /* At this safe point no native release is still using the heap. The
     * handler can close and restart it. Restore the suspended caller's
     * depth even if a different world is current when the handler returns. */
    int32_t running = fletllvm_lib.running;
    fletllvm_lib.running = 0;
#ifdef FROGLET_RT_WORKERS
    now.amount = bytes;
    now.answer = quota;
    fletllvm_lib_ask(0, fletllvm_lib_tell_pressure, &now);
#else
    now.handler(now.context, bytes, quota);
#endif
    fletllvm_lib.running = running;
}

static void fletllvm_lib_set_pressure(void *with) {
    FletLibMemory *asked = (FletLibMemory *)with;
    if (!fletllvm_lib_memory_enter(asked, false))
        return;
    fletllvm_lib_pressure = *asked;
    froglet_world_set_pressure_handler(fletllvm_lib.world, asked->handler != NULL ? fletllvm_lib_on_pressure : NULL,
        &fletllvm_lib_pressure);
    asked->outcome = FROGLET_LIB_OK;
    fletllvm_lib_done();
}

int32_t fletllvm_lib_memory_on_pressure(uint32_t magic, void *runtime,
        void (*handler)(void *context, uint64_t bytes, uint64_t quota), void *context) {
    FletLibMemory asked = { .magic = magic, .runtime = runtime, .handler = handler, .context = context,
        .outcome = FROGLET_LIB_MISUSE };
    if (runtime != NULL)
        fletllvm_lib_do(fletllvm_lib_set_pressure, &asked);
    return asked.outcome;
}

uint64_t fletllvm_lib_live_cells(void) {
#ifdef FROGLET_TRACK_ALLOCATIONS
    return froglet_live_cells;
#else
    return 0;
#endif
}

/* ── One exported call ── */

typedef struct FletLibCall {
    uint32_t magic;
    void *runtime;
    FletLlvmLibBody body;
    void *with;
    int32_t outcome;
} FletLibCall;

#ifdef FLETLLVM_PAGE
static int32_t fletllvm_lib_page_forgot(void *view, FletLlvmModule *mod, void *with);
static int32_t fletllvm_lib_page_attached(void *view, FletLlvmModule *mod, void *with);
#endif

static void fletllvm_lib_run(void *with) {
    FletLibCall *call = (FletLibCall *)with;
    FletLibView *view = fletllvm_lib_view(call->magic, call->runtime);
    if (!fletllvm_lib_is_live(view))
        return;
#ifdef FLETLLVM_PAGE
    /* A call of this runtime is waiting for the host's answer. */
    if (fletllvm_page_asking)
        return;
    froglet_dom_document_id = 0;
    uint64_t mark = froglet_futures_mark();
#endif
    froglet_lib_clear(&view->base);
    int32_t caught = fletllvm_caught_count;
    view->calls++;
    fletllvm_lib.running++;
    froglet_world_enter(fletllvm_lib.world);
    fletllvm_active_mod = fletllvm_lib.module;
#ifdef FROGLET_FUEL
    if (fletllvm_lib.running == 1)
        froglet_fuel_begin_tick();
#endif
    fletllvm_lib_sweep();
    call->outcome = call->body(view, fletllvm_lib.module, call->with);
    /* A call from inside this one, by a function of the caller, may have left its error. */
    if (call->outcome == FROGLET_LIB_OK)
        froglet_lib_clear(&view->base);
#ifdef FLETLLVM_PAGE
    /* What an `await` of this call, or of one before, left to do. The first failure is this call's, unless it has one. A host
     * may attach its page before each call and take it away after it, and it forgets a timer once it ran: nothing goes on then. */
    if (fletllvm_lib.running == 1 && call->body != fletllvm_lib_page_forgot && call->body != fletllvm_lib_page_attached) {
        FrogletStatus later = FROGLET_OK;
        fletllvm_page_go_on(mark, &later);
        if (later.code != NULL && call->outcome == FROGLET_LIB_OK)
            call->outcome = fletllvm_lib_failed(view, &later);
    }
#endif
    fletllvm_lib_reset_caught(caught);
    /* Inside another call, whose errors and cycles are in use. */
    if (fletllvm_lib.running == 1) {
        fletllvm_lib_sweep();
#ifdef FROGLET_RT_WORKERS
        fletllvm_crew_trim_idle();
#endif
        /* No status names its texts any more: the caller was given a copy. */
        fletllvm_drop_thrown(fletllvm_take_thrown());
        fletllvm_lib_ends();
    }
    fletllvm_lib_done();
    if (--view->calls == 0 && view->gone)
        fletllvm_lib_free_view(view);
}

int32_t fletllvm_lib_call(uint32_t magic, void *runtime, FletLlvmLibBody body, void *with) {
    FletLibCall call = { magic, runtime, body, with, FROGLET_LIB_MISUSE };
    uint32_t place, uses;
    FletLibSlot *slot = fletllvm_lib_slot_of(magic, true, runtime, &place, &uses);
    if (slot != NULL && fletllvm_lib_is_held(slot, uses))
        fletllvm_lib_do(fletllvm_lib_run, &call);
    return call.outcome;
}

int32_t fletllvm_lib_failed(void *runtime, const FrogletStatus *status) {
    return froglet_lib_failed((FrogletLibRuntime *)runtime, status);
}

int32_t fletllvm_lib_misuse(void *runtime, const char *message) {
    return froglet_lib_misuse((FrogletLibRuntime *)runtime, message);
}

int32_t fletllvm_lib_text_in(void *runtime, const char *utf8, size_t length, FrogletValue *out, const char *refusal) {
    FrogletStatus status = FROGLET_OK;
    /* A length that is a negative number of the caller's: refused before a byte is read. */
    if (length > INT32_MAX)
        return froglet_lib_misuse((FrogletLibRuntime *)runtime, refusal);
    switch (froglet_lib_text_from_utf8(utf8, length, out, &status)) {
    case FROGLET_LIB_OK:
        return FROGLET_LIB_OK;
    case FROGLET_LIB_MISUSE:
        return froglet_lib_misuse((FrogletLibRuntime *)runtime, refusal);
    default:
        return froglet_lib_failed((FrogletLibRuntime *)runtime, &status);
    }
}

int32_t fletllvm_lib_text_out(void *runtime, const FrogletValue *value, FletLlvmLibText *result) {
    if (value->kind != FROGLET_STRING)
        return froglet_lib_fail_text((FrogletLibRuntime *)runtime, FROGLET_KIND_MISMATCH,
            "The function's result is not a String.");
    if (result == NULL)
        return FROGLET_LIB_OK;
    size_t length = 0;
    char *utf8 = froglet_lib_text_to_utf8(*value, &length);
    if (utf8 == NULL)
        return froglet_lib_fail_text((FrogletLibRuntime *)runtime, FROGLET_OUT_OF_MEMORY,
            "The result could not be encoded as UTF-8.");
    result->utf8 = utf8;
    result->length = length;
    return FROGLET_LIB_OK;
}

FrogletValue fletllvm_lib_scalar_in_i64(int64_t value) { return froglet_from_i64(value); }
int32_t fletllvm_lib_unsigned_in(void *runtime, uint64_t value, FrogletValue *out, const char *about) {
    if (value <= INT64_MAX) {
        *out = froglet_from_i64((int64_t)value);
        return FROGLET_LIB_OK;
    }
    char told[512];
    snprintf(told, sizeof told, "%s is above 9223372036854775807, the greatest number that Froglet holds.", about);
    return froglet_lib_misuse((FrogletLibRuntime *)runtime, told);
}
FrogletValue fletllvm_lib_scalar_in_f64(double value) { return froglet_from_f64(value); }
FrogletValue fletllvm_lib_scalar_in_bool(bool value) { return froglet_from_bool(value); }

int32_t fletllvm_lib_scalar_out(void *runtime, const FrogletValue *value, int32_t kind, void *result) {
    FrogletLibRuntime *state = (FrogletLibRuntime *)runtime;
    FrogletStatus status = FROGLET_OK;
    if (kind == FLETLLVM_LIB_BOOL) {
        if (value->kind != FROGLET_BOOL)
            return froglet_lib_fail_text(state, FROGLET_KIND_MISMATCH, "The function's result is not a Bool.");
        if (result != NULL)
            *(bool *)result = froglet_as_bool(*value);
        return FROGLET_LIB_OK;
    }
    if (kind == FLETLLVM_LIB_F64 || kind == FLETLLVM_LIB_F32) {
        /* A Float may be an Integer the virtual machine never widened. */
        if (value->kind != FROGLET_FLOAT && value->kind != FROGLET_INTEGER)
            return froglet_lib_fail_text(state, FROGLET_KIND_MISMATCH, "The function's result is not a Float.");
        double number = value->kind == FROGLET_INTEGER ? (double)froglet_as_i64(*value) : froglet_as_f64(*value);
        if (kind == FLETLLVM_LIB_F32) {
            float narrow = froglet_narrow_f32(number, &status);
            if (status.code != NULL)
                return froglet_lib_failed(state, &status);
            if (result != NULL)
                *(float *)result = narrow;
        } else if (result != NULL) {
            *(double *)result = number;
        }
        return FROGLET_LIB_OK;
    }
    if (value->kind != FROGLET_INTEGER)
        return froglet_lib_fail_text(state, FROGLET_KIND_MISMATCH, "The function's result is not an integer.");
    int64_t whole = froglet_as_i64(*value);
    switch (kind) {
    case FLETLLVM_LIB_I64: if (result != NULL) *(int64_t *)result = whole; return FROGLET_LIB_OK;
    case FLETLLVM_LIB_U64:
        if (whole < 0)
            return froglet_lib_fail_text(state, FROGLET_KIND_MISMATCH, "The function's result is below 0, which no UInt64 is.");
        if (result != NULL)
            *(uint64_t *)result = (uint64_t)whole;
        return FROGLET_LIB_OK;
    default: break;
    }
#define FLETLLVM_LIB_NARROW(KIND, SUFFIX, TYPE) \
    case KIND: { TYPE narrow = froglet_narrow_##SUFFIX(whole, &status); \
        if (status.code != NULL) return froglet_lib_failed(state, &status); \
        if (result != NULL) *(TYPE *)result = narrow; return FROGLET_LIB_OK; }
    switch (kind) {
    FLETLLVM_LIB_NARROW(FLETLLVM_LIB_I8, i8, int8_t)
    FLETLLVM_LIB_NARROW(FLETLLVM_LIB_I16, i16, int16_t)
    FLETLLVM_LIB_NARROW(FLETLLVM_LIB_I32, i32, int32_t)
    FLETLLVM_LIB_NARROW(FLETLLVM_LIB_U8, u8, uint8_t)
    FLETLLVM_LIB_NARROW(FLETLLVM_LIB_U16, u16, uint16_t)
    FLETLLVM_LIB_NARROW(FLETLLVM_LIB_U32, u32, uint32_t)
    default: break;
    }
#undef FLETLLVM_LIB_NARROW
    return froglet_lib_fail_text(state, FROGLET_KIND_MISMATCH, "The function's result has no C type.");
}

int32_t fletllvm_lib_enum_in(void *runtime, FletLlvmModule *mod, int32_t enum_index, int32_t value, FrogletValue *out,
        const char *refusal) {
    if (enum_index < 0 || enum_index >= mod->enum_count)
        return froglet_lib_fail_text((FrogletLibRuntime *)runtime, FROGLET_KIND_MISMATCH, "Unknown enum.");
    if (value < 0 || value >= mod->enums[enum_index].variant_count)
        return froglet_lib_misuse((FrogletLibRuntime *)runtime, refusal);
    FrogletStatus status = FROGLET_OK;
    fletllvm_make_enum(mod, enum_index, value, NULL, 0, out, &status);
    return status.code != NULL ? froglet_lib_failed((FrogletLibRuntime *)runtime, &status) : FROGLET_LIB_OK;
}

int32_t fletllvm_lib_enum_out(void *runtime, FletLlvmModule *mod, int32_t enum_index, const FrogletValue *value,
        int32_t *result) {
    if (enum_index >= 0 && enum_index < mod->enum_count && value->kind == FROGLET_ENUM) {
        FletLlvmEnumDesc *e = &mod->enums[enum_index];
        const FrogletRecordDef *definition = froglet_definition_of(froglet_as_record(*value));
        if (e->variant_defs != NULL && definition >= e->variant_defs && definition < e->variant_defs + e->variant_count) {
            if (result != NULL)
                *result = (int32_t)(definition - e->variant_defs);
            return FROGLET_LIB_OK;
        }
    }
    return froglet_lib_fail_text((FrogletLibRuntime *)runtime, FROGLET_KIND_MISMATCH,
        "The function's result is not the enum it declares.");
}

int32_t fletllvm_lib_record_in(void *runtime, FletLlvmModule *mod, int32_t record_index, FrogletValue *fields,
        int32_t count, FrogletValue *out) {
    FrogletStatus status = FROGLET_OK;
    fletllvm_make_record(mod, record_index, fields, count, out, &status);
    for (int32_t i = 0; i < count; i++)
        froglet_release(&fields[i]);
    return status.code != NULL ? froglet_lib_failed((FrogletLibRuntime *)runtime, &status) : FROGLET_LIB_OK;
}

int32_t fletllvm_lib_record_field(void *runtime, FletLlvmModule *mod, int32_t record_index, const FrogletValue *record,
        int32_t field, FrogletValue *out) {
    if (record_index < 0 || record_index >= mod->record_count || record->kind != FROGLET_RECORD ||
            froglet_definition_of(froglet_as_record(*record)) != &mod->records[record_index].rt_def ||
            field < 0 || field >= froglet_definition_of(froglet_as_record(*record))->field_count)
        return froglet_lib_fail_text((FrogletLibRuntime *)runtime, FROGLET_KIND_MISMATCH,
            "The function's result is not the record it declares.");
    froglet_assign(out, froglet_record_part(froglet_as_record(*record), field));
    return FROGLET_LIB_OK;
}

/* ── Objects ── */

int32_t fletllvm_lib_handle_in(void *runtime, uint32_t magic, void *handle, const FletLlvmLibType *type, const char *refusal,
        FrogletValue *out) {
    FrogletLibRuntime *state = (FrogletLibRuntime *)runtime;
    uint32_t place, uses;
    FletLibSlot *slot = fletllvm_lib_slot_of(magic, false, handle, &place, &uses);
    if (slot == NULL || !fletllvm_lib_is_held(slot, uses))
        return froglet_lib_misuse(state, refusal);
    if (slot->life != fletllvm_lib.life)
        return froglet_lib_misuse(state, "A handle was passed after the runtime that made it was destroyed.");
    for (int32_t index = 0; index < type->accepted_count; index++) {
        if (slot->type == type->accepted[index]) {
            froglet_assign(out, slot->value);
            return FROGLET_LIB_OK;
        }
    }
    return froglet_lib_misuse(state, refusal);
}

void fletllvm_lib_handle_back(uint32_t magic, const void *handle, FrogletValue *value) {
    uint32_t place, uses;
    const FletLibSlot *slot = fletllvm_lib_slot_of(magic, false, handle, &place, &uses);
    if (slot == NULL || !froglet_is_reference(*value) || (value->auxiliary & FROGLET_AUX_FRAME) ||
            slot->value.kind != value->kind || slot->value.payload.reference != value->payload.reference)
        return;
    /* The slot holds it, so this was not the last hold: no cycle can be left by it, and nobody is asked to look for one. */
    --*froglet_references_of(*value);
    *value = froglet_null();
}

/* The handle type of the class of `value`, or of the nearest class above it that `type` accepts; else that of `type`. */
static uint32_t fletllvm_lib_type_of(FletLlvmModule *mod, const FletLlvmLibType *type, FrogletValue value) {
    const FletLlvmClassDesc *klass = value.kind == FROGLET_OBJECT && type->accepted_count > 1
        ? fletllvm_class_of(froglet_class_of(froglet_as_object(value))) : NULL;
    while (klass != NULL) {
        for (int32_t index = 0; index < type->accepted_count; index++)
            if (type->classes[index] >= 0 && klass == &mod->classes[type->classes[index]])
                return type->accepted[index];
        klass = klass->base_id >= 0 && klass->base_id < mod->class_count ? &mod->classes[klass->base_id] : NULL;
    }
    return type->accepted[0];
}

int32_t fletllvm_lib_handle_out(void *runtime, uint32_t magic, FletLlvmModule *mod, const FletLlvmLibType *type,
        FrogletValue *owned, void **result) {
    if (result == NULL) {
        froglet_release(owned);
        return FROGLET_LIB_OK;
    }
    FrogletValue value = *owned;
    *owned = froglet_null();
    *result = fletllvm_lib_give(magic, false, value, fletllvm_lib_type_of(mod, type, value), fletllvm_lib.life);
    if (*result == NULL)
        return froglet_lib_fail_text((FrogletLibRuntime *)runtime, FROGLET_OUT_OF_MEMORY,
            "A handle could not be allocated.");
    return FROGLET_LIB_OK;
}

void *fletllvm_lib_handle_retain(uint32_t magic, void *handle) {
    uint32_t place, uses;
    bool last;
    FletLibSlot *slot = fletllvm_lib_slot_of(magic, false, handle, &place, &uses);
    return slot != NULL && fletllvm_lib_own(slot, uses, 1, &last) ? handle : NULL;
}

int32_t fletllvm_lib_handle_type(uint32_t magic, const void *handle) {
    uint32_t place, uses;
    FletLibSlot *slot = fletllvm_lib_slot_of(magic, false, handle, &place, &uses);
    return slot != NULL && fletllvm_lib_is_held(slot, uses) ? (int32_t)slot->type : -1;
}

int64_t fletllvm_lib_handle_identity(uint32_t magic, const void *handle) {
    uint32_t place, uses;
    FletLibSlot *slot = fletllvm_lib_slot_of(magic, false, handle, &place, &uses);
    return slot != NULL && fletllvm_lib_is_held(slot, uses) ? (int64_t)(intptr_t)slot->value.payload.reference : 0;
}

static void fletllvm_lib_sweep_now(void *with) {
    (void)with;
    if (fletllvm_lib.running > 0 || fletllvm_lib.stopping)
        return;
    fletllvm_lib.running++;
    if (fletllvm_lib.module != NULL)
        froglet_world_enter(fletllvm_lib.world);
    fletllvm_lib_sweep();
    if (fletllvm_lib.module != NULL)
        fletllvm_lib_ends();
    fletllvm_lib_done();
}

void fletllvm_lib_handle_release(uint32_t magic, void *handle) {
    uint32_t place, uses;
    bool last;
    FletLibSlot *slot = fletllvm_lib_slot_of(magic, false, handle, &place, &uses);
    if (slot == NULL || !fletllvm_lib_own(slot, uses, -1, &last) || !last)
        return;
    fletllvm_lib_leave(place, slot);
#ifndef FROGLET_RT_WORKERS
    /* At once for the thread that uses the library, when nobody is in it: a collector's thread only leaves it there. */
    uintptr_t own = FLET_LIB_THREAD();
    if (atomic_load_explicit(&fletllvm_lib_latest, memory_order_relaxed) == own &&
            atomic_load_explicit(&fletllvm_lib_inside, memory_order_relaxed) != own && FLET_LIB_TRY()) {
        atomic_store_explicit(&fletllvm_lib_inside, own, memory_order_relaxed);
        fletllvm_lib_depth++;
        fletllvm_lib_sweep_now(NULL);
        fletllvm_lib_depth--;
        FletLibGiven *given = fletllvm_lib_take_back();
        atomic_store_explicit(&fletllvm_lib_inside, 0, memory_order_relaxed);
        FLET_LIB_OPEN();
        fletllvm_lib_drop_all(given);
    }
#endif
}

int32_t fletllvm_lib_result(void *runtime, FrogletValue *value) {
    FrogletLibRuntime *state = (FrogletLibRuntime *)runtime;
    if (value->kind == FROGLET_ENUM) {
        FrogletRecord *record = froglet_as_record(*value);
        const char *name = froglet_definition_of(record) != NULL ? froglet_definition_of(record)->name : NULL;
        FrogletValue payload = froglet_definition_of(record)->field_count > 0 ? froglet_record_part(record, 0) : froglet_null();
        if (name != NULL && strcmp(name, "Ok") == 0) {
            FrogletValue ok = froglet_retain(payload);
            froglet_release(value);
            *value = ok;
            return FROGLET_LIB_OK;
        }
        if (name != NULL && strcmp(name, "Err") == 0)
            return froglet_lib_err(state, payload);
    }
    return froglet_lib_fail_text(state, FROGLET_KIND_MISMATCH, "The function returned a value that is not a Result.");
}

void fletllvm_lib_release(FrogletValue *value) {
    froglet_release(value);
}

/* ── Values as bytes ──
 * Little-endian, nothing between two parts: a Bool and whether a nullable value is there take a byte, a number, a count,
 * an enum's variant and an object's number take eight, a text and a List<UInt8> their count and their bytes. A record without
 * fields takes one, 0. */

#define FLET_LIB_DEPTH 200 /* of values in values: a list that holds itself has no end */
#define FLET_LIB_LARGEST ((size_t)INT32_MAX) /* what every language can hold in one piece */
#if defined(__BYTE_ORDER__) && __BYTE_ORDER__ != __ORDER_LITTLE_ENDIAN__
#error "values are written as bytes the way a little-endian machine holds them"
#endif

typedef struct FletLibBytes {
    FrogletLibRuntime *view;
    uint32_t magic;
    FletLlvmModule *mod;
    /* Written: the bytes, how many there are, and the room. */
    char *made;
    size_t length;
    size_t room;
    /* Read: what is left; what is wrong with it. */
    const char *at;
    size_t left;
    const char *wrong;
    /* Written: the objects made so far, which nobody would release if the rest cannot be written. */
    void **objects;
    size_t objects_count;
    size_t objects_room;
} FletLibBytes;

static bool fletllvm_lib_write(FletLibBytes *to, const void *bytes, size_t size) {
    if (size > FLET_LIB_LARGEST - to->length) {
        froglet_lib_fail_text(to->view, FROGLET_OUT_OF_MEMORY, "A value of more than two billion bytes cannot leave the library in one piece.");
        return false;
    }
    if (to->length + size > to->room) {
        size_t room = to->room == 0 ? 64 : to->room * 2;
        while (room < to->length + size)
            room *= 2;
        char *grown = (char *)realloc(to->made, room);
        if (grown == NULL) {
            froglet_lib_fail_text(to->view, FROGLET_OUT_OF_MEMORY, "Out of memory.");
            return false;
        }
        to->made = grown;
        to->room = room;
    }
    if (size > 0)
        memcpy(to->made + to->length, bytes, size);
    to->length += size;
    return true;
}

/* Gives an object to who will read the bytes; false, with it released, when out of memory. */
static bool fletllvm_lib_write_object(FletLibBytes *to, void *number) {
    if (to->objects_count == to->objects_room) {
        size_t room = to->objects_room == 0 ? 16 : to->objects_room * 2;
        void **grown = (void **)realloc(to->objects, room * sizeof *grown);
        if (grown == NULL) {
            fletllvm_lib_handle_release(to->magic, number);
            froglet_lib_fail_text(to->view, FROGLET_OUT_OF_MEMORY, "Out of memory.");
            return false;
        }
        to->objects = grown;
        to->objects_room = room;
    }
    to->objects[to->objects_count++] = number;
    return true;
}

static bool fletllvm_lib_write_word(FletLibBytes *to, uint64_t word) {
    return fletllvm_lib_write(to, &word, sizeof word);
}

static bool fletllvm_lib_write_byte(FletLibBytes *to, bool byte) {
    uint8_t written = byte ? 1 : 0;
    return fletllvm_lib_write(to, &written, 1);
}

static bool fletllvm_lib_unlike(FletLibBytes *to) {
    froglet_lib_fail_text(to->view, FROGLET_KIND_MISMATCH, "The library made a value that is not of the type it declares.");
    return false;
}

static bool fletllvm_lib_write_value(FletLibBytes *to, const FletLlvmLibType *type, FrogletValue value, int32_t depth);

/* An element of a list, with a count of its own; null when it cannot be made. */
static FrogletValue fletllvm_lib_element(FletLibBytes *to, const FrogletList *list, int64_t index) {
    FrogletStatus status = FROGLET_OK;
    FrogletValue element = fletllvm_element(list, index, &status);
    if (status.code != NULL)
        froglet_lib_failed(to->view, &status);
    return element;
}

static bool fletllvm_lib_write_parts(FletLibBytes *to, const FletLlvmLibType *type, const FrogletRecord *of, int32_t depth) {
    if (froglet_definition_of(of)->field_count != type->count)
        return fletllvm_lib_unlike(to);
    /* Each value takes a byte at least: what a reader checks a count against. */
    if (type->count == 0 && type->shape == FLETLLVM_LIB_RECORD)
        return fletllvm_lib_write_byte(to, false);
    for (int32_t k = 0; k < type->count; k++)
        if (!fletllvm_lib_write_value(to, type->parts[k], froglet_record_part(of, k), depth))
            return false;
    return true;
}

static bool fletllvm_lib_write_number(FletLibBytes *to, const FletLlvmLibType *type, FrogletValue value) {
    /* Held to its type first, as a result of that type is. */
    union { bool truth; int64_t whole; double real; float single; int8_t i8; int16_t i16; int32_t i32; uint8_t u8;
        uint16_t u16; uint32_t u32; uint64_t u64; } out = { 0 };
    if (fletllvm_lib_scalar_out(to->view, &value, type->scalar, &out) != FROGLET_LIB_OK)
        return false;
    if (type->scalar == FLETLLVM_LIB_BOOL)
        return fletllvm_lib_write_byte(to, out.truth);
    if (type->scalar == FLETLLVM_LIB_F64 || type->scalar == FLETLLVM_LIB_F32) {
        double real = type->scalar == FLETLLVM_LIB_F32 ? (double)out.single : out.real;
        return fletllvm_lib_write(to, &real, sizeof real);
    }
    return fletllvm_lib_write_word(to, (uint64_t)froglet_as_i64(value));
}

static bool fletllvm_lib_write_value(FletLibBytes *to, const FletLlvmLibType *type, FrogletValue value, int32_t depth) {
    if (depth > FLET_LIB_DEPTH) {
        froglet_lib_fail_text(to->view, FROGLET_KIND_MISMATCH, "A value holds itself, or more than 200 values one inside the other.");
        return false;
    }
    if (type->nullable && type->shape != FLETLLVM_LIB_OBJECT) {
        if (!fletllvm_lib_write_byte(to, value.kind != FROGLET_NULL))
            return false;
        if (value.kind == FROGLET_NULL)
            return true;
    }
    switch (type->shape) {
    case FLETLLVM_LIB_NUMBER:
        return fletllvm_lib_write_number(to, type, value);
    case FLETLLVM_LIB_TEXT: {
        size_t length = 0;
        if (value.kind != FROGLET_STRING)
            return fletllvm_lib_unlike(to);
        char *utf8 = froglet_lib_text_to_utf8(value, &length);
        if (utf8 == NULL) {
            froglet_lib_fail_text(to->view, FROGLET_OUT_OF_MEMORY, "Out of memory.");
            return false;
        }
        bool written = fletllvm_lib_write_word(to, length) && fletllvm_lib_write(to, utf8, length);
        free(utf8);
        return written;
    }
    case FLETLLVM_LIB_BYTES: {
        if (value.kind != FROGLET_LIST)
            return fletllvm_lib_unlike(to);
        FrogletList *list = froglet_as_list(value);
        if (!fletllvm_lib_write_word(to, (uint64_t)list->count))
            return false;
        if (fletllvm_holds_bytes(list))
            return fletllvm_lib_write(to, list->items, (size_t)list->count);
        for (int64_t k = 0; k < list->count; k++) {
            uint8_t byte = 0;
            FrogletValue item = fletllvm_lib_element(to, list, k);
            bool fits = item.kind != FROGLET_NULL && fletllvm_lib_scalar_out(to->view, &item, FLETLLVM_LIB_U8, &byte) == FROGLET_LIB_OK;
            froglet_release(&item);
            if (!fits || !fletllvm_lib_write(to, &byte, 1))
                return false;
        }
        return true;
    }
    case FLETLLVM_LIB_LIST: {
        if (value.kind != FROGLET_LIST)
            return fletllvm_lib_unlike(to);
        FrogletList *list = froglet_as_list(value);
        if (!fletllvm_lib_write_word(to, (uint64_t)list->count))
            return false;
        bool written = true;
        for (int64_t k = 0; written && k < list->count; k++) {
            FrogletValue item = fletllvm_lib_element(to, list, k);
            written = fletllvm_lib_write_value(to, type->parts[0], item, depth + 1);
            froglet_release(&item);
        }
        return written;
    }
    case FLETLLVM_LIB_SET:
    case FLETLLVM_LIB_MAP: {
        bool set = type->shape == FLETLLVM_LIB_SET;
        if (value.kind != (set ? FROGLET_SET : FROGLET_MAP))
            return fletllvm_lib_unlike(to);
        FrogletMap *map = froglet_as_map(value);
        if (!fletllvm_lib_write_word(to, (uint64_t)map->count))
            return false;
        for (int64_t k = 0; k < map->count; k++) {
            int64_t slot = froglet_map_iteration_slot(map, k);
            if (!fletllvm_lib_write_value(to, type->parts[0], flet_key_of(map, slot), depth + 1) ||
                    (!set && !fletllvm_lib_write_value(to, type->parts[1], flet_value_of(map, slot), depth + 1)))
                return false;
        }
        return true;
    }
    case FLETLLVM_LIB_RECORD:
        if (value.kind != FROGLET_RECORD ||
                froglet_definition_of(froglet_as_record(value)) != &to->mod->records[type->index].rt_def)
            return fletllvm_lib_unlike(to);
        return fletllvm_lib_write_parts(to, type, froglet_as_record(value), depth + 1);
    case FLETLLVM_LIB_ENUM: {
        int32_t variant = 0;
        if (fletllvm_lib_enum_out(to->view, to->mod, type->index, &value, &variant) != FROGLET_LIB_OK)
            return false;
        return fletllvm_lib_write_word(to, (uint64_t)variant) &&
            (type->count == 0 || fletllvm_lib_write_parts(to, type->parts[variant], froglet_as_record(value), depth + 1));
    }
    case FLETLLVM_LIB_OBJECT: {
        void *number = NULL;
        if (value.kind == FROGLET_NULL && !type->nullable)
            return fletllvm_lib_unlike(to);
        if (value.kind != FROGLET_NULL) {
            FrogletValue own = froglet_retain(value);
            if (fletllvm_lib_handle_out(to->view, to->magic, to->mod, type, &own, &number) != FROGLET_LIB_OK ||
                    !fletllvm_lib_write_object(to, number))
                return false;
        }
        return fletllvm_lib_write_word(to, (uint64_t)(uintptr_t)number);
    }
    default:
        return fletllvm_lib_unlike(to);
    }
}

int32_t fletllvm_lib_pack(void *view, uint32_t magic, FletLlvmModule *mod, const FletLlvmLibType *type,
        const FrogletValue *value, FletLlvmLibText *result) {
    FletLibBytes to = { .view = (FrogletLibRuntime *)view, .magic = magic, .mod = mod };
    if (result == NULL)
        return FROGLET_LIB_OK;
    bool written = fletllvm_lib_write_value(&to, type, *value, 0);
    for (size_t k = 0; !written && k < to.objects_count; k++)
        fletllvm_lib_handle_release(magic, to.objects[k]);
    free(to.objects);
    if (!written) {
        free(to.made);
        return FROGLET_LIB_FAILED;
    }
    result->utf8 = to.made;
    result->length = to.length;
    return FROGLET_LIB_OK;
}

/* The next `size` bytes, or NULL. */
static const char *fletllvm_lib_read(FletLibBytes *from, uint64_t size) {
    if (from->wrong != NULL)
        return NULL;
    if (size > from->left) {
        from->wrong = "they end too early";
        return NULL;
    }
    const char *at = from->at;
    from->at += size;
    from->left -= (size_t)size;
    return at;
}

static uint64_t fletllvm_lib_read_word(FletLibBytes *from) {
    uint64_t word = 0;
    const char *at = fletllvm_lib_read(from, sizeof word);
    if (at != NULL)
        memcpy(&word, at, sizeof word);
    return word;
}

static bool fletllvm_lib_read_byte(FletLibBytes *from) {
    const char *at = fletllvm_lib_read(from, 1);
    if (at != NULL && *at != 0 && *at != 1)
        from->wrong = "a byte that is 0 or 1 is something else";
    return at != NULL && *at == 1;
}

/* A count of things of which each takes a byte at least: more than what is left is wrong, before any room is made. */
static int64_t fletllvm_lib_read_count(FletLibBytes *from) {
    uint64_t count = fletllvm_lib_read_word(from);
    if (from->wrong == NULL && count > from->left)
        from->wrong = "they count more than they hold";
    return from->wrong == NULL ? (int64_t)count : 0;
}

/* What a failure of the runtime is, when it is not the bytes': the call fails with it. */
static void fletllvm_lib_read_failed(FletLibBytes *from, const FrogletStatus *status) {
    if (status->code != NULL && from->wrong == NULL) {
        froglet_lib_failed(from->view, status);
        from->wrong = "";
    }
}

static FrogletValue fletllvm_lib_read_value(FletLibBytes *from, const FletLlvmLibType *type, int32_t depth);

static FrogletValue fletllvm_lib_read_number(FletLibBytes *from, const FletLlvmLibType *type) {
    if (type->scalar == FLETLLVM_LIB_BOOL)
        return froglet_from_bool(fletllvm_lib_read_byte(from));
    uint64_t word = fletllvm_lib_read_word(from);
    if (type->scalar == FLETLLVM_LIB_F64 || type->scalar == FLETLLVM_LIB_F32) {
        double real;
        memcpy(&real, &word, sizeof real);
        if (type->scalar == FLETLLVM_LIB_F32) {
            FrogletStatus status = FROGLET_OK;
            real = (double)froglet_narrow_f32(real, &status);
            if (status.code != NULL)
                from->wrong = "a number is outside Float32";
        }
        return froglet_from_f64(real);
    }
    static const int64_t least[] = { [FLETLLVM_LIB_I8] = INT8_MIN, [FLETLLVM_LIB_I16] = INT16_MIN, [FLETLLVM_LIB_I32] = INT32_MIN };
    static const int64_t most[] = { [FLETLLVM_LIB_I8] = INT8_MAX, [FLETLLVM_LIB_I16] = INT16_MAX, [FLETLLVM_LIB_I32] = INT32_MAX,
        [FLETLLVM_LIB_U8] = UINT8_MAX, [FLETLLVM_LIB_U16] = UINT16_MAX, [FLETLLVM_LIB_U32] = UINT32_MAX };
    int64_t whole = (int64_t)word;
    if (type->scalar >= FLETLLVM_LIB_I8 && type->scalar <= FLETLLVM_LIB_U32 && (whole > most[type->scalar] ||
            whole < (type->scalar <= FLETLLVM_LIB_I32 ? least[type->scalar] : 0)))
        from->wrong = "a number is outside its type";
    if (type->scalar == FLETLLVM_LIB_U64 && whole < 0)
        from->wrong = "a UInt64 is above the greatest number that Froglet holds";
    return froglet_from_i64(whole);
}

/* The parts of a record or of an enum's variant, made one with `make`; null when something is wrong. */
static FrogletValue fletllvm_lib_read_parts(FletLibBytes *from, const FletLlvmLibType *type, int32_t enumeration, int32_t index, int32_t depth) {
    FrogletValue few[8], made = froglet_null();
    FrogletValue *parts = type->count <= 8 ? few : (FrogletValue *)malloc((size_t)type->count * sizeof *parts);
    int32_t read = 0;
    FrogletStatus status = FROGLET_OK;
    if (parts == NULL)
        froglet_fail(&status, FROGLET_OUT_OF_MEMORY, "Out of memory.");
    if (type->count == 0 && type->shape == FLETLLVM_LIB_RECORD)
        fletllvm_lib_read_byte(from);
    for (; status.code == NULL && read < type->count && from->wrong == NULL; read++)
        parts[read] = fletllvm_lib_read_value(from, type->parts[read], depth);
    if (from->wrong == NULL && status.code == NULL) {
        if (enumeration >= 0)
            fletllvm_make_enum(from->mod, enumeration, index, parts, read, &made, &status);
        else
            fletllvm_make_record(from->mod, index, parts, read, &made, &status);
    }
    fletllvm_lib_read_failed(from, &status);
    for (int32_t k = 0; k < read; k++)
        froglet_release(&parts[k]);
    if (parts != few)
        free(parts);
    return made;
}

static FrogletValue fletllvm_lib_read_list(FletLibBytes *from, const FletLlvmLibType *type, int32_t depth) {
    FrogletStatus status = FROGLET_OK;
    int64_t count = fletllvm_lib_read_count(from);
    const FletLlvmLibType *item = type->shape == FLETLLVM_LIB_LIST ? type->parts[0] : NULL;
    if (from->wrong != NULL)
        return froglet_null();
    /* The wire shape describes the initial contents only. An alias through
     * Any can later add an object that points back to this same list. */
    FrogletValue made = froglet_list_new(&fletllvm_any_list_def, count, &status);
    if (status.code == NULL) {
        /* Of values, for bytes too: what a program adds to a list is one. */
        FrogletList *list = froglet_as_list(made);
        const char *bytes = item == NULL ? fletllvm_lib_read(from, (uint64_t)count) : NULL;
        for (int64_t k = 0; k < count && from->wrong == NULL; k++) {
            froglet_list_put(list, k, item == NULL ? froglet_from_i64((uint8_t)bytes[k]) : fletllvm_lib_read_value(from, item, depth + 1));
            list->count = k + 1;
        }
    }
    fletllvm_lib_read_failed(from, &status);
    return made;
}

static FrogletValue fletllvm_lib_read_map(FletLibBytes *from, const FletLlvmLibType *type, int32_t depth) {
    bool set = type->shape == FLETLLVM_LIB_SET;
    int64_t count = fletllvm_lib_read_count(from);
    FrogletStatus status = FROGLET_OK;
    if (from->wrong != NULL)
        return froglet_null();
    FrogletValue made = fletllvm_new_map(&fletllvm_tables[set ? FLETLLVM_SET_FORM : 0], &status);
    for (int64_t k = 0; k < count && from->wrong == NULL && status.code == NULL; k++) {
        FrogletValue key = fletllvm_lib_read_value(from, type->parts[0], depth + 1);
        FrogletValue value = set || from->wrong != NULL ? froglet_null() : fletllvm_lib_read_value(from, type->parts[1], depth + 1);
        if (from->wrong == NULL && set)
            fletllvm_map_store(froglet_as_map(made), key, &status);
        else if (from->wrong == NULL)
            fletllvm_map_set(froglet_as_map(made), key, value, &status);
        froglet_release(&key);
        froglet_release(&value);
    }
    fletllvm_lib_read_failed(from, &status);
    return made;
}

static FrogletValue fletllvm_lib_read_value(FletLibBytes *from, const FletLlvmLibType *type, int32_t depth) {
    FrogletValue made = froglet_null();
    if (depth > FLET_LIB_DEPTH)
        from->wrong = "they hold more than 200 values one inside the other";
    if (from->wrong != NULL || (type->nullable && type->shape != FLETLLVM_LIB_OBJECT && !fletllvm_lib_read_byte(from)))
        return made;
    switch (type->shape) {
    case FLETLLVM_LIB_NUMBER:
        return fletllvm_lib_read_number(from, type);
    case FLETLLVM_LIB_TEXT: {
        int64_t length = fletllvm_lib_read_count(from);
        const char *utf8 = fletllvm_lib_read(from, (uint64_t)length);
        FrogletStatus status = FROGLET_OK;
        if (utf8 != NULL && froglet_lib_text_from_utf8(utf8, (size_t)length, &made, &status) == FROGLET_LIB_MISUSE)
            from->wrong = "a text is not UTF-8";
        fletllvm_lib_read_failed(from, &status);
        return made;
    }
    case FLETLLVM_LIB_BYTES:
    case FLETLLVM_LIB_LIST:
        return fletllvm_lib_read_list(from, type, depth);
    case FLETLLVM_LIB_SET:
    case FLETLLVM_LIB_MAP:
        return fletllvm_lib_read_map(from, type, depth);
    case FLETLLVM_LIB_RECORD:
        return fletllvm_lib_read_parts(from, type, -1, type->index, depth + 1);
    case FLETLLVM_LIB_ENUM: {
        static const FletLlvmLibType nothing = { .shape = FLETLLVM_LIB_VARIANT };
        uint64_t variant = fletllvm_lib_read_word(from);
        if (from->wrong == NULL && variant >= (uint64_t)from->mod->enums[type->index].variant_count)
            from->wrong = "an enum has no such variant";
        if (from->wrong != NULL)
            return made;
        return fletllvm_lib_read_parts(from, type->count == 0 ? &nothing : type->parts[variant], type->index, (int32_t)variant, depth + 1);
    }
    case FLETLLVM_LIB_OBJECT: {
        void *number = (void *)(uintptr_t)fletllvm_lib_read_word(from);
        if (from->wrong != NULL || (number == NULL && type->nullable))
            return made;
        if (fletllvm_lib_handle_in(from->view, from->magic, number, type, "", &made) != FROGLET_LIB_OK)
            from->wrong = "an object in them is not a live one of its type";
        return made;
    }
    default:
        from->wrong = "their type cannot be read";
        return made;
    }
}

int32_t fletllvm_lib_unpack(void *view, uint32_t magic, FletLlvmModule *mod, const FletLlvmLibType *type, const char *bytes,
        size_t length, FrogletValue *out, const char *refusal) {
    FletLibBytes from = { .view = (FrogletLibRuntime *)view, .magic = magic, .mod = mod, .at = bytes, .left = length };
    if (bytes == NULL && length > 0)
        from.wrong = "they are NULL";
    else if (length > FLET_LIB_LARGEST)
        from.wrong = "they are more than two billion";
    FrogletValue made = fletllvm_lib_read_value(&from, type, 0);
    if (from.wrong == NULL && from.left > 0)
        from.wrong = "some are left at the end";
    if (from.wrong == NULL) {
        froglet_assign(out, made);
        froglet_release(&made);
        return FROGLET_LIB_OK;
    }
    froglet_release(&made);
    if (from.wrong[0] == '\0')
        return FROGLET_LIB_FAILED;
    char told[512];
    int size = snprintf(told, sizeof told, "%s: %s.", refusal, from.wrong);
    return froglet_lib_error(from.view, FROGLET_LIB_MISUSE, FROGLET_LIB_MISUSE_CODE, told,
        size < 0 ? 0 : (size_t)size < sizeof told ? (size_t)size : sizeof told - 1);
}

/* ── Functions given to the library ──
 * The program is given a closure, whose one capture holds the caller's function: it calls it, keeps it and lets it go as any
 * other. */

#define FLET_LIB_TAKES 16 /* parameters: LibEmitter.flet refuses more */

typedef struct FletLibCallOut {
    const FletLlvmLibFunction *function;
    const char *arguments;
    size_t length;
    FletLlvmLibText answer;
    int32_t outcome;
} FletLibCallOut;

static void fletllvm_lib_call_out(void *with) {
    FletLibCallOut *out = (FletLibCallOut *)with;
    out->outcome = out->function->call(out->function->context, out->arguments, out->length, &out->answer);
}

/* An Error of the program. */
static void fletllvm_lib_throw(FletLlvmModule *mod, FrogletStatus *status, const char *code, const char *message) {
    FletCall call;
    flet_begin(&call, mod, status, "");
    flet_fail(&call, code, message);
    flet_end(&call);
}

/* The next text of an answer that says an error, as a C string to free. */
static char *fletllvm_lib_read_string(FletLibBytes *from) {
    uint64_t length = fletllvm_lib_read_word(from);
    const char *at = fletllvm_lib_read(from, length);
    char *copy = at == NULL ? NULL : (char *)malloc((size_t)length + 1);
    if (copy != NULL) {
        memcpy(copy, at, (size_t)length);
        copy[length] = '\0';
    }
    return copy;
}

static void fletllvm_lib_call_given(FletLlvmModule *mod, FletLlvmClosure *closure, FrogletValue *args, int32_t argc,
        FrogletValue *ret, FrogletStatus *status) {
    const FrogletCell *kept = ((FrogletClosure *)closure)->captures[0];
    /* Not freed before the outermost call ends, even if the function has the program let go of it. */
    const FletLibGiven *given = (const FletLibGiven *)((FletHeld *)(void *)froglet_as_object(kept->as.value))->address;
    const FletLlvmLibType *type = given->type;
    int32_t takes = type->count - type->index;
    FletLibView view;
    memset(&view, 0, sizeof view);
    FletLibBytes to = { .view = &view.base, .magic = given->magic, .mod = mod };
    FletLibCallOut out = { .function = &given->function };
    FrogletValue made = froglet_null();
#ifdef FROGLET_RT_WORKERS
    if (!fletllvm_lib_at_home()) {
        fletllvm_lib_throw(mod, status, "FLET3108", "A function given by another language cannot be called by a worker.");
        return;
    }
#endif
    bool right = argc == takes;
    for (int32_t k = 0; right && k < takes; k++)
        right = fletllvm_lib_write_value(&to, type->parts[k], args[k], 0);
    for (size_t k = 0; !right && k < to.objects_count; k++)
        fletllvm_lib_handle_release(to.magic, to.objects[k]);
    free(to.objects);
    if (right) {
        out.arguments = to.made;
        out.length = to.length;
#ifdef FROGLET_RT_WORKERS
        fletllvm_lib_ask(0, fletllvm_lib_call_out, &out);
#else
        fletllvm_lib_call_out(&out);
#endif
        if (out.outcome != 0) {
            FletLibBytes from = { .at = out.answer.utf8, .left = out.answer.length };
            char *code = fletllvm_lib_read_string(&from);
            char *message = fletllvm_lib_read_string(&from);
            fletllvm_lib_throw(mod, status, code != NULL ? code : "",
                message != NULL ? message : "A function given by another language failed, and did not say why.");
            free(code);
            free(message);
        } else if (type->index != 0) {
            right = fletllvm_lib_unpack(&view, given->magic, mod, type->parts[takes], out.answer.utf8, out.answer.length, &made,
                "What a function given by another language answers is not the bytes of its type") == FROGLET_LIB_OK;
        }
    }
    if (!right)
        fletllvm_lib_throw(mod, status, froglet_lib_code(&view.base), froglet_lib_message(&view.base));
    free(to.made);
    free(view.base.message);
    fletllvm_lib_string_free(&out.answer);
    froglet_move(ret, made);
}

/* What describes a function of `takes` parameters to the program. */
static const FrogletFunctionDef *fletllvm_lib_taker(int32_t takes) {
    static FletLlvmFuncDesc takers[FLET_LIB_TAKES + 1];
    FletLlvmFuncDesc *own = &takers[takes];
    if (own->fn == NULL) {
        own->fn = fletllvm_lib_call_given;
        own->name = own->rt_def.name = "a function of another language";
        own->return_type = "Any";
        own->param_count = own->rt_def.parameter_count = takes;
        own->capture_count = own->rt_def.capture_count = 1;
        own->rt_def.signature = "";
        own->rt_def.invoke = fletllvm_closure_trampoline;
    }
    return &own->rt_def;
}

/* The program holds it no more. */
static void fletllvm_lib_let_given(void *address) {
    FletLibGiven *given = (FletLibGiven *)address;
    given->next = fletllvm_lib_given_back;
    fletllvm_lib_given_back = given;
}

int32_t fletllvm_lib_function_in(void *runtime, uint32_t magic, const FletLlvmLibFunction *given, const FletLlvmLibType *type,
        const char *refusal, FrogletValue *out) {
    FrogletLibRuntime *state = (FrogletLibRuntime *)runtime;
    if (given == NULL || given->call == NULL) {
        fletllvm_lib_function_drop(given);
        return froglet_lib_misuse(state, refusal);
    }
    FrogletStatus status = FROGLET_OK;
    FletLibGiven *kept = (FletLibGiven *)malloc(sizeof *kept);
    FrogletValue held = kept != NULL ? flet_new_held(&flet_held_class, &status) : froglet_null();
    if (held.kind != FROGLET_OBJECT || froglet_failed(&status)) {
        free(kept);
        fletllvm_lib_function_drop(given);
        return froglet_lib_fail_text(state, FROGLET_OUT_OF_MEMORY, "Out of memory.");
    }
    *kept = (FletLibGiven){ .function = *given, .type = type, .magic = magic };
    FletHeld *holder = (FletHeld *)(void *)froglet_as_object(held);
    holder->address = kept;
    holder->release = fletllvm_lib_let_given;
    /* A foreign function has one immutable capture, ending at the caller's
     * context. Any handles the context owns are external roots. Transfer the
     * two initial counts: a retain/release pair would register the capture as
     * a cycle candidate. It stays dynamic so its holder is released normally. */
    FrogletCell *cell = froglet_cell_new(true, &status);
    FrogletValue made = froglet_failed(&status) ? froglet_null() : froglet_closure_new(fletllvm_lib_taker(type->count - type->index), false, &status);
    if (froglet_failed(&status)) {
        froglet_cell_release(&cell);
        froglet_release(&held);
        return froglet_lib_failed(state, &status);
    }
    froglet_move(&cell->as.value, held);
    froglet_as_closure(made)->captures[0] = cell;
    froglet_move(out, made);
    return FROGLET_LIB_OK;
}

void fletllvm_lib_function_drop(const FletLlvmLibFunction *given) {
    if (given != NULL && given->release != NULL)
        given->release(given->context);
}

/* ── Lists, sets, maps and enums, one part at a time ──
 * What a C program does with one it holds: its arguments are boxed, the first is what it holds. */

void fletllvm_lib_list_new(FletLlvmModule *mod, const FrogletValue *args, FrogletValue *ret, FrogletStatus *status) {
    (void)mod, (void)args;
    fletllvm_create_list(NULL, 0, ret, status);
}

void fletllvm_lib_list_count(FletLlvmModule *mod, const FrogletValue *args, FrogletValue *ret, FrogletStatus *status) {
    (void)mod;
    if (args[0].kind != FROGLET_LIST)
        froglet_fail(status, FROGLET_KIND_MISMATCH, "Not a List.");
    else
        froglet_move(ret, froglet_from_i64(froglet_as_list(args[0])->count));
}

void fletllvm_lib_list_get(FletLlvmModule *mod, const FrogletValue *args, FrogletValue *ret, FrogletStatus *status) {
    (void)mod;
    fletllvm_get_index(&args[0], &args[1], ret, status);
}

void fletllvm_lib_list_set(FletLlvmModule *mod, const FrogletValue *args, FrogletValue *ret, FrogletStatus *status) {
    (void)mod, (void)ret;
    fletllvm_set_index(&args[0], &args[1], &args[2], status);
}

void fletllvm_lib_list_add(FletLlvmModule *mod, const FrogletValue *args, FrogletValue *ret, FrogletStatus *status) {
    (void)mod, (void)ret;
    if (args[0].kind != FROGLET_LIST)
        froglet_fail(status, FROGLET_KIND_MISMATCH, "Not a List.");
    else
        fletllvm_list_append_val(froglet_as_list(args[0]), args[1], status);
}

/* The entries of a set or a map, by their place in its order. */
static FrogletMap *fletllvm_lib_map_of(const FrogletValue *of, uint8_t kind, FrogletStatus *status) {
    if (of->kind == kind)
        return froglet_as_map(*of);
    froglet_fail(status, FROGLET_KIND_MISMATCH, kind == FROGLET_SET ? "Not a Set." : "Not a Map.");
    return NULL;
}

static void fletllvm_lib_entry_at(const FrogletValue *args, uint8_t kind, bool value, FrogletValue *ret, FrogletStatus *status) {
    FrogletMap *map = fletllvm_lib_map_of(&args[0], kind, status);
    int64_t at = froglet_as_i64(args[1]);
    if (map == NULL)
        return;
    if (at < 0 || at >= map->count)
        froglet_fail(status, FROGLET_LIST_INDEX, "There is nothing at this index.");
    else
        froglet_assign(ret, (value ? flet_value_of : flet_key_of)(map, froglet_map_iteration_slot(map, at)));
}

static void fletllvm_lib_find(const FrogletValue *args, uint8_t kind, FrogletValue *ret, FrogletStatus *status) {
    FrogletMap *map = fletllvm_lib_map_of(&args[0], kind, status);
    if (map == NULL)
        return;
    int64_t slot = fletllvm_map_find(map, args[1], status);
    if (!froglet_failed(status))
        froglet_move(ret, froglet_from_bool(slot >= 0));
}

void fletllvm_lib_set_new(FletLlvmModule *mod, const FrogletValue *args, FrogletValue *ret, FrogletStatus *status) {
    (void)mod, (void)args;
    froglet_move(ret, fletllvm_new_map(&fletllvm_tables[FLETLLVM_SET_FORM], status));
}

void fletllvm_lib_set_count(FletLlvmModule *mod, const FrogletValue *args, FrogletValue *ret, FrogletStatus *status) {
    (void)mod;
    FrogletMap *map = fletllvm_lib_map_of(&args[0], FROGLET_SET, status);
    if (map != NULL)
        froglet_move(ret, froglet_from_i64(map->count));
}

void fletllvm_lib_set_at(FletLlvmModule *mod, const FrogletValue *args, FrogletValue *ret, FrogletStatus *status) {
    (void)mod;
    fletllvm_lib_entry_at(args, FROGLET_SET, false, ret, status);
}

void fletllvm_lib_set_has(FletLlvmModule *mod, const FrogletValue *args, FrogletValue *ret, FrogletStatus *status) {
    (void)mod;
    fletllvm_lib_find(args, FROGLET_SET, ret, status);
}

void fletllvm_lib_set_add(FletLlvmModule *mod, const FrogletValue *args, FrogletValue *ret, FrogletStatus *status) {
    (void)mod, (void)ret;
    FrogletMap *map = fletllvm_lib_map_of(&args[0], FROGLET_SET, status);
    if (map != NULL)
        fletllvm_map_store(map, args[1], status);
}

void fletllvm_lib_map_new(FletLlvmModule *mod, const FrogletValue *args, FrogletValue *ret, FrogletStatus *status) {
    (void)mod, (void)args;
    froglet_move(ret, fletllvm_new_map(&fletllvm_tables[0], status));
}

void fletllvm_lib_map_count(FletLlvmModule *mod, const FrogletValue *args, FrogletValue *ret, FrogletStatus *status) {
    (void)mod;
    FrogletMap *map = fletllvm_lib_map_of(&args[0], FROGLET_MAP, status);
    if (map != NULL)
        froglet_move(ret, froglet_from_i64(map->count));
}

void fletllvm_lib_map_key_at(FletLlvmModule *mod, const FrogletValue *args, FrogletValue *ret, FrogletStatus *status) {
    (void)mod;
    fletllvm_lib_entry_at(args, FROGLET_MAP, false, ret, status);
}

void fletllvm_lib_map_value_at(FletLlvmModule *mod, const FrogletValue *args, FrogletValue *ret, FrogletStatus *status) {
    (void)mod;
    fletllvm_lib_entry_at(args, FROGLET_MAP, true, ret, status);
}

void fletllvm_lib_map_has(FletLlvmModule *mod, const FrogletValue *args, FrogletValue *ret, FrogletStatus *status) {
    (void)mod;
    fletllvm_lib_find(args, FROGLET_MAP, ret, status);
}

void fletllvm_lib_map_get(FletLlvmModule *mod, const FrogletValue *args, FrogletValue *ret, FrogletStatus *status) {
    (void)mod;
    if (fletllvm_lib_map_of(&args[0], FROGLET_MAP, status) != NULL)
        fletllvm_get_index(&args[0], &args[1], ret, status);
}

void fletllvm_lib_map_set(FletLlvmModule *mod, const FrogletValue *args, FrogletValue *ret, FrogletStatus *status) {
    (void)mod, (void)ret;
    if (fletllvm_lib_map_of(&args[0], FROGLET_MAP, status) != NULL)
        fletllvm_set_index(&args[0], &args[1], &args[2], status);
}

static int32_t fletllvm_lib_variant(FletLlvmModule *mod, int32_t enumeration, const FrogletValue *of, FrogletStatus *status) {
    const FletLlvmEnumDesc *e = &mod->enums[enumeration];
    const FrogletRecordDef *definition = of->kind == FROGLET_ENUM ? froglet_definition_of(froglet_as_record(*of)) : NULL;
    if (definition != NULL && definition >= e->variant_defs && definition < e->variant_defs + e->variant_count)
        return (int32_t)(definition - e->variant_defs);
    froglet_fail(status, FROGLET_KIND_MISMATCH, "Not a value of this enum.");
    return -1;
}

void fletllvm_lib_variant_of(FletLlvmModule *mod, int32_t enumeration, const FrogletValue *args, FrogletValue *ret, FrogletStatus *status) {
    int32_t variant = fletllvm_lib_variant(mod, enumeration, &args[0], status);
    if (variant >= 0)
        froglet_move(ret, froglet_from_i64(variant));
}

void fletllvm_lib_payload_of(FletLlvmModule *mod, int32_t enumeration, int32_t variant, int32_t at, const FrogletValue *args,
        FrogletValue *ret, FrogletStatus *status) {
    int32_t own = fletllvm_lib_variant(mod, enumeration, &args[0], status);
    if (own >= 0 && own != variant)
        froglet_fail(status, FROGLET_ENUM_PAYLOAD, "Enum payload access does not match the selected variant.");
    else if (own >= 0)
        froglet_assign(ret, froglet_record_part(froglet_as_record(args[0]), at));
}

#ifdef FLETLLVM_PAGE
/* ── The four functions a page's host calls. Everything they are given is checked: it may be wrong ── */

typedef struct FletLibPageCall {
    FrogletDomHostFn host;
    void *context;
    int64_t listener;
    int64_t event;
    const char *channel;
    size_t channel_length;
    const char *payload;
    size_t payload_length;
} FletLibPageCall;

static int32_t fletllvm_lib_page_attached(void *view, FletLlvmModule *mod, void *with) {
    const FletLibPageCall *asked = (const FletLibPageCall *)with;
    (void)view;
    (void)mod;
    froglet_dom_host = asked->host;
    froglet_dom_context = asked->host != NULL ? asked->context : NULL;
    return FROGLET_LIB_OK;
}

int32_t fletllvm_lib_dom_attach(uint32_t magic, void *runtime, FrogletDomHostFn host, void *context) {
    FletLibPageCall asked = { .host = host, .context = context };
    return fletllvm_lib_call(magic, runtime, fletllvm_lib_page_attached, &asked);
}

static int32_t fletllvm_lib_no_listener(void *view) {
    return fletllvm_lib_misuse(view, "The listener is not one this runtime handed the host.");
}

static int32_t fletllvm_lib_page_dispatched(void *view, FletLlvmModule *mod, void *with) {
    const FletLibPageCall *asked = (const FletLibPageCall *)with;
    FrogletStatus status = FROGLET_OK;
    /* The call itself is what was asked for: what waits goes on after it (fletllvm_lib_run). One of a timer believed lost does no
     * harm, and leaves the other one set. */
    if (fletllvm_page_is_wake(asked->listener)) {
        fletllvm_page_timer_set = fletllvm_page_timer_set && asked->listener != fletllvm_page_timer_wake;
        return FROGLET_LIB_OK;
    }
    int64_t watched = fletllvm_gl_listener(asked->listener);
    if (watched < 0 && !froglet_dom_listener_held(asked->listener))
        return fletllvm_lib_no_listener(view);
    FrogletValue argument = froglet_dom_handle(asked->event, 3);
    if (watched >= 0)
        fletllvm_gl_run(mod, watched, &status);
    else
        fletllvm_page_run(mod, asked->listener, &argument, asked->event != 0 ? 1 : 0, &status);
    return status.code != NULL ? fletllvm_lib_failed(view, &status) : FROGLET_LIB_OK;
}

int32_t fletllvm_lib_dom_dispatch(uint32_t magic, void *runtime, int64_t listener, int64_t event) {
    FletLibPageCall asked = { .listener = listener, .event = event };
    return fletllvm_lib_call(magic, runtime, fletllvm_lib_page_dispatched, &asked);
}

static int32_t fletllvm_lib_page_told(void *view, FletLlvmModule *mod, void *with) {
    const FletLibPageCall *asked = (const FletLibPageCall *)with;
    FrogletStatus status = FROGLET_OK;
    FrogletValue given[2] = { froglet_null(), froglet_null() };
    if (!froglet_dom_listener_held(asked->listener))
        return fletllvm_lib_no_listener(view);
    int32_t outcome = fletllvm_lib_text_in(view, asked->channel, asked->channel_length, &given[0],
        "The channel is not UTF-8 (or is NULL with a length).");
    if (outcome == FROGLET_LIB_OK)
        outcome = fletllvm_lib_text_in(view, asked->payload, asked->payload_length, &given[1],
            "The payload is not UTF-8 (or is NULL with a length).");
    if (outcome == FROGLET_LIB_OK) {
        fletllvm_page_run(mod, asked->listener, given, 2, &status);
        if (status.code != NULL)
            outcome = fletllvm_lib_failed(view, &status);
    }
    froglet_release(&given[0]);
    froglet_release(&given[1]);
    return outcome;
}

int32_t fletllvm_lib_dom_message(uint32_t magic, void *runtime, int64_t listener, const char *channel,
        size_t channel_length, const char *payload, size_t payload_length) {
    FletLibPageCall asked = { .listener = listener, .channel = channel, .channel_length = channel_length, .payload = payload,
        .payload_length = payload_length };
    return fletllvm_lib_call(magic, runtime, fletllvm_lib_page_told, &asked);
}

static int32_t fletllvm_lib_page_forgot(void *view, FletLlvmModule *mod, void *with) {
    (void)mod;
    int64_t listener = ((const FletLibPageCall *)with)->listener;
    return fletllvm_page_is_wake(listener) || fletllvm_gl_forget(listener) || froglet_dom_forget_listener(listener) ? FROGLET_LIB_OK : fletllvm_lib_no_listener(view);
}

int32_t fletllvm_lib_dom_forget(uint32_t magic, void *runtime, int64_t listener) {
    FletLibPageCall asked = { .listener = listener };
    return fletllvm_lib_call(magic, runtime, fletllvm_lib_page_forgot, &asked);
}
#endif
