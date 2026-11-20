/* closures, runtime-shaped: a closure is a function pointer and an environment, and every captured variable
   lives in a heap cell — one for `total`, and a fresh one per iteration for `bias`, as Froglet allocates. */
#include "froglet-rt.h"

/* Reached through volatile pointers so the optimiser cannot prove a cell dead and delete the allocation:
   this variant exists to measure heap environments, and one the compiler removed would measure nothing. */
static void *(*volatile heap_allocate)(size_t) = malloc;
static void (*volatile heap_free)(void *) = free;

typedef struct Closure {
    int64_t (*call)(void *environment, int64_t argument, FrogletStatus *status);
    void *environment;
} Closure;

static int64_t apply(Closure f, int64_t value, FrogletStatus *status) {
    return f.call(f.environment, value, status);
}

static int64_t accumulate_body(void *environment, int64_t amount, FrogletStatus *status) {
    int64_t *total = (int64_t *)environment;
    *total = froglet_add_i64(*total, amount, status);
    return *total;
}

static int64_t triple_body(void *environment, int64_t x, FrogletStatus *status) {
    (void)environment;
    return froglet_mul_i64(x, 3, status);
}

static int64_t shift_body(void *environment, int64_t x, FrogletStatus *status) {
    return froglet_add_i64(x, *(const int64_t *)environment, status);
}

int64_t hand_written_kernel(int64_t iterations, FrogletStatus *status) {
    int64_t *total = (int64_t *)heap_allocate(sizeof(int64_t));
    *total = 0;
    Closure accumulate = { accumulate_body, total };
    Closure triple = { triple_body, NULL };
    for (int64_t index = 0; index < iterations; index++) {
        int64_t *bias = (int64_t *)heap_allocate(sizeof(int64_t));
        *bias = index % 5;
        Closure shift = { shift_body, bias };
        apply(accumulate, apply(shift, apply(triple, index % 97, status), status), status);
        heap_free(bias);
        if (froglet_failed(status)) {
            heap_free(total);
            return 0;
        }
    }
    int64_t result = *total;
    heap_free(total);
    return result;
}
