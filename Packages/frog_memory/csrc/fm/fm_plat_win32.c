/// @file fm_plat_win32.c
/// @brief Windows platform layer: SRWLOCK, GetTickCount64, thread and stop event.
#if defined(_WIN32)
#include "fm_internal.h"
#include <process.h>
#include <stdlib.h>

void fm_mutex_lock(fm_mutex *m) { AcquireSRWLockExclusive(m); }
void fm_mutex_unlock(fm_mutex *m) { ReleaseSRWLockExclusive(m); }

uint64_t fm_now_ms(void) { return (uint64_t)GetTickCount64(); }

struct fm_thread {
    HANDLE th;
    HANDLE stop_ev;
    fm_thread_fn fn;
    void *arg;
};

static unsigned __stdcall fm_thread_main(void *p) {
    fm_thread *t = (fm_thread *)p;
    t->fn(t, t->arg);
    return 0;
}

fm_thread *fm_thread_start(fm_thread_fn fn, void *arg) {
    fm_thread *t = (fm_thread *)fm_calloc(1, sizeof *t);
    if (!t) return NULL;
    t->stop_ev = CreateEventW(NULL, TRUE, FALSE, NULL);
    if (!t->stop_ev) { free(t); return NULL; }
    t->fn = fn;
    t->arg = arg;
    t->th = (HANDLE)_beginthreadex(NULL, 0, fm_thread_main, t, 0, NULL);
    if (!t->th) { CloseHandle(t->stop_ev); free(t); return NULL; }
    return t;
}

void fm_thread_stop(fm_thread *t) {
    if (!t) return;
    SetEvent(t->stop_ev);
    WaitForSingleObject(t->th, INFINITE);
    CloseHandle(t->th);
    CloseHandle(t->stop_ev);
    free(t);
}

int fm_thread_wait(fm_thread *t, uint32_t ms) {
    return WaitForSingleObject(t->stop_ev, ms) == WAIT_OBJECT_0;
}

void *fm_thread_stop_handle(fm_thread *t) { return t->stop_ev; }
#endif

typedef int fm_plat_win32_not_empty; /* translation unit never empty (ISO C) */
