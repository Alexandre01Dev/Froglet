/* std.fory and std.codec (Bundled/std.fory, Bundled/std.codec) in a native program: values to bytes and back by their
 * static types, in the Apache Fory XLang format, as JSON, or raw. Each call takes the runtime's name of its type first.
 * Included by fletllvm-full-rt.c.
 *
 * Froglet.Fory/ is what this does, call by call: the bytes, the values, the messages and the order in which what is wrong
 * is found. A type becomes a plan once, from the records and the enums the program declares, and both directions follow
 * it.
 *
 * Names and messages are C strings in UTF-8 that keep what a String can hold beside characters: U+0000 is C0 80, and half
 * a surrogate pair its three bytes, as froglet_text_from_cstr reads them. Two are equal when their Strings are. */

/* ── What is wrong ───────────────────────────────────────────────────────────────────────────────────────── */

/* The kinds of exception the reference throws, which its callers word one by one. */
enum {
    FLETLLVM_FORY_FINE = 0,
    FLETLLVM_FORY_FORMAT,    /* ForyFormatException */
    FLETLLVM_FORY_ENCODE,    /* ForyEncodeException */
    FLETLLVM_FORY_INVALID,   /* InvalidOperationException */
    FLETLLVM_FORY_OVERFLOW,  /* OverflowException */
    FLETLLVM_FORY_OTHER,     /* IndexOutOfRangeException */
    FLETLLVM_FORY_JSON,      /* a JSON text, or its shape */
    FLETLLVM_FORY_STOPPED    /* the status holds the failure */
};

/* One call. */
typedef struct FletLlvmFory {
    FletLlvmModule *mod;
    FrogletStatus *status;
    int wrong;
    FletLlvmText said;
} FletLlvmFory;

/* Always false, as what is wrong ends the call. */
static bool fletllvm_fory_wrong(FletLlvmFory *fory, int wrong, const char *format, ...) {
    if (fory->wrong != FLETLLVM_FORY_FINE)
        return false;
    fory->wrong = wrong;
    va_list values;
    va_start(values, format);
    fletllvm_say_list(&fory->said, format, values);
    va_end(values);
    return false;
}

/* Whether the runtime itself did what it was asked. */
static bool fletllvm_fory_went(FletLlvmFory *fory) {
    if (!froglet_failed(fory->status))
        return true;
    if (fory->wrong == FLETLLVM_FORY_FINE)
        fory->wrong = FLETLLVM_FORY_STOPPED;
    return false;
}

static bool fletllvm_fory_no_memory(FletLlvmFory *fory) {
    if (!froglet_failed(fory->status))
        froglet_fail(fory->status, FROGLET_OUT_OF_MEMORY, "Out of memory encoding or decoding a message.");
    return fletllvm_fory_went(fory);
}

static bool fletllvm_fory_outside(FletLlvmFory *fory) {
    return fletllvm_fory_wrong(fory, FLETLLVM_FORY_OTHER, "Index was outside the bounds of the array.");
}

static bool fletllvm_fory_expected(FletLlvmFory *fory, const char *expected, const FrogletValue *found) {
    return fletllvm_fory_wrong(fory, FLETLLVM_FORY_INVALID, "Expected %s, found %s.", expected, fletllvm_json_kind_of(found));
}

/* ── Texts ───────────────────────────────────────────────────────────────────────────────────────────────── */

/* One code point, or half a pair, as the C strings above hold it: how many bytes. */
static int fletllvm_fory_point(uint32_t point, char to[4]) {
    if (point != 0 && point < 0x80u) {
        to[0] = (char)point;
        return 1;
    }
    if (point < 0x800u) {
        to[0] = (char)(0xC0u | point >> 6);
        to[1] = (char)(0x80u | (point & 0x3Fu));
        return 2;
    }
    if (point < 0x10000u) {
        to[0] = (char)(0xE0u | point >> 12);
        to[1] = (char)(0x80u | (point >> 6 & 0x3Fu));
        to[2] = (char)(0x80u | (point & 0x3Fu));
        return 3;
    }
    to[0] = (char)(0xF0u | point >> 18);
    to[1] = (char)(0x80u | (point >> 12 & 0x3Fu));
    to[2] = (char)(0x80u | (point >> 6 & 0x3Fu));
    to[3] = (char)(0x80u | (point & 0x3Fu));
    return 4;
}

/* The code point at *at, which goes past it; half a pair as it is. */
static uint32_t fletllvm_fory_next(const FrogletString *text, int64_t *at) {
    uint32_t unit = froglet_text_unit(text, (*at)++);
    if (fletllvm_is_high(unit) && *at < text->length && fletllvm_is_low(froglet_text_unit(text, *at)))
        unit = 0x10000u + ((unit - 0xD800u) << 10) + (froglet_text_unit(text, (*at)++) - 0xDC00u);
    return unit;
}

/* A String as such a C string, on the heap. */
static char *fletllvm_fory_cstr(FletLlvmFory *fory, FrogletValue value) {
    const FrogletString *text = froglet_as_text(value);
    char *made = (char *)malloc((size_t)text->length * 3 + 1);
    if (made == NULL) {
        fletllvm_fory_no_memory(fory);
        return NULL;
    }
    size_t length = 0;
    for (int64_t at = 0; at < text->length;)
        length += (size_t)fletllvm_fory_point(fletllvm_fory_next(text, &at), made + length);
    made[length] = '\0';
    return made;
}

/* The same of bytes that should be UTF-8, read as .NET reads them, into `to`, which has room for three times as many. */
static size_t fletllvm_fory_read_utf8(const uint8_t *bytes, size_t length, char *to) {
    size_t made = 0;
    for (size_t at = 0; at < length;)
        made += (size_t)fletllvm_fory_point(froglet_utf8_next(bytes, length, &at), to + made);
    to[made] = '\0';
    return made;
}

/* Makes the C string the UTF-8 .NET writes, in place: half a pair is U+FFFD, and U+0000 one byte. How many bytes. */
static size_t fletllvm_fory_as_utf8(char *text, size_t length) {
    size_t made = 0;
    for (size_t at = 0; at < length;) {
        unsigned char lead = (unsigned char)text[at];
        if (lead == 0xC0u) {
            text[made++] = '\0';
            at += 2;
        } else if (lead == 0xEDu && (unsigned char)text[at + 1] >= 0xA0u) {
            memcpy(text + made, "\xEF\xBF\xBD", 3);
            made += 3;
            at += 3;
        } else {
            text[made++] = text[at++];
        }
    }
    return made;
}

/* ── Bytes written ───────────────────────────────────────────────────────────────────────────────────────── */

typedef struct FletLlvmForyBytes {
    uint8_t *bytes;
    size_t length;
    size_t capacity;
    uint8_t at_hand[512];
} FletLlvmForyBytes;

static void fletllvm_fory_bytes_start(FletLlvmForyBytes *to) {
    to->bytes = to->at_hand;
    to->length = 0;
    to->capacity = sizeof to->at_hand;
}

static void fletllvm_fory_bytes_end(FletLlvmForyBytes *to) {
    if (to->bytes != to->at_hand)
        free(to->bytes);
}

/* Room for `count` more bytes, which the caller writes and counts; NULL when there is no memory. */
static uint8_t *fletllvm_fory_room(FletLlvmFory *fory, FletLlvmForyBytes *to, size_t count) {
    if (to->capacity - to->length < count) {
        size_t capacity = to->capacity * 2 > to->length + count ? to->capacity * 2 : to->length + count;
        uint8_t *grown = (uint8_t *)realloc(to->bytes == to->at_hand ? NULL : to->bytes, capacity);
        if (grown == NULL) {
            fletllvm_fory_no_memory(fory);
            return NULL;
        }
        if (to->bytes == to->at_hand)
            memcpy(grown, to->at_hand, to->length);
        to->bytes = grown;
        to->capacity = capacity;
    }
    return to->bytes + to->length;
}

static bool fletllvm_fory_put(FletLlvmFory *fory, FletLlvmForyBytes *to, uint8_t byte) {
    uint8_t *at = fletllvm_fory_room(fory, to, 1);
    if (at == NULL)
        return false;
    *at = byte;
    to->length++;
    return true;
}

static bool fletllvm_fory_put_all(FletLlvmFory *fory, FletLlvmForyBytes *to, const void *bytes, size_t count) {
    uint8_t *at = fletllvm_fory_room(fory, to, count);
    if (at == NULL)
        return false;
    if (count > 0)
        memcpy(at, bytes, count);
    to->length += count;
    return true;
}

/* The `size` low bytes of a number, the lowest first. */
static void fletllvm_fory_store(uint8_t *at, uint64_t bits, int size) {
    for (int index = 0; index < size; index++)
        at[index] = (uint8_t)(bits >> (8 * index));
}

static uint64_t fletllvm_fory_load(const uint8_t *at, int size) {
    uint64_t bits = 0;
    for (int index = 0; index < size; index++)
        bits |= (uint64_t)at[index] << (8 * index);
    return bits;
}

static bool fletllvm_fory_put_fixed(FletLlvmFory *fory, FletLlvmForyBytes *to, uint64_t bits, int size) {
    uint8_t *at = fletllvm_fory_room(fory, to, (size_t)size);
    if (at == NULL)
        return false;
    fletllvm_fory_store(at, bits, size);
    to->length += (size_t)size;
    return true;
}

/* A varuint64: up to eight groups of seven bits, then a ninth byte that holds the last eight. A varuint32 is the same,
 * since it never takes more than five. */
static bool fletllvm_fory_put_var(FletLlvmFory *fory, FletLlvmForyBytes *to, uint64_t value) {
    uint8_t *at = fletllvm_fory_room(fory, to, 9);
    if (at == NULL)
        return false;
    int count = 0;
    while (count < 8 && value >= 0x80u) {
        at[count++] = (uint8_t)(value | 0x80u);
        value >>= 7;
    }
    at[count++] = (uint8_t)value;
    to->length += (size_t)count;
    return true;
}

static inline uint64_t fletllvm_fory_zigzag(int64_t value) { return (uint64_t)value << 1 ^ (uint64_t)(value >> 63); }

/* ── MurmurHash3 x64_128, its first half ─────────────────────────────────────────────────────────────────── */

static inline uint64_t fletllvm_fory_turn(uint64_t bits, int by) { return bits << by | bits >> (64 - by); }

static uint64_t fletllvm_fory_mix(uint64_t k) {
    k = (k ^ k >> 33) * 0xff51afd7ed558ccdull;
    k = (k ^ k >> 33) * 0xc4ceb9fe1a85ec53ull;
    return k ^ k >> 33;
}

static uint64_t fletllvm_fory_hash(const uint8_t *bytes, size_t length) {
    const uint64_t c1 = 0x87c37b91114253d5ull, c2 = 0x4cf5ad432745937full;
    uint64_t h1 = 47, h2 = 47;
    size_t at = 0;
    for (; at + 16 <= length; at += 16) {
        h1 ^= fletllvm_fory_turn(fletllvm_fory_load(bytes + at, 8) * c1, 31) * c2;
        h1 = (fletllvm_fory_turn(h1, 27) + h2) * 5 + 0x52dce729u;
        h2 ^= fletllvm_fory_turn(fletllvm_fory_load(bytes + at + 8, 8) * c2, 33) * c1;
        h2 = (fletllvm_fory_turn(h2, 31) + h1) * 5 + 0x38495ab5u;
    }
    int left = (int)(length - at);
    if (left > 8)
        h2 ^= fletllvm_fory_turn(fletllvm_fory_load(bytes + at + 8, left - 8) * c2, 33) * c1;
    if (left > 0)
        h1 ^= fletllvm_fory_turn(fletllvm_fory_load(bytes + at, left < 8 ? left : 8) * c1, 31) * c2;
    h1 ^= length;
    h2 ^= length;
    h1 += h2;
    h2 += h1;
    h1 = fletllvm_fory_mix(h1);
    h2 = fletllvm_fory_mix(h2);
    return h1 + h2;
}

/* ── Plans ───────────────────────────────────────────────────────────────────────────────────────────────── */

/* The type ids of the specification. */
#define FLETLLVM_FORY_TYPES(X) \
    X(Unknown) X(Bool) X(Int8) X(Int16) X(Int32) X(VarInt32) X(Int64) X(VarInt64) X(TaggedInt64) X(UInt8) X(UInt16) \
    X(UInt32) X(VarUInt32) X(UInt64) X(VarUInt64) X(TaggedUInt64) X(Float8) X(Float16) X(BFloat16) X(Float32) \
    X(Float64) X(String) X(List) X(Set) X(Map) X(Enum) X(NamedEnum) X(Struct) X(CompatibleStruct) X(NamedStruct) \
    X(NamedCompatibleStruct) X(Ext) X(NamedExt) X(Union) X(TypedUnion) X(NamedUnion) X(None) X(Duration) X(Timestamp) \
    X(Date) X(Decimal) X(Binary) X(Array) X(BoolArray) X(Int8Array) X(Int16Array) X(Int32Array) X(Int64Array) \
    X(UInt8Array) X(UInt16Array) X(UInt32Array) X(UInt64Array) X(Float8Array) X(Float16Array) X(BFloat16Array) \
    X(Float32Array) X(Float64Array)

enum {
#define X(NAME) FLETLLVM_WIRE_##NAME,
    FLETLLVM_FORY_TYPES(X)
#undef X
    FLETLLVM_WIRE_COUNT
};
static const char *const fletllvm_wire_names[] = {
#define X(NAME) #NAME,
    FLETLLVM_FORY_TYPES(X)
#undef X
};

enum {
    FLETLLVM_PLAN_ANY,
    FLETLLVM_PLAN_NONE,
    FLETLLVM_PLAN_SCALAR,
    FLETLLVM_PLAN_STRING,
    FLETLLVM_PLAN_DURATION,
    FLETLLVM_PLAN_BINARY,
    FLETLLVM_PLAN_ARRAY,
    FLETLLVM_PLAN_LIST,
    FLETLLVM_PLAN_SET,
    FLETLLVM_PLAN_MAP,
    FLETLLVM_PLAN_STRUCT,
    FLETLLVM_PLAN_ENUM,
    FLETLLVM_PLAN_UNION
};

enum {
    FLETLLVM_SCALAR_BOOL,
    FLETLLVM_SCALAR_INT8,
    FLETLLVM_SCALAR_INT16,
    FLETLLVM_SCALAR_INT32,
    FLETLLVM_SCALAR_INT64,
    FLETLLVM_SCALAR_UINT8,
    FLETLLVM_SCALAR_UINT16,
    FLETLLVM_SCALAR_UINT32,
    FLETLLVM_SCALAR_UINT64,
    FLETLLVM_SCALAR_FLOAT32,
    FLETLLVM_SCALAR_FLOAT64
};

/* By scalar: its type id, that of an array of them, its size, whether it is a varint, and the Ints it takes. */
static const struct {
    uint8_t id;
    uint8_t array_id;
    uint8_t size;
    bool varies;
    int64_t least;
    int64_t most;
} fletllvm_scalars[] = {
    { FLETLLVM_WIRE_Bool, FLETLLVM_WIRE_BoolArray, 1, false, 0, 0 },
    { FLETLLVM_WIRE_Int8, FLETLLVM_WIRE_Int8Array, 1, false, INT8_MIN, INT8_MAX },
    { FLETLLVM_WIRE_Int16, FLETLLVM_WIRE_Int16Array, 2, false, INT16_MIN, INT16_MAX },
    { FLETLLVM_WIRE_VarInt32, FLETLLVM_WIRE_Int32Array, 4, true, INT32_MIN, INT32_MAX },
    { FLETLLVM_WIRE_VarInt64, FLETLLVM_WIRE_Int64Array, 8, true, INT64_MIN, INT64_MAX },
    { FLETLLVM_WIRE_UInt8, FLETLLVM_WIRE_UInt8Array, 1, false, 0, UINT8_MAX },
    { FLETLLVM_WIRE_UInt16, FLETLLVM_WIRE_UInt16Array, 2, false, 0, UINT16_MAX },
    { FLETLLVM_WIRE_VarUInt32, FLETLLVM_WIRE_UInt32Array, 4, true, 0, UINT32_MAX },
    { FLETLLVM_WIRE_VarUInt64, FLETLLVM_WIRE_UInt64Array, 8, true, 0, INT64_MAX },
    { FLETLLVM_WIRE_Float32, FLETLLVM_WIRE_Float32Array, 4, false, 0, 0 },
    { FLETLLVM_WIRE_Float64, FLETLLVM_WIRE_Float64Array, 8, false, 0, 0 }
};

static inline bool fletllvm_scalar_whole(int scalar) { return scalar >= FLETLLVM_SCALAR_INT8 && scalar <= FLETLLVM_SCALAR_UINT64; }
static inline bool fletllvm_scalar_real(int scalar) { return scalar >= FLETLLVM_SCALAR_FLOAT32; }
static inline bool fletllvm_scalar_fits(int scalar, int64_t value) {
    return value >= fletllvm_scalars[scalar].least && value <= fletllvm_scalars[scalar].most;
}

typedef struct FletLlvmPlan FletLlvmPlan;

/* A place that holds a value of a type: a field, an element, a key, a part of a variant. */
typedef struct FletLlvmPlace {
    const FletLlvmPlan *plan;
    bool nullable;
} FletLlvmPlace;

/* A meta string: a text and the bytes it is on the wire. */
typedef struct FletLlvmMeta {
    const char *text;
    const uint8_t *bytes;
    uint32_t length;
    uint8_t encoding;
} FletLlvmMeta;

/* A namespace and a name; never changed once made. */
typedef struct FletLlvmNames {
    FletLlvmMeta space;
    FletLlvmMeta name;
    struct FletLlvmNames *next;
} FletLlvmNames;

/* What a record or an enum is called on the wire: by names, or by a number when it is not negative. fory.register and
 * fory.registerId change it while other threads may read it. */
typedef struct FletLlvmNaming {
    const char *key;
    const FletLlvmNames *names;
    int64_t number;
    struct FletLlvmNaming *next;
} FletLlvmNaming;

typedef struct FletLlvmPlanField {
    int32_t index;
    const char *name;
    /* The name in snake_case, which fields are ordered by. */
    const char *identifier;
    FletLlvmPlace place;
} FletLlvmPlanField;

struct FletLlvmPlan {
    uint8_t kind;
    /* Of a scalar, or of the elements of an array. */
    uint8_t scalar;
    /* The Froglet type, for messages. */
    const char *name;
    /* The elements, or the keys; the values of a map. */
    FletLlvmPlace first;
    FletLlvmPlace second;
    FletLlvmNaming *naming;
    /* Which record or enum of the program. */
    int32_t id;
    /* A record's fields in the order of the wire. None while they are being found, and for good when one could not be. */
    int32_t field_count;
    const FletLlvmPlanField *fields;
    /* By variant, what it holds; NULL in the same way. */
    const FletLlvmPlace *const *parts;
};

static const FletLlvmPlan fletllvm_plan_any = { .kind = FLETLLVM_PLAN_ANY, .name = "Any" };
static const FletLlvmPlan fletllvm_plan_none = { .kind = FLETLLVM_PLAN_NONE, .name = "Null" };
static const FletLlvmPlan fletllvm_plan_string = { .kind = FLETLLVM_PLAN_STRING, .name = "String" };
static const FletLlvmPlan fletllvm_plan_duration = { .kind = FLETLLVM_PLAN_DURATION, .name = "Duration" };
static const FletLlvmPlan fletllvm_plan_binary = { .kind = FLETLLVM_PLAN_BINARY, .scalar = FLETLLVM_SCALAR_UINT8, .name = "List<UInt8>" };
/* Bytes read where any value goes: their list can take any other value later, so it holds values. */
static const FletLlvmPlan fletllvm_plan_loose_binary = { .kind = FLETLLVM_PLAN_BINARY, .scalar = FLETLLVM_SCALAR_INT64, .name = "List<UInt8>" };
static const FletLlvmPlan fletllvm_plan_any_list = { .kind = FLETLLVM_PLAN_LIST, .name = "List<Any?>", .first = { &fletllvm_plan_any, true } };
static const FletLlvmPlan fletllvm_plan_any_set = { .kind = FLETLLVM_PLAN_SET, .name = "Set<Any?>", .first = { &fletllvm_plan_any, true } };
static const FletLlvmPlan fletllvm_plan_any_map = { .kind = FLETLLVM_PLAN_MAP, .name = "Map<Any, Any>",
    .first = { &fletllvm_plan_any, true }, .second = { &fletllvm_plan_any, true } };

#define FLETLLVM_SCALAR_PLANS(X) \
    X(BOOL, "Bool") X(INT8, "Int8") X(INT16, "Int16") X(INT32, "Int32") X(INT64, "Int") X(UINT8, "UInt8") \
    X(UINT16, "UInt16") X(UINT32, "UInt32") X(UINT64, "UInt64") X(FLOAT32, "Float32") X(FLOAT64, "Float")
static const FletLlvmPlan fletllvm_plan_scalars[] = {
#define X(NAME, SHOWN) [FLETLLVM_SCALAR_##NAME] = { .kind = FLETLLVM_PLAN_SCALAR, .scalar = FLETLLVM_SCALAR_##NAME, .name = SHOWN },
    FLETLLVM_SCALAR_PLANS(X)
#undef X
};
static const FletLlvmPlan fletllvm_plan_arrays[] = {
#define X(NAME, SHOWN) [FLETLLVM_SCALAR_##NAME] = { .kind = FLETLLVM_PLAN_ARRAY, .scalar = FLETLLVM_SCALAR_##NAME, .name = "List<" SHOWN ">" },
    FLETLLVM_SCALAR_PLANS(X)
#undef X
};

/* What the program's types are, for all its threads. */
typedef struct FletLlvmForyBlock {
    struct FletLlvmForyBlock *next;
    /* Keeps what follows as aligned as malloc does. */
    void *spare;
} FletLlvmForyBlock;

typedef struct FletLlvmForyType {
    struct FletLlvmForyType *next;
    size_t length;
    FletLlvmPlace place;
    char text[];
} FletLlvmForyType;

#define FLETLLVM_FORY_BUCKETS 128

static struct {
    char lock;
    /* fory.headerStyle("guide"). */
    bool guide;
    FletLlvmForyBlock *blocks;
    FletLlvmPlan **records;
    FletLlvmPlan **enums;
    FletLlvmNaming *namings;
    FletLlvmNames *names;
    FletLlvmForyType *types[FLETLLVM_FORY_BUCKETS];
} fletllvm_fory_known;

static void fletllvm_fory_lock(void) {
    while (__atomic_test_and_set(&fletllvm_fory_known.lock, __ATOMIC_ACQUIRE))
        while (__atomic_load_n(&fletllvm_fory_known.lock, __ATOMIC_RELAXED)) {
        }
}

static void fletllvm_fory_unlock(void) { __atomic_clear(&fletllvm_fory_known.lock, __ATOMIC_RELEASE); }

/* Forgets all of it, with the module it is about. */
FROGLET_MAYBE_UNUSED static void fletllvm_fory_forget(void) {
    for (FletLlvmForyBlock *block = fletllvm_fory_known.blocks, *next; block != NULL; block = next) {
        next = block->next;
        free(block);
    }
    memset(&fletllvm_fory_known, 0, sizeof fletllvm_fory_known);
}

/* Zeroed memory that lasts as long as the module. The lock is held, here and by all that follows until a type is asked
 * for. */
static void *fletllvm_fory_keep(FletLlvmFory *fory, size_t size) {
    FletLlvmForyBlock *block = (FletLlvmForyBlock *)calloc(1, sizeof *block + size);
    if (block == NULL) {
        fletllvm_fory_no_memory(fory);
        return NULL;
    }
    block->next = fletllvm_fory_known.blocks;
    fletllvm_fory_known.blocks = block;
    return block + 1;
}

static char *fletllvm_fory_keep_text(FletLlvmFory *fory, const char *format, ...) {
    FletLlvmText text = { NULL, 0 };
    va_list values;
    va_start(values, format);
    fletllvm_say_list(&text, format, values);
    va_end(values);
    char *kept = text.text != NULL ? (char *)fletllvm_fory_keep(fory, text.length + 1) : NULL;
    if (kept != NULL)
        memcpy(kept, text.text, text.length + 1);
    else
        fletllvm_fory_no_memory(fory);
    free(text.text);
    return kept;
}

/* ── Meta strings ────────────────────────────────────────────────────────────────────────────────────────── */

enum {
    FLETLLVM_META_UTF8,
    FLETLLVM_META_LOWER,
    FLETLLVM_META_MIXED,
    FLETLLVM_META_FIRST_LOWER,
    FLETLLVM_META_ALL_LOWER
};

/* The code of a character among the 30 of five bits, or -1. */
static int fletllvm_meta_lower_code(char c) {
    return c >= 'a' && c <= 'z' ? c - 'a' : c == '.' ? 26 : c == '_' ? 27 : c == '$' ? 28 : c == '|' ? 29 : -1;
}

/* Among the 64 of six bits, whose last two are `special` ('.' in a namespace, '$' in a type's name) and '_'. */
static int fletllvm_meta_mixed_code(char c, char special) {
    return c >= 'a' && c <= 'z' ? c - 'a' : c >= 'A' && c <= 'Z' ? c - 'A' + 26 : c >= '0' && c <= '9' ? c - '0' + 52 :
        c == special ? 62 : c == '_' ? 63 : -1;
}

static int fletllvm_meta_choose(const char *text, char special) {
    bool lower = true, mixed = true, bare = true;
    size_t capitals = 0, digits = 0, length = 0;
    for (const char *c = text; *c != '\0'; c++, length++) {
        lower = lower && fletllvm_meta_lower_code(*c) >= 0;
        mixed = mixed && fletllvm_meta_mixed_code(*c, special) >= 0;
        bare = bare && *c != '|';
        capitals += *c >= 'A' && *c <= 'Z';
        digits += *c >= '0' && *c <= '9';
    }
    if (length == 0)
        return FLETLLVM_META_UTF8;
    if (lower)
        return FLETLLVM_META_LOWER;
    if (!mixed)
        return FLETLLVM_META_UTF8;
    if (digits == 0 && bare) {
        if (capitals == 1 && *text >= 'A' && *text <= 'Z')
            return FLETLLVM_META_FIRST_LOWER;
        if ((length + capitals) * 5 <= length * 6)
            return FLETLLVM_META_ALL_LOWER;
    }
    return FLETLLVM_META_MIXED;
}

