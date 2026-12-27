/* White-box counterpart of GraphWorkers.py. Exercise the distributed adapter
 * with a tiny module whose foreign destructors call back into this same ABI.
 * The host owns no cells across restarts, only opaque numbers. */
#include <pthread.h>
#include <stdatomic.h>
#include <errno.h>
#include <sched.h>
#include <signal.h>

static _Atomic int refuse_start;
static int try_create(pthread_t *thread, const pthread_attr_t *attr, void *(*run)(void *), void *arg) {
    return refuse_start ? EAGAIN : pthread_create(thread, attr, run, arg);
}
#define pthread_create try_create
#include "fletllvm-lib.c"
#undef pthread_create

#define LIB 0x1234568u
#define CHECK(c) do { if (!(c)) { fprintf(stderr, "line %d: %s\n", __LINE__, #c); exit(2); } } while (0)
static void *rt, *handle;
static FletCallback *saved;
static _Atomic int calls, releases, rejected;
static bool initializing, destroy_in_answer, leaving_catch;

static void answer(FletLlvmModule *mod, FletLlvmClosure *closure, FrogletValue *args, int32_t count,
        FrogletValue *out, FrogletStatus *status) {
    CHECK(mod == fletllvm_active_mod && count == 0);
    ++calls;
    if (leaving_catch)
        fletllvm_push_caught(mod->globals[0]);
    if (destroy_in_answer) {
        fletllvm_lib_runtime_destroy(LIB, rt);
        CHECK(fletllvm_lib.module == mod && fletllvm_lib.world && fletllvm_lib.running);
    }
    froglet_move(out, froglet_from_i64(7));
}

void fletllvm_init_module(FletLlvmModule *mod, FrogletStatus *status) {
    fletllvm_mod_init(mod, 1, 0, 1, 0, 0, 0, 0, status);
    if (!mod->shared)
        mod->funcs[0] = (FletLlvmFuncDesc){.fn = answer, .name = "answer", .return_type = "Any",
            .rt_def = {"answer", "", 0, 0, fletllvm_closure_trampoline, NULL}};
    fletllvm_mod_types(mod, NULL, status);
}

static void reject_start(void) {
    void *other = NULL;
    CHECK(fletllvm_lib_runtime_create(LIB, &other, NULL) == FROGLET_LIB_MISUSE);
    CHECK(other && other != rt);
    fletllvm_lib_runtime_destroy(LIB, other);
    CHECK(fletllvm_lib_runtime_shared(LIB, &other) == FROGLET_LIB_MISUSE);
    CHECK(other && other != rt);
    fletllvm_lib_runtime_destroy(LIB, other);
}

int32_t fletllvm_program_main(FletLlvmModule *mod, FrogletStatus *status) {
    if (initializing) {
        CHECK(rt == NULL);
        reject_start();
    }
    return 0;
}

static FletCallback *remember(FletLlvmModule *mod) {
    FrogletStatus s = FROGLET_OK;
    FletCall call;
    flet_begin(&call, mod, &s, "remember");
    FrogletValue f = froglet_closure_new(&mod->funcs[0].rt_def, false, &s);
    FletCallback *number = flet_keep_callback(&call, (const FletValue *)(void *)&f, true);
    flet_end(&call);
    froglet_release(&f);
    CHECK(number && !s.code);
    return number;
}

static void invoke(FletCallback *address) {
    FletCall call;
    FletValue out = {0};
    flet_enter(address, &call, "destructor");
    flet_call_back(&call, address, NULL, 0, &out);
    CHECK(!flet_failed(&call) && froglet_as_i64(FLET_VALUE(&out)) == 7);
    flet_leave(&call, &out);
}

static void revoked(void *address) {
    FletCall call;
    FletValue out = {0}, error;
    flet_enter(address, &call, "destructor");
    CHECK(flet_failed(&call) && !call.module && !call.outer);
    CHECK(!flet_take_error(&call, &error) && flet_is_null(&error));
    const char *code, *message;
    flet_error_texts(&call, &error, &code, &message);
    CHECK(!strcmp(code, "FLET3108") && *message);
    flet_call_back(&call, address, NULL, 0, &out);
    CHECK(flet_is_null(&out) && flet_failed(&call));
    flet_leave(&call, &out);
    ++rejected;
}

static void at_exit(void) { revoked(saved); }

