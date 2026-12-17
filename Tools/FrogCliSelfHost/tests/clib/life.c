/* The runtime created and destroyed twice in one process; a second runtime while one lives; a handle that outlives
 * its runtime (c-abi.md, "The runtime" and "Handles"). */
#include "life.h"

#include <stdio.h>

int main(void) {
    for (int round = 1; round <= 2; round++) {
        life_runtime *runtime = NULL;
        printf("round %d: create status %d\n", round, (int)life_runtime_create(&runtime));
        int64_t value = 0;
        life_bump(runtime, &value);
        life_bump(runtime, &value);
        printf("round %d: bump twice: %lld\n", round, (long long)value);
        life_runtime *second = NULL;
        life_status status = life_runtime_create(&second);
        printf("round %d: a second runtime: status %d, code '%s', set: %s\n", round, (int)status,
            life_error_code(second), second != NULL ? "yes" : "no");
        life_runtime_destroy(second);
        life_Counter *counter = NULL;
        printf("round %d: Counter_new: status %d\n", round, (int)life_Counter_new(runtime, &counter));
        life_Counter_add(runtime, counter, &value);
        life_Counter_add(runtime, counter, &value);
        printf("round %d: count %lld\n", round, (long long)value);
        life_runtime_destroy(runtime);
        life_runtime *third = NULL;
        life_runtime_create(&third);
        status = life_Counter_add(third, counter, &value);
        printf("round %d: a handle of a destroyed runtime: status %d, code '%s'\n", round, (int)status, life_error_code(third));
        life_Counter_release(counter);
        life_runtime_destroy(third);
    }
    printf("abi version %d\n", (int)life_abi_version());
    return 0;
}
