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
 * The units FletCCompiler writes hold literals whose header points to units declared apart, so theirs has a pointer, and
 * so has that of an older frog's programs. A program whose cells are short (FROGLET_SHORT_CELLS, froglet-rt.h) makes every
 * string at run time, its units right after the header: sixteen bytes are enough, and most strings are as short as what
 * the other header takes more.
 */
#if defined(FROGLET_SHORT_CELLS)
#define FROGLET_SHORT_TEXT 1
#else
#define FROGLET_SHORT_TEXT 0
#endif

#if FROGLET_SHORT_TEXT
typedef struct FrogletString {
    /* As below. */
    int32_t references;
    uint32_t hash;
    int32_t length;
    uint32_t wide : 1;
    uint32_t on_stack : 1;
    /* What the units have room for, sixteen bytes each, one at least: that many can always be read. */
    uint32_t blocks : 30;
} FrogletString;
#else
/* A string's header; its code units follow it in the same block, unless it is a literal or a view of one. */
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
#endif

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

/* Where a string's units are. */
static inline void *froglet_text_units(const FrogletString *text) {
#if FROGLET_SHORT_TEXT
    return (char *)(uintptr_t)text + sizeof(FrogletString);
#else
    return text->units;
#endif
}

/* The units of a narrow string, and of a wide one. */
static inline uint8_t *froglet_text_bytes(const FrogletString *text) {
    return (uint8_t *)froglet_text_units(text);
}

static inline uint16_t *froglet_text_wide_units(const FrogletString *text) {
    return (uint16_t *)froglet_text_units(text);
}

/* How many units there is room for, in the string's form. */
static inline int64_t froglet_text_capacity(const FrogletString *text) {
#if FROGLET_SHORT_TEXT
    return ((int64_t)text->blocks * 16) >> text->wide;
#else
    return text->capacity;
#endif
}

/* The header of a new string whose units have `bytes` bytes after it, a length of zero. */
static inline void froglet_text_begin(FrogletString *text, int32_t references, size_t bytes, int wide, int on_stack) {
    text->references = references;
    text->hash = 0;
    text->length = 0;
#if FROGLET_SHORT_TEXT
    text->blocks = (uint32_t)(bytes / 16) & 0x3FFFFFFFu;
#else
    text->units = (char *)text + sizeof(FrogletString);
    text->capacity = (int32_t)(bytes >> wide);
    text->static_units = 0;
    text->spare = 0;
#endif
    text->wide = (uint8_t)wide & 1u;
    text->on_stack = (uint8_t)on_stack & 1u;
}

static inline uint16_t froglet_text_unit(const FrogletString *text, int64_t index) {
    return text->wide ? froglet_text_wide_units(text)[index] : froglet_text_bytes(text)[index];
}

/* The block a string of this capacity and form occupies: a multiple of eight like every pooled cell, or of the
 * sixteen the allocator's own blocks are. */
static inline size_t froglet_text_block_size(int64_t capacity, int wide) {
#if FROGLET_SHORT_TEXT
    size_t bytes = (size_t)capacity << wide;
    return sizeof(FrogletString) + (((bytes == 0 ? 1 : bytes) + 15u) & ~(size_t)15u);
#else
    return (sizeof(FrogletString) + ((size_t)capacity << wide) + 7u) & ~(size_t)7u;
#endif
}

/* The block `text` is. */
static inline size_t froglet_text_block_of(const FrogletString *text) {
#if FROGLET_SHORT_TEXT
    return sizeof(FrogletString) + (size_t)text->blocks * 16;
#else
    return froglet_text_block_size(text->capacity, text->wide);
#endif
}

/* The units a new string made from a number has room for beyond its own: what comes next is often appended to it.
 * FletLlvm gives such a string room in the frame, and one that has none is there to be kept. */
#define FROGLET_TEXT_SPARE (FROGLET_SHORT_TEXT ? 0 : 8)

/* A string that is static data: its header, then `UNITS`, sixteen bytes of them after it. */
#if FROGLET_SHORT_TEXT
#define FROGLET_STATIC_TEXT(LENGTH, UNITS) { FROGLET_TEXT_IMMORTAL, 0, LENGTH, 0, 0, 1 }
#else
#define FROGLET_STATIC_TEXT(LENGTH, UNITS) { FROGLET_TEXT_IMMORTAL, 0, LENGTH, UNITS, 16, 0, 0, 1, 0 }
#endif

/* The empty string. Static, so every operation that yields "" yields it without allocating. */
/* The empty string's units are sixteen bytes nothing reads, so no access to them is through a null pointer. */
#if FROGLET_SHORT_TEXT
FROGLET_MAYBE_UNUSED FROGLET_UNIT_STATE struct { FrogletString header; uint8_t units[16]; } froglet_empty_cell
    FROGLET_UNIT_STATE_INIT({ FROGLET_STATIC_TEXT(0, froglet_empty_cell.units), { 0 } });
#define froglet_empty_text froglet_empty_cell.header
#else
FROGLET_MAYBE_UNUSED FROGLET_UNIT_STATE uint8_t froglet_empty_units[16];
FROGLET_MAYBE_UNUSED FROGLET_UNIT_STATE FrogletString froglet_empty_text
    FROGLET_UNIT_STATE_INIT(FROGLET_STATIC_TEXT(0, froglet_empty_units));
#endif

static inline FrogletValue froglet_text_empty(void) {
    froglet_empty_text.references++;
    return froglet_from_text(&froglet_empty_text);
}

/*
 * A new string with room for `capacity` units of the given form, a count of one and a length of zero. The
 * block is rounded up (froglet_text_block_size) and the capacity grows to fill it, so the slack a short string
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
        froglet_pool[pool_class] = *froglet_pool_link(cell);
        froglet_pool_depth[pool_class]--;
        text = (FrogletString *)(void *)cell;
        FROGLET_ON_REUSE();
    } else {
        text = (FrogletString *)froglet_mem_alloc(froglet_pool_bytes(size));
        if (text == NULL) {
            froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A Froglet string could not be allocated.");
            return NULL;
        }
        FROGLET_ON_ALLOCATE(size);
    }
    FROGLET_ON_LIVE();
    FROGLET_ON_BORN(text, "String");
    froglet_text_begin(text, 1, size - sizeof(FrogletString), wide, 0);
    return text;
}

/*
 * Room for a string in the frame of the function that builds it. The compiler gives one to an operation whose
 * result it has proven does not escape — read by String members, comparisons, concatenation or map lookups,
 * and dead before the operation runs again — so that string never touches the heap. A string that does not
 * fit goes to the heap as usual; both are released the same way, and releasing one here does nothing, since
 * its count starts at FROGLET_TEXT_IMMORTAL like a literal's.
 */
#define FROGLET_TEXT_BUFFER_BYTES (FROGLET_SHORT_TEXT ? 96 : 72)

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
        froglet_text_begin(text, FROGLET_TEXT_IMMORTAL, FROGLET_TEXT_BUFFER_BYTES, wide, 1);
        return text;
    }
    return froglet_text_allocate(capacity, wide, status);
}