static FrogletValue owned(FletLlvmModule *mod, void *p, void (*release)(void *)) {
    FrogletStatus s = FROGLET_OK;
    FletCall call;
    flet_begin(&call, mod, &s, "own");
    FrogletValue object = flet_cell_of(&call, p, release, false);
    flet_end(&call);
    CHECK(!s.code && object.kind == FROGLET_OBJECT);
    return object;
}

static int32_t keep(void *view, FletLlvmModule *mod, void *with) {
    CHECK(!flet_find_callback(saved));
    FletCallback *next = remember(mod);
    CHECK(next != saved && !flet_find_callback(saved));
    if (saved) {
        FletCall guard;
        FrogletStatus status = FROGLET_OK;
        flet_begin(&guard, mod, &status, "new life");
        revoked(saved);
        CHECK(flet_running == &guard && !status.code);
        flet_end(&guard);
    }
    saved = next;
    invoke(next);
    mod->globals[0] = owned(mod, next, revoked);
    return FROGLET_LIB_OK;
}

/* Each closure's last capture invokes the other one. In the cyclic case
 * the destructor runs only during the final cleanup of the world. */
static int32_t captures(void *view, FletLlvmModule *mod, void *cyclic) {
    FrogletStatus s = FROGLET_OK;
    FletCall call;
    FrogletValue fs[2];
    FletCallback *ns[2];
    mod->funcs[0].rt_def.capture_count = cyclic ? 2 : 1;
    flet_begin(&call, mod, &s, "captures");
    for (int i = 0; i < 2; i++) {
        fs[i] = froglet_closure_new(&mod->funcs[0].rt_def, cyclic != NULL, &s);
        ns[i] = flet_keep_callback(&call, (const FletValue *)(void *)&fs[i], true);
        CHECK(ns[i] && !s.code);
    }
    flet_end(&call);
    for (int i = 0; i < 2; i++) {
        FrogletClosure *closure = froglet_as_closure(fs[i]);
        closure->captures[0] = froglet_cell_new(true, &s);
        closure->captures[0]->as.value = owned(mod, ns[1 - i], revoked);
        if (cyclic) {
            closure->captures[1] = froglet_cell_new(true, &s);
            closure->captures[1]->as.value = froglet_retain(fs[i]);
        }
        froglet_release(&fs[i]);
    }
    CHECK(!s.code);
    return 0;
}

static int32_t generations(void *view, FletLlvmModule *mod, void *with) {
    FletCallback *first = remember(mod);
    FletKept *place = flet_find_callback(first);
    flet_forget(first);
    CHECK(place && flet_kept_free == place);
    /* Skip the middle of a long reuse sequence, including the old wrap. */
    uintptr_t state = place->state;
    place->state += ((1u << 24) - 1) * FLET_CALLBACK_STEP;
    FletCallback *second = remember(mod);
    CHECK(second != first && flet_find_callback(second) == place);
    revoked(first);
    flet_forget(second);
    place->state = state % FLET_CALLBACK_STEP + (FLET_CALLBACK_MAX - 1) * FLET_CALLBACK_STEP;
    FletCallback *last = remember(mod);
    CHECK(flet_find_callback(last) == place);
    flet_forget(last);
    CHECK(flet_kept_free != place);
    FletCallback *many[1025];
    for (int i = 0; i < 1025; ++i) {
        many[i] = remember(mod);
        CHECK(flet_find_callback(many[i]) && flet_find_callback(many[i]) != place);
    }
    for (int i = 0; i < 1025; ++i) {
        int j = (i * 13) % 1025;
        CHECK(flet_find_callback(many[j]));
        flet_forget(many[j]);
        revoked(many[j]);
    }
    revoked(first);
    revoked(last);
    CHECK(!flet_kept_live && !flet_kept);
    return 0;
}

