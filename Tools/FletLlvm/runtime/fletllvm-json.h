/* std.json for a program compiled to native code (Docs/froglet/json.md): the reader, and each member of a Json.
 * Part of fletllvm-full-rt.c, which includes it once.
 *
 * A document is one block, the units of a String no program sees: its values in the text's order, then the children
 * of its arrays and objects, then its strings and numbers in UTF-8. A Json is an object of the class below: it counts
 * the document and has the number of its value, so a document lives as long as one of its values does, as on the web.
 *
 * The text is hostile: it is read twice with the same checks. The first reading only counts, and refuses; the second
 * writes into a block of the size counted, so it has nothing left to grow or to refuse.
 */
#ifndef FLETLLVM_JSON_H
#define FLETLLVM_JSON_H

#define FLETLLVM_JSON_MAX_BYTES (32u * 1024u * 1024u)
#define FLETLLVM_JSON_MAX_DEPTH 256
#define FLETLLVM_JSON_MAX_VALUES 1000000u

enum {
    FLETLLVM_JSON_NULL = 0,
    FLETLLVM_JSON_BOOL,
    FLETLLVM_JSON_NUMBER,
    FLETLLVM_JSON_STRING,
    FLETLLVM_JSON_ARRAY,
    FLETLLVM_JSON_OBJECT
};

typedef struct FletLlvmJsonNode {
    uint8_t kind;
    /* A Bool's value; how many children an array or an object has. */
    uint32_t count;
    /* An array's or an object's: the place of its first child among the children, one after the other. */
    uint32_t first;
    /* A string or a number: where its text is. An array or an object: the value after all it holds. */
    uint32_t text;
    uint32_t length;
    /* Its name, for the member of an object. */
    uint32_t key;
    uint32_t key_length;
} FletLlvmJsonNode;

typedef struct FletLlvmJsonDocument {
    uint32_t values;
    uint32_t bytes;
    FletLlvmJsonNode nodes[];
} FletLlvmJsonDocument;

typedef struct FletLlvmJsonCell {
    FrogletObject header;
    FrogletValue document;
    uint32_t node;
} FletLlvmJsonCell;

static const FletLlvmJsonCell *fletllvm_json_cell(FrogletValue value) {
    return (const FletLlvmJsonCell *)value.payload.reference;
}

static bool fletllvm_json_same(FrogletValue self, FrogletValue other, FrogletStatus *status);
static FrogletValue fletllvm_json_shown(FrogletValue self, FrogletStatus *status);
static int64_t fletllvm_json_hash(FrogletValue self, FrogletStatus *status);

static const uint16_t fletllvm_json_references[] = { (uint16_t)offsetof(FletLlvmJsonCell, document) };
static const FrogletClassDef fletllvm_json_class = {
    "Json", (uint16_t)sizeof(FletLlvmJsonCell), 1, false, fletllvm_json_references, NULL, fletllvm_json_same,
    fletllvm_json_shown, 0, 0, fletllvm_json_hash, NULL, 0, 0
};

static bool fletllvm_json_same(FrogletValue self, FrogletValue other, FrogletStatus *status) {
    (void)status;
    return froglet_is_object_of(other, &fletllvm_json_class) &&
        fletllvm_json_cell(self)->document.payload.reference == fletllvm_json_cell(other)->document.payload.reference &&
        fletllvm_json_cell(self)->node == fletllvm_json_cell(other)->node;
}

static FrogletValue fletllvm_json_shown(FrogletValue self, FrogletStatus *status) {
    (void)self;
    return froglet_text_from_cstr("<Json>", status);
}

static int64_t fletllvm_json_hash(FrogletValue self, FrogletStatus *status) {
    (void)status;
    return (int64_t)((uintptr_t)fletllvm_json_cell(self)->document.payload.reference >> 4) * 31 +
        (int64_t)fletllvm_json_cell(self)->node;
}

/* ── Reading ─────────────────────────────────────────────────────────────────────────────────────────────── */

typedef struct FletLlvmJsonReader {
    const uint8_t *text;
    size_t length;
    size_t at;
    const char *error;
    uint32_t values;
    uint32_t bytes;
    /* NULL in the first reading. */
    FletLlvmJsonNode *nodes;
    uint8_t *out;
} FletLlvmJsonReader;

