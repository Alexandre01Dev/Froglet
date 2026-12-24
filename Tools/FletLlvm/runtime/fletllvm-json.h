/* std.json for the standalone LLVM toolchain: Froglet/StandardLibrary/Dom/StandardJsonModule.cs is what it does, and
 * System.Text.Json's reader, which that module reads with, is what it accepts and what its messages say.
 *
 * A Json is an object of the runtime's own class: a place in a document, which it holds. A document is the text it was
 * read from, kept as it is, and one node for each value and each name in it. A name, a String or a number is read out
 * of the text when the program asks for it. All of it is counted, so a document goes with the last Json that names a
 * place in it. */

#define FLETLLVM_JSON_MAX_BYTES (32 * 1024 * 1024)
#define FLETLLVM_JSON_MAX_DEPTH 256
#define FLETLLVM_JSON_MAX_VALUES 1000000

#define FLETLLVM_JSON_PARSE_ERROR "FLET3303"
#define FLETLLVM_JSON_CALL_ERROR "FLET3001"

enum {
    FLETLLVM_JSON_NULL = 0,
    FLETLLVM_JSON_FALSE,
    FLETLLVM_JSON_TRUE,
    FLETLLVM_JSON_NUMBER,
    FLETLLVM_JSON_STRING,
    FLETLLVM_JSON_ARRAY,
    FLETLLVM_JSON_OBJECT
};

/* A value, or an object's name (a String right before its value), in the order of the text. */
typedef struct FletLlvmJsonNode {
    /* The first unit of a String, after its quote, or of a number. An object: one more than how many different names it
     * has, once that is known, else 0. */
    uint32_t start;
    /* How many units, elements or members. */
    uint32_t length;
    /* The kind; 8 for a String written with escapes; from bit 4, the node after this value and all it holds. */
    uint32_t tag;
} FletLlvmJsonNode;

#define FLETLLVM_JSON_KIND(NODE) ((NODE)->tag & 7u)
#define FLETLLVM_JSON_ESCAPED 8u
#define FLETLLVM_JSON_NEXT(NODE) ((NODE)->tag >> 4)

typedef struct FletLlvmJsonDocument {
    FrogletObject header;
    FrogletValue text;
    /* A String whose bytes are the nodes: a counted block. */
    FrogletValue nodes;
} FletLlvmJsonDocument;

typedef struct FletLlvmJson {
    FrogletObject header;
    FrogletValue document;
    /* What the virtual machine shows of it, <Json #1>: the values made before it, and one. */
    int64_t identity;
    uint32_t node;
} FletLlvmJson;

static FROGLET_RT_TLS int64_t fletllvm_json_made = 0;

static FrogletValue fletllvm_json_display(FrogletValue self, FrogletStatus *status) {
    char shown[48];
    snprintf(shown, sizeof shown, "<Json #%lld>", (long long)((FletLlvmJson *)self.payload.reference)->identity);
    return froglet_text_from_cstr(shown, status);
}

static const uint16_t fletllvm_json_document_references[2] = {
    (uint16_t)offsetof(FletLlvmJsonDocument, text), (uint16_t)offsetof(FletLlvmJsonDocument, nodes)
};
static const uint16_t fletllvm_json_references[1] = { (uint16_t)offsetof(FletLlvmJson, document) };

static const FrogletClassDef fletllvm_json_document_class = {
    "JsonDocument", (uint16_t)sizeof(FletLlvmJsonDocument), 2, false, fletllvm_json_document_references,
    NULL, NULL, NULL, 0, 0, NULL, NULL, 0, FROGLET_CLASS_OF_HOST, FROGLET_NUMBERED(JSON_DOCUMENT)
};
static const FrogletClassDef fletllvm_json_class = {
    "Json", (uint16_t)sizeof(FletLlvmJson), 1, false, fletllvm_json_references,
    NULL, NULL, fletllvm_json_display, 0, 0, NULL, NULL, 0, FROGLET_CLASS_OF_HOST, FROGLET_NUMBERED(JSON)
};

static inline bool fletllvm_is_json(const FrogletValue *value) {
    return value->kind == FROGLET_OBJECT && froglet_class_of(froglet_as_object(*value)) == &fletllvm_json_class;
}

/* What answers a member of a Json by its name, once there is one: a program that reads no JSON does not hold it. (Not static:
 * clang would call the one function a static pointer is ever given, and hold it.) */
typedef void (*FletLlvmJsonMembers)(FrogletValue receiver, const char *name, const FrogletValue *args, int32_t count, FrogletValue *out,
    FrogletStatus *status);
FletLlvmJsonMembers fletllvm_json_members = NULL;
static void fletllvm_json_member(FrogletValue receiver, const char *name, const FrogletValue *args, int32_t count,
    FrogletValue *out, FrogletStatus *status);

/* ── Failures ────────────────────────────────────────────────────────────────────────────────────────────── */

/* The call being answered, for its failures: `member` of a Json, or a function of the module when `on_json` is false.
 * `by_name` when the receiver was an Any, which the virtual machine words another way. */
typedef struct FletLlvmJsonCall {
    const char *member;
    bool on_json;
    bool by_name;
} FletLlvmJsonCall;

/* What the virtual machine makes of an exception of the host's function: FLET3001, naming it. */
static void fletllvm_json_fail(const FletLlvmJsonCall *call, const char *what, FrogletStatus *status) {
    char message[320];
    snprintf(message, sizeof message, "Native %s 'std.json.%s%s' failed: %s", call->by_name ? "member" : "function",
        call->by_name ? "Json." : call->on_json ? "$Json." : "", call->member, what);
    fletllvm_fail_with(status, FLETLLVM_JSON_CALL_ERROR, fletllvm_copied(message));
}

/* The kind of `value` as the virtual machine counts them (FletValueKind). */
static const char *fletllvm_json_kind_of(const FrogletValue *value) {
    switch (value->kind) {
        case FROGLET_NULL: return "Null";
        case FROGLET_BOOL: return "Bool";
        case FROGLET_INTEGER: return "Integer";
        case FROGLET_FLOAT: return "Float";
        case FROGLET_STRING: return "String";
        case FROGLET_LENGTH: return "Length";
        case FROGLET_LENGTH_UNIT: return "LengthUnit";
        case FROGLET_LIST: return "List";
        case FROGLET_MAP: return "Map";
        case FROGLET_SET: return "Set";
        case FROGLET_RECORD: return "Record";
        case FROGLET_ENUM: return "Enum";
        case FROGLET_FUNCTION: return "Function";
        case FROGLET_ERROR: return "Error";
        case FROGLET_OBJECT: {
            const FrogletClassDef *klass = froglet_class_of(froglet_as_object(*value));
#ifdef FROGLET_RT_WORKERS
            if (klass == &froglet_worker_class || klass == &froglet_channel_class || klass == &froglet_worker_step_class)
                return "Shared";
#endif
            return klass->order == FROGLET_CLASS_OF_HOST ? "NativeObject" : klass == &froglet_future_class ? "Future" : "Object";
        }
        default: {
            const char *collection = fletllvm_collection_name(value->kind);
            return collection != NULL ? collection : "Object";
        }
    }
}