static bool fletllvm_meta_make(FletLlvmFory *fory, const char *text, char special, FletLlvmMeta *made) {
    size_t length = strlen(text);
    made->text = text;
    made->encoding = (uint8_t)fletllvm_meta_choose(text, special);
    uint8_t *bytes = (uint8_t *)fletllvm_fory_keep(fory, length * 2 + 2);
    if (bytes == NULL)
        return false;
    made->bytes = bytes;
    if (made->encoding == FLETLLVM_META_UTF8) {
        memcpy(bytes, text, length);
        made->length = (uint32_t)fletllvm_fory_as_utf8((char *)bytes, length);
        return true;
    }
    int size = made->encoding == FLETLLVM_META_MIXED ? 6 : 5;
    size_t bit = 1;
    for (const char *c = text; *c != '\0'; c++) {
        int codes[2], count = 0;
        bool capital = *c >= 'A' && *c <= 'Z';
        if (size == 6) {
            codes[count++] = fletllvm_meta_mixed_code(*c, special);
        } else {
            if (capital && made->encoding == FLETLLVM_META_ALL_LOWER)
                codes[count++] = 29;
            codes[count++] = capital ? *c - 'A' : fletllvm_meta_lower_code(*c);
        }
        for (int code = 0; code < count; code++)
            for (int index = size - 1; index >= 0; index--, bit++)
                if (codes[code] & 1 << index)
                    bytes[bit / 8] |= (uint8_t)(0x80 >> bit % 8);
    }
    made->length = (uint32_t)((bit + 7) / 8);
    if ((size_t)made->length * 8 >= bit + (size_t)size)
        bytes[0] |= 0x80;
    return true;
}

/* A namespace and a name, encoded: the ones made before when they are the same. */
static const FletLlvmNames *fletllvm_fory_names(FletLlvmFory *fory, const char *space, const char *name) {
    for (const FletLlvmNames *known = fletllvm_fory_known.names; known != NULL; known = known->next)
        if (strcmp(known->space.text, space) == 0 && strcmp(known->name.text, name) == 0)
            return known;
    FletLlvmNames *made = (FletLlvmNames *)fletllvm_fory_keep(fory, sizeof *made);
    char *kept_space = made != NULL ? fletllvm_fory_keep_text(fory, "%s", space) : NULL;
    char *kept_name = kept_space != NULL ? fletllvm_fory_keep_text(fory, "%s", name) : NULL;
    if (kept_name == NULL || !fletllvm_meta_make(fory, kept_space, '.', &made->space) ||
        !fletllvm_meta_make(fory, kept_name, '$', &made->name))
        return NULL;
    made->next = fletllvm_fory_known.names;
    return fletllvm_fory_known.names = made;
}

static inline const FletLlvmNames *fletllvm_naming_names(const FletLlvmNaming *naming) {
    return __atomic_load_n(&naming->names, __ATOMIC_ACQUIRE);
}

static inline int64_t fletllvm_naming_number(const FletLlvmNaming *naming) {
    return __atomic_load_n(&naming->number, __ATOMIC_ACQUIRE);
}

/* The naming of the key made of `kind` and `key`; at first by the last part of `name`. */
static FletLlvmNaming *fletllvm_fory_naming(FletLlvmFory *fory, const char *kind, const char *key, const char *name) {
    size_t length = strlen(kind);
    for (FletLlvmNaming *known = fletllvm_fory_known.namings; known != NULL; known = known->next)
        if (strncmp(known->key, kind, length) == 0 && strcmp(known->key + length, key) == 0)
            return known;
    const char *dot = strrchr(name, '.');
    FletLlvmNaming *made = (FletLlvmNaming *)fletllvm_fory_keep(fory, sizeof *made);
    if (made == NULL || (made->key = fletllvm_fory_keep_text(fory, "%s%s", kind, key)) == NULL ||
        (made->names = fletllvm_fory_names(fory, "", dot != NULL ? dot + 1 : name)) == NULL)
        return NULL;
    made->number = -1;
    made->next = fletllvm_fory_known.namings;
    return fletllvm_fory_known.namings = made;
}

/* ── From a type's name to its plan ──────────────────────────────────────────────────────────────────────── */

/* A type's name taken apart: a tree in one array. */
typedef struct FletLlvmTypeNode {
    const char *name;
    int32_t name_length;
    /* A record's key, from its U+001F. */
    const char *key;
    int32_t key_length;
    int32_t argument_count;
    int32_t first;
    int32_t next;
    bool nullable;
} FletLlvmTypeNode;

typedef struct FletLlvmTypeReader {
    FletLlvmFory *fory;
    const char *text;
    int32_t length;
    int32_t at;
    int32_t count;
    FletLlvmTypeNode *nodes;
} FletLlvmTypeReader;

/* A type as a program writes it: without the keys of records. On the heap. */
static char *fletllvm_fory_shown(const char *text, size_t length) {
    char *shown = (char *)malloc(length + 1);
    size_t made = 0;
    bool in_key = false;
    for (size_t at = 0; shown != NULL && at < length; at++) {
        if (text[at] == '\x1F' || text[at] == '\x1E')
            in_key = text[at] == '\x1F';
        else if (!in_key)
            shown[made++] = text[at];
    }
    if (shown != NULL)
        shown[made] = '\0';
    return shown;
}

static int32_t fletllvm_type_unread(FletLlvmTypeReader *reader, const char *what, const char *of, const char *shown_of) {
    char *shown = fletllvm_fory_shown(reader->text, (size_t)reader->length);
    if (shown == NULL)
        fletllvm_fory_no_memory(reader->fory);
    else
        fletllvm_fory_wrong(reader->fory, FLETLLVM_FORY_ENCODE, "the type '%s' cannot be read: %s%s%s'%s'.", shown, what, of, shown_of, shown);
    free(shown);
    return -1;
}

static void fletllvm_type_spaces(FletLlvmTypeReader *reader) {
    while (reader->at < reader->length && reader->text[reader->at] == ' ')
        reader->at++;
}

static bool fletllvm_type_is_at(const FletLlvmTypeReader *reader, char c) {
    return reader->at < reader->length && reader->text[reader->at] == c;
}

static int32_t fletllvm_type_read(FletLlvmTypeReader *reader) {
    int32_t made = reader->count++;
    FletLlvmTypeNode *node = &reader->nodes[made];
    *node = (FletLlvmTypeNode){ .first = -1, .next = -1 };
    fletllvm_type_spaces(reader);
    if (fletllvm_type_is_at(reader, '\x1F')) {
        const char *start = reader->text + reader->at;
        const char *end = (const char *)memchr(start, '\x1E', (size_t)(reader->length - reader->at));
        if (end == NULL)
            return fletllvm_type_unread(reader, "Unterminated record key in ", "", "");
        node->key = start;
        node->key_length = (int32_t)(end - start);
        reader->at += node->key_length + 1;
    }
    node->name = reader->text + reader->at;
    while (reader->at < reader->length) {
        unsigned char c = (unsigned char)reader->text[reader->at];
        if (c < 0x80u && !isalnum(c) && c != '_' && c != '.')
            break;
        reader->at++;
    }
    node->name_length = (int32_t)(reader->text + reader->at - node->name);
    if (node->name_length == 0)
        return fletllvm_type_unread(reader, "A type name is missing in ", "", "");
    fletllvm_type_spaces(reader);
    if (fletllvm_type_is_at(reader, '<')) {
        int32_t last = -1;
        do {
            reader->at++;
            int32_t argument = fletllvm_type_read(reader);
            if (argument < 0)
                return -1;
            if (last < 0)
                node->first = argument;
            else
                reader->nodes[last].next = argument;
            last = argument;
            node->argument_count++;
            fletllvm_type_spaces(reader);
        } while (fletllvm_type_is_at(reader, ','));
        if (!fletllvm_type_is_at(reader, '>'))
            return fletllvm_type_unread(reader, "Unbalanced type arguments in ", "", "");
        reader->at++;
    }
    fletllvm_type_spaces(reader);
    if (fletllvm_type_is_at(reader, '?')) {
        node->nullable = true;
        reader->at++;
    }
    return made;
}

static void fletllvm_type_say(const FletLlvmTypeNode *nodes, const FletLlvmTypeNode *node, FletLlvmText *to) {
    fletllvm_say(to, "%.*s", (int)node->name_length, node->name);
    for (int32_t argument = node->first; argument >= 0; argument = nodes[argument].next) {
        fletllvm_say(to, argument == node->first ? "<" : ", ");
        fletllvm_type_say(nodes, &nodes[argument], to);
    }
    fletllvm_say(to, "%s%s", node->first >= 0 ? ">" : "", node->nullable ? "?" : "");
}

static bool fletllvm_type_named(const FletLlvmTypeNode *node, const char *name) {
    return strlen(name) == (size_t)node->name_length && memcmp(name, node->name, (size_t)node->name_length) == 0;
}

/* Whether `name` ends with a dot and `end`. */
static bool fletllvm_name_ends(const char *name, size_t length, const char *end, size_t end_length) {
    return length > end_length && name[length - end_length - 1] == '.' && memcmp(name + length - end_length, end, end_length) == 0;
}

/* The program's enum of that name, or -1; never Result, which has no form on the wire. */
static int32_t fletllvm_fory_find_enum(const FletLlvmModule *mod, const char *name, size_t length) {
    if (length == 6 && memcmp(name, "Result", 6) == 0)
        return -1;
    for (int32_t i = 0; i < mod->enum_count; i++)
        if (strlen(mod->enums[i].name) == length && memcmp(mod->enums[i].name, name, length) == 0)
            return i;
    for (int32_t i = 0; i < mod->enum_count; i++) {
        size_t size = strlen(mod->enums[i].name);
        if (fletllvm_name_ends(mod->enums[i].name, size, name, length) || fletllvm_name_ends(name, length, mod->enums[i].name, size))
            return i;
    }
    return -1;
}

static bool fletllvm_fory_place_of(FletLlvmFory *fory, const char *text, size_t length, FletLlvmPlace *place);

/* The type of a field or of a part; what is wrong with it says where it is. */
static bool fletllvm_fory_member(FletLlvmFory *fory, const char *type, FletLlvmPlace *place, const char *format, ...) {
    if (fletllvm_fory_place_of(fory, type, strlen(type), place))
        return true;
    if (fory->wrong == FLETLLVM_FORY_ENCODE) {
        FletLlvmText said = { NULL, 0 };
        va_list values;
        va_start(values, format);
        fletllvm_say_list(&said, format, values);
        va_end(values);
        fletllvm_say(&said, ": %s", fory->said.text != NULL ? fory->said.text : "");
        free(fory->said.text);
        fory->said = said;
    }
    return false;
}

/* char.IsUpper, IsLower and IsDigit, as far as the names of fields need them. */
static bool fletllvm_fory_is_upper(uint32_t point) {
    return froglet_case_map_point(&flet_case_lower, point) != point && froglet_case_map_point(&flet_case_upper, point) == point;
}

static bool fletllvm_fory_is_lower(uint32_t point) {
    return point == 0xDFu || froglet_case_map_point(&flet_case_upper, point) != point;
}

static bool fletllvm_fory_is_digit(uint32_t point) {
    static const uint16_t zeros[] = {
        0x0030, 0x0660, 0x06F0, 0x07C0, 0x0966, 0x09E6, 0x0A66, 0x0AE6, 0x0B66, 0x0BE6, 0x0C66, 0x0CE6, 0x0D66, 0x0DE6,
        0x0E50, 0x0ED0, 0x0F20, 0x1040, 0x1090, 0x17E0, 0x1810, 0x1946, 0x19D0, 0x1A80, 0x1A90, 0x1B50, 0x1BB0, 0x1C40,
        0x1C50, 0xA620, 0xA8D0, 0xA900, 0xA9D0, 0xA9F0, 0xAA50, 0xABF0, 0xFF10
    };
    for (size_t index = 0; index < sizeof zeros / sizeof *zeros; index++)
        if (point - zeros[index] <= 9u)
            return true;
    return false;
}

/* camelCase as snake_case: an underscore before a capital that follows a small letter or a digit, or that ends an acronym
 * (HTTPCode is http_code). */
static const char *fletllvm_fory_snake(FletLlvmFory *fory, const char *name) {
    size_t length = strlen(name), made = 0;
    char *snake = (char *)fletllvm_fory_keep(fory, length * 4 + 1);
    uint32_t before = 0;
    for (size_t at = 0; snake != NULL && at < length;) {
        uint32_t point = froglet_utf8_next((const uint8_t *)name, length, &at);
        if (fletllvm_fory_is_upper(point)) {
            size_t ahead = at;
            bool ends = fletllvm_fory_is_upper(before) && at < length &&
                fletllvm_fory_is_lower(froglet_utf8_next((const uint8_t *)name, length, &ahead));
            if (fletllvm_fory_is_lower(before) || fletllvm_fory_is_digit(before) || ends)
                snake[made++] = '_';
            made += (size_t)fletllvm_fory_point(froglet_case_map_point(&flet_case_lower, point), snake + made);
        } else {
            made += (size_t)fletllvm_fory_point(point, snake + made);
        }
        before = point;
    }
    return snake;
}

/* Whether a field goes before another: numbers and Bools first, then those that can be null, each fixed sizes before
 * varints, the widest first, by type id and by name; then all the others by name. */
static bool fletllvm_fory_before(const FletLlvmPlanField *left, const FletLlvmPlanField *right) {
    bool left_scalar = left->place.plan->kind == FLETLLVM_PLAN_SCALAR, right_scalar = right->place.plan->kind == FLETLLVM_PLAN_SCALAR;
    int left_group = !left_scalar ? 3 : left->place.nullable ? 2 : 1, right_group = !right_scalar ? 3 : right->place.nullable ? 2 : 1;
    if (left_group != right_group)
        return left_group < right_group;
    if (left_scalar) {
        int a = left->place.plan->scalar, b = right->place.plan->scalar;
        if (fletllvm_scalars[a].varies != fletllvm_scalars[b].varies)
            return !fletllvm_scalars[a].varies;
        if (fletllvm_scalars[a].size != fletllvm_scalars[b].size)
            return fletllvm_scalars[a].size > fletllvm_scalars[b].size;
        if (fletllvm_scalars[a].id != fletllvm_scalars[b].id)
            return fletllvm_scalars[a].id < fletllvm_scalars[b].id;
    }
    int by_name = strcmp(left->identifier, right->identifier);
    return by_name != 0 ? by_name < 0 : left->index < right->index;
}

static const FletLlvmPlan *fletllvm_fory_record_plan(FletLlvmFory *fory, int32_t id) {
    const FletLlvmModule *mod = fory->mod;
    if (fletllvm_fory_known.records == NULL &&
        (fletllvm_fory_known.records = (FletLlvmPlan **)fletllvm_fory_keep(fory, ((size_t)mod->record_count + 1) * sizeof(FletLlvmPlan *))) == NULL)
        return NULL;
    if (fletllvm_fory_known.records[id] != NULL)
        return fletllvm_fory_known.records[id];
    const FletLlvmRecordDesc *record = &mod->records[id];
    bool keyed = record->key != NULL && record->key[0] != '\0';
    FletLlvmPlan *plan = (FletLlvmPlan *)fletllvm_fory_keep(fory, sizeof *plan);
    FletLlvmPlanField *fields = (FletLlvmPlanField *)fletllvm_fory_keep(fory, ((size_t)record->field_count + 1) * sizeof *fields);
    if (plan == NULL || fields == NULL ||
        (plan->naming = fletllvm_fory_naming(fory, keyed ? "" : "record:", keyed ? record->key : record->name, record->name)) == NULL)
        return NULL;
    plan->kind = FLETLLVM_PLAN_STRUCT;
    plan->name = record->name;
    plan->id = id;
    /* Known before its fields are, which can be of this very type. */
    fletllvm_fory_known.records[id] = plan;
    for (int32_t i = 0; i < record->field_count; i++) {
        const char *type = record->types != NULL && record->types[i] != NULL ? record->types[i] : record->field_types[i];
        FletLlvmPlanField field = { i, record->field_names[i], NULL, { NULL, false } };
        if (!fletllvm_fory_member(fory, type, &field.place, "%s.%s", record->name, field.name) ||
            (field.identifier = fletllvm_fory_snake(fory, field.name)) == NULL)
            return NULL;
        int32_t at = i;
        for (; at > 0 && fletllvm_fory_before(&field, &fields[at - 1]); at--)
            fields[at] = fields[at - 1];
        fields[at] = field;
    }
    plan->fields = fields;
    plan->field_count = record->field_count;
    return plan;
}

static int32_t fletllvm_fory_arity(const FletLlvmEnumDesc *e, int32_t variant) { return e->arities != NULL ? e->arities[variant] : 0; }

static const FletLlvmPlan *fletllvm_fory_enum_plan(FletLlvmFory *fory, int32_t id) {
    const FletLlvmModule *mod = fory->mod;
    /* Enums of one name are one. */
    for (int32_t i = 0; i < id; i++)
        if (strcmp(mod->enums[i].name, mod->enums[id].name) == 0)
            id = i;
    if (fletllvm_fory_known.enums == NULL &&
        (fletllvm_fory_known.enums = (FletLlvmPlan **)fletllvm_fory_keep(fory, ((size_t)mod->enum_count + 1) * sizeof(FletLlvmPlan *))) == NULL)
        return NULL;
    if (fletllvm_fory_known.enums[id] != NULL)
        return fletllvm_fory_known.enums[id];
    const FletLlvmEnumDesc *e = &mod->enums[id];
    FletLlvmPlan *plan = (FletLlvmPlan *)fletllvm_fory_keep(fory, sizeof *plan);
    if (plan == NULL || (plan->naming = fletllvm_fory_naming(fory, "enum:", e->name, e->name)) == NULL)
        return NULL;
    plan->kind = FLETLLVM_PLAN_ENUM;
    plan->name = e->name;
    plan->id = id;
    for (int32_t variant = 0; variant < e->variant_count; variant++)
        if (fletllvm_fory_arity(e, variant) > 0)
            plan->kind = FLETLLVM_PLAN_UNION;
    fletllvm_fory_known.enums[id] = plan;
    if (plan->kind == FLETLLVM_PLAN_ENUM)
        return plan;
    const FletLlvmPlace **parts = (const FletLlvmPlace **)fletllvm_fory_keep(fory, (size_t)e->variant_count * sizeof *parts);
    if (parts == NULL)
        return NULL;
    for (int32_t variant = 0; variant < e->variant_count; variant++) {
        int32_t count = fletllvm_fory_arity(e, variant);
        FletLlvmPlace *places = (FletLlvmPlace *)fletllvm_fory_keep(fory, ((size_t)count + 1) * sizeof *places);
        if (places == NULL)
            return NULL;
        for (int32_t i = 0; i < count; i++) {
            const char *type = e->types != NULL && e->types[variant] != NULL && e->types[variant][i] != NULL ? e->types[variant][i] : "Any";
            if (!fletllvm_fory_member(fory, type, &places[i], "%s.%s[%d]", e->name, e->variant_names[variant], (int)i))
                return NULL;
        }
        parts[variant] = places;
    }
    plan->parts = parts;
    return plan;
}

static bool fletllvm_fory_node_place(FletLlvmFory *fory, const FletLlvmTypeNode *nodes, const FletLlvmTypeNode *node, FletLlvmPlace *place);

static const FletLlvmPlan *fletllvm_fory_node_plan(FletLlvmFory *fory, const FletLlvmTypeNode *nodes, const FletLlvmTypeNode *node) {
    static const struct {
        const char *name;
        const FletLlvmPlan *plan;
    } known[] = {
        { "Any", &fletllvm_plan_any }, { "Number", &fletllvm_plan_any },
        { "Bool", &fletllvm_plan_scalars[FLETLLVM_SCALAR_BOOL] },
        { "Int", &fletllvm_plan_scalars[FLETLLVM_SCALAR_INT64] }, { "Int64", &fletllvm_plan_scalars[FLETLLVM_SCALAR_INT64] },
        { "Int8", &fletllvm_plan_scalars[FLETLLVM_SCALAR_INT8] }, { "Int16", &fletllvm_plan_scalars[FLETLLVM_SCALAR_INT16] },
        { "Int32", &fletllvm_plan_scalars[FLETLLVM_SCALAR_INT32] },
        { "Byte", &fletllvm_plan_scalars[FLETLLVM_SCALAR_UINT8] }, { "UInt8", &fletllvm_plan_scalars[FLETLLVM_SCALAR_UINT8] },
        { "UInt16", &fletllvm_plan_scalars[FLETLLVM_SCALAR_UINT16] }, { "UInt32", &fletllvm_plan_scalars[FLETLLVM_SCALAR_UINT32] },
        { "UInt64", &fletllvm_plan_scalars[FLETLLVM_SCALAR_UINT64] },
        { "Float", &fletllvm_plan_scalars[FLETLLVM_SCALAR_FLOAT64] }, { "Float64", &fletllvm_plan_scalars[FLETLLVM_SCALAR_FLOAT64] },
        { "Angle", &fletllvm_plan_scalars[FLETLLVM_SCALAR_FLOAT64] }, { "Float32", &fletllvm_plan_scalars[FLETLLVM_SCALAR_FLOAT32] },
        { "String", &fletllvm_plan_string }, { "Duration", &fletllvm_plan_duration }
    };
    for (size_t index = 0; index < sizeof known / sizeof *known; index++)
        if (fletllvm_type_named(node, known[index].name))
            return known[index].plan;

    bool list = fletllvm_type_named(node, "List") || fletllvm_type_named(node, "ReadList"), set = fletllvm_type_named(node, "Set");
    bool map = fletllvm_type_named(node, "Map") || fletllvm_type_named(node, "ReadMap");
    if ((list || set) && node->argument_count == 0)
        return list ? &fletllvm_plan_any_list : &fletllvm_plan_any_set;
    if (map && node->argument_count != 2)
        return &fletllvm_plan_any_map;
    if (list || set || map) {
        FletLlvmPlace first, second = { NULL, false };
        if (!fletllvm_fory_node_place(fory, nodes, &nodes[node->first], &first) ||
            (map && !fletllvm_fory_node_place(fory, nodes, &nodes[nodes[node->first].next], &second)))
            return NULL;
        if (list && !first.nullable && first.plan->kind == FLETLLVM_PLAN_SCALAR)
            return first.plan->scalar == FLETLLVM_SCALAR_UINT8 ? &fletllvm_plan_binary : &fletllvm_plan_arrays[first.plan->scalar];
        FletLlvmPlan *plan = (FletLlvmPlan *)fletllvm_fory_keep(fory, sizeof *plan);
        if (plan == NULL)
            return NULL;
        plan->kind = list ? FLETLLVM_PLAN_LIST : set ? FLETLLVM_PLAN_SET : FLETLLVM_PLAN_MAP;
        plan->first = first;
        plan->second = second;
        plan->name = map ? fletllvm_fory_keep_text(fory, "Map<%s, %s>", first.plan->name, second.plan->name)
            : fletllvm_fory_keep_text(fory, "%s<%s%s>", list ? "List" : "Set", first.plan->name, first.nullable ? "?" : "");
        return plan->name != NULL ? plan : NULL;
    }

    const FletLlvmModule *mod = fory->mod;
    for (int32_t i = 0; node->key != NULL && i < mod->record_count; i++)
        if (mod->records[i].key != NULL && strlen(mod->records[i].key) == (size_t)node->key_length &&
            memcmp(mod->records[i].key, node->key, (size_t)node->key_length) == 0)
            return fletllvm_fory_record_plan(fory, i);
    int32_t named = fletllvm_fory_find_enum(mod, node->name, (size_t)node->name_length);
    if (named >= 0)
        return fletllvm_fory_enum_plan(fory, named);
    for (int32_t i = 0; i < mod->record_count; i++)
        if (fletllvm_type_named(node, mod->records[i].name) ||
            fletllvm_name_ends(mod->records[i].name, strlen(mod->records[i].name), node->name, (size_t)node->name_length))
            return fletllvm_fory_record_plan(fory, i);
    FletLlvmText shown = { NULL, 0 };
    fletllvm_type_say(nodes, node, &shown);
    fletllvm_fory_wrong(fory, FLETLLVM_FORY_ENCODE, "values of type %s have no XLang form", shown.text != NULL ? shown.text : "");
    free(shown.text);
    return NULL;
}

static bool fletllvm_fory_node_place(FletLlvmFory *fory, const FletLlvmTypeNode *nodes, const FletLlvmTypeNode *node, FletLlvmPlace *place) {
    if (fletllvm_type_named(node, "Optional") && node->argument_count == 1) {
        bool found = fletllvm_fory_node_place(fory, nodes, &nodes[node->first], place);
        place->nullable = true;
        return found;
    }
    place->plan = fletllvm_fory_node_plan(fory, nodes, node);
    place->nullable = place->plan != NULL && (node->nullable || place->plan->kind == FLETLLVM_PLAN_ANY);
    return place->plan != NULL;
}

static bool fletllvm_fory_place_of(FletLlvmFory *fory, const char *text, size_t length, FletLlvmPlace *place) {
    uint32_t hash = 2166136261u;
    for (size_t at = 0; at < length; at++)
        hash = (hash ^ (uint8_t)text[at]) * 16777619u;
    FletLlvmForyType **bucket = &fletllvm_fory_known.types[hash % FLETLLVM_FORY_BUCKETS];
    for (const FletLlvmForyType *known = *bucket; known != NULL; known = known->next) {
        if (known->length == length && memcmp(known->text, text, length) == 0) {
            *place = known->place;
            return true;
        }
    }
    /* Each node has at least one character of its own, but the last one asked for. */
    FletLlvmTypeReader reader = { fory, text, (int32_t)length, 0, 0, NULL };
    reader.nodes = (FletLlvmTypeNode *)malloc((length + 2) * sizeof(FletLlvmTypeNode));
    if (reader.nodes == NULL)
        return fletllvm_fory_no_memory(fory);
    bool found = false;
    if (fletllvm_type_read(&reader) >= 0) {
        fletllvm_type_spaces(&reader);
        if (reader.at == reader.length) {
            found = fletllvm_fory_node_place(fory, reader.nodes, reader.nodes, place);
        } else {
            FletLlvmText after = { NULL, 0 };
            fletllvm_say(&after, "%.*s", (int)(reader.length - reader.at), text + reader.at);
            fletllvm_type_unread(&reader, "Unexpected '", after.text != NULL ? after.text : "", "' in type ");
            free(after.text);
        }
    }
    free(reader.nodes);
    if (!found)
        return false;
    FletLlvmForyType *made = (FletLlvmForyType *)fletllvm_fory_keep(fory, sizeof *made + length);
    if (made == NULL)
        return false;
    memcpy(made->text, text, length);
    made->length = length;
    made->place = *place;
    made->next = *bucket;
    *bucket = made;
    return true;
}

