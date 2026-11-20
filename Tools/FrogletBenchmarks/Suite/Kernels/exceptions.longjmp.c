/* exceptions, runtime-shaped: the nearest C has to a thrown exception — setjmp marks the `try`, longjmp
   unwinds to it from inside the callee, and the error travels in a variable beside the jump buffer. */
#include "froglet-rt.h"
#include <setjmp.h>
#include <string.h>

static jmp_buf *active_handler;
static const char *thrown_code;

static int64_t check(int64_t value, FrogletStatus *status) {
    if (value % 50 == 0) {
        thrown_code = "BAD_VALUE";
        longjmp(*active_handler, 1);
    }
    return froglet_mul_i64(value, 2, status);
}

int64_t hand_written_kernel(int64_t iterations, FrogletStatus *status) {
    volatile int64_t checksum = 0;
    for (int64_t index = 0; index < iterations; index++) {
        jmp_buf handler;
        jmp_buf *outer = active_handler;
        active_handler = &handler;
        if (setjmp(handler) == 0) {
            int64_t value = check(index % 1000, status);
            checksum = froglet_add_i64(checksum, value, status);
        } else if (strcmp(thrown_code, "BAD_VALUE") == 0) {
            checksum = froglet_add_i64(checksum, 9, status);
        }
        active_handler = outer;
        if (froglet_failed(status))
            return 0;
    }
    return checksum;
}
