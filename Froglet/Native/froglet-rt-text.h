/*
 * froglet-rt-text.h — strings, maps and list slices for the Froglet native runtime.
 *
 * Included at the end of froglet-rt.h, so everything there is in scope. FletCCompiler splices this file into
 * the header it embeds, so a generated unit still needs only froglet-rt.h beside it.
 *
 * The rule is the one froglet-rt.h states: the same answer as the virtual machine, including when it fails.
 * For strings that means .NET's string, because that is what the virtual machine's String is:
 *
 *   - A string is a sequence of UTF-16 code units. `length` counts code units, so an astral character is two;
 *     `indexOf` and `substring` speak in code-unit positions; a substring may split a surrogate pair and the
 *     lone surrogate it leaves is a valid Froglet string. Holding text as UTF-8 would make every one of those a
 *     translation, and some of them (a lone surrogate) unrepresentable.
 *   - Comparison and search are ordinal: code unit by code unit, no culture, no normalisation.
 *
 * Code units are held one byte each while every unit of the string is at most 0xFF, and two bytes otherwise.
 * One byte per unit is not UTF-8: a byte here *is* the code unit, so every position and length is the same in
 * both forms and nothing needs translating. The form is canonical — a string is wide exactly when it holds a
 * unit above 0xFF — so two equal strings always have the same form and the same bytes, which is what lets
 * equality and hashing be a memcmp and a hash of the bytes. Every operation that could produce a wide string
 * whose units all fit in a byte narrows it before handing it back.
 *
 * Strings are immutable to the program and reference counted like every other cell. Two exceptions to
 * "a new string per operation", neither observable since a string has no identity a program can see:
 *
 *   - A literal is static data with a count that never reaches zero; loading one costs nothing.
 *   - An operation whose input string it owns, and which holds the only count of it, may write its result
 *     into that same cell (`line = line + digit` appends in place). That is Perceus-style reuse: a count of
 *     one means nothing else can see the change.
 *
 * Maps hold their keys and values by type, like lists do, and are restricted to keys and values that hold no
 * map, so a map can never reach itself and its count stays exact.
 */

#ifndef FROGLET_RT_TEXT_H
#define FROGLET_RT_TEXT_H

#include <stdio.h>

#define FROGLET_NATIVE_ARGUMENT "FLET3002"
#define FROGLET_NO_MEMBER "FLET3004"
#define FROGLET_MAP_MISSING_KEY "FLET2502"
#define FROGLET_SLICE_STEP "FLET2506"

/* ------------------------------------------------------------------------------------------------------
 * The string cell.
 * ------------------------------------------------------------------------------------------------------ */

/*
 * A string's header; its code units follow it in the same block. 24 bytes, so the units of a wide string
 * are aligned and a short string fits one of the pool's classes.
 */
typedef struct FrogletString {
    /* First, at offset zero, as in every cell. */
    int32_t references;
    /* The hash of the units, or 0 until it is first asked for. Strings are immutable, so it never goes
     * stale — except under in-place reuse, which clears it. */
    uint32_t hash;
    /* In UTF-16 code units. */
    int64_t length;
    /*
     * Where the code units are: just after this header for a string built on the heap or in a buffer, or
     * inside a literal's static units for a view of one (see froglet_text_range).
     */
    void *units;
    /* How many code units the block has room for, in this string's form — for a view, how many of the
     * literal's units follow its start, so a read of eight bytes from there stays in bounds. */
    int32_t capacity;
    /* 1 when the units are uint16_t because one of them is above 0xFF; 0 when every unit is one byte. */
    uint8_t wide;
    /* 1 for a string built in a FrogletTextBuffer on the C stack: see froglet_text_allocate_in. */
    uint8_t on_stack;
    /* 1 when the units are static data that nothing ever writes or frees: a literal, or a view of one. */
    uint8_t static_units;
    uint8_t spare;
} FrogletString;

/*
 * A literal's count. It starts here and only ever moves by balanced retains and releases, so it cannot
 * reach zero — which is what keeps a static string from being freed — and it cannot reach one either, which
 * is what keeps it from being reused in place.
 */
#define FROGLET_TEXT_IMMORTAL (1 << 30)

/*
 * The longest string the runtime builds. .NET's own limit is a little under 2^30 code units; past this one
 * an operation fails as out of memory, where the virtual machine would have thrown its own.
 */
#define FROGLET_TEXT_MAX_LENGTH ((int64_t)0x3FFFFFDF)

static inline FrogletString *froglet_as_text(FrogletValue value) { return (FrogletString *)value.payload.reference; }

static inline FrogletValue froglet_from_text(FrogletString *text) {
    FrogletValue value = froglet_null();
    value.payload.reference = text;
    value.kind = FROGLET_STRING;
    return value;
}

/* The units of a narrow string. Computed from the cell's own address, so a literal declared as a header
 * followed by an array reaches its array the same way a heap string reaches its tail. */
static inline uint8_t *froglet_text_bytes(const FrogletString *text) {
    return (uint8_t *)text->units;
}

static inline uint16_t *froglet_text_wide_units(const FrogletString *text) {
    return (uint16_t *)text->units;
}

static inline uint16_t froglet_text_unit(const FrogletString *text, int64_t index) {
    return text->wide ? froglet_text_wide_units(text)[index] : froglet_text_bytes(text)[index];
}

/* The block a string of this capacity and form occupies, a multiple of eight like every pooled cell. */
static inline size_t froglet_text_block_size(int64_t capacity, int wide) {
    return (sizeof(FrogletString) + ((size_t)capacity << wide) + 7u) & ~(size_t)7u;
}

/* The empty string. Static, so every operation that yields "" yields it without allocating. */
/* The empty string's units are eight bytes nothing reads, so no access to them is through a null pointer. */
FROGLET_MAYBE_UNUSED static uint8_t froglet_empty_units[8];
FROGLET_MAYBE_UNUSED static FrogletString froglet_empty_text =
    { FROGLET_TEXT_IMMORTAL, 0, 0, froglet_empty_units, 8, 0, 0, 1, 0 };

static inline FrogletValue froglet_text_empty(void) {
    froglet_empty_text.references++;
    return froglet_from_text(&froglet_empty_text);
}

/*
 * A new string with room for `capacity` units of the given form, a count of one and a length of zero. The
 * block is rounded up to the next eight bytes and the capacity grows to fill it, so the slack a short string
 * gets for free is there for an in-place append. Small blocks come from the cell pool.
 */
static inline FrogletString *froglet_text_allocate(int64_t capacity, int wide, FrogletStatus *status) {
    if (capacity < 0 || capacity > FROGLET_TEXT_MAX_LENGTH) {
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A Froglet string would exceed the longest string.");
        return NULL;
    }
    size_t size = froglet_text_block_size(capacity, wide);
    int32_t pool_class = froglet_pool_class(size);
    FrogletString *text;
    if (pool_class < FROGLET_POOL_CLASSES && froglet_pool[pool_class] != NULL) {
        FrogletRecord *cell = froglet_pool[pool_class];
        froglet_pool[pool_class] = cell->header.pool_next;
        froglet_pool_depth[pool_class]--;
        text = (FrogletString *)(void *)cell;
        FROGLET_ON_REUSE();
    } else {
        text = (FrogletString *)malloc(size);
        if (text == NULL) {
            froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A Froglet string could not be allocated.");
            return NULL;
        }
        FROGLET_ON_ALLOCATE(size);
    }
    FROGLET_ON_LIVE();
    text->references = 1;
    text->hash = 0;
    text->length = 0;
    text->units = (char *)text + sizeof(FrogletString);
    text->capacity = (int32_t)((size - sizeof(FrogletString)) >> wide);
    text->wide = (uint8_t)wide;
    text->on_stack = 0;
    text->static_units = 0;
    text->spare = 0;
    return text;
}

/*
 * Room for a string in the frame of the function that builds it. The compiler gives one to an operation whose
 * result it has proven does not escape — read by String members, comparisons, concatenation or map lookups,
 * and dead before the operation runs again — so that string never touches the heap. A string that does not
 * fit goes to the heap as usual; both are released the same way, and releasing one here does nothing, since
 * its count starts at FROGLET_TEXT_IMMORTAL like a literal's.
 */
#define FROGLET_TEXT_BUFFER_BYTES 72

typedef struct FrogletTextBuffer {
    FrogletString header;
    uint8_t units[FROGLET_TEXT_BUFFER_BYTES];
} FrogletTextBuffer;

/* The same type under the name the compiler declares buffers with, which it zero-initialises as a struct. */
typedef FrogletTextBuffer froglet_text_buffer_value;

/* A new string with room for `capacity` units: in the buffer when there is one and the string fits. */
static inline FrogletString *froglet_text_allocate_in(int64_t capacity, int wide, FrogletTextBuffer *into,
        FrogletStatus *status) {
    if (into != NULL && capacity >= 0 && ((size_t)capacity << wide) <= FROGLET_TEXT_BUFFER_BYTES) {
        FrogletString *text = &into->header;
        text->references = FROGLET_TEXT_IMMORTAL;
        text->hash = 0;
        text->length = 0;
        text->units = into->units;
        text->capacity = FROGLET_TEXT_BUFFER_BYTES >> wide;
        text->wide = (uint8_t)wide;
        text->on_stack = 1;
        text->static_units = 0;
        text->spare = 0;
        return text;
    }
    return froglet_text_allocate(capacity, wide, status);
}