/* The plan of the type a call was given. Takes the lock. */
static bool fletllvm_fory_resolve(FletLlvmFory *fory, FrogletValue type, FletLlvmPlace *place) {
    const FrogletString *text = froglet_as_text(type);
    bool plain = !text->wide;
    for (int64_t at = 0; plain && at < text->length; at++)
        plain = froglet_text_bytes(text)[at] < 0x80u;
    char *made = plain ? NULL : fletllvm_fory_cstr(fory, type);
    if (!plain && made == NULL)
        return false;
    fletllvm_fory_lock();
    bool found = fletllvm_fory_place_of(fory, plain ? (const char *)froglet_text_bytes(text) : made,
        plain ? (size_t)text->length : strlen(made), place);
    fletllvm_fory_unlock();
    free(made);
    return found;
}

/* The plan of a value where any goes: what it is as it runs. */
static const FletLlvmPlan *fletllvm_fory_plan_of(FletLlvmFory *fory, FrogletValue value) {
    switch (value.kind) {
        case FROGLET_BOOL: return &fletllvm_plan_scalars[FLETLLVM_SCALAR_BOOL];
        case FROGLET_INTEGER: return &fletllvm_plan_scalars[FLETLLVM_SCALAR_INT64];
        case FROGLET_FLOAT: return &fletllvm_plan_scalars[FLETLLVM_SCALAR_FLOAT64];
        case FROGLET_STRING: return &fletllvm_plan_string;
        case FROGLET_LIST: return &fletllvm_plan_any_list;
        case FROGLET_SET: return &fletllvm_plan_any_set;
        case FROGLET_MAP: return &fletllvm_plan_any_map;
        case FROGLET_RECORD:
        case FROGLET_ENUM: break;
        default:
            fletllvm_fory_wrong(fory, FLETLLVM_FORY_ENCODE, "%s values have no XLang form", fletllvm_runtime_type_name(fory->mod, &value));
            return NULL;
    }
    const FletLlvmModule *mod = fory->mod;
    const FrogletRecordDef *definition = froglet_definition_of(froglet_as_record(value));
    const FletLlvmPlan *plan = NULL;
    const FletLlvmRecordDesc *record = value.kind == FROGLET_RECORD ? fletllvm_record_of(definition) : NULL;
    if (record >= mod->records && record < mod->records + mod->record_count) {
        fletllvm_fory_lock();
        plan = fletllvm_fory_record_plan(fory, (int32_t)(record - mod->records));
        fletllvm_fory_unlock();
        return plan;
    }
    const FletLlvmEnumDesc *e = value.kind == FROGLET_ENUM ? fletllvm_enum_of(mod, definition) : NULL;
    int32_t id = e != NULL ? fletllvm_fory_find_enum(mod, e->name, strlen(e->name)) : -1;
    if (id < 0) {
        fletllvm_fory_wrong(fory, FLETLLVM_FORY_ENCODE, "%s values have no XLang form", e != NULL ? e->name : "Result");
        return NULL;
    }
    fletllvm_fory_lock();
    plan = fletllvm_fory_enum_plan(fory, id);
    fletllvm_fory_unlock();
    return plan;
}

/* What a plan is on the wire. */
static int fletllvm_plan_wire(const FletLlvmPlan *plan) {
    bool numbered = plan->naming != NULL && fletllvm_naming_number(plan->naming) >= 0;
    switch (plan->kind) {
        case FLETLLVM_PLAN_NONE: return FLETLLVM_WIRE_None;
        case FLETLLVM_PLAN_SCALAR: return fletllvm_scalars[plan->scalar].id;
        case FLETLLVM_PLAN_STRING: return FLETLLVM_WIRE_String;
        case FLETLLVM_PLAN_DURATION: return FLETLLVM_WIRE_Duration;
        case FLETLLVM_PLAN_BINARY: return FLETLLVM_WIRE_Binary;
        case FLETLLVM_PLAN_ARRAY: return fletllvm_scalars[plan->scalar].array_id;
        case FLETLLVM_PLAN_LIST: return FLETLLVM_WIRE_List;
        case FLETLLVM_PLAN_SET: return FLETLLVM_WIRE_Set;
        case FLETLLVM_PLAN_MAP: return FLETLLVM_WIRE_Map;
        case FLETLLVM_PLAN_STRUCT: return numbered ? FLETLLVM_WIRE_Struct : FLETLLVM_WIRE_NamedStruct;
        case FLETLLVM_PLAN_ENUM: return numbered ? FLETLLVM_WIRE_Enum : FLETLLVM_WIRE_NamedEnum;
        case FLETLLVM_PLAN_UNION: return numbered ? FLETLLVM_WIRE_TypedUnion : FLETLLVM_WIRE_NamedUnion;
        default: return FLETLLVM_WIRE_Unknown;
    }
}

/* ── Names and the hash of a schema ──────────────────────────────────────────────────────────────────────── */

static void fletllvm_naming_say(const FletLlvmNaming *naming, FletLlvmText *to) {
    int64_t number = fletllvm_naming_number(naming);
    const FletLlvmNames *names = fletllvm_naming_names(naming);
    if (number >= 0)
        fletllvm_say(to, "#%lld", (long long)number);
    else
        fletllvm_say(to, "%s%s%s", names->space.text, names->space.text[0] != '\0' ? "." : "", names->name.text);
}

/* The records and the enums a fingerprint is inside of. */
typedef struct FletLlvmForyInside {
    const FletLlvmPlan *plan;
    const struct FletLlvmForyInside *around;
} FletLlvmForyInside;

/* All that the bytes of a type depend on, which its hash is of. */
static bool fletllvm_fory_print(FletLlvmFory *fory, const FletLlvmPlan *plan, const FletLlvmForyInside *around, FletLlvmText *to) {
    int id = fletllvm_plan_wire(plan);
    FletLlvmForyInside inside = { plan, around };
    if (plan->kind == FLETLLVM_PLAN_LIST || plan->kind == FLETLLVM_PLAN_SET || plan->kind == FLETLLVM_PLAN_MAP) {
        fletllvm_say(to, "%d[", id);
        if (!fletllvm_fory_print(fory, plan->first.plan, around, to))
            return false;
        if (plan->kind == FLETLLVM_PLAN_MAP) {
            fletllvm_say(to, "|");
            if (!fletllvm_fory_print(fory, plan->second.plan, around, to))
                return false;
        }
        fletllvm_say(to, "]");
        return true;
    }
    fletllvm_say(to, "%d", id);
    if (plan->naming == NULL)
        return true;
    fletllvm_say(to, ":");
    fletllvm_naming_say(plan->naming, to);
    for (; around != NULL; around = around->around)
        if (around->plan == plan && plan->kind != FLETLLVM_PLAN_ENUM)
            return true;
    fletllvm_say(to, "{");
    if (plan->kind == FLETLLVM_PLAN_STRUCT) {
        /* In the order of their identifiers: each time the least of those left. */
        const FletLlvmPlanField *last = NULL;
        for (int32_t done = 0; done < plan->field_count; done++) {
            const FletLlvmPlanField *least = NULL;
            for (int32_t i = 0; i < plan->field_count; i++) {
                const FletLlvmPlanField *field = &plan->fields[i];
                int from_last = last != NULL ? strcmp(field->identifier, last->identifier) : 1;
                if ((from_last > 0 || (from_last == 0 && field > last)) &&
                    (least == NULL || strcmp(field->identifier, least->identifier) < 0))
                    least = field;
            }
            last = least;
            fletllvm_say(to, "%s,%d,0,%d[", least->identifier, fletllvm_plan_wire(least->place.plan), least->place.nullable);
            if (!fletllvm_fory_print(fory, least->place.plan, &inside, to))
                return false;
            fletllvm_say(to, "];");
        }
    } else {
        const FletLlvmEnumDesc *e = &fory->mod->enums[plan->id];
        for (int32_t variant = 0; variant < e->variant_count; variant++) {
            if (plan->kind == FLETLLVM_PLAN_ENUM) {
                fletllvm_say(to, "%s%s", variant > 0 ? "," : "", e->variant_names[variant]);
                continue;
            }
            if (plan->parts == NULL)
                return fletllvm_fory_outside(fory);
            fletllvm_say(to, "%s(", e->variant_names[variant]);
            for (int32_t i = 0; i < fletllvm_fory_arity(e, variant); i++) {
                const FletLlvmPlace *part = &plan->parts[variant][i];
                fletllvm_say(to, "%s", i > 0 ? "," : "");
                if (!fletllvm_fory_print(fory, part->plan, &inside, to))
                    return false;
                fletllvm_say(to, "%s", part->nullable ? "?" : "");
            }
            fletllvm_say(to, ");");
        }
    }
    fletllvm_say(to, "}");
    return true;
}

static void fletllvm_fory_schema_hash(FletLlvmFory *fory, FrogletValue type, FrogletValue *out) {
    FletLlvmPlace place;
    FletLlvmText text = { NULL, 0 };
    if (fletllvm_fory_resolve(fory, type, &place) && fletllvm_fory_print(fory, place.plan, NULL, &text)) {
        fletllvm_say(&text, "%s", place.nullable ? "?" : "");
        size_t length = fletllvm_fory_as_utf8(text.text, text.length);
        froglet_move(out, froglet_from_i64((int64_t)fletllvm_fory_hash((const uint8_t *)text.text, length)));
    }
    free(text.text);
}

/* The naming of a type; one that has no name of its own is refused. */
static FletLlvmNaming *fletllvm_fory_naming_of(FletLlvmFory *fory, FrogletValue type) {
    FletLlvmPlace place;
    if (!fletllvm_fory_resolve(fory, type, &place))
        return NULL;
    if (place.plan->naming == NULL)
        fletllvm_fory_wrong(fory, FLETLLVM_FORY_ENCODE, "only records and enums have wire names; %s is written by its type id", place.plan->name);
    return place.plan->naming;
}

static bool fletllvm_fory_valid_name(FletLlvmFory *fory, FrogletValue name, const char *text, bool can_be_empty, const char *what) {
    const FrogletString *units = froglet_as_text(name);
    bool valid = units->length <= 255 && (units->length > 0 || can_be_empty);
    for (int64_t at = 0; valid && at < units->length; at++) {
        uint32_t unit = froglet_text_unit(units, at);
        valid = unit >= 0x20u && (unit < 0x7Fu || unit > 0x9Fu);
    }
    return valid || fletllvm_fory_wrong(fory, FLETLLVM_FORY_ENCODE, "'%s' is not a valid %s", text, what);
}

static void fletllvm_fory_register(FletLlvmFory *fory, FrogletValue type, FrogletValue space, FrogletValue name) {
    char *space_text = fletllvm_fory_cstr(fory, space), *name_text = fletllvm_fory_cstr(fory, name);
    FletLlvmNaming *naming = NULL;
    if (space_text != NULL && name_text != NULL && fletllvm_fory_valid_name(fory, space, space_text, true, "namespace") &&
        fletllvm_fory_valid_name(fory, name, name_text, false, "type name"))
        naming = fletllvm_fory_naming_of(fory, type);
    if (naming != NULL) {
        fletllvm_fory_lock();
        for (const FletLlvmNaming *other = fletllvm_fory_known.namings; other != NULL; other = other->next)
            if (other != naming && other->number < 0 && strcmp(other->names->space.text, space_text) == 0 &&
                strcmp(other->names->name.text, name_text) == 0)
                fletllvm_fory_wrong(fory, FLETLLVM_FORY_ENCODE, "the name '%s%s%s' is already taken", space_text,
                    space_text[0] != '\0' ? "." : "", name_text);
        const FletLlvmNames *names = fory->wrong == FLETLLVM_FORY_FINE ? fletllvm_fory_names(fory, space_text, name_text) : NULL;
        if (names != NULL) {
            __atomic_store_n(&naming->names, names, __ATOMIC_RELEASE);
            __atomic_store_n(&naming->number, (int64_t)-1, __ATOMIC_RELEASE);
        }
        fletllvm_fory_unlock();
    }
    free(space_text);
    free(name_text);
}

static void fletllvm_fory_register_id(FletLlvmFory *fory, FrogletValue type, int64_t number) {
    if (number < 0 || number > 0xFFFFFFFE) {
        fletllvm_fory_wrong(fory, FLETLLVM_FORY_ENCODE, "a user type id is between 0 and 4294967294, not %lld", (long long)number);
        return;
    }
    FletLlvmNaming *naming = fletllvm_fory_naming_of(fory, type);
    if (naming == NULL)
        return;
    fletllvm_fory_lock();
    for (const FletLlvmNaming *other = fletllvm_fory_known.namings; other != NULL; other = other->next)
        if (other != naming && other->number == number)
            fletllvm_fory_wrong(fory, FLETLLVM_FORY_ENCODE, "the user type id %lld is already taken", (long long)number);
    if (fory->wrong == FLETLLVM_FORY_FINE)
        __atomic_store_n(&naming->number, number, __ATOMIC_RELEASE);
    fletllvm_fory_unlock();
}

/* ── Values written ──────────────────────────────────────────────────────────────────────────────────────── */

#define FLETLLVM_FORY_MAX_DEPTH 100

/* The flags before a value. */
#define FLETLLVM_FLAG_NEW_REFERENCE 0x00u
#define FLETLLVM_FLAG_NULL 0xFDu
#define FLETLLVM_FLAG_REFERENCE 0xFEu
#define FLETLLVM_FLAG_VALUE 0xFFu

/* The header of the elements of a list or a set. */
#define FLETLLVM_ELEMENTS_REFERENCES 0x01u
#define FLETLLVM_ELEMENTS_NULLS 0x02u
#define FLETLLVM_ELEMENTS_DECLARED 0x04u
#define FLETLLVM_ELEMENTS_SAME 0x08u

/* The header of a chunk of a map. */
#define FLETLLVM_KEY_REFERENCES 0x01u
#define FLETLLVM_KEY_NULL 0x02u
#define FLETLLVM_KEY_DECLARED 0x04u
#define FLETLLVM_VALUE_REFERENCES 0x08u
#define FLETLLVM_VALUE_NULL 0x10u
#define FLETLLVM_VALUE_DECLARED 0x20u

typedef struct FletLlvmForyEncoder {
    FletLlvmFory *fory;
    FletLlvmForyBytes to;
    int depth;
    /* The meta strings written, which later ones refer to: a text, and whether it is a namespace. */
    int32_t meta_count;
    int32_t meta_capacity;
    struct {
        const char *text;
        bool space;
    } *metas;
} FletLlvmForyEncoder;

#define FLETLLVM_PUT(BYTE) fletllvm_fory_put(encoder->fory, &encoder->to, (uint8_t)(BYTE))
#define FLETLLVM_PUT_VAR(VALUE) fletllvm_fory_put_var(encoder->fory, &encoder->to, VALUE)

static bool fletllvm_fory_enter(FletLlvmForyEncoder *encoder) {
    return ++encoder->depth <= FLETLLVM_FORY_MAX_DEPTH ||
        fletllvm_fory_wrong(encoder->fory, FLETLLVM_FORY_ENCODE,
            "the value nests deeper than 100 levels; a collection that contains itself cannot be encoded");
}

static bool fletllvm_fory_write_meta(FletLlvmForyEncoder *encoder, const FletLlvmMeta *meta, bool space) {
    for (int32_t i = 0; i < encoder->meta_count; i++)
        if (encoder->metas[i].space == space && strcmp(encoder->metas[i].text, meta->text) == 0)
            return FLETLLVM_PUT_VAR((uint32_t)(i + 1) << 1 | 1u);
    if (encoder->meta_count == encoder->meta_capacity) {
        int32_t capacity = encoder->meta_capacity * 2 + 8;
        void *grown = realloc(encoder->metas, (size_t)capacity * sizeof *encoder->metas);
        if (grown == NULL)
            return fletllvm_fory_no_memory(encoder->fory);
        encoder->metas = grown;
        encoder->meta_capacity = capacity;
    }
    encoder->metas[encoder->meta_count].text = meta->text;
    encoder->metas[encoder->meta_count++].space = space;
    if (!FLETLLVM_PUT_VAR((uint64_t)meta->length << 1))
        return false;
    if (meta->length > 16) {
        int64_t hash = (int64_t)fletllvm_fory_hash(meta->bytes, meta->length);
        uint64_t positive = hash < 0 ? 0 - (uint64_t)hash : (uint64_t)hash;
        if (positive == 0)
            positive = 256;
        if (!fletllvm_fory_put_fixed(encoder->fory, &encoder->to, (positive & ~(uint64_t)0xFF) | meta->encoding, 8))
            return false;
    } else if (!FLETLLVM_PUT(meta->encoding)) {
        return false;
    }
    return fletllvm_fory_put_all(encoder->fory, &encoder->to, meta->bytes, meta->length);
}

static bool fletllvm_fory_write_type(FletLlvmForyEncoder *encoder, const FletLlvmPlan *plan) {
    int64_t number = plan->naming != NULL ? fletllvm_naming_number(plan->naming) : -1;
    const FletLlvmNames *names = plan->naming != NULL ? fletllvm_naming_names(plan->naming) : NULL;
    if (!FLETLLVM_PUT_VAR((uint64_t)fletllvm_plan_wire(plan)))
        return false;
    if (names == NULL)
        return true;
    return number >= 0 ? FLETLLVM_PUT_VAR((uint64_t)number)
        : fletllvm_fory_write_meta(encoder, &names->space, true) && fletllvm_fory_write_meta(encoder, &names->name, false);
}

/* An element, lent: one a list does not hold as a value is made in `made`, which the caller gives back. */
static FrogletValue fletllvm_fory_lend(const FrogletList *list, int64_t index, FrogletValue *made, FrogletStatus *status) {
    if (!fletllvm_in_row(list))
        return froglet_list_lent(list, index);
    froglet_move(made, fletllvm_element(list, index, status));
    return *made;
}

static bool fletllvm_fory_real(FletLlvmFory *fory, FrogletValue value, double *real) {
    if (value.kind != FROGLET_FLOAT && value.kind != FROGLET_INTEGER)
        return fletllvm_fory_wrong(fory, FLETLLVM_FORY_INVALID, "Expected a number, found %s.", fletllvm_json_kind_of(&value));
    *real = value.kind == FROGLET_FLOAT ? froglet_as_f64(value) : (double)froglet_as_i64(value);
    return true;
}

/* The bits of a value written as a scalar of a fixed size. */
static bool fletllvm_fory_scalar_bits(FletLlvmFory *fory, int scalar, FrogletValue value, uint64_t *bits) {
    if (scalar == FLETLLVM_SCALAR_BOOL) {
        if (value.kind != FROGLET_BOOL)
            return fletllvm_fory_expected(fory, "Bool", &value);
        *bits = froglet_as_bool(value) ? 1 : 0;
        return true;
    }
    if (fletllvm_scalar_real(scalar)) {
        double real;
        if (!fletllvm_fory_real(fory, value, &real))
            return false;
        if (scalar == FLETLLVM_SCALAR_FLOAT32) {
            float narrow = (float)real;
            uint32_t half;
            memcpy(&half, &narrow, 4);
            *bits = half;
        } else {
            memcpy(bits, &real, 8);
        }
        return true;
    }
    if (value.kind != FROGLET_INTEGER)
        return fletllvm_fory_expected(fory, "Integer", &value);
    *bits = (uint64_t)froglet_as_i64(value);
    return fletllvm_scalar_fits(scalar, froglet_as_i64(value)) ||
        fletllvm_fory_wrong(fory, FLETLLVM_FORY_OVERFLOW, "Arithmetic operation resulted in an overflow.");
}

static bool fletllvm_fory_write_scalar(FletLlvmForyEncoder *encoder, int scalar, FrogletValue value) {
    uint64_t bits;
    if (!fletllvm_fory_scalar_bits(encoder->fory, scalar, value, &bits))
        return false;
    if (!fletllvm_scalars[scalar].varies)
        return fletllvm_fory_put_fixed(encoder->fory, &encoder->to, bits, fletllvm_scalars[scalar].size);
    /* The zigzag of an Int32 is that of the same Int. */
    return FLETLLVM_PUT_VAR(scalar == FLETLLVM_SCALAR_INT32 || scalar == FLETLLVM_SCALAR_INT64 ? fletllvm_fory_zigzag((int64_t)bits) : bits);
}

/* A String's UTF-8, half a pair as U+FFFD. */
static bool fletllvm_fory_put_text(FletLlvmFory *fory, FletLlvmForyBytes *to, const FrogletString *text, int64_t bytes) {
    uint8_t *at = fletllvm_fory_room(fory, to, (size_t)bytes);
    if (at == NULL)
        return false;
    to->length += (size_t)bytes;
    if (!text->wide && bytes == text->length) {
        if (bytes > 0)
            memcpy(at, froglet_text_bytes(text), (size_t)bytes);
        return true;
    }
    for (int64_t index = 0; index < text->length;) {
        uint32_t point = fletllvm_fory_next(text, &index);
        if (point == 0)
            *at++ = 0;
        else
            at += fletllvm_fory_point(point >= 0xD800u && point <= 0xDFFFu ? 0xFFFDu : point, (char *)at);
    }
    return true;
}

static bool fletllvm_fory_write_duration(FletLlvmForyEncoder *encoder, FrogletValue value) {
    double seconds;
    if (!fletllvm_fory_real(encoder->fory, value, &seconds))
        return false;
    if (!isfinite(seconds) || fabs(seconds) > 9.2e18) {
        char shown[32];
        shown[froglet_format_f64(seconds, shown)] = 0;
        return fletllvm_fory_wrong(encoder->fory, FLETLLVM_FORY_ENCODE, "the Duration %s s has no DURATION form", shown);
    }
    double whole = floor(seconds);
    /* To the nearest, a half to the even one. */
    int64_t nanoseconds = (int64_t)nearbyint((seconds - whole) * 1e9), result = (int64_t)whole;
    if (nanoseconds >= 1000000000) {
        result++;
        nanoseconds -= 1000000000;
    }
    return FLETLLVM_PUT_VAR(fletllvm_fory_zigzag(result)) && fletllvm_fory_put_fixed(encoder->fory, &encoder->to, (uint64_t)nanoseconds, 4);
}

/* A list's elements as bytes. */
static bool fletllvm_fory_copy_bytes(FletLlvmFory *fory, const FrogletList *list, uint8_t *to) {
    if (fletllvm_holds_bytes(list)) {
        if (list->count > 0)
            memcpy(to, list->items, (size_t)list->count);
        return true;
    }
    FrogletValue made = froglet_null();
    bool fine = true;
    for (int64_t i = 0; fine && i < list->count; i++) {
        FrogletValue item = fletllvm_fory_lend(list, i, &made, fory->status);
        int64_t value = item.kind == FROGLET_INTEGER ? froglet_as_i64(item) : 0;
        if (!fletllvm_fory_went(fory))
            fine = false;
        else if (item.kind != FROGLET_INTEGER)
            fine = fletllvm_fory_expected(fory, "Integer", &item);
        else if (value < 0 || value > 255)
            fine = fletllvm_fory_wrong(fory, FLETLLVM_FORY_ENCODE, "%lld is not a byte (0 to 255)", (long long)value);
        else
            to[i] = (uint8_t)value;
    }
    froglet_release(&made);
    return fine;
}

/* A list of numbers or Bools: how many bytes, then each at its size. */
static bool fletllvm_fory_write_array(FletLlvmForyEncoder *encoder, int scalar, const FrogletList *list) {
    int size = fletllvm_scalars[scalar].size;
    size_t bytes = (size_t)list->count * (size_t)size;
    uint8_t *at = FLETLLVM_PUT_VAR((uint32_t)bytes) ? fletllvm_fory_room(encoder->fory, &encoder->to, bytes) : NULL;
    if (at == NULL)
        return false;
    encoder->to.length += bytes;
    bool in_row = fletllvm_in_row(list);
    bool as_is = size == 8 && in_row && (scalar == FLETLLVM_SCALAR_FLOAT64 ? list->definition->element_kind == FROGLET_FLOAT
        : scalar == FLETLLVM_SCALAR_INT64 && list->definition->element_kind == FROGLET_INTEGER);
    if (as_is) {
        for (int64_t i = 0; i < list->count; i++)
            fletllvm_fory_store(at + i * 8, ((const uint64_t *)list->items)[i], 8);
        return true;
    }
    FrogletValue made = froglet_null();
    bool fine = true;
    for (int64_t i = 0; fine && i < list->count; i++) {
        uint64_t bits;
        FrogletValue item = fletllvm_fory_lend(list, i, &made, encoder->fory->status);
        fine = fletllvm_fory_went(encoder->fory) && fletllvm_fory_scalar_bits(encoder->fory, scalar, item, &bits);
        if (fine)
            fletllvm_fory_store(at + i * size, bits, size);
    }
    froglet_release(&made);
    return fine;
}

static bool fletllvm_fory_write(FletLlvmForyEncoder *encoder, const FletLlvmPlan *plan, FrogletValue value, bool declared);

/* The data of a value one level deeper. */
static bool fletllvm_fory_write_inside(FletLlvmForyEncoder *encoder, const FletLlvmPlan *plan, FrogletValue value, bool declared) {
    if (!fletllvm_fory_enter(encoder) || !fletllvm_fory_write(encoder, plan, value, declared))
        return false;
    encoder->depth--;
    return true;
}

/* The plan of the values of a place: that of `value` where any goes. */
static const FletLlvmPlan *fletllvm_fory_real_plan(FletLlvmForyEncoder *encoder, const FletLlvmPlan *plan, FrogletValue value) {
    return plan->kind == FLETLLVM_PLAN_ANY ? fletllvm_fory_plan_of(encoder->fory, value) : plan;
}

/* A value, its type before it. */
static bool fletllvm_fory_write_typed(FletLlvmForyEncoder *encoder, const FletLlvmPlan *plan, FrogletValue value) {
    plan = fletllvm_fory_real_plan(encoder, plan, value);
    return plan != NULL && fletllvm_fory_write_type(encoder, plan) && fletllvm_fory_write_inside(encoder, plan, value, false);
}

/* A value with its flag and its type: the message itself, an Any, what a variant holds. */
static bool fletllvm_fory_write_full(FletLlvmForyEncoder *encoder, const FletLlvmPlan *plan, FrogletValue value) {
    if (value.kind == FROGLET_NULL)
        return FLETLLVM_PUT(FLETLLVM_FLAG_NULL);
    return FLETLLVM_PUT(FLETLLVM_FLAG_VALUE) && fletllvm_fory_write_typed(encoder, plan, value);
}