static int32_t cancelled(void *view, FletLlvmModule *mod, void *with) {
    FrogletStatus status = FROGLET_OK;
    FletCall call;
    FletCallback *slots[FLET_SLOTS] = {0};
    FrogletValue f = froglet_closure_new(&mod->funcs[0].rt_def, false, &status);
    FletValue *value = (FletValue *)(void *)&f;
    FletRegistration first, twice, elsewhere;
    flet_begin(&call, mod, &status, "prepare");
    FletCallback *n = flet_register_callback(&call, value, slots, &first);
    CHECK(n && slots[0] == n && first.fresh && flet_kept_live == 1);
    CHECK(flet_register_callback(&call, value, slots, &twice) == n);
    CHECK(!twice.fresh && !twice.slot && twice.index == 0);
    CHECK(flet_register_callback(&call, value, slots, &elsewhere) == n);
    flet_cancel_registration(&elsewhere);
    flet_cancel_registration(&twice);
    CHECK(slots[0] == n && flet_find_callback(n));
    flet_cancel_registration(&first);
    CHECK(slots[0] == NULL && !flet_kept_live);
    revoked(n);
    /* A cancelled reservation can leave a hole before another slot. */
    FletCallback *other = remember(mod);
    slots[1] = other;
    CHECK(flet_take_slot(&call, slots, other) == 1 && !slots[0]);
    FletKept *place = flet_find_callback(other);
    CHECK(place);
    FletCallback *more[FLET_SLOTS] = {0};
    CHECK(flet_register_callback(&call, (FletValue *)(void *)&place->callback.function, more, &first) == other);
    CHECK(!first.fresh && more[0] == other);
    flet_cancel_registration(&first);
    CHECK(!more[0] && flet_find_callback(other) && slots[1] == other);
    flet_forget(other);
    flet_end(&call);
    froglet_release(&f);
    CHECK(!status.code && !flet_kept_live);
    return 0;
}

static void *forget_from_host(void *number) {
    flet_forget(number);
    flet_forget(number);
    return NULL;
}

static int32_t copy_number(void *view, FletLlvmModule *mod, void *address) {
    FrogletStatus status = FROGLET_OK;
    FletRegistration reg;
    FletCall call;
    flet_begin(&call, mod, &status, "copy");
    FrogletValue f = froglet_closure_new(&mod->funcs[0].rt_def, false, &status);
    FletCallback *n = flet_copy_callback(&call, (FletValue *)(void *)&f, &reg);
    CHECK(n && !status.code);
    *(FletCallback **)address = n;
    froglet_release(&f);
    flet_end(&call);
    return 0;
}

static void *copy_on_host(void *address) {
    CHECK(!fletllvm_lib_call(LIB, rt, copy_number, address));
    return NULL;
}

static _Atomic int release_ready;
static void *race_forget(void *numbers) {
    FletCallback **list = numbers;
    release_ready = 1;
    while (release_ready == 1) sched_yield();
    for (int i = 255; i >= 0; --i) flet_forget(list[i]);
    return NULL;
}

static int32_t holds(void *view, FletLlvmModule *mod, void *numbers) {
    FrogletStatus status = FROGLET_OK;
    FletCall call;
    flet_begin(&call, mod, &status, "hold");
    FrogletValue f = froglet_closure_new(&mod->funcs[0].rt_def, false, &status);
    FletCallback **list = numbers;
    for (int i = 0; i < 256; ++i) {
        list[i] = flet_hold_callback(&call, (FletValue *)(void *)&f);
        CHECK(list[i] && !status.code);
    }
    froglet_release(&f);
    flet_end(&call);
    return 0;
}