static bool fletllvm_json_refuse(FletLlvmJsonReader *reader, const char *error) {
    reader->error = error;
    return false;
}

static void fletllvm_json_space(FletLlvmJsonReader *reader) {
    while (reader->at < reader->length) {
        uint8_t c = reader->text[reader->at];
        if (c != ' ' && c != '\t' && c != '\n' && c != '\r')
            return;
        reader->at++;
    }
}

static bool fletllvm_json_next_is(const FletLlvmJsonReader *reader, uint8_t c) {
    return reader->at < reader->length && reader->text[reader->at] == c;
}

/* (The strings and numbers of a text take no more bytes than the text, so the count stays under its bound.) */
static void fletllvm_json_put(FletLlvmJsonReader *reader, const uint8_t *bytes, size_t length) {
    if (reader->out != NULL && length > 0)
        memcpy(reader->out + reader->bytes, bytes, length);
    reader->bytes += (uint32_t)length;
}

static void fletllvm_json_put_point(FletLlvmJsonReader *reader, uint32_t point) {
    uint8_t out[4];
    size_t size;
    if (point < 0x80u) {
        out[0] = (uint8_t)point;
        size = 1;
    } else if (point < 0x800u) {
        out[0] = (uint8_t)(0xC0u | (point >> 6));
        out[1] = (uint8_t)(0x80u | (point & 0x3Fu));
        size = 2;
    } else if (point < 0x10000u) {
        out[0] = (uint8_t)(0xE0u | (point >> 12));
        out[1] = (uint8_t)(0x80u | ((point >> 6) & 0x3Fu));
        out[2] = (uint8_t)(0x80u | (point & 0x3Fu));
        size = 3;
    } else {
        out[0] = (uint8_t)(0xF0u | (point >> 18));
        out[1] = (uint8_t)(0x80u | ((point >> 12) & 0x3Fu));
        out[2] = (uint8_t)(0x80u | ((point >> 6) & 0x3Fu));
        out[3] = (uint8_t)(0x80u | (point & 0x3Fu));
        size = 4;
    }
    fletllvm_json_put(reader, out, size);
}

/* The four digits of a \u escape at reader->at; -1 when they are not there. */
static int32_t fletllvm_json_unit(FletLlvmJsonReader *reader) {
    if (reader->length - reader->at < 4)
        return -1;
    int32_t value = 0;
    for (size_t index = 0; index < 4; index++) {
        uint8_t c = reader->text[reader->at + index];
        int32_t digit = c >= '0' && c <= '9' ? c - '0' : c >= 'a' && c <= 'f' ? c - 'a' + 10 : c >= 'A' && c <= 'F' ? c - 'A' + 10 : -1;
        if (digit < 0)
            return -1;
        value = value * 16 + digit;
    }
    reader->at += 4;
    return value;
}

/* A string at reader->at (its opening quote): where its text is, and how long. */
static bool fletllvm_json_string(FletLlvmJsonReader *reader, uint32_t *text, uint32_t *length) {
    reader->at++;
    *text = reader->bytes;
    for (;;) {
        size_t start = reader->at;
        while (reader->at < reader->length && reader->text[reader->at] != '"' && reader->text[reader->at] != '\\' &&
                reader->text[reader->at] >= 0x20u)
            reader->at++;
        fletllvm_json_put(reader, reader->text + start, reader->at - start);
        if (reader->at >= reader->length)
            return fletllvm_json_refuse(reader, "an unterminated string");
        uint8_t c = reader->text[reader->at];
        if (c == '"') {
            reader->at++;
            *length = reader->bytes - *text;
            return true;
        }
        if (c != '\\')
            return fletllvm_json_refuse(reader, "a control character in a string");
        if (reader->at + 1 >= reader->length)
            return fletllvm_json_refuse(reader, "a bad escape");
        uint8_t escape = reader->text[reader->at + 1];
        reader->at += 2;
        uint32_t point;
        switch (escape) {
            case '"': case '\\': case '/': point = escape; break;
            case 'b': point = 8; break;
            case 'f': point = 12; break;
            case 'n': point = 10; break;
            case 'r': point = 13; break;
            case 't': point = 9; break;
            case 'u': {
                int32_t unit = fletllvm_json_unit(reader);
                if (unit < 0)
                    return fletllvm_json_refuse(reader, "a bad \\u escape");
                point = (uint32_t)unit;
                if (point >= 0xD800u && point <= 0xDFFFu) {
                    /* Half of a pair without the other half is U+FFFD, and what follows it is read for itself. */
                    size_t after = reader->at;
                    int32_t low = -1;
                    if (point <= 0xDBFFu && fletllvm_json_next_is(reader, '\\') && reader->length - reader->at >= 6 &&
                            reader->text[reader->at + 1] == 'u') {
                        reader->at += 2;
                        low = fletllvm_json_unit(reader);
                    }
                    if (low >= 0xDC00 && low <= 0xDFFF) {
                        point = 0x10000u + ((point - 0xD800u) << 10) + ((uint32_t)low - 0xDC00u);
                    } else {
                        reader->at = after;
                        point = 0xFFFDu;
                    }
                }
                break;
            }
            default:
                return fletllvm_json_refuse(reader, "a bad escape");
        }
        fletllvm_json_put_point(reader, point);
    }
}