/* Hands a string's block back: to its pool class, or to the system past the cap. */
FROGLET_MAYBE_UNUSED static void froglet_release_text(FrogletString *text) {
    FROGLET_ON_DEAD();
    size_t size = froglet_text_block_size(text->capacity, text->wide);
    int32_t pool_class = froglet_pool_class(size);
    if (pool_class < FROGLET_POOL_CLASSES && froglet_pool_depth[pool_class] < FROGLET_POOL_CAPACITY) {
        FrogletRecord *cell = (FrogletRecord *)(void *)text;
        cell->header.pool_next = froglet_pool[pool_class];
        froglet_pool[pool_class] = cell;
        froglet_pool_depth[pool_class]++;
    } else {
        free(text);
    }
}

/*
 * Narrows a wide string whose units all fit in a byte, in place: the one-byte form needs half the room, and
 * reading unit i before writing byte i never overwrites a unit not yet read. The block is unchanged, so its
 * capacity doubles in the new form and its release still finds the same pool class. Only for a string this
 * code has just built and nobody else holds.
 */
static inline void froglet_text_canonicalise(FrogletString *text) {
    if (!text->wide)
        return;
    const uint16_t *units = froglet_text_wide_units(text);
    for (int64_t index = 0; index < text->length; index++) {
        if (units[index] > 0xFFu)
            return;
    }
    uint8_t *bytes = froglet_text_bytes(text);
    for (int64_t index = 0; index < text->length; index++)
        bytes[index] = (uint8_t)units[index];
    text->capacity *= 2;
    text->wide = 0;
}

/*
 * memcpy for the short copies strings are mostly made of. A variable-length memcpy is a library call, and on
 * the text kernel those calls were a sixth of the time; eight bytes at a time, with the last word allowed to
 * overlap the one before, is a few loads and stores.
 */
static inline void froglet_copy_bytes(void *target, const void *source, size_t count) {
    unsigned char *to = (unsigned char *)target;
    const unsigned char *from = (const unsigned char *)source;
    if (count >= 8 && count <= 64) {
        for (size_t offset = 0; offset + 8 <= count; offset += 8)
            memcpy(to + offset, from + offset, 8);
        memcpy(to + count - 8, from + count - 8, 8);
        return;
    }
    if (count < 8) {
        for (size_t offset = 0; offset < count; offset++)
            to[offset] = from[offset];
        return;
    }
    memcpy(to, from, count);
}

/* Copies `count` units of `source` from `from` into `target` at `at`, widening when the target is wide. */
static inline void froglet_text_copy(FrogletString *target, int64_t at, const FrogletString *source, int64_t from,
        int64_t count) {
    if (count <= 0)
        return;
    if (target->wide == source->wide) {
        size_t shift = target->wide;
        froglet_copy_bytes((char *)froglet_text_bytes(target) + ((size_t)at << shift),
            (const char *)froglet_text_bytes(source) + ((size_t)from << shift), (size_t)count << shift);
        return;
    }
    /* Only widening reaches here: a narrow target never receives a wide source. */
    uint16_t *units = froglet_text_wide_units(target) + at;
    const uint8_t *bytes = froglet_text_bytes(source) + from;
    for (int64_t index = 0; index < count; index++)
        units[index] = bytes[index];
}

/* A new string holding `count` units of `source` from `from`, in canonical form. */
static inline FrogletValue froglet_text_range(const FrogletString *source, int64_t from, int64_t count,
        FrogletTextBuffer *into, FrogletStatus *status) {
    if (count == 0)
        return froglet_text_empty();
    /*
     * A range of a literal's units, for a string that stays in its frame, is a view of them: the literal is
     * never written or freed, so its units are good for as long as the view needs. Only a canonical one — a
     * range of a two-byte literal whose units all fit in a byte is copied and narrowed instead. On the text
     * kernel this is what trim and substring cost the hand-written C: nothing.
     */
    if (into != NULL && source->static_units) {
        bool canonical = !source->wide;
        for (int64_t index = 0; !canonical && index < count; index++)
            canonical = froglet_text_wide_units(source)[from + index] > 0xFFu;
        if (canonical) {
            FrogletString *view = &into->header;
            view->references = FROGLET_TEXT_IMMORTAL;
            view->hash = 0;
            view->length = count;
            view->units = (char *)source->units + ((size_t)from << source->wide);
            view->capacity = (int32_t)(source->capacity - from);
            view->wide = source->wide;
            view->on_stack = 1;
            view->static_units = 1;
            view->spare = 0;
            return froglet_from_text(view);
        }
    }
    FrogletString *text = froglet_text_allocate_in(count, source->wide, into, status);
    if (text == NULL)
        return froglet_null();
    froglet_text_copy(text, 0, source, from, count);
    text->length = count;
    froglet_text_canonicalise(text);
    return froglet_from_text(text);
}

/*
 * A string an operation hands back unchanged — .NET returns `this` from Substring of the whole string, Trim
 * with nothing to trim, Replace with nothing to replace. A string has no identity, so sharing the cell is the
 * same answer, except for one built on the stack: it lives only as long as the frame proved it needed to, and
 * the result may outlive that, so it is copied.
 */
static inline FrogletValue froglet_text_share(FrogletValue value, FrogletTextBuffer *into, FrogletStatus *status) {
    FrogletString *text = froglet_as_text(value);
    if (!text->on_stack)
        return froglet_retain(value);
    return froglet_text_range(text, 0, text->length, into, status);
}

/* ------------------------------------------------------------------------------------------------------
 * Building: concatenation, `str`, and in-place append.
 * ------------------------------------------------------------------------------------------------------ */

/*
 * An Int's decimal digits, as long.ToString(CultureInfo.InvariantCulture) writes them, at the end of a
 * 24-byte buffer; returns where they start. Two digits per division, which is most of why this is faster
 * than snprintf — the hand-written C kernels pay snprintf's format parsing on every call.
 */
static inline int froglet_format_i64(int64_t value, char buffer[24]) {
    static const char pairs[201] =
        "00010203040506070809101112131415161718192021222324252627282930313233343536373839"
        "40414243444546474849505152535455565758596061626364656667686970717273747576777879"
        "8081828384858687888990919293949596979899";
    uint64_t magnitude = value < 0 ? (uint64_t)0 - (uint64_t)value : (uint64_t)value;
    int position = 24;
    while (magnitude >= 100) {
        unsigned pair = (unsigned)(magnitude % 100);
        magnitude /= 100;
        buffer[--position] = pairs[pair * 2 + 1];
        buffer[--position] = pairs[pair * 2];
    }
    if (magnitude >= 10) {
        buffer[--position] = pairs[magnitude * 2 + 1];
        buffer[--position] = pairs[magnitude * 2];
    } else {
        buffer[--position] = (char)('0' + magnitude);
    }
    if (value < 0)
        buffer[--position] = '-';
    return position;
}

/* `str` of an Int: a new string. */
static inline FrogletValue froglet_text_from_i64(int64_t value, FrogletTextBuffer *into, FrogletStatus *status) {
    char buffer[24];
    int start = froglet_format_i64(value, buffer);
    int64_t length = 24 - start;
    /* Room for a few more units, since a string made from a number is usually appended to next. */
    FrogletString *text = froglet_text_allocate_in(length + 8, 0, into, status);
    if (text == NULL)
        return froglet_null();
    memcpy(froglet_text_bytes(text), buffer + start, (size_t)length);
    text->length = length;
    return froglet_from_text(text);
}

FROGLET_MAYBE_UNUSED static struct { FrogletString header; uint8_t units[8]; } froglet_true_text =
    { { FROGLET_TEXT_IMMORTAL, 0, 4, froglet_true_text.units, 8, 0, 0, 1, 0 }, { 't', 'r', 'u', 'e', 0, 0, 0, 0 } };
FROGLET_MAYBE_UNUSED static struct { FrogletString header; uint8_t units[8]; } froglet_false_text =
    { { FROGLET_TEXT_IMMORTAL, 0, 5, froglet_false_text.units, 8, 0, 0, 1, 0 }, { 'f', 'a', 'l', 's', 'e', 0, 0, 0 } };

/* `str` of a Bool, which FletValue displays as `true` or `false`. */
static inline FrogletValue froglet_text_from_bool(bool value) {
    FrogletString *text = value ? &froglet_true_text.header : &froglet_false_text.header;
    text->references++;
    return froglet_from_text(text);
}

/*
 * The display string of a String, which is `str` of it and what `print` writes: the string itself, unless it
 * is longer than FletValueDisplayContext lets one rendering be — 16 384 characters with the 14 of the
 * `<output-limit>` marker — when it is cut there, one unit sooner if the cut would split a surrogate pair,
 * and the marker appended. The virtual machine's interpolation goes through the same rendering, so a long
 * string interpolated is cut the same way.
 */
#define FROGLET_DISPLAY_LIMIT ((int64_t)(16384 - 14))