static int32_t copied(void *view, FletLlvmModule *mod, void *unused) {
    FrogletStatus status = FROGLET_OK;
    FletCall call;
    flet_begin(&call, mod, &status, "copied");
    FletRegistration reg;
    FletCallback *first = NULL;
    for (int i = 0; i < 100000; ++i) {
        FrogletValue f = froglet_closure_new(&mod->funcs[0].rt_def, false, &status);
        FletCallback *n = flet_copy_callback(&call, (FletValue *)(void *)&f, &reg);
        if (!i) first = n;
        CHECK(n && n == first && reg.fresh == !i && flet_kept_live == 1);
        if (i == 1) {
            FletCallback *address = flet_keep_callback(&call, (FletValue *)(void *)&f, true);
            CHECK(address && address != n);
            flet_forget(address);
        }
        froglet_release(&f);
    }
    invoke(first);
    flet_forget(first);
    FrogletFunctionDef definition = mod->funcs[0].rt_def;
    definition.capture_count = 1;
    FrogletCell *cells[2] = {froglet_cell_new(true, &status), froglet_cell_new(true, &status)};
    FletCallback *kept[2];
    for (int i = 0; i < 10; ++i) {
        FrogletValue f = froglet_closure_new(&definition, false, &status);
        froglet_closure_capture(f, 0, cells[i % 2]);
        FletCallback *n = flet_copy_callback(&call, (FletValue *)(void *)&f, &reg);
        if (i < 2) kept[i] = n;
        CHECK(n && n == kept[i % 2] && reg.fresh == (i < 2));
        froglet_release(&f);
    }
    CHECK(kept[0] != kept[1] && flet_kept_live == 2);
    for (int i = 0; i < 2; ++i) {
        flet_forget(kept[i]);
        froglet_cell_release(&cells[i]);
    }
    FrogletValue f = froglet_closure_new(&mod->funcs[0].rt_def, false, &status);
    FletCallback *n = flet_hold_callback(&call, (FletValue *)(void *)&f);
    CHECK(n && flet_kept_live == 1);
    pthread_t thread;
    CHECK(!pthread_create(&thread, NULL, forget_from_host, n));
    CHECK(!pthread_join(thread, NULL));
    CHECK(!flet_find_callback(n) && flet_kept_live == 1 && froglet_as_closure(f)->references == 2);
    flet_release_forgotten();
    CHECK(!flet_kept_live && froglet_as_closure(f)->references == 1);
    FletCallback *other = flet_hold_callback(&call, (FletValue *)(void *)&f);
    CHECK(other && other != n && flet_callback_at(n) == flet_callback_at(other));
    CHECK(!pthread_create(&thread, NULL, forget_from_host, n));
    CHECK(!pthread_join(thread, NULL));
    flet_release_forgotten();
    CHECK(flet_find_callback(other) && flet_kept_live == 1);
    flet_forget(other);
    froglet_release(&f);
    flet_end(&call);
    CHECK(!status.code && !flet_kept_live);
    return 0;
}

/* Reach the final encodable place and generation without allocating
 * sixteen million entries. This isolated process has no active runtime. */
static void last_slot(void) {
    uint32_t capacity = FLET_LIB_PLACES * FLET_LIB_BLOCKS - 1u;
    FletLibSlot *block = calloc(FLET_LIB_PLACES, sizeof *block);
    CHECK(block && !fletllvm_lib_places && !fletllvm_lib_resting);
    fletllvm_lib_blocks[FLET_LIB_BLOCKS - 1] = block;
    fletllvm_lib_places = capacity - 1;
    FletLibSlot *slot = fletllvm_lib_slot_at(capacity - 1);
    slot->state = UINT64_C(0xfffd) << 32;
    void *first = fletllvm_lib_give(LIB, false, froglet_null(), 19, 1);
    uint32_t place, uses;
    bool last;
    CHECK(first && fletllvm_lib_slot_of(LIB, false, first, &place, &uses) == slot);
    CHECK(place == capacity - 1 && uses == 0xfffe);
    CHECK(fletllvm_lib_own(slot, uses, -1, &last) && last);
    fletllvm_lib_rest(place, slot);
    void *second = fletllvm_lib_give(LIB, false, froglet_null(), 20, 1);
    CHECK(second && second != first && !fletllvm_lib_handle_retain(LIB, first));
    CHECK(fletllvm_lib_slot_of(LIB, false, second, &place, &uses) == slot);
    CHECK(place == capacity - 1 && uses == 0xffff && fletllvm_lib_handle_type(LIB, second) == 20);
    CHECK(fletllvm_lib_own(slot, uses, -1, &last) && last);
    fletllvm_lib_rest(place, slot);
    CHECK(!fletllvm_lib_resting && !fletllvm_lib_give(LIB, false, froglet_null(), 21, 1));
    CHECK(!fletllvm_lib_handle_retain(LIB, first) && !fletllvm_lib_handle_retain(LIB, second));
    fletllvm_lib_blocks[FLET_LIB_BLOCKS - 1] = NULL;
    free(block);
}

static void destroy_view(void *address) {
    ++releases;
    FrogletWorld *world = fletllvm_lib.world;
    CHECK(world && world->releasing);
    fletllvm_lib_runtime_destroy(LIB, address);
    CHECK(fletllvm_lib.world == world && world->releasing);
    if (fletllvm_lib.stopping) reject_start();
}