static bool fletllvm_json_takes(const FletLlvmJsonCall *call, const FrogletValue *value, uint8_t kind, const char *expected,
    FrogletStatus *status) {
    if (value->kind == kind)
        return true;
    char what[80];
    snprintf(what, sizeof what, "Expected %s, found %s.", expected, fletllvm_json_kind_of(value));
    fletllvm_json_fail(call, what, status);
    return false;
}

/* What is wrong with a text, as the reader says it; '%' stands for the character or the rest of the text it shows. */
enum {
    FLETLLVM_JSON_NO_TOKEN = 1,
    FLETLLVM_JSON_LEFT_OPEN,
    FLETLLVM_JSON_ARRAY_DEPTH,
    FLETLLVM_JSON_OBJECT_DEPTH,
    FLETLLVM_JSON_NOT_OPEN,
    FLETLLVM_JSON_COMMA_IN_ARRAY,
    FLETLLVM_JSON_COMMA_IN_OBJECT,
    FLETLLVM_JSON_NOTHING_AFTER_COMMA,
    FLETLLVM_JSON_AFTER_ROOT,
    FLETLLVM_JSON_AFTER_VALUE,
    FLETLLVM_JSON_VALUE_START,
    FLETLLVM_JSON_NAME_START,
    FLETLLVM_JSON_NO_COLON,
    FLETLLVM_JSON_NAME_ALONE,
    FLETLLVM_JSON_NOT_TRUE,
    FLETLLVM_JSON_NOT_FALSE,
    FLETLLVM_JSON_NOT_NULL,
    FLETLLVM_JSON_STRING_OPEN,
    FLETLLVM_JSON_STRING_UNIT,
    FLETLLVM_JSON_STRING_ESCAPE,
    FLETLLVM_JSON_STRING_HEX,
    FLETLLVM_JSON_NO_DIGIT,
    FLETLLVM_JSON_SIGN_DIGIT,
    FLETLLVM_JSON_POINT_DIGIT,
    FLETLLVM_JSON_NUMBER_END,
    FLETLLVM_JSON_NUMBER_EXPONENT,
    FLETLLVM_JSON_LEADING_ZERO
};

static const char *const fletllvm_json_errors[] = {
    [FLETLLVM_JSON_NO_TOKEN] = "The input does not contain any JSON tokens. Expected the input to start with a valid JSON token, when isFinalBlock is true.",
    [FLETLLVM_JSON_LEFT_OPEN] = "Expected depth to be zero at the end of the JSON payload. There is an open JSON object or array that should be closed.",
    [FLETLLVM_JSON_ARRAY_DEPTH] = "The maximum configured depth of 256 has been exceeded. Cannot read next JSON array.",
    [FLETLLVM_JSON_OBJECT_DEPTH] = "The maximum configured depth of 256 has been exceeded. Cannot read next JSON object.",
    [FLETLLVM_JSON_NOT_OPEN] = "'%' is invalid without a matching open.",
    [FLETLLVM_JSON_COMMA_IN_ARRAY] = "The JSON array contains a trailing comma at the end which is not supported in this mode. Change the reader options.",
    [FLETLLVM_JSON_COMMA_IN_OBJECT] = "The JSON object contains a trailing comma at the end which is not supported in this mode. Change the reader options.",
    [FLETLLVM_JSON_NOTHING_AFTER_COMMA] = "Expected start of a property name or value, but instead reached end of data.",
    [FLETLLVM_JSON_AFTER_ROOT] = "'%' is invalid after a single JSON value. Expected end of data.",
    [FLETLLVM_JSON_AFTER_VALUE] = "'%' is invalid after a value. Expected either ',', '}', or ']'.",
    [FLETLLVM_JSON_VALUE_START] = "'%' is an invalid start of a value.",
    [FLETLLVM_JSON_NAME_START] = "'%' is an invalid start of a property name. Expected a '\"'.",
    [FLETLLVM_JSON_NO_COLON] = "'%' is invalid after a property name. Expected a ':'.",
    [FLETLLVM_JSON_NAME_ALONE] = "Expected a value, but instead reached end of data.",
    [FLETLLVM_JSON_NOT_TRUE] = "'%' is an invalid JSON literal. Expected the literal 'true'.",
    [FLETLLVM_JSON_NOT_FALSE] = "'%' is an invalid JSON literal. Expected the literal 'false'.",
    [FLETLLVM_JSON_NOT_NULL] = "'%' is an invalid JSON literal. Expected the literal 'null'.",
    [FLETLLVM_JSON_STRING_OPEN] = "Expected end of string, but instead reached end of data.",
    [FLETLLVM_JSON_STRING_UNIT] = "'%' is invalid within a JSON string. The string should be correctly escaped.",
    [FLETLLVM_JSON_STRING_ESCAPE] = "'%' is an invalid escapable character within a JSON string. The string should be correctly escaped.",
    [FLETLLVM_JSON_STRING_HEX] = "'%' is not a hex digit following '\\u' within a JSON string. The string should be correctly escaped.",
    [FLETLLVM_JSON_NO_DIGIT] = "Expected a digit ('0'-'9'), but instead reached end of data.",
    [FLETLLVM_JSON_SIGN_DIGIT] = "'%' is invalid within a number, immediately after a sign character ('+' or '-'). Expected a digit ('0'-'9').",
    [FLETLLVM_JSON_POINT_DIGIT] = "'%' is invalid within a number, immediately after a decimal point ('.'). Expected a digit ('0'-'9').",
    [FLETLLVM_JSON_NUMBER_END] = "'%' is an invalid end of a number. Expected a delimiter.",
    [FLETLLVM_JSON_NUMBER_EXPONENT] = "'%' is an invalid end of a number. Expected 'E' or 'e'.",
    [FLETLLVM_JSON_LEADING_ZERO] = "Invalid leading zero before '%'."
};

/* ── Reading a text ──────────────────────────────────────────────────────────────────────────────────────── */

#define FLETLLVM_JSON_NODES_AT_HAND 96

typedef struct FletLlvmJsonReader {
    const FrogletString *text;
    FletLlvmJsonNode *nodes;
    uint32_t count;
    uint32_t capacity;
    int64_t values;
    bool out_of_memory;
    /* What is wrong, where, and the first unit it shows (all of them to the end, for a literal). */
    int error;
    int64_t at;
    int64_t shown;
    FletLlvmJsonNode at_hand[FLETLLVM_JSON_NODES_AT_HAND];
} FletLlvmJsonReader;

/* A new node's number. Past the most values a document holds, the text is still read to its end, since what is wrong
 * in it is said first, but nothing more is kept of it: the root's number. */
