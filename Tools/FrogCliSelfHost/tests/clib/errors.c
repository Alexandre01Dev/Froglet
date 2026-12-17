/* Status, error code and message of every way a call can end (c-abi.md, "Status and errors"). */
#include "errors.h"

#include <stdio.h>

static void show(errors_runtime *runtime, const char *what, errors_status status) {
    printf("%s: status %d, code '%s', message '%s'\n", what, (int)status, errors_error_code(runtime),
        errors_error_message(runtime));
}

int main(void) {
    errors_runtime *runtime = NULL;
    show(runtime, "create", errors_runtime_create(&runtime));
    int64_t value = 7;
    show(runtime, "divide by zero", errors_divide(runtime, 7, 0, &value));
    printf("the result is cleared before the call: %lld\n", (long long)value);
    show(runtime, "divide", errors_divide(runtime, 7, 2, &value));
    printf("value %lld\n", (long long)value);
    show(runtime, "throw", errors_refuse(runtime, "MINE", 4, &value));
    show(runtime, "Result.Err", errors_parse(runtime, "", 0, &value));
    show(runtime, "Result.Ok", errors_parse(runtime, "four", 4, &value));
    printf("value %lld\n", (long long)value);
    show(runtime, "overflow", errors_grow(runtime, 4000000000LL, &value));
    show(runtime, "a NULL result pointer", errors_divide(runtime, 9, 3, NULL));
    errors_status status = errors_divide(NULL, 1, 1, &value);
    printf("a NULL runtime: status %d, code '%s'\n", (int)status, errors_error_code(NULL));
    errors_runtime_destroy(runtime);
    return 0;
}