static inline int64_t froglet_text_display_prefix(const FrogletString *text) {
    int64_t prefix = FROGLET_DISPLAY_LIMIT;
    uint16_t last = froglet_text_unit(text, prefix - 1);
    if (last >= 0xD800u && last <= 0xDBFFu)
        prefix--;
    return prefix;
}

static inline FrogletValue froglet_text_display(FrogletValue value, FrogletStatus *status) {
    FrogletString *text = froglet_as_text(value);
    if (text->length <= FROGLET_DISPLAY_LIMIT)
        return froglet_retain(value);
    static const char marker[] = "<output-limit>";
    int64_t prefix = froglet_text_display_prefix(text);
    FrogletString *cut = froglet_text_allocate(prefix + 14, text->wide, status);
    if (cut == NULL)
        return froglet_null();
    froglet_text_copy(cut, 0, text, 0, prefix);
    for (int64_t index = 0; index < 14; index++) {
        if (cut->wide)
            froglet_text_wide_units(cut)[prefix + index] = (uint8_t)marker[index];
        else
            froglet_text_bytes(cut)[prefix + index] = (uint8_t)marker[index];
    }
    cut->length = prefix + 14;
    froglet_text_canonicalise(cut);
    return froglet_from_text(cut);
}

/* `left + right` for two strings it borrows: a new string, or one of them when the other is empty. */
static inline FrogletValue froglet_text_concat(FrogletValue left, FrogletValue right, FrogletTextBuffer *into,
        FrogletStatus *status) {
    FrogletString *a = froglet_as_text(left);
    FrogletString *b = froglet_as_text(right);
    /* An empty side returns the other one: a string has no identity, so sharing it is indistinguishable
     * from copying it, which is what .NET's string.Concat does too. */
    if (b->length == 0)
        return froglet_text_share(left, into, status);
    if (a->length == 0)
        return froglet_text_share(right, into, status);
    int64_t length = a->length + b->length;
    int wide = a->wide | b->wide;
    FrogletString *text = froglet_text_allocate_in(length, wide, into, status);
    if (text == NULL)
        return froglet_null();
    froglet_text_copy(text, 0, a, 0, a->length);
    froglet_text_copy(text, a->length, b, 0, b->length);
    text->length = length;
    return froglet_from_text(text);
}

/*
 * Makes room for `needed` units in a string held only by the caller, moving it to a block twice as large
 * when it has to move at all, so a string appended to in a loop moves a logarithmic number of times.
 */
static inline FrogletString *froglet_text_grow(FrogletString *text, int64_t needed, FrogletStatus *status) {
    if (needed <= text->capacity)
        return text;
    int64_t grown = (int64_t)text->capacity * 2;
    if (grown < needed)
        grown = needed;
    if (grown < 16)
        grown = 16;
    if (grown > FROGLET_TEXT_MAX_LENGTH)
        grown = needed;
    FrogletString *moved = froglet_text_allocate(grown, text->wide, status);
    if (moved == NULL)
        return NULL;
    froglet_text_copy(moved, 0, text, 0, text->length);
    moved->length = text->length;
    froglet_release_text(text);
    return moved;
}

/*
 * `left + right` where the caller gives up its count of `left` (a local at its last read, or a value just
 * built) and lends `right`. When that count is the only one, the units are appended where they are: nothing
 * else holds the string, so nothing else can see it change. Otherwise it is a concatenation, and `left` is
 * released.
 */
static inline FrogletValue froglet_text_append(FrogletValue left, FrogletValue right, FrogletTextBuffer *into,
        FrogletStatus *status) {
    FrogletString *a = froglet_as_text(left);
    FrogletString *b = froglet_as_text(right);
    if (b->length == 0 && !a->on_stack)
        return left;
    /* The same cell on both sides is a loan of the one count `left` holds: it must be read whole before
     * anything is written, which the copying path does. */
    if (a->references == 1 && a != b && a->wide >= b->wide) {
        int64_t length = a->length + b->length;
        if (length > FROGLET_TEXT_MAX_LENGTH) {
            froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A Froglet string would exceed the longest string.");
            return left;
        }
        FrogletString *grown = froglet_text_grow(a, length, status);
        /* On failure the string is still the caller's, handed back so its slot releases it. */
        if (grown == NULL)
            return left;
        a = grown;
        froglet_text_copy(a, a->length, b, 0, b->length);
        a->length = length;
        a->hash = 0;
        return froglet_from_text(a);
    }
    FrogletValue result = froglet_text_concat(left, right, into, status);
    froglet_release(&left);
    return result;
}

/* `left + str(value)` borrowing `left`: the digits go straight into the result, with no string between. */
static inline FrogletValue froglet_text_concat_i64(FrogletValue left, int64_t value, FrogletTextBuffer *into,
        FrogletStatus *status) {
    char buffer[24];
    int start = froglet_format_i64(value, buffer);
    int64_t digits = 24 - start;
    FrogletString *a = froglet_as_text(left);
    int64_t length = a->length + digits;
    if (length > FROGLET_TEXT_MAX_LENGTH) {
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A Froglet string would exceed the longest string.");
        return froglet_null();
    }
    /* Room for a few more units: a string built from a number is usually appended to next. */
    FrogletString *text = froglet_text_allocate_in(length + 8, a->wide, into, status);
    if (text == NULL)
        return froglet_null();
    froglet_text_copy(text, 0, a, 0, a->length);
    if (a->wide) {
        uint16_t *units = froglet_text_wide_units(text) + a->length;
        for (int64_t index = 0; index < digits; index++)
            units[index] = (uint8_t)buffer[start + index];
    } else {
        memcpy(froglet_text_bytes(text) + a->length, buffer + start, (size_t)digits);
    }
    text->length = length;
    return froglet_from_text(text);
}

/* `left + str(value)` taking the caller's count of `left`, appending in place when it is the only one. */
static inline FrogletValue froglet_text_append_i64(FrogletValue left, int64_t value, FrogletTextBuffer *into,
        FrogletStatus *status) {
    FrogletString *a = froglet_as_text(left);
    if (a->references != 1) {
        FrogletValue result = froglet_text_concat_i64(left, value, into, status);
        froglet_release(&left);
        return result;
    }
    char buffer[24];
    int start = froglet_format_i64(value, buffer);
    int64_t digits = 24 - start;
    int64_t length = a->length + digits;
    if (length > FROGLET_TEXT_MAX_LENGTH) {
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A Froglet string would exceed the longest string.");
        return left;
    }
    FrogletString *grown = froglet_text_grow(a, length, status);
    if (grown == NULL)
        return left;
    a = grown;
    if (a->wide) {
        uint16_t *units = froglet_text_wide_units(a) + a->length;
        for (int64_t index = 0; index < digits; index++)
            units[index] = (uint8_t)buffer[start + index];
    } else {
        memcpy(froglet_text_bytes(a) + a->length, buffer + start, (size_t)digits);
    }
    a->length = length;
    a->hash = 0;
    return froglet_from_text(a);
}

/* ------------------------------------------------------------------------------------------------------
 * Equality and hashing.
 * ------------------------------------------------------------------------------------------------------ */

/* Ordinal equality. The form is canonical, so two equal strings have the same form and the same bytes. */
static inline bool froglet_text_cells_equal(const FrogletString *a, const FrogletString *b) {
    if (a == b)
        return true;
    if (a->length != b->length || a->wide != b->wide)
        return false;
    if (a->hash != 0 && b->hash != 0 && a->hash != b->hash)
        return false;
    size_t size = (size_t)a->length << a->wide;
    const uint8_t *left = froglet_text_bytes(a);
    const uint8_t *right = froglet_text_bytes(b);
    /* Short strings, which keys mostly are, compared word by word inline rather than through memcmp. */
    if (size <= 32) {
        size_t offset = 0;
        for (; offset + 8 <= size; offset += 8) {
            uint64_t x, y;
            memcpy(&x, left + offset, 8);
            memcpy(&y, right + offset, 8);
            if (x != y)
                return false;
        }
        for (; offset < size; offset++) {
            if (left[offset] != right[offset])
                return false;
        }
        return true;
    }
    return memcmp(left, right, size) == 0;
}

static inline bool froglet_text_equal(FrogletValue left, FrogletValue right) {
    return froglet_text_cells_equal(froglet_as_text(left), froglet_as_text(right));
}

/*
 * Never zero, so zero can mean "not computed" in a cell and "free" in a map entry: the top bit is always set,
 * and a map's index, at most 2^30 slots, only ever reads the bits below it.
 */
static inline uint32_t froglet_hash_finish(uint64_t hash) {
    hash ^= hash >> 33;
    hash *= 0xff51afd7ed558ccdull;
    hash ^= hash >> 33;
    return (uint32_t)(hash ^ (hash >> 32)) | 0x80000000u;
}

/*
 * The hash of a string's bytes, computed once and kept in the cell. Writing it into a string that others
 * hold is safe: it is the same value whoever computes it, and there is one thread.
 */