enum path { GLOBAL, RETURN, STATS, COLLECT, TRIM, RELEASE };
static int32_t retire(void *view, FletLlvmModule *mod, void *with) {
    enum path how = *(enum path *)with;
    FrogletValue value = owned(mod, rt, destroy_view);
    if (how == GLOBAL) {
        mod->globals[0] = value;
    } else {
        handle = fletllvm_lib_give(LIB, false, value, 0, fletllvm_lib.life);
        CHECK(handle);
        if (how == RETURN) fletllvm_lib_handle_release(LIB, handle);
    }
    return FROGLET_LIB_OK;
}

static void *release_other(void *number) {
    fletllvm_lib_handle_release(LIB, number);
    return NULL;
}

static void closed(void) {
    CHECK(!fletllvm_lib.module && !fletllvm_lib.world && !fletllvm_lib.views);
    CHECK(!fletllvm_lib.running && !fletllvm_lib.ending && !fletllvm_lib.stopping && !fletllvm_lib.starting);
#ifdef FROGLET_RT_WORKERS
    CHECK(!fletllvm_lib_home && !fletllvm_crew && !fletllvm_crew_has_last);
#endif
}

static void destructors(void) {
    for (enum path how = GLOBAL; how <= RELEASE; ++how) {
#ifdef FROGLET_RT_WORKERS
        if (how == RELEASE) continue; /* Always deferred on a worker domain. */
#endif
        int before = releases;
        CHECK(fletllvm_lib_runtime_create(LIB, &rt, NULL) == 0);
        CHECK(fletllvm_lib_call(LIB, rt, retire, &how) == 0);
        if (how == GLOBAL) fletllvm_lib_runtime_destroy(LIB, rt);
        if (how == RELEASE) fletllvm_lib_handle_release(LIB, handle);
        if (how >= STATS && how <= TRIM) {
            pthread_t thread;
            CHECK(!pthread_create(&thread, NULL, release_other, handle));
            CHECK(!pthread_join(thread, NULL));
            CHECK(releases == before);
            FrogletMemoryStats stats = {.size = sizeof stats};
            if (how == STATS) CHECK(fletllvm_lib_memory_stats(LIB, rt, &stats) == 0);
            if (how == COLLECT) CHECK(fletllvm_lib_memory_collect(LIB, rt, 0) != UINT64_MAX);
            if (how == TRIM) CHECK(fletllvm_lib_memory_trim(LIB, rt, 0) != UINT64_MAX);
        }
        CHECK(releases == before + 1);
        closed();
    }
}

static void restart(void *context, uint64_t bytes, uint64_t quota) {
    void *old = rt;
    fletllvm_lib_runtime_destroy(LIB, old);
    CHECK(fletllvm_lib_runtime_create(LIB, &rt, NULL) == 0 && rt != old);
}

#ifndef FROGLET_RT_WORKERS
static void *install_shared(void *unused) {
    CHECK(!fletllvm_lib_runtime_shared(LIB, &rt));
    CHECK(!fletllvm_lib_call(LIB, rt, keep, NULL));
    fletllvm_lib_runtime_destroy(LIB, rt);
    return NULL;
}

static void exit_shared(void) {
    int before = calls;
    invoke(saved);
    CHECK(calls == before + 1);
}

static int32_t again(void *view, FletLlvmModule *mod, void *unused) {
    FletKept *place = flet_find_callback(saved);
    CHECK(place);
    FletCall call;
    FrogletStatus s = FROGLET_OK;
    flet_begin(&call, mod, &s, "repeat");
    CHECK(flet_keep_callback(&call, (const FletValue *)(void *)&place->callback.function, true) == saved);
    flet_end(&call);
    CHECK(place->owner == flet_callback_thread && flet_kept_live == 1 && !s.code);
    return 0;
}

static void *register_again(void *unused) {
    CHECK(!fletllvm_lib_call(LIB, rt, again, NULL));
    CHECK(flet_find_callback(saved));
    invoke(saved);
    return NULL;
}
#endif

static int32_t press(void *view, FletLlvmModule *mod, void *with) {
    void *block = froglet_mem_alloc(1u << 20);
    CHECK(block);
    froglet_mem_free(block);
    return FROGLET_LIB_OK;
}