/* The value of a record's field: a flag only when it can be null, then the data. */
static bool fletllvm_fory_write_field(FletLlvmForyEncoder *encoder, const FletLlvmPlace *place, FrogletValue value) {
    if (place->plan->kind == FLETLLVM_PLAN_ANY)
        return fletllvm_fory_write_full(encoder, place->plan, value);
    if (place->nullable && value.kind == FROGLET_NULL)
        return FLETLLVM_PUT(FLETLLVM_FLAG_NULL);
    return (!place->nullable || FLETLLVM_PUT(FLETLLVM_FLAG_VALUE)) && fletllvm_fory_write_inside(encoder, place->plan, value, true);
}

/* The elements of a list, or the `count` values of a set or of a variant. `places`: what each is, when they differ. */
static bool fletllvm_fory_write_elements(FletLlvmForyEncoder *encoder, const FletLlvmPlan *element, const FletLlvmPlace *places,
    const FrogletList *list, const FrogletValue *values, int64_t count, bool declared) {
    FrogletStatus *status = encoder->fory->status;
    FrogletValue made = froglet_null();
#define FLETLLVM_ITEM(AT) (list != NULL ? fletllvm_fory_lend(list, AT, &made, status) : values[AT])
    bool nulls = false, any = places == NULL && element->kind == FLETLLVM_PLAN_ANY, one = places == NULL;
    for (int64_t i = 0; i < count && (list == NULL || !fletllvm_in_row(list)); i++)
        nulls |= FLETLLVM_ITEM(i).kind == FROGLET_NULL;
    const FletLlvmPlan *same = declared && !any ? element : NULL;
    bool fine = FLETLLVM_PUT_VAR((uint32_t)count);
    if (one && same == NULL) {
        declared = false;
        for (int64_t i = 0; fine && i < count; i++) {
            FrogletValue item = FLETLLVM_ITEM(i);
            if (item.kind == FROGLET_NULL)
                continue;
            const FletLlvmPlan *plan = fletllvm_fory_real_plan(encoder, element, item);
            fine = fletllvm_fory_went(encoder->fory) && plan != NULL;
            one = one && (same == NULL || same == plan);
            same = same == NULL ? plan : same;
        }
        one = one && same != NULL;
    }
    unsigned header = (one ? FLETLLVM_ELEMENTS_SAME : 0u) | (declared ? FLETLLVM_ELEMENTS_DECLARED : 0u) | (nulls ? FLETLLVM_ELEMENTS_NULLS : 0u);
    fine = fine && FLETLLVM_PUT(header) && (!one || declared || fletllvm_fory_write_type(encoder, same));
    for (int64_t i = 0; fine && i < count; i++) {
        FrogletValue item = FLETLLVM_ITEM(i);
        fine = fletllvm_fory_went(encoder->fory);
        if (fine && nulls) {
            fine = FLETLLVM_PUT(item.kind == FROGLET_NULL ? FLETLLVM_FLAG_NULL : FLETLLVM_FLAG_VALUE);
            if (item.kind == FROGLET_NULL)
                continue;
        }
        fine = fine && (one ? fletllvm_fory_write_inside(encoder, same, item, declared)
            : fletllvm_fory_write_typed(encoder, places != NULL ? places[i].plan : element, item));
    }
#undef FLETLLVM_ITEM
    froglet_release(&made);
    return fine;
}

static bool fletllvm_fory_write_set(FletLlvmForyEncoder *encoder, const FletLlvmPlan *plan, const FrogletMap *set, bool declared) {
    FrogletValue *members = (FrogletValue *)malloc(((size_t)set->count + 1) * sizeof *members);
    if (members == NULL)
        return fletllvm_fory_no_memory(encoder->fory);
    int64_t count = 0;
    for (int64_t slot = 0; slot < set->used; slot++)
        if (froglet_map_alive(set, set->definition, slot))
            members[count++] = fletllvm_map_key(set, slot);
    bool fine = fletllvm_fory_write_elements(encoder, plan->first.plan, NULL, NULL, members, count, declared);
    for (int64_t i = 0; i < count; i++)
        froglet_release(&members[i]);
    free(members);
    return fine;
}

/* A map: how many pairs, then chunks of at most 255 whose keys are of one type and whose values are too. A pair with a
 * null is a chunk by itself. */
static bool fletllvm_fory_write_map(FletLlvmForyEncoder *encoder, const FletLlvmPlan *plan, const FrogletMap *map, bool declared) {
    FletLlvmFory *fory = encoder->fory;
    bool key_declared = declared && plan->first.plan->kind != FLETLLVM_PLAN_ANY;
    bool value_declared = declared && plan->second.plan->kind != FLETLLVM_PLAN_ANY;
    unsigned header = (key_declared ? FLETLLVM_KEY_DECLARED : 0u) | (value_declared ? FLETLLVM_VALUE_DECLARED : 0u);
    /* Where the count of the chunk being written is; none when it is 0, which no count is at. */
    size_t size_at = 0;
    const FletLlvmPlan *chunk_key = NULL, *chunk_value = NULL;
    bool fine = FLETLLVM_PUT_VAR((uint32_t)map->count);
    for (int64_t slot = 0; fine && slot < map->used; slot++) {
        if (!froglet_map_alive(map, map->definition, slot))
            continue;
        FrogletValue key = fletllvm_map_key(map, slot), value = fletllvm_map_value(map, slot);
        bool key_null = key.kind == FROGLET_NULL, value_null = value.kind == FROGLET_NULL;
        if (key_null || value_null) {
            size_at = 0;
            fine = FLETLLVM_PUT(header | (key_null ? FLETLLVM_KEY_NULL : 0u) | (value_null ? FLETLLVM_VALUE_NULL : 0u)) &&
                (key_null || (key_declared ? fletllvm_fory_write_inside(encoder, plan->first.plan, key, true)
                    : fletllvm_fory_write_typed(encoder, plan->first.plan, key))) &&
                (value_null || (value_declared ? fletllvm_fory_write_inside(encoder, plan->second.plan, value, true)
                    : fletllvm_fory_write_typed(encoder, plan->second.plan, value)));
        } else {
            const FletLlvmPlan *key_plan = fletllvm_fory_real_plan(encoder, plan->first.plan, key);
            const FletLlvmPlan *value_plan = key_plan != NULL ? fletllvm_fory_real_plan(encoder, plan->second.plan, value) : NULL;
            fine = value_plan != NULL;
            if (fine && (size_at == 0 || encoder->to.bytes[size_at] == 255 || key_plan != chunk_key || value_plan != chunk_value)) {
                fine = FLETLLVM_PUT(header) && FLETLLVM_PUT(0);
                size_at = encoder->to.length - 1;
                fine = fine && (key_declared || fletllvm_fory_write_type(encoder, key_plan)) &&
                    (value_declared || fletllvm_fory_write_type(encoder, value_plan));
                chunk_key = key_plan;
                chunk_value = value_plan;
            }
            fine = fine && fletllvm_fory_write_inside(encoder, key_plan, key, key_declared) &&
                fletllvm_fory_write_inside(encoder, value_plan, value, value_declared);
            if (fine)
                encoder->to.bytes[size_at]++;
        }
        froglet_release(&key);
        froglet_release(&value);
    }
    return fine && fletllvm_fory_went(fory);
}

/* The variant of a value of the enum of a plan, -1 when it is of another. */
static int32_t fletllvm_fory_variant(FletLlvmFory *fory, const FletLlvmPlan *plan, FrogletValue value) {
    if (value.kind != FROGLET_ENUM) {
        fletllvm_fory_expected(fory, "Enum", &value);
        return -1;
    }
    const FletLlvmEnumDesc *expected = &fory->mod->enums[plan->id];
    const FrogletRecordDef *definition = froglet_definition_of(froglet_as_record(value));
    const FletLlvmEnumDesc *found = fletllvm_enum_of(fory->mod, definition);
    if (found != expected && (found == NULL || strcmp(found->name, expected->name) != 0)) {
        fletllvm_fory_wrong(fory, FLETLLVM_FORY_ENCODE, "expected a %s value, found %s", expected->name, found != NULL ? found->name : "Result");
        return -1;
    }
    const char *name = found->variant_names[definition - found->variant_defs];
    for (int32_t variant = 0; variant < expected->variant_count; variant++)
        if (strcmp(expected->variant_names[variant], name) == 0)
            return variant;
    fletllvm_fory_wrong(fory, FLETLLVM_FORY_ENCODE, "%s has no variant %s", expected->name, name);
    return -1;
}

/* The data of a value. `declared`: whoever reads it knows its type by its own. */
static bool fletllvm_fory_write(FletLlvmForyEncoder *encoder, const FletLlvmPlan *plan, FrogletValue value, bool declared) {
    FletLlvmFory *fory = encoder->fory;
    switch (plan->kind) {
        case FLETLLVM_PLAN_ANY:
            plan = fletllvm_fory_plan_of(fory, value);
            return plan != NULL && fletllvm_fory_write(encoder, plan, value, declared);
        case FLETLLVM_PLAN_SCALAR:
            return fletllvm_fory_write_scalar(encoder, plan->scalar, value);
        case FLETLLVM_PLAN_STRING: {
            if (value.kind != FROGLET_STRING)
                return fletllvm_fory_expected(fory, "String", &value);
            const FrogletString *text = froglet_as_text(value);
            if (text->length == 0)
                return FLETLLVM_PUT(0);
            int64_t bytes = fletllvm_utf8_length(text, 0, text->length, NULL);
            return FLETLLVM_PUT_VAR((uint64_t)bytes << 2 | 2u) && fletllvm_fory_put_text(fory, &encoder->to, text, bytes);
        }
        case FLETLLVM_PLAN_DURATION:
            return fletllvm_fory_write_duration(encoder, value);
        case FLETLLVM_PLAN_BINARY:
        case FLETLLVM_PLAN_ARRAY:
        case FLETLLVM_PLAN_LIST: {
            if (value.kind != FROGLET_LIST)
                return fletllvm_fory_expected(fory, "List", &value);
            const FrogletList *list = froglet_as_list(value);
            if (plan->kind == FLETLLVM_PLAN_ARRAY)
                return fletllvm_fory_write_array(encoder, plan->scalar, list);
            if (plan->kind == FLETLLVM_PLAN_LIST)
                return fletllvm_fory_write_elements(encoder, plan->first.plan, NULL, list, NULL, list->count, declared);
            uint8_t *at = FLETLLVM_PUT_VAR((uint32_t)list->count) ? fletllvm_fory_room(fory, &encoder->to, (size_t)list->count) : NULL;
            encoder->to.length += at != NULL ? (size_t)list->count : 0;
            return at != NULL && fletllvm_fory_copy_bytes(fory, list, at);
        }
        case FLETLLVM_PLAN_SET:
            return value.kind == FROGLET_SET ? fletllvm_fory_write_set(encoder, plan, froglet_as_map(value), declared)
                : fletllvm_fory_expected(fory, "Set", &value);
        case FLETLLVM_PLAN_MAP:
            return value.kind == FROGLET_MAP ? fletllvm_fory_write_map(encoder, plan, froglet_as_map(value), declared)
                : fletllvm_fory_expected(fory, "Map", &value);
        case FLETLLVM_PLAN_STRUCT: {
            if (value.kind != FROGLET_RECORD)
                return fletllvm_fory_expected(fory, "Record", &value);
            const FrogletRecord *record = froglet_as_record(value);
            if (froglet_definition_of(record) != &fory->mod->records[plan->id].rt_def)
                return fletllvm_fory_wrong(fory, FLETLLVM_FORY_ENCODE, "expected a %s record, found %s", plan->name, froglet_definition_of(record)->name);
            for (int32_t i = 0; i < plan->field_count; i++)
                if (!fletllvm_fory_write_field(encoder, &plan->fields[i].place, froglet_record_part(record, plan->fields[i].index)))
                    return false;
            return true;
        }
        case FLETLLVM_PLAN_ENUM:
        case FLETLLVM_PLAN_UNION: {
            int32_t variant = fletllvm_fory_variant(fory, plan, value);
            if (variant < 0 || !FLETLLVM_PUT_VAR((uint32_t)variant))
                return false;
            if (plan->kind == FLETLLVM_PLAN_ENUM)
                return true;
            if (plan->parts == NULL)
                return fletllvm_fory_outside(fory);
            const FletLlvmPlace *parts = plan->parts[variant];
            const FrogletRecord *cell = froglet_as_record(value);
            int32_t count = fletllvm_fory_arity(&fory->mod->enums[plan->id], variant);
            if (count == 0)
                return FLETLLVM_PUT(FLETLLVM_FLAG_NULL);
            if (count == 1)
                return fletllvm_fory_write_full(encoder, parts[0].plan, froglet_record_part(cell, 0));
            FrogletValue *held = (FrogletValue *)malloc((size_t)count * sizeof *held);
            if (held == NULL)
                return fletllvm_fory_no_memory(fory);
            for (int32_t i = 0; i < count; i++)
                held[i] = froglet_record_part(cell, i);
            bool fine = FLETLLVM_PUT(FLETLLVM_FLAG_VALUE) && FLETLLVM_PUT_VAR(FLETLLVM_WIRE_List) &&
                fletllvm_fory_write_elements(encoder, NULL, parts, NULL, held, count, false);
            free(held);
            return fine;
        }
        default:
            return true;
    }
}

/* A list of bytes. */
static bool fletllvm_fory_byte_list(FletLlvmFory *fory, const uint8_t *bytes, size_t length, bool loose, FrogletValue *out) {
    FrogletValue made = froglet_list_new(loose ? &fletllvm_any_list_def : &fletllvm_u8_list_def, (int64_t)length, fory->status);
    if (!fletllvm_fory_went(fory))
        return false;
    FrogletList *list = froglet_as_list(made);
    if (loose)
        for (size_t i = 0; i < length; i++)
            ((FrogletValue *)list->items)[i] = froglet_from_i64(bytes[i]);
    else if (length > 0)
        memcpy(list->items, bytes, length);
    list->count = (int64_t)length;
    froglet_move(out, made);
    return true;
}

/* A whole message. */
static void fletllvm_fory_encode(FletLlvmFory *fory, FrogletValue type, FrogletValue value, FrogletValue *out) {
    FletLlvmPlace place;
    if (!fletllvm_fory_resolve(fory, type, &place))
        return;
    FletLlvmForyEncoder made, *encoder = &made;
    encoder->fory = fory;
    encoder->depth = encoder->meta_count = encoder->meta_capacity = 0;
    encoder->metas = NULL;
    fletllvm_fory_bytes_start(&encoder->to);
    if (FLETLLVM_PUT(__atomic_load_n(&fletllvm_fory_known.guide, __ATOMIC_RELAXED) ? 0x02 : 0x01) &&
        fletllvm_fory_write_full(encoder, place.plan, value))
        fletllvm_fory_byte_list(fory, encoder->to.bytes, encoder->to.length, false, out);
    free(encoder->metas);
    fletllvm_fory_bytes_end(&encoder->to);
}

/* ── Bytes read ──────────────────────────────────────────────────────────────────────────────────────────── */

/* The type before a value: what it is, and its number or its names when it has them. */
typedef struct FletLlvmWire {
    int id;
    uint32_t number;
    const char *space;
    const char *name;
} FletLlvmWire;

typedef struct FletLlvmForyDecoder {
    FletLlvmFory *fory;
    const uint8_t *bytes;
    int64_t length;
    int64_t at;
    int depth;
    /* How many more elements the message can say it holds: many more than one its size has room for. */
    int64_t budget;
    /* The meta strings read, each on the heap. */
    char **metas;
    uint32_t meta_count;
    uint32_t meta_capacity;
    /* The values others can refer to; not `done` while it is being read. */
    struct FletLlvmForyReference {
        FrogletValue value;
        bool done;
    } *references;
    uint32_t reference_count;
    uint32_t reference_capacity;
} FletLlvmForyDecoder;

static bool fletllvm_fory_malformed(FletLlvmForyDecoder *decoder, const char *format, ...) {
    FletLlvmText what = { NULL, 0 };
    va_list values;
    va_start(values, format);
    fletllvm_say_list(&what, format, values);
    va_end(values);
    fletllvm_fory_wrong(decoder->fory, FLETLLVM_FORY_FORMAT, "Malformed Fory XLang data at byte %lld: %s.", (long long)decoder->at,
        what.text != NULL ? what.text : "");
    free(what.text);
    return false;
}

static inline int64_t fletllvm_fory_left(const FletLlvmForyDecoder *decoder) { return decoder->length - decoder->at; }

static bool fletllvm_fory_need(FletLlvmForyDecoder *decoder, int count) {
    return fletllvm_fory_left(decoder) >= count ||
        fletllvm_fory_wrong(decoder->fory, FLETLLVM_FORY_FORMAT, "Truncated Fory XLang data: %d more byte(s) needed at byte %lld, %lld left.",
            count, (long long)decoder->at, (long long)fletllvm_fory_left(decoder));
}

static bool fletllvm_fory_get(FletLlvmForyDecoder *decoder, uint8_t *byte) {
    if (!fletllvm_fory_need(decoder, 1))
        return false;
    *byte = decoder->bytes[decoder->at++];
    return true;
}

static bool fletllvm_fory_get_fixed(FletLlvmForyDecoder *decoder, uint64_t *bits, int size) {
    if (!fletllvm_fory_need(decoder, size))
        return false;
    *bits = fletllvm_fory_load(decoder->bytes + decoder->at, size);
    decoder->at += size;
    return true;
}

static bool fletllvm_fory_get_var32(FletLlvmForyDecoder *decoder, uint32_t *value) {
    *value = 0;
    for (int shift = 0; shift < 35; shift += 7) {
        uint8_t next;
        if (!fletllvm_fory_get(decoder, &next))
            return false;
        if (shift == 28 && next > 0x0F)
            return fletllvm_fory_malformed(decoder, "a varuint32 overflows 32 bits");
        *value |= (uint32_t)(next & 0x7Fu) << shift;
        if (!(next & 0x80u))
            return true;
    }
    return fletllvm_fory_malformed(decoder, "a varuint32 is longer than five bytes");
}

static bool fletllvm_fory_get_var64(FletLlvmForyDecoder *decoder, uint64_t *value) {
    uint8_t next;
    *value = 0;
    for (int group = 0; group < 8; group++) {
        if (!fletllvm_fory_get(decoder, &next))
            return false;
        *value |= (uint64_t)(next & 0x7Fu) << (group * 7);
        if (!(next & 0x80u))
            return true;
    }
    if (!fletllvm_fory_get(decoder, &next))
        return false;
    *value |= (uint64_t)next << 56;
    return true;
}

static inline int64_t fletllvm_fory_unzigzag(uint64_t value) { return (int64_t)(value >> 1 ^ (0 - (value & 1))); }

/* One in place of a depth that is not left after what is wrong, since nothing is read any more. */
static bool fletllvm_fory_descend(FletLlvmForyDecoder *decoder) {
    return ++decoder->depth <= FLETLLVM_FORY_MAX_DEPTH || fletllvm_fory_malformed(decoder, "values nest deeper than 100 levels");
}

static bool fletllvm_fory_spend(FletLlvmForyDecoder *decoder, int64_t count) {
    decoder->budget -= count;
    return decoder->budget >= 0 || fletllvm_fory_malformed(decoder, "the payload declares more elements than its size can hold");
}

static bool fletllvm_fory_read_meta(FletLlvmForyDecoder *decoder, char special, const char **text) {
    uint32_t header;
    if (!fletllvm_fory_get_var32(decoder, &header))
        return false;
    if (header & 1u) {
        uint32_t index = (header >> 1) - 1;
        if (header >> 1 == 0 || index >= decoder->meta_count)
            return fletllvm_fory_malformed(decoder, "a meta string refers to entry %u, which was never written", index);
        *text = decoder->metas[index];
        return true;
    }
    uint32_t length = header >> 1;
    uint64_t encoding;
    if (!fletllvm_fory_get_fixed(decoder, &encoding, length > 16 ? 8 : 1))
        return false;
    encoding &= 0xFF;
    if (encoding > FLETLLVM_META_ALL_LOWER)
        return fletllvm_fory_malformed(decoder, "unknown meta string encoding %u", (unsigned)encoding);
    if (length > fletllvm_fory_left(decoder))
        return fletllvm_fory_malformed(decoder, "a meta string claims %u bytes but only %lld remain", length, (long long)fletllvm_fory_left(decoder));
    const uint8_t *bytes = decoder->bytes + decoder->at;
    decoder->at += length;
    if (decoder->meta_count == decoder->meta_capacity) {
        uint32_t capacity = decoder->meta_capacity * 2 + 8;
        char **grown = (char **)realloc(decoder->metas, capacity * sizeof *grown);
        if (grown == NULL)
            return fletllvm_fory_no_memory(decoder->fory);
        decoder->metas = grown;
        decoder->meta_capacity = capacity;
    }
    char *made = (char *)malloc((size_t)length * 3 + 1);
    if (made == NULL)
        return fletllvm_fory_no_memory(decoder->fory);
    *text = decoder->metas[decoder->meta_count++] = made;
    if (encoding == FLETLLVM_META_UTF8) {
        fletllvm_fory_read_utf8(bytes, length, made);
        return true;
    }
    int size = encoding == FLETLLVM_META_MIXED ? 6 : 5;
    int64_t count = length == 0 ? 0 : ((int64_t)length * 8 - 1) / size - (bytes[0] >> 7), bit = 1;
    size_t at = 0;
    /* Whether the next letter is a capital: the first, or one after a '|'. */
    bool capital = encoding == FLETLLVM_META_FIRST_LOWER;
    for (int64_t i = 0; i < count; i++) {
        int code = 0;
        for (int index = 0; index < size; index++, bit++)
            code = code << 1 | (bytes[bit / 8] >> (7 - bit % 8) & 1);
        char c;
        if (size == 6) {
            c = (char)(code < 26 ? 'a' + code : code < 52 ? 'A' + code - 26 : code < 62 ? '0' + code - 52 : code == 62 ? special : '_');
        } else {
            if (code > 29) {
                made[at] = '\0';
                return fletllvm_fory_wrong(decoder->fory, FLETLLVM_FORY_FORMAT, "A LOWER_SPECIAL meta string holds the unused code %d.", code);
            }
            c = (char)(code < 26 ? 'a' + code : "._$|"[code - 26]);
        }
        if (encoding == FLETLLVM_META_ALL_LOWER && c == '|' && !capital && i + 1 < count) {
            capital = true;
            continue;
        }
        made[at++] = capital && c >= 'a' && c <= 'z' ? (char)(c - 'a' + 'A') : c;
        capital = false;
    }
    made[at] = '\0';
    return true;
}

static bool fletllvm_fory_read_type(FletLlvmForyDecoder *decoder, FletLlvmWire *wire) {
    uint32_t raw;
    *wire = (FletLlvmWire){ 0, 0, NULL, NULL };
    if (!fletllvm_fory_get_var32(decoder, &raw))
        return false;
    if (raw == 0 || raw >= FLETLLVM_WIRE_COUNT)
        return fletllvm_fory_malformed(decoder, "unknown type id %u", raw);
    wire->id = (int)raw;
    switch (raw) {
        case FLETLLVM_WIRE_Enum:
        case FLETLLVM_WIRE_Struct:
        case FLETLLVM_WIRE_TypedUnion:
        case FLETLLVM_WIRE_Ext:
            return fletllvm_fory_get_var32(decoder, &wire->number);
        case FLETLLVM_WIRE_CompatibleStruct:
        case FLETLLVM_WIRE_NamedCompatibleStruct:
            return fletllvm_fory_malformed(decoder,
                "compatible structs (meta share) are not supported; configure the peer in schema-consistent mode "
                "(Java CompatibleMode.SCHEMA_CONSISTENT, pyfory compatible=False)");
        case FLETLLVM_WIRE_NamedEnum:
        case FLETLLVM_WIRE_NamedStruct:
        case FLETLLVM_WIRE_NamedUnion:
        case FLETLLVM_WIRE_NamedExt:
            return fletllvm_fory_read_meta(decoder, '.', &wire->space) && fletllvm_fory_read_meta(decoder, '$', &wire->name);
        case FLETLLVM_WIRE_Array:
        case FLETLLVM_WIRE_Float8:
        case FLETLLVM_WIRE_Float8Array:
            return fletllvm_fory_malformed(decoder, "type id %u (%s) is reserved or not supported", raw, fletllvm_wire_names[raw]);
        default:
            return true;
    }
}

static void fletllvm_wire_say(const FletLlvmWire *wire, FletLlvmText *to) {
    fletllvm_say(to, "%s", fletllvm_wire_names[wire->id]);
    if (wire->name != NULL)
        fletllvm_say(to, " '%s%s%s'", wire->space, wire->space[0] != '\0' ? "." : "", wire->name);
    else if (wire->id == FLETLLVM_WIRE_Enum || wire->id == FLETLLVM_WIRE_Struct || wire->id == FLETLLVM_WIRE_TypedUnion || wire->id == FLETLLVM_WIRE_Ext)
        fletllvm_say(to, " #%u", wire->number);
}

/* A message about a wire type, which comes between `before` and `after`. */
static bool fletllvm_fory_unwanted(FletLlvmForyDecoder *decoder, const char *before, const char *name, const char *middle,
    const FletLlvmWire *wire, const char *after) {
    FletLlvmText shown = { NULL, 0 };
    fletllvm_wire_say(wire, &shown);
    fletllvm_fory_malformed(decoder, "%s%s%s%s%s", before, name, middle, shown.text != NULL ? shown.text : "", after);
    free(shown.text);
    return false;
}

/* Whether a value the message refers to again is of the kind its new place declares. The code that reads a typed place does
 * not look at what it holds. */
static bool fletllvm_fory_fits(const FletLlvmFory *fory, const FletLlvmPlan *plan, FrogletValue value) {
    switch (plan->kind) {
        case FLETLLVM_PLAN_ANY:
            return true;
        case FLETLLVM_PLAN_SCALAR:
            return value.kind == (plan->scalar == FLETLLVM_SCALAR_BOOL ? FROGLET_BOOL
                : fletllvm_scalar_real(plan->scalar) ? FROGLET_FLOAT : FROGLET_INTEGER);
        case FLETLLVM_PLAN_STRING:
            return value.kind == FROGLET_STRING;
        case FLETLLVM_PLAN_DURATION:
            return value.kind == FROGLET_FLOAT;
        case FLETLLVM_PLAN_BINARY:
        case FLETLLVM_PLAN_ARRAY:
        case FLETLLVM_PLAN_LIST:
            return value.kind == FROGLET_LIST;
        case FLETLLVM_PLAN_SET:
            return value.kind == FROGLET_SET;
        case FLETLLVM_PLAN_MAP:
            return value.kind == FROGLET_MAP;
        case FLETLLVM_PLAN_STRUCT:
            return value.kind == FROGLET_RECORD && froglet_definition_of(froglet_as_record(value)) == &fory->mod->records[plan->id].rt_def;
        case FLETLLVM_PLAN_ENUM:
        case FLETLLVM_PLAN_UNION:
            return value.kind == FROGLET_ENUM &&
                fletllvm_enum_of(fory->mod, froglet_definition_of(froglet_as_record(value))) == &fory->mod->enums[plan->id];
        default:
            return value.kind == FROGLET_NULL;
    }
}