static inline uint32_t froglet_text_hash(FrogletString *text) {
    if (text->hash != 0)
        return text->hash;
    const uint8_t *bytes = froglet_text_bytes(text);
    size_t remaining = (size_t)text->length << text->wide;
    uint64_t hash = 0x9E3779B97F4A7C15ull ^ (uint64_t)remaining;
    while (remaining >= 8) {
        uint64_t word;
        memcpy(&word, bytes, 8);
        hash = (hash ^ word) * 0xbf58476d1ce4e5b9ull;
        hash ^= hash >> 31;
        bytes += 8;
        remaining -= 8;
    }
    if (remaining > 0) {
        /* Assembled byte by byte: a memcpy of a variable length is a library call. */
        uint64_t word = 0;
        for (size_t index = 0; index < remaining; index++)
            word |= (uint64_t)bytes[index] << (index * 8);
        hash = (hash ^ word) * 0x94d049bb133111ebull;
        hash ^= hash >> 29;
    }
    text->hash = froglet_hash_finish(hash);
    return text->hash;
}

/* ------------------------------------------------------------------------------------------------------
 * Search and the String members that only read.
 * ------------------------------------------------------------------------------------------------------ */

/* Whether `count` units of `a` from `at` equal `count` units of `b` from `from`, across forms. */
static inline bool froglet_text_region_equal(const FrogletString *a, int64_t at, const FrogletString *b,
        int64_t from, int64_t count) {
    if (!a->wide && !b->wide) {
        const uint8_t *left = froglet_text_bytes(a) + at;
        const uint8_t *right = froglet_text_bytes(b) + from;
        if (count > 16)
            return memcmp(left, right, (size_t)count) == 0;
        for (int64_t index = 0; index < count; index++) {
            if (left[index] != right[index])
                return false;
        }
        return true;
    }
    if (a->wide && b->wide) {
        return memcmp(froglet_text_wide_units(a) + at, froglet_text_wide_units(b) + from,
            (size_t)count * sizeof(uint16_t)) == 0;
    }
    for (int64_t index = 0; index < count; index++) {
        if (froglet_text_unit(a, at + index) != froglet_text_unit(b, from + index))
            return false;
    }
    return true;
}

/*
 * The first position in [from, end) holding `byte`, or -1. Eight bytes at a time with the classic
 * zero-byte test, inline: the strings a program searches are mostly short, and on the text kernel a call
 * to memchr per search cost more than the scan. A long range still goes to memchr, which is vectorised.
 */
static inline int64_t froglet_find_byte(const uint8_t *bytes, int64_t from, int64_t end, uint8_t byte) {
    if (end - from >= 256) {
        const uint8_t *hit = (const uint8_t *)memchr(bytes + from, byte, (size_t)(end - from));
        return hit == NULL ? -1 : (int64_t)(hit - bytes);
    }
#if defined(__BYTE_ORDER__) && __BYTE_ORDER__ == __ORDER_LITTLE_ENDIAN__
    const uint64_t ones = 0x0101010101010101ull;
    const uint64_t pattern = ones * byte;
    while (end - from >= 8) {
        uint64_t word;
        memcpy(&word, bytes + from, sizeof word);
        word ^= pattern;
        uint64_t found = (word - ones) & ~word & (ones << 7);
        if (found != 0)
            return from + (__builtin_ctzll(found) >> 3);
        from += 8;
    }
#endif
    for (; from < end; from++) {
        if (bytes[from] == byte)
            return from;
    }
    return -1;
}

/*
 * The first position at or after `from` where `needle` occurs, or -1: string.IndexOf(needle,
 * StringComparison.Ordinal), under which the empty string occurs at the start. A wide needle cannot occur in
 * a narrow string at all, because it holds a unit no byte can.
 */
static inline int64_t froglet_text_find(const FrogletString *haystack, const FrogletString *needle, int64_t from) {
    if (needle->length == 0)
        return from <= haystack->length ? from : -1;
    if (needle->length > haystack->length - from)
        return -1;
    if (needle->wide && !haystack->wide)
        return -1;
    int64_t last = haystack->length - needle->length;
#if defined(__BYTE_ORDER__) && __BYTE_ORDER__ == __ORDER_LITTLE_ENDIAN__
    /*
     * The common case — a short needle in a one-byte string — eight bytes at a time: every position holding
     * the needle's first unit is flagged with the zero-byte test, and each is checked with one masked 8-byte
     * compare while the haystack has eight bytes left there. The test can flag a byte that does not match
     * just above one that does, but every flag is checked, so a false one only costs a compare. On the text
     * kernel this halved what a search cost.
     */
    if (!haystack->wide && !needle->wide && needle->length <= 8) {
        const uint8_t *bytes = froglet_text_bytes(haystack);
        const uint8_t *search = froglet_text_bytes(needle);
        int64_t count = needle->length;
        int64_t length = haystack->length;
        /* One load when the needle has eight readable bytes — a pooled block, a stack buffer and a literal
         * are all rounded up to them, and a view knows how many of its literal's follow it. */
        uint64_t mask = count == 8 ? ~(uint64_t)0 : (((uint64_t)1 << (count * 8)) - 1);
        uint64_t wanted = 0;
        if (needle->capacity >= 8) {
            memcpy(&wanted, search, sizeof wanted);
        } else {
            for (int64_t index = 0; index < count; index++)
                wanted |= (uint64_t)search[index] << (index * 8);
        }
        wanted &= mask;
        const uint64_t ones = 0x0101010101010101ull;
        const uint64_t pattern = ones * search[0];
        int64_t position = from;
        for (; position + 8 <= length; position += 8) {
            uint64_t word;
            memcpy(&word, bytes + position, sizeof word);
            uint64_t different = word ^ pattern;
            uint64_t flags = (different - ones) & ~different & (ones << 7);
            while (flags != 0) {
                int64_t candidate = position + (__builtin_ctzll(flags) >> 3);
                flags &= flags - 1;
                if (candidate > last)
                    return -1;
                if (candidate + 8 <= length) {
                    uint64_t there;
                    memcpy(&there, bytes + candidate, sizeof there);
                    if ((there & mask) == wanted)
                        return candidate;
                } else {
                    int64_t matched = 0;
                    while (matched < count && bytes[candidate + matched] == search[matched])
                        matched++;
                    if (matched == count)
                        return candidate;
                }
            }
        }
        for (; position <= last; position++) {
            if (bytes[position] != search[0])
                continue;
            int64_t matched = 1;
            while (matched < count && bytes[position + matched] == search[matched])
                matched++;
            if (matched == count)
                return position;
        }
        return -1;
    }
#endif
    if (!haystack->wide) {
        const uint8_t *bytes = froglet_text_bytes(haystack);
        const uint8_t *search = froglet_text_bytes(needle);
        int64_t count = needle->length;
        for (int64_t position = from; position <= last; position++) {
            position = froglet_find_byte(bytes, position, last + 1, search[0]);
            if (position < 0)
                return -1;
            int64_t matched = 1;
            while (matched < count && bytes[position + matched] == search[matched])
                matched++;
            if (matched == count)
                return position;
        }
        return -1;
    }
    uint16_t first = froglet_text_unit(needle, 0);
    const uint16_t *units = froglet_text_wide_units(haystack);
    for (int64_t position = from; position <= last; position++) {
        if (units[position] == first &&
                froglet_text_region_equal(haystack, position + 1, needle, 1, needle->length - 1))
            return position;
    }
    return -1;
}

static inline int64_t froglet_text_index_of(FrogletValue value, FrogletValue search) {
    return froglet_text_find(froglet_as_text(value), froglet_as_text(search), 0);
}

static inline bool froglet_text_contains(FrogletValue value, FrogletValue search) {
    return froglet_text_find(froglet_as_text(value), froglet_as_text(search), 0) >= 0;
}

static inline bool froglet_text_starts_with(FrogletValue value, FrogletValue prefix) {
    const FrogletString *a = froglet_as_text(value);
    const FrogletString *b = froglet_as_text(prefix);
    return b->length <= a->length && froglet_text_region_equal(a, 0, b, 0, b->length);
}

static inline bool froglet_text_ends_with(FrogletValue value, FrogletValue suffix) {
    const FrogletString *a = froglet_as_text(value);
    const FrogletString *b = froglet_as_text(suffix);
    return b->length <= a->length && froglet_text_region_equal(a, a->length - b->length, b, 0, b->length);
}

static inline int64_t froglet_text_length(FrogletValue value) { return froglet_as_text(value)->length; }

/*
 * Reading a String out of a dynamic value: the kind is checked, as froglet_unbox_i64 checks an Int, and the
 * value itself is the string — the same 16 bytes, borrowed from the slot it was read from.
 */
static inline FrogletValue froglet_unbox_text(FrogletValue value, FrogletStatus *status) {
    if (value.kind != FROGLET_STRING) {
        froglet_fail(status, FROGLET_KIND_MISMATCH, "A Froglet value of the wrong kind reached a typed slot.");
        return froglet_text_empty();
    }
    return value;
}

/*
 * A String member's String argument, checked when it arrived in a dynamic slot: FLET3002 with the virtual
 * machine's own message when it is not a string.
 */
static inline bool froglet_text_require(FrogletValue value, const char *message, FrogletStatus *status) {
    if (value.kind == FROGLET_STRING)
        return true;
    froglet_fail(status, FROGLET_NATIVE_ARGUMENT, message);
    return false;
}

/*
 * `+` on two values whose kinds are only known at runtime. Two strings concatenate, as on the virtual
 * machine; anything else is the dynamic arithmetic, with its FLET2001 for a string beside a number.
 */
