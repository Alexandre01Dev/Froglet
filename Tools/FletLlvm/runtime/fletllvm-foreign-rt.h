/* The functions of fletllvm-foreign.h, included by fletllvm-full-rt.c after the calls of externs, whose helpers they
 * share. */
#include "fletllvm-foreign.h"

_Static_assert(sizeof(FletValue) == sizeof(FrogletValue) && offsetof(FletValue, kind) == offsetof(FrogletValue, kind) &&
    offsetof(FletValue, variant) == offsetof(FrogletValue, variant), "FletValue is not laid out as FrogletValue");

#define FLET_VALUE(POINTER) (*(const FrogletValue *)(const void *)(POINTER))
#define FLET_STATUS(CALL) ((FrogletStatus *)(CALL)->status)
#define FLET_MODULE(CALL) ((FletLlvmModule *)(CALL)->module)

/* What each thread has of its own here, in a program without workers too, where the rest of the runtime is one thread's: a function
 * of the program that the other side calls from a thread it started is then told from one that may run (flet_enter). A library
 * without workers may be called from one thread after another. */
#ifdef FLETLLVM_NO_MAIN
#define FLET_OWN FROGLET_RT_TLS
#else
#define FLET_OWN _Thread_local
#endif

/* The call the thread is in: a function of the program called back from it fails it. */
static FLET_OWN FletCall *flet_running = NULL;
/* The call in which a function of the program failed, and how often C went on calling since. */
static FLET_OWN FletCall *flet_deaf = NULL;
static FLET_OWN uint32_t flet_unheard = 0;

/* What a call lets go when it ends: a block, a callback that was kept for it, or an object it used. */
typedef struct FletLent {
    /* What follows is memory for any type: on 16 bytes, as malloc gives it. */
    _Alignas(16) struct FletLent *next;
    FletCallback *callback;
    void *held;
} FletLent;

static void flet_put(FletValue *to, FrogletValue value) {
    memcpy(to, &value, sizeof value);
}

FletCall *flet_begin(FletCall *call, void *module, void *status, const char *name) {
    call->module = module;
    call->status = status;
    call->name = name;
    call->lent = NULL;
    call->used = 0;
    call->stays = 0;
    call->outer = flet_running;
    flet_running = call;
    return call;
}

static void flet_forget_callback(FletCallback *kept);
static void flet_end_use(void *held);

void flet_end(FletCall *call) {
    while (call->used > 0)
        flet_end_use(call->uses[--call->used]);
    for (FletLent *lent = (FletLent *)call->lent; lent != NULL;) {
        FletLent *next = lent->next;
        if (lent->callback != NULL)
            flet_forget_callback(lent->callback);
        if (lent->held != NULL)
            flet_end_use(lent->held);
        free(lent);
        lent = next;
    }
    call->lent = NULL;
    if (flet_deaf == call)
        flet_deaf = NULL;
    flet_running = call->outer;
}

bool flet_failed(const FletCall *call) {
    return froglet_failed(FLET_STATUS(call));
}

static void flet_fail_saying(FletCall *call, const char *code, const char *format, ...) {
    if (flet_failed(call))
        return;
    FletLlvmText message = { NULL, 0 };
    fletllvm_say(&message, "'%s'", call->name);
    va_list values;
    va_start(values, format);
    fletllvm_say_list(&message, format, values);
    va_end(values);
    fletllvm_fail_with(FLET_STATUS(call), code, message.text);
}

void flet_fail(FletCall *call, const char *code, const char *message) {
    FrogletStatus *status = FLET_STATUS(call);
    if (froglet_failed(status))
        return;
    /* The code comes from the other side, an exception's name for one: the Error owns its texts. */
    FrogletValue parts[2];
    parts[0] = froglet_text_from_utf8((const uint8_t *)code, strlen(code), status);
    parts[1] = froglet_text_from_utf8((const uint8_t *)message, strlen(message), status);
    FrogletValue error = froglet_null();
    if (!froglet_failed(status))
        fletllvm_create_error(parts, 2, &error, status);
    if (!froglet_failed(status))
        fletllvm_throw(&error, status);
    froglet_release(&error);
    froglet_release(&parts[0]);
    froglet_release(&parts[1]);
}

/* From here on the runtime knows what an object of another language answers, and where a failure there came from: a program that
 * has met neither holds none of that code. */
static const FletDynamic flet_dynamic_members;
static void flet_meet(void);

/* Constructors and callback table growth are rare. Block contenders
 * instead of spinning while another worker allocates a block. A private
 * single-threaded module already serializes both under the entry lock. */
#if defined(FROGLET_RT_PRIVATE) && !defined(FROGLET_RT_WORKERS)
static void flet_registry_lock(void) {}
static void flet_registry_unlock(void) {}
#elif defined(_WIN32)
static SRWLOCK flet_registry = SRWLOCK_INIT;
static void flet_registry_lock(void) { AcquireSRWLockExclusive(&flet_registry); }
static void flet_registry_unlock(void) { ReleaseSRWLockExclusive(&flet_registry); }
#else
#include <pthread.h>
static pthread_mutex_t flet_registry = PTHREAD_MUTEX_INITIALIZER;
static void flet_registry_lock(void) { pthread_mutex_lock(&flet_registry); }
static void flet_registry_unlock(void) { pthread_mutex_unlock(&flet_registry); }
#endif

/* The last failure that said where it came from. An Error that ends the program is told to be that one by its message. */
static FLET_OWN char flet_where[1024];
static FLET_OWN char flet_where_message[256];

void flet_say_where(FletCall *call, const char *where) {
    const FrogletStatus *status = FLET_STATUS(call);
    flet_meet();
    snprintf(flet_where, sizeof flet_where, "%s", where);
    snprintf(flet_where_message, sizeof flet_where_message, "%s", status->message != NULL ? status->message : "");
}

/* The exit that the last SystemExit asked for, and its text. */
static FLET_OWN bool flet_asks_exit;
static FLET_OWN int32_t flet_exit;
static FLET_OWN char flet_exit_text[1024];

void flet_say_exit(FletCall *call, int32_t exit, const char *text) {
    char none[] = "";
    flet_say_where(call, none);
    flet_asks_exit = true;
    flet_exit = exit;
    snprintf(flet_exit_text, sizeof flet_exit_text, "%s", text != NULL ? text : "");
}

/* Whether the Error that ends the program is that one: says its text, and gives its status in `*exit`. */
static bool flet_exits(const FrogletStatus *status, int *exit) {
    const char *message = status->message != NULL ? status->message : "";
    if (!flet_asks_exit || strcmp(status->code, "SystemExit") != 0 || strncmp(message, flet_where_message, sizeof flet_where_message - 1) != 0)
        return false;
    fflush(stdout);
    if (flet_exit_text[0] != '\0')
        fprintf(stderr, "%s\n", flet_exit_text);
    *exit = (int)((uint32_t)flet_exit & 0xFF);
    return true;
}

static void flet_show_where(const FrogletStatus *status) {
    const char *message = status->message != NULL ? status->message : "";
    if (flet_where[0] != '\0' && strncmp(message, flet_where_message, sizeof flet_where_message - 1) == 0)
        fprintf(stderr, "  %s\n", flet_where);
}

void flet_fail_count(FletCall *call, size_t count, const char *type) {
    flet_fail_saying(call, "FLET2005", " was given a list of %lld elements, more than its count, a '%s', can hold.", (long long)count, type);
}

static FletLent *flet_lend(FletCall *call, size_t size) {
    if (flet_failed(call))
        return NULL;
    FletLent *lent = (FletLent *)calloc(1, sizeof *lent + size);
    if (lent == NULL) {
        froglet_fail(FLET_STATUS(call), FROGLET_OUT_OF_MEMORY, "Out of memory.");
        return NULL;
    }
    lent->next = (FletLent *)call->lent;
    call->lent = lent;
    return lent;
}

void *flet_room(FletCall *call, size_t size) {
    FletLent *lent = flet_lend(call, size == 0 ? 1 : size);
    return lent == NULL ? NULL : (void *)(lent + 1);
}

/* A stop with a message: nothing of the program can go on from here. */
static void flet_stop(const char *code, const char *name, const char *reason) {
    fflush(stdout);
    fprintf(stderr, "%s%s: '%s' %s\n", fletllvm_failure_mark, code, name, reason);
    fflush(stderr);
    abort();
}

/* Zeros first, where a text without its last zero ends. */
static unsigned char flet_guard_at(size_t place) {
    return place < 8 ? 0 : 0xA5;
}

void flet_set_guard(void *guard) {
    for (size_t k = 0; k < FLET_GUARD; k++)
        ((unsigned char *)guard)[k] = flet_guard_at(k);
}

void flet_check_guard(FletCall *call, const void *guard, const char *parameter) {
    size_t k = 0;
    while (k < FLET_GUARD && ((const unsigned char *)guard)[k] == flet_guard_at(k))
        k++;
    if (k == FLET_GUARD)
        return;
    char reason[512];
    snprintf(reason, sizeof reason, "wrote past the end of '%s', in memory that is not its own: it leads to more values than the program gave. "
        "Say in the header how many, or write a C function that takes their count.", parameter);
    flet_stop("FLET3105", call->name, reason);
}

void *flet_items(FletCall *call, size_t count, size_t size) {
    if (count > (SIZE_MAX / 2 - FLET_GUARD) / size) {
        froglet_fail(FLET_STATUS(call), FROGLET_OUT_OF_MEMORY, "Out of memory.");
        return NULL;
    }
    char *items = (char *)flet_room(call, count * size + FLET_GUARD);
    if (items != NULL)
        flet_set_guard(items + count * size);
    return items;
}

void flet_check_items(FletCall *call, const void *items, size_t size, const char *parameter) {
    if (items != NULL)
        flet_check_guard(call, (const char *)items + size, parameter);
}

/* A block that stays, before its content: one for each content, so that a text given a thousand times is kept once. */
typedef struct FletStay {
    struct FletStay *next;
    uint64_t hash;
    size_t size;
    size_t padding;
} FletStay;

static FletStay **flet_stays = NULL;
static size_t flet_stays_room = 0, flet_stays_count = 0;
static char flet_stays_lock = 0;

static FletStay *flet_find_stay(const void *data, size_t size, uint64_t hash) {
    FletStay *stay = flet_stays_room == 0 ? NULL : flet_stays[hash & (flet_stays_room - 1)];
    while (stay != NULL && (stay->hash != hash || stay->size != size || memcmp(stay + 1, data, size) != 0))
        stay = stay->next;
    return stay;
}

