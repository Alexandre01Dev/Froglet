/// @file fm_plat_posix.c
/// @brief POSIX platform layer (Linux, macOS, Android, iOS): pthread, CLOCK_MONOTONIC.
#if !defined(_WIN32)
#ifndef _POSIX_C_SOURCE
#define _POSIX_C_SOURCE 200809L
#endif
#include "fm_internal.h"
#include <errno.h>
#include <stdlib.h>
#include <time.h>

void fm_mutex_lock(fm_mutex *m) { (void)pthread_mutex_lock(m); }
void fm_mutex_unlock(fm_mutex *m) { (void)pthread_mutex_unlock(m); }

uint64_t fm_now_ms(void) {
    struct timespec ts;
    if (clock_gettime(CLOCK_MONOTONIC, &ts) != 0) return 0;
    return (uint64_t)ts.tv_sec * 1000u + (uint64_t)ts.tv_nsec / 1000000u;
}

struct fm_thread {
    pthread_t th;
    pthread_mutex_t mu;
    pthread_cond_t cv;
    int stop;
    fm_thread_fn fn;
    void *arg;
};

static void *fm_thread_main(void *p) {
    fm_thread *t = (fm_thread *)p;
    t->fn(t, t->arg);
    return NULL;
}

fm_thread *fm_thread_start(fm_thread_fn fn, void *arg) {
    fm_thread *t = (fm_thread *)fm_calloc(1, sizeof *t);
    if (!t) return NULL;
    pthread_condattr_t ca;
    pthread_condattr_init(&ca);
#if !defined(__APPLE__)
    pthread_condattr_setclock(&ca, CLOCK_MONOTONIC);
#endif
    pthread_mutex_init(&t->mu, NULL);
    pthread_cond_init(&t->cv, &ca);
    pthread_condattr_destroy(&ca);
    t->fn = fn;
    t->arg = arg;
    if (pthread_create(&t->th, NULL, fm_thread_main, t) != 0) {
        pthread_cond_destroy(&t->cv);
        pthread_mutex_destroy(&t->mu);
        free(t);
        return NULL;
    }
    return t;
}

void fm_thread_stop(fm_thread *t) {
    if (!t) return;
    pthread_mutex_lock(&t->mu);
    t->stop = 1;
    pthread_cond_broadcast(&t->cv);
    pthread_mutex_unlock(&t->mu);
    pthread_join(t->th, NULL);
    pthread_cond_destroy(&t->cv);
    pthread_mutex_destroy(&t->mu);
    free(t);
}

int fm_thread_wait(fm_thread *t, uint32_t ms) {
    pthread_mutex_lock(&t->mu);
    if (!t->stop) {
        struct timespec ts;
#if defined(__APPLE__)
        clock_gettime(CLOCK_REALTIME, &ts);
#else
        clock_gettime(CLOCK_MONOTONIC, &ts);
#endif
        ts.tv_sec += ms / 1000u;
        ts.tv_nsec += (long)(ms % 1000u) * 1000000L;
        if (ts.tv_nsec >= 1000000000L) { ts.tv_sec += 1; ts.tv_nsec -= 1000000000L; }
        while (!t->stop) {
            if (pthread_cond_timedwait(&t->cv, &t->mu, &ts) == ETIMEDOUT) break;
        }
    }
    int s = t->stop;
    pthread_mutex_unlock(&t->mu);
    return s;
}

void *fm_thread_stop_handle(fm_thread *t) { (void)t; return NULL; }
#endif

typedef int fm_plat_posix_not_empty; /* translation unit never empty (ISO C) */
