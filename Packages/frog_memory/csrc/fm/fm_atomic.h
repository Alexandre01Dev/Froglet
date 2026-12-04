/// @file fm_atomic.h
/// @brief Portable 64- and 32-bit atomics: `__atomic` builtins (GCC, Clang, MinGW) or `Interlocked*` (MSVC).
/// `<stdatomic.h>` is not used: MSVC only offers it with `/experimental:c11atomics`.
#ifndef FM_ATOMIC_H
#define FM_ATOMIC_H

#include <stdint.h>

#if defined(_MSC_VER) && !defined(__clang__)
#include <intrin.h>
#include <windows.h>
static __forceinline int64_t fm_ld64(const volatile int64_t *p) { return (int64_t)_InterlockedOr64((volatile __int64 *)p, 0); }
static __forceinline int64_t fm_ld64_relaxed(const volatile int64_t *p) { return *(const volatile __int64 *)p; }
static __forceinline void fm_st64(volatile int64_t *p, int64_t v) { _InterlockedExchange64((volatile __int64 *)p, v); }
static __forceinline int64_t fm_add64(volatile int64_t *p, int64_t v) { return (int64_t)_InterlockedExchangeAdd64((volatile __int64 *)p, v); }
static __forceinline int fm_cas64(volatile int64_t *p, int64_t *expected, int64_t desired) {
    int64_t old = (int64_t)_InterlockedCompareExchange64((volatile __int64 *)p, desired, *expected);
    if (old == *expected) return 1;
    *expected = old;
    return 0;
}
static __forceinline uint32_t fm_ld32(const volatile uint32_t *p) { return (uint32_t)_InterlockedOr((volatile long *)p, 0); }
static __forceinline void fm_st32(volatile uint32_t *p, uint32_t v) { _InterlockedExchange((volatile long *)p, (long)v); }
static __forceinline uint32_t fm_xchg32(volatile uint32_t *p, uint32_t v) { return (uint32_t)_InterlockedExchange((volatile long *)p, (long)v); }
static __forceinline int fm_cas32(volatile uint32_t *p, uint32_t expected, uint32_t desired) {
    return (uint32_t)_InterlockedCompareExchange((volatile long *)p, (long)desired, (long)expected) == expected;
}
static __forceinline void *fm_ldptr(void *const volatile *p) { return _InterlockedCompareExchangePointer((void *volatile *)p, NULL, NULL); }
static __forceinline void fm_stptr(void *volatile *p, void *v) { _InterlockedExchangePointer(p, v); }
#else
#define fm_ld64(p) __atomic_load_n((p), __ATOMIC_ACQUIRE)
#define fm_ld64_relaxed(p) __atomic_load_n((p), __ATOMIC_RELAXED)
#define fm_st64(p, v) __atomic_store_n((p), (v), __ATOMIC_RELEASE)
#define fm_add64(p, v) __atomic_fetch_add((p), (v), __ATOMIC_RELAXED)
#define fm_cas64(p, e, d) __atomic_compare_exchange_n((p), (e), (d), 0, __ATOMIC_RELAXED, __ATOMIC_RELAXED)
#define fm_ld32(p) __atomic_load_n((p), __ATOMIC_ACQUIRE)
#define fm_st32(p, v) __atomic_store_n((p), (v), __ATOMIC_RELEASE)
#define fm_xchg32(p, v) __atomic_exchange_n((p), (v), __ATOMIC_ACQ_REL)
static inline int fm_cas32(uint32_t *p, uint32_t expected, uint32_t desired) {
    return __atomic_compare_exchange_n(p, &expected, desired, 0, __ATOMIC_ACQ_REL, __ATOMIC_ACQUIRE);
}
#define fm_ldptr(p) __atomic_load_n((p), __ATOMIC_ACQUIRE)
#define fm_stptr(p, v) __atomic_store_n((p), (v), __ATOMIC_RELEASE)
#endif

#endif