static uint32_t fletllvm_json_node(FletLlvmJsonReader *reader, uint32_t kind, int64_t start, int64_t length) {
    if (reader->values > FLETLLVM_JSON_MAX_VALUES || reader->out_of_memory)
        return 0;
    if (reader->count == reader->capacity) {
        uint32_t capacity = reader->capacity * 2;
        FletLlvmJsonNode *grown = (FletLlvmJsonNode *)realloc(
            reader->nodes == reader->at_hand ? NULL : reader->nodes, capacity * sizeof *grown);
        if (grown == NULL) {
            reader->out_of_memory = true;
            return 0;
        }
        if (reader->nodes == reader->at_hand)
            memcpy(grown, reader->at_hand, sizeof reader->at_hand);
        reader->nodes = grown;
        reader->capacity = capacity;
    }
    uint32_t made = reader->count++;
    reader->nodes[made] = (FletLlvmJsonNode){ (uint32_t)start, (uint32_t)length, (reader->count << 4) | kind };
    return made;
}

static bool fletllvm_json_wrong(FletLlvmJsonReader *reader, int error, int64_t at, int64_t shown) {
    reader->error = error;
    reader->at = at;
    reader->shown = shown;
    return false;
}

#define FLETLLVM_JSON_INLINE static inline __attribute__((always_inline))
#define FLETLLVM_JSON_UNIT(AT) ((uint32_t)(wide ? ((const uint16_t *)units)[AT] : ((const uint8_t *)units)[AT]))
#define FLETLLVM_JSON_WRONG(ERROR, AT) return fletllvm_json_wrong(reader, ERROR, AT, AT)

static inline bool fletllvm_json_digit(uint32_t unit) { return unit - '0' <= 9u; }
static inline bool fletllvm_json_space(uint32_t unit) { return unit == ' ' || unit == '\n' || unit == '\r' || unit == '\t'; }

static inline int fletllvm_json_hex(uint32_t unit) {
    if (unit - '0' <= 9u)
        return (int)(unit - '0');
    uint32_t lower = unit | 0x20u;
    return lower >= 'a' && lower <= 'f' ? (int)(lower - 'a' + 10) : -1;
}

/* What ends a number in place: ConsumeZero's and ConsumeIntegerDigits's delimiters. */
static inline bool fletllvm_json_ends_number(uint32_t unit) {
    return unit == ',' || unit == '}' || unit == ']' || unit == '/' || fletllvm_json_space(unit);
}

/* A String from its quote at *place, which is left after the closing one. */
FLETLLVM_JSON_INLINE bool fletllvm_json_read_string(FletLlvmJsonReader *reader, const void *units, bool wide,
    int64_t length, int64_t *place) {
    int64_t at = *place + 1, start = at;
    uint32_t escaped = 0;
    for (;;) {
        if (at >= length)
            FLETLLVM_JSON_WRONG(FLETLLVM_JSON_STRING_OPEN, length);
        uint32_t unit = FLETLLVM_JSON_UNIT(at);
        if (unit == '"')
            break;
        if (unit < ' ')
            FLETLLVM_JSON_WRONG(FLETLLVM_JSON_STRING_UNIT, at);
        at++;
        if (unit != '\\')
            continue;
        escaped = FLETLLVM_JSON_ESCAPED;
        if (at >= length)
            FLETLLVM_JSON_WRONG(FLETLLVM_JSON_STRING_OPEN, length);
        unit = FLETLLVM_JSON_UNIT(at);
        if (unit != '"' && unit != '\\' && unit != '/' && unit != 'n' && unit != 'r' && unit != 't' && unit != 'u' &&
            unit != 'b' && unit != 'f')
            FLETLLVM_JSON_WRONG(FLETLLVM_JSON_STRING_ESCAPE, at);
        at++;
        for (int digit = 0; unit == 'u' && digit < 4; digit++, at++) {
            if (at >= length)
                FLETLLVM_JSON_WRONG(FLETLLVM_JSON_STRING_OPEN, length);
            if (fletllvm_json_hex(FLETLLVM_JSON_UNIT(at)) < 0)
                FLETLLVM_JSON_WRONG(FLETLLVM_JSON_STRING_HEX, at);
        }
    }
    fletllvm_json_node(reader, FLETLLVM_JSON_STRING | escaped, start, at - start);
    *place = at + 1;
    return true;
}

/* A number from its first unit at *place, which is left after its last. */
FLETLLVM_JSON_INLINE bool fletllvm_json_read_number(FletLlvmJsonReader *reader, const void *units, bool wide,
    int64_t length, int64_t *place) {
    int64_t at = *place, start = at;
    if (FLETLLVM_JSON_UNIT(at) == '-') {
        at++;
        if (at >= length)
            FLETLLVM_JSON_WRONG(FLETLLVM_JSON_NO_DIGIT, at);
        if (!fletllvm_json_digit(FLETLLVM_JSON_UNIT(at)))
            FLETLLVM_JSON_WRONG(FLETLLVM_JSON_SIGN_DIGIT, at);
    }
    bool zero = FLETLLVM_JSON_UNIT(at) == '0';
    at++;
    while (!zero && at < length && fletllvm_json_digit(FLETLLVM_JSON_UNIT(at)))
        at++;
    if (at >= length || fletllvm_json_ends_number(FLETLLVM_JSON_UNIT(at)))
        goto done;
    uint32_t unit = FLETLLVM_JSON_UNIT(at);
    if (unit != '.' && unit != 'e' && unit != 'E')
        FLETLLVM_JSON_WRONG(zero && fletllvm_json_digit(unit) ? FLETLLVM_JSON_LEADING_ZERO : FLETLLVM_JSON_NUMBER_END, at);
    if (unit == '.') {
        at++;
        if (at >= length)
            FLETLLVM_JSON_WRONG(FLETLLVM_JSON_NO_DIGIT, at);
        if (!fletllvm_json_digit(FLETLLVM_JSON_UNIT(at)))
            FLETLLVM_JSON_WRONG(FLETLLVM_JSON_POINT_DIGIT, at);
        while (at < length && fletllvm_json_digit(FLETLLVM_JSON_UNIT(at)))
            at++;
        if (at >= length || fletllvm_json_ends_number(FLETLLVM_JSON_UNIT(at)))
            goto done;
        unit = FLETLLVM_JSON_UNIT(at);
        if (unit != 'e' && unit != 'E')
            FLETLLVM_JSON_WRONG(FLETLLVM_JSON_NUMBER_EXPONENT, at);
    }
    at++;
    if (at < length && (FLETLLVM_JSON_UNIT(at) == '+' || FLETLLVM_JSON_UNIT(at) == '-'))
        at++;
    if (at >= length)
        FLETLLVM_JSON_WRONG(FLETLLVM_JSON_NO_DIGIT, at);
    if (!fletllvm_json_digit(FLETLLVM_JSON_UNIT(at)))
        FLETLLVM_JSON_WRONG(FLETLLVM_JSON_SIGN_DIGIT, at);
    while (at < length && fletllvm_json_digit(FLETLLVM_JSON_UNIT(at)))
        at++;
    if (at < length && !fletllvm_json_ends_number(FLETLLVM_JSON_UNIT(at)))
        FLETLLVM_JSON_WRONG(FLETLLVM_JSON_NUMBER_END, at);
done:
    fletllvm_json_node(reader, FLETLLVM_JSON_NUMBER, start, at - start);
    *place = at;
    return true;
}

