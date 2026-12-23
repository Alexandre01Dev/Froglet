/* The Strings the generated code makes and looks into. Included by fletllvm-full-rt.c, and by fletllvm-inline.c, whose functions
 * clang writes into the code that calls them: the short ones here are in both, those they leave the rest to (named with `_any`)
 * in the runtime alone. A String goes by one word, its cell. What makes one takes `into`, room for it in the frame of the
 * function that asks for it when it does not outlive that, else NULL (FullWriter.textRoom). */
#ifndef FLETLLVM_TEXTS_H
#define FLETLLVM_TEXTS_H

_Static_assert(sizeof(FrogletTextBuffer) == 104, "the generated code makes that room");

static inline FrogletString *fletllvm_text_cell(uint64_t payload) { return (FrogletString *)(uintptr_t)payload; }

/* The two digits of each number below 100. */
static const char fletllvm_pairs[201] =
    "00010203040506070809101112131415161718192021222324252627282930313233343536373839"
    "40414243444546474849505152535455565758596061626364656667686970717273747576777879"
    "8081828384858687888990919293949596979899";

uint64_t fletllvm_text_shown_any(uint64_t text, FrogletStatus *status);
uint64_t fletllvm_text_join_int_any(uint64_t a, int64_t value, FrogletTextBuffer *into, FrogletStatus *status);
uint64_t fletllvm_text_append_int_any(uint64_t a, int64_t value, int64_t spare, FrogletTextBuffer *into, FrogletStatus *status);

/* `str` of a String, with a count of its own: the String itself, unless it is longer than a display string can be. */
uint64_t fletllvm_text_shown(uint64_t text, FrogletStatus *status) {
    FrogletString *shown = fletllvm_text_cell(text);
    if (!FROGLET_LIKELY(shown->length <= FROGLET_DISPLAY_LIMIT))
        return fletllvm_text_shown_any(text, status);
    shown->references++;
    return text;
}

/* A String and an Int's digits, for the count the caller has of the String, which it keeps when this fails: they go after its
 * units where they are when no one else has it and there is room. */
uint64_t fletllvm_text_append_int(uint64_t a, int64_t value, int64_t spare, FrogletTextBuffer *into, FrogletStatus *status) {
    FrogletString *text = fletllvm_text_cell(a);
    int64_t length = text->length;
    if (text->references != 1 || text->wide || (uint64_t)value >= 100 || length + 2 > text->capacity)
        return fletllvm_text_append_int_any(a, value, spare, into, status);
    uint8_t *end = froglet_text_bytes(text) + length;
    if (value < 10) {
        end[0] = (uint8_t)('0' + value);
        text->length = length + 1;
    } else {
        memcpy(end, fletllvm_pairs + 2 * value, 2);
        text->length = length + 2;
    }
    text->hash = 0;
    return a;
}

/* The same in a new String. In the frame, for units of one byte that fit there whatever the number: eight at a time, a
 * String's block having room for whole words. */
uint64_t fletllvm_text_join_int(uint64_t a, int64_t value, FrogletTextBuffer *into, FrogletStatus *status) {
    const FrogletString *text = fletllvm_text_cell(a);
    int64_t length = text->length;
    if (into == NULL || text->wide || (uint64_t)value >= 10000 || length > 48 || text->capacity < ((length + 7) & ~7))
        return fletllvm_text_join_int_any(a, value, into, status);
    const uint8_t *from = froglet_text_bytes(text);
    for (int64_t at = 0; at < length; at += 8)
        memcpy(into->units + at, from + at, 8);
    uint8_t *end = into->units + length;
    uint32_t number = (uint32_t)value;
    if (number >= 100) {
        uint32_t high = number / 100;
        if (high >= 10) {
            memcpy(end, fletllvm_pairs + 2 * high, 2);
            end += 2;
        } else {
            *end++ = (uint8_t)('0' + high);
        }
        memcpy(end, fletllvm_pairs + 2 * (number - high * 100), 2);
        end += 2;
    } else if (number >= 10) {
        memcpy(end, fletllvm_pairs + 2 * number, 2);
        end += 2;
    } else {
        *end++ = (uint8_t)('0' + number);
    }
    FrogletString *made = &into->header;
    made->references = FROGLET_TEXT_IMMORTAL;
    made->hash = 0;
    made->length = end - into->units;
    made->units = into->units;
    made->capacity = FROGLET_TEXT_BUFFER_BYTES;
    made->wide = 0;
    made->on_stack = 1;
    made->static_units = 0;
    made->spare = 0;
    return (uint64_t)(uintptr_t)made;
}

#endif
