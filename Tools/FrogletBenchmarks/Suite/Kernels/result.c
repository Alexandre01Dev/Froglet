/* result, idiomatic: a Result is a struct returned by value with an ok flag; `?` is an early return. */
#include "froglet-rt.h"
#include <string.h>

typedef struct ParseResult {
    bool ok;
    int64_t value;
    const char *error;
} ParseResult;

static ParseResult parse(int64_t value, FrogletStatus *status) {
    if (value % 10 == 0)
        return (ParseResult){ false, 0, "multiple of ten" };
    return (ParseResult){ true, froglet_mul_i64(value, 2, status), NULL };
}

static ParseResult combine(int64_t a, int64_t b, FrogletStatus *status) {
    ParseResult left = parse(a, status);
    if (!left.ok)
        return left;
    ParseResult right = parse(b, status);
    if (!right.ok)
        return right;
    return (ParseResult){ true, froglet_add_i64(left.value, right.value, status), NULL };
}

int64_t hand_written_kernel(int64_t iterations, FrogletStatus *status) {
    int64_t checksum = 0;
    for (int64_t index = 0; index < iterations; index++) {
        ParseResult outcome = combine(index % 97, index % 89, status);
        checksum = froglet_add_i64(
            checksum, outcome.ok ? outcome.value : (int64_t)strlen(outcome.error), status);
        if (froglet_failed(status))
            return 0;
    }
    return checksum;
}