static void callbacks(void) {
    int before = calls, old = rejected;
    initializing = true;
    CHECK(fletllvm_lib_runtime_create(LIB, &rt, NULL) == 0);
    initializing = false;
    CHECK(fletllvm_lib_call(LIB, rt, keep, NULL) == 0);
    restart(NULL, 0, 0);
    CHECK(fletllvm_lib_call(LIB, rt, keep, NULL) == 0);
    FrogletWorldConfig cfg = {.size = sizeof cfg, .quota_bytes = 4u << 20, .pressure_percent = 1};
    CHECK(!fletllvm_lib_memory_configure(LIB, rt, &cfg));
    CHECK(!fletllvm_lib_memory_on_pressure(LIB, rt, restart, NULL));
    CHECK(!fletllvm_lib_call(LIB, rt, press, NULL));
    CHECK(calls == before + 2);
    CHECK(fletllvm_lib_call(LIB, rt, keep, NULL) == 0);
    fletllvm_lib_runtime_destroy(LIB, rt);
    CHECK(calls == before + 3 && rejected == old + 5);
    closed();
    revoked(saved);
    CHECK(!atexit(at_exit));
    for (int cycle = 0; cycle <= 1; ++cycle) {
        old = rejected;
        FrogletWorldConfig idle = {.size = sizeof idle, .gc_idle_only = true};
        CHECK(!fletllvm_lib_runtime_create(LIB, &rt, &idle));
        CHECK(!fletllvm_lib_call(LIB, rt, captures, cycle ? &cycle : NULL));
        CHECK(rejected == old);
        fletllvm_lib_runtime_destroy(LIB, rt);
        CHECK(rejected == old + 2 && calls == before + 3);
        closed();
    }
    CHECK(!fletllvm_lib_runtime_create(LIB, &rt, NULL));
    CHECK(!fletllvm_lib_call(LIB, rt, generations, NULL));
    CHECK(!fletllvm_lib_call(LIB, rt, cancelled, NULL));
    CHECK(!fletllvm_lib_call(LIB, rt, copied, NULL));
    FletCallback *first, *second_copy, *repeat;
    pthread_t sender;
    CHECK(!fletllvm_lib_call(LIB, rt, copy_number, &first));
    CHECK(!pthread_create(&sender, NULL, copy_on_host, &second_copy));
    CHECK(!pthread_join(sender, NULL));
    CHECK(!fletllvm_lib_call(LIB, rt, copy_number, &repeat) && first == repeat);
#ifdef FROGLET_RT_WORKERS
    CHECK(first == second_copy); /* Both registrations used the home thread. */
#else
    CHECK(first != second_copy && flet_find_callback(first) && !flet_find_callback(second_copy));
    invoke(first);
#endif
    fletllvm_lib_runtime_destroy(LIB, rt);
    closed();
    revoked(first);
    revoked(second_copy);
    for (int round = 0; round < 8; ++round) {
        FletCallback *list[256];
        CHECK(!fletllvm_lib_runtime_create(LIB, &rt, NULL));
        CHECK(!fletllvm_lib_call(LIB, rt, holds, list));
        release_ready = 0;
        CHECK(!pthread_create(&sender, NULL, race_forget, list));
        while (!release_ready) sched_yield();
        release_ready = 2;
        fletllvm_lib_runtime_destroy(LIB, rt);
        CHECK(!pthread_join(sender, NULL));
        closed();
        for (int i = 0; i < 256; ++i) revoked(list[i]);
    }
#ifndef FROGLET_RT_WORKERS
    CHECK(!fletllvm_lib_runtime_create(LIB, &rt, NULL));
    CHECK(!fletllvm_lib_call(LIB, rt, keep, NULL));
    pthread_t second;
    CHECK(!pthread_create(&second, NULL, register_again, NULL));
    CHECK(!pthread_join(second, NULL));
    CHECK(!flet_find_callback(saved));
    CHECK(!fletllvm_lib_call(LIB, rt, again, NULL));
    leaving_catch = true;
    for (int i = 0; i < 10000; ++i) {
        invoke(saved);
        CHECK(!fletllvm_caught_count && !fletllvm_lib_depth && !fletllvm_lib.running);
    }
    leaving_catch = false;
    flet_forget(saved);
    CHECK(!flet_find_callback(saved) && flet_kept_live == 1);
    FrogletMemoryStats stats = {.size = sizeof stats};
    CHECK(!fletllvm_lib_memory_stats(LIB, rt, &stats) && !flet_kept_live);
    revoked(saved);
    fletllvm_lib_runtime_destroy(LIB, rt);
    closed();
    CHECK(!fletllvm_lib_runtime_create(LIB, &rt, NULL));
    CHECK(!fletllvm_lib_call(LIB, rt, keep, NULL));
    destroy_in_answer = true;
    invoke(saved);
    destroy_in_answer = false;
    closed();
    revoked(saved);
#endif
}

