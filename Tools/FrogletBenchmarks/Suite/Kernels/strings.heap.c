/* strings, runtime-shaped: every String is an immutable heap copy, as Froglet's and C#'s are — `str` makes
   one, concatenation makes another, and the interpolation joins its parts into a third. */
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

static String string_join(const String *parts, int count) {
    int64_t length = 0;
    for (int index = 0; index < count; index++)
        length += parts[index].length;
    char *bytes = (char *)heap_allocate((size_t)length + 1);
    int64_t offset = 0;
    for (int index = 0; index < count; index++) {
        memcpy(bytes + offset, parts[index].bytes, (size_t)parts[index].length);
        offset += parts[index].length;
    }
    bytes[length] = '\0';
    return (String){ length, bytes };
}

static void string_release(String value) {
    heap_free(value.bytes);
}

static const String frog = { 4, (char *)"frog" };
static const String colon = { 1, (char *)":" };

int64_t hand_written_kernel(int64_t iterations, FrogletStatus *status) {
    int64_t checksum = 0;
    for (int64_t index = 0; index < iterations; index++) {
        String digits = string_of_int(index % 1000);
        String name = string_join((String[]){ frog, digits }, 2);
        String tail = string_of_int(index % 7);
        String label = string_join((String[]){ name, colon, tail }, 3);
        checksum = froglet_add_i64(checksum, label.length, status);
        if (memchr(label.bytes, '7', (size_t)label.length) != NULL)
            checksum = froglet_add_i64(checksum, 1, status);
        string_release(digits);
        string_release(name);
        string_release(tail);
        string_release(label);
        if (froglet_failed(status))
            return 0;
    }
    return checksum;
}