FLETLLVM_JSON_INLINE bool fletllvm_json_read_literal(FletLlvmJsonReader *reader, const void *units, bool wide,
    int64_t length, int64_t *place, const char *literal, uint32_t kind, int error) {
    int64_t start = *place;
    for (int64_t index = 1; literal[index] != '\0'; index++) {
        if (start + index >= length || FLETLLVM_JSON_UNIT(start + index) != (uint32_t)literal[index])
            return fletllvm_json_wrong(reader, error, start + index, start);
        *place = start + index + 1;
    }
    fletllvm_json_node(reader, kind, start, *place - start);
    return true;
}

/* The nodes of the whole text, or false with what is wrong in it. */
FLETLLVM_JSON_INLINE bool fletllvm_json_read_units(FletLlvmJsonReader *reader, const void *units, bool wide, int64_t length) {
    /* The arrays and objects around `at`: twice the node, and one for an object. */
    uint32_t open[FLETLLVM_JSON_MAX_DEPTH];
    int32_t depth = 0;
    bool in_object = false;
    int64_t at = 0;
#define FLETLLVM_JSON_SKIP() while (at < length && fletllvm_json_space(FLETLLVM_JSON_UNIT(at))) at++
    FLETLLVM_JSON_SKIP();
    if (at >= length)
        FLETLLVM_JSON_WRONG(FLETLLVM_JSON_NO_TOKEN, at);

value:
    reader->values++;
    if (depth > 0 && !in_object)
        reader->nodes[open[depth - 1] >> 1].length++;
    uint32_t unit = FLETLLVM_JSON_UNIT(at);
    switch (unit) {
        case '"':
            if (!fletllvm_json_read_string(reader, units, wide, length, &at))
                return false;
            break;
        case '{':
        case '[':
            if (depth >= FLETLLVM_JSON_MAX_DEPTH)
                FLETLLVM_JSON_WRONG(unit == '{' ? FLETLLVM_JSON_OBJECT_DEPTH : FLETLLVM_JSON_ARRAY_DEPTH, at);
            in_object = unit == '{';
            open[depth++] = fletllvm_json_node(reader, in_object ? FLETLLVM_JSON_OBJECT : FLETLLVM_JSON_ARRAY, 0, 0) << 1 | in_object;
            at++;
            FLETLLVM_JSON_SKIP();
            if (at >= length)
                FLETLLVM_JSON_WRONG(FLETLLVM_JSON_LEFT_OPEN, at);
            unit = FLETLLVM_JSON_UNIT(at);
            if (unit == '/')
                FLETLLVM_JSON_WRONG(FLETLLVM_JSON_AFTER_VALUE, at);
            if (unit == (in_object ? '}' : ']'))
                goto close;
            if (!in_object)
                goto value;
            if (unit != '"')
                FLETLLVM_JSON_WRONG(FLETLLVM_JSON_NAME_START, at);
            goto name;
        case 't':
            if (!fletllvm_json_read_literal(reader, units, wide, length, &at, "true", FLETLLVM_JSON_TRUE, FLETLLVM_JSON_NOT_TRUE))
                return false;
            break;
        case 'f':
            if (!fletllvm_json_read_literal(reader, units, wide, length, &at, "false", FLETLLVM_JSON_FALSE, FLETLLVM_JSON_NOT_FALSE))
                return false;
            break;
        case 'n':
            if (!fletllvm_json_read_literal(reader, units, wide, length, &at, "null", FLETLLVM_JSON_NULL, FLETLLVM_JSON_NOT_NULL))
                return false;
            break;
        default:
            if (unit != '-' && !fletllvm_json_digit(unit))
                FLETLLVM_JSON_WRONG(FLETLLVM_JSON_VALUE_START, at);
            if (!fletllvm_json_read_number(reader, units, wide, length, &at))
                return false;
            if (at >= length && depth > 0)
                return fletllvm_json_wrong(reader, FLETLLVM_JSON_NUMBER_END, at, at - 1);
            break;
    }

after:
    FLETLLVM_JSON_SKIP();
    if (depth == 0) {
        if (at < length)
            FLETLLVM_JSON_WRONG(FLETLLVM_JSON_AFTER_ROOT, at);
        return true;
    }
    if (at >= length)
        FLETLLVM_JSON_WRONG(FLETLLVM_JSON_LEFT_OPEN, at);
    unit = FLETLLVM_JSON_UNIT(at);
    if (unit == ',') {
        at++;
        if (at >= length)
            FLETLLVM_JSON_WRONG(FLETLLVM_JSON_NOTHING_AFTER_COMMA, at - 1);
        FLETLLVM_JSON_SKIP();
        if (at >= length)
            FLETLLVM_JSON_WRONG(FLETLLVM_JSON_NOTHING_AFTER_COMMA, at);
        unit = FLETLLVM_JSON_UNIT(at);
        if (unit == (in_object ? '}' : ']'))
            FLETLLVM_JSON_WRONG(in_object ? FLETLLVM_JSON_COMMA_IN_OBJECT : FLETLLVM_JSON_COMMA_IN_ARRAY, at);
        if (!in_object)
            goto value;
        if (unit != '"')
            FLETLLVM_JSON_WRONG(FLETLLVM_JSON_NAME_START, at);
        goto name;
    }
    if (unit != '}' && unit != ']')
        FLETLLVM_JSON_WRONG(FLETLLVM_JSON_AFTER_VALUE, at);
    if ((unit == '}') != in_object)
        FLETLLVM_JSON_WRONG(FLETLLVM_JSON_NOT_OPEN, at);

close:
    at++;
    depth--;
    reader->nodes[open[depth] >> 1].tag = (reader->count << 4) | (in_object ? FLETLLVM_JSON_OBJECT : FLETLLVM_JSON_ARRAY);
    in_object = depth > 0 && (open[depth - 1] & 1u) != 0;
    goto after;

name:
    reader->nodes[open[depth - 1] >> 1].length++;
    if (!fletllvm_json_read_string(reader, units, wide, length, &at))
        return false;
    FLETLLVM_JSON_SKIP();
    if (at >= length)
        FLETLLVM_JSON_WRONG(FLETLLVM_JSON_NAME_ALONE, at);
    if (FLETLLVM_JSON_UNIT(at) != ':')
        FLETLLVM_JSON_WRONG(FLETLLVM_JSON_NO_COLON, at);
    at++;
    FLETLLVM_JSON_SKIP();
    if (at >= length)
        FLETLLVM_JSON_WRONG(FLETLLVM_JSON_LEFT_OPEN, at);
    if (FLETLLVM_JSON_UNIT(at) == '/')
        FLETLLVM_JSON_WRONG(FLETLLVM_JSON_AFTER_VALUE, at);
    goto value;
#undef FLETLLVM_JSON_SKIP
}