static FletStay *flet_make_stay(const void *data, size_t size, uint64_t hash) {
    if (flet_stays_count >= flet_stays_room) {
        size_t room = flet_stays_room == 0 ? 64 : flet_stays_room * 2;
        FletStay **larger = (FletStay **)calloc(room, sizeof *larger);
        if (larger == NULL)
            return NULL;
        for (size_t k = 0; k < flet_stays_room; k++) {
            for (FletStay *stay = flet_stays[k], *next; stay != NULL; stay = next) {
                next = stay->next;
                stay->next = larger[stay->hash & (room - 1)];
                larger[stay->hash & (room - 1)] = stay;
            }
        }
        free(flet_stays);
        flet_stays = larger;
        flet_stays_room = room;
    }
    FletStay *made = (FletStay *)malloc(sizeof *made + size);
    if (made == NULL)
        return NULL;
    memcpy(made + 1, data, size);
    made->hash = hash;
    made->size = size;
    made->next = flet_stays[hash & (flet_stays_room - 1)];
    flet_stays[hash & (flet_stays_room - 1)] = made;
    flet_stays_count++;
    return made;
}

void *flet_stay(FletCall *call, const void *data, size_t size) {
    if (flet_failed(call) || data == NULL)
        return NULL;
    uint64_t hash = 14695981039346656037u;
    for (size_t k = 0; k < size; k++)
        hash = (hash ^ ((const unsigned char *)data)[k]) * 1099511628211u;
    hash ^= hash >> 32;
    while (__atomic_test_and_set(&flet_stays_lock, __ATOMIC_ACQUIRE))
        ;
    FletStay *stay = flet_find_stay(data, size, hash);
    if (stay == NULL)
        stay = flet_make_stay(data, size, hash);
    __atomic_clear(&flet_stays_lock, __ATOMIC_RELEASE);
    if (stay == NULL)
        froglet_fail(FLET_STATUS(call), FROGLET_OUT_OF_MEMORY, "Out of memory.");
    return stay == NULL ? NULL : (void *)(stay + 1);
}

void *flet_give_away(FletCall *call, const void *data, size_t size) {
    void *made = data == NULL ? NULL : malloc(size == 0 ? 1 : size);
    if (made != NULL)
        memcpy(made, data, size);
    else if (data != NULL)
        froglet_fail(FLET_STATUS(call), FROGLET_OUT_OF_MEMORY, "Out of memory.");
    return made;
}

/* The virtual machine's message for a value that is not of its contract. */
static void flet_misfit(FletCall *call, const FletValue *value, const char *type) {
    flet_fail_saying(call, "FLET2005", " expects '%s', but received '%s'.", type,
        fletllvm_runtime_type_name(FLET_MODULE(call), &FLET_VALUE(value)));
}

static void flet_drop_all(FletValue *values, int64_t count) {
    for (int64_t k = 0; k < count; k++)
        flet_drop(&values[k]);
}

/* ── Values read ── */

int64_t flet_to_int(FletCall *call, const FletValue *value, char letter) {
    FletLlvmSlot slot = { 0 };
    FrogletValue given = FLET_VALUE(value);
    if (flet_failed(call))
        return 0;
    if (given.kind != FROGLET_INTEGER) {
        flet_misfit(call, value, fletllvm_scalar_name(letter));
        return 0;
    }
    if (!fletllvm_scalar_out(letter, given, &slot)) {
        flet_fail_saying(call, "FLET2005", " expects '%s', but received %lld, outside its range.", fletllvm_scalar_name(letter),
            (long long)froglet_as_i64(given));
        return 0;
    }
    return froglet_as_i64(given);
}

void flet_fail_bits(FletCall *call, const FletValue *value, const char *field) {
    if (!flet_failed(call))
        flet_fail_saying(call, "FLET2005", " was given %lld for '%s', whose bits do not hold it.", (long long)froglet_as_i64(FLET_VALUE(value)), field);
}

double flet_to_real(FletCall *call, const FletValue *value) {
    FrogletValue given = FLET_VALUE(value);
    if (flet_failed(call))
        return 0;
    if (given.kind != FROGLET_FLOAT && given.kind != FROGLET_INTEGER) {
        flet_misfit(call, value, "Float");
        return 0;
    }
    return fletllvm_real_of(given);
}

float flet_to_single(FletCall *call, const FletValue *value) {
    double given = flet_to_real(call, value);
    if (!fletllvm_fits_single(given))
        flet_fail_saying(call, "FLET2005", " expects 'Float32', but received %g, outside its range.", given);
    return flet_failed(call) ? 0 : (float)given;
}

bool flet_to_bool(FletCall *call, const FletValue *value) {
    FrogletValue given = FLET_VALUE(value);
    if (flet_failed(call))
        return false;
    if (given.kind != FROGLET_BOOL) {
        flet_misfit(call, value, "Bool");
        return false;
    }
    return froglet_as_bool(given);
}

/* A String's UTF-8 and its length, U+0000 included; NULL when out of memory. */
static char *flet_utf8_of(FrogletValue text, size_t *length) {
    const FrogletString *cells = froglet_as_text(text);
    char *utf8 = froglet_text_to_cstr(cells);
    *length = utf8 == NULL ? 0 : (size_t)fletllvm_utf8_length(cells, 0, cells->length, NULL);
    return utf8;
}

const char *flet_to_bytes(FletCall *call, const FletValue *value, size_t *length) {
    FrogletValue given = FLET_VALUE(value);
    *length = 0;
    if (flet_failed(call) || given.kind == FROGLET_NULL)
        return NULL;
    if (given.kind != FROGLET_STRING) {
        flet_misfit(call, value, "String");
        return NULL;
    }
    size_t size = 0;
    char *text = flet_utf8_of(given, &size);
    char *lent = text == NULL ? NULL : call->stays ? (char *)flet_stay(call, text, size + 1) : (char *)flet_room(call, size + 1);
    if (lent != NULL) {
        if (!call->stays)
            memcpy(lent, text, size);
        *length = size;
    } else if (text == NULL) {
        froglet_fail(FLET_STATUS(call), FROGLET_OUT_OF_MEMORY, "Out of memory.");
    }
    free(text);
    return lent;
}

const char *flet_to_text(FletCall *call, const FletValue *value) {
    size_t length;
    const char *text = flet_to_bytes(call, value, &length);
    if (text != NULL && strlen(text) != length) {
        flet_fail_saying(call, "FLET2005", " was given a String containing U+0000, which a C string cannot hold; pass the bytes as a "
            "List<UInt8> instead.");
        return NULL;
    }
    return text;
}

void flet_to_characters(FletCall *call, const FletValue *value, char *to, size_t size) {
    memset(to, 0, size);
    const char *text = flet_to_text(call, value);
    if (text == NULL)
        return;
    if (strlen(text) >= size)
        flet_fail_saying(call, "FLET2005", " has room for %lld bytes of text, and was given %lld.", (long long)size - 1, (long long)strlen(text));
    else
        memcpy(to, text, strlen(text));
}

void *flet_to_address(FletCall *call, const FletValue *value) {
    FrogletValue given = FLET_VALUE(value);
    if (flet_failed(call) || given.kind == FROGLET_NULL)
        return NULL;
    if (given.kind != FROGLET_INTEGER) {
        flet_misfit(call, value, "Pointer");
        return NULL;
    }
    return (void *)(intptr_t)froglet_as_i64(given);
}

bool flet_is_null(const FletValue *value) {
    return value->kind == FROGLET_NULL;
}

FletKind flet_kind(const FletValue *value) {
    FrogletValue given = FLET_VALUE(value);
    switch (given.kind) {
    case FROGLET_NULL: return FLET_IS_NULL;
    case FROGLET_BOOL: return FLET_IS_BOOL;
    case FROGLET_INTEGER: return FLET_IS_INT;
    case FROGLET_FLOAT: return FLET_IS_REAL;
    case FROGLET_STRING: return FLET_IS_TEXT;
    case FROGLET_LIST: return FLET_IS_LIST;
    case FROGLET_SET: return FLET_IS_SET;
    case FROGLET_MAP: return FLET_IS_MAP;
    case FROGLET_RECORD: return FLET_IS_RECORD;
    case FROGLET_ENUM: return FLET_IS_ENUM;
    case FROGLET_FUNCTION: return FLET_IS_FUNCTION;
    case FROGLET_ERROR: return FLET_IS_ERROR;
    case FROGLET_OBJECT: return froglet_is_error_value(given) ? FLET_IS_ERROR : FLET_IS_OBJECT;
    default: return FLET_IS_OTHER;
    }
}

int32_t flet_number(FletCall *call, const FletValue *value) {
    FletLlvmModule *module = FLET_MODULE(call);
    FrogletValue given = FLET_VALUE(value);
    if (given.kind == FROGLET_RECORD) {
        for (int32_t k = 0; k < module->record_count; k++) {
            if (froglet_definition_of(froglet_as_record(given)) == &module->records[k].rt_def)
                return k;
        }
    } else if (given.kind == FROGLET_ENUM) {
        const FrogletRecordDef *definition = froglet_definition_of(froglet_as_record(given));
        for (int32_t k = 0; k < module->enum_count; k++) {
            const FletLlvmEnumDesc *of = &module->enums[k];
            if (definition >= of->variant_defs && definition < of->variant_defs + of->variant_count)
                return k;
        }
    } else if (given.kind == FROGLET_OBJECT) {
        FletLlvmClassDesc *found = fletllvm_class_of(froglet_class_of(froglet_as_object(given)));
        for (int32_t k = 0; k < module->class_count; k++) {
            if (found == &module->classes[k])
                return k;
        }
        return -1;
    }
    return -1;
}

bool flet_extends(FletCall *call, int32_t klass, int32_t base) {
    FletLlvmModule *module = FLET_MODULE(call);
    while (klass >= 0 && klass < module->class_count && klass != base)
        klass = module->classes[klass].base_id;
    return klass >= 0 && klass == base;
}

const char *flet_type_name(FletCall *call, const FletValue *value) {
    return fletllvm_runtime_type_name(FLET_MODULE(call), &FLET_VALUE(value));
}

