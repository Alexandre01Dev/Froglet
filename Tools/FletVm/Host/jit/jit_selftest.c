/*
 * A self-test of Host/native/fletvm_jit.c without FletVm: hand-written records of a few functions (what JitTier.flet
 * sends), compiled and called, checked against plain C.
 *
 *   clang -O2 Tools/FletVm/Host/jit/jit_selftest.c -o jit_selftest && ./jit_selftest
 */
#include <stdio.h>
#include "../native/fletvm_jit.c"

static int64_t program[8192];
static int length;
static int count_at;
static int failures;

static void word(int64_t value) {
    program[length++] = value;
}

/* Starts function `id`: its parameter kinds, its return kind, its local count; records follow. */
static void function(int id, int params, const int *kinds, int result, int locals) {
    word(id);
    word(params);
    for (int k = 0; k < params; k++)
        word(kinds[k]);
    word(result);
    word(locals);
    count_at = length;
    word(0);
}

/* A record: ip, op, a, b, depth, top, left, extra, flags (1: a jump target), stack classes. */
static void rec(int ip, int op, int64_t a, int64_t b, int depth, int top, int left, int64_t extra, int flags) {
    word(ip);
    word(op);
    word(a);
    word(b);
    word(depth);
    word(top);
    word(left);
    word(extra);
    word(flags);
    word(0); /* stack classes */
    word(0); /* list slots */
    program[count_at]++;
}

static double float_pool[16];
static int float_pool_count;

/* A Float constant: its index in the floats the compiler gets. */
static int64_t float_bits(double value) {
    float_pool[float_pool_count] = value;
    return float_pool_count++;
}

static void check_int(const char *name, int64_t status, int64_t got, int64_t want) {
    if (status != 0 || got != want) {
        printf("FAIL %s: status %lld, got %lld, want %lld\n", name, (long long)status, (long long)got, (long long)want);
        failures++;
    } else {
        printf("ok   %s = %lld\n", name, (long long)got);
    }
}

static void check_status(const char *name, int64_t status, int64_t want) {
    if (status != want) {
        printf("FAIL %s: status %lld, want %lld\n", name, (long long)status, (long long)want);
        failures++;
    } else {
        printf("ok   %s: status %lld\n", name, (long long)status);
    }
}

static int64_t kernel(int64_t iterations) {
    int64_t checksum = 0;
    for (int64_t index = 0; (double)index < (double)iterations; index++)
        checksum += (index % 97) * 3;
    return checksum;
}

static int64_t fib(int64_t n) {
    return n < 2 ? n : fib(n - 1) + fib(n - 2);
}

static double floats_kernel(double x, int64_t n) {
    double s = 0.0;
    for (int64_t i = 0; (double)i < (double)n; i++)
        s = s + x * 0.5 - (double)i / 3.0;
    return s;
}

static int64_t now_micros(void) {
    return micros_now();
}

static void check_object_lists(void) {
    int64_t source = jit_list_new_owned(1, 2, 0, 0, 0);
    int64_t first = jit_list_new(1, 1, 0, 0, 0);
    int64_t last = jit_list_new(1, 1, 0, 0, 0);
    JitList *list = (JitList *)(intptr_t)source;
    list->data[0] = first;
    list->data[1] = last;
    list->length = 2;
    jit_list_store_owned(source, 0, first, 0, 0);
    check_status("self-assignment keeps the sole reference", ((JitList *)(intptr_t)first)->refs, 1);
    check_status("zero slice step bails", jit_list_slice_owned(source, 0, 0, 0, 3), 0);
    int64_t forward = jit_list_slice_owned(source, 0, 0, INT64_MAX, 3);
    int64_t reverse = jit_list_slice_owned(source, 0, 0, INT64_MIN, 3);
    check_status("maximum step selects first", ((JitList *)(intptr_t)forward)->data[0] == first, 1);
    check_status("minimum step selects last", ((JitList *)(intptr_t)reverse)->data[0] == last, 1);
    jit_list_store_owned(source, 1, first, 0, 0);
    check_status("duplicate references", ((JitList *)(intptr_t)first)->refs, 3);
    jit_list_clear_owned(source, 0, 0, 0, 0);
    check_status("store and clear invalidate iteration", list->version, 3);
    check_status("first kept by its slice", ((JitList *)(intptr_t)first)->refs, 1);
    check_status("last kept by its slice", ((JitList *)(intptr_t)last)->refs, 1);
    jit_list_free(source, 0, 0, 0, 0);
    jit_list_free(forward, 0, 0, 0, 0);
    jit_list_free(reverse, 0, 0, 0, 0);
    check_status("object list ownership balanced", jit_lists == NULL, 1);
}

