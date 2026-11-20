/* text, runtime-shaped: trim, substring, toUpper and replace each return a fresh immutable heap string, as
   the String methods do in Froglet and in C#. ASCII only, which is all the sentence holds. */
#include "froglet-rt.h"
#include <ctype.h>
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

static String string_trim(String value) {
    int64_t start = 0, end = value.length;
    while (start < end && isspace((unsigned char)value.bytes[start]))
        start++;
    while (end > start && isspace((unsigned char)value.bytes[end - 1]))
        end--;
    return string_from(value.bytes + start, end - start);
}

static String string_to_upper(String value) {
    String upper = string_from(value.bytes, value.length);
    for (int64_t index = 0; index < upper.length; index++)
        upper.bytes[index] = (char)toupper((unsigned char)upper.bytes[index]);
    return upper;
}

static int64_t string_index_of(String value, const char *search, int64_t search_length) {
    for (int64_t index = 0; index + search_length <= value.length; index++) {
        if (memcmp(value.bytes + index, search, (size_t)search_length) == 0)
            return index;
    }
    return -1;
}

static String string_replace(String value, const char *search, const char *replacement) {
    int64_t search_length = (int64_t)strlen(search);
    int64_t replacement_length = (int64_t)strlen(replacement);
    int64_t count = 0;
    for (int64_t index = 0; index + search_length <= value.length;) {
        if (memcmp(value.bytes + index, search, (size_t)search_length) == 0) {
            count++;
            index += search_length;
        } else {
            index++;
        }
    }
    int64_t length = value.length + count * (replacement_length - search_length);
    char *bytes = (char *)heap_allocate((size_t)length + 1);
    int64_t from = 0, to = 0;
    while (from < value.length) {
        if (from + search_length <= value.length &&
            memcmp(value.bytes + from, search, (size_t)search_length) == 0) {
            memcpy(bytes + to, replacement, (size_t)replacement_length);
            from += search_length;
            to += replacement_length;
        } else {
            bytes[to++] = value.bytes[from++];
        }
    }
    bytes[length] = '\0';
    return (String){ length, bytes };
}

int64_t hand_written_kernel(int64_t iterations, FrogletStatus *status) {
    static const char text[] = "  The quick frog jumps over the lazy toad  ";
    String sentence = { (int64_t)sizeof text - 1, (char *)text };
    int64_t checksum = 0;
    for (int64_t index = 0; index < iterations; index++) {
        String trimmed = string_trim(sentence);
        String word = string_from(trimmed.bytes + index % 20, 5);
        String upper = string_to_upper(word);
        String swapped = string_replace(trimmed, "frog", "newt");
        checksum = froglet_add_i64(
            checksum, froglet_add_i64(upper.length, string_index_of(swapped, "newt", 4), status), status);
        if (trimmed.length >= 3 && memcmp(trimmed.bytes, "The", 3) == 0)
            checksum = froglet_add_i64(checksum, 1, status);
        if (upper.length >= 1 && upper.bytes[upper.length - 1] == 'O')
            checksum = froglet_add_i64(checksum, 2, status);
        heap_free(trimmed.bytes);
        heap_free(word.bytes);
        heap_free(upper.bytes);
        heap_free(swapped.bytes);
        if (froglet_failed(status))
            return 0;
    }
    return checksum;
}