/* The flag before a value: 1 when the value follows, with the place it takes among the references or -1; 0 when the flag
 * said all, with what it is, which `place` declares when there is one; -1 when it is wrong. */
static int fletllvm_fory_read_flag(FletLlvmForyDecoder *decoder, const FletLlvmPlace *place, FrogletValue *decided, int64_t *slot) {
    uint8_t flag;
    uint32_t id;
    *slot = -1;
    if (!fletllvm_fory_get(decoder, &flag))
        return -1;
    switch (flag) {
        case FLETLLVM_FLAG_NULL:
            froglet_move(decided, froglet_null());
            return 0;
        case FLETLLVM_FLAG_VALUE:
            return 1;
        case FLETLLVM_FLAG_NEW_REFERENCE:
            if (decoder->reference_count == decoder->reference_capacity) {
                uint32_t capacity = decoder->reference_capacity * 2 + 8;
                void *grown = realloc(decoder->references, capacity * sizeof *decoder->references);
                if (grown == NULL) {
                    fletllvm_fory_no_memory(decoder->fory);
                    return -1;
                }
                decoder->references = (struct FletLlvmForyReference *)grown;
                decoder->reference_capacity = capacity;
            }
            *slot = decoder->reference_count;
            decoder->references[decoder->reference_count].value = froglet_null();
            decoder->references[decoder->reference_count++].done = false;
            return 1;
        case FLETLLVM_FLAG_REFERENCE:
            if (!fletllvm_fory_get_var32(decoder, &id))
                return -1;
            if (id >= decoder->reference_count)
                fletllvm_fory_malformed(decoder, "a reference to value #%u, which was never written", id);
            else if (!decoder->references[id].done)
                fletllvm_fory_malformed(decoder, "value #%u refers to itself; cyclic values cannot be decoded", id);
            else if (place != NULL && !fletllvm_fory_fits(decoder->fory, place->plan, decoder->references[id].value))
                fletllvm_fory_malformed(decoder, "value #%u is not of the type %s its reference needs", id, place->plan->name);
            else {
                froglet_move(decided, froglet_retain(decoder->references[id].value));
                return 0;
            }
            return -1;
        default:
            fletllvm_fory_malformed(decoder, "unknown reference flag 0x%02X", flag);
            return -1;
    }
}

static void fletllvm_fory_complete(FletLlvmForyDecoder *decoder, int64_t slot, FrogletValue value) {
    if (slot < 0)
        return;
    froglet_assign(&decoder->references[slot].value, value);
    decoder->references[slot].done = true;
}

static bool fletllvm_plan_accepts(const FletLlvmPlan *plan, const FletLlvmWire *wire) {
    int id = wire->id;
    switch (plan->kind) {
        case FLETLLVM_PLAN_ANY:
            return true;
        case FLETLLVM_PLAN_SCALAR:
            return plan->scalar == FLETLLVM_SCALAR_BOOL ? id == FLETLLVM_WIRE_Bool
                : fletllvm_scalar_real(plan->scalar) ? id >= FLETLLVM_WIRE_Float16 && id <= FLETLLVM_WIRE_Float64
                : id >= FLETLLVM_WIRE_Int8 && id <= FLETLLVM_WIRE_TaggedUInt64;
        case FLETLLVM_PLAN_BINARY:
            return id == FLETLLVM_WIRE_Binary || id == FLETLLVM_WIRE_UInt8Array || id == FLETLLVM_WIRE_Int8Array;
        case FLETLLVM_PLAN_ARRAY:
            return id == FLETLLVM_WIRE_List || id == fletllvm_scalars[plan->scalar].array_id ||
                (fletllvm_scalar_whole(plan->scalar) &&
                    ((id >= FLETLLVM_WIRE_Int8Array && id <= FLETLLVM_WIRE_UInt64Array) || id == FLETLLVM_WIRE_Binary)) ||
                (fletllvm_scalar_real(plan->scalar) && id >= FLETLLVM_WIRE_Float16Array && id <= FLETLLVM_WIRE_Float64Array);
        case FLETLLVM_PLAN_LIST:
        case FLETLLVM_PLAN_SET:
            return id == FLETLLVM_WIRE_List || id == FLETLLVM_WIRE_Set;
        case FLETLLVM_PLAN_UNION:
            if (id == FLETLLVM_WIRE_Union)
                return true;
            break;
        case FLETLLVM_PLAN_STRUCT:
        case FLETLLVM_PLAN_ENUM:
            break;
        default:
            return id == fletllvm_plan_wire(plan);
    }
    if (id != fletllvm_plan_wire(plan))
        return false;
    int64_t number = fletllvm_naming_number(plan->naming);
    const FletLlvmNames *names = fletllvm_naming_names(plan->naming);
    return number >= 0 ? wire->number == number
        : wire->name != NULL && strcmp(wire->space, names->space.text) == 0 && strcmp(wire->name, names->name.text) == 0;
}

/* The plan of what a wire type says, where any value goes. */
static const FletLlvmPlan *fletllvm_fory_plan_for(FletLlvmForyDecoder *decoder, const FletLlvmWire *wire) {
    int id = wire->id;
    if (id == FLETLLVM_WIRE_Bool)
        return &fletllvm_plan_scalars[FLETLLVM_SCALAR_BOOL];
    if (id >= FLETLLVM_WIRE_Int8 && id <= FLETLLVM_WIRE_TaggedUInt64)
        return &fletllvm_plan_scalars[FLETLLVM_SCALAR_INT64];
    if (id >= FLETLLVM_WIRE_Float16 && id <= FLETLLVM_WIRE_Float64)
        return &fletllvm_plan_scalars[FLETLLVM_SCALAR_FLOAT64];
    if (id >= FLETLLVM_WIRE_Float16Array && id <= FLETLLVM_WIRE_Float64Array)
        return &fletllvm_plan_arrays[FLETLLVM_SCALAR_FLOAT64];
    switch (id) {
        case FLETLLVM_WIRE_String: return &fletllvm_plan_string;
        case FLETLLVM_WIRE_Duration: return &fletllvm_plan_duration;
        case FLETLLVM_WIRE_List: return &fletllvm_plan_any_list;
        case FLETLLVM_WIRE_Set: return &fletllvm_plan_any_set;
        case FLETLLVM_WIRE_Map: return &fletllvm_plan_any_map;
        case FLETLLVM_WIRE_Binary:
        case FLETLLVM_WIRE_UInt8Array: return &fletllvm_plan_loose_binary;
        case FLETLLVM_WIRE_BoolArray: return &fletllvm_plan_arrays[FLETLLVM_SCALAR_BOOL];
        case FLETLLVM_WIRE_None: return &fletllvm_plan_none;
        case FLETLLVM_WIRE_Struct:
        case FLETLLVM_WIRE_NamedStruct:
        case FLETLLVM_WIRE_Enum:
        case FLETLLVM_WIRE_NamedEnum:
        case FLETLLVM_WIRE_TypedUnion:
        case FLETLLVM_WIRE_NamedUnion: break;
        default:
            if (id >= FLETLLVM_WIRE_Int8Array && id <= FLETLLVM_WIRE_UInt64Array)
                return &fletllvm_plan_arrays[FLETLLVM_SCALAR_INT64];
            fletllvm_fory_unwanted(decoder, "", "", "", wire, " values cannot be decoded here");
            return NULL;
    }
    FletLlvmFory *fory = decoder->fory;
    const FletLlvmPlan *found = NULL;
    fletllvm_fory_lock();
    for (int32_t i = 0; found == NULL && fory->wrong == FLETLLVM_FORY_FINE && i < fory->mod->record_count; i++) {
        const FletLlvmPlan *plan = fletllvm_fory_record_plan(fory, i);
        if (plan != NULL && fletllvm_plan_accepts(plan, wire))
            found = plan;
    }
    for (int32_t i = 0; found == NULL && fory->wrong == FLETLLVM_FORY_FINE && i < fory->mod->enum_count; i++) {
        if (strcmp(fory->mod->enums[i].name, "Result") == 0)
            continue;
        const FletLlvmPlan *plan = fletllvm_fory_enum_plan(fory, i);
        if (plan != NULL && fletllvm_plan_accepts(plan, wire))
            found = plan;
    }
    fletllvm_fory_unlock();
    if (found == NULL && fory->wrong == FLETLLVM_FORY_FINE)
        fletllvm_fory_unwanted(decoder, "this program has no type for ", "", "", wire, "; register one with fory.register");
    return found;
}

static bool fletllvm_fory_read(FletLlvmForyDecoder *decoder, const FletLlvmPlan *plan, FrogletValue *out);
static bool fletllvm_fory_read_wire(FletLlvmForyDecoder *decoder, const FletLlvmPlan *plan, const FletLlvmWire *wire, FrogletValue *out);

/* A value announced by `wire`, into the type expected, or into what the wire says where any goes. */
static bool fletllvm_fory_read_as(FletLlvmForyDecoder *decoder, const FletLlvmPlan *expected, const FletLlvmWire *wire, FrogletValue *out) {
    const FletLlvmPlan *plan = expected->kind == FLETLLVM_PLAN_ANY ? fletllvm_fory_plan_for(decoder, wire) : expected;
    if (plan == NULL)
        return false;
    if (!fletllvm_plan_accepts(plan, wire))
        return fletllvm_fory_unwanted(decoder, "expected ", plan->name, " but the data holds ", wire, "");
    if (!fletllvm_fory_descend(decoder) || !fletllvm_fory_read_wire(decoder, plan, wire, out))
        return false;
    decoder->depth--;
    return true;
}

static bool fletllvm_fory_not_null(FletLlvmForyDecoder *decoder, const FletLlvmPlace *place, FrogletValue decided, const char *before, const char *after) {
    return decided.kind != FROGLET_NULL || place->nullable || place->plan->kind == FLETLLVM_PLAN_ANY ||
        fletllvm_fory_malformed(decoder, "%s%s%s", before, place->plan->name, after);
}

/* A value with its flag and its type. */
static bool fletllvm_fory_read_full(FletLlvmForyDecoder *decoder, const FletLlvmPlace *place, FrogletValue *out) {
    int64_t slot;
    FletLlvmWire wire;
    int flag = fletllvm_fory_read_flag(decoder, place, out, &slot);
    if (flag <= 0)
        return flag == 0 && fletllvm_fory_not_null(decoder, place, *out, "null where a ", " is required");
    if (!fletllvm_fory_read_type(decoder, &wire) || !fletllvm_fory_read_as(decoder, place->plan, &wire, out))
        return false;
    fletllvm_fory_complete(decoder, slot, *out);
    return true;
}

/* The value of a record's field. */
static bool fletllvm_fory_read_field(FletLlvmForyDecoder *decoder, const FletLlvmPlace *place, FrogletValue *out) {
    int64_t slot = -1;
    if (place->plan->kind == FLETLLVM_PLAN_ANY)
        return fletllvm_fory_read_full(decoder, place, out);
    if (place->nullable) {
        int flag = fletllvm_fory_read_flag(decoder, place, out, &slot);
        if (flag <= 0)
            return flag == 0;
    }
    if (!fletllvm_fory_descend(decoder) || !fletllvm_fory_read(decoder, place->plan, out))
        return false;
    decoder->depth--;
    fletllvm_fory_complete(decoder, slot, *out);
    return true;
}

static float fletllvm_fory_half(uint16_t half) {
    uint32_t sign = (uint32_t)(half & 0x8000u) << 16, exponent = half >> 10 & 0x1Fu, fraction = half & 0x3FFu;
    if (exponent == 0) {
        float small = (float)fraction * 0x1p-24f;
        return sign != 0 ? -small : small;
    }
    uint32_t bits = sign | (exponent == 31 ? 0x7F800000u : (exponent + 112) << 23) | fraction << 13;
    float real;
    memcpy(&real, &bits, 4);
    return real;
}

/* The Float of `size` bytes: a float16, or a bfloat16 when `brain`. */
static double fletllvm_fory_real_of(uint64_t bits, int size, bool brain) {
    double real;
    if (size == 8) {
        memcpy(&real, &bits, 8);
        return real;
    }
    if (size == 2 && !brain)
        return fletllvm_fory_half((uint16_t)bits);
    uint32_t narrow_bits = size == 2 ? (uint32_t)bits << 16 : (uint32_t)bits;
    float narrow;
    memcpy(&narrow, &narrow_bits, 4);
    return narrow;
}

static bool fletllvm_fory_read_bool(FletLlvmForyDecoder *decoder, FrogletValue *out) {
    uint8_t byte;
    if (!fletllvm_fory_get(decoder, &byte))
        return false;
    if (byte > 1)
        return fletllvm_fory_malformed(decoder, "a Bool must be 0 or 1, found %u", byte);
    froglet_move(out, froglet_from_bool(byte != 0));
    return true;
}

/* A number in any of the forms a wire has. */
static bool fletllvm_fory_read_number(FletLlvmForyDecoder *decoder, const FletLlvmPlan *plan, int id, FrogletValue *out) {
    uint64_t bits;
    if (fletllvm_scalar_real(plan->scalar)) {
        int size = id == FLETLLVM_WIRE_Float64 ? 8 : id == FLETLLVM_WIRE_Float32 ? 4 : 2;
        if (!fletllvm_fory_get_fixed(decoder, &bits, size))
            return false;
        double real = fletllvm_fory_real_of(bits, size, id == FLETLLVM_WIRE_BFloat16);
        froglet_move(out, froglet_from_f64(plan->scalar == FLETLLVM_SCALAR_FLOAT32 ? (double)(float)real : real));
        return true;
    }
    int64_t value;
    bool read, whole = id >= FLETLLVM_WIRE_UInt8;
    uint32_t narrow = 0;
    switch (id) {
        case FLETLLVM_WIRE_Int8:
        case FLETLLVM_WIRE_UInt8:
            read = fletllvm_fory_get_fixed(decoder, &bits, 1);
            value = (int8_t)bits;
            break;
        case FLETLLVM_WIRE_Int16:
        case FLETLLVM_WIRE_UInt16:
            read = fletllvm_fory_get_fixed(decoder, &bits, 2);
            value = (int16_t)bits;
            break;
        case FLETLLVM_WIRE_Int32:
        case FLETLLVM_WIRE_UInt32:
            read = fletllvm_fory_get_fixed(decoder, &bits, 4);
            value = (int32_t)bits;
            break;
        case FLETLLVM_WIRE_VarInt32:
        case FLETLLVM_WIRE_VarUInt32:
            read = fletllvm_fory_get_var32(decoder, &narrow);
            bits = narrow;
            value = fletllvm_fory_unzigzag(narrow);
            break;
        case FLETLLVM_WIRE_VarInt64:
        case FLETLLVM_WIRE_VarUInt64:
            read = fletllvm_fory_get_var64(decoder, &bits);
            value = fletllvm_fory_unzigzag(bits);
            break;
        case FLETLLVM_WIRE_TaggedInt64:
        case FLETLLVM_WIRE_TaggedUInt64:
            if (!fletllvm_fory_need(decoder, 1))
                return false;
            if (decoder->bytes[decoder->at] & 1u) {
                decoder->at++;
                read = fletllvm_fory_get_fixed(decoder, &bits, 8);
                value = (int64_t)bits;
            } else {
                read = fletllvm_fory_get_fixed(decoder, &bits, 4);
                value = (int32_t)bits >> 1;
                bits >>= 1;
            }
            break;
        default:
            read = fletllvm_fory_get_fixed(decoder, &bits, 8);
            value = (int64_t)bits;
            break;
    }
    if (!read)
        return false;
    if (whole) {
        if (bits > (uint64_t)INT64_MAX || !fletllvm_scalar_fits(plan->scalar, (int64_t)bits))
            return fletllvm_fory_malformed(decoder, "%llu does not fit in %s", (unsigned long long)bits, plan->name);
        value = (int64_t)bits;
    } else if (!fletllvm_scalar_fits(plan->scalar, value)) {
        return fletllvm_fory_malformed(decoder, "%lld does not fit in %s", (long long)value, plan->name);
    }
    froglet_move(out, froglet_from_i64(value));
    return true;
}

static bool fletllvm_fory_read_string(FletLlvmForyDecoder *decoder, FrogletValue *out) {
    uint64_t header;
    if (!fletllvm_fory_get_var64(decoder, &header))
        return false;
    uint64_t length = header >> 2;
    if (length > (uint64_t)fletllvm_fory_left(decoder))
        return fletllvm_fory_malformed(decoder, "a string claims %llu bytes but only %lld remain", (unsigned long long)length,
            (long long)fletllvm_fory_left(decoder));
    const uint8_t *bytes = decoder->bytes + decoder->at;
    decoder->at += (int64_t)length;
    FrogletStatus *status = decoder->fory->status;
    FrogletString *text = NULL;
    switch (header & 3u) {
        case 0:
            text = froglet_text_allocate((int64_t)length, 0, status);
            if (text != NULL && length > 0)
                memcpy(froglet_text_bytes(text), bytes, (size_t)length);
            break;
        case 1:
            if (length & 1u)
                return fletllvm_fory_malformed(decoder, "a UTF-16 string has an odd number of bytes");
            length /= 2;
            text = froglet_text_allocate((int64_t)length, 1, status);
            for (uint64_t i = 0; text != NULL && i < length; i++) {
                uint32_t unit = (uint32_t)fletllvm_fory_load(bytes + i * 2, 2);
                if (fletllvm_is_high(unit) && i + 1 < length && fletllvm_is_low((uint32_t)fletllvm_fory_load(bytes + i * 2 + 2, 2))) {
                    froglet_text_wide_units(text)[i++] = (uint16_t)unit;
                    unit = (uint32_t)fletllvm_fory_load(bytes + i * 2, 2);
                } else if (fletllvm_is_high(unit) || fletllvm_is_low(unit)) {
                    unit = 0xFFFDu;
                }
                froglet_text_wide_units(text)[i] = (uint16_t)unit;
            }
            break;
        case 2:
            froglet_move(out, froglet_text_from_utf8(bytes, (size_t)length, status));
            return fletllvm_fory_went(decoder->fory);
        default:
            return fletllvm_fory_malformed(decoder, "a string uses the reserved encoding 3");
    }
    if (text == NULL)
        return fletllvm_fory_went(decoder->fory);
    text->length = (int64_t)length;
    froglet_text_canonicalise(text);
    froglet_move(out, froglet_from_text(text));
    return true;
}

static bool fletllvm_fory_read_duration(FletLlvmForyDecoder *decoder, FrogletValue *out) {
    uint64_t seconds, bits;
    if (!fletllvm_fory_get_var64(decoder, &seconds) || !fletllvm_fory_get_fixed(decoder, &bits, 4))
        return false;
    int32_t nanoseconds = (int32_t)bits;
    if (nanoseconds < 0 || nanoseconds >= 1000000000)
        return fletllvm_fory_malformed(decoder, "a DURATION carries %d ns, outside [0, 10^9)", (int)nanoseconds);
    froglet_move(out, froglet_from_f64((double)fletllvm_fory_unzigzag(seconds) + nanoseconds / 1e9));
    return true;
}

/* A list that values are added to, as far as `count` of them if what is left of the message has room for that. */
static FrogletList *fletllvm_fory_new_list(FletLlvmForyDecoder *decoder, int64_t count, FrogletValue *out) {
    int64_t room = fletllvm_fory_left(decoder) + 1 < 65536 ? fletllvm_fory_left(decoder) + 1 : 65536;
    froglet_move(out, froglet_list_new(&fletllvm_any_list_def, count < room ? count : room, decoder->fory->status));
    return fletllvm_fory_went(decoder->fory) ? froglet_as_list(*out) : NULL;
}

/* Adds a value, which the list then holds. */
static bool fletllvm_fory_add(FletLlvmFory *fory, FrogletList *list, FrogletValue value) {
    if (list->count == list->capacity && !froglet_list_grow(list, fory->status)) {
        froglet_release(&value);
        return fletllvm_fory_went(fory);
    }
    ((FrogletValue *)list->items)[list->count++] = value;
    return true;
}

/* The bytes of an array, checked: how many elements of `size` bytes, or -1. */
static int64_t fletllvm_fory_array_bytes(FletLlvmForyDecoder *decoder, int size, const uint8_t **bytes) {
    uint32_t count;
    if (!fletllvm_fory_get_var32(decoder, &count))
        return -1;
    if (count > fletllvm_fory_left(decoder)) {
        fletllvm_fory_malformed(decoder, "an array claims %u bytes but only %lld remain", count, (long long)fletllvm_fory_left(decoder));
        return -1;
    }
    if (count % (uint32_t)size != 0) {
        fletllvm_fory_malformed(decoder, "an array of %d-byte elements has %u bytes", size, count);
        return -1;
    }
    *bytes = decoder->bytes + decoder->at;
    decoder->at += count;
    return count / (uint32_t)size;
}

static bool fletllvm_fory_read_array(FletLlvmForyDecoder *decoder, int scalar, int id, FrogletValue *out) {
    int size;
    switch (id) {
        case FLETLLVM_WIRE_BoolArray:
        case FLETLLVM_WIRE_Int8Array:
        case FLETLLVM_WIRE_UInt8Array:
        case FLETLLVM_WIRE_Binary: size = 1; break;
        case FLETLLVM_WIRE_Int16Array:
        case FLETLLVM_WIRE_UInt16Array:
        case FLETLLVM_WIRE_Float16Array:
        case FLETLLVM_WIRE_BFloat16Array: size = 2; break;
        case FLETLLVM_WIRE_Int32Array:
        case FLETLLVM_WIRE_UInt32Array:
        case FLETLLVM_WIRE_Float32Array: size = 4; break;
        default: size = 8; break;
    }
    const uint8_t *bytes;
    int64_t count = fletllvm_fory_array_bytes(decoder, size, &bytes);
    if (count < 0 || !fletllvm_fory_spend(decoder, count / 4))
        return false;
    froglet_move(out, froglet_list_new(&fletllvm_any_list_def, count, decoder->fory->status));
    if (!fletllvm_fory_went(decoder->fory))
        return false;
    FrogletList *list = froglet_as_list(*out);
    FrogletValue *items = (FrogletValue *)list->items;
    for (int64_t i = 0; i < count; i++) {
        uint64_t bits = fletllvm_fory_load(bytes + i * size, size);
        if (scalar == FLETLLVM_SCALAR_BOOL) {
            if (bits > 1)
                return fletllvm_fory_malformed(decoder, "a Bool must be 0 or 1, found %u", (unsigned)bits);
            items[i] = froglet_from_bool(bits != 0);
        } else if (fletllvm_scalar_real(scalar)) {
            items[i] = froglet_from_f64(fletllvm_fory_real_of(bits, size, id == FLETLLVM_WIRE_BFloat16Array));
        } else {
            int64_t value = id == FLETLLVM_WIRE_Int8Array ? (int8_t)bits : id == FLETLLVM_WIRE_Int16Array ? (int16_t)bits
                : id == FLETLLVM_WIRE_Int32Array ? (int32_t)bits : (int64_t)bits;
            if (id == FLETLLVM_WIRE_UInt64Array && bits > (uint64_t)INT64_MAX)
                return fletllvm_fory_malformed(decoder, "%llu is above the largest UInt64 Froglet holds today", (unsigned long long)bits);
            if (!fletllvm_scalar_fits(scalar, value))
                return fletllvm_fory_malformed(decoder, "%lld does not fit in %s", (long long)value, fletllvm_plan_scalars[scalar].name);
            items[i] = froglet_from_i64(value);
        }
        list->count++;
    }
    return true;
}

/* The elements of a LIST or a SET, whatever their header says of them. */
static bool fletllvm_fory_read_elements(FletLlvmForyDecoder *decoder, const FletLlvmPlace *element, bool set, FrogletValue *out) {
    FletLlvmFory *fory = decoder->fory;
    const FletLlvmPlan *plan = element->plan;
    uint32_t count;
    uint8_t header;
    if (!fletllvm_fory_get_var32(decoder, &count) || !fletllvm_fory_spend(decoder, count) || !fletllvm_fory_get(decoder, &header))
        return false;
    if (header & 0xF0u)
        return fletllvm_fory_malformed(decoder, "collection header 0x%02X sets reserved bits", header);
    bool declared = (header & FLETLLVM_ELEMENTS_DECLARED) != 0, same = (header & FLETLLVM_ELEMENTS_SAME) != 0;
    if (declared && plan->kind == FLETLLVM_PLAN_ANY)
        return fletllvm_fory_malformed(decoder, "the elements are written as a declared type, but no element type is known here");
    FletLlvmWire shared, wire;
    const FletLlvmPlan *shared_plan = plan;
    if (!declared && same && count > 0) {
        if (!fletllvm_fory_read_type(decoder, &shared) ||
            (plan->kind == FLETLLVM_PLAN_ANY && (shared_plan = fletllvm_fory_plan_for(decoder, &shared)) == NULL))
            return false;
        if (!fletllvm_plan_accepts(shared_plan, &shared))
            return fletllvm_fory_unwanted(decoder, "expected elements of ", plan->name, " but found ", &shared, "");
    }
    FrogletList *list = NULL;
    if (set)
        froglet_move(out, fletllvm_new_map(&fletllvm_tables[FLETLLVM_SET_FORM], fory->status));
    else
        list = fletllvm_fory_new_list(decoder, count, out);
    if (!fletllvm_fory_went(fory))
        return false;
    for (uint32_t i = 0; i < count; i++) {
        int64_t slot = -1;
        FrogletValue item = froglet_null();
        int flag = header & (FLETLLVM_ELEMENTS_REFERENCES | FLETLLVM_ELEMENTS_NULLS) ? fletllvm_fory_read_flag(decoder, element, &item, &slot) : 1;
        bool fine = flag > 0 || (flag == 0 && fletllvm_fory_not_null(decoder, element, item, "a null element in a collection of ", ""));
        if (flag > 0) {
            fine = fletllvm_fory_descend(decoder) && (declared ? fletllvm_fory_read(decoder, plan, &item)
                : same ? fletllvm_fory_read_wire(decoder, shared_plan, &shared, &item)
                : fletllvm_fory_read_type(decoder, &wire) && fletllvm_fory_read_as(decoder, plan, &wire, &item));
            decoder->depth--;
            if (fine)
                fletllvm_fory_complete(decoder, slot, item);
        }
        if (fine && !set) {
            if (!fletllvm_fory_add(fory, list, item))
                return false;
            continue;
        }
        if (fine) {
            fletllvm_map_store(froglet_as_map(*out), item, fory->status);
            fine = fletllvm_fory_went(fory);
        }
        froglet_release(&item);
        if (!fine)
            return false;
    }
    return true;
}