static inline FrogletValue froglet_dyn_add_text(FrogletValue left, FrogletValue right, FrogletStatus *status) {
    if (left.kind == FROGLET_STRING && right.kind == FROGLET_STRING)
        return froglet_text_concat(left, right, NULL, status);
    return froglet_dyn_add(left, right, status);
}

/* ------------------------------------------------------------------------------------------------------
 * print: the display string of each value, separated by spaces, then a newline, on standard output.
 * ------------------------------------------------------------------------------------------------------ */

static inline void froglet_print_space(void) { fputc(' ', stdout); }

static inline void froglet_print_end(void) { fputc('\n', stdout); }

static inline void froglet_print_null(void) { fputs("null", stdout); }

static inline void froglet_print_bool(bool value) { fputs(value ? "true" : "false", stdout); }

static inline void froglet_print_i64(int64_t value) {
    char buffer[24];
    int start = froglet_format_i64(value, buffer);
    fwrite(buffer + start, 1, (size_t)(24 - start), stdout);
}

/*
 * A string as UTF-8, which is how .NET's console writer encodes it: a surrogate pair becomes its code point,
 * and a lone surrogate the replacement character U+FFFD, as the encoder's default fallback writes it.
 */
static inline void froglet_print_text(FrogletValue value) {
    const FrogletString *text = froglet_as_text(value);
    /* Cut as its display string is: see froglet_text_display. */
    int64_t length = text->length <= FROGLET_DISPLAY_LIMIT ? text->length : froglet_text_display_prefix(text);
    for (int64_t index = 0; index < length; index++) {
        uint32_t point = froglet_text_unit(text, index);
        if (point >= 0xD800u && point <= 0xDBFFu && index + 1 < length) {
            uint32_t low = froglet_text_unit(text, index + 1);
            if (low >= 0xDC00u && low <= 0xDFFFu) {
                point = 0x10000u + ((point - 0xD800u) << 10) + (low - 0xDC00u);
                index++;
            }
        }
        if (point >= 0xD800u && point <= 0xDFFFu)
            point = 0xFFFDu;
        if (point < 0x80u) {
            fputc((int)point, stdout);
        } else if (point < 0x800u) {
            fputc((int)(0xC0u | (point >> 6)), stdout);
            fputc((int)(0x80u | (point & 0x3Fu)), stdout);
        } else if (point < 0x10000u) {
            fputc((int)(0xE0u | (point >> 12)), stdout);
            fputc((int)(0x80u | ((point >> 6) & 0x3Fu)), stdout);
            fputc((int)(0x80u | (point & 0x3Fu)), stdout);
        } else {
            fputc((int)(0xF0u | (point >> 18)), stdout);
            fputc((int)(0x80u | ((point >> 12) & 0x3Fu)), stdout);
            fputc((int)(0x80u | ((point >> 6) & 0x3Fu)), stdout);
            fputc((int)(0x80u | (point & 0x3Fu)), stdout);
        }
    }
    if (length < text->length)
        fputs("<output-limit>", stdout);
}

/* ------------------------------------------------------------------------------------------------------
 * The String members that build: substring, trim, replace, toUpper and toLower.
 * ------------------------------------------------------------------------------------------------------ */

/*
 * substring(start) and substring(start, length), with the virtual machine's checks: each argument an Int in
 * [0, int.MaxValue], the start within the string and the range inside it, or FLET3002. The whole string is
 * the string itself, as .NET's Substring returns `this`.
 */
static inline FrogletValue froglet_text_substring(FrogletValue value, int64_t start, bool has_length, int64_t length,
        FrogletTextBuffer *into, FrogletStatus *status) {
    FrogletString *text = froglet_as_text(value);
    if (start < 0 || start > INT32_MAX || start > text->length) {
        froglet_fail(status, FROGLET_NATIVE_ARGUMENT, "substring start must be within the String bounds.");
        return froglet_null();
    }
    if (!has_length) {
        length = text->length - start;
    } else if (length < 0 || length > INT32_MAX || length > text->length - start) {
        froglet_fail(status, FROGLET_NATIVE_ARGUMENT, "substring length must remain within the String bounds.");
        return froglet_null();
    }
    if (start == 0 && length == text->length)
        return froglet_text_share(value, into, status);
    return froglet_text_range(text, start, length, into, status);
}

/*
 * char.IsWhiteSpace, which is what string.Trim() trims: the Unicode White_Space characters of the Basic
 * Multilingual Plane. A test compares this against .NET for all 65 536 code units.
 */
static inline bool froglet_is_white_space(uint16_t unit) {
    if (unit <= 0xFFu)
        return unit == 0x20u || (unit >= 0x09u && unit <= 0x0Du) || unit == 0x85u || unit == 0xA0u;
    return unit == 0x1680u || (unit >= 0x2000u && unit <= 0x200Au) || unit == 0x2028u || unit == 0x2029u ||
        unit == 0x202Fu || unit == 0x205Fu || unit == 0x3000u;
}

/* string.Trim(): the string itself when there is nothing to trim. */
static inline FrogletValue froglet_text_trim(FrogletValue value, FrogletTextBuffer *into, FrogletStatus *status) {
    FrogletString *text = froglet_as_text(value);
    int64_t start = 0;
    int64_t end = text->length;
    while (start < end && froglet_is_white_space(froglet_text_unit(text, start)))
        start++;
    while (end > start && froglet_is_white_space(froglet_text_unit(text, end - 1)))
        end--;
    if (start == 0 && end == text->length)
        return froglet_text_share(value, into, status);
    return froglet_text_range(text, start, end - start, into, status);
}

/*
 * string.Replace(search, replacement, StringComparison.Ordinal): every occurrence, left to right, none
 * overlapping. The search must not be empty, or FLET3002 as on the virtual machine. The string itself when
 * there is nothing to replace.
 */
static inline FrogletValue froglet_text_replace(FrogletValue value, FrogletValue search, FrogletValue replacement,
        FrogletTextBuffer *into, FrogletStatus *status) {
    FrogletString *text = froglet_as_text(value);
    FrogletString *old_text = froglet_as_text(search);
    FrogletString *new_text = froglet_as_text(replacement);
    if (old_text->length == 0) {
        froglet_fail(status, FROGLET_NATIVE_ARGUMENT, "replace expects two Strings and a non-empty search value.");
        return froglet_null();
    }
    /* The positions of the first matches are kept, so a string with a few of them is searched once. */
    int64_t found[16];
    int64_t matches = 0;
    int64_t resume = -1;
    for (int64_t at = froglet_text_find(text, old_text, 0); at >= 0;
            at = froglet_text_find(text, old_text, at + old_text->length)) {
        if (matches < 16)
            found[matches] = at;
        else if (resume < 0)
            resume = at;
        matches++;
    }
    if (matches == 0)
        return froglet_text_share(value, into, status);

    int64_t length = text->length + matches * (new_text->length - old_text->length);
    if (length > FROGLET_TEXT_MAX_LENGTH) {
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A Froglet string would exceed the longest string.");
        return froglet_null();
    }
    if (length == 0)
        return froglet_text_empty();
    FrogletString *result = froglet_text_allocate_in(length, text->wide | new_text->wide, into, status);
    if (result == NULL)
        return froglet_null();
    int64_t read = 0;
    int64_t written = 0;
    for (int64_t match = 0; match < matches; match++) {
        int64_t at = match < 16 ? found[match] : match == 16 ? resume : froglet_text_find(text, old_text, read);
        froglet_text_copy(result, written, text, read, at - read);
        written += at - read;
        froglet_text_copy(result, written, new_text, 0, new_text->length);
        written += new_text->length;
        read = at + old_text->length;
    }
    froglet_text_copy(result, written, text, read, text->length - read);
    result->length = length;
    /* Removing every match may have removed every unit above 0xFF. */
    froglet_text_canonicalise(result);
    return froglet_from_text(result);
}

/*
 * One run of a case mapping: code points `first`, `first + stride`, ... up to `last` map to themselves plus
 * `delta`. The tables are generated by the compiler from the .NET runtime it runs on — the same runtime
 * whose ToUpperInvariant and ToLowerInvariant the virtual machine calls — so the two agree on every code
 * point rather than on the ones somebody thought to test.
 */
typedef struct FrogletCaseRange {
    uint32_t first;
    uint32_t last;
    int32_t delta;
    uint32_t stride;
} FrogletCaseRange;

typedef struct FrogletCaseMap {
    /* The mapping of every code unit up to 0xFF, which a narrow string's loop reads directly. */
    const uint16_t *latin1;
    /* Every mapped code point, as sorted runs, for the rest. */
    const FrogletCaseRange *ranges;
    int32_t range_count;
} FrogletCaseMap;

static inline uint32_t froglet_case_map_point(const FrogletCaseMap *map, uint32_t point) {
    if (point <= 0xFFu)
        return map->latin1[point];
    int32_t low = 0;
    int32_t high = map->range_count - 1;
    while (low <= high) {
        int32_t middle = (low + high) / 2;
        const FrogletCaseRange *range = &map->ranges[middle];
        if (point < range->first) {
            high = middle - 1;
        } else if (point > range->last) {
            low = middle + 1;
        } else {
            return (point - range->first) % range->stride == 0 ? (uint32_t)((int32_t)point + range->delta) : point;
        }
    }
    return point;
}

