/* The Strings the generated code makes and looks into. Included by fletllvm-full-rt.c, and by fletllvm-inline.c, whose functions
 * clang writes into the code that calls them: the short ones here are in both, those they leave the rest to (named with `_any`)
 * in the runtime alone. A String goes by one word, its cell. What makes one takes `into`, room for it in the frame of the
 * function that asks for it when it does not outlive that, else NULL (FullWriter.textRoom). */
#ifndef FLETLLVM_TEXTS_H
#define FLETLLVM_TEXTS_H

_Static_assert(!FROGLET_SHORT_TEXT || sizeof(FrogletTextBuffer) == 112, "the generated code makes that room");

static inline FrogletString *fletllvm_text_cell(uint64_t payload) { return (FrogletString *)(uintptr_t)payload; }

/* The two digits of each number below 100. */
static const char fletllvm_pairs[201] =
    "00010203040506070809101112131415161718192021222324252627282930313233343536373839"
    "40414243444546474849505152535455565758596061626364656667686970717273747576777879"
    "8081828384858687888990919293949596979899";

/* The String of one unit below 256: one cell for each, a thread's own, never freed: it is filled the first time and counted like
 * any other from there. */
typedef struct FletLlvmUnitText {
    FrogletString text;
    uint8_t unit[16];
} FletLlvmUnitText;
#ifdef FLETLLVM_NO_MAIN
/* A library's runtime is one file. Apple's linker would show the name of a table of zeros that others can name, hidden or not. */
static FROGLET_RT_TLS FletLlvmUnitText fletllvm_unit_texts[256];
#else
extern FROGLET_RT_TLS FletLlvmUnitText fletllvm_unit_texts[256];
#endif
void fletllvm_unit_first(uint8_t unit);

/* That cell, for a count of the caller's own. What is known of it is said to clang, which then reads the unit itself where the
 * text is compared. */
static inline FletLlvmUnitText *fletllvm_unit_cell(uint8_t unit) {
    FletLlvmUnitText *cell = &fletllvm_unit_texts[unit];
    if (FROGLET_UNLIKELY(cell->text.references <= 0))
        fletllvm_unit_first(unit);
    if (cell->text.references <= 0 || cell->text.length != 1 || cell->text.wide != 0 || cell->unit[0] != unit)
        __builtin_unreachable();
    cell->text.references++;
    return cell;
}

/* Whether the `count` units at `units`, sixteen at most, are those of a constant: its first eight in `low`, the others in `high`. */
static inline FROGLET_ALWAYS_INLINE bool fletllvm_units_are(const uint8_t *units, uint64_t low, uint64_t high, int64_t count) {
    const uint64_t wanted[2] = { low, high };
    return froglet_same_bytes(units, wanted, (size_t)count);
}

/* text == constant, for one whose units, all below 128, the code has: no more is read than the text's own. */
bool fletllvm_text_is(uint64_t text, uint64_t low, uint64_t high, int64_t count) {
    const FrogletString *a = fletllvm_text_cell(text);
    return a->length == count && !a->wide && fletllvm_units_are(froglet_text_bytes(a), low, high, count);
}

/* startsWith and endsWith of one, `part` being the constant itself for a text of two bytes a unit. */
bool fletllvm_text_has_start_units(uint64_t text, uint64_t low, uint64_t high, int64_t count, uint64_t part) {
    const FrogletString *a = fletllvm_text_cell(text);
    if (FROGLET_UNLIKELY(a->wide))
        return fletllvm_text_has_start(text, part);
    return a->length >= count && fletllvm_units_are(froglet_text_bytes(a), low, high, count);
}

bool fletllvm_text_has_end_units(uint64_t text, uint64_t low, uint64_t high, int64_t count, uint64_t part) {
    const FrogletString *a = fletllvm_text_cell(text);
    if (FROGLET_UNLIKELY(a->wide))
        return fletllvm_text_has_end(text, part);
    return a->length >= count && fletllvm_units_are(froglet_text_bytes(a) + (a->length - count), low, high, count);
}

void fletllvm_fail_unit(FrogletStatus *status);
int64_t fletllvm_text_part_any(uint64_t text, int64_t from, int64_t count, FrogletTextBuffer *into, FrogletStatus *status);
int64_t fletllvm_text_at_any(uint64_t text, int64_t at, FrogletStatus *status);

/* charCodeAt. */
int64_t fletllvm_text_unit(uint64_t text, int64_t at, FrogletStatus *status) {
    const FrogletString *a = fletllvm_text_cell(text);
    if (FROGLET_UNLIKELY((uint64_t)at >= (uint64_t)a->length)) {
        fletllvm_fail_unit(status);
        return 0;
    }
    return (int64_t)froglet_text_unit(a, at);
}