bool flet_is_record(FletCall *call, const FletValue *value, int32_t record) {
    FletLlvmModule *module = FLET_MODULE(call);
    if (flet_failed(call))
        return false;
    FrogletValue given = FLET_VALUE(value);
    if (record < 0 || record >= module->record_count || given.kind != FROGLET_RECORD ||
            froglet_definition_of(froglet_as_record(given)) != &module->records[record].rt_def) {
        flet_misfit(call, value, record >= 0 && record < module->record_count ? module->records[record].name : "record");
        return false;
    }
    return true;
}

FletValue flet_field(const FletValue *record, int32_t index) {
    FletValue out;
    flet_put(&out, froglet_record_part(froglet_as_record(FLET_VALUE(record)), index));
    return out;
}

static FrogletList *flet_list_of(FletCall *call, const FletValue *value) {
    if (flet_failed(call))
        return NULL;
    if (value->kind != FROGLET_LIST) {
        flet_misfit(call, value, "List");
        return NULL;
    }
    return froglet_as_list(FLET_VALUE(value));
}

size_t flet_count(FletCall *call, const FletValue *list) {
    FrogletList *given = flet_list_of(call, list);
    return given == NULL ? 0 : (size_t)given->count;
}

bool flet_has_count(FletCall *call, const FletValue *list, int64_t count) {
    FrogletList *given = flet_list_of(call, list);
    if (given != NULL && given->count != count)
        flet_fail_saying(call, "FLET2005", " takes a list of %lld elements, and was given %lld.", (long long)count, (long long)given->count);
    return !flet_failed(call);
}

/* A list the other side is given holds values of any kind, or bytes: Kinds.spill sees that no list held otherwise goes there. */
static FrogletValue *flet_values_of(FletCall *call, FrogletList *list) {
    if (list->definition->holds_references == 1)
        return (FrogletValue *)list->items;
    flet_fail_saying(call, "FLET9001", " was given a list that holds its elements in a way it does not read.");
    return NULL;
}

FletValue flet_item(FletCall *call, const FletValue *list, int64_t index) {
    FletValue out;
    FrogletList *given = flet_list_of(call, list);
    flet_put(&out, froglet_null());
    if (given == NULL || index < 0 || index >= given->count)
        return out;
    if (fletllvm_holds_bytes(given)) {
        flet_put(&out, froglet_from_i64(((const uint8_t *)given->items)[index]));
        return out;
    }
    const FrogletValue *values = flet_values_of(call, given);
    if (values != NULL)
        flet_put(&out, values[index]);
    return out;
}

/* The key and the value of entry `slot`, borrowed. */
static FrogletValue flet_key_of(const FrogletMap *map, int64_t slot) {
    return froglet_entry_part_boxed(map->definition->key_kind, froglet_map_entry(map, slot) + map->definition->key_offset);
}

static FrogletValue flet_value_of(const FrogletMap *map, int64_t slot) {
    return froglet_entry_part_boxed(map->definition->value_kind, froglet_map_entry(map, slot) + map->definition->value_offset);
}

FletValue flet_set_items(FletCall *call, const FletValue *set) {
    FletValue out;
    flet_put(&out, froglet_null());
    if (flet_failed(call))
        return out;
    if (set->kind != FROGLET_SET) {
        flet_misfit(call, set, "Set");
        return out;
    }
    FrogletMap *given = froglet_as_map(FLET_VALUE(set));
    FrogletValue made = froglet_list_new(&fletllvm_any_list_def, given->count, FLET_STATUS(call));
    for (int64_t k = 0; !flet_failed(call) && k < given->count; k++) {
        fletllvm_list_append_val(froglet_as_list(made), flet_key_of(given, froglet_map_iteration_slot(given, k)), FLET_STATUS(call));
    }
    flet_put(&out, made);
    return out;
}

int32_t flet_is_variant(FletCall *call, const FletValue *value, int32_t enumeration) {
    FletLlvmModule *module = FLET_MODULE(call);
    if (flet_failed(call))
        return -1;
    FrogletValue given = FLET_VALUE(value);
    if (enumeration >= 0 && enumeration < module->enum_count && given.kind == FROGLET_ENUM) {
        const FletLlvmEnumDesc *of = &module->enums[enumeration];
        const FrogletRecordDef *definition = froglet_definition_of(froglet_as_record(given));
        if (definition >= of->variant_defs && definition < of->variant_defs + of->variant_count)
            return (int32_t)(definition - of->variant_defs);
    }
    flet_misfit(call, value, enumeration >= 0 && enumeration < module->enum_count ? module->enums[enumeration].name : "enum");
    return -1;
}

bool flet_next_entry(FletCall *call, const FletValue *map, int64_t *at, FletValue *key, FletValue *value) {
    if (flet_failed(call))
        return false;
    if (map->kind != FROGLET_MAP) {
        flet_misfit(call, map, "Map");
        return false;
    }
    FrogletMap *given = froglet_as_map(FLET_VALUE(map));
    if (*at >= given->count)
        return false;
    int64_t slot = froglet_map_iteration_slot(given, *at);
    flet_put(key, flet_key_of(given, slot));
    flet_put(value, flet_value_of(given, slot));
    *at += 1;
    return true;
}

int64_t flet_size(const FletValue *value) {
    return value->kind == FROGLET_LIST ? froglet_as_list(FLET_VALUE(value))->count
        : value->kind == FROGLET_SET || value->kind == FROGLET_MAP ? froglet_as_map(FLET_VALUE(value))->count : 0;
}

int64_t flet_collection_state(const FletValue *value, int32_t *version) {
    if (value->kind == FROGLET_LIST) {
        const FrogletList *list = froglet_as_list(FLET_VALUE(value));
        *version = list->version;
        return list->count;
    }
    if (value->kind == FROGLET_SET || value->kind == FROGLET_MAP) {
        const FrogletMap *map = froglet_as_map(FLET_VALUE(value));
        *version = map->version;
        return map->count;
    }
    /* Leave type errors to flet_count / flet_next_entry. */
    *version = 0;
    return 0;
}

void flet_fail_changed(FletCall *call, const FletValue *value) {
    flet_fail_saying(call, "FLET2005", " was given a %s that the program changed while it was read: give it a copy.",
        value->kind == FROGLET_LIST ? "List" : value->kind == FROGLET_SET ? "Set" : "Map");
}

/* The same lists and sets as those of the program, under other addresses. */
static const FrogletListDef flet_tuple_def = { "List<Any>", FROGLET_INTEGER, sizeof(FrogletValue), NULL, true, true };
static const FrogletListDef flet_bytes_def = { "List<Any>", FROGLET_INTEGER, sizeof(FrogletValue), NULL, true, true };
static const FrogletMapDef flet_frozen_def = FLETLLVM_TABLE("Set<Any>", FROGLET_MAP_ANY, 8, 16, FROGLET_NULL, 0, true);

void flet_set_origin(FletValue *value, FletOrigin origin) {
    if (value->kind == FROGLET_LIST && froglet_as_list(FLET_VALUE(value))->definition->holds_references == 1 && (origin == FLET_FROM_TUPLE || origin == FLET_FROM_BYTES))
        froglet_as_list(FLET_VALUE(value))->definition = origin == FLET_FROM_TUPLE ? &flet_tuple_def : &flet_bytes_def;
    else if (value->kind == FROGLET_SET && origin == FLET_FROM_FROZEN)
        froglet_as_map(FLET_VALUE(value))->definition = &flet_frozen_def;
}

FletOrigin flet_origin(const FletValue *value) {
    if (value->kind == FROGLET_SET)
        return froglet_as_map(FLET_VALUE(value))->definition == &flet_frozen_def ? FLET_FROM_FROZEN : FLET_FROM_LIST;
    if (value->kind != FROGLET_LIST)
        return FLET_FROM_LIST;
    const FrogletList *list = froglet_as_list(FLET_VALUE(value));
    if (list->definition == &flet_tuple_def)
        return FLET_FROM_TUPLE;
    if (fletllvm_holds_bytes(list))
        return FLET_FROM_BYTES;
    /* The program may have put something else in it since. */
    bool holds_bytes = list->definition == &flet_bytes_def;
    for (int64_t k = 0; holds_bytes && k < list->count; k++) {
        FrogletValue item = ((const FrogletValue *)list->items)[k];
        holds_bytes = item.kind == FROGLET_INTEGER && froglet_as_i64(item) >= 0 && froglet_as_i64(item) <= 255;
    }
    return holds_bytes ? FLET_FROM_BYTES : FLET_FROM_LIST;
}

/* How many functions of the program this thread's other side may call now: one of them may change a list that is lent. */
static FLET_OWN uint32_t flet_kept_live = 0;

static void *flet_lend_list(FletCall *call, const FletValue *list, char letter, int64_t exact, size_t *count, bool written) {
    if (count != NULL)
        *count = 0;
    FrogletList *given = flet_list_of(call, list);
    if (given == NULL || (exact >= 0 && !flet_has_count(call, list, exact)))
        return NULL;
    if (count != NULL)
        *count = (size_t)given->count;
    if (given->count == 0 && !written)
        return NULL;
    if (letter == 'h' && fletllvm_holds_bytes(given) && !written && flet_kept_live == 0)
        return given->items;
    if (!fletllvm_holds_bytes(given) && flet_values_of(call, given) == NULL)
        return NULL;
    char *numbers = (char *)flet_items(call, (size_t)given->count, fletllvm_scalar_width(letter));
    if (numbers == NULL)
        return NULL;
    int64_t misfit = fletllvm_elements_out(letter, given, numbers);
    if (misfit >= 0) {
        FletValue element = flet_item(call, list, misfit);
        FrogletStatus showing = FROGLET_OK;
        FrogletValue shown = froglet_text_display_value(FLET_VALUE(&element), &showing);
        char *text = showing.code == NULL && shown.kind == FROGLET_STRING ? froglet_text_to_cstr(froglet_as_text(shown)) : NULL;
        flet_fail_saying(call, "FLET2005", " was given a 'List<%s>' whose element %lld is %s, outside its C type.",
            fletllvm_scalar_name(letter), (long long)misfit, text != NULL ? text : "?");
        free(text);
        froglet_release(&shown);
        return NULL;
    }
    return numbers;
}

void *flet_lend_numbers(FletCall *call, const FletValue *list, char letter, int64_t exact, size_t *count) {
    return flet_lend_list(call, list, letter, exact, count, false);
}

void *flet_lend_written(FletCall *call, const FletValue *list, char letter, int64_t exact, size_t *count) {
    return flet_lend_list(call, list, letter, exact, count, true);
}