static bool fletllvm_json_word(FletLlvmJsonReader *reader, const char *word) {
    size_t size = strlen(word);
    if (reader->length - reader->at < size || memcmp(reader->text + reader->at, word, size) != 0)
        return false;
    reader->at += size;
    return true;
}

static bool fletllvm_json_digits(FletLlvmJsonReader *reader) {
    size_t start = reader->at;
    while (reader->at < reader->length && reader->text[reader->at] >= '0' && reader->text[reader->at] <= '9')
        reader->at++;
    return reader->at > start || fletllvm_json_refuse(reader, "a digit expected");
}

/* -?(0|[1-9][0-9]*)(\.[0-9]+)?([eE][+-]?[0-9]+)? */
static bool fletllvm_json_number(FletLlvmJsonReader *reader) {
    if (fletllvm_json_next_is(reader, '-'))
        reader->at++;
    if (fletllvm_json_next_is(reader, '0'))
        reader->at++;
    else if (reader->at >= reader->length || reader->text[reader->at] < '1' || reader->text[reader->at] > '9')
        return fletllvm_json_refuse(reader, "a value expected");
    else if (!fletllvm_json_digits(reader))
        return false;
    if (fletllvm_json_next_is(reader, '.')) {
        reader->at++;
        if (!fletllvm_json_digits(reader))
            return false;
    }
    if (fletllvm_json_next_is(reader, 'e') || fletllvm_json_next_is(reader, 'E')) {
        reader->at++;
        if (fletllvm_json_next_is(reader, '+') || fletllvm_json_next_is(reader, '-'))
            reader->at++;
        return fletllvm_json_digits(reader);
    }
    return true;
}

static bool fletllvm_json_value(FletLlvmJsonReader *reader, int depth) {
    if (depth > FLETLLVM_JSON_MAX_DEPTH)
        return fletllvm_json_refuse(reader, "nested deeper than 256 levels");
    fletllvm_json_space(reader);
    if (reader->at >= reader->length)
        return fletllvm_json_refuse(reader, "a value expected");
    if (reader->values >= FLETLLVM_JSON_MAX_VALUES)
        return fletllvm_json_refuse(reader, "more than a million values");
    uint32_t number = reader->values++;
    FletLlvmJsonNode node;
    memset(&node, 0, sizeof node);
    uint8_t c = reader->text[reader->at];
    if (c == '{' || c == '[') {
        bool object = c == '{';
        uint8_t close = object ? '}' : ']';
        node.kind = object ? FLETLLVM_JSON_OBJECT : FLETLLVM_JSON_ARRAY;
        reader->at++;
        fletllvm_json_space(reader);
        bool more = !fletllvm_json_next_is(reader, close);
        while (more) {
            uint32_t key = 0;
            uint32_t key_length = 0;
            if (object) {
                fletllvm_json_space(reader);
                if (!fletllvm_json_next_is(reader, '"'))
                    return fletllvm_json_refuse(reader, "a name expected");
                if (!fletllvm_json_string(reader, &key, &key_length))
                    return false;
                fletllvm_json_space(reader);
                if (!fletllvm_json_next_is(reader, ':'))
                    return fletllvm_json_refuse(reader, "':' expected");
                reader->at++;
            }
            uint32_t child = reader->values;
            if (!fletllvm_json_value(reader, depth + 1))
                return false;
            if (reader->nodes != NULL) {
                reader->nodes[child].key = key;
                reader->nodes[child].key_length = key_length;
            }
            node.count++;
            fletllvm_json_space(reader);
            more = fletllvm_json_next_is(reader, ',');
            if (more)
                reader->at++;
            else if (!fletllvm_json_next_is(reader, close))
                return fletllvm_json_refuse(reader, object ? "',' or '}' expected" : "',' or ']' expected");
        }
        reader->at++;
        node.text = reader->values;
    } else if (c == '"') {
        node.kind = FLETLLVM_JSON_STRING;
        if (!fletllvm_json_string(reader, &node.text, &node.length))
            return false;
    } else if (fletllvm_json_word(reader, "true")) {
        node.kind = FLETLLVM_JSON_BOOL;
        node.count = 1;
    } else if (fletllvm_json_word(reader, "false")) {
        node.kind = FLETLLVM_JSON_BOOL;
    } else if (!fletllvm_json_word(reader, "null")) {
        size_t start = reader->at;
        if (!fletllvm_json_number(reader))
            return false;
        node.kind = FLETLLVM_JSON_NUMBER;
        node.text = reader->bytes;
        node.length = (uint32_t)(reader->at - start);
        fletllvm_json_put(reader, reader->text + start, reader->at - start);
    }
    if (reader->nodes != NULL)
        reader->nodes[number] = node;
    return true;
}