/* The key or the value of a pair; `wire` is what the chunk said of them, NULL when each says it. */
static bool fletllvm_fory_read_side(FletLlvmForyDecoder *decoder, const FletLlvmPlace *place, bool declared, bool references,
    const FletLlvmWire *wire, FrogletValue *out) {
    int64_t slot = -1;
    FletLlvmWire own;
    if (references) {
        int flag = fletllvm_fory_read_flag(decoder, place, out, &slot);
        if (flag <= 0)
            return flag == 0 && fletllvm_fory_not_null(decoder, place, *out, "a null where a ", " is required");
    }
    if (!fletllvm_fory_descend(decoder) ||
        !(declared ? fletllvm_fory_read(decoder, place->plan, out)
            : (wire != NULL || fletllvm_fory_read_type(decoder, &own)) && fletllvm_fory_read_as(decoder, place->plan, wire != NULL ? wire : &own, out)))
        return false;
    decoder->depth--;
    fletllvm_fory_complete(decoder, slot, *out);
    return true;
}

static bool fletllvm_fory_read_map(FletLlvmForyDecoder *decoder, const FletLlvmPlan *plan, FrogletValue *out) {
    FletLlvmFory *fory = decoder->fory;
    const FletLlvmPlace *first = &plan->first, *second = &plan->second;
    uint32_t total;
    if (!fletllvm_fory_get_var32(decoder, &total) || !fletllvm_fory_spend(decoder, total))
        return false;
    froglet_move(out, fletllvm_new_map(&fletllvm_tables[0], fory->status));
    if (!fletllvm_fory_went(fory))
        return false;
    for (uint32_t read = 0; read < total;) {
        uint8_t header, size = 1;
        if (!fletllvm_fory_get(decoder, &header))
            return false;
        if (header & 0xC0u)
            return fletllvm_fory_malformed(decoder, "map chunk header 0x%02X sets reserved bits", header);
        bool key_null = (header & FLETLLVM_KEY_NULL) != 0, value_null = (header & FLETLLVM_VALUE_NULL) != 0;
        bool key_declared = (header & FLETLLVM_KEY_DECLARED) != 0, value_declared = (header & FLETLLVM_VALUE_DECLARED) != 0;
        bool key_references = (header & FLETLLVM_KEY_REFERENCES) != 0, value_references = (header & FLETLLVM_VALUE_REFERENCES) != 0;
        if ((key_declared && first->plan->kind == FLETLLVM_PLAN_ANY) || (value_declared && second->plan->kind == FLETLLVM_PLAN_ANY))
            return fletllvm_fory_malformed(decoder, "a map side is written as a declared type, but no type is known here");
        FletLlvmWire key_wire, value_wire;
        bool lone = key_null || value_null;
        if (lone) {
            if (key_null && !first->nullable)
                return fletllvm_fory_malformed(decoder, "a null key in a map of %s", first->plan->name);
            if (value_null && !fletllvm_fory_not_null(decoder, second, froglet_null(), "a null value in a map of ", ""))
                return false;
        } else {
            if (!fletllvm_fory_get(decoder, &size))
                return false;
            if (size == 0)
                return fletllvm_fory_malformed(decoder, "a map chunk of zero pairs");
            if ((uint64_t)read + size > total)
                return fletllvm_fory_malformed(decoder, "map chunks hold more than the %u pairs announced", total);
            if ((!key_declared && !fletllvm_fory_read_type(decoder, &key_wire)) ||
                (!value_declared && !fletllvm_fory_read_type(decoder, &value_wire)))
                return false;
        }
        for (int pair = 0; pair < size; pair++) {
            FrogletValue key = froglet_null(), value = froglet_null();
            bool fine = (key_null || fletllvm_fory_read_side(decoder, first, key_declared, key_references, lone ? NULL : &key_wire, &key)) &&
                (value_null || fletllvm_fory_read_side(decoder, second, value_declared, value_references, lone ? NULL : &value_wire, &value));
            if (fine) {
                fletllvm_map_set(froglet_as_map(*out), key, value, fory->status);
                fine = fletllvm_fory_went(fory);
            }
            froglet_release(&key);
            froglet_release(&value);
            if (!fine)
                return false;
        }
        read += size;
    }
    return true;
}

/* A value of an enum, whose parts the caller puts in place. */
static bool fletllvm_fory_new_enum(FletLlvmFory *fory, const FletLlvmPlan *plan, int32_t variant, FrogletValue *out) {
    FletLlvmEnumDesc *e = &fory->mod->enums[plan->id];
    int32_t count = fletllvm_fory_arity(e, variant);
    FrogletValue made = froglet_null();
    if (count == 0) {
        made.payload.reference = &fory->mod->enum_cells[e->first_cell + variant];
    } else {
        if (e->variant_defs[variant].field_count != count)
            e->variant_defs[variant].field_count = count;
        made = froglet_record_new(&e->variant_defs[variant], fory->status);
        if (!fletllvm_fory_went(fory))
            return false;
    }
    made.kind = FROGLET_ENUM;
    made.variant = (uint16_t)variant;
    froglet_move(out, made);
    return true;
}

/* Puts what was read, when it was `fine`, in place `index` of a record or an enum value, which holds nothing there yet. */
static bool fletllvm_fory_place(bool fine, FrogletValue cell, int32_t index, FrogletValue *read) {
    if (fine)
        froglet_record_set_part(froglet_as_record(cell), index, *read);
    else
        froglet_release(read);
    return fine;
}

/* What a variant of several parts holds: a LIST, each part of its own type. */
static bool fletllvm_fory_read_parts(FletLlvmForyDecoder *decoder, const FletLlvmPlace *places, int32_t expected, FrogletValue cell) {
    uint32_t count;
    uint8_t header;
    FletLlvmWire shared, wire;
    if (!fletllvm_fory_get_var32(decoder, &count))
        return false;
    if (count != (uint32_t)expected)
        return fletllvm_fory_malformed(decoder, "a payload of %d values holds %u", (int)expected, count);
    if (!fletllvm_fory_get(decoder, &header))
        return false;
    if (header & 0xF0u)
        return fletllvm_fory_malformed(decoder, "collection header 0x%02X sets reserved bits", header);
    if (header & FLETLLVM_ELEMENTS_DECLARED)
        return fletllvm_fory_malformed(decoder, "payload values must carry their types");
    bool same = (header & FLETLLVM_ELEMENTS_SAME) != 0;
    if (same && !fletllvm_fory_read_type(decoder, &shared))
        return false;
    for (int32_t i = 0; i < expected; i++) {
        int64_t slot = -1;
        int flag = 1;
        FrogletValue part = froglet_null();
        if (header & (FLETLLVM_ELEMENTS_REFERENCES | FLETLLVM_ELEMENTS_NULLS))
            flag = fletllvm_fory_read_flag(decoder, &places[i], &part, &slot);
        bool fine = flag > 0 ? (same || fletllvm_fory_read_type(decoder, &wire)) &&
                fletllvm_fory_read_as(decoder, places[i].plan, same ? &shared : &wire, &part)
            : flag == 0 && fletllvm_fory_not_null(decoder, &places[i], part, "a null payload where a ", " is required");
        if (fine && flag > 0)
            fletllvm_fory_complete(decoder, slot, part);
        if (!fletllvm_fory_place(fine, cell, i, &part))
            return false;
    }
    return true;
}

static bool fletllvm_fory_read_enum(FletLlvmForyDecoder *decoder, const FletLlvmPlan *plan, FrogletValue *out) {
    FletLlvmFory *fory = decoder->fory;
    const FletLlvmEnumDesc *e = &fory->mod->enums[plan->id];
    uint32_t variant;
    if (!fletllvm_fory_get_var32(decoder, &variant))
        return false;
    if (variant >= (uint32_t)e->variant_count)
        return fletllvm_fory_malformed(decoder, "%s has no variant #%u", e->name, variant);
    if (plan->kind == FLETLLVM_PLAN_UNION && plan->parts == NULL)
        return fletllvm_fory_outside(fory);
    if (!fletllvm_fory_new_enum(fory, plan, (int32_t)variant, out))
        return false;
    if (plan->kind == FLETLLVM_PLAN_ENUM)
        return true;
    const char *name = e->variant_names[variant];
    int32_t count = fletllvm_fory_arity(e, (int32_t)variant);
    FrogletValue part = froglet_null();
    if (count == 1)
        return fletllvm_fory_place(fletllvm_fory_read_full(decoder, plan->parts[variant], &part), *out, 0, &part);
    int64_t slot;
    FletLlvmWire wire;
    FrogletValue decided = froglet_null();
    int flag = fletllvm_fory_read_flag(decoder, NULL, &decided, &slot);
    froglet_release(&decided);
    if (flag <= 0)
        return flag == 0 && (count == 0 || fletllvm_fory_malformed(decoder, "%s.%s needs its payload", e->name, name));
    if (!fletllvm_fory_read_type(decoder, &wire))
        return false;
    if (count == 0 && wire.id != FLETLLVM_WIRE_None)
        return fletllvm_fory_malformed(decoder, "%s.%s carries no value", e->name, name);
    if (count > 0 && wire.id != FLETLLVM_WIRE_List)
        return fletllvm_fory_malformed(decoder, "the payload of %s must be a LIST", name);
    if (count > 0 && !fletllvm_fory_read_parts(decoder, plan->parts[variant], count, *out))
        return false;
    fletllvm_fory_complete(decoder, slot, froglet_null());
    return true;
}

/* The data of a type as this program writes it. */
static bool fletllvm_fory_read(FletLlvmForyDecoder *decoder, const FletLlvmPlan *plan, FrogletValue *out) {
    FletLlvmFory *fory = decoder->fory;
    switch (plan->kind) {
        case FLETLLVM_PLAN_ANY:
            return fletllvm_fory_malformed(decoder, "a dynamic value without type information");
        case FLETLLVM_PLAN_SCALAR: {
            if (plan->scalar == FLETLLVM_SCALAR_BOOL)
                return fletllvm_fory_read_bool(decoder, out);
            if (plan->scalar == FLETLLVM_SCALAR_UINT64) {
                uint64_t bits;
                if (!fletllvm_fory_get_var64(decoder, &bits))
                    return false;
                if (bits > (uint64_t)INT64_MAX)
                    return fletllvm_fory_malformed(decoder, "%llu is above the largest UInt64 Froglet holds today (9223372036854775807)",
                        (unsigned long long)bits);
                froglet_move(out, froglet_from_i64((int64_t)bits));
                return true;
            }
            return fletllvm_fory_read_number(decoder, plan, fletllvm_scalars[plan->scalar].id, out);
        }
        case FLETLLVM_PLAN_STRING:
            return fletllvm_fory_read_string(decoder, out);
        case FLETLLVM_PLAN_DURATION:
            return fletllvm_fory_read_duration(decoder, out);
        case FLETLLVM_PLAN_BINARY: {
            const uint8_t *bytes;
            int64_t count = fletllvm_fory_array_bytes(decoder, 1, &bytes);
            return count >= 0 && fletllvm_fory_spend(decoder, count / 8) &&
                fletllvm_fory_byte_list(fory, bytes, (size_t)count, plan->scalar != FLETLLVM_SCALAR_UINT8, out);
        }
        case FLETLLVM_PLAN_ARRAY:
            return fletllvm_fory_read_array(decoder, plan->scalar, fletllvm_scalars[plan->scalar].array_id, out);
        case FLETLLVM_PLAN_LIST:
        case FLETLLVM_PLAN_SET:
            return fletllvm_fory_read_elements(decoder, &plan->first, plan->kind == FLETLLVM_PLAN_SET, out);
        case FLETLLVM_PLAN_MAP:
            return fletllvm_fory_read_map(decoder, plan, out);
        case FLETLLVM_PLAN_STRUCT:
            froglet_move(out, froglet_record_new(&fory->mod->records[plan->id].rt_def, fory->status));
            if (!fletllvm_fory_went(fory))
                return false;
            for (int32_t i = 0; i < plan->field_count; i++) {
                FrogletValue read = froglet_null();
                if (!fletllvm_fory_place(fletllvm_fory_read_field(decoder, &plan->fields[i].place, &read), *out, plan->fields[i].index, &read))
                    return false;
            }
            return true;
        case FLETLLVM_PLAN_ENUM:
        case FLETLLVM_PLAN_UNION:
            return fletllvm_fory_read_enum(decoder, plan, out);
        default:
            froglet_move(out, froglet_null());
            return true;
    }
}

/* The data `wire` announced, which the plan accepts. */
static bool fletllvm_fory_read_wire(FletLlvmForyDecoder *decoder, const FletLlvmPlan *plan, const FletLlvmWire *wire, FrogletValue *out) {
    if (plan->kind == FLETLLVM_PLAN_SCALAR && plan->scalar != FLETLLVM_SCALAR_BOOL)
        return fletllvm_fory_read_number(decoder, plan, wire->id, out);
    if (plan->kind == FLETLLVM_PLAN_ARRAY) {
        FletLlvmPlace element = { &fletllvm_plan_scalars[plan->scalar], false };
        return wire->id == FLETLLVM_WIRE_List ? fletllvm_fory_read_elements(decoder, &element, false, out)
            : fletllvm_fory_read_array(decoder, plan->scalar, wire->id, out);
    }
    return fletllvm_fory_read(decoder, plan, out);
}

/* A whole message. */
static bool fletllvm_fory_decode(FletLlvmFory *fory, FrogletValue type, const uint8_t *bytes, int64_t length, FrogletValue *out) {
    FletLlvmPlace place;
    uint8_t header;
    if (!fletllvm_fory_resolve(fory, type, &place))
        return false;
    FletLlvmForyDecoder decoder = { .fory = fory, .bytes = bytes, .length = length, .budget = 1024 + 16 * length };
    if (!fletllvm_fory_get(&decoder, &header))
        return false;
    if (header == 0x03 && length == 1) {
        froglet_move(out, froglet_null());
        return fletllvm_fory_not_null(&decoder, &place, *out, "a null message where a ", " is required");
    }
    if (header == 0)
        return fletllvm_fory_wrong(fory, FLETLLVM_FORY_FORMAT, "The data is Fory native-mode (not XLang): its header has no XLang flag.");
    if (header > 0x02)
        return fletllvm_fory_wrong(fory, FLETLLVM_FORY_FORMAT,
            "Unsupported Fory header 0x%02X: out-of-band buffers and reserved flags are not supported.", header);
    bool fine = fletllvm_fory_read_full(&decoder, &place, out);
    if (fine && decoder.at < length)
        fine = fletllvm_fory_malformed(&decoder, "%lld byte(s) follow the value", (long long)fletllvm_fory_left(&decoder));
    for (uint32_t i = 0; i < decoder.meta_count; i++)
        free(decoder.metas[i]);
    free(decoder.metas);
    for (uint32_t i = 0; i < decoder.reference_count; i++)
        froglet_release(&decoder.references[i].value);
    free(decoder.references);
    return fine;
}

/* ── JSON written ────────────────────────────────────────────────────────────────────────────────────────── */

/* The code units above 0x7F that System.Text.Encodings.Web writes as they are when it is given every range: from, to. */
static const uint16_t fletllvm_fory_json_plain[] = {
    0x00A1, 0x0377, 0x037A, 0x037F, 0x0384, 0x038A, 0x038C, 0x038C, 0x038E, 0x03A1, 0x03A3, 0x052F, 0x0531, 0x0556,
    0x0559, 0x058A, 0x058D, 0x058F, 0x0591, 0x05C7, 0x05D0, 0x05EA, 0x05EF, 0x05F4, 0x0600, 0x070D, 0x070F, 0x074A,
    0x074D, 0x07B1, 0x07C0, 0x07FA, 0x07FD, 0x082D, 0x0830, 0x083E, 0x0840, 0x085B, 0x085E, 0x085E, 0x0860, 0x086A,
    0x0870, 0x088E, 0x0890, 0x0891, 0x0897, 0x0983, 0x0985, 0x098C, 0x098F, 0x0990, 0x0993, 0x09A8, 0x09AA, 0x09B0,
    0x09B2, 0x09B2, 0x09B6, 0x09B9, 0x09BC, 0x09C4, 0x09C7, 0x09C8, 0x09CB, 0x09CE, 0x09D7, 0x09D7, 0x09DC, 0x09DD,
    0x09DF, 0x09E3, 0x09E6, 0x09FE, 0x0A01, 0x0A03, 0x0A05, 0x0A0A, 0x0A0F, 0x0A10, 0x0A13, 0x0A28, 0x0A2A, 0x0A30,
    0x0A32, 0x0A33, 0x0A35, 0x0A36, 0x0A38, 0x0A39, 0x0A3C, 0x0A3C, 0x0A3E, 0x0A42, 0x0A47, 0x0A48, 0x0A4B, 0x0A4D,
    0x0A51, 0x0A51, 0x0A59, 0x0A5C, 0x0A5E, 0x0A5E, 0x0A66, 0x0A76, 0x0A81, 0x0A83, 0x0A85, 0x0A8D, 0x0A8F, 0x0A91,
    0x0A93, 0x0AA8, 0x0AAA, 0x0AB0, 0x0AB2, 0x0AB3, 0x0AB5, 0x0AB9, 0x0ABC, 0x0AC5, 0x0AC7, 0x0AC9, 0x0ACB, 0x0ACD,
    0x0AD0, 0x0AD0, 0x0AE0, 0x0AE3, 0x0AE6, 0x0AF1, 0x0AF9, 0x0AFF, 0x0B01, 0x0B03, 0x0B05, 0x0B0C, 0x0B0F, 0x0B10,
    0x0B13, 0x0B28, 0x0B2A, 0x0B30, 0x0B32, 0x0B33, 0x0B35, 0x0B39, 0x0B3C, 0x0B44, 0x0B47, 0x0B48, 0x0B4B, 0x0B4D,
    0x0B55, 0x0B57, 0x0B5C, 0x0B5D, 0x0B5F, 0x0B63, 0x0B66, 0x0B77, 0x0B82, 0x0B83, 0x0B85, 0x0B8A, 0x0B8E, 0x0B90,
    0x0B92, 0x0B95, 0x0B99, 0x0B9A, 0x0B9C, 0x0B9C, 0x0B9E, 0x0B9F, 0x0BA3, 0x0BA4, 0x0BA8, 0x0BAA, 0x0BAE, 0x0BB9,
    0x0BBE, 0x0BC2, 0x0BC6, 0x0BC8, 0x0BCA, 0x0BCD, 0x0BD0, 0x0BD0, 0x0BD7, 0x0BD7, 0x0BE6, 0x0BFA, 0x0C00, 0x0C0C,
    0x0C0E, 0x0C10, 0x0C12, 0x0C28, 0x0C2A, 0x0C39, 0x0C3C, 0x0C44, 0x0C46, 0x0C48, 0x0C4A, 0x0C4D, 0x0C55, 0x0C56,
    0x0C58, 0x0C5A, 0x0C5D, 0x0C5D, 0x0C60, 0x0C63, 0x0C66, 0x0C6F, 0x0C77, 0x0C8C, 0x0C8E, 0x0C90, 0x0C92, 0x0CA8,
    0x0CAA, 0x0CB3, 0x0CB5, 0x0CB9, 0x0CBC, 0x0CC4, 0x0CC6, 0x0CC8, 0x0CCA, 0x0CCD, 0x0CD5, 0x0CD6, 0x0CDD, 0x0CDE,
    0x0CE0, 0x0CE3, 0x0CE6, 0x0CEF, 0x0CF1, 0x0CF3, 0x0D00, 0x0D0C, 0x0D0E, 0x0D10, 0x0D12, 0x0D44, 0x0D46, 0x0D48,
    0x0D4A, 0x0D4F, 0x0D54, 0x0D63, 0x0D66, 0x0D7F, 0x0D81, 0x0D83, 0x0D85, 0x0D96, 0x0D9A, 0x0DB1, 0x0DB3, 0x0DBB,
    0x0DBD, 0x0DBD, 0x0DC0, 0x0DC6, 0x0DCA, 0x0DCA, 0x0DCF, 0x0DD4, 0x0DD6, 0x0DD6, 0x0DD8, 0x0DDF, 0x0DE6, 0x0DEF,
    0x0DF2, 0x0DF4, 0x0E01, 0x0E3A, 0x0E3F, 0x0E5B, 0x0E81, 0x0E82, 0x0E84, 0x0E84, 0x0E86, 0x0E8A, 0x0E8C, 0x0EA3,
    0x0EA5, 0x0EA5, 0x0EA7, 0x0EBD, 0x0EC0, 0x0EC4, 0x0EC6, 0x0EC6, 0x0EC8, 0x0ECE, 0x0ED0, 0x0ED9, 0x0EDC, 0x0EDF,
    0x0F00, 0x0F47, 0x0F49, 0x0F6C, 0x0F71, 0x0F97, 0x0F99, 0x0FBC, 0x0FBE, 0x0FCC, 0x0FCE, 0x0FDA, 0x1000, 0x10C5,
    0x10C7, 0x10C7, 0x10CD, 0x10CD, 0x10D0, 0x1248, 0x124A, 0x124D, 0x1250, 0x1256, 0x1258, 0x1258, 0x125A, 0x125D,
    0x1260, 0x1288, 0x128A, 0x128D, 0x1290, 0x12B0, 0x12B2, 0x12B5, 0x12B8, 0x12BE, 0x12C0, 0x12C0, 0x12C2, 0x12C5,
    0x12C8, 0x12D6, 0x12D8, 0x1310, 0x1312, 0x1315, 0x1318, 0x135A, 0x135D, 0x137C, 0x1380, 0x1399, 0x13A0, 0x13F5,
    0x13F8, 0x13FD, 0x1400, 0x167F, 0x1681, 0x169C, 0x16A0, 0x16F8, 0x1700, 0x1715, 0x171F, 0x1736, 0x1740, 0x1753,
    0x1760, 0x176C, 0x176E, 0x1770, 0x1772, 0x1773, 0x1780, 0x17DD, 0x17E0, 0x17E9, 0x17F0, 0x17F9, 0x1800, 0x1819,
    0x1820, 0x1878, 0x1880, 0x18AA, 0x18B0, 0x18F5, 0x1900, 0x191E, 0x1920, 0x192B, 0x1930, 0x193B, 0x1940, 0x1940,
    0x1944, 0x196D, 0x1970, 0x1974, 0x1980, 0x19AB, 0x19B0, 0x19C9, 0x19D0, 0x19DA, 0x19DE, 0x1A1B, 0x1A1E, 0x1A5E,
    0x1A60, 0x1A7C, 0x1A7F, 0x1A89, 0x1A90, 0x1A99, 0x1AA0, 0x1AAD, 0x1AB0, 0x1ACE, 0x1B00, 0x1B4C, 0x1B4E, 0x1BF3,
    0x1BFC, 0x1C37, 0x1C3B, 0x1C49, 0x1C4D, 0x1C8A, 0x1C90, 0x1CBA, 0x1CBD, 0x1CC7, 0x1CD0, 0x1CFA, 0x1D00, 0x1F15,
    0x1F18, 0x1F1D, 0x1F20, 0x1F45, 0x1F48, 0x1F4D, 0x1F50, 0x1F57, 0x1F59, 0x1F59, 0x1F5B, 0x1F5B, 0x1F5D, 0x1F5D,
    0x1F5F, 0x1F7D, 0x1F80, 0x1FB4, 0x1FB6, 0x1FC4, 0x1FC6, 0x1FD3, 0x1FD6, 0x1FDB, 0x1FDD, 0x1FEF, 0x1FF2, 0x1FF4,
    0x1FF6, 0x1FFE, 0x200B, 0x2027, 0x202A, 0x202E, 0x2030, 0x205E, 0x2060, 0x2064, 0x2066, 0x2071, 0x2074, 0x208E,
    0x2090, 0x209C, 0x20A0, 0x20C0, 0x20D0, 0x20F0, 0x2100, 0x218B, 0x2190, 0x2429, 0x2440, 0x244A, 0x2460, 0x2B73,
    0x2B76, 0x2B95, 0x2B97, 0x2CF3, 0x2CF9, 0x2D25, 0x2D27, 0x2D27, 0x2D2D, 0x2D2D, 0x2D30, 0x2D67, 0x2D6F, 0x2D70,
    0x2D7F, 0x2D96, 0x2DA0, 0x2DA6, 0x2DA8, 0x2DAE, 0x2DB0, 0x2DB6, 0x2DB8, 0x2DBE, 0x2DC0, 0x2DC6, 0x2DC8, 0x2DCE,
    0x2DD0, 0x2DD6, 0x2DD8, 0x2DDE, 0x2DE0, 0x2E5D, 0x2E80, 0x2E99, 0x2E9B, 0x2EF3, 0x2F00, 0x2FD5, 0x2FF0, 0x2FFF,
    0x3001, 0x303F, 0x3041, 0x3096, 0x3099, 0x30FF, 0x3105, 0x312F, 0x3131, 0x318E, 0x3190, 0x31E5, 0x31EF, 0x321E,
    0x3220, 0xA48C, 0xA490, 0xA4C6, 0xA4D0, 0xA62B, 0xA640, 0xA6F7, 0xA700, 0xA7CD, 0xA7D0, 0xA7D1, 0xA7D3, 0xA7D3,
    0xA7D5, 0xA7DC, 0xA7F2, 0xA82C, 0xA830, 0xA839, 0xA840, 0xA877, 0xA880, 0xA8C5, 0xA8CE, 0xA8D9, 0xA8E0, 0xA953,
    0xA95F, 0xA97C, 0xA980, 0xA9CD, 0xA9CF, 0xA9D9, 0xA9DE, 0xA9FE, 0xAA00, 0xAA36, 0xAA40, 0xAA4D, 0xAA50, 0xAA59,
    0xAA5C, 0xAAC2, 0xAADB, 0xAAF6, 0xAB01, 0xAB06, 0xAB09, 0xAB0E, 0xAB11, 0xAB16, 0xAB20, 0xAB26, 0xAB28, 0xAB2E,
    0xAB30, 0xAB6B, 0xAB70, 0xABED, 0xABF0, 0xABF9, 0xAC00, 0xD7A3, 0xD7B0, 0xD7C6, 0xD7CB, 0xD7FB, 0xF900, 0xFA6D,
    0xFA70, 0xFAD9, 0xFB00, 0xFB06, 0xFB13, 0xFB17, 0xFB1D, 0xFB36, 0xFB38, 0xFB3C, 0xFB3E, 0xFB3E, 0xFB40, 0xFB41,
    0xFB43, 0xFB44, 0xFB46, 0xFBC2, 0xFBD3, 0xFD8F, 0xFD92, 0xFDC7, 0xFDCF, 0xFDCF, 0xFDF0, 0xFE19, 0xFE20, 0xFE52,
    0xFE54, 0xFE66, 0xFE68, 0xFE6B, 0xFE70, 0xFE74, 0xFE76, 0xFEFC, 0xFF01, 0xFFBE, 0xFFC2, 0xFFC7, 0xFFCA, 0xFFCF,
    0xFFD2, 0xFFD7, 0xFFDA, 0xFFDC, 0xFFE0, 0xFFE6, 0xFFE8, 0xFFEE, 0xFFF9, 0xFFFD
};