/* Where a unit is, for a message: its line, and its UTF-8 bytes from the start of it, both from 0. A text that got this
 * far has line feeds between its tokens only. */
static void fletllvm_json_place(const FrogletString *text, int64_t at, int64_t *line, int64_t *byte) {
    int64_t start = 0;
    *line = 0;
    for (int64_t index = 0; index < at; index++) {
        if (froglet_text_unit(text, index) == '\n') {
            ++*line;
            start = index + 1;
        }
    }
    *byte = fletllvm_utf8_length(text, start, at, NULL);
}

/* Fails with what the reader found: FLET3303, "Not JSON: ", its message and where. */
static void fletllvm_json_fail_reading(const FletLlvmJsonReader *reader, FrogletStatus *status) {
    const FrogletString *text = reader->text;
    const char *said = fletllvm_json_errors[reader->error];
    const char *mark = strchr(said, '%');
    char unit_text[8] = "";
    char *rest = NULL;
    if (reader->error >= FLETLLVM_JSON_NOT_TRUE && reader->error <= FLETLLVM_JSON_NOT_NULL) {
        FrogletValue shown = froglet_text_range(text, reader->shown, text->length - reader->shown, NULL, status);
        if (froglet_failed(status))
            return;
        rest = froglet_text_to_cstr(froglet_as_text(shown));
        froglet_release(&shown);
    } else if (mark != NULL) {
        /* The first byte of the character's UTF-8. */
        uint32_t unit = froglet_text_unit(text, reader->shown);
        uint32_t byte = unit < 0x80u ? unit : unit < 0x800u ? 0xC0u | unit >> 6 :
            fletllvm_is_high(unit) ? 0xF0u | (unit - 0xD800u + 0x40u) >> 8 : 0xE0u | unit >> 12;
        snprintf(unit_text, sizeof unit_text, byte >= 0x20u && byte < 0x7Fu ? "%c" : "0x%02X", (unsigned)byte);
    }
    const char *shown = rest != NULL ? rest : unit_text;
    int64_t line, byte;
    fletllvm_json_place(text, reader->at, &line, &byte);
    size_t size = strlen(said) + strlen(shown) + 96;
    char *message = (char *)malloc(size);
    if (message != NULL)
        snprintf(message, size, "Not JSON: %.*s%s%s LineNumber: %lld | BytePositionInLine: %lld.",
            (int)(mark != NULL ? mark - said : 0), said, mark != NULL ? shown : "", mark != NULL ? mark + 1 : said,
            (long long)line, (long long)byte);
    free(rest);
    fletllvm_fail_with(status, FLETLLVM_JSON_PARSE_ERROR, message);
}

/* ── Documents and values ────────────────────────────────────────────────────────────────────────────────── */

static inline FletLlvmJson *fletllvm_as_json(FrogletValue value) { return (FletLlvmJson *)value.payload.reference; }

static inline FletLlvmJsonDocument *fletllvm_json_document_of(const FletLlvmJson *json) {
    return (FletLlvmJsonDocument *)json->document.payload.reference;
}

static inline FletLlvmJsonNode *fletllvm_json_nodes_of(const FletLlvmJsonDocument *document) {
    return (FletLlvmJsonNode *)(void *)froglet_text_bytes(froglet_as_text(document->nodes));
}

/* A new Json for a node of a document it takes a count of. */
static FrogletValue fletllvm_json_new(FrogletValue document, uint32_t node, FrogletStatus *status) {
    FrogletValue made = froglet_object_new(&fletllvm_json_class, status);
    if (froglet_failed(status))
        return froglet_null();
    FletLlvmJson *json = fletllvm_as_json(made);
    if (fletllvm_json_members == NULL)
        fletllvm_json_members = fletllvm_json_member;
    json->document = froglet_retain(document);
    json->identity = ++fletllvm_json_made;
    json->node = node;
    return made;
}

/* parse, and tryParse, which gives null (`quiet`) where parse fails with FLET3303. */
static FrogletValue fletllvm_json_parse(const FletLlvmJsonCall *call, FrogletValue source, bool quiet, FrogletStatus *status) {
    const FrogletString *text = froglet_as_text(source);
    bool alone = false;
    if (text->wide || text->length > FLETLLVM_JSON_MAX_BYTES / 2) {
        if (fletllvm_utf8_length(text, 0, text->length, &alone) > FLETLLVM_JSON_MAX_BYTES) {
            if (!quiet)
                froglet_fail(status, FLETLLVM_JSON_PARSE_ERROR, "The JSON text is longer than 33554432 bytes.");
            return froglet_null();
        }
    }
    if (alone) {
        fletllvm_json_fail(call, "Cannot transcode invalid UTF-16 string to UTF-8 JSON text.", status);
        return froglet_null();
    }

    FletLlvmJsonReader reader;
    reader.text = text;
    reader.nodes = reader.at_hand;
    reader.count = 0;
    reader.capacity = FLETLLVM_JSON_NODES_AT_HAND;
    reader.values = 0;
    reader.out_of_memory = false;
    reader.error = 0;
    bool read = text->wide ? fletllvm_json_read_units(&reader, froglet_text_units(text), true, text->length)
        : fletllvm_json_read_units(&reader, froglet_text_units(text), false, text->length);
    FrogletValue result = froglet_null();
    if (!read) {
        if (!quiet)
            fletllvm_json_fail_reading(&reader, status);
    } else if (reader.values > FLETLLVM_JSON_MAX_VALUES) {
        if (!quiet)
            froglet_fail(status, FLETLLVM_JSON_PARSE_ERROR, "The JSON text holds more than 1000000 values.");
    } else if (reader.out_of_memory) {
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A JSON document could not be allocated.");
    } else {
        FrogletValue made = froglet_object_new(&fletllvm_json_document_class, status);
        if (!froglet_failed(status)) {
            FletLlvmJsonDocument *document = (FletLlvmJsonDocument *)made.payload.reference;
            int64_t bytes = (int64_t)reader.count * (int64_t)sizeof(FletLlvmJsonNode);
            FrogletString *nodes = froglet_text_allocate(bytes, 0, status);
            if (nodes != NULL) {
                memcpy(froglet_text_bytes(nodes), reader.nodes, (size_t)bytes);
                nodes->length = bytes;
                document->nodes = froglet_from_text(nodes);
                document->text = froglet_text_share(source, NULL, status);
            }
            if (!froglet_failed(status))
                result = fletllvm_json_new(made, 0, status);
            froglet_release(&made);
        }
    }
    if (reader.nodes != reader.at_hand)
        free(reader.nodes);
    return result;
}

