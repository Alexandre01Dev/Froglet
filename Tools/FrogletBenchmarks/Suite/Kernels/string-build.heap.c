/* string-build, runtime-shaped: `line = line + str(digit)` with immutable heap strings — each step allocates
   the digit and a new line one character longer, copies the old one into it, and frees the old one. */
#include "froglet-rt.h"
#include <stdio.h>
#include <string.h>

static void *(*volatile heap_allocate)(size_t) = malloc;
static void (*volatile heap_free)(void *) = free;

typedef struct String {
    int64_t length;
    char *bytes;
} String;

static String string_from(const char *bytes, int64_t length) {
    char *copy = (char *)heap_allocate((size_t)length + 1);
    memcpy(copy, bytes, (size_t)length);
    copy[length] = '\0';
    return (String){ length, copy };
}

static String string_of_int(int64_t value) {
    char buffer[24];
    int length = snprintf(buffer, sizeof buffer, "%lld", (long long)value);
    return string_from(buffer, length);
}

static String string_concat(String left, String right) {
    char *bytes = (char *)heap_allocate((size_t)(left.length + right.length) + 1);
    memcpy(bytes, left.bytes, (size_t)left.length);
    memcpy(bytes + left.length, right.bytes, (size_t)right.length);
    bytes[left.length + right.length] = '\0';
    return (String){ left.length + right.length, bytes };
}

static int64_t string_index_of_char(String value, char wanted) {
    const char *found = (const char *)memchr(value.bytes, wanted, (size_t)value.length);
    return found == NULL ? -1 : (int64_t)(found - value.bytes);
}

int64_t hand_written_kernel(int64_t iterations, FrogletStatus *status) {
    int64_t checksum = 0;
    String line = string_from("", 0);
    for (int64_t index = 0; index < iterations; index++) {
        String digit = string_of_int(index % 10);
        String next = string_concat(line, digit);
        heap_free(line.bytes);
        heap_free(digit.bytes);
        line = next;
        if (line.length >= 64) {
            checksum = froglet_add_i64(
                checksum, froglet_add_i64(string_index_of_char(line, '9'), line.length, status), status);
            heap_free(line.bytes);
            line = string_from("", 0);
        }
        if (froglet_failed(status))
            break;
    }
    int64_t result = froglet_add_i64(checksum, line.length, status);
    heap_free(line.bytes);
    return froglet_failed(status) ? 0 : result;
}