static void flet_fail_range(FletCall *call) {
    flet_fail_saying(call, FROGLET_OVERFLOW, " gave a number above Int64.MaxValue, which an Int cannot hold.");
}

void flet_take_numbers(FletCall *call, const FletValue *list, char letter, const void *numbers, size_t count) {
    FrogletList *given = flet_list_of(call, list);
    if (given == NULL || numbers == NULL || numbers == (const void *)given->items || (!fletllvm_holds_bytes(given) && flet_values_of(call, given) == NULL))
        return;
    if (!fletllvm_elements_in(letter, given, (const char *)numbers, (int64_t)count))
        flet_fail_range(call);
}

void flet_take_written(FletCall *call, const FletValue *list, char letter, const void *numbers, size_t count, const char *parameter) {
    /* A list lent as it is has no guard. */
    if (list->kind != FROGLET_LIST || froglet_as_list(FLET_VALUE(list))->items != numbers)
        flet_check_items(call, numbers, count * fletllvm_scalar_width(letter), parameter);
    flet_take_numbers(call, list, letter, numbers, count);
}

void flet_same_count(FletCall *call, size_t count, size_t other) {
    if (count != other)
        flet_fail_saying(call, "FLET2005", " takes lists of the same length, and was given %lld and %lld.", (long long)count, (long long)other);
}

void flet_has_room(FletCall *call, size_t count, int64_t needed, const char *parameter) {
    if (needed > (int64_t)count)
        flet_fail_saying(call, "FLET2005", " may write %lld elements in '%s', and was given a list of %lld.", (long long)needed, parameter, (long long)count);
}

void flet_put_item(FletCall *call, const FletValue *list, int64_t index, FletValue *item) {
    FrogletList *given = flet_list_of(call, list);
    FrogletValue *values = given != NULL && index < given->count && !fletllvm_holds_bytes(given) ? flet_values_of(call, given) : NULL;
    if (values != NULL) {
        FrogletValue before = values[index];
        values[index] = FLET_VALUE(item);
        given->version++;
        froglet_release(&before);
    } else {
        flet_drop(item);
    }
}

void flet_refill_list(FletCall *call, const FletValue *list, FletValue *items, int64_t count) {
    FrogletList *given = flet_list_of(call, list);
    if (given != NULL) {
        if (given->count > 0)
            fletllvm_list_cut(given, 0, FLET_STATUS(call));
        for (int64_t k = 0; k < count && !flet_failed(call); k++)
            fletllvm_list_append_val(given, FLET_VALUE(&items[k]), FLET_STATUS(call));
    }
    flet_drop_all(items, count);
}

static bool flet_is_ref(const FletValue *value) {
    FrogletValue given = FLET_VALUE(value);
    return given.kind == FROGLET_OBJECT && froglet_class_of(froglet_as_object(given)) == &fletllvm_ref_class_def;
}

FletValue flet_load_ref(FletCall *call, const FletValue *ref) {
    FletValue out;
    flet_put(&out, froglet_null());
    if (flet_failed(call))
        return out;
    if (!flet_is_ref(ref)) {
        flet_fail_saying(call, "FLET2007", " requires a ref argument.");
        return out;
    }
    FrogletValue held = froglet_null();
    fletllvm_ref_load(FLET_MODULE(call), &FLET_VALUE(ref), &held, FLET_STATUS(call));
    flet_put(&out, held);
    return out;
}

void flet_store_ref(FletCall *call, const FletValue *ref, FletValue *value) {
    if (!flet_failed(call) && flet_is_ref(ref))
        fletllvm_ref_store(FLET_MODULE(call), &FLET_VALUE(ref), &FLET_VALUE(value), FLET_STATUS(call));
    flet_drop(value);
}

void flet_drop(FletValue *value) {
    froglet_release((FrogletValue *)(void *)value);
}

FletValue flet_hold_value(const FletValue *value) {
    FletValue out;
    flet_put(&out, froglet_retain(FLET_VALUE(value)));
    return out;
}

/* ── Values made ── */

void flet_give_null(FletValue *to) {
    flet_put(to, froglet_null());
}

void flet_give_bool(FletValue *to, bool value) {
    flet_put(to, froglet_from_bool(value));
}

void flet_give_int(FletValue *to, int64_t value) {
    flet_put(to, froglet_from_i64(value));
}

void flet_give_unsigned(FletCall *call, FletValue *to, uint64_t value) {
    if (value > (uint64_t)INT64_MAX)
        flet_fail_range(call);
    flet_put(to, froglet_from_i64((int64_t)value));
}

void flet_give_real(FletValue *to, double value) {
    flet_put(to, froglet_from_f64(value));
}

void flet_give_bytes(FletCall *call, FletValue *to, const char *text, size_t length) {
    flet_put(to, froglet_null());
    if (text != NULL && !flet_failed(call))
        flet_put(to, froglet_text_from_utf8((const uint8_t *)text, length, FLET_STATUS(call)));
}

void flet_give_text(FletCall *call, FletValue *to, const char *text) {
    flet_give_bytes(call, to, text, text == NULL ? 0 : strlen(text));
}

void flet_give_text_of(FletCall *call, FletValue *to, const char *text, int64_t length) {
    flet_give_bytes(call, to, text, text == NULL ? 0 : length < 0 ? strlen(text) : (size_t)length);
}

void flet_give_text_within(FletCall *call, FletValue *to, const char *text, int64_t length) {
    const void *zero = text == NULL || length <= 0 ? NULL : memchr(text, 0, (size_t)length);
    flet_give_text_of(call, to, text, zero == NULL ? length : (const char *)zero - text);
}

void flet_not_null(FletCall *call, const void *given) {
    if (given == NULL)
        flet_fail_saying(call, "FLET3111", " gave NULL, and its header says that it never does.");
}

void flet_give_characters(FletCall *call, FletValue *to, const char *text, size_t size) {
    size_t length = 0;
    while (length < size && text[length] != '\0')
        length++;
    flet_give_bytes(call, to, text, length);
}

void flet_give_address(FletValue *to, const void *address) {
    flet_put(to, address == NULL ? froglet_null() : froglet_from_i64((int64_t)(intptr_t)address));
}

void flet_give_list(FletCall *call, FletValue *to, FletValue *items, int64_t count) {
    FrogletValue made = froglet_null();
    if (!flet_failed(call) && count > INT32_MAX)
        froglet_fail(FLET_STATUS(call), FROGLET_OUT_OF_MEMORY, "Out of memory.");
    if (!flet_failed(call))
        fletllvm_create_list((const FrogletValue *)(const void *)items, (int32_t)count, &made, FLET_STATUS(call));
    flet_drop_all(items, count);
    flet_put(to, made);
}

void flet_give_numbers(FletCall *call, FletValue *to, char letter, const void *numbers, size_t count) {
    flet_put(to, froglet_null());
    if (flet_failed(call))
        return;
    FrogletValue made = froglet_list_new(&fletllvm_any_list_def, (int64_t)count, FLET_STATUS(call));
    if (flet_failed(call))
        return;
    FrogletList *list = froglet_as_list(made);
    for (size_t k = 0; k < count; k++)
        ((FrogletValue *)list->items)[k] = froglet_null();
    list->count = (int64_t)count;
    if (count > 0 && !fletllvm_elements_in(letter, list, (const char *)numbers, (int64_t)count))
        flet_fail_range(call);
    flet_put(to, made);
}

void flet_give_set(FletCall *call, FletValue *to, FletValue *items, int64_t count) {
    FrogletValue made = froglet_null();
    if (!flet_failed(call))
        made = fletllvm_new_map(&fletllvm_tables[FLETLLVM_SET_FORM], FLET_STATUS(call));
    for (int64_t k = 0; k < count && !flet_failed(call); k++)
        fletllvm_map_store(froglet_as_map(made), FLET_VALUE(&items[k]), FLET_STATUS(call));
    flet_drop_all(items, count);
    flet_put(to, made);
}

void flet_give_map(FletCall *call, FletValue *to, FletValue *pairs, int64_t count) {
    FrogletValue made = froglet_null();
    if (!flet_failed(call))
        fletllvm_create_map((const FrogletValue *)(const void *)pairs, (int32_t)count, &made, FLET_STATUS(call));
    flet_drop_all(pairs, count * 2);
    flet_put(to, made);
}

void flet_give_record(FletCall *call, FletValue *to, int32_t record, FletValue *fields, int32_t count) {
    FrogletValue made = froglet_null();
    if (!flet_failed(call))
        fletllvm_make_record(FLET_MODULE(call), record, (const FrogletValue *)(const void *)fields, count, &made, FLET_STATUS(call));
    flet_drop_all(fields, count);
    flet_put(to, made);
}

void flet_give_variant(FletCall *call, FletValue *to, int32_t enumeration, int32_t variant, FletValue *parts, int32_t count) {
    FrogletValue made = froglet_null();
    if (!flet_failed(call))
        fletllvm_make_enum(FLET_MODULE(call), enumeration, variant, (const FrogletValue *)(const void *)parts, count, &made, FLET_STATUS(call));
    flet_drop_all(parts, count);
    flet_put(to, made);
}

void flet_give_error(FletCall *call, FletValue *to, const char *code, const char *message) {
    FrogletValue parts[2] = { froglet_null(), froglet_null() }, made = froglet_null();
    if (!flet_failed(call)) {
        parts[0] = froglet_text_from_utf8((const uint8_t *)code, strlen(code), FLET_STATUS(call));
        parts[1] = froglet_text_from_utf8((const uint8_t *)message, strlen(message), FLET_STATUS(call));
        fletllvm_create_error(parts, 2, &made, FLET_STATUS(call));
    }
    froglet_release(&parts[0]);
    froglet_release(&parts[1]);
    flet_put(to, made);
}

/* ── Objects of the other side ──
 * The address is in a cell of its own, counted: the instance's first field. Its class is the runtime's. */

typedef struct FletHeld {
    FrogletObject header;
    void *address;
    void (*release)(void *address);
    int32_t calls;      /* that use it now */
    bool manual;        /* let go by the program only */
    const FletOpen *open;   /* of one an Any holds, without an instance */
    const char *note;
} FletHeld;

/* That object's end can call the program, also while an Error of the program is on its way and lets go of what it passes: what the
 * program throws and catches there is not to take that Error's place, whose texts it holds. */