/* ── Strings ─────────────────────────────────────────────────────────────────────────────────────────────── */

static uint32_t fletllvm_json_four_digits(const FrogletString *text, int64_t at) {
    uint32_t value = 0;
    for (int index = 0; index < 4; index++)
        value = value << 4 | (uint32_t)fletllvm_json_hex(froglet_text_unit(text, at + index));
    return value;
}

/* What a String written with escapes is: how many units, whether one is above 0xFF, and those units when `into` is
 * given, wide enough and with room for them. -1, and why, for a surrogate written alone. */
static int64_t fletllvm_json_unescape(const FletLlvmJsonCall *call, const FrogletString *text, const FletLlvmJsonNode *node,
    FrogletString *into, bool *wide, FrogletStatus *status) {
    int64_t end = (int64_t)node->start + node->length, made = 0;
    uint32_t widest = 0;
    for (int64_t at = node->start; at < end;) {
        uint32_t unit = froglet_text_unit(text, at++), low = 0;
        if (unit == '\\') {
            unit = froglet_text_unit(text, at++);
            switch (unit) {
                case 'n': unit = '\n'; break;
                case 'r': unit = '\r'; break;
                case 't': unit = '\t'; break;
                case 'b': unit = '\b'; break;
                case 'f': unit = '\f'; break;
                case 'u':
                    unit = fletllvm_json_four_digits(text, at);
                    at += 4;
                    uint32_t wrong = fletllvm_is_low(unit) ? unit : 0;
                    if (fletllvm_is_high(unit)) {
                        if (at + 6 > end || froglet_text_unit(text, at) != '\\' || froglet_text_unit(text, at + 1) != 'u') {
                            fletllvm_json_fail(call,
                                "Cannot read incomplete UTF-16 JSON text as string with missing low surrogate.", status);
                            return -1;
                        }
                        low = fletllvm_json_four_digits(text, at + 2);
                        at += 6;
                        if (!fletllvm_is_low(low)) {
                            wrong = low;
                            low = 0;
                        }
                    }
                    if (wrong != 0 || (fletllvm_is_high(unit) && low == 0)) {
                        char what[128];
                        snprintf(what, sizeof what,
                            "Cannot read invalid UTF-16 JSON text as string. Invalid surrogate value: '0x%02X'.", (unsigned)wrong);
                        fletllvm_json_fail(call, what, status);
                        return -1;
                    }
                    break;
                default: break;
            }
        }
        for (; unit != UINT32_MAX; unit = low != 0 ? low : UINT32_MAX, low = 0) {
            widest |= unit;
            if (into != NULL && into->wide)
                froglet_text_wide_units(into)[made] = (uint16_t)unit;
            else if (into != NULL)
                froglet_text_bytes(into)[made] = (uint8_t)unit;
            made++;
        }
    }
    *wide = widest > 0xFFu;
    return made;
}

/* A String or a name. */
static FrogletValue fletllvm_json_string(const FletLlvmJsonCall *call, const FrogletString *text, const FletLlvmJsonNode *node,
    FrogletStatus *status) {
    if (!(node->tag & FLETLLVM_JSON_ESCAPED))
        return froglet_text_range(text, node->start, node->length, NULL, status);
    bool wide = false;
    int64_t length = fletllvm_json_unescape(call, text, node, NULL, &wide, status);
    if (length <= 0)
        return length < 0 ? froglet_null() : froglet_text_empty();
    FrogletString *made = froglet_text_allocate(length, wide, status);
    if (made == NULL)
        return froglet_null();
    fletllvm_json_unescape(call, text, node, made, &wide, status);
    made->length = length;
    return froglet_from_text(made);
}

/* A name looked for, and its UTF-8 bytes, counted when a name written with escapes is met: -1 before, -2 when it holds
 * a surrogate alone, which no name has. */
typedef struct FletLlvmJsonKey {
    const FrogletString *text;
    int64_t bytes;
} FletLlvmJsonKey;

/* Whether a name is the one looked for (JsonProperty.NameEquals, which reads a name with escapes, and fails when it is
 * no text, only when it could be the same: by their sizes, and by what comes before the first escape). */
static bool fletllvm_json_name_is(const FletLlvmJsonCall *call, const FrogletString *text, const FletLlvmJsonNode *name,
    FletLlvmJsonKey *key, FrogletStatus *status) {
    if (!(name->tag & FLETLLVM_JSON_ESCAPED))
        return (int64_t)name->length == key->text->length &&
            froglet_text_region_equal(text, name->start, key->text, 0, name->length);
    if (key->bytes == -1) {
        bool alone = false;
        key->bytes = fletllvm_utf8_length(key->text, 0, key->text->length, &alone);
        if (alone)
            key->bytes = -2;
    }
    int64_t bytes = fletllvm_utf8_length(text, name->start, (int64_t)name->start + name->length, NULL);
    if (key->bytes < 0 || key->bytes > bytes || key->bytes < bytes / 6)
        return false;
    int64_t plain = 0;
    while (froglet_text_unit(text, name->start + plain) != '\\')
        plain++;
    if (key->text->length < plain || !froglet_text_region_equal(text, name->start, key->text, 0, plain))
        return false;
    FrogletValue read = fletllvm_json_string(call, text, name, status);
    if (froglet_failed(status))
        return false;
    bool same = froglet_as_text(read)->length == key->text->length &&
        froglet_text_region_equal(froglet_as_text(read), 0, key->text, 0, key->text->length);
    froglet_release(&read);
    return same;
}

/* An object's names, each once, in the order of the text. */
static FrogletValue fletllvm_json_names(const FletLlvmJsonCall *call, const FletLlvmJsonDocument *document, uint32_t object,
    FrogletStatus *status) {
    const FrogletString *text = froglet_as_text(document->text);
    FletLlvmJsonNode *nodes = fletllvm_json_nodes_of(document);
    int64_t members = nodes[object].length;
    FrogletValue names = froglet_list_new(&fletllvm_any_list_def, members, status);
    FrogletValue seen = members > 8 && !froglet_failed(status) ? fletllvm_new_map(&fletllvm_tables[FLETLLVM_SET_FORM], status) : froglet_null();
    uint32_t name = object + 1;
    for (int64_t member = 0; member < members && !froglet_failed(status); member++) {
        FrogletValue read = fletllvm_json_string(call, text, &nodes[name], status);
        if (froglet_failed(status))
            break;
        bool again = false;
        FrogletList *list = froglet_as_list(names);
        if (seen.kind == FROGLET_NULL) {
            for (int64_t index = 0; index < list->count && !again; index++)
                again = froglet_text_equal(((const FrogletValue *)list->items)[index], read);
        } else {
            int64_t before = froglet_as_map(seen)->count;
            fletllvm_map_store(froglet_as_map(seen), read, status);
            again = froglet_as_map(seen)->count == before;
        }
        if (!again && !froglet_failed(status))
            ((FrogletValue *)list->items)[list->count++] = froglet_retain(read);
        froglet_release(&read);
        name = FLETLLVM_JSON_NEXT(&nodes[name + 1]);
    }
    froglet_release(&seen);
    if (froglet_failed(status)) {
        froglet_release(&names);
        return froglet_null();
    }
    nodes[object].start = (uint32_t)froglet_as_list(names)->count + 1;
    return names;
}