static bool fletllvm_fory_json_is_plain(uint32_t point) {
    if (point < 0x80u)
        return point >= 0x20u && point != 0x7Fu && strchr("\"&'+<>\\`", (int)point) == NULL;
    size_t low = 0, high = sizeof fletllvm_fory_json_plain / sizeof *fletllvm_fory_json_plain / 2;
    while (low < high) {
        size_t middle = (low + high) / 2;
        if (point > fletllvm_fory_json_plain[middle * 2 + 1])
            low = middle + 1;
        else if (point < fletllvm_fory_json_plain[middle * 2])
            high = middle;
        else
            return true;
    }
    return false;
}

static bool fletllvm_fory_json_point(FletLlvmFory *fory, FletLlvmForyBytes *to, uint32_t point) {
    char text[16];
    int size;
    const char *named = point != 0 && point < 0x80u ? strchr("\bb\ff\nn\rr\tt\\\\", (int)point) : NULL;
    if (point >= 0xD800u && point <= 0xDFFFu) /* half a pair; U+FFFD itself is written as it is */
        size = snprintf(text, sizeof text, "\\uFFFD");
    else if (fletllvm_fory_json_is_plain(point))
        size = fletllvm_fory_point(point, text);
    else if (named != NULL && (point < 0x20u || point == '\\'))
        size = snprintf(text, sizeof text, "\\%c", named[1]);
    else if (point < 0x10000u)
        size = snprintf(text, sizeof text, "\\u%04X", (unsigned)point);
    else
        size = snprintf(text, sizeof text, "\\u%04X\\u%04X", (unsigned)(0xD800u + ((point - 0x10000u) >> 10)), (unsigned)(0xDC00u + (point & 0x3FFu)));
    return fletllvm_fory_put_all(fory, to, text, (size_t)size);
}

static bool fletllvm_fory_json_text(FletLlvmFory *fory, FletLlvmForyBytes *to, FrogletValue value) {
    const FrogletString *text = froglet_as_text(value);
    bool fine = fletllvm_fory_put(fory, to, '"');
    for (int64_t at = 0; fine && at < text->length;)
        fine = fletllvm_fory_json_point(fory, to, fletllvm_fory_next(text, &at));
    return fine && fletllvm_fory_put(fory, to, '"');
}

/* The same of a name of the program. */
static bool fletllvm_fory_json_name(FletLlvmFory *fory, FletLlvmForyBytes *to, const char *name) {
    size_t length = strlen(name);
    bool fine = fletllvm_fory_put(fory, to, '"');
    for (size_t at = 0; fine && at < length;)
        fine = fletllvm_fory_json_point(fory, to, froglet_utf8_next((const uint8_t *)name, length, &at));
    return fine && fletllvm_fory_put(fory, to, '"');
}

static bool fletllvm_fory_json_write(FletLlvmFory *fory, FletLlvmForyBytes *to, FrogletValue value, int depth) {
#define FLETLLVM_JSON_PUT(BYTE) fletllvm_fory_put(fory, to, (uint8_t)(BYTE))
    char shown[40];
    if (depth > 64)
        return fletllvm_fory_wrong(fory, FLETLLVM_FORY_JSON, "JSON values nest at most 64 levels deep.");
    switch (value.kind) {
        case FROGLET_NULL:
            return fletllvm_fory_put_all(fory, to, "null", 4);
        case FROGLET_BOOL:
            return froglet_as_bool(value) ? fletllvm_fory_put_all(fory, to, "true", 4) : fletllvm_fory_put_all(fory, to, "false", 5);
        case FROGLET_INTEGER:
            return fletllvm_fory_put_all(fory, to, shown, (size_t)snprintf(shown, sizeof shown, "%lld", (long long)froglet_as_i64(value)));
        case FROGLET_FLOAT:
            if (!isfinite(froglet_as_f64(value)))
                return fletllvm_fory_wrong(fory, FLETLLVM_FORY_JSON, "JSON cannot represent NaN or infinity.");
            return fletllvm_fory_put_all(fory, to, shown, (size_t)froglet_format_f64(froglet_as_f64(value), shown));
        case FROGLET_STRING:
            return fletllvm_fory_json_text(fory, to, value);
        case FROGLET_ENUM: {
            const FrogletRecord *cell = froglet_as_record(value);
            const FletLlvmEnumDesc *e = fletllvm_enum_of(fory->mod, froglet_definition_of(cell));
            const char *name = e != NULL ? e->variant_names[froglet_definition_of(cell) - e->variant_defs] : froglet_definition_of(cell)->name;
            int32_t count = froglet_field_count_of(cell);
            if (count == 0)
                return fletllvm_fory_json_name(fory, to, name);
            if (e == NULL || strcmp(e->name, "Result") == 0)
                break;
            bool fine = FLETLLVM_JSON_PUT('{') && fletllvm_fory_json_name(fory, to, name) && FLETLLVM_JSON_PUT(':') &&
                (count == 1 || FLETLLVM_JSON_PUT('['));
            for (int32_t i = 0; fine && i < count; i++)
                fine = (i == 0 || FLETLLVM_JSON_PUT(',')) && fletllvm_fory_json_write(fory, to, froglet_record_part(cell, i), depth + 1);
            return fine && (count == 1 || FLETLLVM_JSON_PUT(']')) && FLETLLVM_JSON_PUT('}');
        }
        case FROGLET_LIST: {
            const FrogletList *list = froglet_as_list(value);
            FrogletValue made = froglet_null();
            bool fine = FLETLLVM_JSON_PUT('[');
            for (int64_t i = 0; fine && i < list->count; i++) {
                FrogletValue item = fletllvm_fory_lend(list, i, &made, fory->status);
                fine = fletllvm_fory_went(fory) && (i == 0 || FLETLLVM_JSON_PUT(',')) && fletllvm_fory_json_write(fory, to, item, depth + 1);
            }
            froglet_release(&made);
            return fine && FLETLLVM_JSON_PUT(']');
        }
        case FROGLET_SET:
        case FROGLET_MAP: {
            const FrogletMap *map = froglet_as_map(value);
            bool set = value.kind == FROGLET_SET, first = true;
            bool fine = FLETLLVM_JSON_PUT(set ? '[' : '{');
            for (int64_t slot = 0; fine && slot < map->used; slot++) {
                if (!froglet_map_alive(map, map->definition, slot))
                    continue;
                FrogletValue item = fletllvm_map_key(map, slot);
                fine = first || FLETLLVM_JSON_PUT(',');
                first = false;
                if (!set) {
                    if (item.kind != FROGLET_STRING)
                        froglet_move(&item, froglet_text_display_value(item, fory->status));
                    fine = fine && fletllvm_fory_went(fory) && fletllvm_fory_json_text(fory, to, item) && FLETLLVM_JSON_PUT(':');
                    froglet_move(&item, fletllvm_map_value(map, slot));
                }
                fine = fine && fletllvm_fory_json_write(fory, to, item, depth + 1);
                froglet_release(&item);
            }
            return fine && FLETLLVM_JSON_PUT(set ? ']' : '}');
        }
        case FROGLET_RECORD: {
            const FrogletRecord *cell = froglet_as_record(value);
            const FletLlvmRecordDesc *record = fletllvm_record_of(froglet_definition_of(cell));
            bool fine = FLETLLVM_JSON_PUT('{');
            for (int32_t i = 0; fine && i < record->field_count; i++)
                fine = (i == 0 || FLETLLVM_JSON_PUT(',')) && fletllvm_fory_json_name(fory, to, record->field_names[i]) &&
                    FLETLLVM_JSON_PUT(':') && fletllvm_fory_json_write(fory, to, froglet_record_part(cell, i), depth + 1);
            return fine && FLETLLVM_JSON_PUT('}');
        }
        default:
            break;
    }
#undef FLETLLVM_JSON_PUT
    return fletllvm_fory_wrong(fory, FLETLLVM_FORY_JSON, "A %s value has no JSON form; use a Map, a List, a record or a scalar.",
        value.kind == FROGLET_ENUM ? "Result" : fletllvm_runtime_type_name(fory->mod, &value));
}

/* ── JSON read ───────────────────────────────────────────────────────────────────────────────────────────── */

typedef struct FletLlvmForyJson {
    FletLlvmFory *fory;
    const uint8_t *bytes;
    const FletLlvmJsonNode *nodes;
} FletLlvmForyJson;

/* Where a value is in the document, for messages: a member of what is around it, or an element. */
typedef struct FletLlvmJsonPath {
    const struct FletLlvmJsonPath *around;
    /* A name of the program, or a String, or neither: then an index. */
    const char *name;
    const FrogletValue *key;
    int64_t index;
} FletLlvmJsonPath;

static void fletllvm_fory_path_say(FletLlvmFory *fory, const FletLlvmJsonPath *path, FletLlvmText *to) {
    if (path == NULL) {
        fletllvm_say(to, "$");
        return;
    }
    fletllvm_fory_path_say(fory, path->around, to);
    if (path->key != NULL) {
        char *key = fletllvm_fory_cstr(fory, *path->key);
        fletllvm_say(to, ".%s", key != NULL ? key : "");
        free(key);
    } else if (path->name != NULL) {
        fletllvm_say(to, ".%s", path->name);
    } else {
        fletllvm_say(to, "[%lld]", (long long)path->index);
    }
}

/* What does not have the shape its type asks for. */
static bool fletllvm_fory_shape(FletLlvmForyJson *json, const FletLlvmJsonPath *path, const char *format, ...) {
    FletLlvmText at = { NULL, 0 }, what = { NULL, 0 };
    va_list values;
    va_start(values, format);
    fletllvm_say_list(&what, format, values);
    va_end(values);
    fletllvm_fory_path_say(json->fory, path, &at);
    fletllvm_fory_wrong(json->fory, FLETLLVM_FORY_JSON, "JSON at %s: %s.", at.text != NULL ? at.text : "", what.text != NULL ? what.text : "");
    free(at.text);
    free(what.text);
    return false;
}

static uint32_t fletllvm_fory_json_hex(const uint8_t *at) {
    uint32_t value = 0;
    for (int i = 0; i < 4; i++)
        value = value << 4 | (uint32_t)fletllvm_json_hex(at[i]);
    return value;
}

/* The bytes of a String or a name written with escapes, from `at`, into `to`, which has room for as many: how many, or -1
 * for half a surrogate pair. */
static int64_t fletllvm_fory_json_unescape(FletLlvmFory *fory, const uint8_t *from, int64_t length, uint8_t *to) {
    int64_t made = 0;
    for (int64_t at = 0; at < length;) {
        uint8_t byte = from[at++];
        if (byte != '\\') {
            to[made++] = byte;
            continue;
        }
        byte = from[at++];
        const char *named = strchr("bnrtf", byte);
        if (byte != 'u') {
            to[made++] = named != NULL ? (uint8_t)"\b\n\r\t\f"[named - "bnrtf"] : byte;
            continue;
        }
        uint32_t point = fletllvm_fory_json_hex(from + at), wrong = 0;
        at += 4;
        if (fletllvm_is_low(point)) {
            wrong = point;
        } else if (fletllvm_is_high(point)) {
            if (at + 6 > length || from[at] != '\\' || from[at + 1] != 'u') {
                fletllvm_fory_wrong(fory, FLETLLVM_FORY_INVALID, "Cannot read incomplete UTF-16 JSON text as string with missing low surrogate.");
                return -1;
            }
            uint32_t low = fletllvm_fory_json_hex(from + at + 2);
            at += 6;
            if (fletllvm_is_low(low))
                point = 0x10000u + ((point - 0xD800u) << 10) + (low - 0xDC00u);
            else
                wrong = low;
        }
        if (wrong != 0 || fletllvm_is_high(point)) {
            fletllvm_fory_wrong(fory, FLETLLVM_FORY_INVALID,
                "Cannot read invalid UTF-16 JSON text as string. Invalid surrogate value: '0x%02X'.", (unsigned)wrong);
            return -1;
        }
        if (point == 0)
            to[made++] = 0;
        else
            made += fletllvm_fory_point(point, (char *)to + made);
    }
    return made;
}

/* Whether bytes are UTF-8 with nothing wrong in them. */
static bool fletllvm_fory_is_utf8(const uint8_t *bytes, size_t length) {
    for (size_t at = 0; at < length;) {
        size_t from = at;
        if (froglet_utf8_next(bytes, length, &at) == 0xFFFDu && (at - from != 3 || memcmp(bytes + from, "\xEF\xBF\xBD", 3) != 0))
            return false;
    }
    return true;
}

/* A String or a name. */
static bool fletllvm_fory_json_string(FletLlvmForyJson *json, const FletLlvmJsonNode *node, FrogletValue *out) {
    FletLlvmFory *fory = json->fory;
    const uint8_t *bytes = json->bytes + node->start;
    int64_t length = node->length;
    uint8_t *made = NULL;
    if (node->tag & FLETLLVM_JSON_ESCAPED) {
        made = (uint8_t *)malloc((size_t)length + 1);
        if (made == NULL)
            return fletllvm_fory_no_memory(fory);
        length = fletllvm_fory_json_unescape(fory, bytes, length, made);
        bytes = made;
    }
    bool fine = length >= 0 && (fletllvm_fory_is_utf8(bytes, (size_t)length) ||
        fletllvm_fory_wrong(fory, FLETLLVM_FORY_INVALID, "Cannot transcode invalid UTF-8 JSON text to UTF-16 string."));
    if (fine) {
        froglet_move(out, froglet_text_from_utf8(bytes, (size_t)length, fory->status));
        fine = fletllvm_fory_went(fory);
    }
    free(made);
    return fine;
}

/* The value of an object's last member of that name (JsonElement.TryGetProperty), 0 when there is none. Names are looked
 * at from the last one, and one written with escapes is read only when it can be the one looked for. */
static uint32_t fletllvm_fory_json_member(FletLlvmForyJson *json, uint32_t object, const char *name) {
    size_t length = strlen(name);
    uint32_t found = 0, at = object + 1;
    int said = json->fory->wrong;
    for (uint32_t member = 0; member < json->nodes[object].length; member++) {
        const FletLlvmJsonNode *node = &json->nodes[at];
        const uint8_t *bytes = json->bytes + node->start;
        bool same = false;
        if (!(node->tag & FLETLLVM_JSON_ESCAPED)) {
            same = node->length == length && memcmp(bytes, name, length) == 0;
        } else if (node->length > length) {
            size_t plain = (size_t)((const uint8_t *)memchr(bytes, '\\', node->length) - bytes);
            uint8_t *made = length > plain && memcmp(bytes, name, plain) == 0 ? (uint8_t *)malloc(node->length) : NULL;
            if (made != NULL) {
                FletLlvmFory reading = { json->fory->mod, json->fory->status, FLETLLVM_FORY_FINE, { NULL, 0 } };
                int64_t count = fletllvm_fory_json_unescape(&reading, bytes + plain, (int64_t)(node->length - plain), made);
                same = count == (int64_t)(length - plain) && memcmp(made, name + plain, (size_t)count) == 0;
                if (count < 0) {
                    free(json->fory->said.text);
                    json->fory->said = reading.said;
                    json->fory->wrong = reading.wrong;
                }
                free(made);
            }
        }
        if (same) {
            found = at + 1;
            /* What is wrong before it is never met. */
            json->fory->wrong = said;
        }
        at = FLETLLVM_JSON_NEXT(&json->nodes[at + 1]);
    }
    return json->fory->wrong == said ? found : 0;
}

/* A whole number that is an Int (JsonElement.TryGetInt64). */
static bool fletllvm_fory_json_whole(const uint8_t *digits, int64_t length, int64_t *value) {
    bool negative = length > 0 && digits[0] == '-';
    uint64_t made = 0, most = (uint64_t)INT64_MAX + (negative ? 1u : 0u);
    int64_t at = negative ? 1 : 0;
    if (at == length)
        return false;
    for (; at < length; at++) {
        uint32_t digit = (uint32_t)digits[at] - '0';
        if (digit > 9u || made > (most - digit) / 10)
            return false;
        made = made * 10 + digit;
    }
    *value = (int64_t)(negative ? 0 - made : made);
    return true;
}

static bool fletllvm_fory_json_real(FletLlvmForyJson *json, const FletLlvmJsonNode *node, double *real) {
    char at_hand[64];
    char *digits = node->length < sizeof at_hand ? at_hand : (char *)malloc((size_t)node->length + 1);
    if (digits == NULL)
        return fletllvm_fory_no_memory(json->fory);
    memcpy(digits, json->bytes + node->start, node->length);
    digits[node->length] = '\0';
    *real = strtod(digits, NULL);
    if (digits != at_hand)
        free(digits);
    return true;
}

static bool fletllvm_fory_json_read(FletLlvmForyJson *json, uint32_t at, const FletLlvmPlace *place, const FletLlvmJsonPath *path, FrogletValue *out);

static bool fletllvm_fory_json_number(FletLlvmForyJson *json, const FletLlvmJsonNode *node, const FletLlvmPlan *plan,
    const FletLlvmJsonPath *path, FrogletValue *out) {
    int64_t value;
    double real;
    int scalar = plan->scalar;
    bool any = plan->kind == FLETLLVM_PLAN_ANY;
    if (any || fletllvm_scalar_whole(scalar)) {
        if (fletllvm_fory_json_whole(json->bytes + node->start, node->length, &value)) {
            froglet_move(out, froglet_from_i64(value));
            return any || fletllvm_scalar_fits(scalar, value) ||
                fletllvm_fory_shape(json, path, "%lld does not fit in %s", (long long)value, plan->name);
        }
        if (!any)
            return fletllvm_fory_shape(json, path, "%.*s is not an integer that fits in %s", (int)node->length, (const char *)json->bytes + node->start, plan->name);
    }
    if (!fletllvm_fory_json_real(json, node, &real))
        return false;
    froglet_move(out, froglet_from_f64(scalar == FLETLLVM_SCALAR_FLOAT32 && !any ? (double)(float)real : real));
    return true;
}

static bool fletllvm_fory_json_array(FletLlvmForyJson *json, uint32_t at, const FletLlvmPlace *element, bool set, const FletLlvmJsonPath *path, FrogletValue *out) {
    FletLlvmFory *fory = json->fory;
    const FletLlvmJsonNode *node = &json->nodes[at];
    if (FLETLLVM_JSON_KIND(node) != FLETLLVM_JSON_ARRAY)
        return fletllvm_fory_shape(json, path, "expected an array");
    froglet_move(out, set ? fletllvm_new_map(&fletllvm_tables[FLETLLVM_SET_FORM], fory->status)
        : froglet_list_new(&fletllvm_any_list_def, node->length, fory->status));
    if (!fletllvm_fory_went(fory))
        return false;
    FletLlvmJsonPath inside = { path, NULL, NULL, 0 };
    at++;
    for (; inside.index < (int64_t)node->length; inside.index++) {
        FrogletValue item = froglet_null();
        bool fine = fletllvm_fory_json_read(json, at, element, &inside, &item);
        if (fine && !set) {
            if (!fletllvm_fory_add(fory, froglet_as_list(*out), item))
                return false;
        } else {
            if (fine)
                fletllvm_map_store(froglet_as_map(*out), item, fory->status);
            fine = fine && fletllvm_fory_went(fory);
            froglet_release(&item);
        }
        if (!fine)
            return false;
        at = FLETLLVM_JSON_NEXT(&json->nodes[at]);
    }
    return true;
}

static bool fletllvm_fory_json_variant(FletLlvmForyJson *json, const FletLlvmPlan *plan, FrogletValue name, const FletLlvmJsonPath *path, int32_t *variant) {
    char *text = fletllvm_fory_cstr(json->fory, name);
    if (text == NULL)
        return false;
    const FletLlvmEnumDesc *e = &json->fory->mod->enums[plan->id];
    *variant = 0;
    while (*variant < e->variant_count && strcmp(e->variant_names[*variant], text) != 0)
        ++*variant;
    bool found = *variant < e->variant_count || fletllvm_fory_shape(json, path, "%s has no variant \"%s\"", e->name, text);
    free(text);
    return found;
}

/* A member's name as a key of a map: long.TryParse for an Int, which takes a sign, and U+0000 after the digits. */
static bool fletllvm_fory_json_key(FletLlvmForyJson *json, const FletLlvmPlan *plan, FrogletValue name, const FletLlvmJsonPath *path, FrogletValue *out) {
    int32_t variant;
    if (plan->kind == FLETLLVM_PLAN_STRING || plan->kind == FLETLLVM_PLAN_ANY) {
        froglet_move(out, froglet_retain(name));
        return true;
    }
    if (plan->kind == FLETLLVM_PLAN_ENUM)
        return fletllvm_fory_json_variant(json, plan, name, path, &variant) && fletllvm_fory_new_enum(json->fory, plan, variant, out);
    const FrogletString *text = froglet_as_text(name);
    int64_t length = text->length, value;
    while (length > 0 && froglet_text_unit(text, length - 1) == 0)
        length--;
    const uint8_t *digits = froglet_text_bytes(text);
    int64_t plus = length > 1 && !text->wide && digits[0] == '+' && digits[1] != '-';
    if (!text->wide && fletllvm_fory_json_whole(digits + plus, length - plus, &value)) {
        froglet_move(out, froglet_from_i64(value));
        return true;
    }
    char *shown = fletllvm_fory_cstr(json->fory, name);
    fletllvm_fory_shape(json, path, "the key \"%s\" is not an integer", shown != NULL ? shown : "");
    free(shown);
    return false;
}

static bool fletllvm_fory_json_map(FletLlvmForyJson *json, uint32_t at, const FletLlvmPlan *plan, const FletLlvmJsonPath *path, FrogletValue *out) {
    FletLlvmFory *fory = json->fory;
    const FletLlvmJsonNode *node = &json->nodes[at];
    const FletLlvmPlan *keys = plan->first.plan;
    bool readable = keys->kind == FLETLLVM_PLAN_STRING || keys->kind == FLETLLVM_PLAN_ANY || keys->kind == FLETLLVM_PLAN_ENUM ||
        (keys->kind == FLETLLVM_PLAN_SCALAR && fletllvm_scalar_whole(keys->scalar));
    if (FLETLLVM_JSON_KIND(node) != FLETLLVM_JSON_OBJECT)
        return fletllvm_fory_shape(json, path, "expected an object");
    if (node->length > 0 && !readable)
        return fletllvm_fory_shape(json, path, "JSON object keys cannot be read as %s", keys->name);
    froglet_move(out, fletllvm_new_map(&fletllvm_tables[0], fory->status));
    if (!fletllvm_fory_went(fory))
        return false;
    at++;
    for (uint32_t member = 0; member < node->length; member++) {
        FrogletValue name = froglet_null(), key = froglet_null(), value = froglet_null();
        FletLlvmJsonPath inside = { path, NULL, &name, 0 };
        bool fine = fletllvm_fory_json_string(json, &json->nodes[at], &name) && fletllvm_fory_json_key(json, keys, name, path, &key) &&
            fletllvm_fory_json_read(json, at + 1, &plan->second, &inside, &value);
        if (fine) {
            fletllvm_map_set(froglet_as_map(*out), key, value, fory->status);
            fine = fletllvm_fory_went(fory);
        }
        froglet_release(&name);
        froglet_release(&key);
        froglet_release(&value);
        if (!fine)
            return false;
        at = FLETLLVM_JSON_NEXT(&json->nodes[at + 1]);
    }
    return true;
}

static bool fletllvm_fory_json_record(FletLlvmForyJson *json, uint32_t at, const FletLlvmPlan *plan, const FletLlvmJsonPath *path, FrogletValue *out) {
    FletLlvmFory *fory = json->fory;
    if (FLETLLVM_JSON_KIND(&json->nodes[at]) != FLETLLVM_JSON_OBJECT)
        return fletllvm_fory_shape(json, path, "expected a %s object", plan->name);
    froglet_move(out, froglet_record_new(&fory->mod->records[plan->id].rt_def, fory->status));
    if (!fletllvm_fory_went(fory))
        return false;
    for (int32_t i = 0; i < plan->field_count; i++) {
        const FletLlvmPlanField *field = &plan->fields[i];
        uint32_t found = fletllvm_fory_json_member(json, at, field->name);
        if (fory->wrong != FLETLLVM_FORY_FINE)
            return false;
        FletLlvmJsonPath inside = { path, field->name, NULL, 0 };
        if (found == 0 && !field->place.nullable)
            return fletllvm_fory_shape(json, path, "%s needs the property \"%s\"", plan->name, field->name);
        FrogletValue read = froglet_null();
        if (found != 0 && !fletllvm_fory_place(fletllvm_fory_json_read(json, found, &field->place, &inside, &read), *out, field->index, &read))
            return false;
    }
    return true;
}