/* Hands a string's block back: to its pool class, or to the system past the cap. */
FROGLET_MAYBE_UNUSED static void froglet_release_text(FrogletString *text) {
    FROGLET_ON_DEAD();
    FROGLET_ON_DIED(text);
    size_t size = froglet_text_block_of(text);
    int32_t pool_class = froglet_pool_class(size);
    if (pool_class < FROGLET_POOL_CLASSES && froglet_pool_depth[pool_class] < froglet_pool_capacity) {
        FrogletRecord *cell = (FrogletRecord *)(void *)text;
        *froglet_pool_link(cell) = froglet_pool[pool_class];
        froglet_pool[pool_class] = cell;
        froglet_pool_depth[pool_class]++;
    } else {
        froglet_mem_free(text);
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
#if !FROGLET_SHORT_TEXT
    text->capacity *= 2;
#endif
    text->wide = 0;
}

/*
 * memcpy for the short copies strings are mostly made of. A variable-length memcpy is a library call, and on
 * the text kernel those calls were a sixth of the time; sixteen, eight or four bytes at a time, the last ones
 * overlapping those before, are a few loads and stores and no loop for most.
 */
static inline void froglet_copy_bytes(void *target, const void *source, size_t count) {
    unsigned char *to = (unsigned char *)target;
    const unsigned char *from = (const unsigned char *)source;
    if (count >= 16) {
        if (count > 64) {
            memcpy(to, from, count);
            return;
        }
        for (size_t offset = 0; offset + 16 < count; offset += 16)
            memcpy(to + offset, from + offset, 16);
        memcpy(to + count - 16, from + count - 16, 16);
    } else if (count >= 8) {
        memcpy(to, from, 8);
        memcpy(to + count - 8, from + count - 8, 8);
    } else if (count >= 4) {
        memcpy(to, from, 4);
        memcpy(to + count - 4, from + count - 4, 4);
    } else if (count > 0) {
        /* One, two or three: the first, the middle and the last. */
        to[0] = from[0];
        to[count >> 1] = from[count >> 1];
        to[count - 1] = from[count - 1];
    }
}

/* Whether `count` bytes are the same, as froglet_copy_bytes copies them: what is compared is mostly short too. */
static inline bool froglet_same_bytes(const void *left, const void *right, size_t count) {
    const unsigned char *a = (const unsigned char *)left;
    const unsigned char *b = (const unsigned char *)right;
    if (count >= 8) {
        uint64_t x, y;
        if (count > 32)
            return memcmp(a, b, count) == 0;
        for (size_t offset = 0; offset + 8 < count; offset += 8) {
            memcpy(&x, a + offset, 8);
            memcpy(&y, b + offset, 8);
            if (x != y)
                return false;
        }
        memcpy(&x, a + count - 8, 8);
        memcpy(&y, b + count - 8, 8);
        return x == y;
    }
    if (count >= 4) {
        uint32_t x, y, z, t;
        memcpy(&x, a, 4);
        memcpy(&y, b, 4);
        memcpy(&z, a + count - 4, 4);
        memcpy(&t, b + count - 4, 4);
        return ((x ^ y) | (z ^ t)) == 0;
    }
    return count == 0 || ((a[0] ^ b[0]) | (a[count >> 1] ^ b[count >> 1]) | (a[count - 1] ^ b[count - 1])) == 0;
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
#if !FROGLET_SHORT_TEXT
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
#endif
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
    FrogletString *text = froglet_text_allocate_in(length + FROGLET_TEXT_SPARE, 0, into, status);
    if (text == NULL)
        return froglet_null();
    memcpy(froglet_text_bytes(text), buffer + start, (size_t)length);
    text->length = length;
    return froglet_from_text(text);
}

FROGLET_MAYBE_UNUSED FROGLET_UNIT_STATE struct { FrogletString header; uint8_t units[16]; } froglet_true_text
    FROGLET_UNIT_STATE_INIT({ FROGLET_STATIC_TEXT(4, froglet_true_text.units), { 't', 'r', 'u', 'e' } });
FROGLET_MAYBE_UNUSED FROGLET_UNIT_STATE struct { FrogletString header; uint8_t units[16]; } froglet_false_text
    FROGLET_UNIT_STATE_INIT({ FROGLET_STATIC_TEXT(5, froglet_false_text.units), { 'f', 'a', 'l', 's', 'e' } });

/*
 * A Float's display string, as .NET's double.ToString("G", CultureInfo.InvariantCulture) writes it — which is
 * what FletValue displays: the shortest decimal that reads back as the same double (.NET Core 3.0 and later),
 * laid out the way "G" lays it out. Returns the length written into `out`, at most 26 characters.
 *
 * The digits are computed exactly, in integers, by the free-format algorithm of Burger and Dybvig ("Printing
 * Floating-Point Numbers Quickly and Accurately", PLDI 1996), written here from the paper: the value and the
 * two half-gaps to its neighbours are scaled to integers, and digits are produced until the decimal so far lies
 * strictly inside the interval of decimals that read back as the value — inclusive of its ends when the
 * mantissa is even, since a reader rounds a tie to even. The last digit is the closer of the two candidates.
 * That is the shortest decimal that reads back, and the closest one of that length: .NET's answer. Nothing
 * depends on the C library's own conversions, which are not correctly rounded everywhere (msvcrt's strtod,
 * under MinGW, reads some 16-digit decimals back as the wrong double). At a power of two the gap below is half
 * the gap above, which the margins carry. A test compares this with .NET on every power of two and tens of
 * thousands of random doubles. Values of ordinary sizes need no more than 128 bits
 * (froglet_shortest_digits_near), which takes a small part of the time.
 *
 * The layout is .NET's FormatGeneral with 17 significant digits, the most a double needs: fixed notation
 * unless the first digit would stand more than 17 places before the point or more than three after it, scientific ("1E+15", "1.5E-05") otherwise, with a signed exponent of at
 * least two digits. Negative zero is "-0"; NaN and the infinities are the invariant culture's symbols.
 */

/*
 * The unsigned integers of the digit generation: little-endian 32-bit limbs. The largest is the scaled value of
 * the smallest subnormal times ten, under 2^1140; 40 limbs hold 2^1280.
 */
#define FROGLET_DECIMAL_LIMBS 40
typedef struct {
    int size;
    uint32_t limb[FROGLET_DECIMAL_LIMBS];
} FrogletDecimalNumber;

static inline void froglet_decimal_set(FrogletDecimalNumber *number, uint64_t value) {
    number->size = 0;
    while (value != 0) {
        number->limb[number->size++] = (uint32_t)value;
        value >>= 32;
    }
}

static inline void froglet_decimal_shift_left(FrogletDecimalNumber *number, int bits) {
    if (number->size == 0 || bits == 0)
        return;
    int words = bits / 32;
    int rest = bits % 32;
    int size = number->size;
    uint32_t top = rest == 0 ? 0 : number->limb[size - 1] >> (32 - rest);
    for (int index = size - 1; index >= 0; index--) {
        uint32_t below = rest == 0 || index == 0 ? 0 : number->limb[index - 1] >> (32 - rest);
        number->limb[index + words] = (number->limb[index] << rest) | below;
    }
    for (int index = 0; index < words; index++)
        number->limb[index] = 0;
    number->size = size + words;
    if (top != 0)
        number->limb[number->size++] = top;
}

static inline void froglet_decimal_multiply_small(FrogletDecimalNumber *number, uint32_t factor) {
    uint64_t carry = 0;
    for (int index = 0; index < number->size; index++) {
        uint64_t product = (uint64_t)number->limb[index] * factor + carry;
        number->limb[index] = (uint32_t)product;
        carry = product >> 32;
    }
    if (carry != 0)
        number->limb[number->size++] = (uint32_t)carry;
}

static inline void froglet_decimal_multiply_power_of_ten(FrogletDecimalNumber *number, int power) {
    for (; power >= 9; power -= 9)
        froglet_decimal_multiply_small(number, 1000000000u);
    static const uint32_t powers[9] = { 1, 10, 100, 1000, 10000, 100000, 1000000, 10000000, 100000000 };
    if (power > 0)
        froglet_decimal_multiply_small(number, powers[power]);
}

static inline int froglet_decimal_compare(const FrogletDecimalNumber *left, const FrogletDecimalNumber *right) {
    if (left->size != right->size)
        return left->size < right->size ? -1 : 1;
    for (int index = left->size - 1; index >= 0; index--) {
        if (left->limb[index] != right->limb[index])
            return left->limb[index] < right->limb[index] ? -1 : 1;
    }
    return 0;
}

/* left + right compared with than: the sum is never stored. */
static inline int froglet_decimal_compare_sum(const FrogletDecimalNumber *left, const FrogletDecimalNumber *right,
        const FrogletDecimalNumber *than) {
    FrogletDecimalNumber sum;
    int size = left->size > right->size ? left->size : right->size;
    uint64_t carry = 0;
    for (int index = 0; index < size; index++) {
        uint64_t total = carry + (index < left->size ? left->limb[index] : 0) +
            (index < right->size ? right->limb[index] : 0);
        sum.limb[index] = (uint32_t)total;
        carry = total >> 32;
    }
    sum.size = size;
    if (carry != 0)
        sum.limb[sum.size++] = (uint32_t)carry;
    return froglet_decimal_compare(&sum, than);
}

/* left -= right, where left >= right. */
static inline void froglet_decimal_subtract(FrogletDecimalNumber *left, const FrogletDecimalNumber *right) {
    int64_t borrow = 0;
    for (int index = 0; index < left->size; index++) {
        int64_t difference = (int64_t)left->limb[index] - (index < right->size ? right->limb[index] : 0) - borrow;
        borrow = difference < 0;
        left->limb[index] = (uint32_t)(difference + (borrow << 32));
    }
    while (left->size > 0 && left->limb[left->size - 1] == 0)
        left->size--;
}

/* 10^power, for a power from 0 to 38. */
static inline unsigned __int128 froglet_power_of_ten(int power) {
    static const uint64_t powers[20] = { 1u, 10u, 100u, 1000u, 10000u, 100000u, 1000000u, 10000000u, 100000000u,
        1000000000u, UINT64_C(10000000000), UINT64_C(100000000000), UINT64_C(1000000000000), UINT64_C(10000000000000),
        UINT64_C(100000000000000), UINT64_C(1000000000000000), UINT64_C(10000000000000000), UINT64_C(100000000000000000),
        UINT64_C(1000000000000000000), UINT64_C(10000000000000000000) };
    return power < 20 ? powers[power] : (unsigned __int128)powers[19] * powers[power - 19];
}

/*
 * The digits of froglet_shortest_digits by the same rule, for mantissa × 2^binary from 10^-5 to below 2^53: times
 * the power of ten that gives it seventeen digits before the point, four times that value and its half-gaps are
 * whole numbers of 2^-shift that fit in 128 bits. Of the decimals that read back as the value, one of seventeen
 * digits always does; then as many digits are dropped as still leave one, the nearest below or above. 0 when the
 * value is not in that range.
 */
static inline int froglet_shortest_digits_near(uint64_t mantissa, int binary, bool narrower_below, char digits[20],
        int *exponent) {
    const uint64_t most = UINT64_C(100000000000000000);
    int bits = 64 - __builtin_clzll(mantissa);
    if (binary >= 0 || binary + bits < -15)
        return 0;
    /* The power of ten of the value's highest bit, which is that of its first digit or one less. */
    int power = 16 - (((binary + bits - 1) * 1233) >> 12);
    if (power > 21)
        return 0;
    int shift = 2 - binary;
    unsigned __int128 one = froglet_power_of_ten(power);
    unsigned __int128 scaled = one * (mantissa * 4);
    if ((uint64_t)(scaled >> shift) >= most) {
        power--;
        one = froglet_power_of_ten(power);
        scaled = one * (mantissa * 4);
    }
    const unsigned __int128 below_point = ((unsigned __int128)1 << shift) - 1;
    uint64_t whole = (uint64_t)(scaled >> shift);
    unsigned __int128 rest = scaled & below_point;
    unsigned __int128 gap_above = one * 2, gap_below = narrower_below ? one : one * 2;
    uint64_t above = (uint64_t)(gap_above >> shift), below = (uint64_t)(gap_below >> shift);
    unsigned __int128 above_rest = gap_above & below_point, below_rest = gap_below & below_point;
    bool even = (mantissa & 1) == 0;
    uint64_t kept = whole, dropped = 0, unit = 1, best = 0;
    int zeros = -1;
    for (int count = 0; count <= 17; count++) {
        /* The value is `dropped` and `rest` above the decimal kept, `more` and `more_rest` under the next. */
        uint64_t more = unit - dropped;
        unsigned __int128 more_rest = 0;
        if (rest != 0) {
            more--;
            more_rest = below_point + 1 - rest;
        }
        bool low = dropped < below || (dropped == below && (rest < below_rest || (even && rest == below_rest)));
        bool high = more < above || (more == above && (more_rest < above_rest || (even && more_rest == above_rest)));
        if (!low && !high)
            break;
        /* Both read back: the closer one; on a tie, the even digit. */
        bool up = !low || (high && (dropped > more || (dropped == more && (rest > more_rest || (rest == more_rest && (kept & 1) != 0)))));
        best = kept + up;
        zeros = count;
        dropped += kept % 10 * unit;
        kept /= 10;
        unit *= 10;
    }
    if (zeros < 0)
        return 0;
    char decimal[24];
    int start = froglet_format_i64((int64_t)best, decimal);
    memcpy(digits, decimal + start, (size_t)(24 - start));
    *exponent = 23 - start + zeros - power;
    return 24 - start;
}

/*
 * The shortest digits of a finite, positive double: writes them into `digits` (at most 18, the last ones perhaps
 * zeros) and returns their count; `*exponent` is the power of ten of the first digit (value = d.ddd × 10^exponent).
 */
static inline int froglet_shortest_digits(double magnitude, char digits[20], int *exponent) {
    uint64_t bits;
    memcpy(&bits, &magnitude, sizeof bits);
    uint64_t mantissa = bits & ((UINT64_C(1) << 52) - 1);
    int biased = (int)(bits >> 52) & 0x7ff;
    int binary;
    if (biased == 0) {
        binary = -1074;
    } else {
        mantissa |= UINT64_C(1) << 52;
        binary = biased - 1075;
    }
    /* value = mantissa × 2^binary = r / s; the gaps to the neighbours are 2·m_plus / s and 2·m_minus / s. */
    bool even = (mantissa & 1) == 0;
    bool narrower_below = mantissa == (UINT64_C(1) << 52) && biased > 1;
    int short_of = froglet_shortest_digits_near(mantissa, binary, narrower_below, digits, exponent);
    if (short_of > 0)
        return short_of;
    FrogletDecimalNumber r, s, m_plus, m_minus;
    froglet_decimal_set(&r, mantissa);
    if (binary >= 0) {
        froglet_decimal_shift_left(&r, binary + (narrower_below ? 2 : 1));
        froglet_decimal_set(&s, narrower_below ? 4 : 2);
        froglet_decimal_set(&m_plus, 1);
        froglet_decimal_shift_left(&m_plus, binary + (narrower_below ? 1 : 0));
        froglet_decimal_set(&m_minus, 1);
        froglet_decimal_shift_left(&m_minus, binary);
    } else {
        froglet_decimal_shift_left(&r, narrower_below ? 2 : 1);
        froglet_decimal_set(&s, 1);
        froglet_decimal_shift_left(&s, -binary + (narrower_below ? 2 : 1));
        froglet_decimal_set(&m_plus, narrower_below ? 2 : 1);
        froglet_decimal_set(&m_minus, 1);
    }
    /* An estimate of the decimal exponent k with value < 10^k, from the bit length; corrected below. */
    int length = 0;
    for (uint64_t rest = mantissa; rest != 0; rest >>= 1)
        length++;
    int k = (int)ceil((binary + length - 1) * 0.30102999566398114 - 1e-10);
    if (k >= 0) {
        froglet_decimal_multiply_power_of_ten(&s, k);
    } else {
        froglet_decimal_multiply_power_of_ten(&r, -k);
        froglet_decimal_multiply_power_of_ten(&m_plus, -k);
        froglet_decimal_multiply_power_of_ten(&m_minus, -k);
    }
    /* k is right when the top of the interval, r + m_plus, is below s (or at it, for an odd mantissa)... */
    while (froglet_decimal_compare_sum(&r, &m_plus, &s) >= (even ? 0 : 1)) {
        froglet_decimal_multiply_small(&s, 10);
        k++;
    }
    /* ...and not a tenth of it or less. */
    for (;;) {
        FrogletDecimalNumber scaled_r = r, scaled_plus = m_plus;
        froglet_decimal_multiply_small(&scaled_r, 10);
        froglet_decimal_multiply_small(&scaled_plus, 10);
        if (froglet_decimal_compare_sum(&scaled_r, &scaled_plus, &s) >= (even ? 0 : 1))
            break;
        r = scaled_r;
        m_plus = scaled_plus;
        froglet_decimal_multiply_small(&m_minus, 10);
        k--;
    }
    *exponent = k - 1;
    int count = 0;
    for (;;) {
        froglet_decimal_multiply_small(&r, 10);
        froglet_decimal_multiply_small(&m_plus, 10);
        froglet_decimal_multiply_small(&m_minus, 10);
        int digit = 0;
        while (froglet_decimal_compare(&r, &s) >= 0) {
            froglet_decimal_subtract(&r, &s);
            digit++;
        }
        /* low: the digits so far already read back from below; high: one more in the last digit does. */
        int against_minus = froglet_decimal_compare(&r, &m_minus);
        bool low = even ? against_minus <= 0 : against_minus < 0;
        bool high = froglet_decimal_compare_sum(&r, &m_plus, &s) >= (even ? 0 : 1);
        if (!low && !high) {
            digits[count++] = (char)('0' + digit);
            continue;
        }
        if (low && high) {
            /* Both read back: the closer one, 2r against s; on a tie, the even digit. */
            int twice = froglet_decimal_compare_sum(&r, &r, &s);
            if (twice > 0 || (twice == 0 && (digit & 1) != 0))
                digit++;
        } else if (high) {
            digit++;
        }
        digits[count++] = (char)('0' + digit);
        break;
    }
    /* A last digit rounded up to ten carries into the ones before it. */
    for (int index = count - 1; index > 0 && digits[index] > '9'; index--) {
        digits[index] = '0';
        digits[index - 1]++;
    }
    if (digits[0] > '9') {
        digits[0] = '1';
        count = 1;
        ++*exponent;
    }
    return count;
}

static inline int froglet_format_f64(double value, char out[32]) {
    if (isnan(value)) {
        memcpy(out, "NaN", 3);
        return 3;
    }
    if (isinf(value)) {
        if (value > 0) {
            memcpy(out, "Infinity", 8);
            return 8;
        }
        memcpy(out, "-Infinity", 9);
        return 9;
    }
    int length = 0;
    if (signbit(value))
        out[length++] = '-';
    double magnitude = fabs(value);
    if (magnitude == 0) {
        out[length++] = '0';
        return length;
    }

    char digits[20];
    int exponent = 0;
    int count = froglet_shortest_digits(magnitude, digits, &exponent);
    while (count > 1 && digits[count - 1] == '0')
        count--;

    int scale = exponent + 1;
    int maximum = count > 17 ? count : 17;
    if (scale > maximum || scale < -3) {
        out[length++] = digits[0];
        if (count > 1) {
            out[length++] = '.';
            memcpy(out + length, digits + 1, (size_t)(count - 1));
            length += count - 1;
        }
        int shown = scale - 1;
        out[length++] = 'E';
        out[length++] = shown < 0 ? '-' : '+';
        if (shown < 0)
            shown = -shown;
        if (shown >= 100)
            out[length++] = (char)('0' + shown / 100);
        out[length++] = (char)('0' + (shown / 10) % 10);
        out[length++] = (char)('0' + shown % 10);
        return length;
    }
    int used = 0;
    if (scale > 0) {
        for (int place = 0; place < scale; place++)
            out[length++] = used < count ? digits[used++] : '0';
    } else {
        out[length++] = '0';
    }
    if (used < count) {
        out[length++] = '.';
        for (int place = scale; place < 0; place++)
            out[length++] = '0';
        while (used < count)
            out[length++] = digits[used++];
    }
    return length;
}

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
 * `list.join(separator)` (StandardFletModule.ListJoin): the Strings of a list end to end, `separator` between
 * each two, in one block sized by a first pass, so assembling a text from n pieces copies each unit once and
 * allocates once. FLET3002 for an element that is not a String. One piece is shared, not copied, as .NET's
 * string.Join returns it.
 */
static inline FrogletValue froglet_text_join(const FrogletList *list, FrogletValue separator,
        FrogletTextBuffer *into, FrogletStatus *status) {
    int64_t count = list->count;
    const FrogletString *between = froglet_as_text(separator);
    int64_t length = count > 1 ? between->length * (count - 1) : 0;
    int wide = count > 1 ? between->wide : 0;
    for (int64_t index = 0; index < count; index++) {
        FrogletValue item = froglet_list_lent(list, index);
        if (item.kind != FROGLET_STRING) {
            froglet_fail(status, FROGLET_NATIVE_ARGUMENT, "join expects a List of Strings.");
            return froglet_null();
        }
        const FrogletString *piece = froglet_as_text(item);
        length += piece->length;
        wide |= piece->wide;
    }
    if (length == 0)
        return froglet_text_empty();
    if (count == 1)
        return froglet_text_share(froglet_list_lent(list, 0), into, status);
    if (length > FROGLET_TEXT_MAX_LENGTH) {
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A Froglet string would exceed the longest string.");
        return froglet_null();
    }
    FrogletString *text = froglet_text_allocate_in(length, wide, into, status);
    if (text == NULL)
        return froglet_null();
    int64_t at = 0;
    for (int64_t index = 0; index < count; index++) {
        if (index > 0 && between->length > 0) {
            froglet_text_copy(text, at, between, 0, between->length);
            at += between->length;
        }
        const FrogletString *piece = froglet_as_text(froglet_list_lent(list, index));
        froglet_text_copy(text, at, piece, 0, piece->length);
        at += piece->length;
    }
    text->length = length;
    return froglet_from_text(text);
}

/*
 * Makes room for `needed` units in a string held only by the caller, moving it to a block twice as large
 * when it has to move at all, so a string appended to in a loop moves a logarithmic number of times.
 */
static inline FrogletString *froglet_text_grow(FrogletString *text, int64_t needed, FrogletStatus *status) {
    int64_t capacity = froglet_text_capacity(text);
    if (needed <= capacity)
        return text;
    int64_t grown = capacity * 2;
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
    FrogletString *text = froglet_text_allocate_in(length + FROGLET_TEXT_SPARE, a->wide, into, status);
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
    return froglet_same_bytes(froglet_text_bytes(a), froglet_text_bytes(b), (size_t)a->length << a->wide);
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
    size_t size = (size_t)text->length << text->wide;
    uint64_t hash = 0x9E3779B97F4A7C15ull ^ (uint64_t)size;
    uint64_t word = 0;
    if (size >= 8) {
        for (size_t offset = 0; offset + 8 < size; offset += 8) {
            memcpy(&word, bytes + offset, 8);
            hash = (hash ^ word) * 0xbf58476d1ce4e5b9ull;
            hash ^= hash >> 31;
        }
        memcpy(&word, bytes + size - 8, 8);
    } else if (size >= 4) {
        /* The first four bytes and the last four, some of which may be the same ones: the size is in the hash. */
        uint32_t last;
        memcpy(&word, bytes, 4);
        memcpy(&last, bytes + size - 4, 4);
        word |= (uint64_t)last << 32;
    } else if (size > 0) {
        word = (uint64_t)bytes[0] | (uint64_t)bytes[size >> 1] << 8 | (uint64_t)bytes[size - 1] << 16;
    }
    hash = (hash ^ word) * 0x94d049bb133111ebull;
    hash ^= hash >> 29;
    text->hash = froglet_hash_finish(hash);
    return text->hash;
}

/* ------------------------------------------------------------------------------------------------------
 * Search and the String members that only read.
 * ------------------------------------------------------------------------------------------------------ */

/* Whether `count` units of `a` from `at` equal `count` units of `b` from `from`, across forms. */
static inline bool froglet_text_region_equal(const FrogletString *a, int64_t at, const FrogletString *b,
        int64_t from, int64_t count) {
    if (a->wide == b->wide) {
        size_t shift = a->wide;
        return froglet_same_bytes(froglet_text_bytes(a) + ((size_t)at << shift),
            froglet_text_bytes(b) + ((size_t)from << shift), (size_t)count << shift);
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
    if (from < end && end >= 8) {
        /* The last eight, those before `from` left out; the test is exact here, which leaving some out asks for. */
        uint64_t word;
        memcpy(&word, bytes + end - 8, sizeof word);
        word ^= pattern;
        uint64_t found = ~(((word & ~(ones << 7)) + ~(ones << 7)) | word | ~(ones << 7)) >> (8 * (from - (end - 8)));
        return found != 0 ? from + (__builtin_ctzll(found) >> 3) : -1;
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
    if (needle->length == 1 && !haystack->wide)
        return froglet_find_byte(froglet_text_bytes(haystack), from, haystack->length, froglet_text_bytes(needle)[0]);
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
        if (froglet_text_capacity(needle) >= 8) {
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
static inline void froglet_print_units(const FrogletString *text, int64_t length);

static inline void froglet_print_text(FrogletValue value) {
    const FrogletString *text = froglet_as_text(value);
    /* Cut as its display string is: see froglet_text_display. */
    int64_t length = text->length <= FROGLET_DISPLAY_LIMIT ? text->length : froglet_text_display_prefix(text);
    froglet_print_units(text, length);
    if (length < text->length)
        fputs("<output-limit>", stdout);
}

/* A display string already built, written whole. */
static inline void froglet_print_whole_text(FrogletValue value) {
    froglet_print_units(froglet_as_text(value), froglet_as_text(value)->length);
}

#if defined(_WIN32)
FROGLET_RT_API bool froglet_write_console(FILE *stream, const FrogletString *text, int64_t length);
#endif

static inline void froglet_print_units(const FrogletString *text, int64_t length) {
#if defined(_WIN32)
    if (froglet_write_console(stdout, text, length))
        return;
#endif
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

/* The same of a unit of one byte: the space, the five control characters from the tab on, U+0085 and U+00A0. */
static inline bool froglet_is_white_byte(uint8_t unit) {
    if (unit <= 0x20u)
        return ((UINT64_C(0x100003E00) >> unit) & 1) != 0;
    return unit == 0x85u || unit == 0xA0u;
}

/* string.Trim(): the string itself when there is nothing to trim. */
static inline FrogletValue froglet_text_trim(FrogletValue value, FrogletTextBuffer *into, FrogletStatus *status) {
    FrogletString *text = froglet_as_text(value);
    int64_t start = 0;
    int64_t end = text->length;
    if (!text->wide) {
        const uint8_t *bytes = froglet_text_bytes(text);
        while (start < end && froglet_is_white_byte(bytes[start]))
            start++;
        while (end > start && froglet_is_white_byte(bytes[end - 1]))
            end--;
    } else {
        while (start < end && froglet_is_white_space(froglet_text_wide_units(text)[start]))
            start++;
        while (end > start && froglet_is_white_space(froglet_text_wide_units(text)[end - 1]))
            end--;
    }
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
 *
 * A table whose key lies at the start of its entries (key_offset 0; fletllvm-collections.h) is a bare one, and keeps
 * no hash: an Int key's is a multiplication, and a String key, its cell alone, has its own there. A tombstone is then
 * an entry without a cell, or one of the key FROGLET_MAP_NO_KEY. Where the keys are Strings, an index slot has in the
 * bits its entry's position does not need those of the key's hash, so that another key is told by the index alone.
 * ------------------------------------------------------------------------------------------------------ */

/*
 * A key or a value held as a dynamic value of any kind — a bare Map's, or a key of a type with no
 * representation of its own here. Compared with froglet_equals and hashed by froglet_hash_value, which agree
 * with FletValue.Equals and GetHashCode: an Int and a Float of the same magnitude are one key.
 */
#define FROGLET_MAP_ANY 255
/* A String key held as its cell alone, in 8 bytes: a bare table's. */
#define FROGLET_MAP_TEXT 254

typedef struct FrogletMapDef {
    const char *name;
    /* FROGLET_INTEGER, FROGLET_STRING, FROGLET_MAP_TEXT or FROGLET_MAP_ANY. */
    uint8_t key_kind;
    /* FROGLET_INTEGER, FROGLET_FLOAT, FROGLET_BOOL, FROGLET_STRING or FROGLET_MAP_ANY. */
    uint8_t value_kind;
    uint16_t entry_size;
    uint16_t key_offset;
    uint16_t value_offset;
    /* Whether a map of it can be on a cycle: the runtime then marks the ones it makes (FROGLET_AUX_CYCLIC). The C
     * backend, which marks them itself, leaves it false. */
    bool cyclic;
} FrogletMapDef;

typedef struct FrogletMap {
    /* First, at offset zero, as in every cell. */
    int32_t references;
    int32_t version;
    /* Live entries: the map's length. */
    int64_t count;
    /* The index's size minus one; the size is a power of two, twice the entries there is room for
     * (froglet_map_capacity). Zero before the first insertion. */
    int64_t index_mask;
    /* Never null: before the first insertion, when there is no block at all, froglet_map_no_index — one
     * empty slot that every probe stops at, so a lookup needs no test for an empty map. */
    int32_t *index;
    /* One block: the entries, then the index. */
    char *entries;
    /* Entry slots handed out, live and dead: the prefix of `entries` iteration and compaction scan. The last is live. */
    int64_t used;
    const FrogletMapDef *definition;
    /* Index slots that are not empty — live entries and removal markers — so markers can never fill it. */
    int32_t index_filled;
    /* native-objects: the cycle collector's colour and buffered flag, as every cell that can be on a cycle
     * keeps; a map of values of any kind can hold an object that holds the map. */
    uint8_t collector;
    /* 1 while nothing that can be on a cycle was ever stored in it, for who keeps that up to date (fletllvm): the
     * collector then need not go through it. 0: not known. */
    uint8_t quiet;
    /* 1 while FROGLET_MAP_NO_KEY is itself a key of a bare table. */
    uint8_t odd;
} FrogletMap;

#define FROGLET_MAP_EMPTY (-1)
#define FROGLET_MAP_DELETED (-2)

/*
 * The index of a map with no block: one empty slot, read and never written — every write to an index happens
 * after froglet_map_reserve_one has given the map a block of its own. Const, so a write would fault rather
 * than corrupt it.
 */
FROGLET_MAYBE_UNUSED static const int32_t froglet_map_no_index[1] = { FROGLET_MAP_EMPTY };

/* A probe's expected outcome — lookups mostly find their key, on the first slot they read — is said with
   FROGLET_LIKELY, defined at the top of froglet-rt.h. */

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

/*
 * The hash of an Int key: Fibonacci hashing, the high half of the key times 2^64 over the golden ratio. Keys
 * a program uses are often small and dense; the multiplication spreads them over the low bits the index
 * reads. The top bit is set, as froglet_hash_finish sets it.
 */
static inline uint32_t froglet_hash_i64(int64_t key) {
    return (uint32_t)(((uint64_t)key * 0x9E3779B97F4A7C15ull) >> 32) | 0x80000000u;
}

/*
 * The same hash without its top bit, for finding a key's first index slot: an index is at most 2^31 slots,
 * so the bit never reaches the mask, and leaving it out spares a lookup the instruction that sets it.
 */
static inline size_t froglet_map_position_i64(int64_t key) {
    return (size_t)(((uint64_t)key * 0x9E3779B97F4A7C15ull) >> 32);
}

/* The Int key of a bare table's tombstones. A program may use it too: `odd` says so, and the index which entry has it. */
#define FROGLET_MAP_NO_KEY INT64_MIN

/* Whether a table's keys are Strings, held whole or as their cells. */
static inline bool froglet_map_text_keys(const FrogletMapDef *definition) {
    return definition->key_kind == FROGLET_STRING || definition->key_kind == FROGLET_MAP_TEXT;
}

static inline int64_t froglet_map_find_i64(const FrogletMap *map, const FrogletMapDef *definition, int64_t key);

/* Whether the entry at a slot below `used` is a live one, not a tombstone. */
static inline FROGLET_ALWAYS_INLINE bool froglet_map_alive(const FrogletMap *map, const FrogletMapDef *definition,
        int64_t slot) {
    const char *entry = froglet_map_entry_of(map, definition, slot);
    if (definition->key_offset != 0) {
        uint32_t hash;
        memcpy(&hash, entry, sizeof hash);
        return hash != 0;
    }
    int64_t word;
    memcpy(&word, entry, sizeof word);
    if (definition->key_kind == FROGLET_MAP_TEXT)
        return word != 0;
    return FROGLET_LIKELY(word != FROGLET_MAP_NO_KEY) || (map->odd && froglet_map_find_i64(map, definition, word) == slot);
}

/* The hash of a live entry's key. */
static inline FROGLET_ALWAYS_INLINE uint32_t froglet_map_hash_at(const FrogletMap *map, const FrogletMapDef *definition,
        int64_t slot) {
    const char *entry = froglet_map_entry_of(map, definition, slot);
    if (definition->key_offset != 0) {
        uint32_t hash;
        memcpy(&hash, entry, sizeof hash);
        return hash;
    }
    if (definition->key_kind == FROGLET_MAP_TEXT) {
        FrogletString *text;
        memcpy(&text, entry, sizeof text);
        return froglet_text_hash(text);
    }
    int64_t key;
    memcpy(&key, entry, sizeof key);
    return froglet_hash_i64(key);
}

/* What the index holds for an entry: its slot, and in a bare table of Strings the bits of its key's hash above those a
 * slot can have (`slots`, the largest). Both are read back without the other: `held & slots` is a slot in every table. */
static inline uint32_t froglet_map_mark(const FrogletMapDef *definition, uint32_t hash, uint32_t slots) {
    return definition->key_kind == FROGLET_MAP_TEXT ? hash & 0x7FFFFFFFu & ~slots : 0u;
}

static inline uint32_t froglet_map_slots(const FrogletMap *map) { return (uint32_t)map->index_mask >> 1; }

/* The entries a map has room for: none, or a power of two. */
static inline int64_t froglet_map_capacity(const FrogletMap *map) { return (map->index_mask + 1) >> 1; }

/* A new, empty map with a count of one; its storage is allocated on the first insertion. */
static inline FrogletValue froglet_map_new(const FrogletMapDef *definition, FrogletStatus *status) {
    size_t size = sizeof(FrogletMap);
    int32_t pool_class = froglet_pool_class(size);
    FrogletMap *map;
    if (pool_class < FROGLET_POOL_CLASSES && froglet_pool[pool_class] != NULL) {
        FrogletRecord *cell = froglet_pool[pool_class];
        froglet_pool[pool_class] = *froglet_pool_link(cell);
        froglet_pool_depth[pool_class]--;
        map = (FrogletMap *)(void *)cell;
        FROGLET_ON_REUSE();
    } else {
        map = (FrogletMap *)froglet_mem_alloc(froglet_pool_bytes(size));
        if (map == NULL) {
            froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A Froglet map could not be allocated.");
            return froglet_null();
        }
        FROGLET_ON_ALLOCATE(size);
    }
    FROGLET_ON_LIVE();
    FROGLET_ON_BORN(map, definition->name);
    map->references = 1;
    map->version = 0;
    map->count = 0;
    map->used = 0;
    map->entries = NULL;
    map->index = (int32_t *)(uintptr_t)froglet_map_no_index;
    map->index_mask = 0;
    map->index_filled = 0;
    map->definition = definition;
    map->collector = 0;
    map->quiet = 0;
    map->odd = 0;
    FrogletValue value = froglet_null();
    value.payload.reference = map;
    value.kind = FROGLET_MAP;
    value.auxiliary = definition->cyclic ? FROGLET_AUX_CYCLIC : 0u;
    return value;
}

/*
 * Reading a map out of a dynamic value: the kind and the definition are checked, as froglet_unbox_i64 checks
 * an Int, and the value itself is the map, borrowed from the slot it was read from.
 */
static inline FrogletValue froglet_expect_map(FrogletValue value, const FrogletMapDef *definition,
        FrogletStatus *status) {
    if (value.kind != FROGLET_MAP || ((const FrogletMap *)value.payload.reference)->definition != definition) {
        froglet_fail(status, FROGLET_KIND_MISMATCH, "A Froglet value of the wrong kind reached a typed slot.");
        return froglet_null();
    }
    return value;
}

/*
 * Reading a list out of a dynamic value, checked as froglet_expect_map checks a map. A list laid out alike
 * under another name fits, as FROGLET_CHECK_COLLECTION lets it through: a List<Node> read as the gradual
 * List<Any?> it was cast to, whose elements are the same FrogletValue references.
 */
#if defined(__GNUC__) || defined(__clang__)
__attribute__((noinline))
#endif
FROGLET_MAYBE_UNUSED static FrogletValue froglet_expect_list_other(FrogletValue value, const FrogletListDef *definition,
        FrogletStatus *status) {
    const FrogletListDef *have = value.kind == FROGLET_LIST
        ? ((const FrogletList *)value.payload.reference)->definition : NULL;
    if (have != definition && (have == NULL || have->element_kind != definition->element_kind ||
            have->element_size != definition->element_size || have->record != definition->record ||
            have->holds_references != definition->holds_references)) {
        froglet_fail(status, FROGLET_KIND_MISMATCH, "A Froglet value of the wrong kind reached a typed slot.");
        return froglet_null();
    }
    return value;
}

/* The common case inline: a list of exactly the definition the slot names. Out of line, every read of a list held as
 * a dynamic value (a class's List field) was a call. */
static inline FROGLET_ALWAYS_INLINE FrogletValue froglet_expect_list(FrogletValue value, const FrogletListDef *definition,
        FrogletStatus *status) {
    if (FROGLET_LIKELY(value.kind == FROGLET_LIST && ((const FrogletList *)value.payload.reference)->definition == definition))
        return value;
    return froglet_expect_list_other(value, definition, status);
}

/* Moves the version on, wrapping as .NET's unchecked Version++ does. */
static inline void froglet_map_touch(FrogletMap *map) {
    map->version = (int32_t)((uint32_t)map->version + 1u);
}

/* Whether a key or value kind is held as a counted value. */
static inline bool froglet_map_counted(uint8_t kind) {
    return kind == FROGLET_STRING || kind == FROGLET_MAP_ANY || kind == FROGLET_MAP_TEXT;
}

/* A counted key or value where it lies, borrowed. */
static inline FrogletValue froglet_part_read(uint8_t kind, const char *at) {
    if (kind == FROGLET_MAP_TEXT) {
        FrogletString *text;
        memcpy(&text, at, sizeof text);
        return froglet_from_text(text);
    }
    FrogletValue part;
    memcpy(&part, at, sizeof part);
    return part;
}

/* A counted key or value put in its place, its count with it. */
static inline void froglet_part_put(uint8_t kind, char *at, FrogletValue part) {
    memcpy(at, &part, kind == FROGLET_MAP_TEXT ? sizeof part.payload : sizeof part);
}

/* A counted key or value taken out of its place, which is left empty: its count is the caller's. */
static inline FROGLET_ALWAYS_INLINE FrogletValue froglet_part_take(uint8_t kind, char *at) {
    FrogletValue part = froglet_part_read(kind, at);
    froglet_part_put(kind, at, froglet_null());
    return part;
}
_Static_assert(offsetof(FrogletValue, payload) == 0, "a String's cell is the first word of its value: a probe is either");

/* The counted key of the entry at a slot, borrowed: a String or a value of any kind. */
static inline FrogletValue froglet_map_key_value(const FrogletMap *map, int64_t slot) {
    return froglet_part_read(map->definition->key_kind, froglet_map_entry(map, slot) + map->definition->key_offset);
}

static inline FrogletValue *froglet_map_value_value(const FrogletMap *map, int64_t slot) {
    return (FrogletValue *)(void *)(froglet_map_entry(map, slot) + map->definition->value_offset);
}

/* What an entry held, once out of it. The end of an object of another language can call the program back, which can use the very
 * map it was in: the map is made whole first, and what it held is let go last (froglet_map_let_go). */
typedef struct FrogletMapHeld {
    FrogletValue key, value;
} FrogletMapHeld;

static inline FROGLET_ALWAYS_INLINE FrogletMapHeld froglet_map_take_entry(FrogletMap *map, const FrogletMapDef *definition, int64_t slot) {
    char *entry = froglet_map_entry_of(map, definition, slot);
    FrogletMapHeld held = {froglet_null(), froglet_null()};
    if (froglet_map_counted(definition->key_kind))
        held.key = froglet_part_take(definition->key_kind, entry + definition->key_offset);
    if (froglet_map_counted(definition->value_kind))
        held.value = froglet_part_take(definition->value_kind, entry + definition->value_offset);
    return held;
}

/* Not froglet_release: a map in a map in a map would take a few frames of the stack for each. */
static inline FROGLET_ALWAYS_INLINE void froglet_map_let_go(const FrogletMapDef *definition, FrogletMapHeld held) {
    if (froglet_map_counted(definition->key_kind))
        froglet_release_child(held.key);
    if (froglet_map_counted(definition->value_kind))
        froglet_release_child(held.value);
}

/* Takes out what an entry holds and makes it a tombstone. Always inlined: for a map of scalars nothing is taken and what
 * is left is a store, which as a call took a twelfth off removal-heavy sets. */
static inline FROGLET_ALWAYS_INLINE FrogletMapHeld froglet_map_clear_entry(FrogletMap *map, const FrogletMapDef *definition,
        int64_t slot) {
    char *entry = froglet_map_entry_of(map, definition, slot);
    FrogletMapHeld held = froglet_map_take_entry(map, definition, slot);
    if (definition->key_offset != 0) {
        memset(entry, 0, definition->entry_size);
    } else if (definition->key_kind == FROGLET_INTEGER) {
        int64_t key, none = FROGLET_MAP_NO_KEY;
        memcpy(&key, entry, sizeof key);
        if (FROGLET_UNLIKELY(key == none))
            map->odd = 0;
        memcpy(entry, &none, sizeof none);
    }
    return held;
}

/* Rebuilds the index of a map without a tombstone from its entries, which clears every removal marker. */
static inline void froglet_map_reindex(FrogletMap *map) {
    const FrogletMapDef *definition = map->definition;
    size_t mask = (size_t)map->index_mask;
    int32_t *index = map->index;
    memset(index, 0xFF, (mask + 1) * sizeof(int32_t));
    for (int64_t slot = 0; slot < map->used; slot++) {
#if defined(__GNUC__) || defined(__clang__)
        /* The hash is in the String, which can lie anywhere: asked for some entries ahead. */
        if (definition->key_kind == FROGLET_MAP_TEXT && slot + 12 < map->used)
            __builtin_prefetch(froglet_map_key_value(map, slot + 12).payload.reference);
#endif
        uint32_t hash = froglet_map_hash_at(map, definition, slot);
        size_t position = hash & mask;
        while (index[position] != FROGLET_MAP_EMPTY)
            position = (position + 1) & mask;
        index[position] = (int32_t)((uint32_t)slot | froglet_map_mark(definition, hash, (uint32_t)mask >> 1));
    }
    map->index_filled = (int32_t)map->count;
}

/* Closes the gaps tombstones leave, keeping the order. The index is to be built again. */
static inline void froglet_map_close(FrogletMap *map) {
    const FrogletMapDef *definition = map->definition;
    size_t size = definition->entry_size;
    int64_t write = 0;
    for (int64_t read = 0; read < map->used; read++) {
        if (!froglet_map_alive(map, definition, read))
            continue;
        if (read != write)
            memcpy(froglet_map_entry_of(map, definition, write), froglet_map_entry_of(map, definition, read), size);
        write++;
    }
    map->used = write;
}

/* The same, the index with it; never a change a program can see, so no version. */
static inline void froglet_map_compact(FrogletMap *map) {
    froglet_map_close(map);
    froglet_map_reindex(map);
}

/* Gives the map a block for `capacity` entries, no fewer than it has, with an index twice that size. The entries lie
 * first, so that a block the system makes longer where it is keeps them there: a large map has no second one while it
 * grows. */
static inline bool froglet_map_resize(FrogletMap *map, int64_t capacity, FrogletStatus *status) {
    if (capacity > (int64_t)(INT32_MAX / 2)) {
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A Froglet map could not grow.");
        return false;
    }
    bool holes = map->used != map->count;
    if (holes)
        froglet_map_close(map);
    size_t entry_bytes = (size_t)capacity * map->definition->entry_size;
    size_t index_bytes = (size_t)capacity * 2 * sizeof(int32_t);
    char *block = (char *)froglet_mem_realloc(map->entries, entry_bytes + index_bytes);
    if (block == NULL) {
        if (holes)
            froglet_map_reindex(map);
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A Froglet map could not grow.");
        return false;
    }
    FROGLET_ON_ALLOCATE(entry_bytes + index_bytes);
    map->entries = block;
    map->index = (int32_t *)(void *)(block + entry_bytes);
    map->index_mask = capacity * 2 - 1;
    froglet_map_reindex(map);
    return true;
}

/* Whether one more entry fits: a slot for it, and the index not three quarters full. */
static inline bool froglet_map_roomy(const FrogletMap *map) {
    return map->used < froglet_map_capacity(map) && ((int64_t)map->index_filled + 1) * 4 < (map->index_mask + 1) * 3;
}

/* Makes room for one more entry: compacting when a quarter of the entries are dead, or when the entries have room but
 * the index is crowded with removal markers; growing otherwise. */
static inline bool froglet_map_reserve_one(FrogletMap *map, FrogletStatus *status) {
    if (froglet_map_roomy(map))
        return true;
    if (map->entries == NULL)
        return froglet_map_resize(map, 4, status);
    int64_t dead = map->used - map->count;
    if ((dead > 0 && dead * 4 >= map->used) || map->used < froglet_map_capacity(map)) {
        froglet_map_compact(map);
        return true;
    }
    return froglet_map_resize(map, froglet_map_capacity(map) * 2, status);
}

/*
 * Whether the entry at a slot holds an Int key. The key alone decides: an index slot only ever points at a
 * live entry, and equal Int keys have equal hashes, so the stored hash would add a load and a test that can
 * never reject anything the key comparison accepts.
 */
static inline bool froglet_map_key_matches(const FrogletMap *map, const FrogletMapDef *definition, int64_t slot,
        int64_t key) {
    int64_t candidate;
    memcpy(&candidate, froglet_map_entry_of(map, definition, slot) + definition->key_offset, sizeof candidate);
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

/*
 * The entry slot holding an Int key, or -1. `definition` is the map's own. Laid out for a hit on the first
 * slot — a live entry holding the key — which is what a lookup in a map whose keys spread well mostly is; on
 * the map-int kernel, laying it out so took a tenth off the time.
 */
static inline int64_t froglet_map_find_i64(const FrogletMap *map, const FrogletMapDef *definition, int64_t key) {
    size_t mask = (size_t)map->index_mask;
    const int32_t *index = map->index;
    for (size_t position = froglet_map_position_i64(key) & mask;; position = (position + 1) & mask) {
        int32_t slot = index[position];
        if (FROGLET_LIKELY(slot >= 0)) {
            if (FROGLET_LIKELY(froglet_map_key_matches(map, definition, slot, key)))
                return slot;
        } else if (slot == FROGLET_MAP_EMPTY) {
            return -1;
        }
    }
}

/* The entry of a bare table at a slot has this String, whose hash the index has shown to be much like its own. */
static inline bool froglet_map_cell_key_matches(const FrogletMap *map, const FrogletMapDef *definition, int64_t slot,
        const FrogletString *key) {
    const FrogletString *candidate;
    memcpy(&candidate, froglet_map_entry_of(map, definition, slot), sizeof candidate);
    return froglet_text_cells_equal(candidate, key);
}

/* The entry slot holding a String key, or -1. */
static inline int64_t froglet_map_find_text(const FrogletMap *map, const FrogletMapDef *definition,
        FrogletValue key) {
    /* Kept although the index makes it unnecessary: it spares an empty map's lookup the string's hash. */
    if (map->count == 0)
        return -1;
    FrogletString *text = froglet_as_text(key);
    uint32_t hash = froglet_text_hash(text);
    size_t mask = (size_t)map->index_mask;
    const int32_t *index = map->index;
    if (definition->key_kind == FROGLET_MAP_TEXT) {
        uint32_t slots = (uint32_t)mask >> 1, mark = froglet_map_mark(definition, hash, slots);
        for (size_t position = hash & mask;; position = (position + 1) & mask) {
            uint32_t held = (uint32_t)index[position];
            /* A marker, of a removal or an empty slot, has the top bit, which no mark has. */
            if (FROGLET_LIKELY((held & ~slots) == mark)) {
                if (FROGLET_LIKELY(froglet_map_cell_key_matches(map, definition, held & slots, text)))
                    return held & slots;
            } else if (held == (uint32_t)FROGLET_MAP_EMPTY) {
                return -1;
            }
        }
    }
    for (size_t position = hash & mask;; position = (position + 1) & mask) {
        int32_t slot = index[position];
        if (slot == FROGLET_MAP_EMPTY)
            return -1;
        if (slot >= 0 && froglet_map_text_key_matches(map, definition, slot, hash, text))
            return slot;
    }
}

/*
 * The hash of a dynamic key, consistent with froglet_equals as FletValue.GetHashCode is with Equals: a number
 * by its value as a double (so 1 and 1.0 hash alike, and the two zeroes, and every NaN), a string by its
 * units, a record or an enum by its definition and fields, a list or a map by identity.
 */
static inline uint64_t froglet_hash_double_bits(double value) {
    if (value == 0)
        value = 0.0;
    if (isnan(value))
        return 0x7ff8000000000000ull;
    uint64_t bits;
    memcpy(&bits, &value, sizeof bits);
    return bits;
}

FROGLET_MAYBE_UNUSED static uint64_t froglet_hash_mix(FrogletValue value);

/* A typed record's members, field by field, where they lie. */
FROGLET_MAYBE_UNUSED static uint64_t froglet_hash_members(const FrogletRecordDef *definition, const char *members) {
    uint64_t hash = (uint64_t)(uintptr_t)definition;
    for (int32_t field = 0; field < definition->field_count; field++) {
        const FrogletFieldSlot *slot = &definition->slots[field];
        const char *at = members + (slot->offset - sizeof(FrogletRecordHeader));
        uint64_t part = slot->kind == FROGLET_RECORD
            ? froglet_hash_members(slot->record, at)
            : froglet_hash_mix(froglet_slot_read_at(at, slot));
        hash = (hash ^ part) * 0x9E3779B97F4A7C15ull;
        hash ^= hash >> 29;
    }
    return hash;
}

FROGLET_MAYBE_UNUSED static uint64_t froglet_hash_mix(FrogletValue value) {
    switch (value.kind) {
        case FROGLET_PERSISTENT_LIST:
        case FROGLET_PERSISTENT_MAP:
            /* Its structural hash (froglet_persistent_hash). */
            return froglet_family_of(value.kind)->hash(value);
        case FROGLET_NULL:
            return 0x51ed270b2a1d4c3bull;
        case FROGLET_BOOL:
            return froglet_as_bool(value) ? 0x2545f4914f6cdd1dull : 0x1b873593cc9e2d51ull;
        case FROGLET_INTEGER:
            return froglet_hash_double_bits((double)froglet_as_i64(value));
        case FROGLET_FLOAT:
            return froglet_hash_double_bits(froglet_as_f64(value));
        case FROGLET_STRING:
            return froglet_text_hash(froglet_as_text(value));
        case FROGLET_RECORD:
        case FROGLET_ENUM: {
            const FrogletRecord *cell = froglet_as_record(value);
            const FrogletRecordDef *definition = froglet_definition_of(cell);
            if (definition->slots != NULL)
                return froglet_hash_members(definition, (const char *)cell + sizeof(FrogletRecordHeader));
            uint64_t hash = (uint64_t)(uintptr_t)definition;
            for (int32_t field = 0; field < froglet_field_count_of(cell); field++) {
                hash = (hash ^ froglet_hash_mix(froglet_record_part(cell, field))) * 0x9E3779B97F4A7C15ull;
                hash ^= hash >> 29;
            }
            return hash;
        }
        case FROGLET_OBJECT: {
            /* A boxed struct hashes by its fields, as it compares by them (froglet_equals). */
            const FrogletClassDef *klass = froglet_class_of(froglet_as_object(value));
            if (klass->value_layout != NULL && klass->equals == NULL)
                return froglet_hash_members(klass->value_layout, froglet_struct_members(value));
            return (uint64_t)(uintptr_t)value.payload.reference;
        }
        default:
            return (uint64_t)(uintptr_t)value.payload.reference;
    }
}

static inline uint32_t froglet_hash_value(FrogletValue value) { return froglet_hash_finish(froglet_hash_mix(value)); }

static inline bool froglet_map_any_key_matches(const FrogletMap *map, const FrogletMapDef *definition, int64_t slot,
        uint32_t hash, FrogletValue key) {
    const char *entry = froglet_map_entry_of(map, definition, slot);
    uint32_t stored;
    memcpy(&stored, entry, sizeof stored);
    if (stored != hash)
        return false;
    FrogletValue candidate;
    memcpy(&candidate, entry + definition->key_offset, sizeof candidate);
    return froglet_equals(candidate, key);
}

/* The entry slot holding a dynamic key, or -1. */
static inline int64_t froglet_map_find_any(const FrogletMap *map, const FrogletMapDef *definition, FrogletValue key) {
    if (map->count == 0)
        return -1;
    uint32_t hash = froglet_hash_value(key);
    size_t mask = (size_t)map->index_mask;
    for (size_t position = hash & mask;; position = (position + 1) & mask) {
        int32_t slot = map->index[position];
        if (slot == FROGLET_MAP_EMPTY)
            return -1;
        if (slot >= 0 && froglet_map_any_key_matches(map, definition, slot, hash, key))
            return slot;
    }
}

static inline int64_t froglet_map_insert_at(FrogletMap *map, const FrogletMapDef *definition, uint32_t hash,
        int64_t integer_key, FrogletValue text_key, size_t free_position, FrogletStatus *status);

/* Adds a key a probe did not find, its index slot found by a probe of its own. -1 on failure. */
static inline int64_t froglet_map_insert_slot(FrogletMap *map, const FrogletMapDef *definition, uint32_t hash,
        int64_t integer_key, FrogletValue text_key, FrogletStatus *status) {
    return froglet_map_insert_at(map, definition, hash, integer_key, text_key, SIZE_MAX, status);
}

/*
 * The entry slot for a key a store is about to write, adding the key when it is new: at the end of the
 * entries, so insertion order is kept, with its value zeroed — which for a FrogletValue is null. -1 on
 * failure. The caller writes the value and moves the version.
 */
static inline int64_t froglet_map_store_slot(FrogletMap *map, const FrogletMapDef *definition, uint32_t hash,
        int64_t integer_key, FrogletValue text_key, FrogletStatus *status) {
    bool text = definition->key_kind == FROGLET_STRING;
    bool cell = definition->key_kind == FROGLET_MAP_TEXT;
    bool any = definition->key_kind == FROGLET_MAP_ANY;
    /* A new key's index slot is the first marker or empty slot on its probe sequence: the probe that looks for
     * the key passes it, and remembers it, so an insertion that needs no room made probes once. */
    size_t free_position = SIZE_MAX;
    if (map->count > 0) {
        size_t mask = (size_t)map->index_mask;
        uint32_t slots = (uint32_t)mask >> 1, mark = froglet_map_mark(definition, hash, slots);
        for (size_t position = hash & mask;; position = (position + 1) & mask) {
            int32_t slot = map->index[position];
            if (slot == FROGLET_MAP_EMPTY) {
                if (free_position == SIZE_MAX)
                    free_position = position;
                break;
            }
            if (slot < 0) {
                if (free_position == SIZE_MAX)
                    free_position = position;
                continue;
            }
            if (cell) {
                if (((uint32_t)slot & ~slots) != mark)
                    continue;
                slot = (int32_t)((uint32_t)slot & slots);
            }
            if (cell
                    ? froglet_map_cell_key_matches(map, definition, slot, froglet_as_text(text_key))
                    : any
                    ? froglet_map_any_key_matches(map, definition, slot, hash, text_key)
                    : text
                    ? froglet_map_text_key_matches(map, definition, slot, hash, froglet_as_text(text_key))
                    : froglet_map_key_matches(map, definition, slot, integer_key))
                return slot;
        }
    }
    return froglet_map_insert_at(map, definition, hash, integer_key, text_key, free_position, status);
}

/*
 * The count a map keeps of a key it adds. A string built in a frame's buffer (froglet_text_allocate_in) is copied
 * to the heap instead: the compiler builds a key there when the map is the only place it could escape to, so the
 * copy is paid once per new key rather than an allocation per lookup. NULL with `status` set when the copy fails.
 */
static inline FrogletValue froglet_map_keep_key(FrogletValue key, FrogletStatus *status) {
    if (key.kind == FROGLET_STRING && froglet_as_text(key)->on_stack)
        return froglet_text_share(key, NULL, status);
    return froglet_retain(key);
}

/*
 * Adds a key a probe did not find: at the end of the entries, with its value zeroed. Its index slot is the
 * first marker or empty slot on its probe sequence — `free_position`, when the probe that missed passed it and
 * no room has to be made, which then leaves the index as that probe saw it; else the probe is redone. -1 on
 * failure.
 */
static inline int64_t froglet_map_insert_at(FrogletMap *map, const FrogletMapDef *definition, uint32_t hash,
        int64_t integer_key, FrogletValue text_key, size_t free_position, FrogletStatus *status) {
    bool cell = definition->key_kind == FROGLET_MAP_TEXT;
    bool whole = definition->key_kind == FROGLET_STRING || definition->key_kind == FROGLET_MAP_ANY;
    FrogletValue kept = froglet_null();
    if (cell || whole) {
        kept = froglet_map_keep_key(text_key, status);
        if (froglet_failed(status))
            return -1;
    }
    if (!froglet_map_roomy(map) || free_position == SIZE_MAX) {
        if (!froglet_map_reserve_one(map, status)) {
            froglet_release(&kept);
            return -1;
        }
        free_position = hash & (size_t)map->index_mask;
        while (map->index[free_position] >= 0)
            free_position = (free_position + 1) & (size_t)map->index_mask;
    }
    size_t position = free_position;
    if (map->index[position] == FROGLET_MAP_EMPTY)
        map->index_filled++;
    int64_t slot = map->used++;
    map->index[position] = (int32_t)((uint32_t)slot | froglet_map_mark(definition, hash, froglet_map_slots(map)));
    char *entry = froglet_map_entry_of(map, definition, slot);
    memset(entry, 0, definition->entry_size);
    if (definition->key_offset != 0)
        memcpy(entry, &hash, sizeof hash);
    else if (!cell && FROGLET_UNLIKELY(integer_key == FROGLET_MAP_NO_KEY))
        map->odd = 1;
    if (whole)
        memcpy(entry + definition->key_offset, &kept, sizeof kept);
    else if (cell)
        memcpy(entry, &kept.payload.reference, sizeof kept.payload.reference);
    else
        memcpy(entry + definition->key_offset, &integer_key, sizeof integer_key);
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

static inline int64_t froglet_map_store_slot_any(FrogletMap *map, const FrogletMapDef *definition,
        FrogletValue key, FrogletStatus *status) {
    return froglet_map_store_slot(map, definition, froglet_hash_value(key), 0, key, status);
}

/*
 * Keys under `equals` and `hashCode` hooks.
 *
 * In a unit where a class defines either hook, the virtual machine hashes an instance through its `hashCode`
 * and compares two instances of one class through its `equals`, both running Froglet code. A map of keys of
 * any kind then runs them exactly when, and as often as, FletOrderedTable does, because a hook's answer, its
 * failure and their order are all things a program can see:
 *
 * - The hash is computed first, once per operation, before the table is looked at — an empty map included.
 * - `equals` runs on exactly the stored keys whose table hash equals the key's: the hash is the virtual
 *   machine's own (the hook's result folded to 32 bits, then FletOrderedTable.Hash), with the top bit set
 *   as every stored hash here has it, which keeps equal and unequal hashes apart exactly.
 * - Those keys are visited in insertion order, the stored key as the receiver. Both tables visit keys with one
 *   hash in insertion order as long as no key was removed — after a removal each reuses freed slots its own
 *   way — so the compiler refuses a removal from such a map.
 *
 * The compiler also requires every `equals` and `hashCode` hook of the unit to be pure (no call, no store but
 * to its own locals), so no hook can change a map while it is being probed, and it refuses keys whose hash the
 * native runtime cannot reproduce: an instance of a class with `equals` but no `hashCode`, which the virtual
 * machine hashes by an identity number C does not keep, and a struct, record or enum whose fields can hold
 * an instance with a hook.
 */

/* The guard for `hashCode`, on bit 2 (bit 0 is `equals`, bit 1 `toString`; froglet-rt.h). */
static inline bool froglet_enter_hash_code(FrogletValue self, const char *message, FrogletStatus *status) {
    FrogletObject *object = froglet_as_object(self);
    if (object->hooks & 4u) {
        froglet_fail(status, FROGLET_HOOK_RECURSION, message);
        return false;
    }
    object->hooks |= 4u;
    return true;
}

static inline void froglet_leave_hash_code(FrogletValue self) {
    froglet_as_object(self)->hooks &= (uint8_t)~4u;
}

/* FletOrderedTable.Hash: MurmurHash3's finaliser over a value's hash code, top bit cleared. */
static inline uint32_t froglet_vm_table_hash(uint32_t code) {
    code ^= code >> 16;
    code *= 0x85EBCA6Bu;
    code ^= code >> 13;
    code *= 0xC2B2AE35u;
    code ^= code >> 16;
    return code & 0x7FFFFFFFu;
}

/*
 * A key's hash in a unit with hooks: an instance of a class with `hashCode` is hashed through it, as
 * GetObjectHashCode folds it — `(int)(hash ^ (hash >> 32))`, whose low 32 bits are the two halves XORed
 * whatever the sign — and every other key as froglet_hash_value hashes it. 0 when the hook failed.
 */
static inline uint32_t froglet_hash_key_hooked(FrogletValue key, FrogletStatus *status) {
    if (key.kind == FROGLET_OBJECT) {
        const FrogletClassDef *klass = froglet_class_of(froglet_as_object(key));
        if (klass->hash_code != NULL) {
            int64_t code = klass->hash_code(key, status);
            if (froglet_failed(status))
                return 0;
            uint32_t folded = (uint32_t)(uint64_t)code ^ (uint32_t)((uint64_t)code >> 32);
            return froglet_vm_table_hash(folded) | 0x80000000u;
        }
    }
    return froglet_hash_value(key);
}

/* The entry slot holding a key, comparing under the hooks; -1 when it is missing or a hook failed. */
static inline int64_t froglet_map_probe_hooked(const FrogletMap *map, const FrogletMapDef *definition,
        uint32_t hash, FrogletValue key, FrogletStatus *status) {
    size_t mask = (size_t)map->index_mask;
    for (size_t position = hash & mask;; position = (position + 1) & mask) {
        int32_t slot = map->index[position];
        if (slot == FROGLET_MAP_EMPTY)
            return -1;
        if (slot < 0)
            continue;
        const char *entry = froglet_map_entry_of(map, definition, slot);
        uint32_t stored;
        memcpy(&stored, entry, sizeof stored);
        if (stored != hash)
            continue;
        FrogletValue candidate;
        memcpy(&candidate, entry + definition->key_offset, sizeof candidate);
        bool equal = froglet_equals_hooked(candidate, key, status);
        if (froglet_failed(status))
            return -1;
        if (equal)
            return slot;
    }
}

static inline int64_t froglet_map_find_any_hooked(const FrogletMap *map, const FrogletMapDef *definition,
        FrogletValue key, FrogletStatus *status) {
    uint32_t hash = froglet_hash_key_hooked(key, status);
    if (froglet_failed(status))
        return -1;
    return froglet_map_probe_hooked(map, definition, hash, key, status);
}

static inline int64_t froglet_map_store_slot_any_hooked(FrogletMap *map, const FrogletMapDef *definition,
        FrogletValue key, FrogletStatus *status) {
    uint32_t hash = froglet_hash_key_hooked(key, status);
    if (froglet_failed(status))
        return -1;
    int64_t slot = froglet_map_probe_hooked(map, definition, hash, key, status);
    if (slot >= 0 || froglet_failed(status))
        return slot;
    return froglet_map_insert_slot(map, definition, hash, 0, key, status);
}

/*
 * Takes a removed entry's slot out of the index. A marker keeps the probe sequences that pass through the slot
 * going; but no probe goes past an empty slot, so when the next one is empty this one can be empty too, and so can
 * the markers just before it. Without that, a map that keeps removing and adding fills its index with markers, and
 * every probe walks them: linear probing at three quarters full, with a quarter of the entries live.
 */
static inline void froglet_map_unindex(FrogletMap *map, size_t position) {
    size_t mask = (size_t)map->index_mask;
    if (map->index[(position + 1) & mask] != FROGLET_MAP_EMPTY) {
        map->index[position] = FROGLET_MAP_DELETED;
        return;
    }
    map->index[position] = FROGLET_MAP_EMPTY;
    map->index_filled--;
    /* The index is never full, so walking back over markers always reaches a slot that is not one. */
    for (size_t before = (position - 1) & mask; map->index[before] == FROGLET_MAP_DELETED;
            before = (before - 1) & mask) {
        map->index[before] = FROGLET_MAP_EMPTY;
        map->index_filled--;
    }
}

/* A block of so many entries is given back, or made smaller, when few of them are used. A smaller one is kept: it is
 * likely to be filled again. */
#define FROGLET_MAP_LARGE 16384

/* A table made whole after removals, in a smaller block when it is a large one that has become an eighth full. */
FROGLET_MAYBE_UNUSED static void froglet_map_thin(FrogletMap *map) {
    int64_t capacity = froglet_map_capacity(map);
    if (capacity < FROGLET_MAP_LARGE || map->count * 8 > capacity) {
        froglet_map_compact(map);
        return;
    }
    while (capacity > 8 && map->count * 4 <= capacity)
        capacity /= 2;
    /* Without the memory for it the table stays in the block it has, whole. */
    (void)froglet_map_resize(map, capacity, NULL);
}

/* What follows an entry's becoming a tombstone: none is left at the end, the table is made whole when they are more
 * than the live ones, and the version moves. */
static inline FROGLET_ALWAYS_INLINE void froglet_map_removed(FrogletMap *map, const FrogletMapDef *definition, int64_t slot) {
    map->count--;
    if (slot == map->used - 1) {
        map->used--;
        while (map->used > map->count && !froglet_map_alive(map, definition, map->used - 1))
            map->used--;
    }
    if ((map->used - map->count) * 2 > map->used)
        froglet_map_thin(map);
    froglet_map_touch(map);
}

/* Removes the entry at a slot `find` returned: a tombstone, its index slot let go, and the version moved. */
static inline void froglet_map_remove_slot(FrogletMap *map, int64_t slot) {
    const FrogletMapDef *definition = map->definition;
    size_t mask = (size_t)map->index_mask, position = froglet_map_hash_at(map, definition, slot) & mask;
    uint32_t slots = (uint32_t)mask >> 1;
    while (map->index[position] < 0 || ((uint32_t)map->index[position] & slots) != (uint32_t)slot)
        position = (position + 1) & mask;
    froglet_map_unindex(map, position);
    FrogletMapHeld held = froglet_map_clear_entry(map, definition, slot);
    froglet_map_removed(map, definition, slot);
    froglet_map_let_go(definition, held);
}

/*
 * `remove(key)` of an Int key in one probe: the probe that finds the key's entry is the one that finds its index
 * slot, which froglet_map_remove_slot would otherwise look for again. Whether the key was there.
 */
static inline bool froglet_map_remove_i64(FrogletMap *map, const FrogletMapDef *definition, int64_t key) {
    size_t mask = (size_t)map->index_mask;
    for (size_t position = froglet_map_position_i64(key) & mask;; position = (position + 1) & mask) {
        int32_t slot = map->index[position];
        if (slot == FROGLET_MAP_EMPTY)
            return false;
        if (slot < 0 || !froglet_map_key_matches(map, definition, slot, key))
            continue;
        froglet_map_unindex(map, position);
        FrogletMapHeld held = froglet_map_clear_entry(map, definition, slot);
        froglet_map_removed(map, definition, slot);
        froglet_map_let_go(definition, held);
        return true;
    }
}

/* `remove(key)` given the slot `find` returned: whether the key was there, removed if it was. */
static inline bool froglet_map_remove(FrogletMap *map, int64_t slot) {
    if (slot < 0)
        return false;
    froglet_map_remove_slot(map, slot);
    return true;
}

/* Lets go of what every entry holds, where it is counted. An Int key stays: a tombstone the index still leads to would be
 * found in place of the key FROGLET_MAP_NO_KEY. */
static inline void froglet_map_drop_entries(FrogletMap *map) {
    const FrogletMapDef *definition = map->definition;
    if (!froglet_map_counted(definition->key_kind) && !froglet_map_counted(definition->value_kind))
        return;
    for (int64_t slot = 0; slot < map->used; slot++) {
        if (froglet_map_alive(map, definition, slot))
            froglet_map_let_go(definition, froglet_map_take_entry(map, definition, slot));
    }
}

/* `clear()`: everything dropped, and the version moved only when there was something to drop. */
static inline void froglet_map_clear(FrogletMap *map) {
    if (map->count == 0)
        return;
    /* Empty before anything it held is let go, which can use it again (FrogletMapHeld). */
    FrogletMap held = *map;
    map->entries = NULL;
    map->index = (int32_t *)(uintptr_t)froglet_map_no_index;
    map->index_mask = 0;
    map->used = 0;
    map->count = 0;
    map->odd = 0;
    map->index_filled = 0;
    froglet_map_touch(map);
    froglet_map_drop_entries(&held);
    if (map->entries != NULL ||
            (froglet_map_capacity(&held) >= FROGLET_MAP_LARGE && held.count * 4 < froglet_map_capacity(&held))) {
        froglet_mem_free(held.entries);
        return;
    }
    memset(held.index, 0xFF, ((size_t)held.index_mask + 1) * sizeof(int32_t));
    map->entries = held.entries;
    map->index = held.index;
    map->index_mask = held.index_mask;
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

FROGLET_FREES void froglet_release_map(FrogletMap *map);
#ifndef FROGLET_FREES_ELSEWHERE
/* Frees a map whose count reached zero: what its entries hold, its block, then the cell itself. */
FROGLET_FREES void froglet_release_map(FrogletMap *map) {
    froglet_map_drop_entries(map);
    froglet_mem_free(map->entries);
    /* native-objects: a map the cycle collector still lists is left for it to free, coloured black — its
     * buffer would otherwise point at a cell already reused. */
    if (map->collector & FROGLET_BUFFERED) {
        map->entries = NULL;
        map->index = NULL;
        map->count = 0;
        map->used = 0;
        map->collector = FROGLET_BUFFERED | FROGLET_BLACK;
        return;
    }
    FROGLET_ON_DEAD();
    FROGLET_ON_DIED(map);
    int32_t pool_class = froglet_pool_class(sizeof(FrogletMap));
    if (pool_class < FROGLET_POOL_CLASSES && froglet_pool_depth[pool_class] < froglet_pool_capacity) {
        FrogletRecord *cell = (FrogletRecord *)(void *)map;
        *froglet_pool_link(cell) = froglet_pool[pool_class];
        froglet_pool[pool_class] = cell;
        froglet_pool_depth[pool_class]++;
    } else {
        froglet_mem_free(map);
    }
}
#endif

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
            if (FROGLET_IS_COLLECTION_KIND(value.kind))
                return froglet_collection_count(value);
            froglet_fail(status, FROGLET_NO_MEMBER, "This value has no property 'length'.");
            return 0;
    }
}

/* For froglet_truthy in froglet-rt.h: a String or a Map is true unless it is empty, as FletValue.IsTruthy says. */
static inline int64_t froglet_text_or_map_count(FrogletValue value) {
    return value.kind == FROGLET_STRING ? froglet_as_text(value)->length : froglet_as_map(value)->count;
}

#ifndef FROGLET_FREES_ELSEWHERE
FROGLET_FREES void froglet_release_text_or_map(FrogletValue value) {
    if (value.kind == FROGLET_STRING)
        froglet_release_text(froglet_as_text(value));
    else
        froglet_release_map(froglet_as_map(value));
}
#endif

/* ------------------------------------------------------------------------------------------------------
 * Display strings: what `str`, interpolation and `print` write, as FletValue.ToDisplayString renders it.
 *
 * The rendering is FletValueDisplayContext's, budgets included: one rendering writes at most 16 384
 * characters, the last 14 of them reserved for the `<output-limit>` marker that ends a cut rendering; visits at
 * most 4 096 values, the rendered one included; and stops at a depth of 256. Each of those is reproduced
 * because each changes the text: a list of 5 000 Ints displays its first 4 095 and then the marker.
 *
 * Layouts: a scalar is its own text, a String itself, null is `null`; a list is `[a, b]`, a map `{k: v}` in
 * insertion order, a record `Name(a, b)` — its values, not its field names — and an enum its variant's name,
 * followed by its payload in parentheses when it has one. Everything is read from the definitions the cells
 * already carry, so one function displays any value the native runtime holds; a typed record crossing by
 * value is displayed from its members with the same definition.
 * ------------------------------------------------------------------------------------------------------ */

#define FROGLET_DISPLAY_CHARACTERS ((int64_t)(16384 - 14))
#define FROGLET_DISPLAY_ELEMENTS ((int64_t)4096)
#define FROGLET_DISPLAY_DEPTH 256
#define FROGLET_DISPLAY_FAILED "FLET9033"

typedef struct FrogletDisplay {
    /* The text so far, a string only this rendering holds, grown in place. */
    FrogletString *text;
    int64_t remaining_characters;
    int64_t remaining_elements;
    bool limited;
    FrogletStatus *status;
    /* native-objects: the lists, maps, records and enums being displayed, outermost first. A value can
     * hold itself once lists and maps hold references; one met again shows FletValueDisplayContext's marker
     * instead of its contents. At most one per level of depth, which froglet_display_visit bounds. */
    const void *active[FROGLET_DISPLAY_DEPTH + 1];
    int active_count;
} FrogletDisplay;

/* Whether a composite is not already being displayed; if not, it is now. */
static inline bool froglet_display_enter(FrogletDisplay *display, const void *cell) {
    for (int index = 0; index < display->active_count; index++) {
        if (display->active[index] == cell)
            return false;
    }
    display->active[display->active_count++] = cell;
    return true;
}

static inline void froglet_display_leave(FrogletDisplay *display) { display->active_count--; }

static inline void froglet_display_begin(FrogletDisplay *display, FrogletStatus *status) {
    display->text = froglet_text_allocate(32, 0, status);
    display->remaining_characters = FROGLET_DISPLAY_CHARACTERS;
    display->remaining_elements = FROGLET_DISPLAY_ELEMENTS;
    display->limited = false;
    display->status = status;
    display->active_count = 0;
}

/* The rendering as a string the caller owns; an empty one if it could not be built. */
static inline FrogletValue froglet_display_end(FrogletDisplay *display) {
    if (display->text == NULL)
        return froglet_text_empty();
    froglet_text_canonicalise(display->text);
    return froglet_from_text(display->text);
}

/* Room for `more` units, in the two-byte form if `wide`: a text that meets its first wide unit is widened. */
static inline bool froglet_display_room(FrogletDisplay *display, int64_t more, int wide) {
    FrogletString *text = display->text;
    if (text == NULL)
        return false;
    if (wide && !text->wide) {
        FrogletString *widened = froglet_text_allocate((text->length + more) * 2, 1, display->status);
        if (widened == NULL)
            return false;
        froglet_text_copy(widened, 0, text, 0, text->length);
        widened->length = text->length;
        froglet_release_text(text);
        display->text = widened;
        return true;
    }
    FrogletString *grown = froglet_text_grow(text, text->length + more, display->status);
    if (grown == NULL)
        return false;
    display->text = grown;
    return true;
}

/* Bytes written as they are, outside the budget: the marker, which the budget already reserved. */
static inline void froglet_display_put(FrogletDisplay *display, const char *bytes, int64_t count) {
    if (count <= 0 || !froglet_display_room(display, count, 0))
        return;
    FrogletString *text = display->text;
    if (text->wide) {
        for (int64_t index = 0; index < count; index++)
            froglet_text_wide_units(text)[text->length + index] = (uint8_t)bytes[index];
    } else {
        memcpy(froglet_text_bytes(text) + text->length, bytes, (size_t)count);
    }
    text->length += count;
}

/* FletValueDisplayContext.Limit: the marker, once, and nothing more after it. */
static inline void froglet_display_limit(FrogletDisplay *display) {
    if (display->limited)
        return;
    display->limited = true;
    display->remaining_characters = 0;
    froglet_display_put(display, "<output-limit>", 14);
}

/* FletValueDisplayContext.TryVisit. */
static inline bool froglet_display_visit(FrogletDisplay *display, int depth) {
    if (display->limited || depth >= FROGLET_DISPLAY_DEPTH || display->remaining_elements == 0)
        return false;
    display->remaining_elements--;
    return true;
}

/* FletValueDisplayContext.Append, of characters that are all one byte: all of it, or what fits and the marker. */
static inline void froglet_display_append(FrogletDisplay *display, const char *bytes, int64_t count) {
    if (display->limited || count == 0)
        return;
    if (count <= display->remaining_characters) {
        froglet_display_put(display, bytes, count);
        display->remaining_characters -= count;
        return;
    }
    froglet_display_put(display, bytes, display->remaining_characters);
    display->limited = true;
    display->remaining_characters = 0;
    froglet_display_put(display, "<output-limit>", 14);
}

/* The same for a string, which is cut one unit sooner when the cut would split a surrogate pair. */
static inline void froglet_display_append_text(FrogletDisplay *display, const FrogletString *source) {
    if (display->limited || source->length == 0)
        return;
    int64_t count = source->length;
    bool cut = count > display->remaining_characters;
    if (cut) {
        count = display->remaining_characters;
        if (count > 0 && count < source->length) {
            uint16_t last = froglet_text_unit(source, count - 1);
            if (last >= 0xD800u && last <= 0xDBFFu)
                count--;
        }
    }
    if (count > 0 && froglet_display_room(display, count, source->wide)) {
        froglet_text_copy(display->text, display->text->length, source, 0, count);
        display->text->length += count;
    }
    if (cut) {
        display->limited = true;
        display->remaining_characters = 0;
        froglet_display_put(display, "<output-limit>", 14);
    } else {
        display->remaining_characters -= count;
    }
}

static inline void froglet_display_i64(FrogletDisplay *display, int64_t value) {
    char buffer[24];
    int start = froglet_format_i64(value, buffer);
    froglet_display_append(display, buffer + start, 24 - start);
}

static inline void froglet_display_f64(FrogletDisplay *display, double value) {
    char buffer[32];
    int length = froglet_format_f64(value, buffer);
    froglet_display_append(display, buffer, length);
}

static inline void froglet_display_bool(FrogletDisplay *display, bool value) {
    froglet_display_append(display, value ? "true" : "false", value ? 4 : 5);
}

FROGLET_MAYBE_UNUSED static void froglet_display_value(FrogletDisplay *display, FrogletValue value, int depth);
/* The collections of froglet-rt-collections.h, displayed there. */
FROGLET_MAYBE_UNUSED static void froglet_display_collection(FrogletDisplay *display, FrogletValue value, int depth);
FROGLET_MAYBE_UNUSED static void froglet_display_members(FrogletDisplay *display, const FrogletRecordDef *definition,
    const char *members, int depth);

/* A scalar or a string, already visited. */
static inline void froglet_display_scalar(FrogletDisplay *display, FrogletValue value) {
    switch (value.kind) {
        case FROGLET_NULL:
            froglet_display_append(display, "null", 4);
            return;
        case FROGLET_BOOL:
            froglet_display_bool(display, froglet_as_bool(value));
            return;
        case FROGLET_INTEGER:
            froglet_display_i64(display, froglet_as_i64(value));
            return;
        case FROGLET_FLOAT:
            froglet_display_f64(display, froglet_as_f64(value));
            return;
        case FROGLET_STRING:
            froglet_display_append_text(display, froglet_as_text(value));
            return;
        default:
            return;
    }
}

/* A field of a typed record, at its own address: a scalar of any width, or a record held inline. */
static inline void froglet_display_slot(FrogletDisplay *display, const FrogletFieldSlot *slot, const char *at,
        int depth) {
    if (slot->kind == FROGLET_RECORD) {
        if (!froglet_display_visit(display, depth)) {
            froglet_display_limit(display);
            return;
        }
        froglet_display_members(display, slot->record, at, depth);
        return;
    }
    if (!froglet_display_visit(display, depth)) {
        froglet_display_limit(display);
        return;
    }
    froglet_display_scalar(display, froglet_slot_read_at(at, slot));
}

static inline void froglet_display_cstr(FrogletDisplay *display, const char *source);

/* A name that the program gave, UTF-8: most are ASCII, whose bytes are the characters. */
static inline void froglet_display_word(FrogletDisplay *display, const char *name) {
    for (const char *at = name; *at != '\0'; at++) {
        if ((unsigned char)*at >= 0x80u) {
            froglet_display_cstr(display, name);
            return;
        }
    }
    froglet_display_append(display, name, (int64_t)strlen(name));
}

/* The name a definition displays with: an enum variant's definition is named Enum.Variant, a record's Name. */
static inline void froglet_display_name(FrogletDisplay *display, const FrogletRecordDef *definition, bool variant) {
    const char *name = definition->name;
    if (variant) {
        const char *dot = strrchr(name, '.');
        if (dot != NULL)
            name = dot + 1;
    }
    froglet_display_word(display, name);
}

/*
 * FormatNamedValues over a typed record's members, which sit at `members` exactly as the cell holds them
 * after its header — the value struct and an inline record share that layout.
 */
FROGLET_MAYBE_UNUSED static void froglet_display_members(FrogletDisplay *display, const FrogletRecordDef *definition,
        const char *members, int depth) {
    froglet_display_name(display, definition, false);
    froglet_display_append(display, "(", 1);
    for (int32_t field = 0; field < definition->field_count; field++) {
        if (display->limited)
            break;
        if (field > 0)
            froglet_display_append(display, ", ", 2);
        const FrogletFieldSlot *slot = &definition->slots[field];
        froglet_display_slot(display, slot, members + (slot->offset - sizeof(FrogletRecordHeader)), depth + 1);
    }
    if (!display->limited)
        froglet_display_append(display, ")", 1);
}

/* A record crossing by value, displayed as the value it is: visited, then its members. */
static inline void froglet_display_record_value(FrogletDisplay *display, const FrogletRecordDef *definition,
        const void *members, int depth) {
    if (!froglet_display_visit(display, depth)) {
        froglet_display_limit(display);
        return;
    }
    froglet_display_members(display, definition, (const char *)members, depth);
}

/* One element of a typed list, at its own address. */
static inline void froglet_display_element(FrogletDisplay *display, const FrogletListDef *definition,
        const char *at, int depth) {
    if (definition->element_kind == FROGLET_RECORD) {
        froglet_display_record_value(display, definition->record, at, depth);
        return;
    }
    /* native-objects: a list of references — strings, lists, functions — holds each element as a value. */
    if (definition->holds_references) {
        froglet_display_value(display, froglet_element_lent(definition, at), depth);
        return;
    }
    FrogletFieldSlot slot = { 0, definition->element_kind, NULL };
    froglet_display_slot(display, &slot, at, depth);
}

/* A map's key or value, by the kind its definition stores it as. */
static inline void froglet_display_entry_part(FrogletDisplay *display, uint8_t kind, const char *at, int depth) {
    if (kind == FROGLET_MAP_TEXT) {
        froglet_display_value(display, froglet_part_read(kind, at), depth);
        return;
    }
    if (froglet_map_counted(kind)) {
        FrogletValue text;
        memcpy(&text, at, sizeof text);
        froglet_display_value(display, text, depth);
        return;
    }
    FrogletFieldSlot slot = { 0, kind, NULL };
    froglet_display_slot(display, &slot, at, depth);
}

/* Any value the native runtime holds, visited here: the one function `str` of a dynamic value comes down to. */
static inline FrogletValue froglet_text_from_cstr(const char *source, FrogletStatus *status);

/* A C string of the runtime's — an Error's code or message, UTF-8 — counted in UTF-16 units as the interpreter counts
 * the characters it displays. */
static inline void froglet_display_cstr(FrogletDisplay *display, const char *source) {
    if (display->limited)
        return;
    FrogletValue text = froglet_text_from_cstr(source, display->status);
    if (froglet_failed(display->status)) {
        display->limited = true;
        return;
    }
    froglet_display_append_text(display, froglet_as_text(text));
    froglet_release(&text);
}

FROGLET_MAYBE_UNUSED static void froglet_display_value(FrogletDisplay *display, FrogletValue value, int depth) {
    if (!froglet_display_visit(display, depth)) {
        froglet_display_limit(display);
        return;
    }
    switch (value.kind) {
        case FROGLET_NULL:
        case FROGLET_BOOL:
        case FROGLET_INTEGER:
        case FROGLET_FLOAT:
        case FROGLET_STRING:
            froglet_display_scalar(display, value);
            return;
        case FROGLET_RECORD:
        case FROGLET_ENUM: {
            const FrogletRecord *cell = froglet_as_record(value);
            const FrogletRecordDef *definition = froglet_definition_of(cell);
            bool variant = value.kind == FROGLET_ENUM;
            if (variant && froglet_field_count_of(cell) == 0) {
                froglet_display_name(display, definition, true);
                return;
            }
            if (definition->slots != NULL) {
                froglet_display_members(display, definition, (const char *)cell + sizeof(FrogletRecordHeader), depth);
                return;
            }
            if (!froglet_display_enter(display, cell)) {
                froglet_display_append(display, "<cycle>", 7);
                return;
            }
            froglet_display_name(display, definition, variant);
            froglet_display_append(display, "(", 1);
            for (int32_t field = 0; field < froglet_field_count_of(cell); field++) {
                if (display->limited)
                    break;
                if (field > 0)
                    froglet_display_append(display, ", ", 2);
                froglet_display_value(display, froglet_record_part(cell, field), depth + 1);
            }
            if (!display->limited)
                froglet_display_append(display, ")", 1);
            froglet_display_leave(display);
            return;
        }
        case FROGLET_LIST: {
            const FrogletList *list = froglet_as_list(value);
            const FrogletListDef *definition = list->definition;
            if (!froglet_display_enter(display, list)) {
                froglet_display_append(display, "[...]", 5);
                return;
            }
            froglet_display_append(display, "[", 1);
            for (int64_t index = 0; index < list->count && !display->limited; index++) {
                if (index > 0)
                    froglet_display_append(display, ", ", 2);
                if (!display->limited)
                    froglet_display_element(display, definition,
                        (const char *)list->items + (size_t)index * definition->element_size, depth + 1);
            }
            if (!display->limited)
                froglet_display_append(display, "]", 1);
            froglet_display_leave(display);
            return;
        }
        case FROGLET_MAP: {
            const FrogletMap *map = froglet_as_map(value);
            const FrogletMapDef *definition = map->definition;
            if (!froglet_display_enter(display, map)) {
                froglet_display_append(display, "{...}", 5);
                return;
            }
            froglet_display_append(display, "{", 1);
            bool first = true;
            for (int64_t slot = 0; slot < map->used; slot++) {
                if (!froglet_map_alive(map, definition, slot))
                    continue;
                if (display->limited)
                    break;
                if (!first)
                    froglet_display_append(display, ", ", 2);
                first = false;
                if (display->limited)
                    break;
                const char *entry = froglet_map_entry(map, slot);
                froglet_display_entry_part(display, definition->key_kind, entry + definition->key_offset, depth + 1);
                if (display->limited)
                    break;
                froglet_display_append(display, ": ", 2);
                if (!display->limited)
                    froglet_display_entry_part(display, definition->value_kind, entry + definition->value_offset,
                        depth + 1);
            }
            if (!display->limited)
                froglet_display_append(display, "}", 1);
            froglet_display_leave(display);
            return;
        }
        case FROGLET_OBJECT: {
            /* native-objects: FormatObject — the instance enters the rendering, then its `toString` hook's
             * result is displayed one level deeper. Without a hook the virtual machine writes the class name
             * and an identity number, which the native runtime does not keep: the program stops instead. */
            const FrogletObject *object = froglet_as_object(value);
            /* An instance whose hook is running — `str(this)` inside its own `toString` — is a cycle too, though
             * the inner display is another rendering: the interpreter's hook guard answers it with the marker. */
            if ((object->hooks & 2u) || !froglet_display_enter(display, object)) {
                froglet_display_append(display, "<cycle>", 7);
                return;
            }
            /* A boxed struct without a hook: FormatObjectFields, one level deeper as GetObjectDisplayString is. */
            if (froglet_class_of(object)->to_string == NULL && froglet_class_of(object)->value_layout != NULL) {
                froglet_display_members(display, froglet_class_of(object)->value_layout, froglet_struct_members(value), depth + 1);
                froglet_display_leave(display);
                return;
            }
            if (froglet_class_of(object)->to_string == NULL && froglet_class_of(object)->boxed_fields) {
                froglet_display_word(display, froglet_class_of(object)->name);
                froglet_display_append(display, "(", 1);
                const FrogletPlace *places = froglet_class_of(object)->places;
                uint16_t fields = places == NULL ? froglet_class_of(object)->reference_count : froglet_class_of(object)->place_count;
                for (uint16_t field = 0; field < fields && !display->limited; field++) {
                    FrogletValue held = places == NULL ? froglet_reference_part(object, field)
                        : froglet_place_read((const char *)object + places[field].offset, places[field].tag);
                    if (field > 0)
                        froglet_display_append(display, ", ", 2);
                    if (!display->limited)
                        froglet_display_value(display, held, depth + 2);
                }
                if (!display->limited)
                    froglet_display_append(display, ")", 1);
                froglet_display_leave(display);
                return;
            }
            if (froglet_class_of(object)->to_string == NULL) {
                froglet_fail(display->status, "FLET9032",
                    "The native runtime does not keep the identity number an instance displays with.");
                display->limited = true;
                froglet_display_leave(display);
                return;
            }
            FrogletValue text = froglet_class_of(object)->to_string(value, display->status);
            if (froglet_failed(display->status))
                display->limited = true;
            else
                froglet_display_value(display, text, depth + 1);
            froglet_release(&text);
            froglet_display_leave(display);
            return;
        }
        case FROGLET_FUNCTION:
            /* native-objects: FletValue.ToDisplayString of any function value. */
            froglet_display_append(display, "<function>", 10);
            return;
        case FROGLET_ERROR: {
            /* A boxed Error — the payload of an Err, an Any — is FormatError's `Error(<code>): <message>`. A runtime
             * failure whose message the interpreter writes otherwise (froglet_message_is_exact) has no exact
             * rendering here, and stops the program as any value the runtime cannot display does. */
            froglet_error_value error = ((const FrogletErrorCell *)(const void *)froglet_as_record(value))->error;
            if (!error.exact) {
                froglet_fail(display->status, FROGLET_DISPLAY_FAILED, "The native runtime cannot display this value.");
                return;
            }
            froglet_display_append(display, "Error(", 6);
            froglet_display_cstr(display, error.code);
            froglet_display_append(display, "): ", 3);
            froglet_display_cstr(display, error.message);
            return;
        }
        case FROGLET_HANDLE: {
            /* A page value shows its type, as a browser's console names a node: <Element>. */
            const char *name = froglet_handle_type_name(value.auxiliary);
            froglet_display_append(display, "<", 1);
            froglet_display_append(display, name, (int64_t)strlen(name));
            froglet_display_append(display, ">", 1);
            return;
        }
        case FROGLET_LENGTH: {
            char buffer[32];
            int length = froglet_format_f64(froglet_as_f64(value), buffer);
            froglet_display_append(display, buffer, length);
            const char *unit = froglet_length_unit_text(value.auxiliary);
            froglet_display_append(display, unit, (int64_t)strlen(unit));
            return;
        }
        case FROGLET_LENGTH_UNIT: {
            const char *unit = froglet_length_unit_text((uint8_t)value.payload.bits);
            froglet_display_append(display, unit, (int64_t)strlen(unit));
            return;
        }
        default:
            if (FROGLET_IS_COLLECTION_KIND(value.kind)) {
                froglet_display_collection(display, value, depth);
                return;
            }
            /* A kind this file does not know how the virtual machine displays: never silently wrong. A class
             * instance shows its identity number, which the native runtime does not keep; the C backend
             * refuses to display a value that can be one. */
            froglet_fail(display->status, FROGLET_DISPLAY_FAILED, "The native runtime cannot display this value.");
            return;
    }
}

/* `str` of any value the runtime holds as a dynamic value. */
static inline FrogletValue froglet_text_display_value(FrogletValue value, FrogletStatus *status) {
    if (value.kind == FROGLET_STRING)
        return froglet_text_display(value, status);
    FrogletDisplay display;
    froglet_display_begin(&display, status);
    froglet_display_value(&display, value, 0);
    return froglet_display_end(&display);
}

/* `str` of a typed record crossing by value. */
static inline FrogletValue froglet_text_display_record(const FrogletRecordDef *definition, const void *members,
        FrogletStatus *status) {
    FrogletDisplay display;
    froglet_display_begin(&display, status);
    froglet_display_record_value(&display, definition, members, 0);
    return froglet_display_end(&display);
}

/* `str` of a Float. */
static inline FrogletValue froglet_text_from_f64(double value, FrogletStatus *status) {
    char buffer[32];
    int length = froglet_format_f64(value, buffer);
    FrogletString *text = froglet_text_allocate(length + FROGLET_TEXT_SPARE, 0, status);
    if (text == NULL)
        return froglet_null();
    memcpy(froglet_text_bytes(text), buffer, (size_t)length);
    text->length = length;
    return froglet_from_text(text);
}

/* `print` of a Float, and of any value through its display string. */
static inline void froglet_print_f64(double value) {
    char buffer[32];
    int length = froglet_format_f64(value, buffer);
    fwrite(buffer, 1, (size_t)length, stdout);
}

/* A rendering that failed — a `toString` hook's failure — writes nothing, as print writes nothing for it. */
static inline void froglet_print_value(FrogletValue value, FrogletStatus *status) {
    FrogletValue text = froglet_text_display_value(value, status);
    if (!froglet_failed(status) && text.kind == FROGLET_STRING)
        froglet_print_whole_text(text);
    froglet_release(&text);
}

static inline void froglet_print_record(const FrogletRecordDef *definition, const void *members,
        FrogletStatus *status) {
    FrogletValue text = froglet_text_display_record(definition, members, status);
    if (!froglet_failed(status) && text.kind == FROGLET_STRING)
        froglet_print_whole_text(text);
    froglet_release(&text);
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
    /* native-objects: the copy holds each element of a list of references too. */
    if (source->definition->holds_references) {
        for (int64_t index = 0; index < elements; index++)
            (void)froglet_retain(froglet_element_lent(source->definition, out + (size_t)index * size));
    }
    list->count = elements;
    return result;
}

/* ---- strings crossing as UTF-8 ------------------------------------------------------------------------
 * A library's boundary (froglet-rt-lib.h) and the page and Json runtimes (FletCDom.cs) of every native program. */

/* How a call ended; the public header names the same values <LIB>_OK, <LIB>_ERR, <LIB>_FAILED, <LIB>_MISUSE. */
#define FROGLET_LIB_OK 0
/* The function returned Result.Err: the error is the Err payload. */
#define FROGLET_LIB_ERR 1
/* The Froglet code failed: a `throw`, or a runtime error such as an overflow or running out of memory. */
#define FROGLET_LIB_FAILED 2
/* The caller broke the contract: a null pointer, a wrong or released handle, bytes that are not UTF-8. */
#define FROGLET_LIB_MISUSE 3

/*
 * A String from `length` bytes of UTF-8, which need not end in a NUL and may contain one. Strict: an overlong form,
 * a surrogate, a code point above U+10FFFF or a truncated sequence is not UTF-8, and the call is refused rather
 * than given replacement characters the caller never wrote. The String is canonical, one byte a unit while every
 * unit fits, as every String the runtime builds is.
 *
 * Returns FROGLET_LIB_OK with `*out` owned, FROGLET_LIB_MISUSE for bytes that are not UTF-8 (or NULL with a length),
 * FROGLET_LIB_FAILED with `status` set when the String cannot be allocated.
 */
static inline int32_t froglet_lib_text_from_utf8(const char *utf8, size_t length, FrogletValue *out,
        FrogletStatus *status) {
    *out = froglet_null();
    if (length == 0) {
        *out = froglet_text_empty();
        return FROGLET_LIB_OK;
    }
    if (utf8 == NULL)
        return FROGLET_LIB_MISUSE;
    const uint8_t *bytes = (const uint8_t *)utf8;
    int64_t units = 0;
    int wide = 0;
    for (int pass = 0; pass < 2; pass++) {
        FrogletString *text = NULL;
        if (pass == 1) {
            text = froglet_text_allocate(units, wide, status);
            if (text == NULL)
                return FROGLET_LIB_FAILED;
        }
        int64_t unit = 0;
        size_t index = 0;
        while (index < length) {
            uint32_t lead = bytes[index];
            uint32_t point;
            size_t size;
            if (lead < 0x80u) {
                point = lead;
                size = 1;
            } else if (lead >= 0xC2u && lead <= 0xDFu) {
                point = lead & 0x1Fu;
                size = 2;
            } else if (lead >= 0xE0u && lead <= 0xEFu) {
                point = lead & 0x0Fu;
                size = 3;
            } else if (lead >= 0xF0u && lead <= 0xF4u) {
                point = lead & 0x07u;
                size = 4;
            } else {
                return FROGLET_LIB_MISUSE;
            }
            if (size > length - index)
                return FROGLET_LIB_MISUSE;
            for (size_t next = 1; next < size; next++) {
                uint32_t continuation = bytes[index + next];
                if ((continuation & 0xC0u) != 0x80u)
                    return FROGLET_LIB_MISUSE;
                point = (point << 6) | (continuation & 0x3Fu);
            }
            /* Overlong forms, surrogates and points past Unicode's end are not UTF-8. */
            if ((size == 3 && point < 0x800u) || (size == 4 && (point < 0x10000u || point > 0x10FFFFu)) ||
                    (point >= 0xD800u && point <= 0xDFFFu))
                return FROGLET_LIB_MISUSE;
            index += size;
            if (pass == 0) {
                units += point >= 0x10000u ? 2 : 1;
                if (point > 0xFFu)
                    wide = 1;
                if (units > FROGLET_TEXT_MAX_LENGTH) {
                    froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A Froglet string would exceed the longest string.");
                    return FROGLET_LIB_FAILED;
                }
                continue;
            }
            if (point >= 0x10000u) {
                point -= 0x10000u;
                froglet_text_wide_units(text)[unit++] = (uint16_t)(0xD800u + (point >> 10));
                froglet_text_wide_units(text)[unit++] = (uint16_t)(0xDC00u + (point & 0x3FFu));
            } else if (wide) {
                froglet_text_wide_units(text)[unit++] = (uint16_t)point;
            } else {
                froglet_text_bytes(text)[unit++] = (uint8_t)point;
            }
        }
        if (pass == 1) {
            text->length = units;
            *out = froglet_from_text(text);
        }
    }
    return FROGLET_LIB_OK;
}

/* How many of the bytes of UTF-8 from `at` are ASCII, up to the first that is not, by eights: most of what a program reads. */
static inline size_t froglet_utf8_plain(const uint8_t *bytes, size_t length, size_t at) {
    size_t from = at;
    uint64_t eight;
    while (length - at >= 8) {
        memcpy(&eight, bytes + at, 8);
        if ((eight & 0x8080808080808080ull) != 0)
            break;
        at += 8;
    }
    return at - from;
}

/*
 * A String as `malloc`ed UTF-8 with a NUL after its `*length` bytes, encoded as .NET encodes one and as `print`
 * writes it: a lone surrogate becomes U+FFFD. Returns NULL when out of memory.
 */
static inline char *froglet_lib_text_to_utf8(FrogletValue value, size_t *length) {
    const FrogletString *text = froglet_as_text(value);
    size_t bytes = 0;
    for (int pass = 0; pass < 2; pass++) {
        uint8_t *out = NULL;
        if (pass == 1) {
            out = (uint8_t *)malloc(bytes + 1);
            if (out == NULL)
                return NULL;
        }
        size_t at = 0;
        for (int64_t index = 0; index < text->length; index++) {
            if (!text->wide) {
                /* A byte a unit: those that are ASCII go as they are. */
                size_t plain = froglet_utf8_plain(froglet_text_bytes(text), (size_t)text->length, (size_t)index);
                if (plain > 0) {
                    if (pass == 1)
                        memcpy(out + at, froglet_text_bytes(text) + index, plain);
                    at += plain;
                    index += (int64_t)plain - 1;
                    continue;
                }
            }
            uint32_t point = froglet_text_unit(text, index);
            if (point >= 0xD800u && point <= 0xDBFFu && index + 1 < text->length) {
                uint32_t low = froglet_text_unit(text, index + 1);
                if (low >= 0xDC00u && low <= 0xDFFFu) {
                    point = 0x10000u + ((point - 0xD800u) << 10) + (low - 0xDC00u);
                    index++;
                }
            }
            if (point >= 0xD800u && point <= 0xDFFFu)
                point = 0xFFFDu;
            uint8_t encoded[4];
            size_t size;
            if (point < 0x80u) {
                encoded[0] = (uint8_t)point;
                size = 1;
            } else if (point < 0x800u) {
                encoded[0] = (uint8_t)(0xC0u | (point >> 6));
                encoded[1] = (uint8_t)(0x80u | (point & 0x3Fu));
                size = 2;
            } else if (point < 0x10000u) {
                encoded[0] = (uint8_t)(0xE0u | (point >> 12));
                encoded[1] = (uint8_t)(0x80u | ((point >> 6) & 0x3Fu));
                encoded[2] = (uint8_t)(0x80u | (point & 0x3Fu));
                size = 3;
            } else {
                encoded[0] = (uint8_t)(0xF0u | (point >> 18));
                encoded[1] = (uint8_t)(0x80u | ((point >> 12) & 0x3Fu));
                encoded[2] = (uint8_t)(0x80u | ((point >> 6) & 0x3Fu));
                encoded[3] = (uint8_t)(0x80u | (point & 0x3Fu));
                size = 4;
            }
            if (pass == 1)
                memcpy(out + at, encoded, size);
            at += size;
        }
        if (pass == 0) {
            bytes = at;
            continue;
        }
        out[at] = '\0';
        *length = at;
        return (char *)out;
    }
    return NULL;
}

/* The collections beside List and Map. FletCCompiler splices this file in place of the line, as it does this one. */
#include "froglet-rt-collections.h"

#endif /* FROGLET_RT_TEXT_H */