/* The text as a JSON String, quotes included, as JSON.stringify writes it. */
static FrogletValue fletllvm_json_quote(FrogletValue value, FrogletStatus *status) {
    const FrogletString *text = froglet_as_text(value);
    FrogletString *made = NULL;
    /* Counted, then written. */
    for (int64_t written = 1;; written = 1) {
        int64_t from = 0;
        for (int64_t at = 0; at < text->length; at++) {
            uint32_t unit = froglet_text_unit(text, at);
            char escape[8];
            int64_t size = 0;
            if (unit == '"' || unit == '\\' || unit < 0x20u) {
                const char *named = unit < 0x20u ? strchr("\bb\ff\nn\rr\tt", (int)unit) : NULL;
                if (unit != 0 && named != NULL)
                    size = snprintf(escape, sizeof escape, "\\%c", named[1]);
                else if (unit < 0x20u)
                    size = snprintf(escape, sizeof escape, "\\u%04x", (unsigned)unit);
                else
                    size = snprintf(escape, sizeof escape, "\\%c", (int)unit);
            } else if (fletllvm_is_high(unit)
                    ? at + 1 >= text->length || !fletllvm_is_low(froglet_text_unit(text, at + 1))
                    : fletllvm_is_low(unit) && (at == 0 || !fletllvm_is_high(froglet_text_unit(text, at - 1)))) {
                size = snprintf(escape, sizeof escape, "\\u%04x", (unsigned)unit);
            }
            if (size == 0)
                continue;
            if (made != NULL) {
                froglet_text_copy(made, written, text, from, at - from);
                for (int64_t index = 0; index < size; index++) {
                    if (made->wide)
                        froglet_text_wide_units(made)[written + at - from + index] = (uint16_t)escape[index];
                    else
                        froglet_text_bytes(made)[written + at - from + index] = (uint8_t)escape[index];
                }
            }
            written += at - from + size;
            from = at + 1;
        }
        int64_t length = written + (text->length - from) + 1;
        if (made != NULL) {
            froglet_text_copy(made, written, text, from, text->length - from);
            for (int side = 0; side < 2; side++) {
                if (made->wide)
                    froglet_text_wide_units(made)[side * (length - 1)] = '"';
                else
                    froglet_text_bytes(made)[side * (length - 1)] = '"';
            }
            made->length = length;
            froglet_text_canonicalise(made);
            return froglet_from_text(made);
        }
        made = froglet_text_allocate(length, text->wide, status);
        if (made == NULL)
            return froglet_null();
    }
}

/* ── Members ─────────────────────────────────────────────────────────────────────────────────────────────── */

/* A number's nearest double: an infinity past the range. */
static double fletllvm_json_real(const FrogletString *text, const FletLlvmJsonNode *node, FrogletStatus *status) {
    char at_hand[64];
    char *digits = node->length < sizeof at_hand ? at_hand : (char *)malloc((size_t)node->length + 1);
    if (digits == NULL) {
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "Out of memory reading a JSON number.");
        return 0.0;
    }
    for (uint32_t index = 0; index < node->length; index++)
        digits[index] = (char)froglet_text_unit(text, (int64_t)node->start + index);
    digits[node->length] = '\0';
    double real = strtod(digits, NULL);
    if (digits != at_hand)
        free(digits);
    return real;
}

/* A number's integer part, 0 when that is not an Int. */
static int64_t fletllvm_json_whole(const FrogletString *text, const FletLlvmJsonNode *node, FrogletStatus *status) {
    bool negative = froglet_text_unit(text, node->start) == '-';
    uint64_t value = 0, most = (uint64_t)INT64_MAX + (negative ? 1u : 0u);
    uint32_t index = negative ? 1 : 0;
    for (; index < node->length; index++) {
        uint32_t digit = (uint32_t)froglet_text_unit(text, (int64_t)node->start + index) - '0';
        if (digit > 9u || value > (most - digit) / 10)
            break;
        value = value * 10 + digit;
    }
    if (index == node->length)
        return (int64_t)(negative ? 0 - value : value);
    double real = fletllvm_json_real(text, node, status);
    return isfinite(real) && fabs(real) < 9.2e18 ? (int64_t)trunc(real) : 0;
}