static void expected_abort(int signal_number) {
    _Exit(signal_number == SIGABRT ? 82 : 83);
}

static void *wrong_thread(void *number) {
    invoke(number);
    return NULL;
}

static int32_t misuse(void *view, FletLlvmModule *mod, void *how) {
    if (!strcmp(how, "thread")) {
        pthread_t thread;
        CHECK(!pthread_create(&thread, NULL, wrong_thread, remember(mod)));
        CHECK(!pthread_join(thread, NULL));
    } else {
        FrogletStatus status = FROGLET_OK;
        FletCall call;
        flet_begin(&call, mod, &status, "lend");
        FrogletValue f = froglet_closure_new(&mod->funcs[0].rt_def, false, &status);
        FletCallback *loan = flet_keep_callback(&call, (const FletValue *)(void *)&f, false);
        flet_end(&call);
        froglet_release(&f);
        CHECK(loan && !status.code);
        invoke(loan);
    }
    return 0;
}

/* Hold the gate across a close and a restart while another host submits
 * memory requests using the old number. No result may refer to the new life. */
static _Atomic int ready;
static void *inspect(void *old) {
    FrogletMemoryStats stats = {.size = sizeof stats};
    FrogletWorldConfig cfg = {.size = sizeof cfg, .quota_bytes = 1};
    ready = 1;
    CHECK(fletllvm_lib_memory_stats(LIB, old, &stats) == FROGLET_LIB_MISUSE);
    CHECK(fletllvm_lib_memory_configure(LIB, old, &cfg) == FROGLET_LIB_MISUSE);
    CHECK(fletllvm_lib_memory_on_pressure(LIB, old, restart, NULL) == FROGLET_LIB_MISUSE);
    CHECK(fletllvm_lib_memory_collect(LIB, old, 0) == UINT64_MAX);
    CHECK(fletllvm_lib_memory_trim(LIB, old, 0) == UINT64_MAX);
    return NULL;
}
static pthread_t observer;
static void change_life(void *with) {
    CHECK(!pthread_create(&observer, NULL, inspect, rt));
    while (!ready) sched_yield();
    restart(NULL, 0, 0);
}
static void race(void) {
    CHECK(!fletllvm_lib_runtime_create(LIB, &rt, NULL));
    for (int i = 0; i < 32; ++i) {
        ready = 0;
        CHECK(fletllvm_lib_do(change_life, NULL));
        CHECK(!pthread_join(observer, NULL));
        FrogletMemoryStats stats = {.size = sizeof stats};
        CHECK(!fletllvm_lib_memory_stats(LIB, rt, &stats) && stats.quota_bytes != 1);
    }
    fletllvm_lib_runtime_destroy(LIB, rt);
    closed();
}

#ifdef FROGLET_RT_WORKERS
static _Atomic int go, done, arrived;
static void child(FletLlvmModule *mod, FletLlvmClosure *closure, FrogletValue *args, int32_t count,
        FrogletValue *out, FrogletStatus *status) {
    while (!go) sched_yield();
    if (go == 1) {
        ++arrived;
        while (arrived < 20) sched_yield();
        FletCallback *number = remember(mod);
        mod->globals[0] = owned(mod, number, revoked);
        invoke(number);
    } else {
        CHECK(fletllvm_lib_call(LIB, rt, press, NULL) == FROGLET_LIB_MISUSE);
        fletllvm_lib_runtime_destroy(LIB, rt);
    }
    done = 1;
}
static FletLlvmFuncDesc desc = {.fn = child, .name = "child", .return_type = "Any",
    .rt_def = {"child", "", 0, 0, fletllvm_closure_trampoline, NULL}};
static int32_t spawn(void *view, FletLlvmModule *mod, void *with) {
    FrogletStatus s = FROGLET_OK;
    FrogletValue f = froglet_closure_new(&desc.rt_def, false, &s);
    FrogletValue w = froglet_worker_spawn(f, froglet_null(), 0, 0, froglet_null(), &s);
    CHECK(!s.code);
    if (with) {
        FrogletValue result = fletllvm_crew_join(w, &s);
        CHECK(!s.code);
        froglet_release(&result);
    }
    froglet_release(&w);
    froglet_release(&f);
    return 0;
}
static void *destroy_other(void *old) {
    while (!go) sched_yield();
    fletllvm_lib_runtime_destroy(LIB, old);
    return NULL;
}