static bool fletllvm_json_whole(FletLlvmJsonReader *reader) {
    if (!fletllvm_json_value(reader, 1))
        return false;
    fletllvm_json_space(reader);
    return reader->at == reader->length || fletllvm_json_refuse(reader, "text after the value");
}

static FrogletValue fletllvm_json_of(FrogletValue document, uint32_t node, FrogletStatus *status) {
    FrogletValue value = froglet_object_new(&fletllvm_json_class, status);
    if (froglet_failed(status))
        return froglet_null();
    FletLlvmJsonCell *cell = (FletLlvmJsonCell *)value.payload.reference;
    cell->document = froglet_retain(document);
    cell->node = node;
    return value;
}

/* The document of a text. When it is not JSON, or is past a bound: null, and `error` says why, in a block to free. */
static FrogletValue fletllvm_json_parse(FrogletValue text, char **error, FrogletStatus *status) {
    *error = NULL;
    size_t length = 0;
    char *utf8 = fletllvm_utf8(text, &length);
    if (utf8 == NULL) {
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "The JSON text could not be copied.");
        return froglet_null();
    }
    if (length > FLETLLVM_JSON_MAX_BYTES) {
        free(utf8);
        *error = fletllvm_copied("The JSON text is longer than 33554432 bytes.");
        return froglet_null();
    }
    FletLlvmJsonReader reader = { (const uint8_t *)utf8, length, 0, NULL, 0, 0, NULL, NULL };
    if (!fletllvm_json_whole(&reader)) {
        char message[96];
        snprintf(message, sizeof message, "Not JSON: %s at %zu.", reader.error, reader.at);
        free(utf8);
        *error = fletllvm_copied(message);
        return froglet_null();
    }
    size_t children = sizeof(FletLlvmJsonDocument) + (size_t)reader.values * sizeof(FletLlvmJsonNode);
    size_t strings = children + (size_t)reader.values * sizeof(uint32_t);
    FrogletString *block = froglet_text_allocate((int64_t)(strings + reader.bytes), 0, status);
    if (block == NULL) {
        free(utf8);
        return froglet_null();
    }
    block->length = (int64_t)(strings + reader.bytes);
    FletLlvmJsonDocument *document = (FletLlvmJsonDocument *)block->units;
    document->values = reader.values;
    document->bytes = (uint32_t)strings;
    FletLlvmJsonReader writer = { (const uint8_t *)utf8, length, 0, NULL, 0, 0, document->nodes, (uint8_t *)block->units + strings };
    fletllvm_json_whole(&writer);
    free(utf8);
    uint32_t *kids = (uint32_t *)(void *)((char *)block->units + children);
    uint32_t used = 0;
    for (uint32_t index = 0; index < document->values; index++) {
        FletLlvmJsonNode *node = &document->nodes[index];
        if (node->kind != FLETLLVM_JSON_ARRAY && node->kind != FLETLLVM_JSON_OBJECT)
            continue;
        node->first = used;
        uint32_t child = index + 1;
        for (uint32_t at = 0; at < node->count; at++) {
            kids[used++] = child;
            const FletLlvmJsonNode *value = &document->nodes[child];
            child = value->kind == FLETLLVM_JSON_ARRAY || value->kind == FLETLLVM_JSON_OBJECT ? value->text : child + 1;
        }
    }
    FrogletValue held = froglet_from_text(block);
    FrogletValue root = fletllvm_json_of(held, 0, status);
    froglet_release(&held);
    return root;
}