static void flet_let_go(FletHeld *held) {
    void *address = held->address;
    held->address = NULL;
    if (address == NULL || held->release == NULL)
        return;
    bool failed = flet_running != NULL && flet_failed(flet_running);
    FletLlvmThrown before = fletllvm_take_thrown();
    held->release(address);
    if (!failed && flet_running != NULL && flet_failed(flet_running))
        fletllvm_drop_thrown(before);
    else
        fletllvm_put_thrown_back(before);
}

/* The last use of the cell is gone. */
static void flet_release_held(FrogletObject *cell) {
    FletHeld *held = (FletHeld *)(void *)cell;
    if (!held->manual)
        flet_let_go(held);
}

static void flet_end_use(void *used) {
    FletHeld *held = (FletHeld *)used;
    held->calls--;
    FrogletValue value = froglet_null();
    value.kind = FROGLET_OBJECT;
    value.payload.reference = &held->header;
    froglet_release(&value);
}

static const FrogletMethod flet_held_methods[] = { (FrogletMethod)flet_release_held };
static const FrogletClassDef flet_held_class = {
    .name = "Foreign", .cell_size = sizeof(FletHeld), .methods = flet_held_methods, .order = FROGLET_CLASS_OF_FOREIGN,
    FROGLET_NUMBERED(FOREIGN)
};
static const FrogletClassDef flet_open_class;

/* A reader with a live cell uses a plain load of its definition. Publish
 * both classes before any worker obtains a cell. Never write the slots
 * again, including on later starts of the library. */
static void flet_meet(void) {
    if (__atomic_load_n(&flet_dynamic, __ATOMIC_ACQUIRE) != NULL)
        return;
#if defined(FROGLET_SHORT_CELLS)
    flet_registry_lock();
    if (__atomic_load_n(&flet_dynamic, __ATOMIC_RELAXED) != NULL) {
        flet_registry_unlock();
        return;
    }
    froglet_definitions[FROGLET_NUMBER_FOREIGN] = &flet_held_class;
    froglet_definitions[FROGLET_NUMBER_FOREIGN_OPEN] = &flet_open_class;
#endif
    __atomic_store_n(&flet_dynamic, &flet_dynamic_members, __ATOMIC_RELEASE);
#if defined(FROGLET_SHORT_CELLS)
    flet_registry_unlock();
#endif
}

/* A cell of one of these two classes, empty. */
static FrogletValue flet_new_held(const FrogletClassDef *klass, FrogletStatus *status) {
    flet_meet();
    FrogletValue made = froglet_object_new(klass, status);
    if (made.kind == FROGLET_OBJECT)
        memset((char *)froglet_as_object(made) + sizeof(FrogletObject), 0, sizeof(FletHeld) - sizeof(FrogletObject));
    return made;
}

/* The instance of class `klass` that `value` is, a class frog wrote whose first field holds the cell; or NULL. */
static FrogletObject *flet_holder_of(FletCall *call, const FletValue *value, int32_t klass) {
    FletLlvmModule *module = FLET_MODULE(call);
    if (flet_failed(call))
        return NULL;
    FrogletValue given = FLET_VALUE(value);
    FletLlvmClassDesc *found = given.kind == FROGLET_OBJECT ? fletllvm_class_of(froglet_class_of(froglet_as_object(given))) : NULL;
    while (klass >= 0 && found != NULL && found != &module->classes[klass])
        found = found->base_id >= 0 && found->base_id < module->class_count ? &module->classes[found->base_id] : NULL;
    if (found == NULL) {
        flet_misfit(call, value, klass >= 0 && klass < module->class_count ? module->classes[klass].name : "object");
        return NULL;
    }
    return froglet_as_object(given);
}

static FletHeld *flet_held_of(const FrogletObject *holder) {
    if (holder == NULL)
        return NULL;
    FrogletValue field = fletllvm_field(holder, 0);
    bool holds = field.kind == FROGLET_OBJECT && froglet_class_of(froglet_as_object(field)) == &flet_held_class;
    return holds ? (FletHeld *)(void *)froglet_as_object(field) : NULL;
}

void *flet_peek_held(FletCall *call, const FletValue *value, int32_t klass) {
    FletHeld *held = flet_held_of(flet_holder_of(call, value, klass));
    return held == NULL ? NULL : held->address;
}

void *flet_to_held(FletCall *call, const FletValue *value, int32_t klass) {
    if (flet_failed(call) || value->kind == FROGLET_NULL)
        return NULL;
    FletHeld *held = flet_held_of(flet_holder_of(call, value, klass));
    if (held == NULL || held->address == NULL) {
        flet_fail_saying(call, "FLET3107", " was given a '%s' that holds nothing: it was disposed, or never filled.",
            FLET_MODULE(call)->classes[klass].name);
        return NULL;
    }
    FletLent *more = NULL;
    if (call->used == (int32_t)(sizeof call->uses / sizeof call->uses[0])) {
        more = flet_lend(call, 0);
        if (more == NULL)
            return NULL;
        more->held = held;
    } else {
        call->uses[call->used++] = held;
    }
    held->calls++;
    held->header.references++;
    return held->address;
}

/* What the call uses already, for one that lets it go: more calls than this one do. */
static bool flet_is_busy(FletCall *call, const FletHeld *held, int32_t own) {
    if (held->calls <= own)
        return false;
    flet_fail(call, "FLET3109", "this object is used by a call that runs now: it can be let go after it.");
    return true;
}

void *flet_take_held(FletCall *call, const FletValue *value, int32_t klass) {
    void *address = flet_to_held(call, value, klass);
    if (address == NULL)
        return NULL;
    FletHeld *held = flet_held_of(flet_holder_of(call, value, klass));
    if (flet_is_busy(call, held, 1))
        return NULL;
    held->address = NULL;
    return address;
}

void *flet_replace_held(FletCall *call, const FletValue *value, int32_t klass) {
    FletHeld *held = flet_held_of(flet_holder_of(call, value, klass));
    if (held == NULL || held->address == NULL || flet_is_busy(call, held, 0))
        return NULL;
    return flet_to_held(call, value, klass);
}

/* The cell that holds `address`, null for NULL and when it cannot be made: what it leads to is then let go. */
static FrogletValue flet_cell_of(FletCall *call, void *address, void (*release)(void *address), bool manual) {
    if (address == NULL)
        return froglet_null();
    FrogletValue made = flet_new_held(&flet_held_class, FLET_STATUS(call));
    if (made.kind != FROGLET_OBJECT || flet_failed(call)) {
        if (release != NULL)
            release(address);
        return froglet_null();
    }
    FletHeld *held = (FletHeld *)(void *)froglet_as_object(made);
    held->address = address;
    held->release = release;
    held->manual = manual;
    return made;
}

static void flet_hold_in(FletCall *call, FrogletObject *holder, void *address, void (*release)(void *address), bool manual) {
    FletHeld *known = flet_held_of(holder);
    if (known != NULL)
        known->address = NULL;
    FrogletValue made = flet_cell_of(call, address, release, manual);
    if (made.kind == FROGLET_OBJECT || address == NULL)
        fletllvm_field_move(holder, 0, made);
}

void flet_hold(FletCall *call, const FletValue *value, void *address, void (*release)(void *address)) {
    /* What C left there is kept even when a function of the program failed meanwhile; what it left alone stays as it is. */
    FrogletStatus quiet = FROGLET_OK;
    FletCall aside = *call;
    aside.status = &quiet;
    FrogletObject *holder = flet_holder_of(&aside, value, -1);
    FletHeld *known = flet_held_of(holder);
    if (holder == NULL && address != NULL && release != NULL)
        release(address);
    else if (holder != NULL && (known == NULL ? NULL : known->address) != address)
        flet_hold_in(&aside, holder, address, release, true);
    if (froglet_failed(&quiet) && !flet_failed(call))
        froglet_fail(FLET_STATUS(call), FROGLET_OUT_OF_MEMORY, "Out of memory.");
}

static void flet_give_object(FletCall *call, FletValue *to, int32_t klass, void *address, void (*release)(void *address), bool manual) {
    FrogletValue made = froglet_null();
    if (address != NULL && !flet_failed(call))
        fletllvm_create_object(FLET_MODULE(call), klass, &made, FLET_STATUS(call));
    if (made.kind == FROGLET_OBJECT)
        flet_hold_in(call, froglet_as_object(made), address, release, manual);
    else if (address != NULL && release != NULL)
        release(address);
    flet_put(to, made);
}

void flet_give_held(FletCall *call, FletValue *to, int32_t klass, void *address, void (*release)(void *address)) {
    flet_give_object(call, to, klass, address, release, false);
}

void flet_give_manual(FletCall *call, FletValue *to, int32_t klass, void *address, void (*release)(void *address)) {
    flet_give_object(call, to, klass, address, release, true);
}

void flet_give_loose(FletCall *call, FletValue *to, void *address, void (*release)(void *address)) {
    FrogletValue made = froglet_null();
    if (!flet_failed(call))
        made = flet_cell_of(call, address, release, false);
    else if (address != NULL && release != NULL)
        release(address);
    flet_put(to, made);
}

/* ── Objects an Any holds ── */

static FletHeld *flet_open_of(FrogletValue value);

static FrogletValue flet_open_to_string(FrogletValue self, FrogletStatus *status) {
    FletHeld *held = (FletHeld *)(void *)froglet_as_object(self);
    FletCall state, *call = flet_begin(&state, fletllvm_active_mod, status, "toString");
    FletValue made;
    flet_give_null(&made);
    held->open->text(call, held->address, &made);
    flet_end(call);
    return FLET_VALUE(&made);
}

static bool flet_open_equals(FrogletValue self, FrogletValue other, FrogletStatus *status) {
    FletHeld *held = (FletHeld *)(void *)froglet_as_object(self), *against = flet_open_of(other);
    if (against == NULL || against->open != held->open || held->open->equals == NULL)
        return against == held;
    FletCall state, *call = flet_begin(&state, fletllvm_active_mod, status, "equals");
    bool same = held->open->equals(call, held->address, against->address);
    flet_end(call);
    return same;
}

static int64_t flet_open_hash(FrogletValue self, FrogletStatus *status) {
    FletHeld *held = (FletHeld *)(void *)froglet_as_object(self);
    if (held->open->hash == NULL)
        return (int64_t)(intptr_t)held->address >> 4;
    FletCall state, *call = flet_begin(&state, fletllvm_active_mod, status, "hashCode");
    int64_t hash = held->open->hash(call, held->address);
    flet_end(call);
    return hash;
}