static int32_t unused(void *view, FletLlvmModule *mod, void *with) {
    FrogletStatus s = FROGLET_OK;
    for (int i = 0; i < 1000; ++i) {
        FrogletValue q = froglet_channel_new_idle(0, true, &s);
        if (i & 1) froglet_channel_close(q, &s);
        froglet_release(&q);
        CHECK(!s.code);
    }
    return 0;
}
static int32_t refused(void *view, FletLlvmModule *mod, void *with) {
    FrogletStatus s = FROGLET_OK;
    FrogletValue q = froglet_channel_new(1, &s);
    FrogletChannelShared *shared = froglet_as_channel(q, &s);
    FrogletValue args = froglet_list_new(&fletllvm_any_list_def, 2, &s);
    fletllvm_list_append_val(froglet_as_list(args), q, &s);
    FletLlvmFuncDesc entry = desc;
    entry.rt_def.parameter_count = 1;
    FrogletValue f = froglet_closure_new(&entry.rt_def, false, &s);
    CHECK(!s.code && shared->references == 1);
    refuse_start = 1;
    FrogletValue w = froglet_worker_spawn(f, froglet_null(), 0, 0, args, &s);
    refuse_start = 0;
    CHECK(s.code && !strcmp(s.code, "WorkerError") && shared->references == 1);
    CHECK(!froglet_pending_external && !froglet_spawned_count && !fletllvm_crew);
    froglet_release(&w);
    froglet_release(&f);
    froglet_release(&args);
    froglet_release(&q);
    return 0;
}

static void workers(void) {
    int before = calls, old = rejected;
    CHECK(!fletllvm_lib_runtime_create(LIB, &rt, NULL));
    CHECK(!fletllvm_lib_call(LIB, rt, unused, NULL));
    CHECK(!froglet_family.idle_count);
    CHECK(!fletllvm_lib_call(LIB, rt, refused, NULL));
    go = 1;
    for (int i = 0; i < 20; ++i) CHECK(!fletllvm_lib_call(LIB, rt, spawn, NULL));
    fletllvm_lib_runtime_destroy(LIB, rt);
    CHECK(calls == before + 20 && rejected == old + 20);
    closed();
    for (int i = 0; i < 32; ++i) {
        CHECK(!fletllvm_lib_runtime_create(LIB, &rt, NULL));
        void *old = rt;
        done = 0;
        go = i == 0 ? 2 : 0;
        CHECK(!fletllvm_lib_call(LIB, rt, spawn, i == 0 ? &go : NULL));
        pthread_t rival;
        if (i >= 3) CHECK(!pthread_create(&rival, NULL, destroy_other, old));
        go = 2;
        if (i < 3) while (!done) sched_yield();
        if (i == 1) {
            CHECK(!fletllvm_lib_runtime_create(LIB, &rt, NULL) && rt != old);
            fletllvm_lib_runtime_destroy(LIB, rt);
        } else {
            fletllvm_lib_runtime_destroy(LIB, old);
        }
        if (i >= 3) CHECK(!pthread_join(rival, NULL));
        CHECK(done && fletllvm_lib_call(LIB, old, press, NULL) == FROGLET_LIB_MISUSE);
        closed();
    }
}
#endif

int main(int argc, char **argv) {
    if (argc > 1 && !strcmp(argv[1], "last")) {
        last_slot();
        return 0;
    }
#ifndef FROGLET_RT_WORKERS
    if (argc > 1 && !strcmp(argv[1], "shared")) {
        pthread_t thread;
        CHECK(!pthread_create(&thread, NULL, install_shared, NULL));
        CHECK(!pthread_join(thread, NULL));
        CHECK(!atexit(exit_shared));
        return 0;
    }
#endif
    if (argc > 1) {
        signal(SIGABRT, expected_abort);
        CHECK(!fletllvm_lib_runtime_create(LIB, &rt, NULL));
        CHECK(!fletllvm_lib_call(LIB, rt, misuse, argv[1]));
        return 3;
    }
#ifdef FROGLET_RT_WORKERS
    workers();
#endif
    rt = NULL;
    callbacks();
    destructors();
    race();
    return 0;
}