/* text[at]. */
int64_t fletllvm_text_at(uint64_t text, int64_t at, FrogletStatus *status) {
    const FrogletString *a = fletllvm_text_cell(text);
    if (FROGLET_UNLIKELY((uint64_t)at >= (uint64_t)a->length || a->wide))
        return fletllvm_text_at_any(text, at, status);
    return (int64_t)(uintptr_t)fletllvm_unit_cell(froglet_text_bytes(a)[at]);
}

/* substring(from, count): one unit, as a program that goes through a text asks for them, is read here. */
int64_t fletllvm_text_part(uint64_t text, int64_t from, int64_t count, FrogletTextBuffer *into, FrogletStatus *status) {
    const FrogletString *a = fletllvm_text_cell(text);
    if (count != 1 || FROGLET_UNLIKELY((uint64_t)from >= (uint64_t)a->length || a->wide))
        return fletllvm_text_part_any(text, from, count, into, status);
    return (int64_t)(uintptr_t)fletllvm_unit_cell(froglet_text_bytes(a)[from]);
}

uint64_t fletllvm_text_append_any(uint64_t a, uint64_t b, int64_t spare, FrogletTextBuffer *into, FrogletStatus *status);

/* Whether the units of `text` can be written where they are, for the count the caller has of it: it is the only one, or the
 * first of a String of the frame whose place Frames has for this code alone (`spare` is 1). */
static inline bool fletllvm_text_alone(const FrogletString *text, int64_t spare) {
    return text->references == 1 || (spare == 1 && text->references == FROGLET_TEXT_IMMORTAL && text->on_stack);
}

/* a + b, for the count the caller has of a, which it keeps when this fails. Eight units or fewer go after those of a text no
 * one else has as one word, when there is room for one: every block of units has sixteen bytes to read. */
uint64_t fletllvm_text_append(uint64_t a, uint64_t b, int64_t spare, FrogletTextBuffer *into, FrogletStatus *status) {
    FrogletString *text = fletllvm_text_cell(a);
    const FrogletString *more = fletllvm_text_cell(b);
    int64_t length = text->length, count = more->length;
    if (!fletllvm_text_alone(text, spare) || text->wide || more->wide || count > 8 || length + 8 > froglet_text_capacity(text))
        return fletllvm_text_append_any(a, b, spare, into, status);
    uint64_t units;
    memcpy(&units, froglet_text_bytes(more), 8);
    memcpy(froglet_text_bytes(text) + length, &units, 8);
    text->length = length + count;
    text->hash = 0;
    return a;
}

uint64_t fletllvm_text_join_int_any(uint64_t a, int64_t value, FrogletTextBuffer *into, FrogletStatus *status);
uint64_t fletllvm_text_append_int_any(uint64_t a, int64_t value, int64_t spare, FrogletTextBuffer *into, FrogletStatus *status);

/* A String and an Int's digits, for the count the caller has of the String, which it keeps when this fails: they go after its
 * units where they are when no one else has it and there is room. */
uint64_t fletllvm_text_append_int(uint64_t a, int64_t value, int64_t spare, FrogletTextBuffer *into, FrogletStatus *status) {
    FrogletString *text = fletllvm_text_cell(a);
    int64_t length = text->length;
    if (!fletllvm_text_alone(text, spare) || text->wide || (uint64_t)value >= 100 || length + 2 > froglet_text_capacity(text))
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

/* The same in a new String. In the frame, for units of one byte that fit there whatever the number: sixteen at a time, what a
 * String's units have room for being a multiple of it. */
uint64_t fletllvm_text_join_int(uint64_t a, int64_t value, FrogletTextBuffer *into, FrogletStatus *status) {
    const FrogletString *text = fletllvm_text_cell(a);
    int64_t length = text->length;
    if (into == NULL || text->wide || (uint64_t)value >= 10000 || length > FROGLET_TEXT_BUFFER_BYTES - 8)
        return fletllvm_text_join_int_any(a, value, into, status);
    const uint8_t *from = froglet_text_bytes(text);
    for (int64_t at = 0; at < length; at += 16)
        memcpy(into->units + at, from + at, 16);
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
    froglet_text_begin(made, FROGLET_TEXT_IMMORTAL, FROGLET_TEXT_BUFFER_BYTES, 0, 1);
    made->length = (int32_t)(end - into->units);
    return (uint64_t)(uintptr_t)made;
}

#endif