static const FrogletClassDef flet_open_class = {
    .name = "Foreign", .cell_size = sizeof(FletHeld), .methods = flet_held_methods, .equals = flet_open_equals,
    .to_string = flet_open_to_string, .hash_code = flet_open_hash, .order = FROGLET_CLASS_OF_FOREIGN,
    FROGLET_NUMBERED(FOREIGN_OPEN)
};

static FletHeld *flet_open_of(FrogletValue value) {
    bool open = value.kind == FROGLET_OBJECT && froglet_class_of(froglet_as_object(value)) == &flet_open_class;
    return open ? (FletHeld *)(void *)froglet_as_object(value) : NULL;
}

void flet_give_open(FletCall *call, FletValue *to, void *address, const FletOpen *open) {
    FrogletValue made = froglet_null();
    if (!flet_failed(call))
        made = flet_new_held(&flet_open_class, FLET_STATUS(call));
    if (made.kind == FROGLET_OBJECT && !flet_failed(call)) {
        FletHeld *held = (FletHeld *)(void *)froglet_as_object(made);
        held->address = address;
        held->release = open->release;
        held->open = open;
    } else if (open->release != NULL) {
        open->release(address);
    }
    flet_put(to, made);
}

/* What a value holds of another language, an open object or an instance of a class frog wrote; NULL for any other value. */
static FletHeld *flet_held_in(FrogletValue given) {
    if (given.kind != FROGLET_OBJECT)
        return NULL;
    FletHeld *held = flet_open_of(given);
    FletLlvmClassDesc *of = held == NULL ? fletllvm_class_of(froglet_class_of(froglet_as_object(given))) : NULL;
    return of != NULL && of->field_count > 0 ? flet_held_of(froglet_as_object(given)) : held;
}

void flet_set_note(const FletValue *value, const char *note) {
    FletHeld *held = flet_held_in(FLET_VALUE(value));
    if (held != NULL)
        held->note = note;
}

const char *flet_note(const FletValue *value) {
    FletHeld *held = flet_held_in(FLET_VALUE(value));
    return held == NULL || held->note == NULL ? "" : held->note;
}

void *flet_open_address(FletCall *call, const FletValue *value, const FletOpen *open) {
    FletHeld *held = flet_failed(call) ? NULL : flet_held_in(FLET_VALUE(value));
    return held != NULL && held->release == open->release ? held->address : NULL;
}

static const FletOpen *flet_languages[8];

void flet_know_language(const FletOpen *open) {
    for (size_t k = 0; k < sizeof flet_languages / sizeof flet_languages[0]; k++) {
        const FletOpen *none = NULL;
        if (__atomic_load_n(&flet_languages[k], __ATOMIC_ACQUIRE) == open ||
                __atomic_compare_exchange_n(&flet_languages[k], &none, open, false, __ATOMIC_RELEASE, __ATOMIC_RELAXED))
            return;
    }
}

/* The language that answers for a value, and the object it holds; NULL for a value no language answers for. */
static const FletOpen *flet_language_of(const FrogletValue *value, void **address) {
    FletHeld *held = flet_held_in(*value);
    const FletOpen *found = held == NULL || held->open == NULL || held->open->call == NULL ? NULL : held->open;
    if (held == NULL || held->address == NULL)
        return NULL;
    for (size_t k = 0; held->release != NULL && found == NULL && k < sizeof flet_languages / sizeof flet_languages[0]; k++) {
        const FletOpen *known = __atomic_load_n(&flet_languages[k], __ATOMIC_ACQUIRE);
        found = known != NULL && known->call != NULL && known->release == held->release ? known : NULL;
    }
    *address = held->address;
    return found;
}

/* `=name` changes an attribute; `[]` is what a `for` goes over. */
static bool flet_open_call(FletLlvmModule *mod, const FrogletValue *target, const char *name, const FrogletValue *args, int32_t argc, FrogletValue *out, FrogletStatus *status) {
    void *address = NULL;
    const FletOpen *open = flet_language_of(target, &address);
    bool is_loop = name != NULL && strcmp(name, "[]") == 0;
    if (open == NULL)
        return false;
    /* The names of the last arguments are after the method's. */
    char *own = strdup(name != NULL ? name : "");
    const char *names[32];
    int32_t named = 0;
    for (char *at = own != NULL ? strchr(own, FLETLLVM_BY_NAME) : NULL; at != NULL && named < 32; at = strchr(at, FLETLLVM_BY_NAME)) {
        *at++ = '\0';
        names[named++] = at;
    }
    FletCall state, *call = flet_begin(&state, mod, status, name != NULL && own != NULL ? own : "call");
    const FletValue *given = (const FletValue *)(const void *)args;
    FletValue made;
    flet_give_null(&made);
    if (own == NULL)
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "Out of memory.");
    else if (is_loop)
        open->items(call, address, &made);
    else if (own[0] == '=')
        open->set(call, address, own + 1, &given[0]);
    else
        open->call(call, address, name != NULL ? own : NULL, given, argc, names, named, &made);
    flet_end(call);
    free(own);
    froglet_move(out, FLET_VALUE(&made));
    return true;
}

static bool flet_open_get(FletLlvmModule *mod, const FrogletValue *target, const char *name, FrogletValue *out, FrogletStatus *status) {
    void *address = NULL;
    const FletOpen *open = flet_language_of(target, &address);
    if (open == NULL)
        return false;
    FletCall state, *call = flet_begin(&state, mod, status, name);
    FletValue made;
    flet_give_null(&made);
    open->get(call, address, name, &made);
    flet_end(call);
    froglet_move(out, FLET_VALUE(&made));
    return true;
}

/* `target[key]`, or `target[key] = value`. */
static bool flet_open_item(const FrogletValue *target, const FrogletValue *key, const FrogletValue *value, FrogletValue *out, FrogletStatus *status) {
    void *address = NULL;
    const FletOpen *open = flet_language_of(target, &address);
    if (open == NULL)
        return false;
    FletCall state, *call = flet_begin(&state, fletllvm_active_mod, status, "[]");
    FletValue made;
    flet_give_null(&made);
    if (value != NULL)
        open->set_item(call, address, (const FletValue *)(const void *)key, (const FletValue *)(const void *)value);
    else
        open->item(call, address, (const FletValue *)(const void *)key, &made);
    flet_end(call);
    if (out != NULL)
        froglet_move(out, FLET_VALUE(&made));
    return true;
}

static bool flet_open_slice(const FrogletValue *target, const FrogletValue *start, const FrogletValue *end, const FrogletValue *step, FrogletValue *out, FrogletStatus *status) {
    void *address = NULL;
    const FletOpen *open = flet_language_of(target, &address);
    if (open == NULL || open->slice == NULL)
        return false;
    FletCall state, *call = flet_begin(&state, fletllvm_active_mod, status, "[:]");
    FletValue made;
    flet_give_null(&made);
    open->slice(call, address, (const FletValue *)(const void *)start, (const FletValue *)(const void *)end, (const FletValue *)(const void *)step, &made);
    flet_end(call);
    froglet_move(out, FLET_VALUE(&made));
    return true;
}

/* The runtime has no such operator for these values, and has just failed: when one of them is an object of a language that has it, that
 * failure is forgotten. A program without such objects comes here only to fail. */
static bool flet_open_operate(char operation, const FrogletValue *left, const FrogletValue *right, FrogletValue *out, FrogletStatus *status) {
    void *address = NULL;
    const FletOpen *open = flet_language_of(left, &address);
    if (open == NULL && right != NULL)
        open = flet_language_of(right, &address);
    if (open == NULL || open->operate == NULL)
        return false;
    const char name[2] = { operation, '\0' };
    FletCall state, *call = flet_begin(&state, fletllvm_active_mod, status, name);
    FletValue failure, made;
    if (flet_take_error(call, &failure))
        flet_drop(&failure);
    flet_give_null(&made);
    open->operate(call, operation, (const FletValue *)(const void *)left, (const FletValue *)(const void *)right, &made);
    flet_end(call);
    froglet_move(out, FLET_VALUE(&made));
    return true;
}

/* Whether an object is equal to a value of the runtime's own: 1/2 and 0.5. One that cannot be compared is not. */
static bool flet_open_equal(FrogletValue left, FrogletValue right) {
    FrogletStatus status = FROGLET_OK;
    FrogletValue made = froglet_null();
    if (left.kind == FROGLET_NULL || right.kind == FROGLET_NULL || !flet_open_operate('=', &left, &right, &made, &status))
        return false;
    bool equal = !froglet_failed(&status) && made.kind == FROGLET_BOOL && froglet_as_bool(made);
    froglet_release(&made);
    FletCall state, *call = flet_begin(&state, fletllvm_active_mod, &status, "==");
    FletValue failure;
    if (flet_take_error(call, &failure))
        flet_drop(&failure);
    flet_end(call);
    return equal;
}

static const FletDynamic flet_dynamic_members = {
    flet_open_call, flet_open_get, flet_open_item, flet_open_slice, flet_open_operate, flet_open_equal, flet_exits, flet_show_where
};

/* dispose(), a function of every module with objects. */
void flet_foreign_dispose(void *module, const FletValue *args, FletValue *result, void *status);

void flet_dispose_held(FletCall *call, const FletValue *value) {
    FletHeld *held = flet_held_of(flet_holder_of(call, value, -1));
    if (held != NULL && !flet_is_busy(call, held, 0))
        flet_let_go(held);
}

void flet_foreign_dispose(void *module, const FletValue *args, FletValue *result, void *status) {
    FletCall state, *call = flet_begin(&state, module, status, "dispose");
    flet_dispose_held(call, &args[0]);
    flet_give_null(result);
    flet_end(call);
}

/* ── Functions the other side calls ── */

struct FletCallback {
    FrogletValue function;
    FletLlvmModule *module;
};

/* A callback number has 4 zero bits, a retained bit, a 22-bit place and
 * a 29-bit generation. Never hand out the same number twice. Only the
 * owner reads a closure. Anyone may check the number, even after shutdown.
 * The low bit in a place's state means it has been revoked. */
#define FLET_CALLBACK_KEEP 16u
#define FLET_CALLBACK_LIMIT (1u << 22)
#define FLET_CALLBACK_STEP (UINT64_C(1) << 27)
#define FLET_CALLBACK_MAX ((UINT64_C(1) << 29) - 1)
typedef struct FletKept {
    FletCallback callback;
    uintptr_t state, owner;
    struct FletKept *next, **previous;
    bool stays, copied;
} FletKept;

