/*
 * Froglet's hybrid mode (Docs/froglet/hybrid.md): a native program (`frog build --native --hybrid`) that carries the
 * copy-and-patch JIT of FletVm (Tools/FletVm/Host/native/fletvm_jit.c) and the JIT program of its own functions, and
 * swaps a hot function for JIT code specialised on what the run showed, only while that code is measured faster than
 * the C. The C version always stays: a JIT call that fails (an overflow, a guard that no longer holds) runs the C.
 *
 * The C backend hooks only the functions the JIT can take and that have a loop. Each hooked function `F` becomes:
 *
 *     static R F__native(params, FrogletStatus *status) { the C the backend emits }
 *     static void F__thunk(const int64_t *i, const double *f, int64_t *ri, double *rf, FrogletStatus *status);
 *     static R F(params, FrogletStatus *status) {
 *         if (FROGLET_HYBRID_UNLIKELY(--froglet_hybrid_state[k] < 0))
 *             { pack; froglet_hybrid_call(&froglet_hybrid_module, k, i, f, &ri, &rf, F__thunk, status); return ri or rf; }
 *         return F__native(params, status);
 *     }
 *
 * `froglet_hybrid_state[k]` is the whole cost of a function the runtime left native: one decrement and one branch on
 * entry. It starts at 0, so the first call reaches the runtime; the runtime sets it to INT32_MAX once it keeps the C
 * (the counter then also counts the calls, for the profile) or back to 0 after every call while JIT code serves it.
 */
#ifndef FROGLET_HYBRID_H
#define FROGLET_HYBRID_H

#include <stdint.h>

#if defined(__GNUC__) || defined(__clang__)
#define FROGLET_HYBRID_UNLIKELY(x) __builtin_expect(!!(x), 0)
#else
#define FROGLET_HYBRID_UNLIKELY(x) (x)
#endif

#define FROGLET_HYBRID_VERSION 2
#define FROGLET_HYBRID_MAX_PARAMS 16

/* Kinds, as FletVm's TierFlow has them. */
enum { FROGLET_HYBRID_BOOL = 1, FROGLET_HYBRID_INT = 2, FROGLET_HYBRID_FLOAT = 3, FROGLET_HYBRID_VOID = 4 };

struct FrogletStatus;

/* Calls the C version: parameters by position in `ints` (Int, Bool) or `floats` (Float), result into one of the two. */
typedef void (*FrogletHybridThunk)(const int64_t *ints, const double *floats, int64_t *result_int, double *result_float,
    struct FrogletStatus *status);

/* One hooked function, as the C backend describes it. */
typedef struct FrogletHybridFunction {
    const char *name;    /* the Froglet name */
    const char *symbol;  /* the C name of its body (F__native), for the profile */
    int32_t jit_id;      /* its id in the JIT program (the bytecode function id) */
    int32_t param_count;
    uint8_t param_kinds[FROGLET_HYBRID_MAX_PARAMS];
    int32_t return_kind;
} FrogletHybridFunction;

/* What the C backend emits once per program. */
typedef struct FrogletHybridModule {
    int32_t version;
    int32_t function_count;
    const FrogletHybridFunction *functions;
    int32_t *state;
    const int64_t *program; /* the JIT program (Tools/FletVm/Host/HybridExport.flet) */
    int64_t program_length;
    const double *floats;
    int64_t float_count;
    int32_t record_width;
    void *runtime; /* the runtime's own data, made on registration */
    /* Per hooked function, FletLlvm's IR of it (Tools/FletLlvm, function mode) or NULL: what the optional LLVM tier
     * compiles (FROGLET_HYBRID_LLVM, built in with -DFROGLET_HYBRID_LLVM_TIER). NULL when the build has no LLVM IR. */
    const char *const *llvm_ir;
} FrogletHybridModule;

/* Called by the program's constructor. */
void froglet_hybrid_register(FrogletHybridModule *module);

/* A hooked function's slow path: runs it (JIT code or the C) and leaves its result in result_int or result_float. */
void froglet_hybrid_call(FrogletHybridModule *module, int32_t index, const int64_t *ints, const double *floats,
    int64_t *result_int, double *result_float, FrogletHybridThunk native, struct FrogletStatus *status);

/* ----- The hot-swap API: plugins, mods and hot reload in a shipped program ----- */

/* An implementation put in place of a function; nonzero means "not handled", and the C version runs instead. */
typedef int (*FrogletHybridImpl)(void *context, const int64_t *ints, const double *floats, int64_t *result_int,
    double *result_float);

/* 0 when `name` names a hooked function, which `impl` serves from its next call; -1 otherwise. */
int froglet_hybrid_swap(const char *name, FrogletHybridImpl impl, void *context);
/* Gives function `name` back to the runtime's own choice (its C, or JIT code once measured faster again). */
int froglet_hybrid_restore(const char *name);
/*
 * Hot reload: a new JIT program (HybridExport.flet's, from the changed source) replaces the embedded one; its
 * functions with the same name and signature run from it as of their next call, without a trial (the new code is
 * the truth, not a faster copy). Returns how many functions it took, or -1 when the program does not compile.
 */
int froglet_hybrid_reload(const int64_t *program, int64_t length, const double *floats, int64_t float_count,
    int32_t record_width);

/* What the runtime does: FROGLET_HYBRID=on (the default), off (the C only), jit (JIT code wherever it compiles, no
 * trial: for parity tests). The LLVM tier has its own switch, FROGLET_HYBRID_LLVM (Docs/froglet/hybrid.md). */
enum { FROGLET_HYBRID_MODE_OFF = 0, FROGLET_HYBRID_MODE_ON = 1, FROGLET_HYBRID_MODE_JIT = 2 };
void froglet_hybrid_configure(int mode);
int froglet_hybrid_mode(void);

/* Writes the profile (calls, decision, times, constant arguments) to `path`; FROGLET_HYBRID_PROFILE does it at exit. */
int froglet_hybrid_write_profile(const char *path);

#endif