/* ── Members ─────────────────────────────────────────────────────────────────────────────────────────────── */

typedef struct FletLlvmJsonView {
    FrogletValue held;
    const FletLlvmJsonNode *nodes;
    const uint32_t *kids;
    const char *bytes;
    const FletLlvmJsonNode *node;
} FletLlvmJsonView;

static bool fletllvm_json_view(FrogletValue json, FletLlvmJsonView *view, FrogletStatus *status) {
    if (!froglet_is_object_of(json, &fletllvm_json_class)) {
        froglet_fail(status, "FLET2005", json.kind == FROGLET_NULL ? "The receiver of a Json call is null."
            : "A Json call was given a value of another type.");
        return false;
    }
    const FletLlvmJsonCell *cell = fletllvm_json_cell(json);
    const char *units = (const char *)froglet_as_text(cell->document)->units;
    const FletLlvmJsonDocument *document = (const FletLlvmJsonDocument *)(const void *)units;
    view->held = cell->document;
    view->nodes = document->nodes;
    view->kids = (const uint32_t *)(const void *)(document->nodes + document->values);
    view->bytes = units + document->bytes;
    view->node = &document->nodes[cell->node];
    return true;
}

static const FletLlvmJsonNode *fletllvm_json_child(const FletLlvmJsonView *view, uint32_t index) {
    return &view->nodes[view->kids[view->node->first + index]];
}

/* The number of the last member of this name (a repeated name keeps its last value); -1 without one. */
static int64_t fletllvm_json_find(const FletLlvmJsonView *view, FrogletValue name, FrogletStatus *status) {
    if (name.kind != FROGLET_STRING) {
        froglet_fail(status, "FLET2005", "A Json member's name must be a String.");
        return -1;
    }
    if (view->node->kind != FLETLLVM_JSON_OBJECT)
        return -1;
    const FrogletString *text = froglet_as_text(name);
    size_t length = (size_t)text->length;
    const char *bytes = (const char *)text->units;
    char *owned = NULL;
    bool ascii = !text->wide;
    for (size_t index = 0; ascii && index < length; index++)
        ascii = ((const uint8_t *)bytes)[index] < 0x80u;
    if (!ascii) {
        owned = fletllvm_utf8(name, &length);
        if (owned == NULL) {
            froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A name could not be copied.");
            return -1;
        }
        bytes = owned;
    }
    int64_t found = -1;
    for (uint32_t index = view->node->count; index-- > 0 && found < 0;) {
        const FletLlvmJsonNode *child = fletllvm_json_child(view, index);
        if (child->key_length == length && (length == 0 || memcmp(view->bytes + child->key, bytes, length) == 0))
            found = view->kids[view->node->first + index];
    }
    free(owned);
    return found;
}

/* For each member of an object, whether it is the first of its name, through a table of the names met: an object of a
 * million members takes a time in proportion, not a million times a million. NULL when out of memory. */
static bool *fletllvm_json_firsts(const FletLlvmJsonView *view) {
    uint32_t count = view->node->count;
    uint32_t size = 16;
    while (size < count * 2u)
        size *= 2;
    bool *first = (bool *)malloc(count);
    uint32_t *slots = (uint32_t *)calloc(size, sizeof(uint32_t));
    if (first == NULL || slots == NULL) {
        free(first);
        free(slots);
        return NULL;
    }
    for (uint32_t index = 0; index < count; index++) {
        const FletLlvmJsonNode *member = fletllvm_json_child(view, index);
        const char *name = view->bytes + member->key;
        uint32_t hash = 2166136261u;
        for (uint32_t at = 0; at < member->key_length; at++)
            hash = (hash ^ (uint8_t)name[at]) * 16777619u;
        first[index] = true;
        for (uint32_t slot = hash & (size - 1);; slot = (slot + 1) & (size - 1)) {
            if (slots[slot] == 0) {
                slots[slot] = index + 1;
                break;
            }
            const FletLlvmJsonNode *other = fletllvm_json_child(view, slots[slot] - 1);
            if (other->key_length == member->key_length &&
                    (member->key_length == 0 || memcmp(view->bytes + other->key, name, member->key_length) == 0)) {
                first[index] = false;
                break;
            }
        }
    }
    free(slots);
    return first;
}

