/* A library whose top-level code fails (c-abi.md, "The runtime": the contract of sqlite3_open). */
#include "failing.h"

#include <stdio.h>

int main(void) {
    failing_runtime *runtime = NULL;
    failing_status status = failing_runtime_create(&runtime);
    printf("create: status %d, set: %s, code '%s', message '%s'\n", (int)status, runtime != NULL ? "yes" : "no",
        failing_error_code(runtime), failing_error_message(runtime));
    int64_t value = 0;
    status = failing_answer(runtime, &value);
    printf("a call: status %d\n", (int)status);
    failing_runtime_destroy(runtime);
    status = failing_runtime_create(&runtime);
    printf("again: status %d, code '%s'\n", (int)status, failing_error_code(runtime));
    failing_runtime_destroy(runtime);
    return 0;
}