static FLET_OWN FletKept *flet_kept, *flet_kept_free;
static FletKept *flet_callback_blocks[17], *flet_callback_spares;
static uint32_t flet_callback_count;
/* TLS addresses and native thread IDs can be reused after a host thread
 * exits. Issue an identity only on the first registration by each thread. */
static _Thread_local uintptr_t flet_callback_thread;
static uintptr_t flet_callback_threads;

static void flet_callback_owner(FletKept *place) {
    if (!flet_callback_thread)
        flet_callback_thread = __atomic_add_fetch(&flet_callback_threads, 1, __ATOMIC_RELAXED);
    __atomic_store_n(&place->owner, flet_callback_thread, __ATOMIC_RELEASE);
}

#if defined(FROGLET_RT_PRIVATE) && !defined(FROGLET_RT_WORKERS)
static bool fletllvm_lib_inside_callback(void);
static bool fletllvm_lib_pin_callback(FletKept *place, uintptr_t number);
static void fletllvm_lib_unpin_callback(void);
#endif
/* A finalizer can outlive its owner. No queue of thread IDs or addresses:
 * the number itself carries the revocation, and each owner checks its own
 * list once after a batch of foreign releases. */
static uint64_t flet_callback_changes;
static FLET_OWN uint64_t flet_callback_seen;

/* Blocks of 64, 64, 128, ... never move. Lock only when a domain needs
 * another place or returns its free list, never across a destructor. */
static unsigned flet_callback_block(uint32_t index) {
    return index < 64 ? 0 : 26u - (unsigned)__builtin_clz(index);
}

static FletKept *flet_callback_new(void) {
    if (flet_kept_free != NULL) {
        FletKept *place = flet_kept_free;
        flet_kept_free = place->next;
        return place;
    }
    flet_registry_lock();
    FletKept *place = flet_callback_spares;
    if (place != NULL) {
        flet_callback_spares = place->next;
    } else if (flet_callback_count < FLET_CALLBACK_LIMIT) {
        uint32_t index = flet_callback_count;
        unsigned b = flet_callback_block(index);
        uint32_t base = b ? 32u << b : 0;
        FletKept *block = __atomic_load_n(&flet_callback_blocks[b], __ATOMIC_RELAXED);
        if (block == NULL) {
            block = (FletKept *)calloc(b ? base : 64u, sizeof *block);
            if (block != NULL)
                __atomic_store_n(&flet_callback_blocks[b], block, __ATOMIC_RELEASE);
        }
        if (block != NULL) {
            place = &block[index - base];
            __atomic_store_n(&place->state, ((uintptr_t)index << 5) | 1, __ATOMIC_RELAXED);
            flet_callback_count++;
        }
    }
    flet_registry_unlock();
    return place;
}

static FletKept *flet_callback_at(FletCallback *number) {
    uintptr_t bits = (uintptr_t)number;
    if ((bits & 15) || bits < FLET_CALLBACK_STEP || bits >> 56)
        return NULL;
    uint32_t index = (uint32_t)(bits >> 5) & (FLET_CALLBACK_LIMIT - 1);
    unsigned b = flet_callback_block(index);
    FletKept *block = __atomic_load_n(&flet_callback_blocks[b], __ATOMIC_ACQUIRE);
    return block == NULL ? NULL : &block[index - (b ? 32u << b : 0)];
}

static bool flet_callback_mine(FletKept *place) {
#if defined(FROGLET_RT_PRIVATE) && !defined(FROGLET_RT_WORKERS)
    /* A serialized library can run on a different host thread each call. */
    if (fletllvm_lib_inside_callback())
        return true;
#endif
    return flet_callback_thread && __atomic_load_n(&place->owner, __ATOMIC_ACQUIRE) == flet_callback_thread;
}

static FletKept *flet_find_callback(FletCallback *number) {
    FletKept *place = flet_callback_at(number);
    return place != NULL && __atomic_load_n(&place->state, __ATOMIC_ACQUIRE) == (uintptr_t)number &&
        flet_callback_mine(place) ? place : NULL;
}

static void flet_callback_unlink(FletKept *kept) {
    *kept->previous = kept->next;
    if (kept->next != NULL)
        kept->next->previous = kept->previous;
    flet_kept_live--;
}

static void flet_callback_drop(FletKept *kept) {
    FrogletValue function = kept->callback.function;
    kept->callback = (FletCallback){0};
    kept->previous = NULL;
    if (__atomic_load_n(&kept->state, __ATOMIC_RELAXED) / FLET_CALLBACK_STEP != FLET_CALLBACK_MAX) {
        kept->next = flet_kept_free;
        flet_kept_free = kept;
    } else {
        kept->next = NULL;
    }
    froglet_release(&function);
}

static void flet_forget_callback(FletCallback *number) {
    FletKept *kept = flet_callback_at(number);
    uintptr_t bits = (uintptr_t)number;
    if (kept == NULL || __atomic_load_n(&kept->state, __ATOMIC_ACQUIRE) != bits)
        return;
#if defined(FROGLET_RT_PRIVATE) && !defined(FROGLET_RT_WORKERS)
    bool inside = fletllvm_lib_inside_callback();
#else
    bool inside = flet_callback_mine(kept);
#endif
    if (!__atomic_compare_exchange_n(&kept->state, &bits, bits | 1, false,
            __ATOMIC_ACQ_REL, __ATOMIC_ACQUIRE))
        return;
    if (!inside) {
        /* From here on another thread may have recycled the place. */
        __atomic_fetch_add(&flet_callback_changes, 1, __ATOMIC_RELEASE);
        return;
    }
    flet_callback_unlink(kept);
    flet_callback_drop(kept);
}

void flet_release_forgotten(void) {
    uint64_t changes = __atomic_load_n(&flet_callback_changes, __ATOMIC_ACQUIRE);
    if (changes == flet_callback_seen)
        return;
    flet_callback_seen = changes;
    FletKept *dead = NULL;
    for (FletKept *at = flet_kept, *next; at != NULL; at = next) {
        next = at->next;
        if (__atomic_load_n(&at->state, __ATOMIC_ACQUIRE) & 1) {
            flet_callback_unlink(at);
            at->next = dead;
            dead = at;
        }
    }
    while (dead != NULL) {
        FletKept *next = dead->next;
        flet_callback_drop(dead);
        dead = next;
    }
}

#if defined(FROGLET_RT_WORKERS) || defined(FROGLET_RT_PRIVATE)
/* Mark every callback dead before releasing even one capture: its
 * destructor may call any other callback in this same domain. */
static void flet_forget_callbacks(void) {
    for (FletKept *at = flet_kept; at != NULL; at = at->next)
        __atomic_fetch_or(&at->state, 1, __ATOMIC_RELEASE);
    while (flet_kept != NULL) {
        FletKept *kept = flet_kept;
        flet_callback_unlink(kept);
        flet_callback_drop(kept);
    }
    if (flet_kept_free != NULL) {
        FletKept *last = flet_kept_free;
        while (last->next != NULL)
            last = last->next;
        flet_registry_lock();
        last->next = flet_callback_spares;
        flet_callback_spares = flet_kept_free;
        flet_registry_unlock();
        flet_kept_free = NULL;
    }
}
#endif

static FletCallback *flet_place_callback(FletCall *call, FrogletValue function, bool retained, bool stays, bool copied) {
    FletKept *kept = flet_callback_new();
    if (kept == NULL) {
        froglet_fail(FLET_STATUS(call), FROGLET_OUT_OF_MEMORY, "Out of memory.");
        return NULL;
    }
    uintptr_t bits = (__atomic_load_n(&kept->state, __ATOMIC_RELAXED) & ~(uintptr_t)31) + FLET_CALLBACK_STEP;
    if (retained)
        bits |= FLET_CALLBACK_KEEP;
    kept->callback.function = froglet_retain(function);
    kept->callback.module = FLET_MODULE(call);
    kept->stays = stays;
    kept->copied = copied;
    kept->next = flet_kept;
    kept->previous = &flet_kept;
    if (flet_kept != NULL)
        flet_kept->previous = &kept->next;
    flet_kept = kept;
    flet_kept_live++;
    flet_callback_owner(kept);
    __atomic_store_n(&kept->state, bits, __ATOMIC_RELEASE);
    return (FletCallback *)bits;
}

static bool flet_is_function(FletCall *call, const FletValue *value) {
    if (flet_failed(call) || value->kind == FROGLET_NULL)
        return false;
    if (value->kind != FROGLET_FUNCTION)
        flet_misfit(call, value, "function");
    return !flet_failed(call);
}

FletCallback *flet_hold_callback(FletCall *call, const FletValue *function) {
    return flet_is_function(call, function) ? flet_place_callback(call, FLET_VALUE(function), true, false, false) : NULL;
}

void flet_forget(FletCallback *kept) {
    flet_forget_callback(kept);
}

/* Rust receives a callable, not a C function address. Re-evaluating the
 * same stateless function allocates a fresh closure. Captured variables
 * must keep their identity even when their current values are equal. */
static bool flet_same_function(const FletKept *at, FrogletValue given, bool copied) {
    if (!at->stays || at->copied != copied)
        return false;
#if defined(FROGLET_RT_PRIVATE) && !defined(FROGLET_RT_WORKERS)
    /* A copy retained by the first host must keep its right to wait for
     * the gate when another host registers an equivalent Rust closure. */
    if (copied && __atomic_load_n(&at->owner, __ATOMIC_RELAXED) != flet_callback_thread)
        return false;
#endif
    FrogletClosure *a = froglet_as_closure(at->callback.function);
    FrogletClosure *b = froglet_as_closure(given);
    if (a == b)
        return true;
    if (!copied || a->definition != b->definition || a->typed != b->typed ||
            ((uintptr_t)a->definition & 1) || a->definition == NULL)
        return false;
    for (int32_t k = 0; k < a->definition->capture_count; k++)
        if (a->captures[k] != b->captures[k])
            return false;
    return true;
}