static FrogletValue fletllvm_json_keys(const FletLlvmJsonView *view, FrogletStatus *status) {
    uint32_t count = view->node->kind == FLETLLVM_JSON_OBJECT ? view->node->count : 0;
    FrogletValue list = froglet_list_new(&fletllvm_any_list_def, count, status);
    if (froglet_failed(status) || count == 0)
        return list;
    bool *firsts = fletllvm_json_firsts(view);
    if (firsts == NULL)
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "An object's names could not be gathered.");
    for (uint32_t index = 0; index < count && !froglet_failed(status); index++) {
        if (!firsts[index])
            continue;
        const FletLlvmJsonNode *member = fletllvm_json_child(view, index);
        FrogletValue name = froglet_text_from_utf8((const uint8_t *)view->bytes + member->key, member->key_length, status);
        if (!froglet_failed(status))
            fletllvm_list_append_val(froglet_as_list(list), name, status);
        froglet_release(&name);
    }
    free(firsts);
    return list;
}

static FrogletValue fletllvm_json_items(const FletLlvmJsonView *view, FrogletStatus *status) {
    uint32_t count = view->node->kind == FLETLLVM_JSON_ARRAY ? view->node->count : 0;
    FrogletValue list = froglet_list_new(&fletllvm_any_list_def, count, status);
    for (uint32_t index = 0; index < count && !froglet_failed(status); index++) {
        FrogletValue item = fletllvm_json_of(view->held, view->kids[view->node->first + index], status);
        if (!froglet_failed(status))
            fletllvm_list_append_val(froglet_as_list(list), item, status);
        froglet_release(&item);
    }
    return list;
}

static int64_t fletllvm_json_length(const FletLlvmJsonView *view, FrogletStatus *status) {
    const FletLlvmJsonNode *node = view->node;
    int64_t length = 0;
    if (node->kind == FLETLLVM_JSON_ARRAY)
        return node->count;
    if (node->kind == FLETLLVM_JSON_STRING) {
        /* In UTF-16 units, as a Froglet String counts them. */
        for (uint32_t index = 0; index < node->length; index++) {
            uint8_t c = (uint8_t)view->bytes[node->text + index];
            length += (c & 0xC0u) == 0x80u ? 0 : c >= 0xF0u ? 2 : 1;
        }
    } else if (node->kind == FLETLLVM_JSON_OBJECT && node->count > 0) {
        bool *firsts = fletllvm_json_firsts(view);
        if (firsts == NULL) {
            froglet_fail(status, FROGLET_OUT_OF_MEMORY, "An object's names could not be gathered.");
            return 0;
        }
        for (uint32_t index = 0; index < node->count; index++)
            length += firsts[index] ? 1 : 0;
        free(firsts);
    }
    return length;
}

static FrogletValue fletllvm_json_text(const FletLlvmJsonView *view, FrogletStatus *status) {
    const FletLlvmJsonNode *node = view->node;
    switch (node->kind) {
        case FLETLLVM_JSON_NULL: return froglet_text_from_cstr("null", status);
        case FLETLLVM_JSON_BOOL: return froglet_text_from_cstr(node->count != 0 ? "true" : "false", status);
        case FLETLLVM_JSON_NUMBER:
        case FLETLLVM_JSON_STRING:
            return froglet_text_from_utf8((const uint8_t *)view->bytes + node->text, node->length, status);
        default: return froglet_text_empty();
    }
}

/* A number's text as a C string: in `into` when it fits, else in a block to free. NULL when out of memory. */
static char *fletllvm_json_number_text(const FletLlvmJsonView *view, char into[64], FrogletStatus *status) {
    const FletLlvmJsonNode *node = view->node;
    char *copy = node->length < 64 ? into : (char *)malloc((size_t)node->length + 1);
    if (copy == NULL) {
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A number could not be copied.");
        return NULL;
    }
    memcpy(copy, view->bytes + node->text, node->length);
    copy[node->length] = '\0';
    return copy;
}