/*
 * ToUpperInvariant or ToLowerInvariant. Invariant casing maps one code point to one code point of the same
 * UTF-16 length, so the result has the source's length; a surrogate pair is mapped as the code point it
 * encodes, and a lone surrogate maps to itself. A string held only by the caller, whose form the mapping
 * keeps, is rewritten where it is.
 */
static inline FrogletValue froglet_text_change_case(FrogletValue value, bool owned, const FrogletCaseMap *map,
        FrogletTextBuffer *into, FrogletStatus *status) {
    FrogletString *text = froglet_as_text(value);
    int64_t length = text->length;
    if (!text->wide) {
        const uint8_t *bytes = froglet_text_bytes(text);
        const uint16_t *latin1 = map->latin1;
        /*
         * Straight into where the result goes: the string itself when the caller gives up the only count of
         * it — after a scan, since a unit mapped out of the byte range (ÿ and µ uppercase) needs the two-byte
         * form and the source would already be overwritten — or a new string in one pass otherwise, started
         * over in the two-byte form if a unit leaves the byte range. Two passes and a variable-length memcpy
         * cost a five-letter word ten nanoseconds on the text kernel.
         */
        bool in_place = owned && text->references == 1;
        uint16_t changed = 0;
        uint16_t above = 0;
        FrogletString *target = text;
        if (in_place) {
            for (int64_t index = 0; index < length; index++) {
                uint16_t mapped = latin1[bytes[index]];
                changed |= (uint16_t)(mapped ^ bytes[index]);
                above |= (uint16_t)(mapped & 0xFF00u);
            }
            if (above == 0 && changed != 0) {
                for (int64_t index = 0; index < length; index++)
                    froglet_text_bytes(text)[index] = (uint8_t)latin1[bytes[index]];
                text->hash = 0;
            }
            if (above == 0)
                return value;
        } else {
            target = froglet_text_allocate_in(length, 0, into, status);
            if (target == NULL)
                return owned ? value : froglet_null();
            uint8_t *out = froglet_text_bytes(target);
            for (int64_t index = 0; index < length; index++) {
                uint16_t mapped = latin1[bytes[index]];
                changed |= (uint16_t)(mapped ^ bytes[index]);
                above |= (uint16_t)(mapped & 0xFF00u);
                out[index] = (uint8_t)mapped;
            }
            if (above == 0 && changed != 0) {
                target->length = length;
                if (owned)
                    froglet_release(&value);
                return froglet_from_text(target);
            }
            bool reuse = target->on_stack;
            if (!reuse)
                froglet_release_text(target);
            if (above == 0) {
                /* Nothing changed: the string itself, or a copy of it if it lives on a stack. */
                FrogletValue same = froglet_text_share(value, reuse ? into : NULL, status);
                if (owned)
                    froglet_release(&value);
                return same;
            }
        }
        FrogletString *wide = froglet_text_allocate_in(length, 1, in_place ? NULL : into, status);
        if (wide == NULL)
            return owned ? value : froglet_null();
        uint16_t *units = froglet_text_wide_units(wide);
        for (int64_t index = 0; index < length; index++)
            units[index] = latin1[bytes[index]];
        wide->length = length;
        if (owned)
            froglet_release(&value);
        return froglet_from_text(wide);
    }

    const uint16_t *units = froglet_text_wide_units(text);
    FrogletString *target = froglet_text_allocate_in(length, 1, into, status);
    if (target == NULL)
        return owned ? value : froglet_null();
    uint16_t *out = froglet_text_wide_units(target);
    bool changed = false;
    for (int64_t index = 0; index < length; index++) {
        uint16_t unit = units[index];
        if (unit >= 0xD800u && unit <= 0xDBFFu && index + 1 < length &&
                units[index + 1] >= 0xDC00u && units[index + 1] <= 0xDFFFu) {
            uint32_t point = 0x10000u + (((uint32_t)unit - 0xD800u) << 10) + ((uint32_t)units[index + 1] - 0xDC00u);
            uint32_t mapped = froglet_case_map_point(map, point);
            /* Invariant casing never moves a code point across the planes; a table that did would be a
             * table this runtime cannot honour, and the compiler refuses to emit one. */
            mapped -= 0x10000u;
            out[index] = (uint16_t)(0xD800u + (mapped >> 10));
            out[index + 1] = (uint16_t)(0xDC00u + (mapped & 0x3FFu));
            changed |= out[index] != unit || out[index + 1] != units[index + 1];
            index++;
            continue;
        }
        /* A lone surrogate is not a code point and maps to itself. */
        uint16_t mapped = (unit >= 0xD800u && unit <= 0xDFFFu) ? unit : (uint16_t)froglet_case_map_point(map, unit);
        out[index] = mapped;
        changed |= mapped != unit;
    }
    target->length = length;
    if (!changed) {
        if (!target->on_stack)
            froglet_release_text(target);
        FrogletValue same = froglet_text_share(value, NULL, status);
        if (owned)
            froglet_release(&value);
        return same;
    }
    froglet_text_canonicalise(target);
    if (owned)
        froglet_release(&value);
    return froglet_from_text(target);
}

/* ------------------------------------------------------------------------------------------------------
 * Maps.
 *
 * A compact ordered table, as CPython's dict and the virtual machine's FletOrderedTable are: the entries in
 * one dense array in insertion order, which is what iteration walks, and a sparse index of entry positions
 * that a key's hash probes into. Removal leaves a tombstone in the entries and a marker in the index, so it
 * costs one probe; trailing tombstones are trimmed at once, and the table compacts when they outnumber the
 * live entries, or when an insertion finds the entries full and at least a quarter of them dead.
 *
 * The rules a program can observe are the virtual machine's, rule for rule: insertion order, an existing key
 * keeps its position when its value is replaced, every store moves the version (a replaced value included),
 * a removal moves it only when the key was there, a clear only when the map was not empty, and compaction
 * never moves it. Iteration compares versions, so a map changed under a `for` fails with FLET2504.
 *
 * Keys and values are held by type: an Int key is an int64_t, a String key a FrogletValue that holds a count,
 * and the same for values, with Float and Bool values as their scalars. Each entry starts with its key's hash,
 * zero for a tombstone. The compiler emits one entry struct per map type and a definition giving the offsets,
 * so generated code reads a value by name and the runtime finds it by offset.
 * ------------------------------------------------------------------------------------------------------ */

typedef struct FrogletMapDef {
    const char *name;
    /* FROGLET_INTEGER or FROGLET_STRING. */
    uint8_t key_kind;
    /* FROGLET_INTEGER, FROGLET_FLOAT, FROGLET_BOOL or FROGLET_STRING. */
    uint8_t value_kind;
    uint16_t entry_size;
    uint16_t key_offset;
    uint16_t value_offset;
} FrogletMapDef;

typedef struct FrogletMap {
    /* First, at offset zero, as in every cell. */
    int32_t references;
    int32_t version;
    /* Live entries: the map's length. */
    int64_t count;
    /* Entry slots handed out, live and dead: the prefix of `entries` iteration and compaction scan. */
    int64_t used;
    int64_t capacity;
    /* One block: `capacity` entries, then the index. */
    char *entries;
    int32_t *index;
    /* The index's size minus one; the size is a power of two, twice the capacity. Zero before the first
     * insertion, when there is no block at all. */
    int64_t index_mask;
    /* Index slots that are not empty — live entries and removal markers — so markers can never fill it. */
    int64_t index_filled;
    const FrogletMapDef *definition;
} FrogletMap;

#define FROGLET_MAP_EMPTY (-1)
#define FROGLET_MAP_DELETED (-2)

static inline FrogletMap *froglet_as_map(FrogletValue value) { return (FrogletMap *)value.payload.reference; }

static inline char *froglet_map_entry(const FrogletMap *map, int64_t slot) {
    return map->entries + (size_t)slot * map->definition->entry_size;
}

/*
 * The same with the definition passed in. Generated code always knows its map's definition statically, and
 * handing it over lets clang fold the entry size and the offsets into constants instead of reloading them
 * through the map on every probe — on the map-int kernel, most of what a lookup cost.
 */
static inline char *froglet_map_entry_of(const FrogletMap *map, const FrogletMapDef *definition, int64_t slot) {
    return map->entries + (size_t)slot * definition->entry_size;
}

static inline uint32_t froglet_map_entry_hash(const FrogletMap *map, int64_t slot) {
    uint32_t hash;
    memcpy(&hash, froglet_map_entry(map, slot), sizeof hash);
    return hash;
}

/*
 * The hash of an Int key: Fibonacci hashing, the high half of the key times 2^64 over the golden ratio. Keys
 * a program uses are often small and dense; the multiplication spreads them over the low bits the index
 * reads. The top bit is set, as froglet_hash_finish sets it.
 */
static inline uint32_t froglet_hash_i64(int64_t key) {
    return (uint32_t)(((uint64_t)key * 0x9E3779B97F4A7C15ull) >> 32) | 0x80000000u;
}

