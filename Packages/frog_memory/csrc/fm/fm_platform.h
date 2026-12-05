/// @file fm_platform.h
/// @brief Platform layer: statically initialized lock, monotonic clock, watcher thread.
/// Everything that differs between Windows and POSIX goes here (fm_plat_win32.c, fm_plat_posix.c) or in src/os/.
#ifndef FM_PLATFORM_H
#define FM_PLATFORM_H

#include <stdint.h>

#if defined(_WIN32)
#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#include <windows.h>
typedef SRWLOCK fm_mutex;
#define FM_MUTEX_INIT SRWLOCK_INIT
#else
#include <pthread.h>
typedef pthread_mutex_t fm_mutex;
#define FM_MUTEX_INIT PTHREAD_MUTEX_INITIALIZER
#endif

void fm_mutex_lock(fm_mutex *m);
void fm_mutex_unlock(fm_mutex *m);

/// Monotonic clock in milliseconds.
uint64_t fm_now_ms(void);

/// Watcher thread with prompt stop: `fm_waiter` waits up to `ms` or until the stop signal.
typedef struct fm_thread fm_thread;
typedef void (*fm_thread_fn)(fm_thread *self, void *arg);
/// Starts a thread; returns NULL on failure.
fm_thread *fm_thread_start(fm_thread_fn fn, void *arg);
/// Requests the stop, wakes the thread, waits for it to finish and frees it.
void fm_thread_stop(fm_thread *t);
/// Inside the thread: waits `ms` or for the stop; returns 1 if the stop is requested.
int fm_thread_wait(fm_thread *t, uint32_t ms);
/// Inside the thread: Windows event handle of the stop (NULL elsewhere), for WaitForMultipleObjects.
void *fm_thread_stop_handle(fm_thread *t);

#endif
