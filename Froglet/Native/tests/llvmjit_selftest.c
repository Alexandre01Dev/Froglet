/* A self-test of froglet-llvmjit.c: compiles a small module with LLVM's ORC JIT, once on the calling thread and once
 * on the worker, and checks the results, the specialised entry's guards and a failure.
 *
 *   clang -O2 -I.. llvmjit_selftest.c ../froglet-llvmjit.c -o llvmjit_selftest   (Linux: add -ldl -lpthread)
 *
 * Exits 0 when every check passes; 77 when LLVM's library is not on the machine (the tier is optional). */
#include "froglet-llvmjit.h"

#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#if defined(_WIN32)
#include <windows.h>
#define sleep_ms(n) Sleep(n)
#else
#include <time.h>
static void sleep_ms(int n) {
    struct timespec t = {n / 1000, (long)(n % 1000) * 1000000L};
    nanosleep(&t, NULL);
}
#endif

/* The shape FletLlvm's function mode writes: checked arithmetic, a status, a self-contained fletllvm_fail. */
static const char *module_text =
    "define internal i64 @\"fl.0.sum\"(i64 %n, i64 %k, ptr %status) {\n"
    "entry:\n"
    "  br label %loop\n"
    "loop:\n"
    "  %i = phi i64 [0, %entry], [%i1, %next]\n"
    "  %s = phi i64 [0, %entry], [%s1, %next]\n"
    "  %done = icmp sge i64 %i, %n\n"
    "  br i1 %done, label %out, label %body\n"
    "body:\n"
    "  %m = srem i64 %i, %k\n"
    "  %p = call {i64, i1} @llvm.sadd.with.overflow.i64(i64 %s, i64 %m)\n"
    "  %s1 = extractvalue {i64, i1} %p, 0\n"
    "  %o = extractvalue {i64, i1} %p, 1\n"
    "  br i1 %o, label %fail, label %next\n"
    "next:\n"
    "  %i1 = add nsw i64 %i, 1\n"
    "  br label %loop\n"
    "out:\n"
    "  ret i64 %s\n"
    "fail:\n"
    "  call void @fletllvm_fail(ptr %status, i32 1)\n"
    "  ret i64 0\n"
    "}\n"
    "define internal void @fletllvm_fail(ptr %status, i32 %kind) {\n"
    "  store ptr inttoptr (i64 1 to ptr), ptr %status\n"
    "  ret void\n"
    "}\n"
    "declare {i64, i1} @llvm.sadd.with.overflow.i64(i64, i64)\n";

static int failures;

static void check(int condition, const char *what) {
    if (!condition) {
        printf("FAIL %s\n", what);
        failures++;
    } else {
        printf("ok   %s\n", what);
    }
}

static char *module_with_entry(const char *entry, uint32_t const_mask, const int64_t *values, uint32_t range_mask,
    const int64_t *low, const int64_t *high) {
    const uint8_t kinds[2] = {FROGLET_LLVM_INT, FROGLET_LLVM_INT};
    char *tail = froglet_llvmjit_entry_text(entry, "@\"fl.0.sum\"", 2, kinds, FROGLET_LLVM_INT, const_mask, values,
        range_mask, low, high);
    size_t a = strlen(module_text), b = strlen(tail);
    char *text = (char *)malloc(a + b + 1);
    memcpy(text, module_text, a);
    memcpy(text + a, tail, b + 1);
    free(tail);
    return text;
}

static volatile int async_done;
static void on_done(FrogletLlvmJob *job) {
    (void)job;
    async_done = 1;
}

int main(int argc, char **argv) {
    setvbuf(stdout, NULL, _IONBF, 0);
    /* `llvmjit_selftest exit`: a job is queued and the program exits at once, while the worker compiles it. */
    if (argc > 1 && strcmp(argv[1], "exit") == 0) {
        static FrogletLlvmJob early;
        int64_t zero[2] = {0, 0};
        early.ir = module_with_entry("early", 0, zero, 0, zero, zero);
        memcpy(early.entry, "early", 6);
        froglet_llvmjit_submit(&early);
        printf("exiting while it compiles\n");
        return 0;
    }
    if (!froglet_llvmjit_available()) {
        char error[256];
        froglet_llvmjit_compile("", 0, "x", error, sizeof error, NULL);
        printf("skip: %s\n", error);
        return 77;
    }
    char error[256] = {0};
    double ms = 0.0;
    int64_t none[2] = {0, 0};
    char *generic = module_with_entry("generic", 0, none, 0, none, none);
    FrogletLlvmEntry f = froglet_llvmjit_compile(generic, strlen(generic), "generic", error, sizeof error, &ms);
    free(generic);
    check(f != NULL, "generic entry compiles");
    if (f == NULL) {
        printf("  %s\n", error);
        return 1;
    }
    printf("     (%.1f ms)\n", ms);
    int64_t ints[2] = {1000, 7}, ri = -1;
    double floats[2] = {0, 0}, rf = 0;
    int64_t expected = 0;
    for (int64_t i = 0; i < 1000; i++)
        expected += i % 7;
    check(f(ints, floats, &ri, &rf) == FROGLET_LLVM_OK && ri == expected, "generic entry computes the sum");

    /* k specialised to 7, n within [0, 2^31). */
    int64_t values[2] = {0, 7}, low[2] = {0, 0}, high[2] = {2147483647, 0};
    char *special = module_with_entry("special", 2u, values, 1u, low, high);
    FrogletLlvmEntry g = froglet_llvmjit_compile(special, strlen(special), "special", error, sizeof error, &ms);
    free(special);
    check(g != NULL, "specialised entry compiles");
    if (g == NULL) {
        printf("  %s\n", error);
        return 1;
    }
    ints[0] = 1000;
    ints[1] = 7;
    ri = -1;
    check(g(ints, floats, &ri, &rf) == FROGLET_LLVM_OK && ri == expected, "specialised entry computes the sum");
    ints[1] = 8;
    check(g(ints, floats, &ri, &rf) == FROGLET_LLVM_MISS, "a different constant misses");
    ints[1] = 7;
    ints[0] = 1LL << 40;
    check(g(ints, floats, &ri, &rf) == FROGLET_LLVM_MISS, "an argument out of range misses");

    /* The same on the worker thread. */
    FrogletLlvmJob job;
    memset(&job, 0, sizeof job);
    job.ir = module_with_entry("async", 0, none, 0, none, none);
    memcpy(job.entry, "async", 6);
    job.done = on_done;
    check(froglet_llvmjit_submit(&job) == 0, "a job is queued");
    for (int waited = 0; !async_done && waited < 20000; waited += 5)
        sleep_ms(5);
    check(async_done && job.result != NULL, "the worker compiles it");
    if (job.result != NULL) {
        ints[0] = 1000;
        ints[1] = 7;
        ri = -1;
        check(job.result(ints, floats, &ri, &rf) == FROGLET_LLVM_OK && ri == expected, "its entry runs");
    } else {
        printf("  %s\n", job.error);
    }
    printf("%s\n", failures == 0 ? "all passed" : "FAILED");
    return failures == 0 ? 0 : 1;
}
