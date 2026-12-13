/*
 * Froglet's optional LLVM tier (Docs/froglet/hybrid.md, "The LLVM tier"): compiles LLVM IR text with LLVM's ORC
 * LLJIT on a background thread, so a hybrid program can swap a hot function for code LLVM optimised with what the
 * run showed (constant arguments, argument ranges), while the program keeps running on its C or copy-and-patch code.
 *
 * LLVM is not linked in: its C API is loaded at run time (LLVM-C.dll on Windows, libLLVM.so elsewhere), the first
 * time a job is submitted, on the worker thread. A program without LLVM on the machine runs exactly as without the
 * tier. FROGLET_LLVM_LIBRARY names the library to load when it is not found by itself.
 */
#ifndef FROGLET_LLVMJIT_H
#define FROGLET_LLVMJIT_H

#include <stddef.h>
#include <stdint.h>

/* What a compiled entry returns. */
enum { FROGLET_LLVM_OK = 0, FROGLET_LLVM_FAILED = 1, FROGLET_LLVM_MISS = 2 };

/*
 * A compiled entry: the arguments by position in `ints` (Int, Bool as 0/1) or `floats` (Float), the result into
 * `result_int` (Int, Bool) or `result_float`. FROGLET_LLVM_FAILED when the code failed (an overflow, a division by
 * zero; it has no other effect, so the caller runs the C, which reports it), FROGLET_LLVM_MISS when an argument is
 * outside what the code was specialised on.
 */
typedef int32_t (*FrogletLlvmEntry)(const int64_t *ints, const double *floats, int64_t *result_int,
    double *result_float);

typedef struct FrogletLlvmJob {
    char *ir;                  /* the whole module, malloc'd; the worker frees it */
    char entry[64];            /* the symbol of the entry in it */
    void (*done)(struct FrogletLlvmJob *job); /* called on the worker thread once result or error is set */
    void *context;
    FrogletLlvmEntry result;   /* NULL when it did not compile */
    double compile_ms;
    char error[256];
    struct FrogletLlvmJob *next;
} FrogletLlvmJob;

/* Queues a job for the worker thread (started on the first job). The first call loads LLVM and compiles a small
 * module on the calling thread (a few tens of milliseconds), so that exit never races LLVM's own start. 0, or -1 when
 * LLVM is missing or no thread could be started. */
int froglet_llvmjit_submit(FrogletLlvmJob *job);

/* Compiles on the calling thread (tests, tools); loads LLVM first when needed. NULL and `error` on failure. */
FrogletLlvmEntry froglet_llvmjit_compile(const char *ir, size_t length, const char *entry, char *error,
    size_t error_size, double *compile_ms);

/* 1 when LLVM's library is (or could now be) loaded; loads it on the calling thread. */
int froglet_llvmjit_available(void);

/* The kinds, as froglet-hybrid.h has them. */
enum { FROGLET_LLVM_BOOL = 1, FROGLET_LLVM_INT = 2, FROGLET_LLVM_FLOAT = 3, FROGLET_LLVM_VOID = 4 };

/*
 * Writes the entry that calls `root` (a function of FletLlvm's IR: its arguments, then a FrogletStatus *) from the
 * packed arguments. Parameters in `const_mask` are checked equal to `const_values` and passed as constants; Int
 * parameters in `range_mask` are checked within [range_low, range_high] (LLVM then knows the range: overflow checks
 * it can prove away go). Returns a malloc'd string, or NULL.
 */
char *froglet_llvmjit_entry_text(const char *entry, const char *root, int param_count, const uint8_t *kinds,
    int return_kind, uint32_t const_mask, const int64_t *const_values, uint32_t range_mask, const int64_t *range_low,
    const int64_t *range_high);

#endif