/* A variant that can hold something: its name, or an object whose one member it is, with what it holds. */
static bool fletllvm_fory_json_union(FletLlvmForyJson *json, uint32_t at, const FletLlvmPlan *plan, const FletLlvmJsonPath *path, FrogletValue *out) {
    const FletLlvmJsonNode *node = &json->nodes[at], *held = NULL;
    uint32_t kind = FLETLLVM_JSON_KIND(node);
    if (kind == FLETLLVM_JSON_OBJECT && node->length == 1) {
        node = &json->nodes[++at];
        held = &json->nodes[++at];
    } else if (kind != FLETLLVM_JSON_STRING) {
        return fletllvm_fory_shape(json, path, "expected a %s as a variant name or {\"Variant\": payload}", plan->name);
    }
    int32_t variant;
    FrogletValue read = froglet_null();
    bool known = fletllvm_fory_json_string(json, node, &read) && fletllvm_fory_json_variant(json, plan, read, path, &variant);
    froglet_release(&read);
    if (!known)
        return false;
    if (plan->parts == NULL)
        return fletllvm_fory_outside(json->fory);
    const FletLlvmEnumDesc *e = &json->fory->mod->enums[plan->id];
    const char *name = e->variant_names[variant];
    int32_t count = fletllvm_fory_arity(e, variant);
    FletLlvmJsonPath inside = { path, name, NULL, 0 };
    if (count == 0 && held != NULL && FLETLLVM_JSON_KIND(held) != FLETLLVM_JSON_NULL)
        return fletllvm_fory_shape(json, &inside, "%s carries no payload", name);
    if (count > 0 && held == NULL)
        return fletllvm_fory_shape(json, &inside, "%s needs its payload", name);
    if (count > 1 && (FLETLLVM_JSON_KIND(held) != FLETLLVM_JSON_ARRAY || held->length != (uint32_t)count))
        return fletllvm_fory_shape(json, &inside, "%s needs an array of %d values", name, (int)count);
    if (!fletllvm_fory_new_enum(json->fory, plan, variant, out))
        return false;
    FrogletValue part = froglet_null();
    if (count == 1)
        return fletllvm_fory_place(fletllvm_fory_json_read(json, at, &plan->parts[variant][0], &inside, &part), *out, 0, &part);
    at++;
    for (int32_t i = 0; i < count; i++) {
        FletLlvmJsonPath place = { &inside, NULL, NULL, i };
        part = froglet_null();
        if (!fletllvm_fory_place(fletllvm_fory_json_read(json, at, &plan->parts[variant][i], &place, &part), *out, i, &part))
            return false;
        at = FLETLLVM_JSON_NEXT(&json->nodes[at]);
    }
    return true;
}

/* The value of node `at`, of the type its place has. */
static bool fletllvm_fory_json_read(FletLlvmForyJson *json, uint32_t at, const FletLlvmPlace *place, const FletLlvmJsonPath *path, FrogletValue *out) {
    const FletLlvmJsonNode *node = &json->nodes[at];
    const FletLlvmPlan *plan = place->plan;
    uint32_t kind = FLETLLVM_JSON_KIND(node);
    if (kind == FLETLLVM_JSON_NULL)
        return place->nullable || fletllvm_fory_shape(json, path, "null where a %s is required", plan->name);
    bool truth = kind == FLETLLVM_JSON_TRUE || kind == FLETLLVM_JSON_FALSE;
    switch (plan->kind) {
        case FLETLLVM_PLAN_ANY:
            if (kind == FLETLLVM_JSON_NUMBER)
                return fletllvm_fory_json_number(json, node, plan, path, out);
            if (kind == FLETLLVM_JSON_ARRAY)
                return fletllvm_fory_json_array(json, at, &fletllvm_plan_any_list.first, false, path, out);
            if (kind == FLETLLVM_JSON_OBJECT)
                return fletllvm_fory_json_map(json, at, &fletllvm_plan_any_map, path, out);
            if (kind == FLETLLVM_JSON_STRING)
                return fletllvm_fory_json_string(json, node, out);
            froglet_move(out, froglet_from_bool(kind == FLETLLVM_JSON_TRUE));
            return true;
        case FLETLLVM_PLAN_SCALAR:
            if (plan->scalar != FLETLLVM_SCALAR_BOOL)
                return kind == FLETLLVM_JSON_NUMBER ? fletllvm_fory_json_number(json, node, plan, path, out)
                    : fletllvm_fory_shape(json, path, "expected a number for %s", plan->name);
            if (!truth)
                return fletllvm_fory_shape(json, path, "expected true or false");
            froglet_move(out, froglet_from_bool(kind == FLETLLVM_JSON_TRUE));
            return true;
        case FLETLLVM_PLAN_STRING:
            return kind == FLETLLVM_JSON_STRING ? fletllvm_fory_json_string(json, node, out) : fletllvm_fory_shape(json, path, "expected a string");
        case FLETLLVM_PLAN_DURATION:
            return kind == FLETLLVM_JSON_NUMBER
                ? fletllvm_fory_json_number(json, node, &fletllvm_plan_scalars[FLETLLVM_SCALAR_FLOAT64], path, out)
                : fletllvm_fory_shape(json, path, "expected a Duration in seconds");
        case FLETLLVM_PLAN_BINARY:
        case FLETLLVM_PLAN_ARRAY: {
            FletLlvmPlace element = { &fletllvm_plan_scalars[plan->scalar], false };
            return fletllvm_fory_json_array(json, at, &element, false, path, out);
        }
        case FLETLLVM_PLAN_LIST:
        case FLETLLVM_PLAN_SET:
            return fletllvm_fory_json_array(json, at, &plan->first, plan->kind == FLETLLVM_PLAN_SET, path, out);
        case FLETLLVM_PLAN_MAP:
            return fletllvm_fory_json_map(json, at, plan, path, out);
        case FLETLLVM_PLAN_STRUCT:
            return fletllvm_fory_json_record(json, at, plan, path, out);
        case FLETLLVM_PLAN_ENUM: {
            if (kind != FLETLLVM_JSON_STRING)
                return fletllvm_fory_shape(json, path, "expected a %s variant name", plan->name);
            int32_t variant;
            FrogletValue name = froglet_null();
            bool fine = fletllvm_fory_json_string(json, node, &name) && fletllvm_fory_json_variant(json, plan, name, path, &variant) &&
                fletllvm_fory_new_enum(json->fory, plan, variant, out);
            froglet_release(&name);
            return fine;
        }
        case FLETLLVM_PLAN_UNION:
            return fletllvm_fory_json_union(json, at, plan, path, out);
        default:
            return fletllvm_fory_shape(json, path, "%s has no JSON form", plan->name);
    }
}

/* What the reader of std.json found wrong in the bytes, worded as JsonDocument.Parse words it. */
static bool fletllvm_fory_json_unread(FletLlvmFory *fory, const uint8_t *bytes, int64_t length, int error, int64_t at, int64_t shown) {
    const char *said = fletllvm_json_errors[error];
    if (error == FLETLLVM_JSON_ARRAY_DEPTH || error == FLETLLVM_JSON_OBJECT_DEPTH)
        said = error == FLETLLVM_JSON_ARRAY_DEPTH ? "The maximum configured depth of 64 has been exceeded. Cannot read next JSON array."
            : "The maximum configured depth of 64 has been exceeded. Cannot read next JSON object.";
    const char *mark = strchr(said, '%');
    char byte_text[8] = "", *rest = NULL;
    if (error >= FLETLLVM_JSON_NOT_TRUE && error <= FLETLLVM_JSON_NOT_NULL) {
        rest = (char *)malloc((size_t)(length - shown) * 3 + 1);
        if (rest == NULL)
            return fletllvm_fory_no_memory(fory);
        fletllvm_fory_read_utf8(bytes + shown, (size_t)(length - shown), rest);
    } else if (mark != NULL) {
        snprintf(byte_text, sizeof byte_text, bytes[shown] >= 0x20u && bytes[shown] < 0x7Fu ? "%c" : "0x%02X", bytes[shown]);
    }
    int64_t line = 0, start = 0;
    for (int64_t index = 0; index < at; index++) {
        if (bytes[index] == '\n') {
            line++;
            start = index + 1;
        }
    }
    fletllvm_fory_wrong(fory, FLETLLVM_FORY_JSON, "Invalid JSON: %.*s%s%s LineNumber: %lld | BytePositionInLine: %lld.",
        (int)(mark != NULL ? mark - said : 0), said, rest != NULL ? rest : byte_text, mark != NULL ? mark + 1 : said, (long long)line, (long long)(at - start));
    free(rest);
    return false;
}

/* Where the array or the object is that 64 others are around, before `end`; -1 when there is none. */
static int64_t fletllvm_fory_json_too_deep(const uint8_t *bytes, int64_t end) {
    int depth = 0;
    for (int64_t at = 0; at < end; at++) {
        if (bytes[at] == '"') {
            for (at++; at < end && bytes[at] != '"'; at++)
                at += bytes[at] == '\\';
        } else if (bytes[at] == '[' || bytes[at] == '{') {
            if (++depth > 64)
                return at;
        } else if (bytes[at] == ']' || bytes[at] == '}') {
            depth--;
        }
    }
    return -1;
}

static bool fletllvm_fory_json_decode(FletLlvmFory *fory, FrogletValue type, const uint8_t *bytes, int64_t length, FrogletValue *out) {
    FletLlvmPlace place;
    if (!fletllvm_fory_resolve(fory, type, &place))
        return false;
    FletLlvmJsonReader reader;
    reader.text = NULL;
    reader.nodes = reader.at_hand;
    reader.count = 0;
    reader.capacity = FLETLLVM_JSON_NODES_AT_HAND;
    /* So far from the most std.json keeps that none is dropped. */
    reader.values = INT64_MIN / 2;
    reader.out_of_memory = false;
    reader.error = 0;
    bool fine = fletllvm_json_read_units(&reader, bytes, false, length);
    /* That reader goes 256 deep. A text of fewer than 65 values and names is not 65 deep. */
    int64_t deep = reader.count > 64 ? fletllvm_fory_json_too_deep(bytes, fine ? length : reader.at + 1) : -1;
    if (deep >= 0 && (fine || deep <= reader.at)) {
        fine = false;
        reader.error = bytes[deep] == '[' ? FLETLLVM_JSON_ARRAY_DEPTH : FLETLLVM_JSON_OBJECT_DEPTH;
        reader.at = reader.shown = deep;
    }
    if (reader.out_of_memory)
        fine = fletllvm_fory_no_memory(fory);
    else if (!fine)
        fletllvm_fory_json_unread(fory, bytes, length, reader.error, reader.at, reader.shown);
    if (fine) {
        FletLlvmForyJson json = { fory, bytes, reader.nodes };
        fine = fletllvm_fory_json_read(&json, 0, &place, NULL, out);
    }
    if (reader.nodes != reader.at_hand)
        free(reader.nodes);
    return fine;
}

/* ── Raw ─────────────────────────────────────────────────────────────────────────────────────────────────── */

static bool fletllvm_fory_raw_decode(FletLlvmFory *fory, FrogletValue type, const uint8_t *bytes, int64_t length, FrogletValue *out) {
    char *text = fletllvm_fory_cstr(fory, type), *shown = text != NULL ? fletllvm_fory_shown(text, strlen(text)) : NULL;
    bool fine = false;
    if (shown == NULL) {
        fletllvm_fory_no_memory(fory);
    } else if (strcmp(shown, "String") == 0 || strcmp(shown, "String?") == 0) {
        fine = fletllvm_fory_is_utf8(bytes, (size_t)length) ||
            fletllvm_fory_wrong(fory, FLETLLVM_FORY_FORMAT, "Raw codec: the bytes are not valid UTF-8.");
        if (fine)
            froglet_move(out, froglet_text_from_utf8(bytes, (size_t)length, fory->status));
        fine = fine && fletllvm_fory_went(fory);
    } else {
        static const char *const lists[] = { "List<UInt8>", "List<Byte>", "List<Int>", "List", "Any", "Any?" };
        size_t index = 0;
        while (index < 6 && strcmp(shown, lists[index]) != 0)
            index++;
        fine = index < 6 ? fletllvm_fory_byte_list(fory, bytes, (size_t)length, index >= 2, out)
            : fletllvm_fory_wrong(fory, FLETLLVM_FORY_ENCODE, "decode into List<UInt8> or String, not %s.", shown);
    }
    free(text);
    free(shown);
    return fine;
}

/* ── Calls ───────────────────────────────────────────────────────────────────────────────────────────────── */

#define FLETLLVM_FORY_REFUSED "FLET3301"
#define FLETLLVM_FORY_UNREAD "FLET3302"
#define FLETLLVM_FORY_NO_CODEC "FLET3303"

/* Fails with what is wrong, after `before`. */
static void fletllvm_fory_fail(FletLlvmFory *fory, const char *code, const char *before) {
    fletllvm_fail_saying(fory->status, code, "%s%s", before, fory->said.text != NULL ? fory->said.text : "");
}

/* What the virtual machine makes of an exception that a function of the host lets through. */
static void fletllvm_fory_escape(FletLlvmFory *fory, const char *function) {
    fletllvm_fail_saying(fory->status, "FLET3001", "Native function '%s' failed: %s", function, fory->said.text != NULL ? fory->said.text : "");
}

/* Result.Ok or Result.Err of a value, which goes to it. */
static void fletllvm_fory_result(FletLlvmFory *fory, bool ok, FrogletValue held, FrogletValue *out) {
    /* A program that never names a variant of Result has none of its own. */
    static const FrogletRecordDef lone[2] = {
        { "Err", 1, fletllvm_result_payload_check, (uint16_t)(sizeof(FrogletRecordHeader) + sizeof(FrogletValue)), NULL },
        { "Ok", 1, fletllvm_result_payload_check, (uint16_t)(sizeof(FrogletRecordHeader) + sizeof(FrogletValue)), NULL }
    };
    const FrogletRecordDef *definition = &lone[ok];
    int32_t variant = ok ? 0 : 1;
    for (int32_t i = 0; i < fletllvm_result_def_count; i++) {
        if (strcmp(fletllvm_result_defs[i].name, lone[ok].name) == 0) {
            definition = &fletllvm_result_defs[i];
            variant = i;
        }
    }
    FrogletValue made = fletllvm_make_record_with_fields(definition, &held, 1, fory->status);
    froglet_release(&held);
    if (froglet_failed(fory->status))
        return;
    made.kind = FROGLET_ENUM;
    made.variant = (uint16_t)variant;
    froglet_move(out, made);
}

/* Result.Err of an Error, FLET3302: `before`, then what is wrong. */
static void fletllvm_fory_unread(FletLlvmFory *fory, const char *before, FrogletValue *out) {
    FletLlvmText message = { NULL, 0 };
    fletllvm_say(&message, "%s%s", before, fory->said.text != NULL ? fory->said.text : "");
    FrogletErrorObject *texts = (FrogletErrorObject *)calloc(1, sizeof *texts);
    if (message.text == NULL || texts == NULL) {
        free(message.text);
        free(texts);
        fletllvm_fory_no_memory(fory);
        return;
    }
    texts->value = froglet_null();
    texts->code = FLETLLVM_FORY_UNREAD;
    texts->message = texts->owned_message = message.text;
    texts->references = 1;
    froglet_error_value error = { FLETLLVM_FORY_UNREAD, message.text, -1, 0, 0, true, NULL, texts };
    FrogletValue boxed = froglet_error_box(error, fory->status);
    froglet_error_texts_release(texts);
    if (!froglet_failed(fory->status))
        fletllvm_fory_result(fory, false, boxed, out);
}

enum { FLETLLVM_CODEC_JSON, FLETLLVM_CODEC_BINARY, FLETLLVM_CODEC_RAW, FLETLLVM_CODEC_COUNT };

/* Which codec a String names; FLETLLVM_CODEC_COUNT, and a failure, when it is none. */
static int fletllvm_fory_codec(FletLlvmFory *fory, FrogletValue name) {
    static const char *const names[] = { "Json", "Binary", "Raw" };
    char *text = fletllvm_fory_cstr(fory, name);
    int codec = 0;
    while (codec < FLETLLVM_CODEC_COUNT && (text == NULL || strcmp(names[codec], text) != 0))
        codec++;
    if (codec == FLETLLVM_CODEC_COUNT && text != NULL)
        fletllvm_fail_saying(fory->status, FLETLLVM_FORY_NO_CODEC, "Unknown codec \"%s\"; the codecs are \"Json\", \"Binary\", \"Raw\".", text);
    free(text);
    return codec;
}

static void fletllvm_codec_to_bytes(FletLlvmFory *fory, FrogletValue type, int codec, FrogletValue value, FrogletValue *out) {
    FletLlvmForyBytes to;
    fletllvm_fory_bytes_start(&to);
    if (codec == FLETLLVM_CODEC_BINARY) {
        fletllvm_fory_encode(fory, type, value, out);
        if (fory->wrong == FLETLLVM_FORY_ENCODE || fory->wrong == FLETLLVM_FORY_INVALID || fory->wrong == FLETLLVM_FORY_OVERFLOW)
            fletllvm_fory_fail(fory, FLETLLVM_FORY_REFUSED, "Binary codec: ");
    } else if (codec == FLETLLVM_CODEC_JSON) {
        if (fletllvm_fory_json_write(fory, &to, value, 0))
            fletllvm_fory_byte_list(fory, to.bytes, to.length, false, out);
        else if (fory->wrong == FLETLLVM_FORY_JSON)
            fletllvm_fory_fail(fory, FLETLLVM_FORY_REFUSED, "Json codec: ");
    } else if (value.kind == FROGLET_STRING) {
        const FrogletString *text = froglet_as_text(value);
        if (fletllvm_fory_put_text(fory, &to, text, fletllvm_utf8_length(text, 0, text->length, NULL)))
            fletllvm_fory_byte_list(fory, to.bytes, to.length, false, out);
    } else if (value.kind == FROGLET_LIST) {
        const FrogletList *list = froglet_as_list(value);
        uint8_t *at = fletllvm_fory_room(fory, &to, (size_t)list->count);
        if (at != NULL && fletllvm_fory_copy_bytes(fory, list, at))
            fletllvm_fory_byte_list(fory, at, (size_t)list->count, false, out);
        else if (fory->wrong == FLETLLVM_FORY_ENCODE)
            fletllvm_fory_fail(fory, FLETLLVM_FORY_REFUSED, "Raw codec: ");
    } else {
        char *text = fletllvm_fory_cstr(fory, type), *shown = text != NULL ? fletllvm_fory_shown(text, strlen(text)) : NULL;
        fletllvm_fail_saying(fory->status, FLETLLVM_FORY_REFUSED, "Raw codec: only a List<UInt8> or a String has a raw form, not %s.",
            shown != NULL ? shown : "");
        free(text);
        free(shown);
    }
    fletllvm_fory_bytes_end(&to);
}

/* fory.decode, and codec.fromBytes with `codec`: the value read, or what is wrong with the bytes. */
static void fletllvm_fory_from_bytes(FletLlvmFory *fory, FrogletValue type, int codec, bool by_codec, FrogletValue bytes, FrogletValue *out) {
    const char *unread = "Fory XLang data could not be decoded: ";
    if (bytes.kind != FROGLET_LIST) {
        fletllvm_fory_unread(fory, by_codec ? "codec.fromBytes expects a List<UInt8>." : "fory.decode expects a List<UInt8>.", out);
        return;
    }
    FrogletList *list = froglet_as_list(bytes);
    FletLlvmForyBytes copy;
    fletllvm_fory_bytes_start(&copy);
    const uint8_t *data = (const uint8_t *)list->items;
    if (!fletllvm_holds_bytes(list)) {
        uint8_t *at = fletllvm_fory_room(fory, &copy, (size_t)list->count);
        data = at;
        if (at == NULL || !fletllvm_fory_copy_bytes(fory, list, at)) {
            if (fory->wrong == FLETLLVM_FORY_ENCODE)
                fletllvm_fory_unread(fory, by_codec ? "codec.fromBytes: " : "fory.decode: ", out);
            else if (fory->wrong == FLETLLVM_FORY_INVALID && !by_codec)
                fletllvm_fory_unread(fory, unread, out);
            fletllvm_fory_bytes_end(&copy);
            return;
        }
    }
    FrogletValue value = froglet_null();
    bool fine = codec == FLETLLVM_CODEC_JSON ? fletllvm_fory_json_decode(fory, type, data, list->count, &value)
        : codec == FLETLLVM_CODEC_RAW ? fletllvm_fory_raw_decode(fory, type, data, list->count, &value)
        : fletllvm_fory_decode(fory, type, data, list->count, &value);
    fletllvm_fory_bytes_end(&copy);
    if (fine) {
        fletllvm_fory_result(fory, true, value, out);
        return;
    }
    froglet_release(&value);
    if (fory->wrong == FLETLLVM_FORY_ENCODE)
        fletllvm_fory_fail(fory, FLETLLVM_FORY_REFUSED, !by_codec ? "fory.decode: " : codec == FLETLLVM_CODEC_JSON ? "Json codec: "
            : codec == FLETLLVM_CODEC_RAW ? "Raw codec: " : "Binary codec: ");
    else if (fory->wrong == FLETLLVM_FORY_FORMAT || fory->wrong == FLETLLVM_FORY_JSON)
        fletllvm_fory_unread(fory, "", out);
    else if (fory->wrong != FLETLLVM_FORY_STOPPED && codec == FLETLLVM_CODEC_BINARY)
        fletllvm_fory_unread(fory, by_codec ? "" : unread, out);
}

static void fletllvm_fory_call(FletLlvmModule *mod, uint8_t id, const FrogletValue *args, int32_t argc, FrogletValue *out, FrogletStatus *status) {
    static const struct {
        const char *name;
        int32_t count;
    } calls[] = {
        [FLETLLVM_N_std_fory_decode - FLETLLVM_N_std_fory_decode] = { "std.fory.decode", 2 },
        [FLETLLVM_N_std_fory_encode - FLETLLVM_N_std_fory_decode] = { "std.fory.encode", 2 },
        [FLETLLVM_N_std_fory_headerStyle - FLETLLVM_N_std_fory_decode] = { "std.fory.headerStyle", 1 },
        [FLETLLVM_N_std_fory_register - FLETLLVM_N_std_fory_decode] = { "std.fory.register", 3 },
        [FLETLLVM_N_std_fory_registerId - FLETLLVM_N_std_fory_decode] = { "std.fory.registerId", 2 },
        [FLETLLVM_N_std_fory_schemaHash - FLETLLVM_N_std_fory_decode] = { "std.fory.schemaHash", 1 },
        [FLETLLVM_N_std_codec_contentType - FLETLLVM_N_std_fory_decode] = { "std.codec.contentType", 1 },
        [FLETLLVM_N_std_codec_fromBytes - FLETLLVM_N_std_fory_decode] = { "std.codec.fromBytes", 3 },
        [FLETLLVM_N_std_codec_toBytes - FLETLLVM_N_std_fory_decode] = { "std.codec.toBytes", 3 }
    };
    const char *name = calls[id - FLETLLVM_N_std_fory_decode].name;
    if (argc != calls[id - FLETLLVM_N_std_fory_decode].count) {
        fletllvm_fail_saying(status, "FLET3001", "Native function '%s' was given %d arguments.", name, (int)argc);
        return;
    }
    FletLlvmFory call = { mod, status, FLETLLVM_FORY_FINE, { NULL, 0 } }, *fory = &call;
    /* Every argument the reference reads as a String or an Int first, in its order. */
    bool by_codec = id == FLETLLVM_N_std_codec_fromBytes || id == FLETLLVM_N_std_codec_toBytes, taken = true;
    int32_t strings = by_codec ? 2 : id == FLETLLVM_N_std_fory_register ? 3 : 1;
    for (int32_t i = 0; taken && i < strings; i++)
        taken = args[i].kind == FROGLET_STRING || fletllvm_fory_expected(fory, "String", &args[i]);
    if (taken && id == FLETLLVM_N_std_fory_registerId && args[1].kind != FROGLET_INTEGER)
        taken = fletllvm_fory_expected(fory, "Integer", &args[1]);
    int codec = taken && (by_codec || id == FLETLLVM_N_std_codec_contentType) ? fletllvm_fory_codec(fory, args[by_codec]) : FLETLLVM_CODEC_BINARY;
    FrogletValue result = froglet_null();
    const char *refused = NULL;
    if (taken && !froglet_failed(status)) {
        switch (id) {
            case FLETLLVM_N_std_fory_encode:
                fletllvm_fory_encode(fory, args[0], args[1], &result);
                refused = "fory.encode: ";
                if (fory->wrong == FLETLLVM_FORY_INVALID || fory->wrong == FLETLLVM_FORY_OVERFLOW)
                    fory->wrong = FLETLLVM_FORY_ENCODE;
                break;
            case FLETLLVM_N_std_fory_decode:
                fletllvm_fory_from_bytes(fory, args[0], FLETLLVM_CODEC_BINARY, false, args[1], &result);
                break;
            case FLETLLVM_N_std_fory_schemaHash:
                fletllvm_fory_schema_hash(fory, args[0], &result);
                refused = "fory.schemaHash: ";
                break;
            case FLETLLVM_N_std_fory_register:
                fletllvm_fory_register(fory, args[0], args[1], args[2]);
                refused = "fory.register: ";
                break;
            case FLETLLVM_N_std_fory_registerId:
                fletllvm_fory_register_id(fory, args[0], froglet_as_i64(args[1]));
                refused = "fory.registerId: ";
                break;
            case FLETLLVM_N_std_fory_headerStyle: {
                char *style = fletllvm_fory_cstr(fory, args[0]);
                if (style != NULL && (strcmp(style, "spec") == 0 || strcmp(style, "guide") == 0))
                    __atomic_store_n(&fletllvm_fory_known.guide, style[0] == 'g', __ATOMIC_RELAXED);
                else if (style != NULL)
                    fletllvm_fail_saying(status, FLETLLVM_FORY_REFUSED, "fory.headerStyle expects \"spec\" or \"guide\", not \"%s\".", style);
                free(style);
                break;
            }
            case FLETLLVM_N_std_codec_contentType:
                froglet_move(&result, froglet_text_from_cstr(codec == FLETLLVM_CODEC_JSON ? "application/json"
                    : codec == FLETLLVM_CODEC_BINARY ? "application/vnd.apache.fory.xlang" : "application/octet-stream", status));
                break;
            case FLETLLVM_N_std_codec_fromBytes:
                fletllvm_fory_from_bytes(fory, args[0], codec, true, args[2], &result);
                break;
            default:
                fletllvm_codec_to_bytes(fory, args[0], codec, args[2], &result);
                break;
        }
    }
    if (refused != NULL && fory->wrong == FLETLLVM_FORY_ENCODE && !froglet_failed(status))
        fletllvm_fory_fail(fory, FLETLLVM_FORY_REFUSED, refused);
    else if (fory->wrong != FLETLLVM_FORY_FINE && result.kind == FROGLET_NULL && !froglet_failed(status))
        fletllvm_fory_escape(fory, name);
    free(fory->said.text);
    if (froglet_failed(status))
        froglet_release(&result);
    else
        froglet_move(out, result);
}
