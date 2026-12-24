/* Four lives of the library: each says what the one before it said. */
#include "lives.h"

#include <stdio.h>
#include <string.h>

static int released;

static int32_t times(void *context, const char *arguments, size_t length, lives_string *result) {
    int64_t x = 0;
    if (length == sizeof x)
        memcpy(&x, arguments, sizeof x);
    x *= *(const int64_t *)context;
    return lives_string_set(result, (const char *)&x, sizeof x);
}

static void let_go(void *context) {
    (void)context;
    released++;
}

static void say(const char *what, lives_runtime *runtime, int status, int64_t result) {
    printf("  %s: %d %lld %s %s\n", what, status, status == 0 ? (long long)result : 0, status == 0 ? "" : lives_error_code(runtime),
        status == 0 ? "" : lives_error_message(runtime));
}

int main(void) {
    int64_t by = 10;
    for (int life = 0; life < 4; life++) {
        lives_runtime *runtime = NULL;
        int64_t result = 0;
        int status = (int)lives_runtime_create(&runtime);
        printf("life %d: %d\n", life, status);
        for (int64_t which = 0; which < 4; which++) {
            status = (int)lives_fail(runtime, which, &result);
            say("fail", runtime, status, result);
        }
        status = (int)lives_caught(runtime, 0, &result);
        say("caught", runtime, status, result);
        status = (int)lives_leave(runtime, 1, &result);
        say("leave", runtime, status, result);
        status = (int)lives_hear(runtime, &(lives_function){ .call = times, .context = &by, .release = let_go }, &result);
        say("hear", runtime, status, result);
        status = (int)lives_fail(runtime, life % 2, &result);
        say("fail", runtime, status, result);
        lives_runtime_destroy(runtime);
        printf("  released: %d\n", released);
    }
    return 0;
}
