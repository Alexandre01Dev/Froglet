/* text, optimised: the same five operations on views into the sentence instead of copies; only the
   uppercased word and the replaced sentence are written, into buffers on the stack. Every operation still
   runs every iteration — nothing is hoisted out of the loop. */
#include "froglet-rt.h"
#include <ctype.h>
#include <string.h>

typedef struct View {
    int64_t length;
    const char *bytes;
} View;

static View view_trim(View value) {
    int64_t start = 0, end = value.length;
    while (start < end && isspace((unsigned char)value.bytes[start]))
        start++;
    while (end > start && isspace((unsigned char)value.bytes[end - 1]))
        end--;
    return (View){ end - start, value.bytes + start };
}

static int64_t view_index_of(View value, const char *search, int64_t search_length) {
    for (int64_t index = 0; index + search_length <= value.length; index++) {
        if (memcmp(value.bytes + index, search, (size_t)search_length) == 0)
            return index;
    }
    return -1;
}

/* Writes value with every `search` replaced into `out`, which the caller sized; returns the length. */
static int64_t view_replace(View value, const char *search, const char *replacement, char *out) {
    int64_t search_length = (int64_t)strlen(search);
    int64_t replacement_length = (int64_t)strlen(replacement);
    int64_t from = 0, to = 0;
    while (from < value.length) {
        if (from + search_length <= value.length &&
            memcmp(value.bytes + from, search, (size_t)search_length) == 0) {
            memcpy(out + to, replacement, (size_t)replacement_length);
            from += search_length;
            to += replacement_length;
        } else {
            out[to++] = value.bytes[from++];
        }
    }
    return to;
}

int64_t hand_written_kernel(int64_t iterations, FrogletStatus *status) {
    static const char text[] = "  The quick frog jumps over the lazy toad  ";
    View sentence = { (int64_t)sizeof text - 1, text };
    int64_t checksum = 0;
    for (int64_t index = 0; index < iterations; index++) {
        View trimmed = view_trim(sentence);
        View word = { 5, trimmed.bytes + index % 20 };
        char upper[5];
        for (int64_t position = 0; position < word.length; position++)
            upper[position] = (char)toupper((unsigned char)word.bytes[position]);
        char swapped_bytes[sizeof text];
        View swapped = { view_replace(trimmed, "frog", "newt", swapped_bytes), swapped_bytes };
        checksum = froglet_add_i64(
            checksum, froglet_add_i64(word.length, view_index_of(swapped, "newt", 4), status), status);
        if (trimmed.length >= 3 && memcmp(trimmed.bytes, "The", 3) == 0)
            checksum = froglet_add_i64(checksum, 1, status);
        if (upper[word.length - 1] == 'O')
            checksum = froglet_add_i64(checksum, 2, status);
        if (froglet_failed(status))
            return 0;
    }
    return checksum;
}