static FletCallback *flet_keep_function(FletCall *call, const FletValue *function, bool stays, bool copied, FletRegistration *reg) {
    if (!flet_is_function(call, function))
        return NULL;
    FrogletValue given = FLET_VALUE(function);
    for (FletKept *at = flet_kept; stays && at != NULL; at = at->next) {
        /* The same function kept again is the same number; not that of one lent to a call, which forgets it. */
        if (flet_same_function(at, given, copied)) {
            uintptr_t bits = __atomic_load_n(&at->state, __ATOMIC_ACQUIRE);
            if (!(bits & 1)) {
#if defined(FROGLET_RT_PRIVATE) && !defined(FROGLET_RT_WORKERS)
                if (reg != NULL)
                    reg->previous_owner = __atomic_load_n(&at->owner, __ATOMIC_RELAXED);
                flet_callback_owner(at);
#endif
                return (FletCallback *)bits;
            }
        }
    }
    FletLent *lent = stays ? NULL : flet_lend(call, 0);
    FletCallback *number = flet_failed(call) ? NULL : flet_place_callback(call, given, stays, stays, copied);
    if (reg != NULL)
        reg->fresh = number != NULL;
    if (lent != NULL)
        lent->callback = number;
    return number;
}

FletCallback *flet_keep_callback(FletCall *call, const FletValue *function, bool stays) {
    return flet_keep_function(call, function, stays, false, NULL);
}

/* FLET3108, a call from the other side that no Error can answer: nothing of the program is waiting for it, or its memory is not this
 * thread's. */
static int flet_reserve_slot(FletCall *call, FletCallback **slots, FletCallback *kept, FletRegistration *reg) {
    if (kept == NULL || flet_failed(call))
        return 0;
    /* A failed conversion in another worker can leave a hole before an
     * existing slot. A number already handed to C must keep its address. */
    if (reg == NULL || !reg->fresh)
        for (int k = 0; k < FLET_SLOTS; k++)
            if (__atomic_load_n(&slots[k], __ATOMIC_ACQUIRE) == kept)
                return k;
    for (int k = 0; k < FLET_SLOTS; k++) {
        FletCallback *found = __atomic_load_n(&slots[k], __ATOMIC_ACQUIRE);
        if (found == NULL && __atomic_compare_exchange_n(&slots[k], &found, kept, false, __ATOMIC_ACQ_REL, __ATOMIC_ACQUIRE)) {
            if (reg != NULL)
                reg->slot = &slots[k];
            return k;
        }
        if (found == kept)
            return k;
    }
    flet_fail_saying(call, "FLET2005", " keeps every function it is given, and can be given %d: give it one that it has already, which may call another.", FLET_SLOTS);
    return 0;
}

int flet_take_slot(FletCall *call, FletCallback **slots, FletCallback *kept) {
    return flet_reserve_slot(call, slots, kept, NULL);
}

FletCallback *flet_register_callback(FletCall *call, const FletValue *function, FletCallback **slots, FletRegistration *reg) {
    *reg = (FletRegistration){0};
    reg->number = flet_keep_function(call, function, true, false, reg);
    if (slots != NULL)
        reg->index = flet_reserve_slot(call, slots, reg->number, reg);
    return reg->number;
}

FletCallback *flet_copy_callback(FletCall *call, const FletValue *function, FletRegistration *reg) {
    *reg = (FletRegistration){0};
    reg->number = flet_keep_function(call, function, true, true, reg);
    return reg->number;
}

void flet_cancel_registration(FletRegistration *reg) {
    if (reg->slot != NULL)
        __atomic_store_n(reg->slot, NULL, __ATOMIC_RELEASE);
    if (reg->fresh)
        flet_forget_callback(reg->number);
#if defined(FROGLET_RT_PRIVATE) && !defined(FROGLET_RT_WORKERS)
    else if (reg->previous_owner != 0) {
        FletKept *place = flet_find_callback(reg->number);
        if (place != NULL)
            __atomic_store_n(&place->owner, reg->previous_owner, __ATOMIC_RELEASE);
    }
#endif
}

#define FLET_MOST_UNHEARD 100000

static void flet_stop_failed(const FletCall *call, const char *what) {
    const FrogletStatus *status = FLET_STATUS(call);
    char reason[512];
    snprintf(reason, sizeof reason, "called a function of the program that failed, and %s: %s: %s", what, status->code, status->message != NULL ? status->message : "");
    flet_stop("FLET3108", call->name, reason);
}

/* No module and no outer status: a late foreign call must not touch the
 * current thread's stack of calls, which can belong to a newer world. */
static FrogletStatus flet_ended = { "FLET3108", "The runtime that kept this callback has released it." };

FletCall *flet_enter(FletCallback *number, FletCall *call, const char *name) {
    static FLET_OWN FrogletStatus idle;
#if defined(FROGLET_RT_PRIVATE) && !defined(FROGLET_RT_WORKERS)
    FletKept *kept = flet_callback_at(number);
    if (kept != NULL && !fletllvm_lib_pin_callback(kept, (uintptr_t)number))
        kept = NULL;
#else
    FletKept *kept = flet_find_callback(number);
#endif
#if defined(FROGLET_RT_PRIVATE) || defined(FROGLET_RT_WORKERS)
    if (kept == NULL && ((uintptr_t)number & FLET_CALLBACK_KEEP)) {
        FletKept *place = flet_callback_at(number);
        if (place != NULL && __atomic_load_n(&place->state, __ATOMIC_ACQUIRE) != (uintptr_t)number) {
            *call = (FletCall){ .status = &flet_ended, .name = name };
            return call;
        }
    }
#endif
    if (kept == NULL)
        flet_stop("FLET3108", name, "called a function of the program that is no longer kept, or from another thread than the one that gave it: "
            "a function is kept while the call it is given to runs, or for ever when the name of what takes it says so (on_, set_, add_, register_).");
    FletCall *outer = flet_running;
    if (outer == NULL)
        idle = FROGLET_OK;
    if (outer != NULL && flet_failed(outer)) {
        flet_unheard = flet_deaf == outer ? flet_unheard + 1 : 1;
        flet_deaf = outer;
        if (flet_unheard > FLET_MOST_UNHEARD)
            flet_stop_failed(outer, "goes on calling though it is answered 0");
    }
    return flet_begin(call, kept->callback.module, outer == NULL ? (void *)&idle : outer->status, name);
}

void flet_call_back(FletCall *call, FletCallback *number, FletValue *given, int32_t count, FletValue *back) {
    FrogletValue answer = froglet_null();
    FletKept *kept = flet_failed(call) ? NULL : flet_find_callback(number);
    if (kept != NULL) {
        /* Held for the call: the function may be the one that lets it go. */
        FrogletValue function = froglet_retain(kept->callback.function);
        fletllvm_call_value(FLET_MODULE(call), &function, (FrogletValue *)(void *)given, count, &answer, FLET_STATUS(call));
        froglet_release(&function);
    }
    flet_drop_all(given, count);
    flet_put(back, flet_failed(call) ? froglet_null() : answer);
}

/* A function of the program that failed where no call of it is outside: the last use of an object of the other side is gone, or the
 * program ends. Nothing can catch the Error: it is told, and the program goes on, as after a __del__ of Python. */
static bool flet_told(FletCall *call) {
    FletValue error;
    if (!flet_take_error(call, &error))
        return false;
    const char *code, *message;
    flet_error_texts(call, &error, &code, &message);
    fflush(stdout);
    fprintf(stderr, "%s: %s\n  '%s' called a function of the program that failed, and nothing is there to catch it: the program goes on.\n",
        code, message, call->name);
    fflush(stderr);
    flet_drop(&error);
    return true;
}

void flet_leave(FletCall *call, FletValue *back) {
    flet_drop(back);
    if (call->status == &flet_ended)
        return;
    if (call->outer == NULL && flet_failed(call) && !flet_told(call))
        flet_stop_failed(call, "nothing is there to catch it");
    flet_end(call);
#if defined(FROGLET_RT_PRIVATE) && !defined(FROGLET_RT_WORKERS)
    fletllvm_lib_unpin_callback();
#endif
}

bool flet_take_error(FletCall *call, FletValue *error) {
    flet_give_null(error);
    /* No handler is given what a program may not catch, memory that ran out for one. */
    if (call->status == &flet_ended || !flet_failed(call) || !froglet_catchable(FLET_STATUS(call)))
        return false;
    FrogletValue caught = froglet_null();
    fletllvm_catch(FLET_MODULE(call), -1, 0, FLET_STATUS(call), &caught);
    flet_put(error, caught);
    return true;
}

void flet_throw(FletCall *call, FletValue *error) {
    if (!flet_failed(call))
        fletllvm_throw(&FLET_VALUE(error), FLET_STATUS(call));
    flet_drop(error);
}

static const char *flet_lend_copy(FletCall *call, const char *text) {
    size_t length = text == NULL ? 0 : strlen(text);
    char *copy = (char *)flet_room(call, length + 1);
    return copy == NULL ? "" : (const char *)memcpy(copy, length == 0 ? "" : text, length);
}

void flet_error_texts(FletCall *call, const FletValue *error, const char **code, const char **message) {
    if (call->status == &flet_ended) {
        *code = flet_ended.code;
        *message = flet_ended.message;
        return;
    }
    FrogletStatus reading = FROGLET_OK;
    froglet_error_value texts = froglet_error_unbox(FLET_VALUE(error), &reading);
    *code = flet_lend_copy(call, froglet_failed(&reading) ? NULL : texts.code);
    *message = flet_lend_copy(call, froglet_failed(&reading) ? NULL : texts.message);
    /* The texts of an instance of a class are made for this. */
    if (!froglet_failed(&reading) && error->kind == FROGLET_OBJECT)
        froglet_error_texts_release(froglet_error_counted(texts).texts);
}

/* ── Libraries of the system ── */

void *flet_library_function(FletCall *call, void **address, const char *library, const char *file, const char *symbol) {
    void *known = __atomic_load_n(address, __ATOMIC_ACQUIRE);
    if (known != NULL || (call != NULL && flet_failed(call)))
        return known;
    FletLlvmExtern asked;
    memset(&asked, 0, sizeof asked);
    asked.name = asked.symbol = symbol;
    asked.library = library;
    FrogletStatus quiet = FROGLET_OK;
    FrogletStatus *status = call == NULL ? &quiet : FLET_STATUS(call);
    FletLlvmText tried = { NULL, 0 };
    void *handle = file == NULL ? NULL : fletllvm_try_library(&tried, NULL, "", file, "");
    free(tried.text);
    if (handle == NULL)
        handle = fletllvm_library_of(&asked, status);
    known = handle == NULL ? NULL : fletllvm_symbol_of(&asked, handle, symbol);
    if (handle != NULL && known == NULL)
        fletllvm_fail_extern(status, "FLET3103", &asked, ": Native library '%s' does not export a symbol named '%s'.", library, symbol);
    __atomic_store_n(address, known, __ATOMIC_RELEASE);
    return known;
}