/* One call of std.json, `id` its name's number: false when it is none of them. */
static bool fletllvm_json_call(uint8_t id, bool by_name, const FrogletValue *args, int32_t argc, FrogletValue *out,
    FrogletStatus *status) {
    FletLlvmJsonCall call = { "", true, by_name };
    FrogletValue result = froglet_null();
    switch (id) {
        case FLETLLVM_N_std_json_decode:
        case FLETLLVM_N_std_json_encode:
            froglet_fail(status, "FLET3306", id == FLETLLVM_N_std_json_decode
                ? "json.decode<T> is compiled to a decoder for T; write the type: json.decode<Order>(text)."
                : "json.encode<T> is compiled to an encoder for T; write the type: json.encode<Order>(order).");
            return true;
        case FLETLLVM_N_std_json_parse:
        case FLETLLVM_N_std_json_tryParse:
        case FLETLLVM_N_std_json_quote:
            call.on_json = false;
            call.member = id == FLETLLVM_N_std_json_parse ? "parse" : id == FLETLLVM_N_std_json_quote ? "quote" : "tryParse";
            if (argc < 1 || !fletllvm_json_takes(&call, &args[0], FROGLET_STRING, "String", status))
                return true;
            result = id == FLETLLVM_N_std_json_quote ? fletllvm_json_quote(args[0], status)
                : fletllvm_json_parse(&call, args[0], id == FLETLLVM_N_std_json_tryParse, status);
            if (!froglet_failed(status))
                froglet_move(out, result);
            return true;
#define X(NAME) case FLETLLVM_N_std_json_Json_##NAME: call.member = #NAME; break;
        X(get) X(at) X(has) X(keys) X(items) X(length) X(text) X(int) X(float) X(bool)
        X(isNull) X(isString) X(isNumber) X(isArray) X(isObject)
#undef X
        default:
            return false;
    }
    if (argc < 1 || !fletllvm_is_json(&args[0])) {
        fletllvm_json_fail(&call, "Expected native object type 'Json'.", status);
        return true;
    }

    const FletLlvmJson *json = fletllvm_as_json(args[0]);
    const FletLlvmJsonDocument *document = fletllvm_json_document_of(json);
    const FrogletString *text = froglet_as_text(document->text);
    const FletLlvmJsonNode *nodes = fletllvm_json_nodes_of(document), *node = &nodes[json->node];
    uint32_t kind = FLETLLVM_JSON_KIND(node);
    switch (id) {
        case FLETLLVM_N_std_json_Json_get:
        case FLETLLVM_N_std_json_Json_has: {
            if (argc < 2 || !fletllvm_json_takes(&call, &args[1], FROGLET_STRING, "String", status))
                return true;
            bool has = id == FLETLLVM_N_std_json_Json_has;
            FletLlvmJsonKey key = { froglet_as_text(args[1]), -1 };
            /* The last member of a name is the one it gives, as JSON.parse keeps it. */
            uint32_t found = 0, name = json->node + 1;
            for (uint32_t member = 0; kind == FLETLLVM_JSON_OBJECT && member < node->length && !(has && found != 0); member++) {
                if (fletllvm_json_name_is(&call, text, &nodes[name], &key, status))
                    found = name + 1;
                if (froglet_failed(status))
                    return true;
                name = FLETLLVM_JSON_NEXT(&nodes[name + 1]);
            }
            if (has)
                result = froglet_from_bool(found != 0);
            else if (found != 0)
                result = fletllvm_json_new(json->document, found, status);
            break;
        }
        case FLETLLVM_N_std_json_Json_at: {
            if (argc < 2 || !fletllvm_json_takes(&call, &args[1], FROGLET_INTEGER, "Integer", status))
                return true;
            int64_t index = froglet_as_i64(args[1]);
            if (kind != FLETLLVM_JSON_ARRAY || index < 0 || index >= (int64_t)node->length)
                break;
            uint32_t item = json->node + 1;
            if (FLETLLVM_JSON_NEXT(node) - item == node->length) {
                item += (uint32_t)index;
            } else {
                for (; index > 0; index--)
                    item = FLETLLVM_JSON_NEXT(&nodes[item]);
            }
            result = fletllvm_json_new(json->document, item, status);
            break;
        }
        case FLETLLVM_N_std_json_Json_keys:
            result = kind == FLETLLVM_JSON_OBJECT ? fletllvm_json_names(&call, document, json->node, status)
                : froglet_list_new(&fletllvm_any_list_def, 0, status);
            break;
        case FLETLLVM_N_std_json_Json_items: {
            int64_t count = kind == FLETLLVM_JSON_ARRAY ? node->length : 0;
            result = froglet_list_new(&fletllvm_any_list_def, count, status);
            uint32_t item = json->node + 1;
            for (int64_t index = 0; index < count && !froglet_failed(status); index++) {
                FrogletValue made = fletllvm_json_new(json->document, item, status);
                if (froglet_failed(status))
                    break;
                FrogletList *list = froglet_as_list(result);
                ((FrogletValue *)list->items)[list->count++] = made;
                item = FLETLLVM_JSON_NEXT(&nodes[item]);
            }
            break;
        }
        case FLETLLVM_N_std_json_Json_length: {
            int64_t length = 0;
            if (kind == FLETLLVM_JSON_ARRAY || (kind == FLETLLVM_JSON_STRING && !(node->tag & FLETLLVM_JSON_ESCAPED))) {
                length = node->length;
            } else if (kind == FLETLLVM_JSON_STRING) {
                bool wide;
                length = fletllvm_json_unescape(&call, text, node, NULL, &wide, status);
            } else if (kind == FLETLLVM_JSON_OBJECT) {
                if (node->start == 0) {
                    FrogletValue names = fletllvm_json_names(&call, document, json->node, status);
                    froglet_release(&names);
                }
                length = (int64_t)node->start - 1;
            }
            result = froglet_from_i64(length);
            break;
        }
        case FLETLLVM_N_std_json_Json_text:
            if (kind == FLETLLVM_JSON_STRING)
                result = fletllvm_json_string(&call, text, node, status);
            else if (kind == FLETLLVM_JSON_ARRAY || kind == FLETLLVM_JSON_OBJECT)
                result = froglet_text_empty();
            else
                result = froglet_text_range(text, node->start, node->length, NULL, status);
            break;
        case FLETLLVM_N_std_json_Json_int:
            result = froglet_from_i64(kind == FLETLLVM_JSON_NUMBER ? fletllvm_json_whole(text, node, status) : 0);
            break;
        case FLETLLVM_N_std_json_Json_float:
            result = froglet_from_f64(kind == FLETLLVM_JSON_NUMBER ? fletllvm_json_real(text, node, status) : 0.0);
            break;
        case FLETLLVM_N_std_json_Json_bool: result = froglet_from_bool(kind == FLETLLVM_JSON_TRUE); break;
        case FLETLLVM_N_std_json_Json_isNull: result = froglet_from_bool(kind == FLETLLVM_JSON_NULL); break;
        case FLETLLVM_N_std_json_Json_isString: result = froglet_from_bool(kind == FLETLLVM_JSON_STRING); break;
        case FLETLLVM_N_std_json_Json_isNumber: result = froglet_from_bool(kind == FLETLLVM_JSON_NUMBER); break;
        case FLETLLVM_N_std_json_Json_isArray: result = froglet_from_bool(kind == FLETLLVM_JSON_ARRAY); break;
        case FLETLLVM_N_std_json_Json_isObject: result = froglet_from_bool(kind == FLETLLVM_JSON_OBJECT); break;
        default: break;
    }
    if (froglet_failed(status))
        froglet_release(&result);
    else
        froglet_move(out, result);
    return true;
}

/* A member of a Json held as an Any, by its name: `count` arguments, or -1 for a property. */
static void fletllvm_json_member(FrogletValue receiver, const char *name, const FrogletValue *args, int32_t count,
    FrogletValue *out, FrogletStatus *status) {
    static const struct { const char *name; uint8_t id; int8_t count; } members[] = {
#define X(NAME, COUNT) { #NAME, FLETLLVM_N_std_json_Json_##NAME, COUNT },
        X(get, 1) X(at, 1) X(has, 1) X(keys, 0) X(items, 0) X(length, -1) X(text, -1) X(int, -1) X(float, -1) X(bool, -1)
        X(isNull, -1) X(isString, -1) X(isNumber, -1) X(isArray, -1) X(isObject, -1)
#undef X
    };
    char message[256];
    for (size_t index = 0; index < sizeof members / sizeof members[0]; index++) {
        if (strcmp(members[index].name, name) != 0 || (members[index].count < 0) != (count < 0))
            continue;
        if (members[index].count != count) {
            snprintf(message, sizeof message, "Native member 'std.json.Json.%s' received an invalid argument count.", name);
            fletllvm_fail_with(status, "FLET9015", fletllvm_copied(message));
            return;
        }
        FrogletValue passed[2] = { receiver, count > 0 ? args[0] : froglet_null() };
        fletllvm_json_call(members[index].id, true, passed, count > 0 ? 2 : 1, out, status);
        return;
    }
    snprintf(message, sizeof message, "Type 'Json' has no %s '%s'.", count < 0 ? "property" : "method", name);
    fletllvm_fail_with(status, "FLET3004", fletllvm_copied(message));
}