/* A new, empty map with a count of one; its storage is allocated on the first insertion. */
static inline FrogletValue froglet_map_new(const FrogletMapDef *definition, FrogletStatus *status) {
    size_t size = sizeof(FrogletMap);
    int32_t pool_class = froglet_pool_class(size);
    FrogletMap *map;
    if (pool_class < FROGLET_POOL_CLASSES && froglet_pool[pool_class] != NULL) {
        FrogletRecord *cell = froglet_pool[pool_class];
        froglet_pool[pool_class] = cell->header.pool_next;
        froglet_pool_depth[pool_class]--;
        map = (FrogletMap *)(void *)cell;
        FROGLET_ON_REUSE();
    } else {
        map = (FrogletMap *)malloc(size);
        if (map == NULL) {
            froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A Froglet map could not be allocated.");
            return froglet_null();
        }
        FROGLET_ON_ALLOCATE(size);
    }
    FROGLET_ON_LIVE();
    map->references = 1;
    map->version = 0;
    map->count = 0;
    map->used = 0;
    map->capacity = 0;
    map->entries = NULL;
    map->index = NULL;
    map->index_mask = 0;
    map->index_filled = 0;
    map->definition = definition;
    FrogletValue value = froglet_null();
    value.payload.reference = map;
    value.kind = FROGLET_MAP;
    return value;
}

/* Moves the version on, wrapping as .NET's unchecked Version++ does. */
static inline void froglet_map_touch(FrogletMap *map) {
    map->version = (int32_t)((uint32_t)map->version + 1u);
}

static inline FrogletValue *froglet_map_key_value(const FrogletMap *map, int64_t slot) {
    return (FrogletValue *)(void *)(froglet_map_entry(map, slot) + map->definition->key_offset);
}

static inline FrogletValue *froglet_map_value_value(const FrogletMap *map, int64_t slot) {
    return (FrogletValue *)(void *)(froglet_map_entry(map, slot) + map->definition->value_offset);
}

/* Drops what an entry holds and makes it a tombstone. */
static inline void froglet_map_clear_entry(FrogletMap *map, int64_t slot) {
    if (map->definition->key_kind == FROGLET_STRING)
        froglet_release(froglet_map_key_value(map, slot));
    if (map->definition->value_kind == FROGLET_STRING)
        froglet_release(froglet_map_value_value(map, slot));
    memset(froglet_map_entry(map, slot), 0, map->definition->entry_size);
}

/* Rebuilds the index from the live entries, which clears every removal marker. */
static inline void froglet_map_reindex(FrogletMap *map) {
    memset(map->index, 0xFF, (size_t)(map->index_mask + 1) * sizeof(int32_t));
    for (int64_t slot = 0; slot < map->used; slot++) {
        uint32_t hash = froglet_map_entry_hash(map, slot);
        if (hash == 0)
            continue;
        size_t position = hash & (size_t)map->index_mask;
        while (map->index[position] != FROGLET_MAP_EMPTY)
            position = (position + 1) & (size_t)map->index_mask;
        map->index[position] = (int32_t)slot;
    }
    map->index_filled = map->count;
}

/* Closes the gaps tombstones leave, keeping the order; never a change a program can see, so no version. */
static inline void froglet_map_compact(FrogletMap *map) {
    size_t size = map->definition->entry_size;
    int64_t write = 0;
    for (int64_t read = 0; read < map->used; read++) {
        if (froglet_map_entry_hash(map, read) == 0)
            continue;
        if (read != write)
            memcpy(froglet_map_entry(map, write), froglet_map_entry(map, read), size);
        write++;
    }
    if (write < map->used)
        memset(froglet_map_entry(map, write), 0, (size_t)(map->used - write) * size);
    map->used = write;
    froglet_map_reindex(map);
}

/* Moves the entries into a block for `capacity` of them, compacted, with an index twice that size. */
static inline bool froglet_map_resize(FrogletMap *map, int64_t capacity, FrogletStatus *status) {
    size_t size = map->definition->entry_size;
    if (capacity > (int64_t)(INT32_MAX / 2)) {
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A Froglet map could not grow.");
        return false;
    }
    size_t entry_bytes = (size_t)capacity * size;
    size_t index_bytes = (size_t)capacity * 2 * sizeof(int32_t);
    char *block = (char *)calloc(1, entry_bytes + index_bytes);
    if (block == NULL) {
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A Froglet map could not grow.");
        return false;
    }
    FROGLET_ON_ALLOCATE(entry_bytes + index_bytes);
    int64_t write = 0;
    for (int64_t read = 0; read < map->used; read++) {
        if (froglet_map_entry_hash(map, read) == 0)
            continue;
        memcpy(block + (size_t)write * size, froglet_map_entry(map, read), size);
        write++;
    }
    free(map->entries);
    map->entries = block;
    map->index = (int32_t *)(void *)(block + entry_bytes);
    map->capacity = capacity;
    map->used = write;
    map->index_mask = capacity * 2 - 1;
    froglet_map_reindex(map);
    return true;
}

/* Makes room for one more entry: compacting when a quarter of the entries are dead, growing otherwise. */
static inline bool froglet_map_reserve_one(FrogletMap *map, FrogletStatus *status) {
    if (map->used < map->capacity && (map->index_filled + 1) * 4 < (map->index_mask + 1) * 3)
        return true;
    if (map->capacity == 0)
        return froglet_map_resize(map, 8, status);
    int64_t dead = map->used - map->count;
    if (dead > 0 && dead * 4 >= map->used) {
        froglet_map_compact(map);
        return true;
    }
    if (map->used < map->capacity) {
        /* Room in the entries but the index is crowded with removal markers: sweep them. */
        froglet_map_reindex(map);
        return true;
    }
    return froglet_map_resize(map, map->capacity * 2, status);
}

static inline bool froglet_map_key_matches(const FrogletMap *map, const FrogletMapDef *definition, int64_t slot,
        uint32_t hash, int64_t key) {
    const char *entry = froglet_map_entry_of(map, definition, slot);
    uint32_t stored;
    memcpy(&stored, entry, sizeof stored);
    if (stored != hash)
        return false;
    int64_t candidate;
    memcpy(&candidate, entry + definition->key_offset, sizeof candidate);
    return candidate == key;
}

static inline bool froglet_map_text_key_matches(const FrogletMap *map, const FrogletMapDef *definition,
        int64_t slot, uint32_t hash, const FrogletString *key) {
    const char *entry = froglet_map_entry_of(map, definition, slot);
    uint32_t stored;
    memcpy(&stored, entry, sizeof stored);
    if (stored != hash)
        return false;
    FrogletValue candidate;
    memcpy(&candidate, entry + definition->key_offset, sizeof candidate);
    return froglet_text_cells_equal(froglet_as_text(candidate), key);
}

/* The entry slot holding an Int key, or -1. `definition` is the map's own. */
static inline int64_t froglet_map_find_i64(const FrogletMap *map, const FrogletMapDef *definition, int64_t key) {
    if (map->count == 0)
        return -1;
    uint32_t hash = froglet_hash_i64(key);
    size_t mask = (size_t)map->index_mask;
    const int32_t *index = map->index;
    for (size_t position = hash & mask;; position = (position + 1) & mask) {
        int32_t slot = index[position];
        if (slot == FROGLET_MAP_EMPTY)
            return -1;
        if (slot >= 0 && froglet_map_key_matches(map, definition, slot, hash, key))
            return slot;
    }
}

/* The entry slot holding a String key, or -1. */
static inline int64_t froglet_map_find_text(const FrogletMap *map, const FrogletMapDef *definition,
        FrogletValue key) {
    if (map->count == 0)
        return -1;
    FrogletString *text = froglet_as_text(key);
    uint32_t hash = froglet_text_hash(text);
    size_t mask = (size_t)map->index_mask;
    const int32_t *index = map->index;
    for (size_t position = hash & mask;; position = (position + 1) & mask) {
        int32_t slot = index[position];
        if (slot == FROGLET_MAP_EMPTY)
            return -1;
        if (slot >= 0 && froglet_map_text_key_matches(map, definition, slot, hash, text))
            return slot;
    }
}

/*
 * The entry slot for a key a store is about to write, adding the key when it is new: at the end of the
 * entries, so insertion order is kept, with its value zeroed — which for a FrogletValue is null. -1 on
 * failure. The caller writes the value and moves the version.
 */
static inline int64_t froglet_map_store_slot(FrogletMap *map, const FrogletMapDef *definition, uint32_t hash,
        int64_t integer_key, FrogletValue text_key, FrogletStatus *status) {
    bool text = definition->key_kind == FROGLET_STRING;
    if (map->count > 0) {
        size_t mask = (size_t)map->index_mask;
        for (size_t position = hash & mask;; position = (position + 1) & mask) {
            int32_t slot = map->index[position];
            if (slot == FROGLET_MAP_EMPTY)
                break;
            if (slot >= 0 && (text
                    ? froglet_map_text_key_matches(map, definition, slot, hash, froglet_as_text(text_key))
                    : froglet_map_key_matches(map, definition, slot, hash, integer_key)))
                return slot;
        }
    }
    if (!froglet_map_reserve_one(map, status))
        return -1;

    /* A new key. Its index slot is the first marker or empty slot on its probe sequence. */
    size_t position = hash & (size_t)map->index_mask;
    while (map->index[position] >= 0)
        position = (position + 1) & (size_t)map->index_mask;
    if (map->index[position] == FROGLET_MAP_EMPTY)
        map->index_filled++;
    int64_t slot = map->used++;
    map->index[position] = (int32_t)slot;
    char *entry = froglet_map_entry_of(map, definition, slot);
    memset(entry, 0, definition->entry_size);
    memcpy(entry, &hash, sizeof hash);
    if (text) {
        FrogletValue retained = froglet_retain(text_key);
        memcpy(entry + definition->key_offset, &retained, sizeof retained);
    } else {
        memcpy(entry + definition->key_offset, &integer_key, sizeof integer_key);
    }
    map->count++;
    return slot;
}

