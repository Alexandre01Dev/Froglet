/* Include the native implementation once in each LLVM runtime variant.
 * Until the first successful reservation, subtracting UINTPTR_MAX from
 * a low malloc address wraps to address + 1. This can charge a large
 * allocation as a small one and truncate a later realloc.
 *
 * The shared source has no configuration hook for this predicate. Its
 * definition starts with `const` and its three callers pass `block`.
 * Keep the definition under a private name and route the callers to the
 * checked test below. A different argument must fail to compile instead
 * of silently bypassing the check. Keep these macros local to the include. */
#ifndef FLETLLVM_RELEASE_H
/* Match froglet-rt.c before the standalone unit's first system header. */
#if !defined(_WIN32) && !defined(__APPLE__) && !defined(_POSIX_C_SOURCE) && !defined(_XOPEN_SOURCE)
#define _XOPEN_SOURCE 700
#endif
#define FROGLET_RELEASE_APART 1
#include "fletllvm-release.h"
#endif
static inline _Bool fletllvm_is_small(const void *block);
#define FLETLLVM_RANGE_const fletllvm_original_range(const
#define FLETLLVM_RANGE_block fletllvm_is_small(block
#define froglet_is_small(arg) FLETLLVM_RANGE_##arg)
#include "froglet-rt.c"
#undef froglet_is_small
#undef FLETLLVM_RANGE_block
#undef FLETLLVM_RANGE_const

#ifdef FROGLET_SMALL_BLOCKS
_Static_assert(sizeof fletllvm_original_range(0) == sizeof(_Bool), "Check the native small block predicate");
static inline _Bool fletllvm_is_small(const void *block) {
    /* Load once. The reservation, once published, never moves. */
    uintptr_t base = froglet_small_base;
    return base != UINTPTR_MAX &&
        (uintptr_t)block - base < (uintptr_t)FROGLET_SMALL_SIZES << FROGLET_SMALL_SHIFT;
}
#endif