int main(void) {
    check_object_lists();
    static const int II[] = {2, 2}, I[] = {2}, FI[] = {3, 2};
    word(1);
    word(4); /* functions */
    word(8); /* ids */

    /* id 0: add(a: Int, b: Int): Int { return a + b; } */
    function(0, 2, II, 2, 2);
    rec(0, 3, 0, 0, 0, 0, 0, 2, 0);
    rec(1, 3, 1, 0, 1, 2, 0, 2, 0);
    rec(2, 17, 0, 0, 2, 2, 2, 0, 0);
    rec(3, 56, 0, 0, 1, 2, 0, 0, 0);

    /* id 1: kernel(iterations: Int): Int, the suite's integer kernel. */
    function(1, 1, I, 2, 3);
    rec(10, 0, 2, 0, 0, 0, 0, 0, 0);
    rec(11, 4, 1, 0, 1, 2, 0, 0, 0);
    rec(12, 0, 2, 0, 0, 0, 0, 0, 0);
    rec(13, 4, 2, 0, 1, 2, 0, 0, 0);
    rec(14, 3, 2, 0, 0, 0, 0, 2, 1);
    rec(15, 3, 0, 0, 1, 2, 0, 2, 0);
    rec(16, 26, 0, 0, 2, 2, 2, 0, 0);
    rec(17, 32, 31, 0, 1, 1, 0, 0, 0);
    rec(18, 3, 1, 0, 0, 0, 0, 2, 0);
    rec(19, 3, 2, 0, 1, 2, 0, 2, 0);
    rec(20, 0, 2, 0, 2, 2, 2, 97, 0);
    rec(21, 21, 0, 0, 3, 2, 2, 0, 0);
    rec(22, 0, 2, 0, 2, 2, 2, 3, 0);
    rec(23, 19, 0, 0, 3, 2, 2, 0, 0);
    rec(24, 17, 0, 0, 2, 2, 2, 0, 0);
    rec(25, 4, 1, 0, 1, 2, 0, 0, 0);
    rec(26, 3, 2, 0, 0, 0, 0, 2, 0);
    rec(27, 0, 2, 0, 1, 2, 0, 1, 0);
    rec(28, 17, 0, 0, 2, 2, 2, 0, 0);
    rec(29, 4, 2, 0, 1, 2, 0, 0, 0);
    rec(30, 31, 14, 0, 0, 0, 0, 0, 0);
    rec(31, 3, 1, 0, 0, 0, 0, 2, 1);
    rec(32, 56, 0, 0, 1, 2, 0, 0, 0);

    /* id 2: fib(n: Int): Int { if (n < 2) { return n; } return fib(n - 1) + fib(n - 2); } */
    function(2, 1, I, 2, 1);
    rec(40, 3, 0, 0, 0, 0, 0, 2, 0);
    rec(41, 0, 2, 0, 1, 2, 0, 2, 0);
    rec(42, 26, 0, 0, 2, 2, 2, 0, 0);
    rec(43, 32, 46, 0, 1, 1, 0, 0, 0);
    rec(44, 3, 0, 0, 0, 0, 0, 2, 0);
    rec(45, 56, 0, 0, 1, 2, 0, 0, 0);
    rec(46, 3, 0, 0, 0, 0, 0, 2, 1);
    rec(47, 0, 2, 0, 1, 2, 0, 1, 0);
    rec(48, 18, 0, 0, 2, 2, 2, 0, 0);
    rec(49, 33, 2, 1, 1, 2, 0, 0, 0);
    rec(50, 3, 0, 0, 1, 2, 0, 2, 0);
    rec(51, 0, 2, 0, 2, 2, 2, 2, 0);
    rec(52, 18, 0, 0, 3, 2, 2, 0, 0);
    rec(53, 33, 2, 1, 2, 2, 2, 0, 0);
    rec(54, 17, 0, 0, 2, 2, 2, 0, 0);
    rec(55, 56, 0, 0, 1, 2, 0, 0, 0);

    /* id 5: f(x: Float, n: Int): Float { var s = 0.0; var i = 0; while (i < n) { s = s + x * 0.5 - i / 3.0; i += 1; }
     * return s; } */
    function(5, 2, FI, 3, 4);
    rec(60, 0, 3, 0, 0, 0, 0, float_bits(0.0), 0);
    rec(61, 4, 2, 0, 1, 3, 0, 0, 0);
    rec(62, 0, 2, 0, 0, 0, 0, 0, 0);
    rec(63, 4, 3, 0, 1, 2, 0, 0, 0);
    rec(64, 3, 3, 0, 0, 0, 0, 2, 1);
    rec(65, 3, 1, 0, 1, 2, 0, 2, 0);
    rec(66, 26, 0, 0, 2, 2, 2, 0, 0);
    rec(67, 32, 83, 0, 1, 1, 0, 0, 0);
    rec(68, 3, 2, 0, 0, 0, 0, 3, 0);
    rec(69, 3, 0, 0, 1, 3, 0, 3, 0);
    rec(70, 0, 3, 0, 2, 3, 3, float_bits(0.5), 0);
    rec(71, 19, 0, 0, 3, 3, 3, 0, 0);
    rec(72, 17, 0, 0, 2, 3, 3, 0, 0);
    rec(73, 3, 3, 0, 1, 3, 0, 2, 0);
    rec(74, 0, 3, 0, 2, 2, 3, float_bits(3.0), 0);
    rec(75, 20, 0, 0, 3, 3, 2, 0, 0);
    rec(76, 18, 0, 0, 2, 3, 3, 0, 0);
    rec(77, 4, 2, 0, 1, 3, 0, 0, 0);
    rec(78, 3, 3, 0, 0, 0, 0, 2, 0);
    rec(79, 0, 2, 0, 1, 2, 0, 1, 0);
    rec(80, 17, 0, 0, 2, 2, 2, 0, 0);
    rec(81, 4, 3, 0, 1, 2, 0, 0, 0);
    rec(82, 31, 64, 0, 0, 0, 0, 0, 0);
    rec(83, 3, 2, 0, 0, 0, 0, 3, 1);
    rec(84, 56, 0, 0, 1, 3, 0, 0, 0);

    int64_t started = now_micros();
    void *unit = fletvm_jit_compile(program, length, float_pool, float_pool_count);
    int64_t took = now_micros() - started;
    if (unit == NULL) {
        printf("FAIL compile\n");
        return 1;
    }
    printf("compiled %lld functions (%lld refused) into %lld bytes in %lld us (inside: %lld us)\n",
        (long long)fletvm_jit_stat(unit, 2), (long long)fletvm_jit_stat(unit, 3), (long long)fletvm_jit_stat(unit, 0),
        (long long)took, (long long)fletvm_jit_stat(unit, 1));

    int64_t ints[16];
    double floats[16];
    ints[0] = 40;
    ints[1] = 2;
    int64_t status = fletvm_jit_call(unit, 0, ints, floats);
    check_int("add(40, 2)", status, ints[0], 42);
    ints[0] = INT64_MAX;
    ints[1] = 1;
    check_status("add(max, 1) bails", fletvm_jit_call(unit, 0, ints, floats), 1);
    ints[0] = 1000000;
    started = now_micros();
    status = fletvm_jit_call(unit, 1, ints, floats);
    int64_t jit_time = now_micros() - started;
    check_int("kernel(1000000)", status, ints[0], kernel(1000000));
    started = now_micros();
    volatile int64_t want = kernel(1000000);
    printf("     kernel: JIT %lld us, clang -O2 %lld us\n", (long long)jit_time, (long long)(now_micros() - started));
    (void)want;
    ints[0] = 27;
    started = now_micros();
    status = fletvm_jit_call(unit, 2, ints, floats);
    jit_time = now_micros() - started;
    check_int("fib(27)", status, ints[0], fib(27));
    started = now_micros();
    want = fib(27);
    printf("     fib: JIT %lld us, clang -O2 %lld us\n", (long long)jit_time, (long long)(now_micros() - started));
    ints[0] = 100000;
    check_status("fib(100000) runs out of shadow stack and bails", fletvm_jit_call(unit, 2, ints, floats), 1);
    floats[0] = 1.25;
    ints[1] = 1000;
    status = fletvm_jit_call(unit, 5, ints, floats);
    if (status != 0 || floats[0] != floats_kernel(1.25, 1000)) {
        printf("FAIL floats: status %lld, got %.17g, want %.17g\n", (long long)status, floats[0],
            floats_kernel(1.25, 1000));
        failures++;
    } else {
        printf("ok   floats(1.25, 1000) = %.17g\n", floats[0]);
    }
    fletvm_jit_free(unit);
    started = now_micros();
    for (int k = 0; k < 200; k++)
        fletvm_jit_free(fletvm_jit_compile(program, length, float_pool, float_pool_count));
    printf("     compile: %.1f us per unit of 4 functions (200 runs)\n", (now_micros() - started) / 200.0);
    printf(failures ? "%d FAILED\n" : "all passed\n", failures);
    return failures != 0;
}