static inline int64_t froglet_map_store_slot_i64(FrogletMap *map, const FrogletMapDef *definition, int64_t key,
        FrogletStatus *status) {
    return froglet_map_store_slot(map, definition, froglet_hash_i64(key), key, froglet_null(), status);
}

static inline int64_t froglet_map_store_slot_text(FrogletMap *map, const FrogletMapDef *definition,
        FrogletValue key, FrogletStatus *status) {
    return froglet_map_store_slot(map, definition, froglet_text_hash(froglet_as_text(key)), 0, key, status);
}

/* Removes the entry at a slot `find` returned: a tombstone, a marker in the index, and the version moved. */
static inline void froglet_map_remove_slot(FrogletMap *map, int64_t slot) {
    uint32_t hash = froglet_map_entry_hash(map, slot);
    size_t position = hash & (size_t)map->index_mask;
    while (map->index[position] != (int32_t)slot)
        position = (position + 1) & (size_t)map->index_mask;
    map->index[position] = FROGLET_MAP_DELETED;
    froglet_map_clear_entry(map, slot);
    map->count--;
    while (map->used > 0 && froglet_map_entry_hash(map, map->used - 1) == 0)
        map->used--;
    if ((map->used - map->count) * 2 > map->used)
        froglet_map_compact(map);
    froglet_map_touch(map);
}

/* `remove(key)` given the slot `find` returned: whether the key was there, removed if it was. */
static inline bool froglet_map_remove(FrogletMap *map, int64_t slot) {
    if (slot < 0)
        return false;
    froglet_map_remove_slot(map, slot);
    return true;
}

/* `clear()`: everything dropped, and the version moved only when there was something to drop. */
static inline void froglet_map_clear(FrogletMap *map) {
    if (map->count == 0)
        return;
    for (int64_t slot = 0; slot < map->used; slot++) {
        if (froglet_map_entry_hash(map, slot) != 0)
            froglet_map_clear_entry(map, slot);
    }
    map->used = 0;
    map->count = 0;
    memset(map->index, 0xFF, (size_t)(map->index_mask + 1) * sizeof(int32_t));
    map->index_filled = 0;
    froglet_map_touch(map);
}

/*
 * The slot of the entry at a position in iteration order. A map with tombstones is compacted first, as the
 * virtual machine's GetKeyAt does, so a loop that does not change the map reads each position directly.
 */
static inline int64_t froglet_map_iteration_slot(FrogletMap *map, int64_t position) {
    if (map->used != map->count)
        froglet_map_compact(map);
    return position;
}

/* Frees a map whose count reached zero: what its entries hold, its block, then the cell itself. */
FROGLET_MAYBE_UNUSED static void froglet_release_map(FrogletMap *map) {
    if (map->definition->key_kind == FROGLET_STRING || map->definition->value_kind == FROGLET_STRING) {
        for (int64_t slot = 0; slot < map->used; slot++) {
            if (froglet_map_entry_hash(map, slot) != 0)
                froglet_map_clear_entry(map, slot);
        }
    }
    free(map->entries);
    FROGLET_ON_DEAD();
    int32_t pool_class = froglet_pool_class(sizeof(FrogletMap));
    if (pool_class < FROGLET_POOL_CLASSES && froglet_pool_depth[pool_class] < FROGLET_POOL_CAPACITY) {
        FrogletRecord *cell = (FrogletRecord *)(void *)map;
        cell->header.pool_next = froglet_pool[pool_class];
        froglet_pool[pool_class] = cell;
        froglet_pool_depth[pool_class]++;
    } else {
        free(map);
    }
}

/*
 * `length` on a value whose kind is only known at runtime: a string's code units, a list's or a map's
 * entries. Any other kind has no such member, the virtual machine's FLET3004.
 */
static inline int64_t froglet_dyn_length(FrogletValue value, FrogletStatus *status) {
    switch (value.kind) {
        case FROGLET_STRING:
            return froglet_as_text(value)->length;
        case FROGLET_LIST:
            return froglet_as_list(value)->count;
        case FROGLET_MAP:
            return froglet_as_map(value)->count;
        default:
            froglet_fail(status, FROGLET_NO_MEMBER, "This value has no property 'length'.");
            return 0;
    }
}

/* For froglet_truthy in froglet-rt.h: a String or a Map is true unless it is empty, as FletValue.IsTruthy says. */
static inline int64_t froglet_text_or_map_count(FrogletValue value) {
    return value.kind == FROGLET_STRING ? froglet_as_text(value)->length : froglet_as_map(value)->count;
}

FROGLET_MAYBE_UNUSED static void froglet_release_text_or_map(FrogletValue value) {
    if (value.kind == FROGLET_STRING)
        froglet_release_text(froglet_as_text(value));
    else
        froglet_release_map(froglet_as_map(value));
}

/* ------------------------------------------------------------------------------------------------------
 * List slices: `list[start:end:step]`, as the virtual machine's SliceList computes them — Python's rules.
 * ------------------------------------------------------------------------------------------------------ */

/*
 * One part of a slice that is only known at runtime: null is an omitted part, an Int is itself, anything
 * else is FLET2501, as on the virtual machine.
 */
static inline bool froglet_slice_part(FrogletValue value, bool *present, int64_t *part, FrogletStatus *status) {
    if (value.kind == FROGLET_NULL) {
        *present = false;
        *part = 0;
        return true;
    }
    if (value.kind == FROGLET_INTEGER) {
        *present = true;
        *part = froglet_as_i64(value);
        return true;
    }
    froglet_fail(status, FROGLET_LIST_INDEX, "List slice bounds must be Int values.");
    return false;
}

/*
 * Where a slice starts and how many elements it selects, with the virtual machine's rules; false with
 * FLET2506 on a zero step. Element `index` of the slice is the source's `first + index * step`.
 */
static inline bool froglet_slice_bounds(int64_t count, bool has_start, int64_t start, bool has_end, int64_t end,
        bool has_step, int64_t step, int64_t *first, int64_t *elements, FrogletStatus *status) {
    if (!has_step)
        step = 1;
    if (step == 0) {
        froglet_fail(status, FROGLET_SLICE_STEP, "A List slice step cannot be zero.");
        *first = 0;
        *elements = 0;
        return false;
    }
    if (step > 0) {
        /* Negative bounds count from the end, then both are clamped to [0, count]. */
        int64_t from = has_start ? start : 0;
        int64_t to = has_end ? end : count;
        if (has_start && from < 0)
            from += count;
        if (has_end && to < 0)
            to += count;
        from = from < 0 ? 0 : from > count ? count : from;
        to = to < 0 ? 0 : to > count ? count : to;
        *first = from;
        *elements = from >= to ? 0 : 1 + (int64_t)((uint64_t)(to - from - 1) / (uint64_t)step);
        return true;
    }
    /* Clamped to [-1, count - 1], the reverse walk's own range. */
    int64_t from = has_start ? start : count - 1;
    int64_t to = has_end ? end : -1;
    if (has_start && from < 0)
        from += count;
    if (has_end && to < 0)
        to += count;
    from = from < -1 ? -1 : from > count - 1 ? count - 1 : from;
    to = to < -1 ? -1 : to > count - 1 ? count - 1 : to;
    *first = from;
    *elements = from <= to ? 0 : 1 + (int64_t)((uint64_t)(from - to - 1) / ((uint64_t)0 - (uint64_t)step));
    return true;
}

/* A new list of the selected elements, of the source's element type. */
static inline FrogletValue froglet_list_slice(const FrogletList *source, bool has_start, int64_t start, bool has_end,
        int64_t end, bool has_step, int64_t step, FrogletStatus *status) {
    int64_t first;
    int64_t elements;
    if (!froglet_slice_bounds(source->count, has_start, start, has_end, end, has_step, step, &first, &elements,
            status))
        return froglet_null();
    if (!has_step)
        step = 1;

    FrogletValue result = froglet_list_new(source->definition, elements, status);
    if (froglet_failed(status))
        return result;
    FrogletList *list = froglet_as_list(result);
    size_t size = source->definition->element_size;
    const char *items = (const char *)source->items;
    char *out = (char *)list->items;
    if (step == 1) {
        if (elements > 0)
            memcpy(out, items + (size_t)first * size, (size_t)elements * size);
    } else {
        int64_t position = first;
        for (int64_t index = 0; index < elements; index++) {
            memcpy(out + (size_t)index * size, items + (size_t)position * size, size);
            position += step;
        }
    }
    list->count = elements;
    return result;
}

#endif /* FROGLET_RT_TEXT_H */