/* strtod's nearest value: an infinity past the range, as on the web. */
static double fletllvm_json_float(const FletLlvmJsonView *view, FrogletStatus *status) {
    char digits[64];
    char *text = view->node->kind == FLETLLVM_JSON_NUMBER ? fletllvm_json_number_text(view, digits, status) : NULL;
    if (text == NULL)
        return 0.0;
    double value = strtod(text, NULL);
    if (text != digits)
        free(text);
    return value;
}

/* Exact when the text is an integer of 64 bits; else its whole part, and 0 past the range. */
static int64_t fletllvm_json_int(const FletLlvmJsonView *view, FrogletStatus *status) {
    const FletLlvmJsonNode *node = view->node;
    if (node->kind != FLETLLVM_JSON_NUMBER)
        return 0;
    const char *text = view->bytes + node->text;
    bool negative = node->length > 0 && text[0] == '-';
    uint64_t limit = negative ? (uint64_t)INT64_MAX + 1u : (uint64_t)INT64_MAX;
    uint64_t whole = 0;
    uint32_t at = negative ? 1 : 0;
    for (; at < node->length && text[at] >= '0' && text[at] <= '9'; at++) {
        uint64_t digit = (uint64_t)(text[at] - '0');
        if (whole > (limit - digit) / 10u)
            break;
        whole = whole * 10u + digit;
    }
    if (at == node->length)
        return negative ? (int64_t)(0u - whole) : (int64_t)whole;
    double value = trunc(fletllvm_json_float(view, status));
    return value > -9223372036854775808.0 && value < 9223372036854775808.0 ? (int64_t)value : 0;
}

/* The escape of a unit in a JSON string, without its backslash and its digits; 0 for a unit written as it is, and
 * 'u' for one written by its number. */
static char fletllvm_json_escape(const FrogletString *text, int64_t index) {
    uint16_t unit = froglet_text_unit(text, index);
    switch (unit) {
        case '"': return '"';
        case '\\': return '\\';
        case '\b': return 'b';
        case '\f': return 'f';
        case '\n': return 'n';
        case '\r': return 'r';
        case '\t': return 't';
        default: break;
    }
    if (unit < 0x20u)
        return 'u';
    if (unit < 0xD800u || unit > 0xDFFFu)
        return 0;
    /* A half of a pair that stands alone has no UTF-8: JSON.stringify writes it by its number. */
    if (unit <= 0xDBFFu) {
        uint16_t low = index + 1 < text->length ? froglet_text_unit(text, index + 1) : 0;
        return low >= 0xDC00u && low <= 0xDFFFu ? 0 : 'u';
    }
    uint16_t high = index > 0 ? froglet_text_unit(text, index - 1) : 0;
    return high >= 0xD800u && high <= 0xDBFFu ? 0 : 'u';
}

/* A String as a JSON string, its quotes included. */
static FrogletValue fletllvm_json_quote(FrogletValue value, FrogletStatus *status) {
    const FrogletString *text = froglet_as_text(value);
    int64_t length = 2;
    for (int64_t index = 0; index < text->length; index++) {
        char escape = fletllvm_json_escape(text, index);
        length += escape == 0 ? 1 : escape == 'u' ? 6 : 2;
    }
    FrogletString *out = froglet_text_allocate(length, text->wide, status);
    if (out == NULL)
        return froglet_null();
    out->length = length;
    int64_t at = 0;
#define PUT(UNIT) do { if (out->wide) froglet_text_wide_units(out)[at++] = (uint16_t)(UNIT); \
        else froglet_text_bytes(out)[at++] = (uint8_t)(UNIT); } while (0)
    PUT('"');
    for (int64_t index = 0; index < text->length; index++) {
        uint16_t unit = froglet_text_unit(text, index);
        char escape = fletllvm_json_escape(text, index);
        if (escape == 0) {
            PUT(unit);
            continue;
        }
        PUT('\\');
        PUT(escape);
        for (int shift = 12; escape == 'u' && shift >= 0; shift -= 4)
            PUT("0123456789abcdef"[(unit >> shift) & 15]);
    }
    PUT('"');
#undef PUT
    if (out->wide)
        froglet_text_canonicalise(out);
    return froglet_from_text(out);
}

#endif
