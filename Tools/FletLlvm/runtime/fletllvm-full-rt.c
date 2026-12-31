/* Full-language runtime bridge for FletLlvm (Tools/FletLlvm).
 *
 * Links alongside Froglet/Native/froglet-rt.c (compiled with -DFROGLET_STANDALONE=1 -IFroglet/Native).
 * Every Froglet value uses Froglet/Native/froglet-rt.h's 16-byte FrogletValue layout and reference counting.
 */
#if defined(_WIN32)
#include <winsock2.h> /* before <windows.h>, which brings the sockets of another age */
#include <ws2tcpip.h>
#endif
#ifndef FROGLET_RT_PRIVATE
#define FROGLET_FREES_HERE 1 /* for fletllvm-inline.c */
#endif
#define FROGLET_RELEASE_APART 1
#include "fletllvm-full-rt.h"

#include <ctype.h>
#include <errno.h>
#include <float.h>
#include <math.h>
#include <stdarg.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#ifdef _WIN32
#define strdup _strdup /* its name in ucrtbase.dll: fletobj links no library of other names */
#else
#include <dlfcn.h>
#if defined(__APPLE__)
#include <mach-o/dyld.h>
#endif
#endif
#include "fletllvm-process.h"
#include "fletllvm-case-tables.h"

#ifdef FLETLLVM_CAPTURES
/* A request from std.memory or the C host must reach the original collector.
 * The library's worker threads have independent worlds and request scopes. */
static FROGLET_RT_TLS bool fletllvm_collection_requested;
#endif

/* ── Runtime type descriptors ────────────────────────────────────────────────────────────────────────────── */

typedef struct FletLlvmParamDesc {
    const char *name;
    const char *type_name;
    /* The name the type goes by when the program runs, where it is another (fletllvm_check_given). */
    const char *runtime_type;
    bool is_ref;
} FletLlvmParamDesc;

/* The names fletllvm_call_native_method and fletllvm_call_native serve, numbered: a call compares its name's number,
 * found once for each name constant (fletllvm_method_id) and each native (fletllvm_mod_set_native), not its text. */
#define FLETLLVM_METHOD_NAMES(X) \
    X(substring) X(trim) X(replace) X(contains) X(startsWith) X(endsWith) X(indexOf) X(lastIndexOf) \
    X(trimStart) X(trimEnd) X(repeat) X(padStart) X(padEnd) X(charCodeAt) X(codeUnitAt) X(toLower) \
    X(toUpper) X(split) X(add) X(push) X(clear) X(pop) X(removeAt) X(join) X(insert) X(remove) X(addAll) \
    X(truncate) X(resize) X(sort) X(reverse) X(containsKey) X(has) X(get) X(set) X(keys) X(values) X(peek) \
    X(removeLast) X(detach) X(cancel) X(then) X(toFixed) X(handleAt)

enum {
    FLETLLVM_M_UNSET = 0,
    FLETLLVM_M_OTHER,
#define X(NAME) FLETLLVM_M_##NAME,
    FLETLLVM_METHOD_NAMES(X)
#undef X
    FLETLLVM_M_COUNT
};

#define FLETLLVM_NATIVE_NAMES(X) \
    X(std_print, "std.print") X(std_String, "std.String") X(std_str, "std.str") X(std_len, "std.len") \
    X(std_abs, "std.abs") X(std_min, "std.min") X(std_max, "std.max") \
    X(std_fromCharCode, "std.fromCharCode") X(std_Int, "std.Int") X(std_Float, "std.Float") \
    X(std_Bool, "std.Bool") X(std_assert, "std.assert") X(std_panic, "std.panic") X(std_Error, "std.Error") \
    X(std_typeOf, "std.typeOf") X(std_clamp, "std.clamp") X(std_range, "std.range") \
    X(std_cpuCount, "std.cpuCount") X(std_Worker, "std.Worker") X(std_WorkerChannel, "std.WorkerChannel") \
    X(std_Set, "std.Set") X(std_sleep, "std.sleep") X(std_now, "std.now") X(std_toUtf8, "std.toUtf8") \
    X(std_fromUtf8, "std.fromUtf8") X(nativememory_collect, "nativememory.collect") \
    X(nativememory_collectFor, "nativememory.collectFor") X(nativememory_bytes, "nativememory.bytes") \
    X(nativememory_underPressure, "nativememory.underPressure") \
    X(nativeplatform_name, "nativeplatform.name") X(nativeplatform_form, "nativeplatform.form") \
    X(nativesystem_available, "nativesystem.available") \
    X(nativeproject_available, "nativeproject.available") \
    X(nativeunbound_available, "nativeunbound.available") X(nativesystem_ask, "nativesystem.ask") \
    X(nativeproject_ask, "nativeproject.ask") X(nativeunbound_ask, "nativeunbound.ask") \
    X(std_cli_args, "std.cli.args") X(std_cli_eprint, "std.cli.eprint") \
    X(std_cli_readLine, "std.cli.readLine") X(std_cli_readAll, "std.cli.readAll") \
    X(std_cli_readText, "std.cli.readText") X(std_cli_writeText, "std.cli.writeText") \
    X(std_cli_isTerminal, "std.cli.isTerminal") X(std_cli_frogPath, "std.cli.frogPath") \
    X(std_env_get, "std.env.get") X(std_fs_readText, "std.fs.readText") \
    X(std_fs_writeText, "std.fs.writeText") X(std_fs_exists, "std.fs.exists") X(std_fs_list, "std.fs.list") \
    X(std_fs_readBytes, "std.fs.readBytes") X(std_fs_writeBytes, "std.fs.writeBytes") \
    X(std_fs_createFolder, "std.fs.createFolder") X(std_process_run, "std.process.run") \
    X(std_process_output, "std.process.output") X(std_platform_name, "std.platform.name") \
    X(std_fory_decode, "std.fory.decode") X(std_fory_encode, "std.fory.encode") \
    X(std_fory_headerStyle, "std.fory.headerStyle") X(std_fory_register, "std.fory.register") \
    X(std_fory_registerId, "std.fory.registerId") X(std_fory_schemaHash, "std.fory.schemaHash") \
    X(std_codec_contentType, "std.codec.contentType") X(std_codec_fromBytes, "std.codec.fromBytes") \
    X(std_codec_toBytes, "std.codec.toBytes") \
    X(std_http_HttpServer, "std.http.HttpServer") X(std_http_escapeHtml, "std.http.escapeHtml") \
    X(std_json_decode, "std.json.decode") X(std_json_encode, "std.json.encode") \
    X(std_json_parse, "std.json.parse") X(std_json_tryParse, "std.json.tryParse") X(std_json_quote, "std.json.quote") \
    X(std_json_Json_get, "std.json.$Json.get") X(std_json_Json_at, "std.json.$Json.at") \
    X(std_json_Json_has, "std.json.$Json.has") X(std_json_Json_keys, "std.json.$Json.keys") \
    X(std_json_Json_items, "std.json.$Json.items") X(std_json_Json_length, "std.json.$Json.length") \
    X(std_json_Json_text, "std.json.$Json.text") X(std_json_Json_int, "std.json.$Json.int") \
    X(std_json_Json_float, "std.json.$Json.float") X(std_json_Json_bool, "std.json.$Json.bool") \
    X(std_json_Json_isNull, "std.json.$Json.isNull") X(std_json_Json_isString, "std.json.$Json.isString") \
    X(std_json_Json_isNumber, "std.json.$Json.isNumber") X(std_json_Json_isArray, "std.json.$Json.isArray") \
    X(std_json_Json_isObject, "std.json.$Json.isObject") \
    X(trace_mark, "std.trace.mark") \
    X(trace_measure, "std.trace.measure") X(trace_measureBegin, "std.trace.__measureBegin") \
    X(trace_measureEnd, "std.trace.__measureEnd") X(trace_plot, "std.trace.plot") X(trace_frame, "std.trace.frame") \
    X(trace_report, "std.trace.report")

enum {
    FLETLLVM_N_OTHER = 0,
#define X(NAME, TEXT) FLETLLVM_N_##NAME,
    FLETLLVM_NATIVE_NAMES(X)
#undef X
    FLETLLVM_N_COUNT
};
_Static_assert(FLETLLVM_M_COUNT <= 255 && FLETLLVM_N_COUNT <= 255, "a name's number is kept in a byte");

static uint8_t fletllvm_native_number(const char *name) {
#define X(NAME, TEXT) if (strcmp(name, TEXT) == 0) return FLETLLVM_N_##NAME;
    FLETLLVM_NATIVE_NAMES(X)
#undef X
    return FLETLLVM_N_OTHER;
}

typedef struct FletLlvmFuncDesc {
    FletLlvmFn fn;
    FletLlvmDirect direct;
    const char *name;
    const char *return_type;
    int32_t param_count;
    int32_t capture_count;
    FletLlvmParamDesc *params;
    FrogletFunctionDef rt_def;
} FletLlvmFuncDesc;

typedef struct FletLlvmFieldDesc {
    const char *name;
    const char *type_name;
    const char *runtime_type;
    bool is_readonly;
    int32_t default_kind;
    FrogletValue default_value;
    /* How the list or the map a new instance starts with holds what it holds (fletllvm-typed.h). */
    int32_t form;
} FletLlvmFieldDesc;

typedef struct FletLlvmMethodDesc {
    const char *name;
    int32_t function_id;
    int32_t param_count;
} FletLlvmMethodDesc;

typedef struct FletLlvmClassDesc {
    int32_t id;
    const char *name;
    int32_t base_id;
    bool is_struct;
    bool is_error;
    /* Whether a value of it is copied where it goes, as a struct is, unless nothing can tell its copies apart
     * (fletllvm_mod_types); the generated code reads it at 22. */
    bool copied;
    int32_t field_count;
    FletLlvmFieldDesc *fields;
    int32_t method_count;
    FletLlvmMethodDesc *methods;
    int32_t assignable_count;
    const char **assignable;
    uint16_t *ref_offsets;
    FrogletClassDef rt_def;
    /* What calls found for this class's methods by name (fletllvm_method_entry), the latest first. */
    struct FletLlvmMethodEntry *entries;
} FletLlvmClassDesc;

/* The method a class answers a name with: what a call site remembers (FullWriter.callMethod reads `klass` and
 * `direct`). Written once, before it can be reached, and never freed: workers share the classes, and a site may
 * hold it as long as the program runs. */
typedef struct FletLlvmMethodEntry {
#if defined(FROGLET_SHORT_CELLS)
    /* The class's (FrogletObject.number). */
    uint64_t number;
#else
    const FrogletClassDef *klass;
#endif
    FletLlvmDirect direct;
    int32_t name_idx;
    int32_t param_count;
    struct FletLlvmMethodEntry *next;
} FletLlvmMethodEntry;

/* What a call site holds before its first call: no object is of this class. */
const FletLlvmMethodEntry fletllvm_no_method = { 0, NULL, -1, -1, NULL };

static inline bool fletllvm_entry_is_of(const FletLlvmMethodEntry *entry, const FrogletClassDef *klass) {
#if defined(FROGLET_SHORT_CELLS)
    return entry->number == klass->number;
#else
    return entry->klass == klass;
#endif
}


typedef struct FletLlvmEnumDesc {
    int32_t id;
    const char *name;
    int32_t variant_count;
    const char **variant_names;
    FrogletRecordDef *variant_defs;
    /* How many parts each variant holds, and where the first of its values that hold nothing is among the module's
     * (FletLlvmModule.enum_cells). */
    int32_t *arities;
    int32_t first_cell;
    /* By variant, the types of its parts (fletllvm_mod_set_enum_type); NULL in most programs. */
    const char ***types;
} FletLlvmEnumDesc;

typedef struct FletLlvmRecordDesc {
    int32_t id;
    const char *name;
    int32_t field_count;
    const char **field_names;
    const char **field_types;
    FrogletRecordDef rt_def;
    /* How a list of them holds them when their fields are only numbers and Bools (fletllvm-typed.h). */
    FrogletFieldSlot *slots;
    FrogletRecordDef row;
    FrogletListDef row_def;
    /* What a type name that means it starts with, before U+001E and a name (FletRecordDefinition.runtimeTypeKey); NULL in
     * a program that an older frog wrote. */
    const char *key;
    /* The types of its fields as the runtime names them (fletllvm_mod_set_record_type); NULL in most programs. */
    const char **types;
} FletLlvmRecordDesc;

struct FletLlvmModule {
    int32_t global_count;
    const char **global_names;
    FrogletValue *globals;
    int32_t const_count;
    FrogletValue *consts;
    int32_t func_count;
    FletLlvmFuncDesc *funcs;
    int32_t class_count;
    FletLlvmClassDesc *classes;
    /* The value of each enum variant that holds nothing, one cell each, the enums' variants one enum after the other:
     * the code reads its address off this one, at offset 72. Their counts start so high that they are never freed; a
     * thread has its own, as it has its constants. */
    FrogletRecordHeader *enum_cells;
    /* Where froglet_definitions is, which the code reads at offset 80 (FROGLET_SHORT_CELLS). */
    const void **definitions;
    /* In a worker, which shares the main thread's `classes`: `fields` holds the default texts of a class that has
     * any, and is NULL for any other. A text's count belongs to one thread. NULL in the main thread. */
    FletLlvmClassDesc *own_classes;
    int32_t enum_count;
    FletLlvmEnumDesc *enums;
    int32_t record_count;
    FletLlvmRecordDesc *records;
    int32_t native_count;
    const char **natives;
    /* Per string constant, made on first use and kept: its C string, and what a type test against it needs. */
    char **const_cstrs;
    struct FletLlvmTypeTest *type_tests;
    /* The number of each native (fletllvm_native_number) and, on first use, of each method name constant
     * (fletllvm_method_id). */
    uint8_t *native_ids;
    uint8_t *method_ids;
    /* Per string constant, the Error whose message it is (fletllvm_made_error). */
    struct FletLlvmMadeError *made_errors;
    /* A worker's: every descriptor is the main thread's. */
    bool shared;
};
_Static_assert(offsetof(FletLlvmClassDesc, copied) == 22 && offsetof(FletLlvmModule, classes) == 64 && offsetof(FletLlvmModule, enum_cells) == 72 &&
    offsetof(FrogletClassDef, order) == 74 && offsetof(FrogletRecordDef, order) == 40, "the generated code reads these in place");
#if defined(FROGLET_SHORT_CELLS)
/* FullEmitter: numberIn and what writes a header in the frame (frameHeader); the cells of the variants that hold nothing. */
_Static_assert(offsetof(FletLlvmModule, definitions) == 80 && offsetof(FrogletRecordHeader, collector) == 4 &&
    offsetof(FrogletObject, collector) == 4 && FROGLET_PURPLE == FROGLET_COLOR_MASK, "the generated code reads these in place");
_Static_assert(sizeof(FrogletRecordHeader) == 8 && offsetof(FrogletRecordHeader, number) == 6 && sizeof(FrogletObject) == 8 &&
    offsetof(FrogletObject, number) == 6 && FROGLET_NUMBER_CELL_BOX == 7 && FROGLET_NUMBER_FIRST == 32, "the generated code reads these in place");
#else
_Static_assert(sizeof(FrogletRecordHeader) == 16 && sizeof(FrogletObject) == 16 && offsetof(FrogletObject, klass) == 8 &&
    offsetof(FrogletRecordHeader, definition) == 8, "the code of a frog older than FROGLET_SHORT_CELLS reads these in place");
#endif
#include "fletllvm-places.h"

#ifdef FROGLET_RT_WORKERS
/* The main thread's module, once it is made. */
static FletLlvmModule *fletllvm_main_mod;
#endif

/* A failure whose message was written for it, `message` on the heap, which goes to it: an Error that catches it holds
 * it, and nothing does once that is gone. `code` lasts by itself. */
FROGLET_SMALL static void fletllvm_fail_with(FrogletStatus *status, const char *code, char *message) {
    FrogletErrorObject *texts = message != NULL ? (FrogletErrorObject *)calloc(1, sizeof *texts) : NULL;
    if (texts == NULL || froglet_failed(status)) {
        free(message);
        free(texts);
        froglet_fail(status, code, "The text of this failure could not be kept.");
        return;
    }
    texts->value = froglet_null();
    texts->code = code;
    texts->message = texts->owned_message = message;
    texts->references = 1;
    froglet_error_value error = { code, message, -1, 0, 0, true, NULL, texts };
    froglet_throw(status, error);
    froglet_error_texts_release(texts);
}

static char *fletllvm_copied(const char *text) {
    size_t size = strlen(text) + 1;
    char *copy = (char *)malloc(size);
    return copy != NULL ? (char *)memcpy(copy, text, size) : NULL;
}

typedef struct FletLlvmText {
    char *text;
    size_t length;
} FletLlvmText;

FROGLET_SMALL static void fletllvm_say_list(FletLlvmText *to, const char *format, va_list values) {
    va_list again;
    va_copy(again, values);
    int more = vsnprintf(NULL, 0, format, again);
    va_end(again);
    char *grown = more < 0 ? NULL : (char *)realloc(to->text, to->length + (size_t)more + 1);
    if (grown == NULL)
        return;
    vsnprintf(grown + to->length, (size_t)more + 1, format, values);
    to->text = grown;
    to->length += (size_t)more;
}

/* Adds to a text; it stays as it is when there is no memory. */
FROGLET_SMALL static void fletllvm_say(FletLlvmText *to, const char *format, ...) {
    va_list values;
    va_start(values, format);
    fletllvm_say_list(to, format, values);
    va_end(values);
}

/* A failure whose message is written here. */
FROGLET_SMALL static void fletllvm_fail_saying(FrogletStatus *status, const char *code, const char *format, ...) {
    FletLlvmText message = { NULL, 0 };
    va_list values;
    va_start(values, format);
    fletllvm_say_list(&message, format, values);
    va_end(values);
    fletllvm_fail_with(status, code, message.text);
}

static const char *fletllvm_runtime_type_name(FletLlvmModule *mod, const FrogletValue *value);

/* FLET2005, an argument of another kind than the parameter's, as the virtual machine words it. */
FROGLET_SMALL static void fletllvm_fail_parameter(FletLlvmModule *mod, const FrogletValue *given, const char *parameter,
    const char *type, FrogletStatus *status) {
    fletllvm_fail_saying(status, "FLET2005", "Parameter '%s' expects '%s', but received '%s'.", parameter, type,
        fletllvm_runtime_type_name(mod, given));
}

/* The first and the second unit of a surrogate pair. */
static inline bool fletllvm_is_high(uint32_t unit) { return unit >= 0xD800u && unit <= 0xDBFFu; }
static inline bool fletllvm_is_low(uint32_t unit) { return unit >= 0xDC00u && unit <= 0xDFFFu; }

/* The UTF-8 bytes of the units [from, to), a surrogate alone counted as the three of U+FFFD; `alone`, when it is asked
 * for, is set when there is one. */
static int64_t fletllvm_utf8_length(const FrogletString *text, int64_t from, int64_t to, bool *alone) {
    int64_t bytes = to - from;
    if (!text->wide) {
        const uint8_t *units = froglet_text_bytes(text);
        for (int64_t at = from; at < to; at++)
            bytes += units[at] >> 7;
        return bytes;
    }
    const uint16_t *units = froglet_text_wide_units(text);
    for (int64_t at = from; at < to; at++) {
        uint32_t unit = units[at];
        if (unit < 0x80u)
            continue;
        if (unit < 0x800u) {
            bytes++;
        } else if (fletllvm_is_high(unit) && at + 1 < to && fletllvm_is_low(units[at + 1])) {
            bytes += 2;
            at++;
        } else {
            bytes += 2;
            if (alone != NULL && unit >= 0xD800u && unit <= 0xDFFFu)
                *alone = true;
        }
    }
    return bytes;
}

/* The network a program may listen on (fletllvm-http.h): any address when nothing holds it, or when it is granted without
 * an endpoint. An endpoint is written as FletNetGrant.ToString does: host, host:port or [host]:port, in lower case. */
static struct {
    bool held;
    bool granted;
    const char **endpoints;
    size_t count;
    const char *manifest;
} fletllvm_net_grants;

/* The folder that a program `frog build` made is in, its file's links followed, or the one a library is in, never its
 * host's: its relative paths start there, so that it can be moved with its files. It is the file the system runs, never
 * the name the program was started under. On the heap; NULL when it cannot be told. */
FROGLET_SMALL static char *fletllvm_home_folder(void) {
#if defined(__wasm__) && !defined(FLETLLVM_NO_MAIN)
    /* It has no file there: its host gives it the folders it may see, from the one it starts in. */
    return froglet_grants_folder(".", NULL);
#else
    char file[4096] = "";
#if defined(_WIN32)
    HMODULE module = NULL;
#if defined(FLETLLVM_NO_MAIN)
    if (!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
            (LPCWSTR)(void *)&fletllvm_home_folder, &module))
        return NULL;
#endif
    wchar_t wide[2048];
    DWORD length = GetModuleFileNameW(module, wide, 2048);
    if (length > 0 && length < 2048)
        WideCharToMultiByte(CP_UTF8, 0, wide, -1, file, (int)sizeof file, NULL, NULL);
#elif defined(FLETLLVM_NO_MAIN) && defined(__linux__)
    /* The file its code was read from. dladdr would give the name its host asked for, "./libnote.so", from a folder that
     * the host may have left since; and, for a library in the host's own file, the name the host was started under. */
    FILE *maps = fopen("/proc/self/maps", "r");
    char line[sizeof file + 128];
    while (maps != NULL && file[0] == '\0' && fgets(line, sizeof line, maps) != NULL) {
        unsigned long from, to, here = (unsigned long)(uintptr_t)&fletllvm_home_folder;
        const char *name = strchr(line, '/');
        if (name != NULL && sscanf(line, "%lx-%lx", &from, &to) == 2 && here >= from && here < to)
            snprintf(file, sizeof file, "%.*s", (int)strcspn(name, "\n"), name);
    }
    if (maps != NULL)
        fclose(maps);
#elif defined(FLETLLVM_NO_MAIN)
    Dl_info image;
    if (dladdr((const void *)&fletllvm_home_folder, &image) != 0 && image.dli_fname != NULL && image.dli_fname[0] == '/' &&
        strlen(image.dli_fname) < sizeof file)
        strcpy(file, image.dli_fname);
#elif defined(__APPLE__)
    uint32_t size = sizeof file;
    if (_NSGetExecutablePath(file, &size) != 0)
        file[0] = '\0';
#elif defined(__linux__)
    ssize_t length = readlink("/proc/self/exe", file, sizeof file - 1);
    file[length > 0 ? length : 0] = '\0';
#endif
    /* Linux names so a file made in memory, which is in no folder: it would be given "/". */
    char *folder = file[0] == '\0' || strncmp(file, "/memfd:", 7) == 0 ? NULL : froglet_grants_folder(file, NULL);
    size_t end = folder == NULL ? 0 : strlen(folder);
    while (end > 0 && folder[end - 1] != '/' && folder[end - 1] != '\\')
        end--;
    /* The separator of a root stays: "/", "C:\". */
    if (end > 1 && folder[end - 2] != ':')
        end--;
    if (folder != NULL)
        folder[end] = '\0';
    return folder;
#endif
}

/* That folder once it is asked for; NULL for a program that has its project's. */
static const char *fletllvm_home;

static bool fletllvm_is_rooted(const char *path) {
#if defined(_WIN32)
    if (path[0] == '\\' || (path[0] != '\0' && path[1] == ':' && (path[2] == '\\' || path[2] == '/')))
        return true;
#endif
    return path[0] == '/';
}

/* Whether a folder is the root of a disk, "/" or "C:\". */
static bool fletllvm_is_root(const char *folder) {
    return folder[0] == '\0' || folder[1] == '\0' || (folder[1] == ':' && (folder[2] == '\0' || folder[3] == '\0'));
}

/* What this program may reach of the files, the environment and the network, as whoever built it wrote it
 * (Tools/FrogCliSelfHost/src/Cli/RuntimeGrants.flet): fields that end with a zero, each a letter and a text. B: the
 * folder relative paths start from, or nothing for the program's own (fletllvm_home_folder); M: the manifest's name, which a refusal gives; W, R: a folder to read and write, or
 * to read; E: the environment, every variable of it unless V names some; N: the network, every endpoint of it unless H
 * names some. The program does not start when a folder is a device's. For one that is in the root of a disk, "/" or "C:\",
 * `capability fs` alone would be the whole disk: it has the folders it names there, "data", and never the disk itself. */
void fletllvm_program_grants(const char *text, int64_t length, FrogletStatus *status) {
    size_t fields = 0;
    for (int64_t i = 0; i < length; i++)
        fields += text[i] == 0;
    const char **lists = (const char **)calloc(4 * fields + 1, sizeof *lists);
    if (lists == NULL) {
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "Out of memory reading what the program may reach.");
        return;
    }
    bool at_root = false;
    const char **folders = lists, **read_only = lists + fields, **variables = lists + 2 * fields;
    FrogletRuntimeGrants grants = {
        false, NULL, folders, 0, read_only, 0, false, variables, 0, "project.pad", NULL
    };
    fletllvm_net_grants.held = true;
    /* A library comes here each time it starts. */
    fletllvm_net_grants.granted = false;
    fletllvm_net_grants.count = 0;
    froglet_os_programs_held = true;
    fletllvm_net_grants.endpoints = lists + 3 * fields;
    for (const char *field = text; field < text + length; field += strlen(field) + 1) {
        const char *value = field + 1;
        if (field[0] == 'N')
            fletllvm_net_grants.granted = true;
        else if (field[0] == 'H')
            fletllvm_net_grants.endpoints[fletllvm_net_grants.count++] = value;
        else if (field[0] == 'M')
            grants.manifest_name = value;
        else if (field[0] == 'B') {
            grants.base_directory = value[0] != '\0' ? value : fletllvm_home_folder();
            if (grants.base_directory == NULL) {
                free(lists);
                froglet_fail(status, "FLET3005", "The folder this program is in cannot be told, and its files are looked for there.");
                return;
            }
            fletllvm_home = value[0] == '\0' ? grants.base_directory : NULL;
#if !defined(__wasm__) /* whose "/" is what its host gives it */
            at_root = value[0] == '\0' && fletllvm_is_root(grants.base_directory);
#endif
        } else if (field[0] == 'E')
            grants.env_granted = true;
        else if (field[0] == 'V')
            variables[grants.env_pattern_count++] = value;
        else if (field[0] == 'W' || field[0] == 'R') {
            char *folder = froglet_grants_folder(value, grants.base_directory);
            if (folder == NULL) {
                char message[512];
                snprintf(message, sizeof message, "%s grants the folder '%s', which is a device, or whose links never end: "
                    "it is never granted.", grants.manifest_name, value);
                fletllvm_fail_with(status, "FLET3006", fletllvm_copied(message));
                return;
            }
            if (at_root && !fletllvm_is_rooted(value) && fletllvm_is_root(folder)) {
                free(folder);
                continue;
            }
            if (field[0] == 'W')
                folders[grants.write_folder_count++] = folder;
            else
                read_only[grants.read_folder_count++] = folder;
        }
    }
    fletllvm_net_grants.manifest = grants.manifest_name;
    froglet_grants_init(&grants);
}

typedef enum FletLlvmAsked { FLETLLVM_READS, FLETLLVM_WRITES, FLETLLVM_VARIABLE } FletLlvmAsked;

/* A call the grants refused says which path or variable and the line that would grant it, as the virtual machine does. One
 * that found no file says in which folder it looked, when it is the program's own: its files may have stayed in the project. */
FROGLET_SMALL static void fletllvm_say_refusal(FrogletStatus *status, FrogletValue asked, FletLlvmAsked how) {
    if (!froglet_failed(status))
        return;
    if (strcmp(status->code, "FLET3005") == 0 && fletllvm_home != NULL && status->message != NULL) {
        char *path = froglet_text_to_cstr(froglet_as_text(asked));
        FletLlvmText said = { NULL, 0 };
        if (path != NULL && !fletllvm_is_rooted(path))
            fletllvm_say(&said, "%s It is '%s' in %s, the folder this program is in.", status->message, path, fletllvm_home);
        free(path);
        if (said.text != NULL) {
            status->code = status->message = NULL;
            fletllvm_fail_with(status, "FLET3005", said.text);
        }
        return;
    }
    if (strcmp(status->code, "FLET3006") != 0)
        return;
    char *name = froglet_text_to_cstr(froglet_as_text(asked));
    char *message = name == NULL ? NULL : how == FLETLLVM_VARIABLE ? froglet_grants_env_refusal(name)
        : froglet_grants_file_refusal(name, how == FLETLLVM_WRITES);
    free(name);
    if (message == NULL)
        return;
    status->code = status->message = NULL;
    fletllvm_fail_with(status, "FLET3006", message);
}

/* What str gives of a value, in UTF-8 and on the heap; NULL when it cannot be displayed. */
static char *fletllvm_display(FrogletValue value) {
    FrogletStatus showing = FROGLET_OK;
    FrogletValue shown = froglet_text_display_value(value, &showing);
    char *text = showing.code == NULL && shown.kind == FROGLET_STRING ? froglet_text_to_cstr(froglet_as_text(shown)) : NULL;
    froglet_release(&shown);
    return text;
}

/* The virtual machine's failure for a missing key (FletVirtualMachine.TryGetIndex): FLET2502, "<kind> does not contain
 * key '<the key's display>'." `shown` is that display, or null. */
FROGLET_SMALL static void fletllvm_fail_missing_text(FrogletStatus *status, const char *kind, FrogletValue shown) {
    if (froglet_failed(status))
        return;
    char *text = shown.kind == FROGLET_STRING ? froglet_text_to_cstr(froglet_as_text(shown)) : NULL;
    fletllvm_fail_saying(status, FROGLET_MAP_MISSING_KEY, "%s does not contain key '%s'.", kind, text != NULL ? text : "?");
    free(text);
}

FROGLET_SMALL static void fletllvm_fail_missing_key(FrogletStatus *status, const char *kind, const FrogletValue *key) {
    if (froglet_failed(status))
        return;
    char *text = fletllvm_display(*key);
    fletllvm_fail_saying(status, FROGLET_MAP_MISSING_KEY, "%s does not contain key '%s'.", kind, text != NULL ? text : "?");
    free(text);
}

/* Thread-local active module pointer so froglet-rt callbacks (e.g. closure invoke) can reach FletLlvmModule. */
static FROGLET_RT_TLS FletLlvmModule *fletllvm_active_mod = NULL;

/* ── Universal dynamic collection definitions ────────────────────────────────────────────────────────────── */

static const FrogletListDef fletllvm_any_list_def = {
    "List<Any>", FROGLET_INTEGER /* unused when holds_references */, sizeof(FrogletValue), NULL, true, true
};

/* The same for values that are never part of a cycle (fletllvm_create_plain_list). */
static const FrogletListDef fletllvm_plain_list_def = {
    "List<Any>", FROGLET_INTEGER, sizeof(FrogletValue), NULL, true, false
};

static const FrogletListDef fletllvm_u8_list_def = {
    "List<UInt8>", FROGLET_SLOT_UINT8, sizeof(uint8_t), NULL, false, false
};

#include "fletllvm-collections.h"
#include "fletllvm-texts.h"

/* Whether a list holds bytes (fletllvm_u8_list_def), not values. */
static bool fletllvm_holds_bytes(const FrogletList *list) {
    return list->definition->element_kind == FROGLET_SLOT_UINT8 && !list->definition->holds_references;
}

/* A map of values that are never part of a cycle (fletllvm_create_plain_map), held as any. */
static const FrogletMapDef fletllvm_plain_map_def = FLETLLVM_TABLE("Map<Any, Any>", FROGLET_MAP_ANY, 8, 16, FROGLET_MAP_ANY, 16, false);

/* fletllvm-collections-rt.h */
static int64_t fletllvm_map_find(const FrogletMap *map, FrogletValue key, FrogletStatus *status);
static int64_t fletllvm_map_store(FrogletMap *map, FrogletValue key, FrogletStatus *status);
static FrogletValue fletllvm_new_map(const FrogletMapDef *definition, FrogletStatus *status);

/* fletllvm-typed.h */
static const FrogletListDef *fletllvm_list_def(FletLlvmModule *mod, int32_t form);

typedef struct FletLlvmPersistentEntry {
    FrogletValue key;
    FrogletValue value;
} FletLlvmPersistentEntry;

static uint32_t fletllvm_persistent_key_hash(FrogletValue key);
static bool fletllvm_persistent_keys_equal(FrogletValue left, FrogletValue right);

static const FrogletChampDef fletllvm_any_persistent_map_def = {
    "PersistentMap<Any, Any>",
    FROGLET_MAP_ANY,
    FROGLET_MAP_ANY,
    (uint16_t)sizeof(FletLlvmPersistentEntry),
    (uint16_t)offsetof(FletLlvmPersistentEntry, key),
    (uint16_t)offsetof(FletLlvmPersistentEntry, value),
    fletllvm_persistent_key_hash,
    fletllvm_persistent_keys_equal
};

/* What the virtual machine calls a collection beside List, Map and Set, its type and its kind alike; NULL for a value of
 * another kind. */
static const char *fletllvm_collection_name(uint8_t kind) {
    switch (kind) {
        case FROGLET_DEQUE: return "Deque";
        case FROGLET_PRIORITY_QUEUE: return "PriorityQueue";
        case FROGLET_PERSISTENT_LIST: return "PersistentList";
        case FROGLET_PERSISTENT_MAP: return "PersistentMap";
        case FROGLET_SORTED_SET: return "SortedSet";
        case FROGLET_SORTED_MAP: return "SortedMap";
        case FROGLET_SLOT_MAP: return "SlotMap";
        default: return NULL;
    }
}

/* std.json: Json is a class of the runtime's, its documents and members (needs the names and definitions above). */
#include "fletllvm-json.h"

/* Dynamic object cell: FrogletObject header, then its fields, a FrogletValue each unless its class says otherwise
 * (FrogletClassDef.places). */
typedef struct FletLlvmObjectCell {
    FrogletObject header;
    FrogletValue fields[];
} FletLlvmObjectCell;

/* Where field `index` of an object of class `klass` is and how it is held. */
static inline FrogletPlace fletllvm_place(const FrogletClassDef *klass, int32_t index) {
    if (klass->places != NULL)
        return klass->places[index];
    return (FrogletPlace){ FROGLET_PLACE_WIDE, (uint16_t)(sizeof(FrogletObject) + (size_t)index * sizeof(FrogletValue)) };
}

static inline FrogletValue fletllvm_field(const FrogletObject *object, int32_t index) {
    FrogletPlace place = fletllvm_place(froglet_class_of(object), index);
    return froglet_place_read((const char *)object + place.offset, place.tag);
}

/* `value`, whose count goes with it, in the place of field `index`: the count of what was there is given back. */
static void fletllvm_field_move(FrogletObject *object, int32_t index, FrogletValue value) {
    FrogletPlace place = fletllvm_place(froglet_class_of(object), index);
    FrogletValue old = froglet_place_read((const char *)object + place.offset, place.tag);
    froglet_place_write((char *)object + place.offset, place.tag, value);
    froglet_release(&old);
}

static void fletllvm_part_move(FrogletRecord *record, int32_t index, FrogletValue value) {
    FrogletValue old = froglet_record_part(record, index);
    froglet_record_set_part(record, index, value);
    froglet_release(&old);
}

/* Dynamic reference cell (for ref parameters & lvalues): stored as a FrogletObject with a sentinel class. */
typedef enum FletLlvmRefKind {
    FLETLLVM_REF_PTR = 0,
    FLETLLVM_REF_CELL = 1,
    FLETLLVM_REF_FIELD = 2,
    FLETLLVM_REF_INDEX = 3
} FletLlvmRefKind;

typedef struct FletLlvmRefCell {
    FrogletObject header;
    FrogletValue target;
    FrogletValue key;
    FrogletValue *slot_ptr;
    FrogletCell *upvalue_cell;
    int32_t field_idx;
    int32_t class_id;
    uint8_t ref_kind;
} FletLlvmRefCell;

static const uint16_t fletllvm_ref_offsets[2] = {
    (uint16_t)offsetof(FletLlvmRefCell, target),
    (uint16_t)offsetof(FletLlvmRefCell, key)
};

static const FrogletClassDef fletllvm_ref_class_def = {
    "$Ref", (uint16_t)sizeof(FletLlvmRefCell), 2, false, fletllvm_ref_offsets,
    NULL, NULL, NULL, 0, 0, NULL, NULL, 0, FROGLET_NUMBERED(REFERENCE)
};

/* Cell wrapper object (so captured locals/globals can live in FrogletValue slots safely). */
typedef struct FletLlvmCellBox {
    FrogletObject header;
    FrogletValue value;
} FletLlvmCellBox;

static const uint16_t fletllvm_cell_box_offsets[1] = {
    (uint16_t)offsetof(FletLlvmCellBox, value)
};

/* Not static: the generated code compares an object's class to it (FullWriter.unboxed). */
const FrogletClassDef fletllvm_cell_box_class_def = {
    "$Cell", (uint16_t)sizeof(FletLlvmCellBox), 1, true, fletllvm_cell_box_offsets,
    NULL, NULL, NULL, 0, 0, NULL, NULL, 0, FROGLET_NUMBERED(CELL_BOX)
};

/* Closure invoke trampoline for FrogletClosure (used by froglet_future_then & dynamic calls). */
static FrogletValue fletllvm_closure_trampoline(FrogletClosure *closure, const FrogletValue *arguments, FrogletStatus *status) {
    FletLlvmModule *mod = fletllvm_active_mod;
    if (mod == NULL || closure == NULL) {
        froglet_fail(status, "FLET2005", "Cannot invoke closure without active module.");
        return froglet_null();
    }
    FletLlvmFuncDesc *desc = (FletLlvmFuncDesc *)(void *)((char *)closure->definition - offsetof(FletLlvmFuncDesc, rt_def));
    FrogletValue ret = froglet_null();
    if (froglet_failed(status))
        return ret; /* a function starts with a clean status (FullWriter.cleanStatus) */
    /* A compiled function borrows its arguments for the call (FullEmitter reads a parameter it never assigns where
     * the caller put it): they are held here, as a compiled caller holds them in its own slots, so that the C
     * runtime's own (a collection's elements, a future's result) stay alive whatever the function does to them. */
    int32_t count = desc->param_count;
    FrogletValue held_buf[16];
    FrogletValue *held = count <= 16 ? held_buf : (FrogletValue *)malloc((size_t)count * sizeof(FrogletValue));
    if (held == NULL) {
        froglet_fail(status, "FLET2005", "Out of memory.");
        return ret;
    }
    for (int32_t i = 0; i < count; i++)
        held[i] = froglet_retain(arguments[i]);
    desc->fn(mod, (FletLlvmClosure *)closure, held, count, &ret, status);
    for (int32_t i = 0; i < count; i++)
        froglet_release(&held[i]);
    if (held != held_buf)
        free(held);
    return ret;
}

/* Helper to find FletLlvmClassDesc from FrogletClassDef. */
static FletLlvmClassDesc *fletllvm_class_of(const FrogletClassDef *def) {
#if defined(FROGLET_SHORT_CELLS)
    /* The runtime's own have the first numbers. */
    if (def == NULL || def->number < FROGLET_NUMBER_FIRST)
        return NULL;
#else
    if (def == NULL || def == &fletllvm_ref_class_def || def == &fletllvm_cell_box_class_def || def->order == FROGLET_CLASS_OF_HOST ||
            def == &froglet_future_class || def == &froglet_future_link_class || def->order == FROGLET_CLASS_OF_FOREIGN)
        return NULL;
#ifdef FROGLET_RT_WORKERS
    /* The C runtime's own handles (a Worker, a WorkerChannel, a channel's step) belong to no program class. */
    if (def == &froglet_worker_class || def == &froglet_channel_class || def == &froglet_worker_step_class)
        return NULL;
#endif
#endif
    return (FletLlvmClassDesc *)(void *)((char *)def - offsetof(FletLlvmClassDesc, rt_def));
}

/* The program's class `value` is an object of; NULL for any other value, an object of the runtime's own among them. */
static FletLlvmClassDesc *fletllvm_class_of_value(const FrogletValue *value) {
    return value->kind == FROGLET_OBJECT ? fletllvm_class_of(froglet_class_of((const FrogletObject *)value->payload.reference)) : NULL;
}

static FletLlvmRecordDesc *fletllvm_record_of(const FrogletRecordDef *def) {
    return (FletLlvmRecordDesc *)(void *)((char *)def - offsetof(FletLlvmRecordDesc, rt_def));
}

/* Whether a type name that starts with a record's key (\x1F...\x1E<name>) means the record `definition` is of. */
static bool fletllvm_means_record(const char *type_name, const FrogletRecordDef *definition) {
    const char *key = fletllvm_record_of(definition)->key;
    const char *separator = strchr(type_name, '\x1E');
    if (separator == NULL)
        return false;
    if (key != NULL)
        return strlen(key) == (size_t)(separator - type_name) && memcmp(key, type_name, strlen(key)) == 0;
    /* Without the keys, by their names, before which this one can have that of a module (checks.Stream). */
    const char *dot = strrchr(separator, '.');
    return strcmp(dot != NULL ? dot + 1 : separator + 1, definition->name) == 0;
}

/* Helper to read string constant C-string from module. */
/* The module's constants never change once registered, so their C strings are made once and kept with the module:
 * callers must not free them. */
static char *fletllvm_const_cstr(FletLlvmModule *mod, int32_t idx) {
    if (idx < 0 || idx >= mod->const_count || mod->consts[idx].kind != FROGLET_STRING)
        return NULL;
    if (mod->const_cstrs == NULL) {
        mod->const_cstrs = (char **)calloc((size_t)mod->const_count, sizeof(char *));
        if (mod->const_cstrs == NULL)
            return NULL;
    }
    if (mod->const_cstrs[idx] == NULL)
        mod->const_cstrs[idx] = froglet_text_to_cstr(froglet_as_text(mod->consts[idx]));
    return mod->const_cstrs[idx];
}

/* The number of the native method a name constant names, worked out on its first use; `text` is its C string. */
static uint8_t fletllvm_method_number(const char *text) {
#define X(NAME) if (strcmp(text, #NAME) == 0) return FLETLLVM_M_##NAME;
    FLETLLVM_METHOD_NAMES(X)
#undef X
    return FLETLLVM_M_OTHER;
}

FROGLET_MAYBE_UNUSED static uint8_t fletllvm_method_id(FletLlvmModule *mod, int32_t idx, const char *text) {
    if (mod->method_ids == NULL) {
        mod->method_ids = (uint8_t *)calloc((size_t)mod->const_count, 1);
        if (mod->method_ids == NULL)
            return fletllvm_method_number(text);
    }
    if (mod->method_ids[idx] == FLETLLVM_M_UNSET)
        mod->method_ids[idx] = fletllvm_method_number(text);
    return mod->method_ids[idx];
}

/* ── Module registration ─────────────────────────────────────────────────────────────────────────────────── */

/* The threshold of the cycle collector of a program that was built with its own (FROG_RUNTIME_GC_THRESHOLD), said before
 * it allocates anything. */
void fletllvm_mod_set_collector(int64_t candidates) {
    froglet_default_gc_threshold = candidates;
}

FROGLET_SMALL void fletllvm_mod_init(FletLlvmModule *mod,
    int32_t global_count, int32_t const_count, int32_t func_count,
    int32_t class_count, int32_t enum_count, int32_t record_count,
    int32_t native_count, FrogletStatus *status) {
    memset(mod, 0, sizeof(*mod));
#ifdef FROGLET_RT_WORKERS
    if (fletllvm_main_mod != NULL) {
        /* A worker's module: the main thread's, but for its globals and its constants. */
        FletLlvmModule *main = fletllvm_main_mod;
        mod->shared = true;
        mod->global_count = global_count;
        mod->global_names = main->global_names;
        mod->const_count = const_count;
        mod->func_count = func_count;
        mod->funcs = main->funcs;
        mod->class_count = class_count;
        mod->classes = main->classes;
        mod->enum_count = enum_count;
        mod->enums = main->enums;
        mod->record_count = record_count;
        mod->records = main->records;
        mod->native_count = native_count;
        mod->natives = main->natives;
        mod->native_ids = main->native_ids;
        mod->globals = (FrogletValue *)calloc((size_t)global_count + 1, sizeof(FrogletValue));
        mod->consts = (FrogletValue *)calloc((size_t)const_count + 1, sizeof(FrogletValue));
        mod->own_classes = (FletLlvmClassDesc *)calloc((size_t)class_count + 1, sizeof(FletLlvmClassDesc));
        if (!mod->globals || !mod->consts || !mod->own_classes) {
            mod->global_count = mod->const_count = mod->class_count = 0;
            froglet_fail(status, FROGLET_OUT_OF_MEMORY, "Out of memory initializing module metadata.");
        }
        fletllvm_active_mod = mod;
        return;
    }
#endif
    mod->global_count = global_count;
    mod->const_count = const_count;
    mod->func_count = func_count;
    mod->class_count = class_count;
    mod->enum_count = enum_count;
    mod->record_count = record_count;
    mod->native_count = native_count;
    if (global_count > 0) {
        mod->global_names = (const char **)calloc((size_t)global_count, sizeof(const char *));
        mod->globals = (FrogletValue *)calloc((size_t)global_count, sizeof(FrogletValue));
    }
    if (const_count > 0)
        mod->consts = (FrogletValue *)calloc((size_t)const_count, sizeof(FrogletValue));
    if (func_count > 0)
        mod->funcs = (FletLlvmFuncDesc *)calloc((size_t)func_count, sizeof(FletLlvmFuncDesc));
    if (class_count > 0)
        mod->classes = (FletLlvmClassDesc *)calloc((size_t)class_count, sizeof(FletLlvmClassDesc));
    if (enum_count > 0)
        mod->enums = (FletLlvmEnumDesc *)calloc((size_t)enum_count, sizeof(FletLlvmEnumDesc));
    if (record_count > 0)
        mod->records = (FletLlvmRecordDesc *)calloc((size_t)record_count, sizeof(FletLlvmRecordDesc));
    if (native_count > 0)
        mod->natives = (const char **)calloc((size_t)native_count, sizeof(const char *));
    if (native_count > 0)
        mod->native_ids = (uint8_t *)calloc((size_t)native_count, 1);
    if ((global_count > 0 && (!mod->global_names || !mod->globals)) ||
        (const_count > 0 && !mod->consts) || (func_count > 0 && !mod->funcs) ||
        (class_count > 0 && !mod->classes) || (enum_count > 0 && !mod->enums) ||
        (record_count > 0 && !mod->records) || (native_count > 0 && !mod->natives)) {
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "Out of memory initializing module metadata.");
    }
    fletllvm_active_mod = mod;
}

FletLlvmModule *fletllvm_module_alloc(void) {
    return (FletLlvmModule *)calloc(1, sizeof(FletLlvmModule));
}

void fletllvm_mod_set_global_name(FletLlvmModule *mod, int32_t index, const char *name) {
    if (!mod->shared && index >= 0 && index < mod->global_count)
        mod->global_names[index] = name;
}

void fletllvm_mod_set_native(FletLlvmModule *mod, int32_t index, const char *name) {
    if (!mod->shared && index >= 0 && index < mod->native_count) {
        mod->natives[index] = name;
        if (mod->native_ids != NULL)
            mod->native_ids[index] = fletllvm_native_number(name);
    }
}

void fletllvm_mod_set_const_null(FletLlvmModule *mod, int32_t index) {
    if (index >= 0 && index < mod->const_count)
        mod->consts[index] = froglet_null();
}

void fletllvm_mod_set_const_bool(FletLlvmModule *mod, int32_t index, bool value) {
    if (index >= 0 && index < mod->const_count)
        mod->consts[index] = froglet_from_bool(value);
}

void fletllvm_mod_set_const_i64(FletLlvmModule *mod, int32_t index, int64_t value) {
    if (index >= 0 && index < mod->const_count)
        mod->consts[index] = froglet_from_i64(value);
}

void fletllvm_mod_set_const_f64(FletLlvmModule *mod, int32_t index, double value) {
    if (index >= 0 && index < mod->const_count)
        mod->consts[index] = froglet_from_f64(value);
}

FROGLET_SMALL void fletllvm_mod_set_const_str(FletLlvmModule *mod, int32_t index, const char *utf8, int64_t byte_len, FrogletStatus *status) {
    if (index >= 0 && index < mod->const_count)
    {
        mod->consts[index] = froglet_text_from_utf8((const uint8_t *)utf8, (size_t)byte_len, status);
    }
}

void fletllvm_mod_set_const_length(FletLlvmModule *mod, int32_t index, double value, int32_t unit) {
    if (index >= 0 && index < mod->const_count)
        mod->consts[index] = froglet_from_length(value, (uint8_t)unit);
}

void fletllvm_mod_set_const_length_unit(FletLlvmModule *mod, int32_t index, int32_t unit) {
    if (index >= 0 && index < mod->const_count)
        mod->consts[index] = froglet_from_length_unit((uint8_t)unit);
}

FROGLET_SMALL void fletllvm_mod_set_func(FletLlvmModule *mod, int32_t index, FletLlvmFn fn, const char *name,
    int32_t param_count, int32_t capture_count, const char *return_type) {
    if (mod->shared || index < 0 || index >= mod->func_count)
        return;
    FletLlvmFuncDesc *d = &mod->funcs[index];
    d->fn = fn;
    d->name = name;
    d->return_type = return_type;
    d->param_count = param_count;
    d->capture_count = capture_count;
    d->params = param_count > 0 ? (FletLlvmParamDesc *)calloc((size_t)param_count, sizeof(FletLlvmParamDesc)) : NULL;
    d->rt_def.name = name;
    d->rt_def.signature = "";
    d->rt_def.parameter_count = param_count;
    d->rt_def.capture_count = capture_count;
    d->rt_def.invoke = fletllvm_closure_trampoline;
    d->rt_def.typed = NULL;
}

/* A method's direct entry, which a call site that remembers its receiver's class calls. */
FROGLET_SMALL void fletllvm_mod_set_direct(FletLlvmModule *mod, int32_t index, FletLlvmDirect direct) {
    if (mod->shared || index < 0 || index >= mod->func_count)
        return;
    mod->funcs[index].direct = direct;
    /* Every closure made of it holds it (fletllvm_callee), one that comes from another thread too. */
    mod->funcs[index].rt_def.typed = (FrogletMethod)direct;
}

void fletllvm_mod_set_func_param(FletLlvmModule *mod, int32_t func_index, int32_t param_index,
    const char *name, const char *type_name, bool is_ref) {
    if (mod->shared || func_index < 0 || func_index >= mod->func_count)
        return;
    FletLlvmFuncDesc *d = &mod->funcs[func_index];
    if (param_index >= 0 && param_index < d->param_count && d->params != NULL) {
        d->params[param_index].name = name;
        d->params[param_index].type_name = type_name;
        d->params[param_index].is_ref = is_ref;
    }
}

static inline size_t fletllvm_cell_size(size_t size) { return size < FROGLET_SMALLEST_CELL ? FROGLET_SMALLEST_CELL : size; }

FROGLET_SMALL void fletllvm_mod_set_class(FletLlvmModule *mod, int32_t index, int32_t id, const char *name,
    int32_t base_id, bool is_struct, bool is_error,
    int32_t field_count, int32_t method_count, int32_t assignable_count) {
    if (mod->shared || index < 0 || index >= mod->class_count)
        return;
    FletLlvmClassDesc *c = &mod->classes[index];
    c->id = id;
    c->name = name;
    c->base_id = base_id;
    c->is_struct = is_struct;
    c->copied = is_struct;
    c->is_error = is_error;
    c->field_count = field_count;
    c->method_count = method_count;
    c->assignable_count = assignable_count;
    c->fields = field_count > 0 ? (FletLlvmFieldDesc *)calloc((size_t)field_count, sizeof(FletLlvmFieldDesc)) : NULL;
    c->methods = method_count > 0 ? (FletLlvmMethodDesc *)calloc((size_t)method_count, sizeof(FletLlvmMethodDesc)) : NULL;
    c->assignable = assignable_count > 0 ? (const char **)calloc((size_t)assignable_count, sizeof(const char *)) : NULL;
    c->ref_offsets = field_count > 0 ? (uint16_t *)calloc((size_t)field_count, sizeof(uint16_t)) : NULL;
    for (int32_t i = 0; i < field_count; i++)
        c->ref_offsets[i] = (uint16_t)(sizeof(FrogletObject) + (size_t)i * sizeof(FrogletValue));
    c->rt_def.name = name;
    c->rt_def.cell_size = (uint16_t)fletllvm_cell_size(sizeof(FrogletObject) + (size_t)field_count * sizeof(FrogletValue));
    c->rt_def.reference_count = (uint16_t)field_count;
    c->rt_def.cyclic = true;
    c->rt_def.reference_offsets = c->ref_offsets;
    c->rt_def.boxed_fields = is_struct;
}

/* Makes the empty collection that a field of a new object starts with: by its default's number less 2, those that a class of the
 * program has (fletllvm_mod_load). */
typedef void (*FletLlvmMake)(int32_t form, FrogletValue *out, FrogletStatus *status);
static FletLlvmMake fletllvm_empties[9];

FROGLET_SMALL static void fletllvm_set_class_field(FletLlvmModule *mod, int32_t class_index, int32_t field_index,
    const char *name, const char *type_name, bool is_readonly, int32_t default_const_kind,
    int64_t default_i64, double default_f64, const char *default_str, int64_t default_str_len, FrogletStatus *status) {
    if (class_index < 0 || class_index >= mod->class_count)
        return;
    FletLlvmClassDesc *c = &mod->classes[class_index];
    if (field_index < 0 || field_index >= c->field_count)
        return;
    if (mod->shared) {
        /* A worker's: its own copy of a default text. */
        FletLlvmClassDesc *own = &mod->own_classes[class_index];
        if (default_const_kind != 5)
            return;
        if (own->fields == NULL)
            own->fields = (FletLlvmFieldDesc *)calloc((size_t)c->field_count, sizeof(FletLlvmFieldDesc));
        if (own->fields == NULL) {
            froglet_fail(status, FROGLET_OUT_OF_MEMORY, "Out of memory initializing module metadata.");
            return;
        }
        own->field_count = c->field_count;
        own->fields[field_index].default_value =
            froglet_text_from_utf8((const uint8_t *)default_str, (size_t)default_str_len, status);
        return;
    }
    FletLlvmFieldDesc *f = &c->fields[field_index];
    f->name = name;
    f->type_name = type_name;
    f->is_readonly = is_readonly;
    if (default_const_kind >= 100) {
        f->default_kind = default_const_kind - 100;
        f->default_value = froglet_null();
    } else {
        f->default_kind = 0;
        switch (default_const_kind) {
        case 1: f->default_value = froglet_from_bool(false); break;
        case 2: f->default_value = froglet_from_bool(true); break;
        case 3: f->default_value = froglet_from_i64(default_i64); break;
        case 4: f->default_value = froglet_from_f64(default_f64); break;
        case 5: f->default_value = froglet_text_from_utf8((const uint8_t *)default_str, (size_t)default_str_len, status); break;
        default: f->default_value = froglet_null(); break;
        }
    }
    if (c->is_error) {
        uint16_t offset = (uint16_t)(sizeof(FrogletObject) + (size_t)field_index * sizeof(FrogletValue));
        if (strcmp(name, "code") == 0)
            c->rt_def.error_code = offset;
        else if (strcmp(name, "message") == 0)
            c->rt_def.error_message = offset;
    }
}

void fletllvm_create_kind_7(int32_t form, FrogletValue *out, FrogletStatus *status);
void fletllvm_create_kind_17(int32_t form, FrogletValue *out, FrogletStatus *status);
void fletllvm_create_kind_18(int32_t form, FrogletValue *out, FrogletStatus *status);
void fletllvm_create_kind_19(int32_t form, FrogletValue *out, FrogletStatus *status);
void fletllvm_create_kind_20(int32_t form, FrogletValue *out, FrogletStatus *status);
void fletllvm_create_kind_21(int32_t form, FrogletValue *out, FrogletStatus *status);
void fletllvm_create_kind_22(int32_t form, FrogletValue *out, FrogletStatus *status);
void fletllvm_create_kind_23(int32_t form, FrogletValue *out, FrogletStatus *status);
void fletllvm_create_kind_24(int32_t form, FrogletValue *out, FrogletStatus *status);

/* Of a program that an older frog wrote, which does not say which collections its fields start with. */
void fletllvm_mod_set_class_field(FletLlvmModule *mod, int32_t class_index, int32_t field_index,
    const char *name, const char *type_name, bool is_readonly, int32_t default_const_kind,
    int64_t default_i64, double default_f64, const char *default_str, int64_t default_str_len, FrogletStatus *status) {
    static const FletLlvmMake all[9] = { fletllvm_create_kind_7, fletllvm_create_kind_17, fletllvm_create_kind_18, fletllvm_create_kind_19,
        fletllvm_create_kind_22, fletllvm_create_kind_23, fletllvm_create_kind_24, fletllvm_create_kind_20, fletllvm_create_kind_21 };
    if (default_const_kind >= 102 && default_const_kind <= 110)
        fletllvm_empties[default_const_kind - 102] = all[default_const_kind - 102];
    fletllvm_set_class_field(mod, class_index, field_index, name, type_name, is_readonly, default_const_kind, default_i64, default_f64,
        default_str, default_str_len, status);
}

FROGLET_SMALL void fletllvm_mod_set_class_field_form(FletLlvmModule *mod, int32_t class_index, int32_t field_index, int32_t form) {
    if (!mod->shared && class_index >= 0 && class_index < mod->class_count && field_index >= 0 &&
            field_index < mod->classes[class_index].field_count)
        mod->classes[class_index].fields[field_index].form = form;
}

FROGLET_SMALL void fletllvm_mod_set_class_method(FletLlvmModule *mod, int32_t class_index, int32_t method_index,
    const char *name, int32_t function_id, int32_t param_count) {
    if (mod->shared || class_index < 0 || class_index >= mod->class_count)
        return;
    FletLlvmClassDesc *c = &mod->classes[class_index];
    if (method_index >= 0 && method_index < c->method_count) {
        c->methods[method_index].name = name;
        c->methods[method_index].function_id = function_id;
        c->methods[method_index].param_count = param_count;
    }
}

FROGLET_SMALL void fletllvm_mod_set_class_assignable(FletLlvmModule *mod, int32_t class_index, int32_t idx, const char *name) {
    if (mod->shared || class_index < 0 || class_index >= mod->class_count)
        return;
    FletLlvmClassDesc *c = &mod->classes[class_index];
    if (idx >= 0 && idx < c->assignable_count)
        c->assignable[idx] = name;
}

FROGLET_SMALL void fletllvm_mod_set_enum(FletLlvmModule *mod, int32_t index, int32_t id, const char *name, int32_t variant_count) {
    if (mod->shared || index < 0 || index >= mod->enum_count)
        return;
    FletLlvmEnumDesc *e = &mod->enums[index];
    e->id = id;
    e->name = name;
    e->variant_count = variant_count;
    e->variant_names = variant_count > 0 ? (const char **)calloc((size_t)variant_count, sizeof(const char *)) : NULL;
    e->variant_defs = variant_count > 0 ? (FrogletRecordDef *)calloc((size_t)variant_count, sizeof(FrogletRecordDef)) : NULL;
}

FROGLET_SMALL void fletllvm_mod_set_enum_variant(FletLlvmModule *mod, int32_t enum_index, int32_t variant_index, const char *name) {
    if (mod->shared || enum_index < 0 || enum_index >= mod->enum_count)
        return;
    FletLlvmEnumDesc *e = &mod->enums[enum_index];
    if (variant_index >= 0 && variant_index < e->variant_count) {
        e->variant_names[variant_index] = name;
        e->variant_defs[variant_index].name = name;
        e->variant_defs[variant_index].field_count = 0;
        e->variant_defs[variant_index].cell_size = 0;
        e->variant_defs[variant_index].slots = NULL;
        e->variant_defs[variant_index].variant = (uint16_t)variant_index;
        e->variant_defs[variant_index].cyclic = true;
    }
}

FROGLET_SMALL static void fletllvm_mod_set_enum_type(FletLlvmModule *mod, int32_t enum_index, int32_t variant_index, int32_t part, const char *type_name) {
    if (mod->shared || enum_index < 0 || enum_index >= mod->enum_count)
        return;
    FletLlvmEnumDesc *e = &mod->enums[enum_index];
    if (variant_index < 0 || variant_index >= e->variant_count || e->arities == NULL || part < 0 || part >= e->arities[variant_index])
        return;
    if (e->types == NULL)
        e->types = (const char ***)calloc((size_t)e->variant_count, sizeof *e->types);
    if (e->types != NULL && e->types[variant_index] == NULL)
        e->types[variant_index] = (const char **)calloc((size_t)e->arities[variant_index], sizeof **e->types);
    if (e->types != NULL && e->types[variant_index] != NULL)
        e->types[variant_index][part] = type_name;
}

FROGLET_SMALL static void fletllvm_mod_set_record_type(FletLlvmModule *mod, int32_t record_index, int32_t field_index, const char *type_name) {
    if (mod->shared || record_index < 0 || record_index >= mod->record_count)
        return;
    FletLlvmRecordDesc *r = &mod->records[record_index];
    if (field_index < 0 || field_index >= r->field_count)
        return;
    if (r->types == NULL)
        r->types = (const char **)calloc((size_t)r->field_count, sizeof *r->types);
    if (r->types != NULL)
        r->types[field_index] = type_name;
}

FROGLET_SMALL void fletllvm_mod_set_record(FletLlvmModule *mod, int32_t index, int32_t id, const char *name, int32_t field_count) {
    if (mod->shared || index < 0 || index >= mod->record_count)
        return;
    FletLlvmRecordDesc *r = &mod->records[index];
    r->id = id;
    r->name = name;
    r->field_count = field_count;
    r->field_names = field_count > 0 ? (const char **)calloc((size_t)field_count, sizeof(const char *)) : NULL;
    r->field_types = field_count > 0 ? (const char **)calloc((size_t)field_count, sizeof(const char *)) : NULL;
    r->rt_def.name = name;
    r->rt_def.field_count = field_count;
    r->rt_def.cell_size = 0;
    r->rt_def.slots = NULL;
    r->rt_def.cyclic = true;
}

FROGLET_SMALL void fletllvm_mod_set_record_key(FletLlvmModule *mod, int32_t index, const char *key) {
    if (!mod->shared && index >= 0 && index < mod->record_count)
        mod->records[index].key = key;
}

FROGLET_SMALL void fletllvm_mod_set_record_field(FletLlvmModule *mod, int32_t record_index, int32_t field_index,
    const char *name, const char *type_name) {
    if (mod->shared || record_index < 0 || record_index >= mod->record_count)
        return;
    FletLlvmRecordDesc *r = &mod->records[record_index];
    if (field_index >= 0 && field_index < r->field_count) {
        r->field_names[field_index] = name;
        r->field_types[field_index] = type_name;
    }
}

/* Gives each class, record and variant its place in froglet_definitions, where FullEmitter expects it (classNumber,
 * passesTest): the classes by their orders, so that one and those that extend it follow one another, when each has one, else
 * as they come; then the records; then the enums' variants. */
static const FrogletRecordDef fletllvm_constant_error_def;
FROGLET_SMALL static void fletllvm_number_types(FletLlvmModule *mod, const int32_t *orders, int64_t variants, FrogletStatus *status) {
#if defined(FROGLET_SHORT_CELLS)
    mod->definitions = froglet_definitions;
    if (mod->shared)
        return;
    if ((int64_t)mod->class_count + mod->record_count + variants > FROGLET_DEFINITIONS - FROGLET_NUMBER_FIRST) {
        froglet_fail(status, "FLET2005", "A native program holds at most 65,504 classes, records and enum variants.");
        return;
    }
    froglet_number_definitions();
    froglet_definitions[FROGLET_NUMBER_REFERENCE] = &fletllvm_ref_class_def;
    froglet_definitions[FROGLET_NUMBER_CELL_BOX] = &fletllvm_cell_box_class_def;
    froglet_definitions[FROGLET_NUMBER_JSON_DOCUMENT] = &fletllvm_json_document_class;
    froglet_definitions[FROGLET_NUMBER_JSON] = &fletllvm_json_class;
    froglet_definitions[FROGLET_NUMBER_CONSTANT_ERROR] = &fletllvm_constant_error_def;
    bool ordered = orders != NULL;
    for (int32_t i = 0; i < mod->class_count && ordered; i++)
        ordered = (uint16_t)orders[i] != 0 && (uint16_t)orders[i] <= mod->class_count;
    int32_t next = FROGLET_NUMBER_FIRST + mod->class_count;
    for (int32_t i = 0; i < mod->class_count; i++) {
        FrogletClassDef *klass = &mod->classes[i].rt_def;
        klass->number = (uint16_t)(FROGLET_NUMBER_FIRST + (ordered ? (uint16_t)orders[i] - 1 : i));
        froglet_definitions[klass->number] = klass;
    }
    for (int32_t i = 0; i < mod->record_count; i++, next++) {
        mod->records[i].rt_def.number = (uint16_t)next;
        froglet_definitions[next] = &mod->records[i].rt_def;
    }
    for (int32_t i = 0; i < mod->enum_count; i++) {
        for (int32_t v = 0; v < mod->enums[i].variant_count; v++, next++) {
            mod->enums[i].variant_defs[v].number = (uint16_t)next;
            froglet_definitions[next] = &mod->enums[i].variant_defs[v];
        }
    }
#else
    (void)mod, (void)orders, (void)variants, (void)status;
#endif
}

FROGLET_SMALL void fletllvm_mod_types(FletLlvmModule *mod, const int32_t *orders, FrogletStatus *status) {
    int64_t variants = 0;
    for (int32_t i = 0; i < mod->enum_count; i++)
        variants += mod->enums[i].variant_count;
    mod->enum_cells = (FrogletRecordHeader *)calloc((size_t)variants + 1, sizeof(FrogletRecordHeader));
    if (mod->enum_cells == NULL) {
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "Out of memory initializing module metadata.");
        return;
    }
    fletllvm_number_types(mod, orders, variants, status);
    if (froglet_failed(status))
        return;
    FrogletRecordHeader *cell = mod->enum_cells;
    for (int32_t i = 0; i < mod->enum_count; i++) {
        if (!mod->shared)
            mod->enums[i].first_cell = (int32_t)(cell - mod->enum_cells);
        for (int32_t v = 0; v < mod->enums[i].variant_count; v++, cell++) {
            cell->references = INT32_MAX / 2;
            froglet_header_define(cell, &mod->enums[i].variant_defs[v]);
        }
    }
    if (orders == NULL || mod->shared || (int64_t)mod->class_count + mod->record_count + mod->enum_count > UINT16_MAX - 1)
        return;
    for (int32_t i = 0; i < mod->class_count; i++, orders++) {
        /* Beside its number: 2^24 for a type no value of which is ever part of a cycle, 2^25 for a struct that is shared. */
        mod->classes[i].rt_def.order = (uint16_t)*orders;
        if (*orders & 16777216)
            mod->classes[i].rt_def.cyclic = false;
        if (*orders & 33554432)
            mod->classes[i].copied = false;
    }
    for (int32_t i = 0; i < mod->record_count; i++, orders++) {
        mod->records[i].rt_def.order = (uint16_t)*orders;
        mod->records[i].rt_def.cyclic = (*orders & 16777216) == 0;
    }
    for (int32_t i = 0; i < mod->enum_count; i++, orders++) {
        for (int32_t v = 0; v < mod->enums[i].variant_count; v++) {
            mod->enums[i].variant_defs[v].order = (uint16_t)*orders;
            mod->enums[i].variant_defs[v].cyclic = (*orders & 16777216) == 0;
        }
    }
    /* After the types: whether a persistent collection can be part of a cycle (Kinds.markPlain). */
    froglet_persistent_cycles = *orders != 0;
}

/* Gives a class, a record or a variant `count` places by their `tags`; the size of its cell. */
FROGLET_SMALL static size_t fletllvm_place_parts(FrogletPlace *places, const uint32_t *tags, int32_t count) {
    size_t at = sizeof(FrogletObject);
    for (int32_t i = 0; i < count; i++) {
        places[i].tag = tags[i];
        places[i].offset = (uint16_t)at;
        at += tags[i] == FROGLET_PLACE_WIDE ? sizeof(FrogletValue) : sizeof(uint64_t);
    }
    return at;
}

/*
 * How the cells of the program's types are laid out, as the generated code reads and writes them (Kinds.layoutOf): for each
 * class, then each record, the tag of each field's place (FrogletPlace); for each enum, how many parts each variant has and
 * the most one has, then the tag of each. `total`: how many tags and variants there are, no less than the places needed.
 */
FROGLET_SMALL void fletllvm_mod_places(FletLlvmModule *mod, const uint32_t *tags, int32_t total, FrogletStatus *status) {
    if (mod->shared)
        return;
    size_t needed = (size_t)total;
    for (int32_t i = 0; i < mod->enum_count; i++)
        needed += (size_t)mod->enums[i].variant_count;
    FrogletPlace *places = (FrogletPlace *)calloc(needed + 1, sizeof *places);
    uint32_t *counted = (uint32_t *)calloc(needed + 1, sizeof *counted);
    if (places == NULL || counted == NULL) {
        free(places);
        free(counted);
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "Out of memory initializing module metadata.");
        return;
    }
    for (int32_t i = 0; i < mod->class_count; i++) {
        FletLlvmClassDesc *c = &mod->classes[i];
        FrogletClassDef *klass = &c->rt_def;
        klass->cell_size = (uint16_t)fletllvm_cell_size(fletllvm_place_parts(places, tags, c->field_count));
        klass->reference_count = 0;
        for (int32_t f = 0; f < c->field_count; f++) {
            if (!froglet_place_counted(tags[f]))
                continue;
            counted[klass->reference_count] = tags[f];
            c->ref_offsets[klass->reference_count++] = places[f].offset;
        }
        klass->places = places;
        klass->place_count = (uint16_t)c->field_count;
        klass->reference_tags = counted;
        counted += klass->reference_count;
        places += c->field_count;
        tags += c->field_count;
    }
    for (int32_t i = 0; i < mod->record_count; i++) {
        FrogletRecordDef *definition = &mod->records[i].rt_def;
        definition->cell_size = (uint16_t)fletllvm_cell_size(fletllvm_place_parts(places, tags, definition->field_count));
        definition->places = places;
        places += definition->field_count;
        tags += definition->field_count;
    }
    for (int32_t i = 0; i < mod->enum_count; i++) {
        FletLlvmEnumDesc *e = &mod->enums[i];
        const uint32_t *arities = tags;
        int32_t width = (int32_t)tags[e->variant_count];
        tags += e->variant_count + 1;
        fletllvm_place_parts(places, tags, width);
        for (int32_t v = 0; v < e->variant_count; v++) {
            FrogletRecordDef *definition = &e->variant_defs[v];
            definition->field_count = (int32_t)arities[v];
            definition->places = places;
            definition->cell_size = arities[v] == 0 ? (uint16_t)FROGLET_SMALLEST_CELL
                : (uint16_t)(places[arities[v] - 1].offset +
                    (places[arities[v] - 1].tag == FROGLET_PLACE_WIDE ? sizeof(FrogletValue) : sizeof(uint64_t)));
        }
        places += width;
        tags += width;
    }
}

/* ── Value lifecycle & globals/constants ─────────────────────────────────────────────────────────────────── */

void fletllvm_val_init_null(FrogletValue *slot) { *slot = froglet_null(); }
void fletllvm_val_release(FrogletValue *slot) { froglet_release(slot); }

/* What the generated code gives up with, where it does the work itself: each reports the error the runtime's function
 * for the same operation reports. */
FROGLET_SMALL void fletllvm_fail_overflow(FrogletStatus *status) {
    froglet_fail(status, FROGLET_OVERFLOW, "Integer arithmetic overflow.");
}

FROGLET_SMALL void fletllvm_fail_division(FrogletStatus *status) {
    froglet_fail(status, FROGLET_DIVIDE_BY_ZERO, "Division by zero.");
}

FROGLET_SMALL void fletllvm_fail_object(FrogletStatus *status, int32_t what) {
    if (what == 2)
        froglet_fail(status, "FLET2404", "Method calls on Froglet objects require an object receiver.");
    else
        froglet_fail(status, "FLET2401", "Field access requires a Froglet object.");
}

FROGLET_SMALL void fletllvm_fail_modified(FrogletStatus *status) {
    froglet_fail(status, "FLET2504", "A collection cannot be modified while it is being iterated.");
}

FROGLET_SMALL void fletllvm_fail_pop(FrogletStatus *status) {
    froglet_fail(status, FROGLET_LIST_EMPTY, "pop() requires a non-empty List.");
}

FROGLET_SMALL void fletllvm_fail_index(FrogletStatus *status) {
    froglet_fail(status, FROGLET_LIST_INDEX, "List index must be an Int within bounds.");
}

FROGLET_SMALL void fletllvm_fail_step(FrogletStatus *status) {
    froglet_fail(status, "FLET2505", "A range step cannot be zero.");
}

/* Code that Kinds.flet found never runs: reached all the same, it stops the program with an error rather than going
 * on with values of the wrong kind. */
void fletllvm_unreached(FrogletStatus *status) {
    froglet_fail(status, "FLET2005", "Internal error: the program reached code found unreachable when it was compiled.");
}

/* In the module's tables, in place of a function that nothing enters through them. */
void fletllvm_unreached_fn(FletLlvmModule *mod, FletLlvmClosure *env, FrogletValue *args, int32_t argc, FrogletValue *ret, FrogletStatus *status) {
    (void)mod; (void)env; (void)args; (void)argc; (void)ret;
    fletllvm_unreached(status);
}

/* A build with FROG_CHECK_KINDS=1: the kind of a value the code just loaded, against what Kinds.flet found it can be. */
void fletllvm_check_fact(uint64_t tag, int32_t fact, int32_t ip) {
    int32_t kind = (int32_t)(tag & 0xFFu), base = fact % 32;
    /* A Set to a SlotMap are facts 16 to 23 and kinds 32 to 39, a function is fact 24. */
    bool same = base == 24 ? kind == 10 : base >= 16 && base < 24 ? kind == base + 16 : kind == base;
    bool ok = kind == 0 ? fact >= 32 : base == 15 || (base == 10 ? kind == 2 || kind == 3 : base == 11 ? kind <= 3 : same);
    if (!ok) {
        fprintf(stderr, "[fletllvm] a value of kind %d where instruction %d takes fact %d\n", kind, ip, fact);
        fflush(stderr);
        abort();
    }
}

/* The same of an Int taken for one never below 0 (FullWriter.checkNatural), of a collection taken for one that does not change
 * while a loop goes through it (sameVersion), and of a status that holds no failure (cleanStatus). */
void fletllvm_check_natural(int64_t number, int32_t ip) {
    if (number < 0) {
        fprintf(stderr, "[fletllvm] %lld where instruction %d takes an Int never below 0\n", (long long)number, ip);
        fflush(stderr);
        abort();
    }
}

void fletllvm_check_still(int64_t version, int64_t started, int32_t ip) {
    if (version != started) {
        fprintf(stderr, "[fletllvm] a collection changed in the loop of instruction %d, taken for one that changes none\n", ip);
        fflush(stderr);
        abort();
    }
}

void fletllvm_check_clean(const FrogletStatus *status) {
    if (status->code != NULL) {
        fprintf(stderr, "[fletllvm] a failure where the code takes for granted that there is none: %s\n", status->code);
        fflush(stderr);
        abort();
    }
}

/* The numbers FullEmitter's inline reference counting (emitValueHelpers) writes into every unit. */
_Static_assert(FROGLET_FRAME_COUNT == 1073741823 && offsetof(FrogletCell, dynamic) == 5 && sizeof(FrogletCell) == 24 &&
    offsetof(FrogletClosure, typed) == 16, "FullWriter's frame cells, closures and calls of function values write and read these");
_Static_assert(FROGLET_RECORD == 4 && FROGLET_ERROR == 11 && FROGLET_SET == 32 && FROGLET_SLOT_MAP == 39 &&
    FROGLET_OBJECT == 9 && FROGLET_AUX_FRAME == 0x40u && FROGLET_AUX_CYCLIC == 0x80u &&
    offsetof(FrogletValue, kind) == 8 && offsetof(FrogletValue, auxiliary) == 9 && offsetof(FrogletValue, variant) == 10 && sizeof(FrogletValue) == 16,
    "FullEmitter's emitValueHelpers reads these kinds, flags and offsets");

/* What a frog of 2026-12-21 or before writes for a release: such a frog builds this one, with this runtime. */
void fletllvm_release_parts(void *cell, uint8_t kind, uint8_t auxiliary) {
    FrogletValue value = froglet_null();
    value.payload.reference = cell;
    value.kind = kind;
    value.auxiliary = auxiliary;
    froglet_release(&value);
}

/* A value from the two words the generated code passes one in (VEntry): its payload; its kind, and above it its
 * auxiliary byte and its variant. */
static inline FrogletValue fletllvm_value_of_words(uint64_t payload, uint64_t tag) {
    FrogletValue value = froglet_null();
    value.payload.bits = payload;
    value.kind = (uint8_t)tag;
    value.auxiliary = (uint8_t)(tag >> 8);
    value.variant = (uint16_t)(tag >> 16);
    return value;
}

/* The counts the generated code keeps itself (emitValueHelpers), where it leaves the rest to the runtime: a value of any
 * kind retained or released, out of line; and one whose count the code has just lowered, to nothing (its cell is freed)
 * or on a cell that can be on a cycle (it is remembered). */
static inline uint64_t fletllvm_word(FrogletValue value) { return (uint64_t)(uintptr_t)value.payload.reference; }

void fletllvm_keep(uint64_t payload, uint64_t tag) {
    froglet_retain(fletllvm_value_of_words(payload, tag));
}

void fletllvm_drop(uint64_t payload, uint64_t tag) {
    FrogletValue value = fletllvm_value_of_words(payload, tag);
    froglet_release(&value);
}

void fletllvm_dropped(uint64_t payload, uint64_t tag) {
    froglet_release_rest(fletllvm_value_of_words(payload, tag));
}

void fletllvm_dropped_text(uint64_t payload) {
    if (*froglet_references_of(fletllvm_value_of_words(payload, FROGLET_STRING)) <= 0)
        froglet_release_text_or_map(fletllvm_value_of_words(payload, FROGLET_STRING));
}

/* What fl_drop_text does, for a path rarely taken. */
void fletllvm_drop_text(uint64_t payload) {
    fletllvm_drop(payload, FROGLET_STRING);
}

/* Two Strings of the same length (fl_same_text). */
bool fletllvm_same_text(uint64_t payload_a, uint64_t payload_b) {
    return froglet_text_equal(fletllvm_value_of_words(payload_a, FROGLET_STRING), fletllvm_value_of_words(payload_b, FROGLET_STRING));
}

/* The offsets FullWriter.objectOfClass, readField, writeField and copyValue write into the code: where a module keeps
 * its classes and their number, a class descriptor's size, where its FrogletClassDef lies in it and whether it is a
 * struct, an object's class and fields; those of its globals and constants, read in place (sharedPlace, constant); of a
 * closure's cells and of a cell box (unboxed); and those of what a method call site remembers (callMethod). */
_Static_assert(offsetof(struct FletLlvmModule, class_count) == 56 && offsetof(struct FletLlvmModule, classes) == 64 &&
    sizeof(FletLlvmClassDesc) == 192 && offsetof(FletLlvmClassDesc, is_struct) == 20 &&
    offsetof(FletLlvmClassDesc, rt_def) == 80 && offsetof(FletLlvmObjectCell, fields) == sizeof(FrogletObject) &&
    offsetof(struct FletLlvmModule, globals) == 16 && offsetof(struct FletLlvmModule, consts) == 32 &&
    offsetof(FrogletClosure, captures) == 24 && offsetof(FrogletCell, as) == 8 && offsetof(FletLlvmCellBox, value) == sizeof(FrogletObject) &&
    offsetof(FletLlvmMethodEntry, direct) == 8,
    "FullEmitter's field access, copies, constants and method calls in place read these offsets");

/* The kinds typeTestKind tests for a CheckType (fletllvm_classify_type's), and the offsets the emitter's list, map,
 * string and record paths (FullWriter.listElement, iterationVersion, iterationCount, lengthOf, nativeMethod, recordPart,
 * fl_same_text, fl_truthy) write into the code: a list's version, count, capacity, items and definition, a map's
 * version and count, a string's length, the element kind of a list definition (a list of bytes is left to the runtime),
 * a record's definition and fields, and a record definition's field count. */
_Static_assert(FROGLET_BOOL == 1 && FROGLET_INTEGER == 2 && FROGLET_FLOAT == 3 && FROGLET_LIST == 5 &&
    FROGLET_STRING == 6 && FROGLET_MAP == 7 && FROGLET_SLOT_UINT8 == 19 &&
    offsetof(FrogletList, version) == 4 && offsetof(FrogletList, count) == 8 &&
    offsetof(FrogletList, capacity) == 16 && offsetof(FrogletList, items) == 24 &&
    offsetof(FrogletList, definition) == 32 && offsetof(FrogletMap, version) == 4 && offsetof(FrogletMap, count) == 8 &&
    sizeof(((FrogletMap *)0)->count) == 8 && offsetof(FrogletString, length) == 8 && sizeof(((FrogletString *)0)->length) == (FROGLET_SHORT_TEXT ? 4 : 8) &&
    (!FROGLET_SHORT_TEXT || sizeof(FrogletString) == 16) &&
    FROGLET_NULL == 0 && FROGLET_ENUM == 8 && FROGLET_FUNCTION == 10 && offsetof(FrogletListDef, holds_references) == 24 &&
    offsetof(FrogletRecord, fields) == sizeof(FrogletRecordHeader) && offsetof(FrogletRecordDef, field_count) == 8,
    "FullEmitter's list and record reads in place read these offsets");

void fletllvm_val_assign(FrogletValue *dst, const FrogletValue *src) { froglet_assign(dst, *src); }
void fletllvm_val_move(FrogletValue *dst, FrogletValue *src) { froglet_move(dst, froglet_take(src)); }

void fletllvm_val_copy(FletLlvmModule *mod, const FrogletValue *src, FrogletValue *dst, FrogletStatus *status) {
    if (src->kind == FROGLET_OBJECT) {
        FletLlvmObjectCell *obj = (FletLlvmObjectCell *)src->payload.reference;
        FletLlvmClassDesc *cls = fletllvm_class_of(froglet_class_of(&obj->header));
        if (cls != NULL && cls->copied) {
            FrogletValue copy = froglet_object_new(&cls->rt_def, status);
            if (froglet_failed(status))
                return;
            FrogletObject *made = (FrogletObject *)copy.payload.reference;
            for (int32_t i = 0; i < cls->field_count; i++) {
                FrogletValue field_copy = froglet_null(), field = fletllvm_field(&obj->header, i);
                fletllvm_val_copy(mod, &field, &field_copy, status);
                if (froglet_failed(status)) {
                    froglet_release(&copy);
                    return;
                }
                fletllvm_field_move(made, i, field_copy);
            }
            froglet_move(dst, copy);
            return;
        }
    }
    froglet_assign(dst, *src);
}

void fletllvm_load_const(FletLlvmModule *mod, int32_t index, FrogletValue *dst) {
    if (index >= 0 && index < mod->const_count)
        froglet_assign(dst, mod->consts[index]);
    else
        froglet_move(dst, froglet_null());
}

void fletllvm_load_global(FletLlvmModule *mod, int32_t slot, FrogletValue *dst) {
    if (slot >= 0 && slot < mod->global_count) {
        FrogletValue g = mod->globals[slot];
        if (g.kind == FROGLET_OBJECT && froglet_class_of((FrogletObject *)g.payload.reference) == &fletllvm_cell_box_class_def) {
            FletLlvmCellBox *box = (FletLlvmCellBox *)g.payload.reference;
            froglet_assign(dst, box->value);
        } else {
            froglet_assign(dst, g);
        }
    } else {
        froglet_move(dst, froglet_null());
    }
}

void fletllvm_store_global(FletLlvmModule *mod, int32_t slot, const FrogletValue *src) {
    if (slot >= 0 && slot < mod->global_count) {
        FrogletValue g = mod->globals[slot];
        if (g.kind == FROGLET_OBJECT && froglet_class_of((FrogletObject *)g.payload.reference) == &fletllvm_cell_box_class_def) {
            FletLlvmCellBox *box = (FletLlvmCellBox *)g.payload.reference;
            froglet_assign(&box->value, *src);
        } else {
            froglet_assign(&mod->globals[slot], *src);
        }
    }
}

/* ── Arithmetic, comparison, boolean ─────────────────────────────────────────────────────────────────────── */

/* A value's kind as the virtual machine names it in what an operator refuses (FletValueKind). */
static const char *fletllvm_kind_text(const FrogletValue *value) {
    switch (value->kind) {
    case FROGLET_NULL: return "Null";
    case FROGLET_BOOL: return "Bool";
    case FROGLET_INTEGER: return "Integer";
    case FROGLET_FLOAT: return "Float";
    case FROGLET_RECORD: return "Record";
    case FROGLET_LIST: return "List";
    case FROGLET_STRING: return "String";
    case FROGLET_MAP: return "Map";
    case FROGLET_ENUM: return "Enum";
    case FROGLET_FUNCTION: return "Function";
    case FROGLET_ERROR: return "Error";
    case FROGLET_HANDLE: return "NativeObject";
    case FROGLET_LENGTH: return "Length";
    case FROGLET_LENGTH_UNIT: return "LengthUnit";
    case FROGLET_SET: return "Set";
    case FROGLET_DEQUE: return "Deque";
    case FROGLET_PRIORITY_QUEUE: return "PriorityQueue";
    case FROGLET_PERSISTENT_LIST: return "PersistentList";
    case FROGLET_PERSISTENT_MAP: return "PersistentMap";
    case FROGLET_SORTED_SET: return "SortedSet";
    case FROGLET_SORTED_MAP: return "SortedMap";
    case FROGLET_SLOT_MAP: return "SlotMap";
    default: return "Object";
    }
}

static inline bool fletllvm_is_number(const FrogletValue *value) {
    return value->kind == FROGLET_INTEGER || value->kind == FROGLET_FLOAT;
}

static void fletllvm_fail_operands(FrogletStatus *status, const char *operator_text, const FrogletValue *a, const FrogletValue *b) {
    fletllvm_fail_saying(status, FROGLET_NOT_NUMERIC, "Operator '%s' requires numeric operands, found %s and %s.", operator_text,
        fletllvm_kind_text(a), fletllvm_kind_text(b));
}

/* Whether an operator of numbers cannot take these two; the failure is the virtual machine's
 * (FletVirtualMachine.ExecuteBinary, ExecuteLengthBinary). */
static bool fletllvm_refuses(char op, const FrogletValue *a, const FrogletValue *b, FrogletStatus *status) {
    bool x = fletllvm_is_number(a), y = fletllvm_is_number(b);
    if (x && y)
        return false;
    char text[2] = { op, '\0' };
    if (a->kind != FROGLET_LENGTH && b->kind != FROGLET_LENGTH) {
        fletllvm_fail_operands(status, text, a, b);
        return true;
    }
    if (a->kind == FROGLET_LENGTH && b->kind == FROGLET_LENGTH ? op == '+' || op == '-'
            : a->kind == FROGLET_LENGTH ? y && (op == '*' || op == '/') : x && op == '*')
        return false;
    fletllvm_fail_saying(status, FROGLET_NOT_NUMERIC, "Operator '%s' is not defined for '%s' and '%s'.", text,
        a->kind == FROGLET_INTEGER ? "Int" : fletllvm_kind_text(a), b->kind == FROGLET_INTEGER ? "Int" : fletllvm_kind_text(b));
    return true;
}

/* Two Lengths of two units are neither added nor subtracted, and the failure names the units, as the virtual machine's. */
static bool fletllvm_units_differ(const FrogletValue *a, const FrogletValue *b, FrogletStatus *status) {
    if (a->kind != FROGLET_LENGTH || b->kind != FROGLET_LENGTH || froglet_length_unit(*a) == froglet_length_unit(*b))
        return false;
    char message[96];
    snprintf(message, sizeof message, "Length arithmetic requires matching units, found '%s' and '%s'.",
        froglet_length_unit_text(froglet_length_unit(*a)), froglet_length_unit_text(froglet_length_unit(*b)));
    fletllvm_fail_with(status, FROGLET_NOT_NUMERIC, fletllvm_copied(message));
    return true;
}

/* What an object of another language answers when an Any holds it (fletllvm-foreign-rt.h): false for any other value, whose own
 * operation then runs, or fails. The members are there once the program has met such a language (flet_meet). In a module that
 * calls such a language the compiler marks the name of a member it does not know: after FLETLLVM_BY_NAME, the name, then that of
 * each argument given by its name. */
#define FLETLLVM_BY_NAME '\t'
typedef struct FletDynamic {
    bool (*call)(FletLlvmModule *mod, const FrogletValue *target, const char *name, const FrogletValue *args, int32_t argc,
        FrogletValue *out, FrogletStatus *status);
    bool (*get)(FletLlvmModule *mod, const FrogletValue *target, const char *name, FrogletValue *out, FrogletStatus *status);
    bool (*item)(const FrogletValue *target, const FrogletValue *key, const FrogletValue *value, FrogletValue *out, FrogletStatus *status);
    bool (*slice)(const FrogletValue *target, const FrogletValue *start, const FrogletValue *end, const FrogletValue *step,
        FrogletValue *out, FrogletStatus *status);
    bool (*operate)(char operation, const FrogletValue *left, const FrogletValue *right, FrogletValue *out, FrogletStatus *status);
    bool (*equal)(FrogletValue left, FrogletValue right);
    /* Of the failure that ends the program: whether it only asks for an exit, and where it came from. */
    bool (*exits)(const FrogletStatus *status, int *exit);
    void (*show_where)(const FrogletStatus *status);
} FletDynamic;
static const FletDynamic *flet_dynamic = NULL;

static inline const FletDynamic *flet_members(void) { return __atomic_load_n(&flet_dynamic, __ATOMIC_RELAXED); }

/* What a `for` goes over ("[]") is the value itself when no language answers for it. */
static bool flet_dynamic_call(FletLlvmModule *mod, const FrogletValue *target, const char *name, const FrogletValue *args, int32_t argc,
        FrogletValue *out, FrogletStatus *status) {
    const FletDynamic *members = flet_members();
    if (members != NULL && members->call(mod, target, name, args, argc, out, status))
        return true;
    if (name == NULL || strcmp(name, "[]") != 0)
        return false;
    froglet_assign(out, *target);
    return true;
}

static bool flet_dynamic_operate(char operation, const FrogletValue *left, const FrogletValue *right, FrogletValue *out, FrogletStatus *status) {
    const FletDynamic *members = flet_members();
    return members != NULL && members->operate(operation, left, right, out, status);
}

static bool flet_dynamic_get(FletLlvmModule *mod, const FrogletValue *target, const char *name, FrogletValue *out, FrogletStatus *status) {
    const FletDynamic *members = flet_members();
    return members != NULL && members->get(mod, target, name, out, status);
}

static bool flet_dynamic_item(const FrogletValue *target, const FrogletValue *key, const FrogletValue *value, FrogletValue *out, FrogletStatus *status) {
    const FletDynamic *members = flet_members();
    return members != NULL && members->item(target, key, value, out, status);
}

static bool flet_dynamic_slice(const FrogletValue *target, const FrogletValue *start, const FrogletValue *end, const FrogletValue *step,
        FrogletValue *out, FrogletStatus *status) {
    const FletDynamic *members = flet_members();
    return members != NULL && members->slice(target, start, end, step, out, status);
}


/* `made`, or, when the runtime has no such operator for these values, what an object of another language answers. */
static void fletllvm_operated(char operation, const FrogletValue *a, const FrogletValue *b, FrogletValue made, FrogletValue *out, FrogletStatus *status) {
    if (!froglet_failed(status) || !flet_dynamic_operate(operation, a, b, out, status))
        froglet_move(out, made);
}

void fletllvm_op_add(const FrogletValue *a, const FrogletValue *b, FrogletValue *out, FrogletStatus *status) {
    if (fletllvm_units_differ(a, b, status))
        froglet_move(out, froglet_null());
    else
        fletllvm_operated('+', a, b, !(a->kind == FROGLET_STRING && b->kind == FROGLET_STRING) && fletllvm_refuses('+', a, b, status)
            ? froglet_null() : froglet_dyn_add_text(*a, *b, status), out, status);
}

/* a + b of two Strings, by their cells: a new one, or one of them with a count more. */
uint64_t fletllvm_text_join(uint64_t a, uint64_t b, FrogletTextBuffer *into, FrogletStatus *status) {
    return fletllvm_word(froglet_text_concat(fletllvm_value_of_words(a, FROGLET_STRING), fletllvm_value_of_words(b, FROGLET_STRING), into, status));
}

/* The same of a String and an Int's digits. */
uint64_t fletllvm_text_join_int_any(uint64_t a, int64_t value, FrogletTextBuffer *into, FrogletStatus *status) {
    return fletllvm_word(froglet_text_concat_i64(fletllvm_value_of_words(a, FROGLET_STRING), value, into, status));
}

/* Where `length` units that begin with those of `text`, which no one else has, go: there when there is room, else a new block
 * with its units in it. */
static inline FrogletString *fletllvm_text_room(FrogletString *text, int64_t length, int64_t spare, FrogletTextBuffer *into, FrogletStatus *status) {
    if (length <= froglet_text_capacity(text))
        return text;
    int64_t room = spare == 2 ? length + (length >> 1) : length;
    FrogletString *moved = froglet_text_allocate_in(room > FROGLET_TEXT_MAX_LENGTH ? length : room, text->wide, into, status);
    if (moved != NULL)
        froglet_text_copy(moved, 0, text, 0, text->length);
    return moved;
}

/* What fletllvm_text_append leaves: b's units go after a's where they are when no one else has a and there is room, else into
 * a block with room for more (half as much again when `spare` is 2: a text that grows in a loop is then moved a logarithmic
 * number of times). `spare` is 1 for one that no one else has when it is in the frame (fletllvm_text_alone). */
uint64_t fletllvm_text_append_any(uint64_t a, uint64_t b, int64_t spare, FrogletTextBuffer *into, FrogletStatus *status) {
    FrogletString *text = (FrogletString *)(uintptr_t)a, *more = (FrogletString *)(uintptr_t)b;
    if (more->length == 0 && !text->on_stack)
        return a;
    if (fletllvm_text_alone(text, spare) && text != more && text->wide >= more->wide) {
        FrogletString *target = fletllvm_text_room(text, text->length + more->length, spare, into, status);
        if (target == NULL)
            return a;
        froglet_text_copy(target, text->length, more, 0, more->length);
        target->length = text->length + more->length;
        target->hash = 0;
        if (target != text && !text->on_stack)
            froglet_release_text(text);
        return (uint64_t)(uintptr_t)target;
    }
    uint64_t joined = fletllvm_text_join(a, b, into, status);
    if (froglet_failed(status))
        return a;
    FrogletValue left = fletllvm_value_of_words(a, FROGLET_STRING);
    froglet_release(&left);
    return joined;
}

uint64_t fletllvm_text_append_int_any(uint64_t a, int64_t value, int64_t spare, FrogletTextBuffer *into, FrogletStatus *status) {
    FrogletString *text = (FrogletString *)(uintptr_t)a;
    if (fletllvm_text_alone(text, spare) && !text->wide) {
        char digits[24];
        int start = froglet_format_i64(value, digits);
        FrogletString *target = fletllvm_text_room(text, text->length + 24 - start, spare, into, status);
        if (target == NULL)
            return a;
        memcpy(froglet_text_bytes(target) + text->length, digits + start, (size_t)(24 - start));
        target->length = text->length + 24 - start;
        target->hash = 0;
        if (target != text && !text->on_stack)
            froglet_release_text(text);
        return (uint64_t)(uintptr_t)target;
    }
    uint64_t joined = fletllvm_text_join_int_any(a, value, into, status);
    if (froglet_failed(status))
        return a;
    FrogletValue left = fletllvm_value_of_words(a, FROGLET_STRING);
    froglet_release(&left);
    return joined;
}

void fletllvm_op_sub(const FrogletValue *a, const FrogletValue *b, FrogletValue *out, FrogletStatus *status) {
    if (fletllvm_units_differ(a, b, status))
        froglet_move(out, froglet_null());
    else
        fletllvm_operated('-', a, b, fletllvm_refuses('-', a, b, status) ? froglet_null() : froglet_dyn_sub(*a, *b, status), out, status);
}

void fletllvm_op_mul(const FrogletValue *a, const FrogletValue *b, FrogletValue *out, FrogletStatus *status) {
    fletllvm_operated('*', a, b, fletllvm_refuses('*', a, b, status) ? froglet_null() : froglet_dyn_mul(*a, *b, status), out, status);
}

void fletllvm_op_div(const FrogletValue *a, const FrogletValue *b, FrogletValue *out, FrogletStatus *status) {
    fletllvm_operated('/', a, b, fletllvm_refuses('/', a, b, status) ? froglet_null() : froglet_dyn_div(*a, *b, status), out, status);
}

void fletllvm_op_rem(const FrogletValue *a, const FrogletValue *b, FrogletValue *out, FrogletStatus *status) {
    fletllvm_operated('%', a, b, fletllvm_refuses('%', a, b, status) ? froglet_null() : froglet_dyn_rem(*a, *b, status), out, status);
}

void fletllvm_op_neg(const FrogletValue *a, FrogletValue *out, FrogletStatus *status) {
    bool number = fletllvm_is_number(a) || a->kind == FROGLET_LENGTH;
    if (!number)
        fletllvm_fail_saying(status, FROGLET_NOT_NUMERIC, "Unary '-' requires a number, found %s.", fletllvm_kind_text(a));
    fletllvm_operated('_', a, NULL, number ? froglet_dyn_neg(*a, status) : froglet_null(), out, status);
}

bool fletllvm_is_truthy(const FrogletValue *a) {
    switch (a->kind) {
    case FROGLET_NULL: return false;
    case FROGLET_BOOL: return froglet_as_bool(*a);
    case FROGLET_INTEGER: return froglet_as_i64(*a) != 0;
    case FROGLET_FLOAT: return froglet_as_f64(*a) != 0.0;
    case FROGLET_STRING: return froglet_as_text(*a)->length > 0;
    case FROGLET_LIST: return froglet_as_list(*a)->count > 0;
    case FROGLET_MAP: return froglet_as_map(*a)->count > 0;
    /* 0 for what is no collection. */
    default: return !FROGLET_IS_COLLECTION_KIND(a->kind) || froglet_collection_count(*a) > 0;
    }
}

/* The truth of a value the generated code holds in registers, as its two words. */
bool fletllvm_truth(uint64_t payload, uint64_t tag) {
    FrogletValue value = fletllvm_value_of_words(payload, tag);
    return fletllvm_is_truthy(&value);
}

void fletllvm_op_not(const FrogletValue *a, FrogletValue *out) {
    froglet_move(out, froglet_from_bool(!fletllvm_is_truthy(a)));
}

void fletllvm_op_to_bool(const FrogletValue *a, FrogletValue *out) {
    froglet_move(out, froglet_from_bool(fletllvm_is_truthy(a)));
}


/* How many values a struct, a record or an enum holds (fletllvm_part_of), and what makes two of one shape: its class or its
 * definition. False for any other value, and for a typed record, which holds no object. */
static bool fletllvm_parts(FrogletValue value, int32_t *count, const void **shape) {
    if (value.kind == FROGLET_OBJECT) {
        const FletLlvmObjectCell *cell = (const FletLlvmObjectCell *)value.payload.reference;
        const FletLlvmClassDesc *made = fletllvm_class_of(froglet_class_of(&cell->header));
        if (made == NULL || !made->is_struct)
            return false;
        *count = made->field_count;
        *shape = made;
        return true;
    }
    if (value.kind != FROGLET_RECORD && value.kind != FROGLET_ENUM)
        return false;
    const FrogletRecord *cell = froglet_as_record(value);
    if (froglet_definition_of(cell)->slots != NULL)
        return false;
    *count = froglet_definition_of(cell)->field_count;
    *shape = froglet_definition_of(cell);
    return true;
}

static inline FrogletValue fletllvm_part_of(FrogletValue value, int32_t index) {
    return value.kind == FROGLET_OBJECT ? fletllvm_field(froglet_as_object(value), index)
        : froglet_record_part(froglet_as_record(value), index);
}

/* A number as an Int key: an Int, or a Float without a fraction, which is the same key. */
static bool fletllvm_int_key(FrogletValue key, int64_t *number) {
    if (key.kind == FROGLET_INTEGER) {
        *number = froglet_as_i64(key);
        return true;
    }
    if (key.kind != FROGLET_FLOAT)
        return false;
    double real = froglet_as_f64(key);
    if (!(real >= -9223372036854775808.0 && real < 9223372036854775808.0) || (double)(int64_t)real != real)
        return false;
    *number = (int64_t)real;
    return true;
}

/* A key as the maps of definition `definition` hold them, or NULL when it cannot be in one; `room` holds it. */
static const FrogletValue *fletllvm_champ_key(const FrogletChampDef *definition, const FrogletValue *key, FrogletValue *room) {
    int64_t number;
    if (definition->key_kind == FROGLET_MAP_ANY)
        return key;
    if (definition->key_kind == FROGLET_MAP_TEXT)
        return key->kind == FROGLET_STRING ? key : NULL;
    if (!fletllvm_int_key(*key, &number))
        return NULL;
    *room = froglet_from_i64(number);
    return room;
}

/* The key and the value, borrowed, of the entry of a PersistentMap at a place of the order it is read in; false without
 * memory. */
static bool fletllvm_persistent_at(const FrogletValue *map, int64_t position, FletLlvmPersistentEntry *read, FrogletStatus *status) {
    FrogletPersistentMap *held = froglet_as_champ(*map);
    const char *entry = froglet_champ_entry_at(held, held->definition, position, status);
    if (entry == NULL)
        return false;
    read->key = froglet_entry_part_boxed(held->definition->key_kind, entry + held->definition->key_offset);
    read->value = froglet_entry_part_boxed(held->definition->value_kind, entry + held->definition->value_offset);
    return true;
}

/* Where a failure of a key's own hashCode or equals goes while a PersistentMap is read or made: its structure asks for both
 * without a status. */
static FROGLET_RT_TLS FrogletStatus *fletllvm_keys_status = NULL;

/* Where the value of a key of a PersistentMap lies, or NULL, also when the key's own hashCode or equals failed. */
static const char *fletllvm_persistent_find(const FrogletPersistentMap *map, const FrogletValue *key, FrogletStatus *status) {
    FrogletValue room;
    const FrogletValue *held = fletllvm_champ_key(map->definition, key, &room);
    if (held == NULL)
        return NULL;
    FrogletStatus *outer = fletllvm_keys_status;
    fletllvm_keys_status = status;
    const char *entry = froglet_champ_find(map, map->definition, held);
    fletllvm_keys_status = outer;
    return entry == NULL || froglet_failed(status) ? NULL : entry + map->definition->value_offset;
}

/* What the code asks of a collection of a kind that few programs have (froglet-rt.h, FrogletFamily), whatever its kind: a program
 * names these functions only where it makes such a collection. */
typedef struct FletLlvmFamily {
    void (*index)(const FrogletValue *container, const FrogletValue *index, FrogletValue *out, FrogletStatus *status);
    void (*set_index)(const FrogletValue *container, const FrogletValue *index, const FrogletValue *val, FrogletStatus *status);
    void (*property)(const FrogletValue *receiver, const char *prop, FrogletValue *out, FrogletStatus *status);
    void (*method)(FletLlvmModule *mod, const FrogletValue *receiver, const char *m, uint8_t id, FrogletValue *args, int32_t argc,
        FrogletValue *out, FrogletStatus *status);
    bool (*iterable)(const FrogletValue *container, int64_t *count, int64_t *version);
    void (*item)(const FrogletValue *container, const FrogletValue *index, const FrogletValue *version, FrogletValue *out, FrogletStatus *status);
    void (*value)(const FrogletValue *container, const FrogletValue *index, const FrogletValue *version, FrogletValue *out, FrogletStatus *status);
    /* Of a persistent one, NULL for the others. */
    bool (*equal)(FrogletValue left, FrogletValue right, FrogletStatus *status);
    uint64_t (*hash)(FrogletValue value, FrogletStatus *status);
} FletLlvmFamily;

static const FletLlvmFamily *fletllvm_families[FROGLET_SLOT_MAP - FROGLET_DEQUE + 1];
static const FletLlvmFamily fletllvm_family_deque, fletllvm_family_queue, fletllvm_family_sorted_set, fletllvm_family_sorted_map,
    fletllvm_family_vector, fletllvm_family_champ, fletllvm_family_slots;

static inline const FletLlvmFamily *fletllvm_family_of(uint8_t kind) {
    const FletLlvmFamily *family = fletllvm_families[kind - FROGLET_DEQUE];
    if (family == NULL)
        froglet_family_missing();
    return family;
}

static inline void fletllvm_family_used(uint8_t kind, const FletLlvmFamily *family) {
    if (fletllvm_families[kind - FROGLET_DEQUE] != family)
        fletllvm_families[kind - FROGLET_DEQUE] = family;
}

/* From here on, whatever makes one of these collections from nothing says so. */
#define froglet_deque_new(...) (fletllvm_family_used(FROGLET_DEQUE, &fletllvm_family_deque), froglet_deque_new(__VA_ARGS__))
#define froglet_queue_new(...) (fletllvm_family_used(FROGLET_PRIORITY_QUEUE, &fletllvm_family_queue), froglet_queue_new(__VA_ARGS__))
#define froglet_sorted_new(DEFINITION, KIND, STATUS) \
    (fletllvm_family_used(KIND, (KIND) == FROGLET_SORTED_SET ? &fletllvm_family_sorted_set : &fletllvm_family_sorted_map), \
     froglet_sorted_new(DEFINITION, KIND, STATUS))
#define froglet_vector_new(...) (fletllvm_family_used(FROGLET_PERSISTENT_LIST, &fletllvm_family_vector), froglet_vector_new(__VA_ARGS__))
#define froglet_vector_from_list(...) \
    (fletllvm_family_used(FROGLET_PERSISTENT_LIST, &fletllvm_family_vector), froglet_vector_from_list(__VA_ARGS__))
#define froglet_sorted_range(...) (fletllvm_family_used(FROGLET_PERSISTENT_LIST, &fletllvm_family_vector), froglet_sorted_range(__VA_ARGS__))
#define froglet_champ_new(...) (fletllvm_family_used(FROGLET_PERSISTENT_MAP, &fletllvm_family_champ), froglet_champ_new(__VA_ARGS__))
#define froglet_champ_from_map(...) \
    (fletllvm_family_used(FROGLET_PERSISTENT_MAP, &fletllvm_family_champ), froglet_champ_from_map(__VA_ARGS__))
#define froglet_slots_new(...) (fletllvm_family_used(FROGLET_SLOT_MAP, &fletllvm_family_slots), froglet_slots_new(__VA_ARGS__))

/* What == says of two values. What a struct, a record, an enum or a persistent collection holds compares with the same
 * rule: an object in it goes through its class's equals, as on the virtual machine. */
static bool fletllvm_equal(FrogletValue left, FrogletValue right, FrogletStatus *status) {
    while (left.kind == right.kind) {
        if (left.kind == FROGLET_OBJECT || left.kind == FROGLET_RECORD || left.kind == FROGLET_ENUM) {
            if (left.payload.reference == right.payload.reference)
                return true;
            if (left.kind == FROGLET_OBJECT && froglet_class_of(froglet_as_object(left)) != froglet_class_of(froglet_as_object(right)))
                return false;
            if (left.kind == FROGLET_OBJECT && froglet_class_of(froglet_as_object(left))->equals != NULL)
                return froglet_class_of(froglet_as_object(left))->equals(left, right, status);
            int32_t count = 0, other = 0;
            const void *shape = NULL, *other_shape = NULL;
            if (!fletllvm_parts(left, &count, &shape) || !fletllvm_parts(right, &other, &other_shape))
                break;
            if (shape != other_shape)
                return false;
            if (count == 0)
                return true;
            for (int32_t i = 1; i < count; i++) {
                if (!fletllvm_equal(fletllvm_part_of(left, i), fletllvm_part_of(right, i), status) || froglet_failed(status))
                    return false;
            }
            /* The first one last, in this same loop: a chain of records may be long. */
            left = fletllvm_part_of(left, 0);
            right = fletllvm_part_of(right, 0);
            continue;
        }
        if (left.kind != FROGLET_PERSISTENT_MAP && left.kind != FROGLET_PERSISTENT_LIST)
            break;
        return left.payload.reference == right.payload.reference || fletllvm_family_of(left.kind)->equal(left, right, status);
    }
    if (left.kind != right.kind && (left.kind == FROGLET_OBJECT || right.kind == FROGLET_OBJECT))
        return flet_members() != NULL && flet_members()->equal(left, right);
    return froglet_equals(left, right);
}

/* The same of two PersistentMaps, then of two PersistentLists. */
static bool fletllvm_champ_equal(FrogletValue left, FrogletValue right, FrogletStatus *status) {
    FrogletPersistentMap *a = froglet_as_champ(left);
    if (a->count != froglet_as_champ(right)->count)
        return false;
    /* Not by position: the keys of one hash may be in two orders. */
    for (int64_t i = 0; i < a->count; i++) {
        FletLlvmPersistentEntry entry;
        const FrogletPersistentMap *b = froglet_as_champ(right);
        const char *other = fletllvm_persistent_at(&left, i, &entry, status) ? fletllvm_persistent_find(b, &entry.key, status) : NULL;
        if (other == NULL || !fletllvm_equal(entry.value, froglet_entry_part_boxed(b->definition->value_kind, other), status) ||
                froglet_failed(status))
            return false;
    }
    return true;
}

static bool fletllvm_vector_equal(FrogletValue left, FrogletValue right, FrogletStatus *status) {
    const FrogletPersistentList *a = froglet_as_vector(left);
    const FrogletPersistentList *b = froglet_as_vector(right);
    if (a->count != b->count)
        return false;
    for (int64_t i = 0; i < a->count; i++) {
        if (!fletllvm_equal(froglet_element_boxed(a->definition, froglet_vector_at(a, a->definition, i)),
                froglet_element_boxed(b->definition, froglet_vector_at(b, b->definition, i)), status) || froglet_failed(status))
            return false;
    }
    return true;
}

static bool fletllvm_values_equal(FletLlvmModule *mod, FrogletValue a, FrogletValue b) {
    (void)mod;
    FrogletStatus status = FROGLET_OK;
    bool equal = fletllvm_equal(a, b, &status);
    return equal && !froglet_failed(&status);
}

static uint64_t fletllvm_hash_with(uint64_t hash, uint64_t part) {
    hash = (hash ^ part) * 0x9E3779B97F4A7C15ull;
    return hash ^ (hash >> 29);
}

static uint64_t fletllvm_hash_mix(FrogletValue value, FrogletStatus *status) {
    if (value.kind == FROGLET_LENGTH)
        return fletllvm_hash_with(value.auxiliary, froglet_hash_double_bits(froglet_as_f64(value)));
    if (value.kind == FROGLET_OBJECT && froglet_class_of(froglet_as_object(value))->hash_code != NULL)
        return froglet_hash_key_hooked(value, status);
    if (value.kind == FROGLET_PERSISTENT_LIST || value.kind == FROGLET_PERSISTENT_MAP)
        return fletllvm_family_of(value.kind)->hash(value, status);
    int32_t count = 0;
    const void *shape = NULL;
    if (!fletllvm_parts(value, &count, &shape))
        return froglet_hash_mix(value);
    uint64_t hash = (uint64_t)(uintptr_t)shape;
    for (int32_t i = 0; i < count; i++)
        hash = fletllvm_hash_with(hash, fletllvm_hash_mix(fletllvm_part_of(value, i), status));
    return hash;
}

static uint64_t fletllvm_vector_hash(FrogletValue value, FrogletStatus *status) {
    const FrogletPersistentList *list = froglet_as_vector(value);
    uint64_t hash = (uint64_t)list->count;
    for (int64_t i = 0; i < list->count; i++)
        hash = fletllvm_hash_with(hash, fletllvm_hash_mix(froglet_element_boxed(list->definition,
            froglet_vector_at(list, list->definition, i)), status));
    return hash;
}

static uint64_t fletllvm_champ_hash(FrogletValue value, FrogletStatus *status) {
    /* A sum: two equal maps may hold the keys of one hash in two orders. */
    uint64_t hash = (uint64_t)froglet_as_champ(value)->count;
    for (int64_t i = 0; i < froglet_as_champ(value)->count; i++) {
        FletLlvmPersistentEntry entry;
        if (fletllvm_persistent_at(&value, i, &entry, status))
            hash += fletllvm_hash_with(fletllvm_hash_mix(entry.key, status), fletllvm_hash_mix(entry.value, status));
    }
    return hash;
}

/* The enum an enum value is of: the one whose table of variants holds its definition. NULL for one the runtime made. */
static const FletLlvmEnumDesc *fletllvm_enum_of(const FletLlvmModule *mod, const FrogletRecordDef *definition) {
    for (int32_t i = 0; mod != NULL && i < mod->enum_count; i++) {
        const FletLlvmEnumDesc *e = &mod->enums[i];
        if (e->variant_defs != NULL && definition >= e->variant_defs && definition < e->variant_defs + e->variant_count)
            return e;
    }
    return NULL;
}

/* FletHashing.Combine and Seed; the kinds are numbered as in FletValueKind. */
static uint32_t fletllvm_machine_combine(uint32_t hash, uint32_t next) {
    return hash ^ (next + 0x9E3779B9u + (hash << 6) + (hash >> 2));
}

static uint32_t fletllvm_machine_seed(uint32_t kind) { return froglet_murmur_finalize(0x51ED270Bu + kind); }

/* FletHashing.String of a name of the program, which is held in UTF-8. */
static uint32_t fletllvm_machine_name(const char *name) {
    FrogletStatus status = FROGLET_OK;
    FrogletValue text = froglet_text_from_cstr(name != NULL ? name : "", &status);
    uint32_t hash = froglet_failed(&status) ? 0 : froglet_dotnet_text_hash(froglet_as_text(text));
    froglet_release(&text);
    return hash;
}

/* FletValue.GetHashCode: the virtual machine's hash of a value, which decides the order a PersistentMap is read in. What
 * the machine hashes by the number it gave it when it was made (an object without a hashCode, a mutable collection, a
 * function) has no such number here, and hashes by its address: the order of such keys is not the machine's, nor the
 * same in two runs. */
static uint32_t fletllvm_machine_hash(FrogletValue value, FrogletStatus *status) {
    uint32_t hash = 0;
    switch (value.kind) {
        case FROGLET_NULL: return 0;
        case FROGLET_BOOL: return fletllvm_machine_combine(fletllvm_machine_seed(1), froglet_as_bool(value) ? 1u : 0u);
        case FROGLET_INTEGER: return froglet_dotnet_integer_hash(froglet_as_i64(value));
        case FROGLET_FLOAT: return froglet_dotnet_float_hash(froglet_as_f64(value));
        case FROGLET_STRING: return froglet_dotnet_text_hash(froglet_as_text(value));
        /* A record struct of C#: its two fields' hashes, as its compiler combines them. */
        case FROGLET_LENGTH:
            return froglet_dotnet_float_hash(froglet_length_value(value)) * 0xA5555529u + froglet_length_unit(value);
        case FROGLET_LENGTH_UNIT: return fletllvm_machine_combine(fletllvm_machine_seed(12), (uint32_t)value.payload.bits);
        case FROGLET_PERSISTENT_LIST: {
            const FrogletPersistentList *list = froglet_as_vector(value);
            hash = fletllvm_machine_seed(20);
            for (int64_t i = 0; i < list->count; i++)
                hash = fletllvm_machine_combine(hash, fletllvm_machine_hash(froglet_element_boxed(list->definition,
                    froglet_vector_at(list, list->definition, i)), status));
            return hash;
        }
        case FROGLET_PERSISTENT_MAP: {
            uint32_t sum = 0;
            for (int64_t i = 0; i < froglet_as_champ(value)->count; i++) {
                FletLlvmPersistentEntry entry;
                if (fletllvm_persistent_at(&value, i, &entry, status))
                    sum += fletllvm_machine_combine(fletllvm_machine_hash(entry.key, status), fletllvm_machine_hash(entry.value, status));
            }
            return fletllvm_machine_combine(fletllvm_machine_seed(21), sum);
        }
        case FROGLET_OBJECT:
            if (froglet_class_of(froglet_as_object(value))->hash_code != NULL) {
                uint64_t code = (uint64_t)froglet_class_of(froglet_as_object(value))->hash_code(value, status);
                return (uint32_t)code ^ (uint32_t)(code >> 32);
            }
            hash = fletllvm_machine_seed(6);
            break;
        case FROGLET_ENUM: {
            const FrogletRecordDef *definition = froglet_definition_of(froglet_as_record(value));
            const FletLlvmEnumDesc *made = fletllvm_enum_of(fletllvm_active_mod, definition);
            hash = fletllvm_machine_combine(fletllvm_machine_seed(14), fletllvm_machine_name(made != NULL ? made->name : NULL));
            hash = fletllvm_machine_combine(hash, fletllvm_machine_name(definition->name));
            break;
        }
        case FROGLET_RECORD:
            hash = fletllvm_machine_combine(fletllvm_machine_seed(15), fletllvm_machine_name(froglet_definition_of(froglet_as_record(value))->name));
            break;
        default: break;
    }
    int32_t count = 0;
    const void *shape = NULL;
    if (!fletllvm_parts(value, &count, &shape))
        return froglet_hash_finish(froglet_hash_mix(value));
    for (int32_t i = 0; i < count; i++)
        hash = fletllvm_machine_combine(hash, fletllvm_machine_hash(fletllvm_part_of(value, i), status));
    return hash;
}

static uint32_t fletllvm_persistent_key_hash(FrogletValue key) {
    FrogletStatus unheard = FROGLET_OK;
    FrogletStatus *status = fletllvm_keys_status != NULL ? fletllvm_keys_status : &unheard;
    return froglet_failed(status) ? 0 : fletllvm_machine_hash(key, status);
}

static bool fletllvm_persistent_keys_equal(FrogletValue left, FrogletValue right) {
    FrogletStatus unheard = FROGLET_OK;
    FrogletStatus *status = fletllvm_keys_status != NULL ? fletllvm_keys_status : &unheard;
    return !froglet_failed(status) && fletllvm_equal(left, right, status) && !froglet_failed(status);
}

/* Leaves in `out` a PersistentMap an operation made, or drops it when a key's own hashCode or equals failed on the way. */
static void fletllvm_persistent_made(FrogletValue made, FrogletValue *out, FrogletStatus *status) {
    if (froglet_failed(status))
        froglet_release(&made);
    else
        froglet_move(out, made);
}

/* Equal of two values the generated code holds in registers, as their words: read, not
 * released. */
bool fletllvm_same(FletLlvmModule *mod, uint64_t payload_a, uint64_t tag_a, uint64_t payload_b, uint64_t tag_b) {
    FrogletValue a = fletllvm_value_of_words(payload_a, tag_a);
    FrogletValue b = fletllvm_value_of_words(payload_b, tag_b);
    if (a.kind == FROGLET_STRING && b.kind == FROGLET_STRING)
        return payload_a == payload_b || froglet_text_equal(a, b);
    return fletllvm_values_equal(mod, a, b);
}

/* The same in a program with an equals of its own, whose failure is the =='s. */
bool fletllvm_same_or_fail(FletLlvmModule *mod, uint64_t payload_a, uint64_t tag_a, uint64_t payload_b, uint64_t tag_b, FrogletStatus *status) {
    (void)mod;
    return fletllvm_equal(fletllvm_value_of_words(payload_a, tag_a), fletllvm_value_of_words(payload_b, tag_b), status) && !froglet_failed(status);
}

#ifndef FLETLLVM_NO_MAIN
FROGLET_RT_TLS FletLlvmUnitText fletllvm_unit_texts[256];
#endif

void fletllvm_unit_first(uint8_t unit) {
    FletLlvmUnitText *cell = &fletllvm_unit_texts[unit];
    froglet_text_begin(&cell->text, FROGLET_TEXT_IMMORTAL, sizeof cell->unit, 0, 0);
    cell->text.length = 1;
    cell->unit[0] = unit;
}

static inline FrogletValue fletllvm_unit_text(uint8_t unit) { return froglet_from_text(&fletllvm_unit_cell(unit)->text); }

#if defined(__aarch64__) || defined(_M_ARM64)
#include <arm_neon.h>
#define FLETLLVM_LANES 1
typedef uint8x16_t FletLlvmLanes;
#define FLETLLVM_LANES_OF(UNIT) vdupq_n_u8(UNIT)
#define FLETLLVM_LANES_AT(AT) vld1q_u8(AT)
/* Four bits for each of the sixteen lanes, set where `a` equals `b`; where `c` equals `d` too. */
static inline uint64_t fletllvm_lanes_same(FletLlvmLanes a, FletLlvmLanes b) {
    return vget_lane_u64(vreinterpret_u64_u8(vshrn_n_u16(vreinterpretq_u16_u8(vceqq_u8(a, b)), 4)), 0);
}
static inline uint64_t fletllvm_lanes_both(FletLlvmLanes a, FletLlvmLanes b, FletLlvmLanes c, FletLlvmLanes d) {
    uint8x16_t both = vandq_u8(vceqq_u8(a, b), vceqq_u8(c, d));
    return vget_lane_u64(vreinterpret_u64_u8(vshrn_n_u16(vreinterpretq_u16_u8(both), 4)), 0);
}
#define FLETLLVM_LANE_BITS 4
#elif defined(__SSE2__) || defined(_M_X64)
#include <emmintrin.h>
#define FLETLLVM_LANES 1
typedef __m128i FletLlvmLanes;
#define FLETLLVM_LANES_OF(UNIT) _mm_set1_epi8((char)(UNIT))
#define FLETLLVM_LANES_AT(AT) _mm_loadu_si128((const __m128i *)(const void *)(AT))
static inline uint64_t fletllvm_lanes_same(FletLlvmLanes a, FletLlvmLanes b) { return (uint32_t)_mm_movemask_epi8(_mm_cmpeq_epi8(a, b)); }
static inline uint64_t fletllvm_lanes_both(FletLlvmLanes a, FletLlvmLanes b, FletLlvmLanes c, FletLlvmLanes d) {
    return (uint32_t)_mm_movemask_epi8(_mm_and_si128(_mm_cmpeq_epi8(a, b), _mm_cmpeq_epi8(c, d)));
}
#define FLETLLVM_LANE_BITS 1
#endif

/* froglet_text_find, `from` being within the text. In units of one byte, sixteen places at a time: those where the first and the
 * last unit of `needle` both are, which are then compared whole. */
static int64_t fletllvm_text_search(const FrogletString *text, const FrogletString *needle, int64_t from) {
#ifdef FLETLLVM_LANES
    int64_t count = needle->length, last = text->length - count;
    if (count > 0 && last - from >= 15 && !text->wide && !needle->wide) {
        const uint8_t *units = froglet_text_bytes(text), *wanted = froglet_text_bytes(needle);
        if (count == 1) {
            const FletLlvmLanes unit = FLETLLVM_LANES_OF(wanted[0]);
            for (int64_t at = from;; at = at + 16 > last - 15 ? last - 15 : at + 16) {
                uint64_t found = fletllvm_lanes_same(FLETLLVM_LANES_AT(units + at), unit);
                if (found != 0)
                    return at + __builtin_ctzll(found) / FLETLLVM_LANE_BITS;
                if (at == last - 15)
                    return -1;
            }
        }
        const FletLlvmLanes first = FLETLLVM_LANES_OF(wanted[0]), final = FLETLLVM_LANES_OF(wanted[count - 1]);
        int64_t at = from;
        while (true) {
            uint64_t found = fletllvm_lanes_both(FLETLLVM_LANES_AT(units + at), first, FLETLLVM_LANES_AT(units + at + count - 1), final);
            while (found != 0) {
                int32_t bit = __builtin_ctzll(found);
                int64_t place = at + bit / FLETLLVM_LANE_BITS;
                if (froglet_same_bytes(units + place + 1, wanted + 1, (size_t)count - 2))
                    return place;
                found &= ~(((UINT64_C(1) << FLETLLVM_LANE_BITS) - 1) << bit);
            }
            if (at == last - 15)
                return -1;
            /* The last sixteen places, some of which were looked at already. */
            at = at + 16 > last - 15 ? last - 15 : at + 16;
        }
    }
#endif
    return froglet_text_find(text, needle, from);
}

/* The units [from, from + count) of a text, within it. */
static inline FrogletValue fletllvm_text_range(const FrogletString *text, int64_t from, int64_t count, FrogletStatus *status) {
    if (count == 1) {
        uint16_t unit = froglet_text_unit(text, from);
        if (unit < 256)
            return fletllvm_unit_text((uint8_t)unit);
    }
    return froglet_text_range(text, from, count, NULL, status);
}

/* `count` units of `text` from `from`, all of them its own: most are few, of one byte, for a String of the frame. */
static inline FrogletValue fletllvm_text_piece(FrogletString *text, int64_t from, int64_t count, FrogletTextBuffer *into, FrogletStatus *status) {
    if (into == NULL || text->wide || count == 0 || count > 64)
        return froglet_text_range(text, from, count, into, status);
    froglet_text_begin(&into->header, FROGLET_TEXT_IMMORTAL, FROGLET_TEXT_BUFFER_BYTES, 0, 1);
    froglet_copy_bytes(into->units, froglet_text_bytes(text) + from, (size_t)count);
    into->header.length = (int32_t)count;
    return froglet_from_text(&into->header);
}

static inline FrogletValue fletllvm_text_substring(FrogletString *text, int64_t from, bool counted, int64_t count, FrogletTextBuffer *into, FrogletStatus *status) {
    if (counted && count == 1 && from >= 0 && from < text->length && text->length > 1 && from <= INT32_MAX)
        return fletllvm_text_range(text, from, 1, status);
    return froglet_text_substring(froglet_from_text(text), from, counted, count, into, status);
}

bool fletllvm_text_has(uint64_t text, uint64_t part) {
    return fletllvm_text_search(fletllvm_text_cell(text), fletllvm_text_cell(part), 0) >= 0;
}

bool fletllvm_text_has_start(uint64_t text, uint64_t part) {
    const FrogletString *a = fletllvm_text_cell(text), *b = fletllvm_text_cell(part);
    return b->length <= a->length && froglet_text_region_equal(a, 0, b, 0, b->length);
}

bool fletllvm_text_has_end(uint64_t text, uint64_t part) {
    const FrogletString *a = fletllvm_text_cell(text), *b = fletllvm_text_cell(part);
    return b->length <= a->length && froglet_text_region_equal(a, a->length - b->length, b, 0, b->length);
}

int64_t fletllvm_text_find(uint64_t text, uint64_t part, int64_t from) {
    const FrogletString *a = fletllvm_text_cell(text);
    return from < 0 || from > a->length ? -1 : fletllvm_text_search(a, fletllvm_text_cell(part), from);
}

void fletllvm_fail_unit(FrogletStatus *status) { froglet_fail(status, FROGLET_LIST_INDEX, "String index out of bounds."); }

int64_t fletllvm_text_part_any(uint64_t text, int64_t from, int64_t count, FrogletTextBuffer *into, FrogletStatus *status) {
    FrogletString *a = fletllvm_text_cell(text);
    if (count > 1 && count < a->length && from >= 0 && from <= a->length - count)
        return (int64_t)fletllvm_text_piece(a, from, count, into, status).payload.bits;
    return (int64_t)fletllvm_text_substring(fletllvm_text_cell(text), from, true, count, into, status).payload.bits;
}

int64_t fletllvm_text_rest(uint64_t text, int64_t from, FrogletTextBuffer *into, FrogletStatus *status) {
    return (int64_t)fletllvm_text_substring(fletllvm_text_cell(text), from, false, 0, into, status).payload.bits;
}

int64_t fletllvm_text_trim(uint64_t text, FrogletTextBuffer *into, FrogletStatus *status) {
    FrogletString *a = fletllvm_text_cell(text);
    if (a->wide)
        return (int64_t)froglet_text_trim(froglet_from_text(a), into, status).payload.bits;
    const uint8_t *units = froglet_text_bytes(a);
    int64_t start = 0, end = a->length;
    while (start < end && froglet_is_white_byte(units[start]))
        start++;
    while (end > start && froglet_is_white_byte(units[end - 1]))
        end--;
    if (end - start == a->length)
        return (int64_t)froglet_text_share(froglet_from_text(a), into, status).payload.bits;
    return (int64_t)fletllvm_text_piece(a, start, end - start, into, status).payload.bits;
}

/* toUpper or toLower. A text whose units are all below 128 eight at a time: the letters of the other case are those whose 0x20
 * changes. Any other goes through the tables of every letter. */
int64_t fletllvm_text_cased(uint64_t text, int32_t upper, FrogletTextBuffer *into, FrogletStatus *status) {
    FrogletString *a = fletllvm_text_cell(text);
    const uint64_t each = UINT64_C(0x0101010101010101), high = each << 7;
    const uint64_t below = each * (0x80 - (upper ? 'a' : 'A')), above = each * (0x7F - (upper ? 'z' : 'Z'));
    int64_t length = a->length;
    if (length > 0 && !a->wide) {
        FrogletString *made = froglet_text_allocate_in(length, 0, into, status);
        if (made == NULL)
            return 0;
        const uint8_t *from = froglet_text_bytes(a);
        uint8_t *to = froglet_text_bytes(made);
        uint64_t other = 0;
        for (int64_t at = 0; at < length; at += 8) {
            uint64_t units;
            memcpy(&units, from + at, 8);
            if (at + 8 > length)
                units &= ~UINT64_C(0) >> (8 * (at + 8 - length)); /* what follows the text's own is not its own */
            other |= units;
            uint64_t letters = ((units & ~high) + below) & ~((units & ~high) + above) & high;
            units ^= letters >> 2;
            memcpy(to + at, &units, 8);
        }
        if ((other & high) == 0) {
            made->length = length;
            return (int64_t)(uintptr_t)made;
        }
        if (!made->on_stack)
            froglet_release_text(made);
    }
    return (int64_t)froglet_text_change_case(froglet_from_text(a), false, upper ? &flet_case_upper : &flet_case_lower, into, status).payload.bits;
}

/* replace(search, replacement): froglet_text_replace, for units of one byte. */
int64_t fletllvm_text_replaced(uint64_t text, uint64_t search, uint64_t replacement, FrogletTextBuffer *into, FrogletStatus *status) {
    FrogletString *a = fletllvm_text_cell(text), *old = fletllvm_text_cell(search), *with = fletllvm_text_cell(replacement);
    int64_t places[16], count = 0;
    if (old->length == 0 || a->wide || with->wide)
        return (int64_t)froglet_text_replace(froglet_from_text(a), froglet_from_text(old), froglet_from_text(with), into, status).payload.bits;
    int64_t at = fletllvm_text_search(a, old, 0);
    if (at < 0)
        return (int64_t)froglet_text_share(froglet_from_text(a), into, status).payload.bits;
    if (with->length == old->length) {
        /* As long as it was: copied whole, then written over at each place. */
        FrogletString *made = froglet_text_allocate_in(a->length, 0, into, status);
        if (made == NULL)
            return 0;
        froglet_copy_bytes(froglet_text_bytes(made), froglet_text_bytes(a), (size_t)a->length);
        made->length = a->length;
        do {
            froglet_copy_bytes(froglet_text_bytes(made) + at, froglet_text_bytes(with), (size_t)with->length);
            at = fletllvm_text_search(a, old, at + old->length);
        } while (at >= 0);
        return (int64_t)(uintptr_t)made;
    }
    while (at >= 0 && count < 16) {
        places[count++] = at;
        at = fletllvm_text_search(a, old, at + old->length);
    }
    int64_t length = a->length + count * (with->length - old->length);
    if (at >= 0 || length == 0 || length > FROGLET_TEXT_MAX_LENGTH)
        return (int64_t)froglet_text_replace(froglet_from_text(a), froglet_from_text(old), froglet_from_text(with), into, status).payload.bits;
    FrogletString *made = froglet_text_allocate_in(length, 0, into, status);
    if (made == NULL)
        return 0;
    const uint8_t *from = froglet_text_bytes(a), *put = froglet_text_bytes(with);
    uint8_t *to = froglet_text_bytes(made);
    int64_t read = 0;
    for (int64_t k = 0; k < count; k++) {
        froglet_copy_bytes(to, from + read, (size_t)(places[k] - read));
        to += places[k] - read;
        froglet_copy_bytes(to, put, (size_t)with->length);
        to += with->length;
        read = places[k] + old->length;
    }
    froglet_copy_bytes(to, from + read, (size_t)(a->length - read));
    made->length = length;
    return (int64_t)(uintptr_t)made;
}

int64_t fletllvm_text_at_any(uint64_t text, int64_t at, FrogletStatus *status) {
    const FrogletString *a = fletllvm_text_cell(text);
    if (at < 0 || at >= a->length) {
        fletllvm_fail_unit(status);
        return 0;
    }
    return (int64_t)fletllvm_text_range(a, at, 1, status).payload.bits;
}

int64_t fletllvm_text_of_int(int64_t value, FrogletTextBuffer *into, FrogletStatus *status) {
    if (value >= 0 && value <= 9)
        return (int64_t)fletllvm_unit_text((uint8_t)('0' + value)).payload.bits;
    return (int64_t)froglet_text_from_i64(value, into, status).payload.bits;
}

int64_t fletllvm_text_of_real(double value, FrogletStatus *status) {
    return (int64_t)froglet_text_from_f64(value, status).payload.bits;
}

int64_t fletllvm_text_of_bool(int64_t value, FrogletStatus *status) {
    (void)status;
    return (int64_t)froglet_text_from_bool(value != 0).payload.bits;
}

static const FrogletValue fletllvm_no_value = { { 0 }, FROGLET_NULL, 0 };

/* The place of a key's value in a map that holds values of any kind; what fletllvm_map_at gives, borrowed. */
const FrogletValue *fletllvm_map_get(uint64_t map, uint64_t payload, uint64_t tag) {
    const FrogletMap *cell = (const FrogletMap *)(uintptr_t)map;
    FrogletStatus status = FROGLET_OK;
    int64_t slot = fletllvm_map_find(cell, fletllvm_value_of_words(payload, tag), &status);
    return slot < 0 ? &fletllvm_no_value : froglet_map_value_value(cell, slot);
}

const FrogletValue *fletllvm_map_at(uint64_t map, uint64_t payload, uint64_t tag, FrogletStatus *status) {
    const FrogletMap *cell = (const FrogletMap *)(uintptr_t)map;
    FrogletValue key = fletllvm_value_of_words(payload, tag);
    int64_t slot = fletllvm_map_find(cell, key, status);
    if (slot >= 0)
        return froglet_map_value_value(cell, slot);
    fletllvm_fail_missing_key(status, "Map", &key);
    return &fletllvm_no_value;
}

bool fletllvm_map_has(uint64_t map, uint64_t payload, uint64_t tag) {
    FrogletStatus status = FROGLET_OK;
    return fletllvm_map_find((const FrogletMap *)(uintptr_t)map, fletllvm_value_of_words(payload, tag), &status) >= 0;
}

double fletllvm_math_sin(double x) { return sin(x); }
double fletllvm_math_cos(double x) { return cos(x); }
double fletllvm_math_tan(double x) { return tan(x); }
double fletllvm_math_exp(double x) { return exp(x); }
double fletllvm_math_log(double x) { return log(x); }
double fletllvm_math_log10(double x) { return log10(x); }
double fletllvm_math_floor(double x) { return floor(x); }
double fletllvm_math_ceil(double x) { return ceil(x); }
double fletllvm_math_round(double x) { return round(x); }
double fletllvm_math_atan2(double x, double y) { return atan2(x, y); }
double fletllvm_math_pow(double x, double y) { return pow(x, y); }
double fletllvm_math_hypot(double x, double y) { return hypot(x, y); }

void fletllvm_op_eq(FletLlvmModule *mod, const FrogletValue *a, const FrogletValue *b, FrogletValue *out) {
    froglet_move(out, froglet_from_bool(fletllvm_values_equal(mod, *a, *b)));
}

void fletllvm_op_ne(FletLlvmModule *mod, const FrogletValue *a, const FrogletValue *b, FrogletValue *out) {
    froglet_move(out, froglet_from_bool(!fletllvm_values_equal(mod, *a, *b)));
}

static int fletllvm_compare_values(const char *op, const FrogletValue *a, const FrogletValue *b, FrogletStatus *status) {
    if (a->kind == FROGLET_INTEGER && b->kind == FROGLET_INTEGER) {
        int64_t x = froglet_as_i64(*a), y = froglet_as_i64(*b);
        return (x > y) - (x < y);
    }
    if ((a->kind == FROGLET_INTEGER || a->kind == FROGLET_FLOAT) &&
        (b->kind == FROGLET_INTEGER || b->kind == FROGLET_FLOAT)) {
        double x = a->kind == FROGLET_INTEGER ? (double)froglet_as_i64(*a) : froglet_as_f64(*a);
        double y = b->kind == FROGLET_INTEGER ? (double)froglet_as_i64(*b) : froglet_as_f64(*b);
        if (isnan(x) || isnan(y))
            return 2; /* unordered */
        return (x > y) - (x < y);
    }
    if (a->kind == FROGLET_LENGTH && b->kind == FROGLET_LENGTH) {
        if (froglet_length_unit(*a) != froglet_length_unit(*b)) {
            froglet_fail(status, FROGLET_NOT_NUMERIC, "Length comparison requires matching units.");
            return 0;
        }
        double x = froglet_length_value(*a), y = froglet_length_value(*b);
        return (x > y) - (x < y);
    }
    fletllvm_fail_operands(status, op, a, b);
    return 0;
}

void fletllvm_op_lt(const FrogletValue *a, const FrogletValue *b, FrogletValue *out, FrogletStatus *status) {
    int c = fletllvm_compare_values("<", a, b, status);
    fletllvm_operated('<', a, b, froglet_from_bool(!froglet_failed(status) && c != 2 && c < 0), out, status);
}

void fletllvm_op_le(const FrogletValue *a, const FrogletValue *b, FrogletValue *out, FrogletStatus *status) {
    int c = fletllvm_compare_values("<=", a, b, status);
    fletllvm_operated('l', a, b, froglet_from_bool(!froglet_failed(status) && c != 2 && c <= 0), out, status);
}

void fletllvm_op_gt(const FrogletValue *a, const FrogletValue *b, FrogletValue *out, FrogletStatus *status) {
    int c = fletllvm_compare_values(">", a, b, status);
    fletllvm_operated('>', a, b, froglet_from_bool(!froglet_failed(status) && c != 2 && c > 0), out, status);
}

void fletllvm_op_ge(const FrogletValue *a, const FrogletValue *b, FrogletValue *out, FrogletStatus *status) {
    int c = fletllvm_compare_values(">=", a, b, status);
    fletllvm_operated('g', a, b, froglet_from_bool(!froglet_failed(status) && c != 2 && c >= 0), out, status);
}

/* ── Type checks, casts, errors, throw/catch ─────────────────────────────────────────────────────────────── */

/* The program's Result variants, once bound to the C runtime's futures: a Result the runtime builds (a timer that
   fires, a settled future) carries its variant in its definition, not in the auxiliary byte. */
static const FrogletRecordDef *fletllvm_result_defs = NULL;
static int32_t fletllvm_result_def_count = 0;
static int32_t fletllvm_result_ok = 0;

/* Whether a Float is one of Float32's: no further from 0 than its largest number, or not a number at all. */
static inline bool fletllvm_fits_single(double value) {
    return !isfinite(value) || fabs(value) <= FLT_MAX;
}

/* A type's name as its program writes it (FletTypeFacts.DisplayRuntimeTypeName): without the keys (\x1F...\x1E) that tell
 * two types of one name apart, the type's own and those of its type arguments. */
static const char *fletllvm_shown_type(const char *name, char *to, size_t size) {
    size_t at = 0;
    for (const char *c = name; *c != '\0' && at + 1 < size; c++) {
        const char *end = *c == '\x1F' ? strchr(c, '\x1E') : NULL;
        if (end != NULL)
            c = end;
        else
            to[at++] = *c;
    }
    to[at] = '\0';
    return to;
}

#ifdef FLETLLVM_PAGE
/* A library with a page (fletllvm-dom.h): what the type of a page value is called, and whether it is of a type. */
static const char *fletllvm_page_type_name(const FrogletValue *value);
static bool fletllvm_page_is(const FrogletValue *value, const char *bare);
/* The type of a value of std.webgl's, NULL for another's; a member of one (fletllvm-webgl.h). */
static const char *fletllvm_gl_type_name(const FrogletValue *value);
static void fletllvm_gl_member(const FrogletValue *receiver, const char *name, const FrogletValue *args, int32_t argc, FrogletValue *out,
    FrogletStatus *status);
#endif

/* The type an Ok (`ok`), or an Err, of `bare`, a Result<T, E>, holds; false for a Result without arguments. */
static bool fletllvm_result_argument(const char *bare, bool ok, char *to, size_t size) {
    const char *from = strchr(bare, '<'), *end = bare + strlen(bare) - 1;
    if (from == NULL || *end != '>')
        return false;
    from++;
    int depth = 0;
    for (const char *c = from; c < end; c++) {
        if (*c == '\x1F') {
            const char *close = strchr(c, '\x1E');
            c = close != NULL ? close : c;
        } else if (*c == '<' || *c == '(') {
            depth++;
        } else if (*c == '>' || *c == ')') {
            depth--;
        } else if (*c == ',' && depth == 0) {
            if (ok)
                end = c;
            else
                from = c + 1;
            break;
        }
    }
    while (from < end && *from == ' ')
        from++;
    size_t length = (size_t)(end - from);
    if (length == 0 || length >= size)
        return false;
    memcpy(to, from, length);
    to[length] = '\0';
    return true;
}

static bool fletllvm_matches_type_name(FletLlvmModule *mod, const FrogletValue *val, const char *type_name) {
    if (type_name == NULL || type_name[0] == '\0')
        return true;
    size_t len = strlen(type_name);
    bool nullable = len > 0 && type_name[len - 1] == '?';
    /* Optional<T> is a T or null, as the compiler reads hasValue and value off the value itself. */
    if (strncmp(type_name, "Optional<", 9) == 0 && len > 10 && type_name[len - 1] == '>') {
        if (val->kind == FROGLET_NULL)
            return true;
        char inner[256];
        size_t inner_len = len - 10;
        if (inner_len >= sizeof inner)
            return true;
        memcpy(inner, type_name + 9, inner_len);
        inner[inner_len] = '\0';
        return fletllvm_matches_type_name(mod, val, inner);
    }
    if (val->kind == FROGLET_NULL)
        return nullable || strcmp(type_name, "Null") == 0 || strcmp(type_name, "Void") == 0 ||
            strcmp(type_name, "Any") == 0 || strcmp(type_name, "Any?") == 0;
    char bare_buf[256];
    size_t bare_len = nullable ? len - 1 : len;
    if (bare_len >= sizeof(bare_buf))
        bare_len = sizeof(bare_buf) - 1;
    memcpy(bare_buf, type_name, bare_len);
    bare_buf[bare_len] = '\0';
    const char *bare = bare_buf;

    if (strcmp(bare, "Any") == 0)
        return true;
#ifdef FLETLLVM_PAGE
    if (val->kind == FROGLET_HANDLE)
        return fletllvm_page_is(val, bare);
#endif
    if (strncmp(bare, "Result", 6) == 0 && (bare[6] == '\0' || bare[6] == '<') && val->kind == FROGLET_ENUM &&
        fletllvm_result_defs != NULL) {
        const FrogletRecordDef *definition = froglet_definition_of(froglet_as_record(*val));
        if (definition < fletllvm_result_defs || definition >= fletllvm_result_defs + fletllvm_result_def_count)
            return false;
        char held[256];
        if (!fletllvm_result_argument(bare, definition == &fletllvm_result_defs[fletllvm_result_ok], held, sizeof held))
            return true;
        FrogletValue payload = froglet_enum_payload(*val, 0);
        return !(payload.kind == FROGLET_NULL && strcmp(held, "Any") == 0) && fletllvm_matches_type_name(mod, &payload, held);
    }
    if (strcmp(bare, "Null") == 0)
        return val->kind == FROGLET_NULL;
    if (strcmp(bare, "Bool") == 0)
        return val->kind == FROGLET_BOOL;
    if (strcmp(bare, "Int") == 0 || strcmp(bare, "Int64") == 0)
        return val->kind == FROGLET_INTEGER;
    if (strcmp(bare, "Int8") == 0)
        return val->kind == FROGLET_INTEGER && froglet_as_i64(*val) >= INT8_MIN && froglet_as_i64(*val) <= INT8_MAX;
    if (strcmp(bare, "Int16") == 0)
        return val->kind == FROGLET_INTEGER && froglet_as_i64(*val) >= INT16_MIN && froglet_as_i64(*val) <= INT16_MAX;
    if (strcmp(bare, "Int32") == 0)
        return val->kind == FROGLET_INTEGER && froglet_as_i64(*val) >= INT32_MIN && froglet_as_i64(*val) <= INT32_MAX;
    if (strcmp(bare, "UInt8") == 0 || strcmp(bare, "Byte") == 0)
        return val->kind == FROGLET_INTEGER && froglet_as_i64(*val) >= 0 && froglet_as_i64(*val) <= UINT8_MAX;
    if (strcmp(bare, "UInt16") == 0)
        return val->kind == FROGLET_INTEGER && froglet_as_i64(*val) >= 0 && froglet_as_i64(*val) <= UINT16_MAX;
    if (strcmp(bare, "UInt32") == 0)
        return val->kind == FROGLET_INTEGER && froglet_as_i64(*val) >= 0 && froglet_as_i64(*val) <= (int64_t)UINT32_MAX;
    if (strcmp(bare, "UInt64") == 0)
        return val->kind == FROGLET_INTEGER && froglet_as_i64(*val) >= 0;
    /* C's long and unsigned long, as wide as this system's. */
    if (strcmp(bare, "CLong") == 0)
        return val->kind == FROGLET_INTEGER && (int64_t)(long)froglet_as_i64(*val) == froglet_as_i64(*val);
    if (strcmp(bare, "CULong") == 0)
        return val->kind == FROGLET_INTEGER && froglet_as_i64(*val) >= 0 && (int64_t)(unsigned long)froglet_as_i64(*val) == froglet_as_i64(*val);
    /* A Duration and an Angle compile to their seconds and degrees, Floats (FullEmitter), as the C backend's do. */
    if (strcmp(bare, "Duration") == 0 || strcmp(bare, "Angle") == 0)
        return val->kind == FROGLET_FLOAT || val->kind == FROGLET_INTEGER;
    if (strcmp(bare, "Float") == 0 || strcmp(bare, "Float64") == 0 || strcmp(bare, "Number") == 0)
        return val->kind == FROGLET_FLOAT || val->kind == FROGLET_INTEGER;
    if (strcmp(bare, "Float32") == 0)
        return val->kind == FROGLET_INTEGER || (val->kind == FROGLET_FLOAT && fletllvm_fits_single(froglet_as_f64(*val)));
    if (strcmp(bare, "String") == 0)
        return val->kind == FROGLET_STRING;
    if (strcmp(bare, "Length") == 0)
        return val->kind == FROGLET_LENGTH;
    if (strcmp(bare, "LengthUnit") == 0)
        return val->kind == FROGLET_LENGTH_UNIT;
    if (strcmp(bare, "Error") == 0) {
        if (val->kind == FROGLET_ERROR)
            return true;
        if (val->kind == FROGLET_OBJECT) {
            FletLlvmClassDesc *c = fletllvm_class_of(froglet_class_of((FrogletObject *)val->payload.reference));
            return c != NULL && c->is_error;
        }
        return false;
    }
    if (strcmp(bare, "List") == 0 || strncmp(bare, "List<", 5) == 0)
        return val->kind == FROGLET_LIST;
    if (strcmp(bare, "Map") == 0 || strncmp(bare, "Map<", 4) == 0)
        return val->kind == FROGLET_MAP;
    if (strcmp(bare, "Set") == 0 || strncmp(bare, "Set<", 4) == 0)
        return val->kind == FROGLET_SET;
    if (strcmp(bare, "Deque") == 0 || strncmp(bare, "Deque<", 6) == 0)
        return val->kind == FROGLET_DEQUE;
    if (strcmp(bare, "PriorityQueue") == 0 || strncmp(bare, "PriorityQueue<", 14) == 0)
        return val->kind == FROGLET_PRIORITY_QUEUE;
    if (strcmp(bare, "SortedSet") == 0 || strncmp(bare, "SortedSet<", 10) == 0)
        return val->kind == FROGLET_SORTED_SET;
    if (strcmp(bare, "SortedMap") == 0 || strncmp(bare, "SortedMap<", 10) == 0)
        return val->kind == FROGLET_SORTED_MAP;
    if (strcmp(bare, "SlotMap") == 0 || strncmp(bare, "SlotMap<", 8) == 0)
        return val->kind == FROGLET_SLOT_MAP;
    if (strcmp(bare, "PersistentList") == 0 || strncmp(bare, "PersistentList<", 15) == 0)
        return val->kind == FROGLET_PERSISTENT_LIST;
    if (strcmp(bare, "PersistentMap") == 0 || strncmp(bare, "PersistentMap<", 14) == 0)
        return val->kind == FROGLET_PERSISTENT_MAP;
    if (strncmp(bare, "fun(", 4) == 0 || strncmp(bare, "Function<", 9) == 0 || bare[0] == '(')
        return val->kind == FROGLET_FUNCTION;
    if (strcmp(bare, "Function") == 0 && val->kind == FROGLET_FUNCTION)
        return true;
#ifdef FLETLLVM_PAGE
    if (fletllvm_gl_type_name(val) != NULL)
        return strcmp(bare, fletllvm_gl_type_name(val)) == 0;
#endif
    if (val->kind == FROGLET_OBJECT && froglet_class_of(froglet_as_object(*val))->order == FROGLET_CLASS_OF_HOST)
        return strcmp(bare, froglet_class_of(froglet_as_object(*val))->name) == 0;
    /* A record's type name starts with its definition's key and no other type's does: a record and another type that the
     * program, or the runtime, calls the same are never taken for each other. */
    if (val->kind == FROGLET_RECORD || bare[0] == '\x1F')
        return val->kind == FROGLET_RECORD && bare[0] == '\x1F' &&
            fletllvm_means_record(bare, froglet_definition_of(froglet_as_record(*val)));
    /* Future and Future<T>, not every class whose name starts with Future (FutureCompletionStatementSyntax). */
    if (strcmp(bare, "Future") == 0 || strncmp(bare, "Future<", 7) == 0)
        return froglet_is_future(*val);
    /* Strip Froglet's internal runtime qualification prefix (\x1F...\x1E<DisplayName>) on BOTH sides: the type's own, not
     * a type argument's (WorkerChannel<\x1F...\x1EDelivery>). */
    const char *display_bare = bare;
    for (const char *c = bare; *c != '\0' && *c != '<'; c++)
        if (*c == '\x1E')
            display_bare = c + 1;

    if (val->kind == FROGLET_OBJECT) {
        FletLlvmClassDesc *c = fletllvm_class_of(froglet_class_of((FrogletObject *)val->payload.reference));
#ifdef FROGLET_RT_WORKERS
        if (c == NULL) {
            const FrogletClassDef *k = froglet_class_of((FrogletObject *)val->payload.reference);
            if (k == &froglet_channel_class)
                return strncmp(display_bare, "WorkerChannel", 13) == 0;
            if (k == &froglet_worker_class)
                return strncmp(display_bare, "Worker", 6) == 0 && display_bare[6] != 'C';
            if (k == &froglet_worker_step_class)
                return strncmp(display_bare, "WorkerStep", 10) == 0 || strncmp(display_bare, "Step", 4) == 0;
        }
#endif
        if (c == NULL)
            return false;
        const char *c_sep = strrchr(c->name, '\x1E');
        const char *c_disp = c_sep != NULL ? c_sep + 1 : c->name;
        if (strcmp(c->name, bare) == 0 || strcmp(c_disp, display_bare) == 0)
            return true;
        for (int32_t i = 0; i < c->assignable_count; i++) {
            if (c->assignable[i] != NULL) {
                const char *a_sep = strrchr(c->assignable[i], '\x1E');
                const char *a_disp = a_sep != NULL ? a_sep + 1 : c->assignable[i];
                if (strcmp(c->assignable[i], bare) == 0 || strcmp(a_disp, display_bare) == 0)
                    return true;
            }
        }
        int32_t cur = c->base_id;
        while (cur >= 0 && cur < mod->class_count) {
            const char *b_sep = strrchr(mod->classes[cur].name, '\x1E');
            const char *b_disp = b_sep != NULL ? b_sep + 1 : mod->classes[cur].name;
            if (strcmp(mod->classes[cur].name, bare) == 0 || strcmp(b_disp, display_bare) == 0)
                return true;
            cur = mod->classes[cur].base_id;
        }
        return false;
    }
    if (val->kind == FROGLET_ENUM) {
        /* By the name of its enum, which can be that of others of the program. */
        const FletLlvmEnumDesc *e = fletllvm_enum_of(mod, froglet_definition_of(froglet_as_record(*val)));
        return e != NULL && strcmp(e->name, bare) == 0;
    }
    return false;
}

/* What fletllvm_matches_type_name answers for one type constant, worked out once: for the names that only test a
 * value's kind, the kind; for every other name, FLETLLVM_TT_FULL, which asks fletllvm_matches_type_name each time. */
enum {
    FLETLLVM_TT_UNSET = 0, FLETLLVM_TT_FULL, FLETLLVM_TT_ANY, FLETLLVM_TT_KIND, FLETLLVM_TT_NUMBER, FLETLLVM_TT_SINGLE,
    /* Result<T, E>: the answer depends on what the value holds. */
    FLETLLVM_TT_RESULT
};

struct FletLlvmTypeTest {
    uint8_t mode;
    uint8_t kind;
    bool null_ok;
    /* What the full test answers for null: 0 not asked yet, 1 no, 2 yes. */
    uint8_t null_answer;
    /* Of a Result: how what an Err (0) and an Ok (1) hold is tested. */
    uint8_t held_mode[2], held_kind[2];
};

static void fletllvm_classify_type(struct FletLlvmTypeTest *test, const char *type_name) {
    test->mode = FLETLLVM_TT_FULL;
    test->kind = 0;
    size_t len = strlen(type_name);
    bool nullable = len > 0 && type_name[len - 1] == '?';
    test->null_ok = len == 0 || nullable || strcmp(type_name, "Null") == 0 || strcmp(type_name, "Any") == 0 ||
        strcmp(type_name, "Any?") == 0;
    size_t bare_len = nullable ? len - 1 : len;
    if (len == 0) {
        test->mode = FLETLLVM_TT_ANY;
        return;
    }
    if (bare_len >= 255)
        return;
    char bare[256];
    memcpy(bare, type_name, bare_len);
    bare[bare_len] = '\0';
    if (strcmp(bare, "Any") == 0) {
        test->mode = FLETLLVM_TT_ANY;
    } else if (strcmp(bare, "Bool") == 0) {
        test->mode = FLETLLVM_TT_KIND; test->kind = FROGLET_BOOL;
    } else if (strcmp(bare, "Int") == 0 || strcmp(bare, "Int64") == 0) {
        test->mode = FLETLLVM_TT_KIND; test->kind = FROGLET_INTEGER;
    } else if (strcmp(bare, "String") == 0) {
        test->mode = FLETLLVM_TT_KIND; test->kind = FROGLET_STRING;
    } else if (strcmp(bare, "Float") == 0 || strcmp(bare, "Float64") == 0 || strcmp(bare, "Number") == 0) {
        test->mode = FLETLLVM_TT_NUMBER;
    } else if (strcmp(bare, "Float32") == 0) {
        test->mode = FLETLLVM_TT_SINGLE;
    } else if (strcmp(bare, "List") == 0 || strncmp(bare, "List<", 5) == 0) {
        test->mode = FLETLLVM_TT_KIND; test->kind = FROGLET_LIST;
    } else if (strcmp(bare, "Map") == 0 || strncmp(bare, "Map<", 4) == 0) {
        test->mode = FLETLLVM_TT_KIND; test->kind = FROGLET_MAP;
    } else if (strcmp(bare, "Set") == 0 || strncmp(bare, "Set<", 4) == 0) {
        test->mode = FLETLLVM_TT_KIND; test->kind = FROGLET_SET;
    } else if (strncmp(bare, "Result<", 7) == 0) {
        test->mode = FLETLLVM_TT_RESULT;
        for (int ok = 0; ok < 2; ok++) {
            struct FletLlvmTypeTest held;
            char name[256];
            held.mode = FLETLLVM_TT_FULL;
            held.kind = 0;
            if (fletllvm_result_argument(bare, ok == 1, name, sizeof name))
                fletllvm_classify_type(&held, name);
            test->held_mode[ok] = held.mode;
            test->held_kind[ok] = held.kind;
        }
    }
}

#define FLETLLVM_TYPE_CACHE_SIZE 4096u
typedef struct FletLlvmTypeCacheEntry {
    const FletLlvmModule *mod;
    const void *def;
    int32_t idx;
    uint8_t kind;
    bool result;
} FletLlvmTypeCacheEntry;
static FROGLET_RT_TLS FletLlvmTypeCacheEntry fletllvm_type_cache[FLETLLVM_TYPE_CACHE_SIZE];

/* fletllvm_matches_type_name(mod, val, the constant's text), from the constant's classification when it has one. */
static bool fletllvm_matches_type_const(FletLlvmModule *mod, const FrogletValue *val, int32_t idx, const char *type_name) {
    if (mod->type_tests == NULL) {
        mod->type_tests = (struct FletLlvmTypeTest *)calloc((size_t)mod->const_count, sizeof(struct FletLlvmTypeTest));
        if (mod->type_tests == NULL)
            return fletllvm_matches_type_name(mod, val, type_name);
    }
    struct FletLlvmTypeTest *test = &mod->type_tests[idx];
    if (test->mode == FLETLLVM_TT_UNSET)
        fletllvm_classify_type(test, type_name);
    /* Null is answered by the full test, since Optional<T> and Void accept it too; its answer depends on the name
     * only, so it is asked once. */
    if (val->kind == FROGLET_NULL) {
        if (test->null_answer == 0)
            test->null_answer = fletllvm_matches_type_name(mod, val, type_name) ? 2 : 1;
        return test->null_answer == 2;
    }
    switch (test->mode) {
    case FLETLLVM_TT_ANY: return true;
    case FLETLLVM_TT_KIND: return val->kind == test->kind;
    case FLETLLVM_TT_NUMBER: return val->kind == FROGLET_FLOAT || val->kind == FROGLET_INTEGER;
    case FLETLLVM_TT_SINGLE:
        return val->kind == FROGLET_INTEGER || (val->kind == FROGLET_FLOAT && fletllvm_fits_single(froglet_as_f64(*val)));
    case FLETLLVM_TT_RESULT: {
        const FrogletRecordDef *held = val->kind == FROGLET_ENUM ? froglet_definition_of(froglet_as_record(*val)) : NULL;
        if (held == NULL || held < fletllvm_result_defs || held >= fletllvm_result_defs + fletllvm_result_def_count)
            return fletllvm_matches_type_name(mod, val, type_name);
        int ok = held == &fletllvm_result_defs[fletllvm_result_ok];
        uint32_t kind = froglet_enum_payload(*val, 0).kind;
        if (kind != FROGLET_NULL) {
            if (test->held_mode[ok] == FLETLLVM_TT_ANY || (test->held_mode[ok] == FLETLLVM_TT_KIND && kind == test->held_kind[ok]))
                return true;
            if (test->held_mode[ok] == FLETLLVM_TT_NUMBER && (kind == FROGLET_FLOAT || kind == FROGLET_INTEGER))
                return true;
        }
        return fletllvm_matches_type_name(mod, val, type_name);
    }
    default: break;
    }
    /* For an object, a record or an enum value the answer depends only on its class or definition, which never change
     * once registered: remembered by type constant and definition. */
    const void *def = NULL;
    if (val->kind == FROGLET_OBJECT)
        def = froglet_class_of((FrogletObject *)val->payload.reference);
    else if (val->kind == FROGLET_RECORD || val->kind == FROGLET_ENUM)
        def = froglet_definition_of(froglet_as_record(*val));
    if (def == NULL)
        return fletllvm_matches_type_name(mod, val, type_name);
    size_t slot = (((uintptr_t)def >> 4) * 31u + (uint32_t)idx * 7u + (uint32_t)val->kind) & (FLETLLVM_TYPE_CACHE_SIZE - 1);
    FletLlvmTypeCacheEntry *entry = &fletllvm_type_cache[slot];
    if (entry->mod == mod && entry->def == def && entry->idx == idx && entry->kind == val->kind)
        return entry->result;
    bool result = fletllvm_matches_type_name(mod, val, type_name);
    entry->mod = mod;
    entry->def = def;
    entry->idx = idx;
    entry->kind = val->kind;
    entry->result = result;
    return result;
}

/* The name typeOf gives a value at run time; the cast failure names it too. */
static const char *fletllvm_runtime_type_name(FletLlvmModule *mod, const FrogletValue *value) {
    const char *tn = "Any";
    switch ((*value).kind) {
        case FROGLET_NULL: tn = "Null"; break;
        case FROGLET_BOOL: tn = "Bool"; break;
        case FROGLET_INTEGER: tn = "Int"; break;
        case FROGLET_FLOAT: tn = "Float"; break;
        case FROGLET_STRING: tn = "String"; break;
        case FROGLET_LENGTH: tn = "Length"; break;
        case FROGLET_LENGTH_UNIT: tn = "LengthUnit"; break;
        case FROGLET_LIST: tn = "List"; break;
        case FROGLET_MAP: tn = "Map"; break;
        case FROGLET_SET: tn = "Set"; break;
        case FROGLET_FUNCTION: tn = "Function"; break;
        case FROGLET_ERROR: tn = "Error"; break;
        case FROGLET_OBJECT: {
            FletLlvmObjectCell *obj = (FletLlvmObjectCell *)(*value).payload.reference;
            tn = froglet_class_of(&obj->header)->name;
#ifdef FLETLLVM_PAGE
            if (fletllvm_gl_type_name(value) != NULL)
                tn = fletllvm_gl_type_name(value);
#endif
            break;
        }
        case FROGLET_RECORD:
            tn = froglet_definition_of(froglet_as_record((*value)))->name;
            break;
        case FROGLET_ENUM: {
            /* An enum value's type is its enum, not its variant: the enum whose variant table holds it. */
            const FrogletRecordDef *definition = froglet_definition_of(froglet_as_record((*value)));
            const FletLlvmEnumDesc *e = fletllvm_enum_of(mod, definition);
            tn = e != NULL ? e->name : definition->name;
            break;
        }
#ifdef FLETLLVM_PAGE
        case FROGLET_HANDLE: tn = fletllvm_page_type_name(value); break;
#endif
        default:
            if (fletllvm_collection_name(value->kind) != NULL)
                tn = fletllvm_collection_name(value->kind);
            break;
    }
    return tn;
}

void fletllvm_check_type(FletLlvmModule *mod, FrogletValue *val, int32_t type_const_idx, FrogletStatus *status) {
    char *type_name = fletllvm_const_cstr(mod, type_const_idx);
    if (type_name == NULL)
        return;
    if (!fletllvm_matches_type_const(mod, val, type_const_idx, type_name)) {
        /* The virtual machine's message (FletVirtualMachine.ExecuteCheckType). */
        char message[512];
        char shown[256];
        snprintf(message, sizeof message, "Expected a value of type '%s', found '%s'%s.",
            fletllvm_shown_type(type_name, shown, sizeof shown), fletllvm_runtime_type_name(mod, val),
            val->kind == FROGLET_RECORD ? " (record type identity does not match)" : "");
        fletllvm_fail_with(status, FROGLET_FIELD_CONTRACT, fletllvm_copied(message));
        return;
    }
    if (val->kind == FROGLET_INTEGER) {
        size_t len = strlen(type_name);
        bool is_float = strncmp(type_name, "Float", 5) == 0 && (len == 5 || type_name[5] == '?' || type_name[5] == '3' || type_name[5] == '6');
        if (is_float)
            *val = froglet_from_f64((double)froglet_as_i64(*val));
    }
}

/* What a function gives, against what it declares, where the compiler could not tell. `said`: the type as the runtime
 * names it, as the program does, and the function's name, between U+001D (FullEmitter's nameResults). */
void fletllvm_check_result(FletLlvmModule *mod, const FrogletValue *val, int32_t said_const_idx, FrogletStatus *status) {
    char *said = fletllvm_const_cstr(mod, said_const_idx);
    char *shown = said != NULL ? strchr(said, '\x1D') : NULL;
    char *name = shown != NULL ? strchr(shown + 1, '\x1D') : NULL;
    char type[1024];
    if (name == NULL || (size_t)(shown - said) >= sizeof type)
        return;
    memcpy(type, said, (size_t)(shown - said));
    type[shown - said] = '\0';
    /* Any takes no null here, as in the virtual machine; fletllvm_matches_type_name, asked about places too, lets it in. */
    if (fletllvm_matches_type_name(mod, val, type) && (val->kind != FROGLET_NULL || strcmp(type, "Any") != 0))
        return;
    /* The virtual machine's message (FletVirtualMachine.ExecuteReturn). */
    fletllvm_fail_saying(status, "FLET2006", "Function '%s' expects return type '%.*s', but returned '%s'.", name + 1,
        (int)(name - shown - 1), shown + 1, fletllvm_runtime_type_name(mod, val));
}

/* An Int the code found out of the range of the exact-width type `type_const_idx`. */
void fletllvm_check_width(FletLlvmModule *mod, int64_t number, int32_t type_const_idx, FrogletStatus *status) {
    FrogletValue value = froglet_from_i64(number);
    fletllvm_check_type(mod, &value, type_const_idx, status);
}

/* CheckType at a site that remembers the class or definition that last passed it (FullWriter.checkType): the answer
 * depends only on that, which never changes once registered. That of a Result<T, E> depends on what the value holds too,
 * and is asked each time. */
#if defined(FROGLET_SHORT_CELLS)
typedef uint32_t FletLlvmTypeSite;
#else
typedef const void *FletLlvmTypeSite;
#endif
void fletllvm_check_type_at(FletLlvmModule *mod, FrogletValue *val, int32_t type_const_idx, FletLlvmTypeSite *site, FrogletStatus *status) {
    FletLlvmTypeSite type = 0;
    if (val->kind == FROGLET_OBJECT || val->kind == FROGLET_RECORD || val->kind == FROGLET_ENUM) {
#if defined(FROGLET_SHORT_CELLS)
        type = val->kind == FROGLET_OBJECT ? ((const FrogletObject *)val->payload.reference)->number : froglet_as_record(*val)->header.number;
#else
        type = val->kind == FROGLET_OBJECT ? (const void *)froglet_class_of((const FrogletObject *)val->payload.reference)
            : froglet_definition_of(froglet_as_record(*val));
#endif
    }
    fletllvm_check_type(mod, val, type_const_idx, status);
    if (type != 0 && !froglet_failed(status) && mod->type_tests != NULL && mod->type_tests[type_const_idx].mode != FLETLLVM_TT_RESULT)
        __atomic_store_n(site, type, __ATOMIC_RELAXED);
}

void fletllvm_type_is(FletLlvmModule *mod, const FrogletValue *val, int32_t type_const_idx, FrogletValue *out) {
    char *type_name = fletllvm_const_cstr(mod, type_const_idx);
    bool ok = type_name != NULL && fletllvm_matches_type_const(mod, val, type_const_idx, type_name);
    froglet_move(out, froglet_from_bool(ok));
}

/* TypeIs of a value the generated code holds in registers, as its two words. */
bool fletllvm_is_type(FletLlvmModule *mod, uint64_t payload, uint64_t tag, int32_t type_const_idx) {
    char *type_name = fletllvm_const_cstr(mod, type_const_idx);
    FrogletValue value = fletllvm_value_of_words(payload, tag);
    return type_name != NULL && fletllvm_matches_type_const(mod, &value, type_const_idx, type_name);
}

void fletllvm_cast_type(FletLlvmModule *mod, const FrogletValue *val, int32_t type_const_idx, FrogletValue *out, FrogletStatus *status) {
    char *type_name = fletllvm_const_cstr(mod, type_const_idx);
    bool ok = type_name != NULL && fletllvm_matches_type_const(mod, val, type_const_idx, type_name);
    if (!ok) {
        /* The virtual machine's message (FletTypeFacts.DescribeFailedCast): the value's type and the target's. */
        char message[512];
        char shown[256];
        const char *target = type_name != NULL ? fletllvm_shown_type(type_name, shown, sizeof shown) : "?";
        if (val->kind == FROGLET_NULL) {
            snprintf(message, sizeof message, "Cannot cast null to '%s'.", target);
        } else {
            const char *actual = fletllvm_runtime_type_name(mod, val);
            const char *article = actual[0] != '\0' && strchr("AEIOU", actual[0]) != NULL ? "an" : "a";
            snprintf(message, sizeof message, "Cannot cast %s '%s' to '%s'.", article, actual, target);
        }
        fletllvm_fail_with(status, FROGLET_CAST_FAILED, fletllvm_copied(message));
        return;
    }
    froglet_assign(out, *val);
}

void fletllvm_create_error(const FrogletValue *args, int32_t argc, FrogletValue *out, FrogletStatus *status) {
    fletllvm_create_error_at(args, argc, -1, out, status);
}

void fletllvm_create_error_at(const FrogletValue *args, int32_t argc, int32_t site, FrogletValue *out, FrogletStatus *status) {
    const FrogletValue *code = argc >= 2 ? &args[0] : NULL;
    const FrogletValue *msg = argc >= 2 ? &args[1] : (argc >= 1 ? &args[0] : NULL);
    FrogletValue msg_val = (msg != NULL && msg->kind == FROGLET_STRING)
        ? froglet_retain(*msg)
        : (msg != NULL ? froglet_text_display_value(*msg, status) : froglet_text_empty());
    if (froglet_failed(status))
        return;
    /* The Error keeps its code: froglet_error_of_texts owns a copy, where froglet_error_of_text keeps the pointer it is
       given (a literal's), which the code's C string freed right after would leave dangling. */
    froglet_error_value err = (code != NULL && code->kind == FROGLET_STRING)
        ? froglet_error_of_texts(*code, msg_val, NULL, site, 0, 0, status)
        : froglet_error_of_text("FLET4000", msg_val, site, 0, 0, status);
    froglet_release(&msg_val);
    if (froglet_failed(status))
        return;
    err = froglet_error_counted(err);
    froglet_move(out, froglet_error_box(err, status));
    froglet_error_texts_release(err.texts);
}

/* An Error of constant texts: one cell for every time the code makes it, with the two Strings, its module's constants, that
 * who reads its texts gets (fletllvm_error_text). */
typedef struct FletLlvmConstantError {
    FrogletErrorCell cell;
    FrogletValue code;
    FrogletValue message;
} FletLlvmConstantError;
static const FrogletRecordDef fletllvm_constant_error_def = {
    "Error", 0, froglet_error_checks, (uint16_t)sizeof(FletLlvmConstantError), NULL, FROGLET_NUMBERED(CONSTANT_ERROR)
};
struct FletLlvmMadeError {
    int32_t code; /* the number of its code's constant plus 2: 1 for none, 0 while nothing is made */
    FrogletValue error;
};

/* The Error of constants `code` (-1: none) and `message` that `site` makes, borrowed from the module; or, when another of the
 * same message is there, a new one in `own`, which the caller gives back. NULL when it failed. */
static const FrogletValue *fletllvm_made_error(FletLlvmModule *mod, int32_t code, int32_t message, int32_t site, FrogletValue *own, FrogletStatus *status) {
    if (mod->made_errors == NULL)
        mod->made_errors = (struct FletLlvmMadeError *)calloc((size_t)mod->const_count, sizeof *mod->made_errors);
    struct FletLlvmMadeError *made = mod->made_errors != NULL ? &mod->made_errors[message] : NULL;
    if (made != NULL && made->code == code + 2 && ((const FrogletErrorCell *)made->error.payload.reference)->error.site == site)
        return &made->error;
    FrogletValue args[2] = { code >= 0 ? mod->consts[code] : froglet_null(), mod->consts[message] };
    fletllvm_create_error_at(code >= 0 ? args : args + 1, code >= 0 ? 2 : 1, site, own, status);
    if (froglet_failed(status) || made == NULL || made->code != 0)
        return froglet_failed(status) ? NULL : own;
    FrogletValue value = froglet_record_new_bare(&fletllvm_constant_error_def, status);
    if (froglet_failed(status))
        return NULL;
    value.kind = FROGLET_ERROR;
    FletLlvmConstantError *cell = (FletLlvmConstantError *)value.payload.reference;
    cell->cell.error = ((const FrogletErrorCell *)own->payload.reference)->error;
    if (cell->cell.error.texts != NULL)
        cell->cell.error.texts->references++;
    cell->code = args[0];
    cell->message = args[1];
    made->error = value;
    made->code = code + 2;
    return &made->error;
}

void fletllvm_constant_error(FletLlvmModule *mod, int32_t code, int32_t message, FrogletValue *out, FrogletStatus *status) {
    fletllvm_constant_error_at(mod, code, message, -1, out, status);
}

void fletllvm_constant_error_at(FletLlvmModule *mod, int32_t code, int32_t message, int32_t site, FrogletValue *out, FrogletStatus *status) {
    FrogletValue own = froglet_null();
    const FrogletValue *error = fletllvm_made_error(mod, code, message, site, &own, status);
    if (error != NULL)
        *out = froglet_retain(*error);
    froglet_release(&own);
}

static void fletllvm_free_made_errors(FletLlvmModule *mod) {
    for (int32_t i = 0; mod->made_errors != NULL && i < mod->const_count; i++)
        if (mod->made_errors[i].code != 0)
            froglet_release(&mod->made_errors[i].error);
    free(mod->made_errors);
    mod->made_errors = NULL;
}

/* An Error just made for a throw alone. */
static void fletllvm_throw_made(froglet_error_value error, FrogletStatus *status) {
    if (froglet_failed(status))
        return;
    error = froglet_error_counted(error);
    froglet_throw(status, error);
    froglet_error_texts_release(error.texts);
}

/* The Error thrown last, when a value was: the handler that receives it gets this very one (fletllvm_catch). It holds the texts
 * the status names, as froglet_thrown_error does for an Error that is no value. */
static FROGLET_RT_TLS FrogletValue fletllvm_thrown;

static inline void fletllvm_keep_thrown(FrogletValue error) {
    FrogletValue before = fletllvm_thrown;
    fletllvm_thrown = error;
    if (before.kind != FROGLET_NULL)
        froglet_release(&before);
}

/* What holds the texts of the last failure thrown. */
typedef struct FletLlvmThrown {
    FrogletValue value;
    froglet_error_value error;
    bool pending;
} FletLlvmThrown;

static FletLlvmThrown fletllvm_take_thrown(void) {
    FletLlvmThrown taken = { fletllvm_thrown, froglet_thrown_error, froglet_thrown_pending };
    fletllvm_thrown = froglet_null();
    froglet_thrown_error.texts = NULL;
    froglet_thrown_pending = false;
    return taken;
}

static void fletllvm_drop_thrown(FletLlvmThrown taken) {
    froglet_release(&taken.value);
    froglet_error_texts_release(taken.error.texts);
}

static void fletllvm_put_thrown_back(FletLlvmThrown taken) {
    fletllvm_drop_thrown(fletllvm_take_thrown());
    fletllvm_thrown = taken.value;
    froglet_thrown_error = taken.error;
    froglet_thrown_pending = taken.pending;
}

void fletllvm_throw(const FrogletValue *val, FrogletStatus *status) {
    if (val->kind == FROGLET_ERROR) {
        if (froglet_failed(status))
            return;
        const froglet_error_value *error = &((const FrogletErrorCell *)val->payload.reference)->error;
        froglet_fail(status, error->code, error->message);
        fletllvm_keep_thrown(froglet_retain(*val));
        froglet_thrown_pending = false;
        return;
    }
    if (val->kind == FROGLET_OBJECT) {
        FletLlvmClassDesc *c = fletllvm_class_of(froglet_class_of((FrogletObject *)val->payload.reference));
        if (c != NULL && c->is_error) {
            fletllvm_throw_made(froglet_error_of_object(*val, -1, 0, 0, status), status);
            return;
        }
    }
    FrogletValue display = val->kind == FROGLET_STRING ? froglet_retain(*val) : froglet_text_display_value(*val, status);
    if (!froglet_failed(status))
        fletllvm_throw_made(froglet_error_of_text(FROGLET_THROWN_VALUE, display, -1, 0, 0, status), status);
    froglet_release(&display);
}

void fletllvm_throw_constant(FletLlvmModule *mod, int32_t code, int32_t message, FrogletStatus *status) {
    fletllvm_throw_constant_at(mod, code, message, -1, status);
}

void fletllvm_throw_constant_at(FletLlvmModule *mod, int32_t code, int32_t message, int32_t site, FrogletStatus *status) {
    FrogletValue own = froglet_null();
    const FrogletValue *error = fletllvm_made_error(mod, code, message, site, &own, status);
    if (error != NULL)
        fletllvm_throw(error, status);
    froglet_release(&own);
}

void fletllvm_property_code(FletLlvmModule *mod, const FrogletValue *receiver, int32_t name_const_idx, FrogletValue *out, FrogletStatus *status);
void fletllvm_property_message(FletLlvmModule *mod, const FrogletValue *receiver, int32_t name_const_idx, FrogletValue *out, FrogletStatus *status);

/* `code` (`which` 1) or `message` (2), the constant `name`, of a value the code knows to be an Error or an instance of a class
 * that extends it. */
void fletllvm_error_text(FletLlvmModule *mod, uint64_t payload, uint64_t tag, int32_t name, int32_t which, FrogletValue *out, FrogletStatus *status) {
    FrogletValue error = fletllvm_value_of_words(payload, tag);
    if (error.kind == FROGLET_ERROR && froglet_definition_of(froglet_as_record(error)) == &fletllvm_constant_error_def) {
        const FletLlvmConstantError *cell = (const FletLlvmConstantError *)error.payload.reference;
        FrogletValue text = which == 1 ? cell->code : cell->message;
        if (text.kind == FROGLET_STRING) {
            *out = froglet_retain(text);
            return;
        }
    }
    (which == 1 ? fletllvm_property_code : fletllvm_property_message)(mod, &error, name, out, status);
}

/* The errors the running handlers caught, innermost last, as the virtual machine's caught-error stack: a bare
   `throw;`, and the end of a finally reached by an error, rethrow the last one. */
static FROGLET_RT_TLS FrogletValue *fletllvm_caught = NULL;
static FROGLET_RT_TLS int32_t fletllvm_caught_count = 0;
static FROGLET_RT_TLS int32_t fletllvm_caught_capacity = 0;

static void fletllvm_push_caught(FrogletValue error) {
    if (fletllvm_caught_count == fletllvm_caught_capacity) {
        int32_t capacity = fletllvm_caught_capacity == 0 ? 8 : fletllvm_caught_capacity * 2;
        FrogletValue *grown = (FrogletValue *)realloc(fletllvm_caught, (size_t)capacity * sizeof *grown);
        if (grown == NULL)
            return;
        fletllvm_caught = grown;
        fletllvm_caught_capacity = capacity;
    }
    fletllvm_caught[fletllvm_caught_count++] = froglet_retain(error);
}

void fletllvm_leave_catch(void) {
    if (fletllvm_caught_count > 0)
        froglet_release(&fletllvm_caught[--fletllvm_caught_count]);
}

void fletllvm_rethrow(FrogletStatus *status) {
    if (fletllvm_caught_count == 0) {
        froglet_fail(status, "FLET9026", "A bare throw was executed without an active caught error.");
        return;
    }
    FrogletValue error = fletllvm_caught[--fletllvm_caught_count];
    fletllvm_throw(&error, status);
    froglet_release(&error);
}

/* The Error thrown last when it is the failure in `status`, else NULL. */
static const froglet_error_value *fletllvm_thrown_in(const FrogletStatus *status) {
    if (froglet_thrown_pending || fletllvm_thrown.kind != FROGLET_ERROR)
        return NULL;
    const froglet_error_value *thrown = &((const FrogletErrorCell *)fletllvm_thrown.payload.reference)->error;
    return status->code == thrown->code && status->message == thrown->message ? thrown : NULL;
}

/* The instruction the failure in `status` is shown at, or -1: where its Error was made, else where it was first seen. */
static int32_t fletllvm_site_of(const FrogletStatus *status) {
    const froglet_error_value *thrown = fletllvm_thrown_in(status);
    if (thrown == NULL && froglet_thrown_pending && status->code == froglet_thrown_error.code &&
            status->message == froglet_thrown_error.message)
        thrown = &froglet_thrown_error;
    if (thrown != NULL && thrown->site >= 0)
        return thrown->site;
    int32_t taken = froglet_futures_failed_site(status);
    if (taken >= 0)
        return taken;
    return fletllvm_failed_code == status->code && fletllvm_failed_message == status->message ? fletllvm_failed_site : -1;
}

/* What a handler for the type constant `type` (-1: any Error) receives of the failure in `status`, which is then clean again;
 * false when it is none of its own, and the failure goes on. `kept`: a bare throw can ask for it again. */
bool fletllvm_catch(FletLlvmModule *mod, int32_t type, int32_t kept, FrogletStatus *status, FrogletValue *out) {
    bool same = fletllvm_thrown_in(status) != NULL;
    int32_t site = same ? -1 : fletllvm_site_of(status);
    fletllvm_failed_site = -1;
    froglet_error_value caught;
    FrogletValue error;
    if (same) {
        status->code = NULL;
        status->message = NULL;
        error = fletllvm_thrown;
        fletllvm_thrown = froglet_null();
        if (type < 0 && kept == 0) {
            *out = error;
            return true;
        }
        caught = ((const FrogletErrorCell *)error.payload.reference)->error;
    } else {
        FrogletStatus boxing = FROGLET_OK;
        caught = froglet_catch(status);
        caught.site = site;
        error = froglet_error_box(caught, &boxing);
    }
    char *expected = type >= 0 ? fletllvm_const_cstr(mod, type) : NULL;
    if (expected != NULL && expected[0] != '\0' && !fletllvm_matches_type_const(mod, &error, type, expected)) {
        if (error.kind == FROGLET_ERROR) {
            fletllvm_throw(&error, status);
        } else {
            froglet_throw(status, caught);
        }
        froglet_release(&error);
        return false;
    }
    if (kept != 0)
        fletllvm_push_caught(error);
    *out = error;
    return true;
}

/* ── References ──────────────────────────────────────────────────────────────────────────────────────────── */

static FletLlvmRefCell *fletllvm_alloc_ref(uint8_t ref_kind, FrogletValue *out, FrogletStatus *status) {
    FrogletValue v = froglet_object_new(&fletllvm_ref_class_def, status);
    if (froglet_failed(status))
        return NULL;
    FletLlvmRefCell *r = (FletLlvmRefCell *)v.payload.reference;
    r->target = froglet_null();
    r->key = froglet_null();
    r->slot_ptr = NULL;
    r->upvalue_cell = NULL;
    r->field_idx = -1;
    r->class_id = -1;
    r->ref_kind = ref_kind;
    froglet_move(out, v);
    return r;
}

void fletllvm_ref_local(FrogletValue *slot, FrogletValue *out, FrogletStatus *status) {
    FletLlvmRefCell *r = fletllvm_alloc_ref(FLETLLVM_REF_PTR, out, status);
    if (r != NULL)
        r->slot_ptr = slot;
}

void fletllvm_ref_global(FletLlvmModule *mod, int32_t slot, FrogletValue *out, FrogletStatus *status) {
    FletLlvmRefCell *r = fletllvm_alloc_ref(FLETLLVM_REF_PTR, out, status);
    if (r != NULL && slot >= 0 && slot < mod->global_count)
        r->slot_ptr = &mod->globals[slot];
}

/* A reference to a captured variable, by its cell. */
void fletllvm_ref_upvalue(FrogletCell *cell, FrogletValue *out, FrogletStatus *status) {
    FletLlvmRefCell *r = fletllvm_alloc_ref(FLETLLVM_REF_CELL, out, status);
    if (r != NULL)
        r->upvalue_cell = cell;
}

void fletllvm_ref_field(FletLlvmModule *mod, const FrogletValue *obj, int32_t field_idx, int32_t class_id, FrogletValue *out, FrogletStatus *status) {
    (void)mod;
    FletLlvmRefCell *r = fletllvm_alloc_ref(FLETLLVM_REF_FIELD, out, status);
    if (r != NULL) {
        froglet_assign(&r->target, *obj);
        r->field_idx = field_idx;
        r->class_id = class_id;
    }
}

void fletllvm_ref_index(const FrogletValue *container, const FrogletValue *index, FrogletValue *out, FrogletStatus *status) {
    FletLlvmRefCell *r = fletllvm_alloc_ref(FLETLLVM_REF_INDEX, out, status);
    if (r != NULL) {
        froglet_assign(&r->target, *container);
        /* A String of the caller's frame does not last as long as the reference may. */
        r->key = froglet_map_keep_key(*index, status);
    }
}

void fletllvm_ref_load(FletLlvmModule *mod, const FrogletValue *ref_val, FrogletValue *out, FrogletStatus *status) {
    if (ref_val->kind != FROGLET_OBJECT || froglet_class_of((FrogletObject *)ref_val->payload.reference) != &fletllvm_ref_class_def) {
        froglet_fail(status, "FLET2005", "Expected a reference value.");
        return;
    }
    FletLlvmRefCell *r = (FletLlvmRefCell *)ref_val->payload.reference;
    switch (r->ref_kind) {
    case FLETLLVM_REF_PTR:
        if (r->slot_ptr != NULL)
            fletllvm_load_cell(r->slot_ptr, out);
        break;
    case FLETLLVM_REF_CELL:
        /* The variable itself, in the box its function and its closures share, as fletllvm_load_upvalue reads it. */
        if (r->upvalue_cell != NULL)
            fletllvm_load_cell(&r->upvalue_cell->as.value, out);
        break;
    case FLETLLVM_REF_FIELD:
        fletllvm_get_field(mod, &r->target, r->field_idx, r->class_id, out, status);
        break;
    case FLETLLVM_REF_INDEX:
        fletllvm_get_index(&r->target, &r->key, out, status);
        break;
    }
}

void fletllvm_ref_store(FletLlvmModule *mod, const FrogletValue *ref_val, const FrogletValue *val, FrogletStatus *status) {
    if (ref_val->kind != FROGLET_OBJECT || froglet_class_of((FrogletObject *)ref_val->payload.reference) != &fletllvm_ref_class_def) {
        froglet_fail(status, "FLET2005", "Expected a reference value.");
        return;
    }
    FletLlvmRefCell *r = (FletLlvmRefCell *)ref_val->payload.reference;
    switch (r->ref_kind) {
    case FLETLLVM_REF_PTR:
        if (r->slot_ptr != NULL)
            fletllvm_store_cell(r->slot_ptr, val);
        break;
    case FLETLLVM_REF_CELL:
        if (r->upvalue_cell != NULL)
            fletllvm_store_cell(&r->upvalue_cell->as.value, val);
        break;
    case FLETLLVM_REF_FIELD:
        fletllvm_set_field(mod, &r->target, r->field_idx, r->class_id, val, false, status);
        break;
    case FLETLLVM_REF_INDEX:
        fletllvm_set_index(&r->target, &r->key, val, status);
        break;
    }
}

/* ── Closures & upvalues ─────────────────────────────────────────────────────────────────────────────────── */

void fletllvm_fresh_local_cell(FrogletValue *slot, FrogletStatus *status) {
    FrogletValue box_val = froglet_object_new(&fletllvm_cell_box_class_def, status);
    if (froglet_failed(status))
        return;
    FletLlvmCellBox *box = (FletLlvmCellBox *)box_val.payload.reference;
    box->value = froglet_null();
    froglet_move(slot, box_val);
}

void fletllvm_fresh_global_cell(FletLlvmModule *mod, int32_t slot, FrogletStatus *status) {
    if (slot >= 0 && slot < mod->global_count)
        fletllvm_fresh_local_cell(&mod->globals[slot], status);
}

void fletllvm_load_cell(const FrogletValue *slot, FrogletValue *out) {
    if (slot->kind == FROGLET_OBJECT && froglet_class_of((FrogletObject *)slot->payload.reference) == &fletllvm_cell_box_class_def) {
        FletLlvmCellBox *box = (FletLlvmCellBox *)slot->payload.reference;
        froglet_assign(out, box->value);
    } else {
        froglet_assign(out, *slot);
    }
}

void fletllvm_store_cell(FrogletValue *slot, const FrogletValue *val) {
    if (slot->kind == FROGLET_OBJECT && froglet_class_of((FrogletObject *)slot->payload.reference) == &fletllvm_cell_box_class_def) {
        FletLlvmCellBox *box = (FletLlvmCellBox *)slot->payload.reference;
        froglet_assign(&box->value, *val);
    } else {
        froglet_assign(slot, *val);
    }
}

void fletllvm_make_closure(FletLlvmModule *mod, int32_t func_id, FletLlvmClosure *outer_env,
    FrogletValue *locals, const int32_t *cap_sources, const int32_t *cap_indexes, int32_t cap_count,
    FrogletValue *out, FrogletStatus *status) {
    if (func_id < 0 || func_id >= mod->func_count) {
        froglet_fail(status, "FLET2005", "Invalid closure function id.");
        return;
    }
    FrogletCell *cells_buf[64];
    FrogletCell **cells = cap_count <= 64 ? cells_buf : (FrogletCell **)malloc((size_t)cap_count * sizeof(FrogletCell *));
    FrogletClosure *outer = (FrogletClosure *)outer_env;
    for (int32_t i = 0; i < cap_count; i++) {
        int32_t src = cap_sources[i];
        int32_t idx = cap_indexes[i];
        if (src == 0) { /* Local */
            FrogletCell *cell = froglet_cell_new(true, status);
            if (froglet_failed(status))
                break;
            if (locals[idx].kind == FROGLET_OBJECT && froglet_class_of((FrogletObject *)locals[idx].payload.reference) == &fletllvm_cell_box_class_def) {
                froglet_cell_assign(cell, locals[idx]);
            } else {
                FrogletValue box_val = froglet_null();
                fletllvm_fresh_local_cell(&box_val, status);
                if (!froglet_failed(status)) {
                    FletLlvmCellBox *box = (FletLlvmCellBox *)box_val.payload.reference;
                    froglet_assign(&box->value, locals[idx]);
                    froglet_move(&locals[idx], box_val);
                    froglet_cell_assign(cell, locals[idx]);
                }
            }
            cells[i] = cell;
        } else if (src == 1) { /* Upvalue */
            cells[i] = outer != NULL ? outer->captures[idx] : froglet_cell_new(true, status);
        } else { /* Global */
            FrogletCell *cell = froglet_cell_new(true, status);
            if (froglet_failed(status))
                break;
            if (mod->globals[idx].kind == FROGLET_OBJECT && froglet_class_of((FrogletObject *)mod->globals[idx].payload.reference) == &fletllvm_cell_box_class_def) {
                froglet_cell_assign(cell, mod->globals[idx]);
            } else {
                FrogletValue box_val = froglet_null();
                fletllvm_fresh_local_cell(&box_val, status);
                if (!froglet_failed(status)) {
                    FletLlvmCellBox *box = (FletLlvmCellBox *)box_val.payload.reference;
                    froglet_assign(&box->value, mod->globals[idx]);
                    froglet_move(&mod->globals[idx], box_val);
                    froglet_cell_assign(cell, mod->globals[idx]);
                }
            }
            cells[i] = cell;
        }
    }
    FrogletValue cl = froglet_failed(status)
        ? froglet_null()
        : froglet_closure_new(&mod->funcs[func_id].rt_def, cap_count > 0, status);
    if (!froglet_failed(status) && cl.kind == FROGLET_FUNCTION) {
        for (int32_t i = 0; i < cap_count; i++)
            froglet_closure_capture(cl, i, cells[i]);
    }
    for (int32_t i = 0; i < cap_count; i++) {
        if (cap_sources[i] != 1 && cells[i] != NULL)
            froglet_cell_release(&cells[i]);
    }
    if (cells != cells_buf)
        free(cells);
    froglet_move(out, cl);
}

/* The function values the code makes itself (FullWriter.makeClosure): a captured variable's cell holds its value, and is
 * shared by the function that has the variable and by every closure that captures it. */

/* A new cell, which holds null. */
FrogletCell *fletllvm_variable_cell(FrogletStatus *status) {
    return froglet_cell_new(true, status);
}

void fletllvm_drop_variable(FrogletCell *cell) {
    froglet_cell_release(&cell);
}

/* A closure of function `func_id` whose code and cells the caller writes next. */
uint64_t fletllvm_new_closure(FletLlvmModule *mod, int32_t func_id, FrogletStatus *status) {
    return froglet_closure_new(&mod->funcs[func_id].rt_def, false, status).payload.bits;
}

/* The cell a closure has of a global that each turn of a loop has anew: it holds the cell box the global is in, as
 * fletllvm_make_closure leaves it, with a count for the closure. */
FrogletCell *fletllvm_global_cell(FletLlvmModule *mod, int32_t slot, FrogletStatus *status) {
    FrogletCell *cell = froglet_cell_new(true, status);
    if (cell == NULL)
        return NULL;
    FrogletValue *global = &mod->globals[slot];
    if (!(global->kind == FROGLET_OBJECT && froglet_class_of((FrogletObject *)global->payload.reference) == &fletllvm_cell_box_class_def)) {
        FrogletValue box = froglet_null();
        fletllvm_fresh_local_cell(&box, status);
        if (froglet_failed(status)) {
            froglet_cell_release(&cell);
            return NULL;
        }
        froglet_assign(&((FletLlvmCellBox *)box.payload.reference)->value, *global);
        froglet_move(global, box);
    }
    froglet_cell_assign(cell, *global);
    return cell;
}

/* A value called that is no function, and one called with another number of arguments: the virtual machine's words. */
static void fletllvm_fail_not_a_function(FrogletStatus *status) {
    froglet_fail(status, FROGLET_NOT_A_FUNCTION, "The called value is not a function belonging to this runtime.");
}

static void fletllvm_fail_argument_count(FrogletStatus *status, int32_t wanted, int32_t given) {
    fletllvm_fail_saying(status, FROGLET_ARGUMENT_COUNT, "Function expects %d argument(s), but received %d.", (int)wanted, (int)given);
}

/* The code of a value called with `argc` arguments, when it is a function that takes as many: its direct entry, which
 * takes and gives any values. */
FletLlvmDirect fletllvm_callee(uint64_t payload, uint64_t tag, int32_t argc, FrogletStatus *status) {
    const FrogletClosure *closure = (const FrogletClosure *)(uintptr_t)payload;
    if ((uint8_t)tag != FROGLET_FUNCTION || closure->typed == NULL) {
        fletllvm_fail_not_a_function(status);
        return NULL;
    }
    if (closure->definition->parameter_count != argc) {
        fletllvm_fail_argument_count(status, closure->definition->parameter_count, argc);
        return NULL;
    }
    return (FletLlvmDirect)closure->typed;
}

/* The same where another language's function or object may be there, or a wrong value: NULL for what fletllvm_call_value calls
 * or refuses. */
FletLlvmDirect fletllvm_direct_of(uint64_t payload, uint64_t tag, int32_t argc) {
    const FrogletClosure *closure = (const FrogletClosure *)(uintptr_t)payload;
    return (uint8_t)tag == FROGLET_FUNCTION && closure->definition->parameter_count == argc ? (FletLlvmDirect)closure->typed : NULL;
}

FROGLET_SMALL void fletllvm_fail_call(FrogletStatus *status) {
    fletllvm_fail_not_a_function(status);
}

/* A captured variable stored, by its cell. */
void fletllvm_store_upvalue(FrogletCell *cell, const FrogletValue *val) {
    fletllvm_store_cell(&cell->as.value, val);
}

void fletllvm_call_value(FletLlvmModule *mod, const FrogletValue *callee,
    FrogletValue *args, int32_t argc, FrogletValue *ret, FrogletStatus *status) {
    if (callee->kind != FROGLET_FUNCTION) {
        if (!flet_dynamic_call(mod, callee, NULL, args, argc, ret, status))
            fletllvm_fail_not_a_function(status);
        return;
    }
    FrogletClosure *cl = (FrogletClosure *)callee->payload.reference;
    FletLlvmFuncDesc *desc = (FletLlvmFuncDesc *)(void *)((char *)cl->definition - offsetof(FletLlvmFuncDesc, rt_def));
    if (argc != desc->param_count) {
        fletllvm_fail_argument_count(status, desc->param_count, argc);
        return;
    }
    desc->fn(mod, (FletLlvmClosure *)cl, args, argc, ret, status);
}

/* ── Objects, records, enums ─────────────────────────────────────────────────────────────────────────────── */

/* The header of a cell of one, its fields still to write. */
static inline int64_t fletllvm_new_cell(size_t size, const FrogletRecordDef *definition, FrogletStatus *status) {
    FrogletRecord *cell = (FrogletRecord *)froglet_cell_take(size, definition->name, status);
    if (cell == NULL)
        return 0;
    cell->header.references = 1;
    cell->header.collector = 0;
    cell->header.reserved = 0;
    froglet_header_define(&cell->header, definition);
    return (int64_t)(intptr_t)cell;
}

int64_t fletllvm_new_object(FletLlvmModule *mod, int32_t class_id, FrogletStatus *status) {
    const FrogletClassDef *klass = &mod->classes[class_id].rt_def;
    FrogletObject *object = (FrogletObject *)froglet_cell_take(klass->cell_size, klass->name, status);
    if (object == NULL)
        return 0;
    object->references = 1;
    object->collector = 0;
    object->hooks = 0;
    froglet_object_define(object, klass);
    return (int64_t)(intptr_t)object;
}

int64_t fletllvm_new_record(FletLlvmModule *mod, int32_t record_id, FrogletStatus *status) {
    const FrogletRecordDef *definition = &mod->records[record_id].rt_def;
    return fletllvm_new_cell(froglet_cell_size(definition), definition, status);
}

int64_t fletllvm_new_variant(FletLlvmModule *mod, int32_t enum_id, int32_t variant_idx, int32_t payload_count, FrogletStatus *status) {
    const FrogletRecordDef *definition = &mod->enums[enum_id].variant_defs[variant_idx];
    if (FROGLET_UNLIKELY(definition->field_count != payload_count)) {
        froglet_fail(status, "FLET2005", "An enum variant was given a wrong number of parts.");
        return 0;
    }
    return fletllvm_new_cell(froglet_cell_size(definition), definition, status);
}

void fletllvm_create_object(FletLlvmModule *mod, int32_t class_id, FrogletValue *out, FrogletStatus *status) {
    if (class_id < 0 || class_id >= mod->class_count) {
        froglet_fail(status, "FLET2005", "Unknown class id.");
        return;
    }
    FletLlvmClassDesc *cls = &mod->classes[class_id];
    FrogletValue v = froglet_object_new(&cls->rt_def, status);
    if (froglet_failed(status))
        return;
    FrogletObject *obj = (FrogletObject *)v.payload.reference;
    const FletLlvmFieldDesc *own = mod->own_classes != NULL ? mod->own_classes[class_id].fields : NULL;
    for (int32_t i = 0; i < cls->field_count && !froglet_failed(status); i++) {
        int32_t dk = cls->fields[i].default_kind;
        if (dk == 1) {
            fletllvm_field_move(obj, i, froglet_list_new(fletllvm_list_def(mod, cls->fields[i].form), 0, status));
        } else if (dk >= 2 && dk <= 10) {
            /* EmptyMap, EmptySet, EmptyDeque, EmptyPriorityQueue, EmptySortedSet, EmptySortedMap, EmptySlotMap,
             * EmptyPersistentList, EmptyPersistentMap */
            FrogletValue empty = froglet_null();
            if (fletllvm_empties[dk - 2] == NULL)
                froglet_fail(status, "FLET2005", "The collection that a field starts with is not in the program.");
            else
                fletllvm_empties[dk - 2](cls->fields[i].form, &empty, status);
            fletllvm_field_move(obj, i, empty);
        } else {
            bool text = own != NULL && cls->fields[i].default_value.kind == FROGLET_STRING;
            FrogletPlace place = fletllvm_place(&cls->rt_def, i);
            FrogletValue first = text ? own[i].default_value : cls->fields[i].default_value;
            /* A place for numbers alone holds no null: its constructor sets it before anything reads it (Constructors.flet). */
            if (first.kind == FROGLET_NULL)
                froglet_place_clear((char *)obj + place.offset, place.tag);
            else
                froglet_place_write((char *)obj + place.offset, place.tag, froglet_retain(first));
        }
    }
    froglet_move(out, v);
}

static int32_t fletllvm_find_field(const FletLlvmClassDesc *cls, const char *name) {
    for (int32_t i = 0; i < cls->field_count; i++) {
        if (strcmp(cls->fields[i].name, name) == 0)
            return i;
    }
    return -1;
}

/* Whether `cls` is class `class_id` or extends it (-1: any class): what the generated code takes for granted of a field
 * (Kinds.flet) is of that class's, so an object of another one must not give, or be given, a value through it. */
static bool fletllvm_extends(FletLlvmModule *mod, const FletLlvmClassDesc *cls, int32_t class_id, FrogletStatus *status) {
    if (class_id < 0)
        return true;
    for (const FletLlvmClassDesc *at = cls; at != NULL;
            at = at->base_id >= 0 && at->base_id < mod->class_count ? &mod->classes[at->base_id] : NULL)
        if (at == &mod->classes[class_id])
            return true;
    froglet_fail(status, "FLET2401", "Invalid field access for the object's class.");
    return false;
}

void fletllvm_get_field(FletLlvmModule *mod, const FrogletValue *obj_val, int32_t field_idx, int32_t class_id, FrogletValue *out, FrogletStatus *status) {
    FletLlvmClassDesc *cls = fletllvm_class_of_value(obj_val);
    if (cls == NULL) {
        fletllvm_fail_object(status, 0);
        return;
    }
    FletLlvmObjectCell *obj = (FletLlvmObjectCell *)obj_val->payload.reference;
    if (field_idx < 0 || field_idx >= cls->field_count) {
        froglet_fail(status, "FLET2005", "Unknown object field.");
        return;
    }
    if (!fletllvm_extends(mod, cls, class_id, status))
        return;
    froglet_assign(out, fletllvm_field(&obj->header, field_idx));
}

void fletllvm_set_field(FletLlvmModule *mod, const FrogletValue *obj_val, int32_t field_idx, int32_t class_id, const FrogletValue *val, bool initializing, FrogletStatus *status) {
    (void)initializing;
    FletLlvmClassDesc *cls = fletllvm_class_of_value(obj_val);
    if (cls == NULL) {
        fletllvm_fail_object(status, 1);
        return;
    }
    FletLlvmObjectCell *obj = (FletLlvmObjectCell *)obj_val->payload.reference;
    if (field_idx < 0 || field_idx >= cls->field_count) {
        froglet_fail(status, "FLET2005", "Unknown object field.");
        return;
    }
    if (!fletllvm_extends(mod, cls, class_id, status))
        return;
    fletllvm_field_move(&obj->header, field_idx, froglet_retain(*val));
}

#define FLETLLVM_METHOD_CACHE_SIZE 4096u
typedef struct FletLlvmMethodCacheEntry {
    const FletLlvmModule *mod;
    const FletLlvmClassDesc *cls;
    int32_t name_idx;
    int32_t fn_id;
} FletLlvmMethodCacheEntry;
static FROGLET_RT_TLS FletLlvmMethodCacheEntry fletllvm_method_cache[FLETLLVM_METHOD_CACHE_SIZE];
static int32_t fletllvm_find_method(FletLlvmModule *mod, FletLlvmClassDesc *cls, const char *name);

/* The function `cls` answers the name constant with, -1 for none. Classes and their methods never change once registered:
 * the search is remembered by class and name. */
static int32_t fletllvm_method_of(FletLlvmModule *mod, FletLlvmClassDesc *cls, int32_t name_const_idx) {
    size_t slot = (((uintptr_t)cls >> 4) * 31u + (uint32_t)name_const_idx) & (FLETLLVM_METHOD_CACHE_SIZE - 1);
    FletLlvmMethodCacheEntry *cached = &fletllvm_method_cache[slot];
    if (cached->mod != mod || cached->cls != cls || cached->name_idx != name_const_idx) {
        cached->fn_id = fletllvm_find_method(mod, cls, fletllvm_const_cstr(mod, name_const_idx));
        cached->mod = mod;
        cached->cls = cls;
        cached->name_idx = name_const_idx;
    }
    return cached->fn_id;
}

void fletllvm_call_method(FletLlvmModule *mod, const FrogletValue *receiver, int32_t name_const_idx,
    FrogletValue *args, int32_t argc, FrogletValue *ret, FrogletStatus *status) {
    FletLlvmClassDesc *cls = fletllvm_class_of_value(receiver);
    if (cls == NULL) {
        fletllvm_fail_object(status, 2);
        return;
    }
    int32_t fn_id = fletllvm_method_of(mod, cls, name_const_idx);
    if (fn_id < 0 || fn_id >= mod->func_count) {
        froglet_fail(status, "FLET2005", "Undefined method on object.");
        return;
    }
    /* Compiled code keeps the receiver in the slot before its arguments: they are the callee's as they stand. */
    if (args == receiver + 1) {
        mod->funcs[fn_id].fn(mod, NULL, (FrogletValue *)receiver, argc + 1, ret, status);
        return;
    }
    FrogletValue full_buf[32];
    FrogletValue *full = (argc + 1 <= 32) ? full_buf : (FrogletValue *)malloc((size_t)(argc + 1) * sizeof(FrogletValue));
    full[0] = *receiver;
    for (int32_t i = 0; i < argc; i++)
        full[i + 1] = args[i];
    mod->funcs[fn_id].fn(mod, NULL, full, argc + 1, ret, status);
    if (full != full_buf)
        free(full);
}

/* ── What the compiler could not type (FullWriter.testGiven), against the type declared there ── */

static bool fletllvm_fits(FletLlvmModule *mod, const FrogletValue *value, const char *type, const char *runtime_type) {
    return type == NULL || fletllvm_matches_type_name(mod, value, runtime_type != NULL ? runtime_type : type);
}

static bool fletllvm_check_argument(FletLlvmModule *mod, const FletLlvmParamDesc *wanted, const FrogletValue *value, FrogletStatus *status) {
    if (wanted->is_ref || fletllvm_fits(mod, value, wanted->type_name, wanted->runtime_type))
        return true;
    fletllvm_fail_saying(status, "FLET2005", "Parameter '%s' expects '%s', but received '%s'.", wanted->name, wanted->type_name,
        fletllvm_runtime_type_name(mod, value));
    return false;
}

/* The arguments of a call that `which` names, the first by its bit 0. */
void fletllvm_check_given(FletLlvmModule *mod, int32_t func, const FrogletValue *args, int32_t argc, int64_t which, FrogletStatus *status) {
    if (func < 0 || func >= mod->func_count)
        return;
    const FletLlvmFuncDesc *called = &mod->funcs[func];
    for (int32_t k = 0; k < argc && k < called->param_count && k < 63 && which >> k != 0; k++)
        if ((which >> k & 1) != 0 && !fletllvm_check_argument(mod, &called->params[k], &args[k], status))
            return;
}

/* `receiver` is followed by its `argc` arguments; what the call itself refuses is left to it. */
void fletllvm_check_method_given(FletLlvmModule *mod, const FrogletValue *receiver, int32_t name_const_idx, int32_t argc, int64_t which, FrogletStatus *status) {
    FletLlvmClassDesc *cls = fletllvm_class_of_value(receiver);
    if (cls != NULL)
        fletllvm_check_given(mod, fletllvm_method_of(mod, cls, name_const_idx), receiver, argc + 1, which << 1, status);
}

/* The function of a closure; one that stays in the frame of what makes it has its number and a bit instead of a
 * definition (FullWriter.makeClosure). */
static const FletLlvmFuncDesc *fletllvm_called_function(const FletLlvmModule *mod, const FrogletClosure *closure) {
    uintptr_t held = (uintptr_t)closure->definition;
    if ((held & 1) != 0)
        return &mod->funcs[held >> 1];
    return (const FletLlvmFuncDesc *)(held - offsetof(FletLlvmFuncDesc, rt_def));
}

/* `callee` is followed by its `argc` arguments, every one of which is tested. */
void fletllvm_check_value_given(FletLlvmModule *mod, const FrogletValue *callee, int32_t argc, FrogletStatus *status) {
    if (callee->kind != FROGLET_FUNCTION)
        return;
    const FrogletClosure *closure = (const FrogletClosure *)callee->payload.reference;
    if (closure->typed == NULL)
        return;
    const FletLlvmFuncDesc *called = fletllvm_called_function(mod, closure);
    if (called->rt_def.parameter_count != argc)
        return;
    for (int32_t k = 0; k < argc; k++)
        if (!fletllvm_check_argument(mod, &called->params[k], &callee[k + 1], status))
            return;
}

void fletllvm_check_stored(FletLlvmModule *mod, const FrogletValue *object, int32_t field, const FrogletValue *value, FrogletStatus *status) {
    const FletLlvmClassDesc *cls = fletllvm_class_of_value(object);
    if (cls == NULL || field < 0 || field >= cls->field_count)
        return;
    const FletLlvmFieldDesc *wanted = &cls->fields[field];
    if (!fletllvm_fits(mod, value, wanted->type_name, wanted->runtime_type))
        fletllvm_fail_saying(status, "FLET2403", "Field '%s' expects '%s', but received '%s'.", wanted->name, wanted->type_name,
            fletllvm_runtime_type_name(mod, value));
}

void fletllvm_check_stored_through(FletLlvmModule *mod, const FrogletValue *reference, const FrogletValue *value, FrogletStatus *status) {
    if (reference->kind != FROGLET_OBJECT || froglet_class_of((FrogletObject *)reference->payload.reference) != &fletllvm_ref_class_def)
        return;
    const FletLlvmRefCell *place = (const FletLlvmRefCell *)reference->payload.reference;
    if (place->ref_kind == FLETLLVM_REF_FIELD)
        fletllvm_check_stored(mod, &place->target, place->field_idx, value, status);
}

/* A method no class of the program that the receiver can be of has, or one of null: what the call fails with. */
FROGLET_SMALL void fletllvm_fail_method(FletLlvmModule *mod, FrogletValue *recv, int32_t name_const_idx, FrogletValue *args, int32_t argc,
    FrogletValue *out, FrogletStatus *status) {
    fletllvm_call_method(mod, recv, name_const_idx, args, argc, out, status);
    if (!froglet_failed(status))
        froglet_fail(status, "FLET2005", "A value without that method had one.");
}

/* What `cls` answers the name constant `name_idx` with, made on the first call and found in the class's list after
 * (at most one entry for each method name the program calls on it; two threads that make the same one at once leave
 * two alike, which does no harm); NULL without such a method, or out of memory. */
static const FletLlvmMethodEntry *fletllvm_method_entry(FletLlvmModule *mod, FletLlvmClassDesc *cls, int32_t name_idx) {
    FletLlvmMethodEntry *head = __atomic_load_n(&cls->entries, __ATOMIC_ACQUIRE);
    for (const FletLlvmMethodEntry *entry = head; entry != NULL; entry = entry->next)
        if (entry->name_idx == name_idx)
            return entry;
    int32_t fn_id = fletllvm_find_method(mod, cls, fletllvm_const_cstr(mod, name_idx));
    if (fn_id < 0 || fn_id >= mod->func_count)
        return NULL;
    FletLlvmMethodEntry *made = (FletLlvmMethodEntry *)malloc(sizeof *made);
    if (made == NULL)
        return NULL;
#if defined(FROGLET_SHORT_CELLS)
    made->number = cls->rt_def.number;
#else
    made->klass = &cls->rt_def;
#endif
    made->direct = mod->funcs[fn_id].direct;
    made->name_idx = name_idx;
    made->param_count = mod->funcs[fn_id].param_count;
    made->next = head;
    while (!__atomic_compare_exchange_n(&cls->entries, &made->next, made, false, __ATOMIC_RELEASE, __ATOMIC_ACQUIRE)) {
    }
    return made;
}

static FROGLET_RT_TLS const FletLlvmMethodEntry *fletllvm_entry_cache[FLETLLVM_METHOD_CACHE_SIZE];

/* A method call whose site does not remember the receiver's class (FullWriter.callMethod): the direct entry of its
 * method, remembered at the site; NULL when the call must go through fletllvm_call_method, which reports a receiver
 * without the method, and serves a method that does not take as many arguments as the call gives. */
FletLlvmDirect fletllvm_method_miss(FletLlvmModule *mod, uint64_t payload, uint64_t tag, int32_t name_idx, int32_t argc,
    const FletLlvmMethodEntry **site) {
    if ((uint8_t)tag != FROGLET_OBJECT)
        return NULL;
    const FrogletClassDef *klass = froglet_class_of((const FrogletObject *)(uintptr_t)payload);
    size_t slot = (((uintptr_t)klass >> 3) * 31u + (uint32_t)name_idx) & (FLETLLVM_METHOD_CACHE_SIZE - 1);
    const FletLlvmMethodEntry *entry = fletllvm_entry_cache[slot];
    if (entry == NULL || !fletllvm_entry_is_of(entry, klass) || entry->name_idx != name_idx) {
        FletLlvmClassDesc *cls = fletllvm_class_of(klass);
        entry = cls != NULL ? fletllvm_method_entry(mod, cls, name_idx) : NULL;
        if (entry == NULL)
            return NULL;
        fletllvm_entry_cache[slot] = entry;
    }
    if (entry->direct == NULL || entry->param_count != argc + 1)
        return NULL;
    __atomic_store_n(site, entry, __ATOMIC_RELEASE);
    return entry->direct;
}

static int32_t fletllvm_find_method(FletLlvmModule *mod, FletLlvmClassDesc *cls, const char *name) {
    int32_t fn_id = -1;
    while (cls != NULL && name != NULL) {
        for (int32_t i = 0; i < cls->method_count; i++) {
            if (strcmp(cls->methods[i].name, name) == 0 && cls->methods[i].function_id >= 0) {
                fn_id = cls->methods[i].function_id;
                break;
            }
        }
        if (fn_id >= 0)
            break;
        cls = (cls->base_id >= 0 && cls->base_id < mod->class_count) ? &mod->classes[cls->base_id] : NULL;
    }
    return fn_id;
}

static FrogletValue fletllvm_make_record_with_fields(const FrogletRecordDef *def, const FrogletValue *fields, int32_t count, FrogletStatus *status) {
    FrogletValue v = froglet_record_new(def, status);
    if (froglet_failed(status))
        return froglet_null();
    FrogletRecord *r = froglet_as_record(v);
    for (int32_t i = 0; i < count; i++)
        froglet_record_set_part(r, i, froglet_retain(fields[i]));
    return v;
}

void fletllvm_make_enum(FletLlvmModule *mod, int32_t enum_id, int32_t variant_idx,
    const FrogletValue *payloads, int32_t payload_count, FrogletValue *out, FrogletStatus *status) {
    if (enum_id < 0 || enum_id >= mod->enum_count) {
        froglet_fail(status, "FLET2005", "Unknown enum id.");
        return;
    }
    FletLlvmEnumDesc *e = &mod->enums[enum_id];
    if (variant_idx < 0 || variant_idx >= e->variant_count) {
        froglet_fail(status, "FLET2005", "Unknown enum variant.");
        return;
    }
    if (e->variant_defs[variant_idx].field_count != payload_count) {
        froglet_fail(status, "FLET2005", "An enum variant was given a wrong number of parts.");
        return;
    }
    FrogletValue v = fletllvm_make_record_with_fields(&e->variant_defs[variant_idx], payloads, payload_count, status);
    if (!froglet_failed(status)) {
        v.kind = FROGLET_ENUM;
        v.variant = (uint16_t)variant_idx;
    }
    froglet_move(out, v);
}

static const FrogletFieldCheck fletllvm_result_payload_check[1] = { { FROGLET_CHECK_ANY, 0, true, NULL } };

static bool fletllvm_name_is(const char *name, const char *bare) {
    if (name == NULL)
        return false;
    size_t length = strlen(name), bare_length = strlen(bare);
    if (length < bare_length || strcmp(name + length - bare_length, bare) != 0)
        return false;
    char before = length == bare_length ? '.' : name[length - bare_length - 1];
    return before == '.' || before == '\x1E';
}

/* Marks every class that extends Error as an error class, with its code and message fields' offsets, which the C
   runtime reads when an instance is thrown: the class flag in the bytecode is set only on some of them. */
static bool fletllvm_names_error(const char *name) {
    if (name == NULL)
        return false;
    const char *sep = strrchr(name, '\x1E');
    const char *display = sep != NULL ? sep + 1 : name;
    return strcmp(display, "Error") == 0 || strcmp(display, "std.Error") == 0;
}

/* The function of a class's method, searched up its bases; -1 when it has none. */
static int32_t fletllvm_method_function(FletLlvmModule *mod, const FletLlvmClassDesc *cls, const char *name, int32_t params) {
    for (int32_t guard = 0; cls != NULL && guard < 64; guard++) {
        for (int32_t i = 0; i < cls->method_count; i++) {
            if (cls->methods[i].name != NULL && strcmp(cls->methods[i].name, name) == 0 &&
                    cls->methods[i].function_id >= 0 && cls->methods[i].function_id < mod->func_count &&
                    (params < 0 || mod->funcs[cls->methods[i].function_id].param_count == params))
                return cls->methods[i].function_id;
        }
        cls = cls->base_id >= 0 && cls->base_id < mod->class_count ? &mod->classes[cls->base_id] : NULL;
    }
    return -1;
}

/* Runs one of an instance's own methods for the C runtime's hooks (display, ==, a map's hash). */
/* `running`: the bit of FrogletObject.hooks that says this hook of the object runs. A hook that comes back to its own
 * object is refused, as the virtual machine refuses it; displaying it is "<cycle>" (froglet_display_value). */
static FrogletValue fletllvm_run_hook(FrogletValue self, const char *name, uint8_t running, const FrogletValue *other, FrogletStatus *status) {
    FletLlvmModule *mod = fletllvm_active_mod;
    FletLlvmClassDesc *cls = mod != NULL && self.kind == FROGLET_OBJECT ? fletllvm_class_of(froglet_class_of((FrogletObject *)self.payload.reference)) : NULL;
    int32_t fn = cls != NULL ? fletllvm_method_function(mod, cls, name, other != NULL ? 2 : 1) : -1;
    FrogletValue result = froglet_null();
    if (froglet_failed(status))
        return result; /* a function starts with a clean status (FullWriter.cleanStatus) */
    if (fn < 0) {
        froglet_fail(status, "FLET2005", "Undefined method on object.");
        return result;
    }
    FrogletObject *object = froglet_as_object(self);
    if (object->hooks & running) {
        fletllvm_fail_saying(status, FROGLET_HOOK_RECURSION, "Value method '%s.%s' called itself recursively.", cls->name, name);
        return result;
    }
    /* Held for the call, as fletllvm_closure_trampoline holds its arguments. */
    FrogletValue args[2] = { froglet_retain(self), other != NULL ? froglet_retain(*other) : froglet_null() };
    object->hooks |= running;
    mod->funcs[fn].fn(mod, NULL, args, other != NULL ? 2 : 1, &result, status);
    object->hooks &= (uint8_t)~running;
    froglet_release(&args[0]);
    froglet_release(&args[1]);
    return result;
}

static FrogletValue fletllvm_hook_to_string(FrogletValue self, FrogletStatus *status) {
    return fletllvm_run_hook(self, "toString", 2, NULL, status);
}

static bool fletllvm_hook_equals(FrogletValue self, FrogletValue other, FrogletStatus *status) {
    if (other.kind != FROGLET_OBJECT)
        return false;
    FrogletValue result = fletllvm_run_hook(self, "equals", 1, &other, status);
    bool equal = result.kind == FROGLET_BOOL && froglet_as_bool(result);
    froglet_release(&result);
    return equal;
}

static int64_t fletllvm_hook_hash_code(FrogletValue self, FrogletStatus *status) {
    FrogletValue result = fletllvm_run_hook(self, "hashCode", 4, NULL, status);
    int64_t code = result.kind == FROGLET_INTEGER ? froglet_as_i64(result) : 0;
    froglet_release(&result);
    return code;
}

FROGLET_SMALL static void fletllvm_mark_error_classes(FletLlvmModule *mod) {
    /* A class's toString, equals and hashCode become the C runtime's hooks, so that displaying an instance, ==
       and a map's keys run them as the virtual machine does. */
    for (int32_t i = 0; i < mod->class_count; i++) {
        FletLlvmClassDesc *c = &mod->classes[i];
        if (c->rt_def.to_string == NULL && fletllvm_method_function(mod, c, "toString", 1) >= 0)
            c->rt_def.to_string = fletllvm_hook_to_string;
        if (c->rt_def.equals == NULL && fletllvm_method_function(mod, c, "equals", 2) >= 0)
            c->rt_def.equals = fletllvm_hook_equals;
        if (c->rt_def.hash_code == NULL && fletllvm_method_function(mod, c, "hashCode", 1) >= 0)
            c->rt_def.hash_code = fletllvm_hook_hash_code;
    }
    for (int32_t i = 0; i < mod->class_count; i++) {
        FletLlvmClassDesc *c = &mod->classes[i];
        bool error = c->is_error;
        for (int32_t a = 0; !error && a < c->assignable_count; a++)
            error = fletllvm_names_error(c->assignable[a]);
        for (int32_t b = c->base_id, guard = 0; !error && b >= 0 && b < mod->class_count && guard < 64; guard++) {
            error = mod->classes[b].is_error;
            b = mod->classes[b].base_id;
        }
        if (!error)
            continue;
        c->is_error = true;
        for (int32_t f = 0; f < c->field_count; f++) {
            uint16_t offset = fletllvm_place(&c->rt_def, f).offset;
            if (c->fields[f].name != NULL && strcmp(c->fields[f].name, "code") == 0)
                c->rt_def.error_code = offset;
            else if (c->fields[f].name != NULL && strcmp(c->fields[f].name, "message") == 0)
                c->rt_def.error_message = offset;
        }
    }
}

/* Hands the program's Result enum to the C runtime, as the C backend does with froglet_futures_bind, so that
   sleep, Future.from and await complete futures with the Result the compiled code matches on. */
FROGLET_SMALL static void fletllvm_bind_results(FletLlvmModule *mod) {
    for (int32_t i = 0; i < mod->enum_count; i++) {
        FletLlvmEnumDesc *e = &mod->enums[i];
        if (!fletllvm_name_is(e->name, "Result") || e->variant_defs == NULL)
            continue;
        int32_t ok = -1, err = -1;
        for (int32_t v = 0; v < e->variant_count; v++) {
            if (e->variant_defs[v].name != NULL && strcmp(e->variant_defs[v].name, "Ok") == 0) ok = v;
            if (e->variant_defs[v].name != NULL && strcmp(e->variant_defs[v].name, "Err") == 0) err = v;
        }
        if (ok < 0 || err < 0)
            continue;
#ifdef FROGLET_RT_WORKERS
        /* The main module publishes these descriptors before spawning.
         * Each worker needs only its own Future binding. */
        if (mod->shared) {
            froglet_futures_bind(e->variant_defs, ok, err);
            return;
        }
#endif
        for (int32_t v = 0; v < e->variant_count; v++) {
            if (v != ok && v != err)
                continue;
            if (e->variant_defs[v].field_count == 0)
                e->variant_defs[v].field_count = 1;
            if (e->variant_defs[v].field_checks == NULL)
                e->variant_defs[v].field_checks = fletllvm_result_payload_check;
        }
        froglet_futures_bind(e->variant_defs, ok, err);
        fletllvm_result_defs = e->variant_defs;
        fletllvm_result_ok = ok;
        fletllvm_result_def_count = e->variant_count;
        return;
    }
}

void fletllvm_is_enum_variant(const FrogletValue *val, int32_t enum_id, int32_t variant_idx, FrogletValue *out) {
    const FletLlvmModule *mod = fletllvm_active_mod;
    bool ok = false;
    if (val->kind == FROGLET_ENUM && mod != NULL && enum_id < mod->enum_count && variant_idx < mod->enums[enum_id].variant_count) {
        const FrogletRecordDef *definition = froglet_definition_of(froglet_as_record(*val));
        const FrogletRecordDef *asked = &mod->enums[enum_id].variant_defs[variant_idx];
        ok = definition == asked;
        if (!ok && strcmp(definition->name, asked->name) == 0) {
            /* The virtual machine tells an enum by its name: two of one name are the same. */
            const FletLlvmEnumDesc *made = fletllvm_enum_of(mod, definition);
            ok = made != NULL && strcmp(made->name, mod->enums[enum_id].name) == 0;
        }
    }
    froglet_move(out, froglet_from_bool(ok));
}

void fletllvm_get_enum_payload(const FrogletValue *val, int32_t index, FrogletValue *out, FrogletStatus *status) {
    if (val->kind != FROGLET_ENUM) {
        froglet_fail(status, "FLET2005", "Expected enum value.");
        return;
    }
    FrogletRecord *r = froglet_as_record(*val);
    if (index < 0 || index >= froglet_definition_of(r)->field_count) {
        froglet_fail(status, "FLET2005", "Enum payload index out of range.");
        return;
    }
    froglet_assign(out, froglet_record_part(r, index));
}

void fletllvm_make_record(FletLlvmModule *mod, int32_t record_id,
    const FrogletValue *fields, int32_t field_count, FrogletValue *out, FrogletStatus *status) {
    if (record_id < 0 || record_id >= mod->record_count) {
        froglet_fail(status, "FLET2005", "Unknown record id.");
        return;
    }
    froglet_move(out, fletllvm_make_record_with_fields(&mod->records[record_id].rt_def, fields, field_count, status));
}

void fletllvm_copy_record(FletLlvmModule *mod, const FrogletValue *rec, FrogletValue *out, FrogletStatus *status) {
    (void)mod;
    if (rec->kind != FROGLET_RECORD) {
        froglet_fail(status, "FLET2005", "Expected record value.");
        return;
    }
    froglet_move(out, froglet_record_copy(*rec, status));
}

void fletllvm_get_record_field(FletLlvmModule *mod, const FrogletValue *rec, int32_t field_idx, int32_t record_id, FrogletValue *out, FrogletStatus *status) {
    (void)mod; (void)record_id;
    if (rec->kind != FROGLET_RECORD) {
        froglet_fail(status, "FLET2005", "Expected record value.");
        return;
    }
    FrogletRecord *r = froglet_as_record(*rec);
    if (field_idx < 0 || field_idx >= froglet_definition_of(r)->field_count) {
        froglet_fail(status, "FLET2005", "Unknown record field.");
        return;
    }
    froglet_assign(out, froglet_record_part(r, field_idx));
}

void fletllvm_update_record_field(FletLlvmModule *mod, const FrogletValue *rec, int32_t field_idx, int32_t record_id, const FrogletValue *val, FrogletValue *out, FrogletStatus *status) {
    (void)mod; (void)record_id;
    if (rec->kind != FROGLET_RECORD) {
        froglet_fail(status, "FLET2005", "Expected record value.");
        return;
    }
    FrogletRecord *r = froglet_as_record(*rec);
    if (field_idx < 0 || field_idx >= froglet_definition_of(r)->field_count) {
        froglet_fail(status, "FLET2005", "Unknown record field.");
        return;
    }
    FrogletValue copy = froglet_record_copy(*rec, status);
    if (froglet_failed(status))
        return;
    fletllvm_part_move(froglet_as_record(copy), field_idx, froglet_retain(*val));
    froglet_move(out, copy);
}

/* ── Lists, maps, collections, indexing, slicing, iteration ──────────────────────────────────────────────── */

/* FLET2503 with the type of the value that cannot do `what`, as the virtual machine words it. */
FROGLET_SMALL static void fletllvm_fail_kind(FrogletStatus *status, const FrogletValue *value, const char *what) {
    fletllvm_fail_saying(status, "FLET2503", "Type '%s' %s", fletllvm_runtime_type_name(fletllvm_active_mod, value), what);
}

#include "fletllvm-typed.h"
#include "fletllvm-collections-rt.h"

/* ── min, max and clamp ────────────────────────────────────────────────────────────────────────────────────── */

static inline double fletllvm_real(const FrogletValue *number) {
    return number->kind == FROGLET_INTEGER ? (double)froglet_as_i64(*number) : froglet_as_f64(*number);
}

/* The IEEE 754-2019 minimum or maximum: a NaN gives a NaN, and -0.0 is under 0.0. */
static inline double fletllvm_picked(double a, double b, bool maximum) {
    if (a != a) return a;
    if (a == b) return (signbit(a) != 0) != maximum ? a : b;
    if (b != b) return b;
    return (a < b) != maximum ? a : b;
}

/* What fletobj calls for llvm.minimum and llvm.maximum. */
double fletllvm_math_min(double a, double b) { return fletllvm_picked(a, b, false); }
double fletllvm_math_max(double a, double b) { return fletllvm_picked(a, b, true); }

/* A slice of null. */
FROGLET_SMALL void fletllvm_fail_slice(FrogletStatus *status) {
    fletllvm_fail_kind(status, &fletllvm_no_value, "does not support slicing.");
}

FROGLET_SMALL void fletllvm_fail_slice_bound(FrogletStatus *status) {
    froglet_fail(status, FROGLET_LIST_INDEX, "List slice bounds must be Int values.");
}

FROGLET_SMALL void fletllvm_fail_clamp(FrogletStatus *status, int64_t low, int64_t high) {
    fletllvm_fail_saying(status, "FLET3002", "clamp requires minimum <= maximum, neither of them NaN, but received %lld and %lld.", (long long)low, (long long)high);
}

FROGLET_SMALL void fletllvm_fail_clamp_real(FrogletStatus *status, double low, double high) {
    char least[32], most[32];
    least[froglet_format_f64(low, least)] = 0;
    most[froglet_format_f64(high, most)] = 0;
    fletllvm_fail_saying(status, "FLET3002", "clamp requires minimum <= maximum, neither of them NaN, but received %s and %s.", least, most);
}

/* min(a, b) and max(a, b): two Ints stay an Int, else both are Floats. min(collection) and max(collection): that rule from
 * the first element to the last, in the order of iteration. */
static void fletllvm_extreme(const FrogletValue *args, int32_t argc, bool maximum, FrogletValue *out, FrogletStatus *status) {
    const char *name = maximum ? "max" : "min";
    FrogletValue first = args[0], version = froglet_null();
    int64_t count = 2;
    if (argc == 1) {
        if (first.kind != FROGLET_LIST && first.kind != FROGLET_SET && first.kind != FROGLET_DEQUE) {
            fletllvm_fail_saying(status, "FLET3002", "%s with one argument expects a List, Set or Deque of numbers, but received '%s'.", name,
                fletllvm_runtime_type_name(fletllvm_active_mod, &first));
            return;
        }
        fletllvm_iter_version(&first, &version, status);
        count = fletllvm_iterated(&first, &version, status);
        if (count == 0)
            fletllvm_fail_saying(status, "FLET2507", "%s() requires a non-empty collection.", name);
        if (count <= 0)
            return;
    } else if (!fletllvm_is_number(&args[0]) || !fletllvm_is_number(&args[1])) {
        fletllvm_fail_saying(status, "FLET3002", "%s expects two numbers or one List, Set or Deque of numbers, but received '%s' and '%s'.", name,
            fletllvm_runtime_type_name(fletllvm_active_mod, &args[0]), fletllvm_runtime_type_name(fletllvm_active_mod, &args[1]));
        return;
    }
    bool whole = true;
    int64_t best = 0;
    double real = 0;
    for (int64_t i = 0; i < count; i++) {
        FrogletValue at = froglet_from_i64(i), item = froglet_null();
        if (argc == 2)
            item = args[i];
        else
            fletllvm_iter_item(&first, &at, &version, &item, status);
        if (froglet_failed(status))
            return;
        if (!fletllvm_is_number(&item)) {
            fletllvm_fail_saying(status, "FLET3002", "%s expects a collection of numbers, but it holds a '%s'.", name, fletllvm_runtime_type_name(fletllvm_active_mod, &item));
            froglet_release(&item);
            return;
        }
        if (whole && item.kind == FROGLET_INTEGER) {
            int64_t number = froglet_as_i64(item);
            if (i == 0 || (maximum ? number > best : number < best)) best = number;
            continue;
        }
        double number = fletllvm_real(&item);
        real = i == 0 ? number : fletllvm_picked(whole ? (double)best : real, number, maximum);
        whole = false;
    }
    froglet_move(out, whole ? froglet_from_i64(best) : froglet_from_f64(real));
}

static bool fletllvm_list_append_val(FrogletList *list, FrogletValue item, FrogletStatus *status) {
    if (list->count >= list->capacity) {
        if (!froglet_list_grow(list, status))
            return false;
    }
    if (fletllvm_in_row(list)) {
        if (!fletllvm_row_write(list, list->count, item, status))
            return false;
        list->count++;
    } else {
        froglet_list_put(list, list->count++, froglet_retain(item));
    }
    list->version++;
    return true;
}

/* Takes elements [from, from + count) out of a list, which close up; their counts are the caller's to give back. */
static void fletllvm_list_close(FrogletList *list, int64_t from, int64_t count) {
    size_t size = list->definition->element_size;
    char *items = (char *)list->items;
    memmove(items + (size_t)from * size, items + (size_t)(from + count) * size, (size_t)(list->count - from - count) * size);
    list->count -= count;
    list->version++;
}

/* Takes element `index` out of a list and gives back what it holds. */
static void fletllvm_list_drop(FrogletList *list, int64_t index) {
    FrogletValue element = fletllvm_in_row(list) ? froglet_null() : froglet_list_lent(list, index);
    fletllvm_list_close(list, index, 1);
    froglet_release(&element);
}

/* Cuts a list to `length`, then lets go what was past it. The list is whole before that, as wherever a collection gives up a
 * value: an object of another language can call the program when it goes, and the program add to that very list. */
static void fletllvm_list_cut(FrogletList *list, int64_t length, FrogletStatus *status) {
    const FrogletListDef *definition = list->definition;
    int64_t gone = list->count - length, capacity = list->capacity;
    /* All of it: its block is put aside meanwhile, and not copied. */
    bool block = length == 0 && list->items != (void *)(list + 1);
    char *tail = NULL;
    if (block) {
        tail = (char *)list->items;
        list->items = (void *)(list + 1);
        list->capacity = list->inline_capacity;
    } else if (!fletllvm_in_row(list)) {
        tail = (char *)froglet_mem_alloc((size_t)gone * definition->element_size);
        if (tail == NULL) {
            froglet_fail(status, FROGLET_OUT_OF_MEMORY, "Out of memory.");
            return;
        }
        memcpy(tail, (char *)list->items + (size_t)length * definition->element_size, (size_t)gone * definition->element_size);
    }
    list->count = length;
    list->version++;
    for (int64_t i = 0; !fletllvm_in_row(list) && i < gone; i++) {
        FrogletValue element = froglet_element_lent(definition, tail + (size_t)i * definition->element_size);
        froglet_release(&element);
    }
    if (block && list->count == 0 && list->items == (void *)(list + 1)) {
        list->items = tail;
        list->capacity = capacity;
    } else {
        froglet_mem_free(tail);
    }
}

/* The first element equal to `value`, or -1. */
static int64_t fletllvm_list_find(const FrogletList *list, FrogletValue value, FrogletStatus *status) {
    for (int64_t i = 0; i < list->count && !froglet_failed(status); i++) {
        FrogletValue element = fletllvm_element(list, i, status);
        bool equal = fletllvm_equal(element, value, status);
        froglet_release(&element);
        if (equal && !froglet_failed(status))
            return i;
    }
    return -1;
}

static void fletllvm_make_list(const FrogletListDef *definition, const FrogletValue *items, int32_t count, FrogletValue *out, FrogletStatus *status) {
    FrogletValue v = froglet_list_new(definition, count > 0 ? count : 0, status);
    if (froglet_failed(status))
        return;
    FrogletList *list = froglet_as_list(v);
    FrogletValue *dst = (FrogletValue *)list->items;
    for (int32_t i = 0; i < count; i++)
        dst[i] = froglet_retain(items[i]);
    list->count = count;
    froglet_move(out, v);
}

void fletllvm_create_list(const FrogletValue *items, int32_t count, FrogletValue *out, FrogletStatus *status) {
    fletllvm_make_list(&fletllvm_any_list_def, items, count, out, status);
}

void fletllvm_create_plain_list(const FrogletValue *items, int32_t count, FrogletValue *out, FrogletStatus *status) {
    fletllvm_make_list(&fletllvm_plain_list_def, items, count, out, status);
}

static void fletllvm_make_map(const FrogletMapDef *definition, const FrogletValue *pairs, int32_t pair_count, FrogletValue *out, FrogletStatus *status) {
    FrogletValue v = fletllvm_new_map(definition, status);
    if (froglet_failed(status))
        return;
    FrogletMap *map = froglet_as_map(v);
    for (int32_t i = 0; i < pair_count; i++) {
        FrogletValue key = pairs[i * 2];
        FrogletValue val = pairs[i * 2 + 1];
        int64_t slot = fletllvm_map_store(map, key, status);
        if (froglet_failed(status) || !fletllvm_map_write(map, slot, val, status)) {
            froglet_release(&v);
            return;
        }
    }
    froglet_move(out, v);
}

void fletllvm_create_map(const FrogletValue *pairs, int32_t pair_count, FrogletValue *out, FrogletStatus *status) {
    fletllvm_make_map(&fletllvm_tables[0], pairs, pair_count, out, status);
}

/* The same held as the form says. */
void fletllvm_create_typed_map(int32_t form, const FrogletValue *pairs, int32_t pair_count, FrogletValue *out, FrogletStatus *status) {
    fletllvm_make_map(&fletllvm_tables[form], pairs, pair_count, out, status);
}

void fletllvm_create_plain_map(const FrogletValue *pairs, int32_t pair_count, FrogletValue *out, FrogletStatus *status) {
    fletllvm_make_map(&fletllvm_plain_map_def, pairs, pair_count, out, status);
}

/* `s.repeat(count)` (and `s * count`, lowered to it by the compiler): `count` copies of `s` end to end. FLET3002 for
   a negative count or a result past the longest string, as the virtual machine's StandardFletModule.repeatString. */
static FrogletValue fletllvm_text_repeat(FrogletValue receiver, int64_t count, FrogletStatus *status) {
    const FrogletString *s = froglet_as_text(receiver);
    if (count < 0) {
        froglet_fail(status, FROGLET_NATIVE_ARGUMENT, "repeat expects a count of zero or more.");
        return froglet_null();
    }
    if (count == 0 || s->length == 0)
        return froglet_text_empty();
    if (count == 1)
        return froglet_text_share(receiver, NULL, status);
    if (count > FROGLET_TEXT_MAX_LENGTH / s->length) {
        froglet_fail(status, FROGLET_NATIVE_ARGUMENT, "repeat would make a String longer than the longest String.");
        return froglet_null();
    }
    FrogletString *text = froglet_text_allocate(s->length * count, s->wide, status);
    if (text == NULL)
        return froglet_null();
    for (int64_t index = 0; index < count; index++)
        froglet_text_copy(text, index * s->length, s, 0, s->length);
    text->length = s->length * count;
    return froglet_from_text(text);
}

/* `s.padStart(width, fill)` and `s.padEnd(width, fill)`, as JavaScript's: `fill` (a space when NULL) repeated and cut
   so the result is `width` code units long; `s` itself when it is that long already or `fill` is empty. */
static FrogletValue fletllvm_text_pad(FrogletValue receiver, int64_t width, const FrogletString *fill, bool at_start,
        FrogletStatus *status) {
    const FrogletString *s = froglet_as_text(receiver);
    int64_t fill_length = fill == NULL ? 1 : fill->length;
    if (width <= s->length || fill_length == 0)
        return froglet_text_share(receiver, NULL, status);
    if (width > FROGLET_TEXT_MAX_LENGTH) {
        froglet_fail(status, FROGLET_NATIVE_ARGUMENT, at_start ? "padStart would make a String longer than the longest String."
            : "padEnd would make a String longer than the longest String.");
        return froglet_null();
    }
    int64_t need = width - s->length;
    FrogletString *text = froglet_text_allocate(width, s->wide | (fill != NULL && fill->wide), status);
    if (text == NULL)
        return froglet_null();
    int64_t pad_at = at_start ? 0 : s->length;
    if (!text->wide && fill_length == 1) {
        /* One unit everywhere, sixteen at a time, what the units have room for being a multiple of it; `s` goes over it. */
        unsigned char units[16];
        memset(units, fill == NULL ? ' ' : froglet_text_bytes(fill)[0], sizeof units);
        for (int64_t at = 0; at < width; at += 16)
            memcpy(froglet_text_bytes(text) + at, units, sizeof units);
        need = 0;
    }
    for (int64_t done = 0; done < need; done += fill_length) {
        int64_t piece = need - done < fill_length ? need - done : fill_length;
        if (fill != NULL) {
            froglet_text_copy(text, pad_at + done, fill, 0, piece);
        } else if (text->wide) {
            froglet_text_wide_units(text)[pad_at + done] = ' ';
        } else {
            froglet_text_bytes(text)[pad_at + done] = ' ';
        }
    }
    froglet_text_copy(text, at_start ? width - s->length : 0, s, 0, s->length);
    text->length = width;
    /* The units above 0xFF of the fill may be among those cut. */
    froglet_text_canonicalise(text);
    return froglet_from_text(text);
}

/* These for a String and Ints the generated code has at hand (`fill` is 0 for a space); toFixed of a number. */
int64_t fletllvm_text_padded(uint64_t text, int64_t width, uint64_t fill, int32_t at_start, FrogletStatus *status) {
    return (int64_t)fletllvm_text_pad(froglet_from_text(fletllvm_text_cell(text)), width, fletllvm_text_cell(fill), at_start != 0, status).payload.bits;
}

int64_t fletllvm_text_repeated(uint64_t text, int64_t count, FrogletStatus *status) {
    return (int64_t)fletllvm_text_repeat(froglet_from_text(fletllvm_text_cell(text)), count, status).payload.bits;
}

int64_t fletllvm_text_fixed(double value, int64_t digits, FrogletStatus *status) {
    return (int64_t)froglet_text_to_fixed(value, digits, status).payload.bits;
}

/* What an index of a collection gives, `container`'s kind being known where this is written: in fletllvm_get_index the kinds every
 * program may have, in each family's own function its kind (FLETLLVM_FAMILY). So are fletllvm_set_index_known and the others below
 * whose names end alike. */
static inline __attribute__((always_inline)) void fletllvm_index_known(const FrogletValue *container, const FrogletValue *index,
    FrogletValue *out, FrogletStatus *status) {
    if (container->kind == FROGLET_PERSISTENT_LIST) {
        fletllvm_vector_method(container, "get", index, 1, out, status);
        return;
    }
    if (container->kind == FROGLET_LIST) {
        if (index->kind != FROGLET_INTEGER) {
            froglet_fail(status, FROGLET_LIST_INDEX, "List index must be an Int within bounds.");
            return;
        }
        FrogletList *list = froglet_as_list(*container);
        int64_t i = froglet_as_i64(*index);
        /* A negative index counts from the end, as on the virtual machine: xs[-1] is the last element. */
        if (i < 0)
            i += list->count;
        if (i < 0 || i >= list->count) {
            froglet_fail(status, FROGLET_LIST_INDEX, "List index must be an Int within bounds.");
            return;
        }
        froglet_move(out, fletllvm_element(list, i, status));
        return;
    }
    if (container->kind == FROGLET_DEQUE) {
        const FrogletDeque *deque = froglet_as_deque(*container);
        int64_t i = fletllvm_index_within(*index, deque->count);
        if (i < 0)
            froglet_fail(status, FROGLET_LIST_INDEX, "Deque index must be an Int within bounds.");
        else
            froglet_move(out, froglet_element_owned(deque->definition, froglet_deque_at(deque, deque->definition, i), status));
        return;
    }
    if (container->kind == FROGLET_SORTED_MAP) {
        char key[sizeof(FrogletValue)];
        FrogletSortedTree *tree = froglet_as_sorted(*container);
        const char *at = fletllvm_sorted_key(container, index, false, key, status)
            ? froglet_sorted_lookup(tree, tree->definition, key) : NULL;
        if (at == NULL) {
            fletllvm_fail_missing_key(status, "SortedMap", index);
            return;
        }
        froglet_move(out, fletllvm_part(tree->definition->value_kind, at));
        return;
    }
    if (container->kind == FROGLET_MAP) {
        FrogletMap *map = froglet_as_map(*container);
        int64_t slot = fletllvm_map_find(map, *index, status);
        if (slot < 0)
            fletllvm_fail_missing_key(status, "Map", index);
        else
            froglet_move(out, fletllvm_map_value(map, slot));
        return;
    }
    if (container->kind == FROGLET_STRING) {
        if (index->kind != FROGLET_INTEGER) {
            froglet_fail(status, FROGLET_LIST_INDEX, "String index must be an Int.");
            return;
        }
        const FrogletString *s = froglet_as_text(*container);
        int64_t i = froglet_as_i64(*index);
        if (i < 0 || i >= s->length) {
            froglet_fail(status, FROGLET_LIST_INDEX, "String index out of bounds.");
            return;
        }
        froglet_move(out, fletllvm_text_range(s, i, 1, status));
        return;
    }
    if (container->kind == FROGLET_PERSISTENT_MAP) {
        const FrogletPersistentMap *map = froglet_as_champ(*container);
        const char *at = fletllvm_persistent_find(map, index, status);
        if (at != NULL)
            froglet_move(out, fletllvm_part(map->definition->value_kind, at));
        else
            fletllvm_fail_missing_key(status, "PersistentMap", index);
        return;
    }
    if (container->kind == FROGLET_SLOT_MAP) {
        const FrogletSlotMap *slots = froglet_as_slots(*container);
        const char *at = index->kind == FROGLET_INTEGER ? froglet_slots_find(slots, slots->definition, froglet_as_i64(*index)) : NULL;
        if (at != NULL)
            froglet_move(out, froglet_element_owned(slots->definition, at, status));
        else
            fletllvm_fail_stale(status, index);
        return;
    }
    if (!flet_dynamic_item(container, index, NULL, out, status))
        fletllvm_fail_kind(status, container, "does not support indexing.");
}

void fletllvm_get_index(const FrogletValue *container, const FrogletValue *index, FrogletValue *out, FrogletStatus *status) {
    if (FROGLET_IS_FAMILY_KIND(container->kind))
        fletllvm_family_of(container->kind)->index(container, index, out, status);
    else
        fletllvm_index_known(container, index, out, status);
}

static inline __attribute__((always_inline)) void fletllvm_set_index_known(const FrogletValue *container, const FrogletValue *index,
    const FrogletValue *val, FrogletStatus *status) {
    if (container->kind == FROGLET_LIST) {
        if (index->kind != FROGLET_INTEGER) {
            froglet_fail(status, FROGLET_LIST_INDEX, "List index must be an Int within bounds.");
            return;
        }
        FrogletList *list = froglet_as_list(*container);
        int64_t i = froglet_as_i64(*index);
        if (i < 0)
            i += list->count;
        if (i < 0 || i >= list->count) {
            froglet_fail(status, FROGLET_LIST_INDEX, "List index must be an Int within bounds.");
            return;
        }
        if (fletllvm_in_row(list))
            fletllvm_row_write(list, i, *val, status);
        else
            froglet_list_store_reference(list, i, *val);
        list->version++;
        return;
    }
    if (container->kind == FROGLET_SORTED_MAP) {
        FrogletValue pair[2] = { *index, *val };
        FrogletValue stored = froglet_null();
        (void)fletllvm_sorted_method(container, "set", pair, 2, &stored, status);
        froglet_release(&stored);
        return;
    }
    if (container->kind == FROGLET_MAP) {
        fletllvm_map_set(froglet_as_map(*container), *index, *val, status);
        return;
    }
    if (container->kind == FROGLET_DEQUE) {
        FrogletDeque *deque = froglet_as_deque(*container);
        int64_t i = fletllvm_index_within(*index, deque->count);
        char held[sizeof(FrogletValue)];
        if (i < 0) {
            froglet_fail(status, FROGLET_LIST_INDEX, "Deque index must be an Int within bounds.");
        } else if (fletllvm_element_write(deque->definition, held, *val, status)) {
            froglet_version_touch(&deque->version);
            froglet_element_replace(deque->definition, froglet_deque_at(deque, deque->definition, i), held);
        }
        return;
    }
    if (container->kind == FROGLET_SLOT_MAP) {
        if (!fletllvm_slots_write(froglet_as_slots(*container), *index, *val, status))
            fletllvm_fail_stale(status, index);
        return;
    }
    if (!flet_dynamic_item(container, index, val, NULL, status))
        fletllvm_fail_kind(status, container, "does not support indexed assignment.");
}

void fletllvm_set_index(const FrogletValue *container, const FrogletValue *index, const FrogletValue *val, FrogletStatus *status) {
    if (FROGLET_IS_FAMILY_KIND(container->kind))
        fletllvm_family_of(container->kind)->set_index(container, index, val, status);
    else
        fletllvm_set_index_known(container, index, val, status);
}

/* What the emitted code does itself on a List, for when it cannot: an index from the end, no room, an error. fletobj.c
 * knows by these names what they change (known): no code of the program runs. */
/* Of what is a List or null. */
void fletllvm_list_get(const FrogletValue *container, const FrogletValue *index, FrogletValue *out, FrogletStatus *status) {
    if (container->kind != FROGLET_LIST) {
        fletllvm_fail_kind(status, container, "does not support indexing.");
        return;
    }
    fletllvm_index_known(container, index, out, status);
}

void fletllvm_list_set(const FrogletValue *container, const FrogletValue *index, const FrogletValue *val, FrogletStatus *status) {
    if (container->kind != FROGLET_LIST) {
        fletllvm_fail_kind(status, container, "does not support indexed assignment.");
        return;
    }
    fletllvm_set_index_known(container, index, val, status);
}

void fletllvm_slice_list(const FrogletValue *container, const FrogletValue *start, const FrogletValue *end, const FrogletValue *step_val, FrogletValue *out, FrogletStatus *status) {
    if (container->kind != FROGLET_LIST) {
        if (!flet_dynamic_slice(container, start, end, step_val, out, status))
            fletllvm_fail_kind(status, container, "does not support slicing.");
        return;
    }
    FrogletList *src = froglet_as_list(*container);
    bool has_start, has_end, has_step;
    int64_t from, to, step, s, taken;
    /* Check every dynamic bound before the step, as in the VM. Round the
     * distance down before adding one; even INT64_MIN is a legal step. */
    if (!froglet_slice_part(*start, &has_start, &from, status) ||
            !froglet_slice_part(*end, &has_end, &to, status) ||
            !froglet_slice_part(*step_val, &has_step, &step, status) ||
            !froglet_slice_bounds(src->count, has_start, from, has_end, to, has_step, step, &s, &taken, status))
        return;
    if (!has_step)
        step = 1;
    /* A foreign tuple or bytes becomes a list of values. An inline record
     * can have exactly the size of a value without holding any references. */
    const FrogletListDef *def = src->definition;
    if (def->holds_references == 1 && def->element_size == sizeof(FrogletValue) && def != &fletllvm_plain_list_def)
        def = &fletllvm_any_list_def;
    FrogletValue v = froglet_list_new(def, taken, status);
    if (froglet_failed(status))
        return;
    FrogletList *dst = froglet_as_list(v);
    size_t size = src->definition->element_size;
    if (step == 1 && taken > 0) {
        memcpy(dst->items, (const char *)src->items + (size_t)s * size, (size_t)taken * size);
    } else {
        for (int64_t i = 0; i < taken; i++)
            memcpy((char *)dst->items + (size_t)i * size, (const char *)src->items + (size_t)(s + i * step) * size, size);
    }
    dst->count = taken;
    if (!fletllvm_in_row(dst))
        for (int64_t i = 0; i < taken; i++)
            froglet_retain(froglet_list_lent(dst, i));
    froglet_move(out, v);
}

void fletllvm_list_item(const FrogletValue *container, const FrogletValue *index, const FrogletValue *version, FrogletValue *out, FrogletStatus *status) {
    if (container->kind != FROGLET_LIST)
        fletllvm_fail_kind(status, container, "is not iterable.");
    else if (froglet_as_list(*container)->version != froglet_as_i64(*version))
        froglet_fail(status, "FLET2504", "A collection cannot be modified while it is being iterated.");
    else
        fletllvm_list_get(container, index, out, status);
}

/* Where the emitted code finds no element: these always fail, as reading or writing it does. */

/* `list` (or null) has no element `index`, wanted to be written when `writes`. */
FROGLET_SMALL void fletllvm_fail_element(uint64_t list, uint64_t tag, int64_t index, int32_t writes, FrogletStatus *status) {
    FrogletValue container = fletllvm_value_of_words(list, tag), at = froglet_from_i64(index), none = froglet_null();
    if (writes)
        fletllvm_list_set(&container, &at, &none, status);
    else
        fletllvm_list_get(&container, &at, &none, status);
}

/* The same of a loop that began when `list` was at `version`. */
FROGLET_SMALL void fletllvm_fail_item(uint64_t list, uint64_t tag, int64_t index, int64_t version, FrogletStatus *status) {
    FrogletValue container = fletllvm_value_of_words(list, tag), at = froglet_from_i64(index), then = froglet_from_i64(version), none = froglet_null();
    fletllvm_list_item(&container, &at, &then, &none, status);
}

/* A collection other than a List and a Map has nothing at `key`. */
FROGLET_SMALL void fletllvm_fail_place(uint64_t collection, uint64_t tag, uint64_t key, uint64_t key_tag, FrogletStatus *status) {
    FrogletValue container = fletllvm_value_of_words(collection, tag), at = fletllvm_value_of_words(key, key_tag), none = froglet_null();
    fletllvm_get_index(&container, &at, &none, status);
}

/* A Map has no such key; of a key that is a String, an Int or a Bool (plain), without what displays any value. */
FROGLET_SMALL void fletllvm_fail_key(uint64_t key, uint64_t tag, FrogletStatus *status) {
    FrogletValue missing = fletllvm_value_of_words(key, tag);
    fletllvm_fail_missing_key(status, "Map", &missing);
}

FROGLET_SMALL void fletllvm_fail_key_plain(uint64_t key, uint64_t tag, FrogletStatus *status) {
    const uint8_t kind = (uint8_t)tag;
    FrogletStatus showing = FROGLET_OK;
    FrogletValue text = kind == FROGLET_STRING ? froglet_text_display(fletllvm_value_of_words(key, tag), &showing)
        : kind == FROGLET_INTEGER ? froglet_text_from_i64((int64_t)key, NULL, &showing) : froglet_text_from_bool(key != 0);
    fletllvm_fail_missing_text(status, "Map", text);
    froglet_release(&text);
}

void fletllvm_check_range_step(const FrogletValue *step, FrogletStatus *status) {
    if (step->kind != FROGLET_INTEGER || froglet_as_i64(*step) == 0)
        froglet_fail(status, "FLET2505", "A range step cannot be zero.");
}

/* ── Natives, properties, native methods, futures ────────────────────────────────────────────────────────── */

#ifdef FROGLET_TRACK_ALLOCATIONS
/*
 * A counted build (-DFROGLET_TRACK_ALLOCATIONS) run with FROGLET_LEAK_SINCE=<n>: std.memory.collect() number n takes a
 * mark (froglet_leak_mark), and every later one reports on stderr, by type, the cells born since that mark and still
 * alive after the collection (froglet_leak_check). A long-running program that collects after each unit of work, as
 * frog lsp does after each check, shows its leak as the types whose counts grow from one report to the next: what a
 * unit of work leaves behind and the next one replaces stays constant.
 */
static int64_t fletllvm_leak_collects = 0;
static uint64_t fletllvm_leak_mark_at = 0;

static void fletllvm_leak_line(void *context, const char *text) {
    fprintf(stderr, "froglet-rt: leak since collect %lld: %s\n", (long long)*(const int64_t *)context, text);
}

static void fletllvm_leak_report_on_collect(void) {
    const char *setting = getenv("FROGLET_LEAK_SINCE");
    if (setting == NULL)
        return;
    int64_t since = (int64_t)strtoll(setting, NULL, 10);
    fletllvm_leak_collects++;
    if (fletllvm_leak_collects == since) {
        fletllvm_leak_mark_at = froglet_leak_mark();
        return;
    }
    if (since <= 0 || fletllvm_leak_collects < since)
        return;
    uint64_t alive = froglet_leak_check(fletllvm_leak_mark_at, fletllvm_leak_line, &since);
    fprintf(stderr, "froglet-rt: collect %lld: %llu cells born since collect %lld are alive\n",
        (long long)fletllvm_leak_collects, (unsigned long long)alive, (long long)since);
    fflush(stderr);
}
#endif

#ifdef FROGLET_RT_WORKERS
static bool fletllvm_is_affinity(const FletLlvmModule *mod, FrogletValue value);
#endif

/* The virtual machine's check (FletStandardFunctions.FloatToIntFailure): NaN, an infinity or a value outside Int64 is
 * FLET2009, the message naming the value as the VM formats it. */
int64_t fletllvm_int_of_real(double d, FrogletStatus *status) {
    if (d >= -9223372036854775808.0 && d < 9223372036854775808.0)
        return (int64_t)d;
    char message[160];
    char shown[32];
    int length = froglet_format_f64(d, shown);
    shown[length] = '\0';
    if (isnan(d) || isinf(d))
        snprintf(message, sizeof message, "Cannot convert %s to Int.", shown);
    else
        snprintf(message, sizeof message, "Cannot convert %s to Int: it is outside the Int range "
            "-9223372036854775808..9223372036854775807.", shown);
    fletllvm_fail_with(status, "FLET2009", fletllvm_copied(message));
    return 0;
}

#ifdef FLETLLVM_PAGE
#include "fletllvm-dom.h"
#define FLETLLVM_IS_PAGE 1
#else
#define FLETLLVM_IS_PAGE 0
#endif
#include "fletllvm-fory.h"
#include "fletllvm-http.h"

FROGLET_SMALL static void fletllvm_no_native(const char *name, FrogletStatus *status) {
    if (strncmp(name, "std.dom.", 8) == 0) {
        froglet_fail(status, "FLET3301", "std.dom needs a page: build the logic with frog build --lib (a page host) or frog build --target web.");
        return;
    }
    /* (The compiler said so when it built the program: Cli/NativeNames.flet.) */
    size_t room = strlen(name) + 64;
    char *message = (char *)malloc(room);
    if (message != NULL) {
        size_t length = (size_t)snprintf(message, room, "A native program has no ");
        for (const char *from = name; *from != '\0'; from++)
            if (*from != '$')
                message[length++] = *from;
        memcpy(message + length, ".", 2);
    }
    fletllvm_fail_with(status, "FLET3001", message);
}

/* A call of the native function `name`, whose number is `id`. It is written once in each native's own function below, where
 * both are known and only what that native does is left: a program holds the natives it names and no other. Every test but the
 * number's comes after one of it: LLVM drops what a number rules out before it copies the rest, eighty times. */
static inline __attribute__((always_inline)) void fletllvm_native(FletLlvmModule *mod, int32_t native_idx, const char *name, uint8_t id,
    const FrogletValue *args, int32_t argc, FrogletValue *out, FrogletStatus *status) {
#ifdef FLETLLVM_PAGE
    if (fletllvm_page_call(mod, native_idx, id, args, argc, out, status))
        return;
#else
    (void)native_idx;
#endif
    if (id >= FLETLLVM_N_std_json_decode && id <= FLETLLVM_N_std_json_Json_isObject && fletllvm_json_call(id, false, args, argc, out, status))
        return;
    if (id >= FLETLLVM_N_std_fory_decode && id <= FLETLLVM_N_std_codec_toBytes) {
        fletllvm_fory_call(mod, id, args, argc, out, status);
        return;
    }
#if !defined(__wasm__)
    if (id == FLETLLVM_N_std_http_HttpServer || id == FLETLLVM_N_std_http_escapeHtml) {
        fletllvm_http_call(id, args, argc, out, status);
        return;
    }
#endif
    if (id == FLETLLVM_N_std_print) {
        for (int32_t i = 0; i < argc; i++) {
            if (i > 0) froglet_print_space();
            if (args[i].kind == FROGLET_STRING) {
                /* Whole, however long, as `str` and an interpolation keep it. */
                froglet_print_whole_text(args[i]);
                continue;
            }
            FrogletValue disp = froglet_text_display_value(args[i], status);
            if (froglet_failed(status)) {
                /* A toString that failed: what comes before is written, and nothing after. */
                froglet_release(&disp);
                fflush(stdout);
                return;
            }
            froglet_print_whole_text(disp);
            froglet_release(&disp);
        }
        froglet_print_end();
        fflush(stdout);
        froglet_move(out, froglet_null());
        return;
    }
    if ((id == FLETLLVM_N_std_String || id == FLETLLVM_N_std_str) && argc == 1) {
        FrogletValue disp = args[0].kind == FROGLET_STRING
            ? froglet_retain(args[0])
            : froglet_text_display_value(args[0], status);
        froglet_move(out, disp);
        return;
    }
    if (id == FLETLLVM_N_std_len && argc == 1) {
        if (args[0].kind == FROGLET_STRING) froglet_move(out, froglet_from_i64(froglet_as_text(args[0])->length));
        else if (args[0].kind == FROGLET_LIST) froglet_move(out, froglet_from_i64(froglet_as_list(args[0])->count));
        else if (args[0].kind == FROGLET_MAP || args[0].kind == FROGLET_SET) froglet_move(out, froglet_from_i64(froglet_as_map(args[0])->count));
        else if (args[0].kind == FROGLET_DEQUE || args[0].kind == FROGLET_PRIORITY_QUEUE) froglet_move(out, froglet_from_i64(froglet_collection_count(args[0])));
        else fletllvm_fail_saying(status, "FLET3002", "len expects a String or a collection, but received '%s'.", fletllvm_runtime_type_name(mod, &args[0]));
        return;
    }
    if (id == FLETLLVM_N_std_abs && argc == 1) {
        if (args[0].kind == FROGLET_INTEGER) {
            int64_t iv = froglet_as_i64(args[0]);
            froglet_move(out, froglet_from_i64(iv < 0 ? -iv : iv));
        } else {
            froglet_move(out, froglet_from_f64(fabs(froglet_as_f64(args[0]))));
        }
        return;
    }
    if ((id == FLETLLVM_N_std_min || id == FLETLLVM_N_std_max) && (argc == 1 || argc == 2)) {
        fletllvm_extreme(args, argc, id == FLETLLVM_N_std_max, out, status);
        return;
    }
    if (id == FLETLLVM_N_std_fromCharCode && argc == 1) {
        int64_t cp = froglet_as_i64(args[0]);
        uint8_t utf8[4];
        size_t n = 0;
        if (cp < 0x80) { utf8[0] = (uint8_t)cp; n = 1; }
        else if (cp < 0x800) { utf8[0] = (uint8_t)(0xC0 | (cp >> 6)); utf8[1] = (uint8_t)(0x80 | (cp & 0x3F)); n = 2; }
        else if (cp < 0x10000) { utf8[0] = (uint8_t)(0xE0 | (cp >> 12)); utf8[1] = (uint8_t)(0x80 | ((cp >> 6) & 0x3F)); utf8[2] = (uint8_t)(0x80 | (cp & 0x3F)); n = 3; }
        else { utf8[0] = (uint8_t)(0xF0 | (cp >> 18)); utf8[1] = (uint8_t)(0x80 | ((cp >> 12) & 0x3F)); utf8[2] = (uint8_t)(0x80 | ((cp >> 6) & 0x3F)); utf8[3] = (uint8_t)(0x80 | (cp & 0x3F)); n = 4; }
        froglet_move(out, froglet_text_from_utf8(utf8, n, status));
        return;
    }
    if (id == FLETLLVM_N_std_Int && argc == 1) {
        if (args[0].kind == FROGLET_INTEGER) froglet_move(out, args[0]);
        else if (args[0].kind == FROGLET_FLOAT) {
            int64_t whole = fletllvm_int_of_real(froglet_as_f64(args[0]), status);
            if (!froglet_failed(status))
                froglet_move(out, froglet_from_i64(whole));
        }
        else if (args[0].kind == FROGLET_BOOL) froglet_move(out, froglet_from_i64(froglet_as_bool(args[0]) ? 1 : 0));
        else if (args[0].kind == FROGLET_STRING) {
            char *s = froglet_text_to_cstr(froglet_as_text(args[0]));
            char *end = NULL;
            int64_t v = s ? strtoll(s, &end, 10) : 0;
            bool ok = s != NULL && end != s && *end == '\0';
            free(s);
            if (!ok) { froglet_fail(status, "FLET3002", "Cannot parse Int."); return; }
            froglet_move(out, froglet_from_i64(v));
        } else froglet_fail(status, "FLET3002", "Cannot convert value to Int.");
        return;
    }
    if (id == FLETLLVM_N_std_Float && argc == 1) {
        if (args[0].kind == FROGLET_FLOAT) froglet_move(out, args[0]);
        else if (args[0].kind == FROGLET_INTEGER) froglet_move(out, froglet_from_f64((double)froglet_as_i64(args[0])));
        else if (args[0].kind == FROGLET_STRING) {
            char *s = froglet_text_to_cstr(froglet_as_text(args[0]));
            char *end = NULL;
            double v = s ? strtod(s, &end) : 0.0;
            bool ok = s != NULL && end != s && *end == '\0';
            free(s);
            if (!ok) { froglet_fail(status, "FLET3002", "Cannot parse Float."); return; }
            froglet_move(out, froglet_from_f64(v));
        } else froglet_fail(status, "FLET3002", "Cannot convert value to Float.");
        return;
    }
    if (id == FLETLLVM_N_std_Bool && argc == 1) {
        froglet_move(out, froglet_from_bool(fletllvm_is_truthy(&args[0])));
        return;
    }
    if (id == FLETLLVM_N_std_assert && argc >= 1) {
        if (!fletllvm_is_truthy(&args[0])) {
            char *said = argc >= 2 && args[1].kind == FROGLET_STRING ? froglet_text_to_cstr(froglet_as_text(args[1])) : NULL;
            if (said != NULL)
                fletllvm_fail_with(status, "FLET4001", said);
            else
                froglet_fail(status, "FLET4001", "Assertion failed.");
        }
        froglet_move(out, froglet_null());
        return;
    }
    if (id == FLETLLVM_N_std_panic && argc >= 1) {
        char *s = args[0].kind == FROGLET_STRING ? froglet_text_to_cstr(froglet_as_text(args[0])) : NULL;
        if (s != NULL)
            fletllvm_fail_with(status, "FLET4002", s);
        else
            froglet_fail(status, "FLET4002", "Panic.");
        return;
    }
    if (id == FLETLLVM_N_std_Error && argc >= 2) {
        fletllvm_create_error(args, 2, out, status);
        return;
    }
    if (id == FLETLLVM_N_std_typeOf && argc == 1) {
        const char *tn = fletllvm_runtime_type_name(mod, &args[0]);
        froglet_move(out, froglet_text_from_cstr(tn, status));
        return;
    }
    if (id == FLETLLVM_N_std_clamp && argc == 3) {
        if (!fletllvm_is_number(&args[0]) || !fletllvm_is_number(&args[1]) || !fletllvm_is_number(&args[2])) {
            fletllvm_fail_saying(status, "FLET3002", "clamp expects three numbers, but received '%s', '%s' and '%s'.",
                fletllvm_runtime_type_name(mod, &args[0]), fletllvm_runtime_type_name(mod, &args[1]), fletllvm_runtime_type_name(mod, &args[2]));
        } else if (args[0].kind == FROGLET_INTEGER && args[1].kind == FROGLET_INTEGER && args[2].kind == FROGLET_INTEGER) {
            int64_t v = froglet_as_i64(args[0]), lo = froglet_as_i64(args[1]), hi = froglet_as_i64(args[2]);
            if (lo > hi)
                fletllvm_fail_clamp(status, lo, hi);
            else
                froglet_move(out, froglet_from_i64(v < lo ? lo : (v > hi ? hi : v)));
        } else {
            double lo = fletllvm_real(&args[1]), hi = fletllvm_real(&args[2]);
            if (!(lo <= hi))
                fletllvm_fail_clamp_real(status, lo, hi);
            else
                froglet_move(out, froglet_from_f64(fletllvm_picked(fletllvm_picked(fletllvm_real(&args[0]), lo, true), hi, false)));
        }
        return;
    }
    if (id == FLETLLVM_N_std_range && (argc == 2 || argc == 3)) {
        int64_t start = froglet_as_i64(args[0]);
        int64_t end = froglet_as_i64(args[1]);
        int64_t step = argc == 3 ? froglet_as_i64(args[2]) : 1;
        if (step == 0) { froglet_fail(status, "FLET2505", "A range step cannot be zero."); return; }
        FrogletValue res = froglet_list_new(&fletllvm_any_list_def, 8, status);
        if (!froglet_failed(status)) {
            FrogletList *l = froglet_as_list(res);
            for (int64_t i = start; (step > 0 ? i < end : i > end) && !froglet_failed(status);) {
                fletllvm_list_append_val(l, froglet_from_i64(i), status);
                /* The step past the last value can leave an Int. */
                if (__builtin_add_overflow(i, step, &i))
                    break;
            }
        }
        froglet_move(out, res);
        return;
    }
#ifdef FROGLET_RT_WORKERS
    if (id == FLETLLVM_N_std_cpuCount) {
        froglet_move(out, froglet_from_i64(froglet_cpu_count()));
        return;
    }
    /* Worker.spawn as the compiler calls it: entry, affinity, the moved and trusted masks, the arguments' list. */
    if (id == FLETLLVM_N_std_Worker && argc == 5) {
        int64_t moved = args[2].kind == FROGLET_INTEGER ? froglet_as_i64(args[2]) : 0;
        int64_t trusted = args[3].kind == FROGLET_INTEGER ? froglet_as_i64(args[3]) : 0;
        FrogletValue affinity = fletllvm_is_affinity(mod, args[1]) ? args[1] : froglet_from_bool(false);
        froglet_move(out, froglet_worker_spawn(args[0], affinity, moved, trusted, args[4], status));
        return;
    }
    if (id == FLETLLVM_N_std_WorkerChannel && argc <= 2) {
        int64_t capacity = argc >= 1 && args[0].kind == FROGLET_INTEGER ? froglet_as_i64(args[0]) : 0;
        if (argc == 2)
            froglet_move(out, froglet_channel_new_idle(capacity, args[1].kind == FROGLET_BOOL && froglet_as_bool(args[1]), status));
        else
            froglet_move(out, froglet_channel_new(capacity, status));
        return;
    }
#endif
    if (id == FLETLLVM_N_std_cpuCount) {
        froglet_move(out, froglet_from_i64(4));
        return;
    }
    if (id == FLETLLVM_N_std_Set) {
        froglet_move(out, fletllvm_new_map(&fletllvm_tables[FLETLLVM_SET_FORM], status));
        return;
    }
    if (id == FLETLLVM_N_std_sleep && argc == 1) {
        double seconds = args[0].kind == FROGLET_INTEGER ? (double)froglet_as_i64(args[0]) : froglet_as_f64(args[0]);
        froglet_move(out, froglet_std_sleep(seconds, status));
        return;
    }
    if (id == FLETLLVM_N_std_now) {
        froglet_move(out, froglet_from_f64(froglet_clock_now()));
        return;
    }
    if (id == FLETLLVM_N_std_toUtf8 && argc == 1) {
        if (args[0].kind != FROGLET_STRING) {
            fletllvm_fail_saying(status, "FLET2005", "toUtf8 expects a String, found '%s'.", fletllvm_runtime_type_name(mod, &args[0]));
            return;
        }
        const FrogletString *text = froglet_as_text(args[0]);
        char *utf8 = froglet_text_to_cstr(text);
        if (utf8 == NULL) {
            froglet_fail(status, FROGLET_OUT_OF_MEMORY, "Out of memory encoding a String.");
            return;
        }
        size_t len = (size_t)fletllvm_utf8_length(text, 0, text->length, NULL);
        FrogletValue v = froglet_list_new(&fletllvm_any_list_def, (int64_t)len, status);
        if (!froglet_failed(status)) {
            FrogletList *l = froglet_as_list(v);
            for (size_t i = 0; i < len; i++)
                ((FrogletValue *)l->items)[i] = froglet_from_i64((uint8_t)utf8[i]);
            l->count = (int64_t)len;
        }
        free(utf8);
        froglet_move(out, v);
        return;
    }
    if (id == FLETLLVM_N_std_fromUtf8 && argc == 1) {
        if (args[0].kind != FROGLET_LIST) {
            fletllvm_fail_saying(status, "FLET2005", "fromUtf8 expects a List<UInt8>, found '%s'.", fletllvm_runtime_type_name(mod, &args[0]));
            return;
        }
        FrogletList *l = froglet_as_list(args[0]);
        uint8_t *buf = (uint8_t *)malloc((size_t)(l->count > 0 ? l->count : 1));
        if (buf == NULL) {
            froglet_fail(status, FROGLET_OUT_OF_MEMORY, "Out of memory decoding UTF-8.");
            return;
        }
        bool packed = l->definition->element_kind == FROGLET_SLOT_UINT8 && fletllvm_in_row(l);
        if (packed && l->count > 0)
            memcpy(buf, l->items, (size_t)l->count);
        bool numbers = l->definition->element_kind == FROGLET_INTEGER && fletllvm_in_row(l);
        for (int64_t i = 0; !packed && i < l->count; i++) {
            /* What is no Int, a text or an object, is no byte either: its address is not read as one. */
            FrogletValue element = numbers ? froglet_from_i64(((const int64_t *)l->items)[i]) : fletllvm_element(l, i, status);
            int64_t byte = element.kind == FROGLET_INTEGER ? froglet_as_i64(element) : -1;
            if (!numbers)
                froglet_release(&element);
            if (byte < 0 || byte > 255) {
                free(buf);
                if (!froglet_failed(status))
                    fletllvm_fail_saying(status, "FLET2005", "fromUtf8 expects bytes from 0 to 255; element %lld is not one.", (long long)i);
                return;
            }
            buf[i] = (uint8_t)byte;
        }
        FrogletValue s = froglet_text_from_utf8(buf, (size_t)l->count, status);
        free(buf);
        froglet_move(out, s);
        return;
    }
    /* std.math's host module (the provider's `include nativemath as host`): C's math.h, as the C backend maps it. */
    if (id == FLETLLVM_N_OTHER && strncmp(name, "nativemath.", 11) == 0) {
        const char *m = name + 11;
        bool angle = strcmp(m, "atan2") == 0;
        for (int32_t i = 0; i < argc; i++) {
            /* A number an Any held: what is none has no bits to read as one. */
            if (__builtin_expect(args[i].kind != FROGLET_FLOAT && args[i].kind != FROGLET_INTEGER, 0)) {
                fletllvm_fail_parameter(mod, &args[i], (i == 0) == angle ? "y" : "x", "Float", status);
                return;
            }
        }
        double x = argc >= 1 ? (args[0].kind == FROGLET_INTEGER ? (double)froglet_as_i64(args[0]) : froglet_as_f64(args[0])) : 0.0;
        double y = argc >= 2 ? (args[1].kind == FROGLET_INTEGER ? (double)froglet_as_i64(args[1]) : froglet_as_f64(args[1])) : 0.0;
        if (strcmp(m, "sqrt") == 0) { froglet_move(out, froglet_from_f64(sqrt(x))); return; }
        if (strcmp(m, "sin") == 0) { froglet_move(out, froglet_from_f64(sin(x))); return; }
        if (strcmp(m, "cos") == 0) { froglet_move(out, froglet_from_f64(cos(x))); return; }
        if (strcmp(m, "tan") == 0) { froglet_move(out, froglet_from_f64(tan(x))); return; }
        if (strcmp(m, "atan2") == 0) { froglet_move(out, froglet_from_f64(atan2(x, y))); return; }
        if (strcmp(m, "exp") == 0) { froglet_move(out, froglet_from_f64(exp(x))); return; }
        if (strcmp(m, "log") == 0) { froglet_move(out, froglet_from_f64(log(x))); return; }
        if (strcmp(m, "log10") == 0) { froglet_move(out, froglet_from_f64(log10(x))); return; }
        if (strcmp(m, "pow") == 0) { froglet_move(out, froglet_from_f64(pow(x, y))); return; }
        if (strcmp(m, "hypot") == 0) { froglet_move(out, froglet_from_f64(hypot(x, y))); return; }
        if (strcmp(m, "abs") == 0) { froglet_move(out, froglet_from_f64(fabs(x))); return; }
        if (strcmp(m, "floor") == 0) { froglet_move(out, froglet_from_f64(floor(x))); return; }
        if (strcmp(m, "ceil") == 0) { froglet_move(out, froglet_from_f64(ceil(x))); return; }
        if (strcmp(m, "round") == 0) { froglet_move(out, froglet_from_f64(round(x))); return; }
        if (strcmp(m, "isNaN") == 0) { froglet_move(out, froglet_from_bool(isnan(x))); return; }
        if (strcmp(m, "isFinite") == 0) { froglet_move(out, froglet_from_bool(isfinite(x))); return; }
    }
    /* std.memory's host module: the runtime's world and collector (froglet-rt-mem.h). */
    if (id == FLETLLVM_N_nativememory_collect || (id == FLETLLVM_N_nativememory_collectFor && argc == 1)) {
        if (id == FLETLLVM_N_nativememory_collectFor && args[0].kind != FROGLET_INTEGER) {
            fletllvm_fail_parameter(mod, &args[0], "microseconds", "Int", status);
            return;
        }
#ifdef FLETLLVM_CAPTURES
        bool prior = fletllvm_collection_requested;
        fletllvm_collection_requested = true;
#endif
        int64_t answer = id == FLETLLVM_N_nativememory_collect ? froglet_memory_collect() :
            froglet_memory_collect_for(froglet_as_i64(args[0]));
#ifdef FLETLLVM_CAPTURES
        fletllvm_collection_requested = prior;
#endif
#ifdef FROGLET_TRACK_ALLOCATIONS
        if (id == FLETLLVM_N_nativememory_collect)
            fletllvm_leak_report_on_collect();
#endif
        froglet_move(out, froglet_from_i64(answer));
        return;
    }
    if (id == FLETLLVM_N_nativememory_bytes) { froglet_move(out, froglet_from_i64(froglet_memory_bytes())); return; }
    if (id == FLETLLVM_N_nativememory_underPressure) {
        froglet_move(out, froglet_from_bool(froglet_memory_under_pressure()));
        return;
    }
    /* std.platform's host module, standalone: the build's system, on a desktop (no page root to ask). */
    if (id == FLETLLVM_N_nativeplatform_name) {
#if defined(__ANDROID__)
        froglet_move(out, froglet_text_from_cstr("android", status));
#elif defined(_WIN32)
        froglet_move(out, froglet_text_from_cstr("windows", status));
#elif defined(__APPLE__)
        froglet_move(out, froglet_text_from_cstr("macos", status));
#elif defined(__linux__)
        froglet_move(out, froglet_text_from_cstr("linux", status));
#else
        froglet_move(out, froglet_text_from_cstr("unknown", status));
#endif
        return;
    }
    if (id == FLETLLVM_N_nativeplatform_form) { froglet_move(out, froglet_text_from_cstr("desktop", status)); return; }
    /* std.system, std.project and std.unbound ask an attached page host (operations 190-192); a standalone program
       has none, so they are unavailable and every question fails as the C backend's does without a host. */
    if (id == FLETLLVM_N_nativesystem_available || id == FLETLLVM_N_nativeproject_available ||
        id == FLETLLVM_N_nativeunbound_available) {
        froglet_move(out, froglet_from_bool(false));
        return;
    }
    if (id == FLETLLVM_N_nativesystem_ask) {
        froglet_fail(status, "FLET3006", "std.system: this library is attached to no page host.");
        return;
    }
    if (id == FLETLLVM_N_nativeproject_ask) {
        froglet_fail(status, "FLET3006", "std.project: this library is attached to no page host.");
        return;
    }
    if (id == FLETLLVM_N_nativeunbound_ask) {
        froglet_fail(status, "FLET3006", "std.unbound: this library is attached to no page host.");
        return;
    }
    /* std.math.* */
    if (id == FLETLLVM_N_OTHER && strncmp(name, "std.math.", 9) == 0) {
        const char *m = name + 9;
        double x = argc >= 1 ? (args[0].kind == FROGLET_INTEGER ? (double)froglet_as_i64(args[0]) : froglet_as_f64(args[0])) : 0.0;
        double y = argc >= 2 ? (args[1].kind == FROGLET_INTEGER ? (double)froglet_as_i64(args[1]) : froglet_as_f64(args[1])) : 0.0;
        if (strcmp(m, "sqrt") == 0) { froglet_move(out, froglet_from_f64(sqrt(x))); return; }
        if (strcmp(m, "sin") == 0) { froglet_move(out, froglet_from_f64(sin(x))); return; }
        if (strcmp(m, "cos") == 0) { froglet_move(out, froglet_from_f64(cos(x))); return; }
        if (strcmp(m, "tan") == 0) { froglet_move(out, froglet_from_f64(tan(x))); return; }
        if (strcmp(m, "abs") == 0) {
            if (args[0].kind == FROGLET_INTEGER) {
                int64_t iv = froglet_as_i64(args[0]);
                froglet_move(out, froglet_from_i64(iv < 0 ? -iv : iv));
            } else froglet_move(out, froglet_from_f64(fabs(x)));
            return;
        }
        if (strcmp(m, "floor") == 0) { froglet_move(out, froglet_from_f64(floor(x))); return; }
        if (strcmp(m, "ceil") == 0) { froglet_move(out, froglet_from_f64(ceil(x))); return; }
        if (strcmp(m, "round") == 0) { froglet_move(out, froglet_from_f64(round(x))); return; }
        if (strcmp(m, "pow") == 0) { froglet_move(out, froglet_from_f64(pow(x, y))); return; }
        if (strcmp(m, "log") == 0) { froglet_move(out, froglet_from_f64(log(x))); return; }
        if (strcmp(m, "exp") == 0) { froglet_move(out, froglet_from_f64(exp(x))); return; }
        if (strcmp(m, "min") == 0) { froglet_move(out, froglet_from_f64(x < y ? x : y)); return; }
        if (strcmp(m, "max") == 0) { froglet_move(out, froglet_from_f64(x > y ? x : y)); return; }
        if (strcmp(m, "atan2") == 0) { froglet_move(out, froglet_from_f64(atan2(x, y))); return; }
    }
    /* OS & CLI stdlib (reuses froglet-rt.c directly!) */
    if (id == FLETLLVM_N_std_cli_args) {
        froglet_move(out, froglet_std_cli_args(&fletllvm_any_list_def, status));
        return;
    }
    if (id == FLETLLVM_N_std_cli_eprint && argc == 1) {
        froglet_std_cli_eprint(args[0], status);
        froglet_move(out, froglet_null());
        return;
    }
    if (id == FLETLLVM_N_std_cli_readLine) {
        froglet_move(out, froglet_std_cli_read_line(status));
        return;
    }
    if (id == FLETLLVM_N_std_cli_readText && argc == 1) {
        froglet_move(out, froglet_std_cli_read_text(args[0], status));
        return;
    }
    if (id == FLETLLVM_N_std_cli_writeText && argc == 1) {
        froglet_std_cli_write_text(args[0], status);
        froglet_move(out, froglet_null());
        return;
    }
    if (id == FLETLLVM_N_std_cli_readAll) {
        froglet_move(out, froglet_std_cli_read_all(status));
        return;
    }
    if (id == FLETLLVM_N_std_cli_isTerminal) {
        froglet_move(out, froglet_from_bool(froglet_std_cli_is_terminal()));
        return;
    }
    if (id == FLETLLVM_N_std_cli_frogPath) {
        froglet_move(out, froglet_std_cli_frog_path(status));
        return;
    }
    if (id == FLETLLVM_N_std_env_get && argc == 1) {
        froglet_move(out, froglet_std_env_get(args[0], status));
        fletllvm_say_refusal(status, args[0], FLETLLVM_VARIABLE);
        return;
    }
    if (id == FLETLLVM_N_std_fs_readText && argc == 1) {
        froglet_move(out, froglet_std_fs_read_text(args[0], status));
        fletllvm_say_refusal(status, args[0], FLETLLVM_READS);
        return;
    }
    if (id == FLETLLVM_N_std_fs_writeText && argc == 2) {
        froglet_std_fs_write_text(args[0], args[1], status);
        fletllvm_say_refusal(status, args[0], FLETLLVM_WRITES);
        froglet_move(out, froglet_null());
        return;
    }
    if (id == FLETLLVM_N_std_fs_exists && argc == 1) {
        froglet_move(out, froglet_from_bool(froglet_std_fs_exists(args[0], status)));
        fletllvm_say_refusal(status, args[0], FLETLLVM_READS);
        return;
    }
    if (id == FLETLLVM_N_std_fs_list && argc == 1) {
        froglet_move(out, froglet_std_fs_list(args[0], &fletllvm_any_list_def, status));
        fletllvm_say_refusal(status, args[0], FLETLLVM_READS);
        return;
    }
    if (id == FLETLLVM_N_std_fs_readBytes && argc == 1) {
        FrogletValue raw = froglet_std_fs_read_bytes(args[0], &fletllvm_u8_list_def, status);
        fletllvm_say_refusal(status, args[0], FLETLLVM_READS);
        if (froglet_failed(status))
            return;
        /* Convert to uniform FrogletValue list so all List ops work identically. */
        FrogletList *src = froglet_as_list(raw);
        FrogletValue uni = froglet_list_new(&fletllvm_any_list_def, src->count, status);
        if (!froglet_failed(status)) {
            FrogletList *dst = froglet_as_list(uni);
            const uint8_t *bytes = (const uint8_t *)src->items;
            for (int64_t i = 0; i < src->count; i++)
                ((FrogletValue *)dst->items)[i] = froglet_from_i64(bytes[i]);
            dst->count = src->count;
        }
        froglet_release(&raw);
        froglet_move(out, uni);
        return;
    }
    if (id == FLETLLVM_N_std_fs_writeBytes && argc == 2) {
        froglet_std_fs_write_bytes(args[0], args[1], status);
        fletllvm_say_refusal(status, args[0], FLETLLVM_WRITES);
        froglet_move(out, froglet_null());
        return;
    }
    if (id == FLETLLVM_N_std_fs_createFolder && argc == 1) {
        froglet_std_fs_create_folder(args[0], status);
        fletllvm_say_refusal(status, args[0], FLETLLVM_WRITES);
        froglet_move(out, froglet_null());
        return;
    }
    if (id == FLETLLVM_N_std_process_run && argc >= 1) {
        int64_t code = froglet_os_process_run(args[0], argc >= 2 ? args[1] : froglet_null(), argc >= 2, status);
        froglet_move(out, froglet_from_i64(code));
        return;
    }
    if (id == FLETLLVM_N_std_process_output && argc >= 1) {
        froglet_move(out, froglet_os_process_output(args[0], argc >= 2 ? args[1] : froglet_null(), argc >= 2, status));
        return;
    }
    if (id == FLETLLVM_N_std_platform_name) {
#if defined(_WIN32)
        froglet_move(out, froglet_text_from_cstr("windows", status));
#elif defined(__APPLE__)
        froglet_move(out, froglet_text_from_cstr("macos", status));
#else
        froglet_move(out, froglet_text_from_cstr("linux", status));
#endif
        return;
    }
    /* std.trace: a native program has no one to tell (FROGLET_SPEC.md §13.6). */
    if (id == FLETLLVM_N_trace_measure) {
        froglet_fail(status, "FLET3307", "std.trace.measure is called directly, not as a function value.");
        return;
    }
    if (id >= FLETLLVM_N_trace_mark && id <= FLETLLVM_N_trace_report) {
        froglet_move(out, id == FLETLLVM_N_trace_report ? froglet_from_bool(false) : froglet_null());
        return;
    }
    fletllvm_no_native(name, status);
}

/* Any native, by its place in the module: of a program that an older frog wrote, and one the runtime does not have. */
void fletllvm_call_native(FletLlvmModule *mod, int32_t native_idx,
    const FrogletValue *args, int32_t argc, FrogletValue *out, FrogletStatus *status) {
    if (native_idx < 0 || native_idx >= mod->native_count) {
        froglet_fail(status, "FLET3001", "Unknown native function.");
        return;
    }
    const char *name = mod->natives[native_idx];
#if defined(FROGLET_SHORT_CELLS) && !defined(FLETLLVM_PAGE)
    const uint8_t id = FLETLLVM_N_OTHER; /* today's code calls one that has a number by its own function */
#else
    uint8_t id = mod->native_ids != NULL ? mod->native_ids[native_idx] : fletllvm_native_number(name);
#endif
    fletllvm_native(mod, native_idx, name, id, args, argc, out, status);
}

/* Each native's own function, which the code calls (FullWriter.nativeSymbol). */
#define FLETLLVM_NATIVE(SYMBOL, TEXT, ID) \
    void fletllvm_native_##SYMBOL(FletLlvmModule *mod, int32_t native_idx, const FrogletValue *args, int32_t argc, \
        FrogletValue *out, FrogletStatus *status) { \
        fletllvm_native(mod, native_idx, TEXT, ID, args, argc, out, status); \
    }
#define X(NAME, TEXT) FLETLLVM_NATIVE(NAME, TEXT, FLETLLVM_N_##NAME)
FLETLLVM_NATIVE_NAMES(X)
#undef X

/* print of what the program knows to be Strings, Ints and Bools (plain), and Floats too (numbers): a program that prints nothing
 * else does not hold what displays any value. */
static inline __attribute__((always_inline)) void fletllvm_print_known(const FrogletValue *args, int32_t argc, FrogletValue *out, bool numbers) {
    for (int32_t i = 0; i < argc; i++) {
        if (i > 0) froglet_print_space();
        if (args[i].kind == FROGLET_STRING) froglet_print_whole_text(args[i]);
        else if (args[i].kind == FROGLET_INTEGER) froglet_print_i64(froglet_as_i64(args[i]));
        else if (args[i].kind == FROGLET_BOOL) froglet_print_bool(froglet_as_bool(args[i]));
        else if (numbers && args[i].kind == FROGLET_FLOAT) froglet_print_f64(froglet_as_f64(args[i]));
        else froglet_family_missing();
    }
    froglet_print_end();
    fflush(stdout);
    froglet_move(out, froglet_null());
}
#define X(NAME, NUMBERS) \
    void fletllvm_native_std_print_##NAME(FletLlvmModule *mod, int32_t native_idx, const FrogletValue *args, int32_t argc, \
        FrogletValue *out, FrogletStatus *status) { \
        if (FLETLLVM_IS_PAGE) fletllvm_native_std_print(mod, native_idx, args, argc, out, status); \
        else fletllvm_print_known(args, argc, out, NUMBERS); \
    }
X(plain, false) X(numbers, true)
#undef X
#define X(NAME) FLETLLVM_NATIVE(math_##NAME, "nativemath." #NAME, FLETLLVM_N_OTHER)
X(sqrt) X(sin) X(cos) X(tan) X(atan2) X(exp) X(log) X(log10) X(pow) X(hypot) X(abs) X(floor) X(ceil) X(round) X(isNaN) X(isFinite)
#undef X

/* FLET3004, a property or a method the value has not, as the virtual machine words it. */
FROGLET_SMALL static void fletllvm_fail_member(FrogletStatus *status, const FrogletValue *receiver, const char *what, const char *name) {
    fletllvm_fail_saying(status, "FLET3004", "Type '%s' has no %s '%s'.", fletllvm_runtime_type_name(fletllvm_active_mod, receiver), what, name);
}

static inline __attribute__((always_inline)) void fletllvm_property_known(const FrogletValue *receiver, const char *prop,
    FrogletValue *out, FrogletStatus *status) {
#ifdef FLETLLVM_PAGE
    if (fletllvm_gl_class_of(receiver) != NULL) {
        fletllvm_gl_member(receiver, prop, NULL, -1, out, status);
        return;
    }
#endif
#ifdef FROGLET_RT_WORKERS
    if (receiver->kind == FROGLET_OBJECT && fletllvm_class_of(froglet_class_of((FrogletObject *)receiver->payload.reference)) == NULL) {
        FrogletValue member;
        if (froglet_workers_dynamic_member(*receiver, prop, false, NULL, 0, &member, status)) {
            froglet_move(out, member);
            return;
        }
    }
#endif
    if (fletllvm_is_json(receiver)) {
        fletllvm_json_members(*receiver, prop, NULL, -1, out, status);
        return;
    }
#if !defined(__wasm__)
    const FletLlvmHttpUse *http = fletllvm_http_use_of(receiver);
    if (http != NULL) {
        http->member(*receiver, prop, NULL, -1, out, status);
        return;
    }
#endif
    if (fletllvm_is_sorted(receiver)) {
        if (!fletllvm_sorted_property(receiver, prop, out, status))
            fletllvm_fail_member(status, receiver, "property", prop);
        return;
    }
    if (receiver->kind == FROGLET_PRIORITY_QUEUE || receiver->kind == FROGLET_PERSISTENT_LIST || receiver->kind == FROGLET_PERSISTENT_MAP ||
            receiver->kind == FROGLET_SLOT_MAP) {
        int64_t count = receiver->kind == FROGLET_PRIORITY_QUEUE ? froglet_as_queue(*receiver)->count
            : receiver->kind == FROGLET_PERSISTENT_LIST ? froglet_as_vector(*receiver)->count
            : receiver->kind == FROGLET_PERSISTENT_MAP ? froglet_as_champ(*receiver)->count : froglet_as_slots(*receiver)->count;
        if (strcmp(prop, "length") == 0 || strcmp(prop, "count") == 0) {
            froglet_move(out, froglet_from_i64(count));
        } else if (strcmp(prop, "isEmpty") == 0) {
            froglet_move(out, froglet_from_bool(count == 0));
        } else if (receiver->kind == FROGLET_PERSISTENT_LIST && strcmp(prop, "last") == 0) {
            const FrogletPersistentList *list = froglet_as_vector(*receiver);
            if (count == 0)
                fletllvm_fail_empty(status, 6);
            else
                froglet_move(out, froglet_element_owned(list->definition, froglet_vector_at(list, list->definition, count - 1), status));
        } else {
            fletllvm_fail_member(status, receiver, "property", prop);
        }
        return;
    }
    if (receiver->kind == FROGLET_DEQUE) {
        froglet_move(out, froglet_dynamic_property(*receiver, prop, "The Deque has no property of that name.", status));
        return;
    }
    if (receiver->kind == FROGLET_LENGTH) {
        froglet_move(out, froglet_dynamic_property(*receiver, prop, "The Length has no property of that name.", status));
        return;
    }
    if (strcmp(prop, "length") == 0) {
        if (receiver->kind == FROGLET_STRING) froglet_move(out, froglet_from_i64(froglet_as_text(*receiver)->length));
        else if (receiver->kind == FROGLET_LIST) froglet_move(out, froglet_from_i64(froglet_as_list(*receiver)->count));
        else if (receiver->kind == FROGLET_MAP || receiver->kind == FROGLET_SET) froglet_move(out, froglet_from_i64(froglet_as_map(*receiver)->count));
        else fletllvm_fail_member(status, receiver, "property", prop);
        return;
    }
    if (strcmp(prop, "isEmpty") == 0) {
        int64_t len = 0;
        if (receiver->kind == FROGLET_STRING) len = froglet_as_text(*receiver)->length;
        else if (receiver->kind == FROGLET_LIST) len = froglet_as_list(*receiver)->count;
        else if (receiver->kind == FROGLET_MAP || receiver->kind == FROGLET_SET) len = froglet_as_map(*receiver)->count;
        else fletllvm_fail_member(status, receiver, "property", prop);
        froglet_move(out, froglet_from_bool(len == 0));
        return;
    }
    if (receiver->kind == FROGLET_STRING && strcmp(prop, "utf8Length") == 0) {
        const FrogletString *text = froglet_as_text(*receiver);
        froglet_move(out, froglet_from_i64(fletllvm_utf8_length(text, 0, text->length, NULL)));
        return;
    }
    if (receiver->kind == FROGLET_LIST && (strcmp(prop, "last") == 0 || strcmp(prop, "first") == 0)) {
        FrogletList *l = froglet_as_list(*receiver);
        if (l->count == 0) {
            froglet_fail(status, FROGLET_LIST_EMPTY, prop[0] == 'f' ? "first requires a non-empty List."
                : "last requires a non-empty List.");
        } else {
            int64_t idx = prop[0] == 'f' ? 0 : (l->count - 1);
            froglet_move(out, fletllvm_element(l, idx, status));
        }
        return;
    }
    if (receiver->kind == FROGLET_ERROR) {
        froglet_error_value err = froglet_error_unbox(*receiver, status);
        if (!froglet_failed(status)) {
            if (strcmp(prop, "code") == 0)
                froglet_move(out, froglet_text_from_cstr(err.code ? err.code : "", status));
            else if (strcmp(prop, "message") == 0)
                froglet_move(out, froglet_text_from_cstr(err.message ? err.message : "", status));
            else if (strcmp(prop, "filePath") == 0 && fletllvm_places != NULL)
                froglet_move(out, fletllvm_place_file(err.site, status));
            else
                fletllvm_fail_member(status, receiver, "property", prop);
        }
        return;
    }
    if (receiver->kind == FROGLET_OBJECT) {
        FletLlvmObjectCell *obj = (FletLlvmObjectCell *)receiver->payload.reference;
        FletLlvmClassDesc *cls = fletllvm_class_of(froglet_class_of(&obj->header));
        int32_t idx = cls != NULL ? fletllvm_find_field(cls, prop) : -1;
        if (idx >= 0) { froglet_assign(out, fletllvm_field(&obj->header, idx)); return; }
        if (cls != NULL && cls->is_error && fletllvm_places != NULL && strcmp(prop, "filePath") == 0) {
            /* Only the Errors the language makes keep where. */
            froglet_move(out, froglet_text_from_cstr("", status));
            return;
        }
        froglet_fail(status, "FLET2005", "Unknown object property.");
        return;
    }
    if (receiver->kind == FROGLET_RECORD) {
        FrogletRecord *r = froglet_as_record(*receiver);
        FletLlvmRecordDesc *desc = fletllvm_record_of(froglet_definition_of(r));
        int32_t idx = -1;
        for (int32_t i = 0; i < desc->field_count; i++) {
            if (strcmp(desc->field_names[i], prop) == 0) { idx = i; break; }
        }
        if (idx >= 0) { froglet_assign(out, froglet_record_part(r, idx)); return; }
        froglet_fail(status, "FLET2005", "Unknown record property.");
        return;
    }
    fletllvm_fail_member(status, receiver, "property", prop);
}

void fletllvm_get_native_prop(FletLlvmModule *mod, const FrogletValue *receiver, int32_t name_const_idx,
    FrogletValue *out, FrogletStatus *status) {
    const char *prop = fletllvm_const_cstr(mod, name_const_idx);
    if (prop == NULL)
        froglet_fail(status, "FLET2005", "Invalid property name.");
    else if (prop[0] == FLETLLVM_BY_NAME && flet_dynamic_get(mod, receiver, ++prop, out, status))
        return;
    else if (FROGLET_IS_FAMILY_KIND(receiver->kind))
        fletllvm_family_of(receiver->kind)->property(receiver, prop, out, status);
    else
        fletllvm_property_known(receiver, prop, out, status);
}

/* False, and the failure the virtual machine gives, when an argument that came as an Any is not of the kind the method reads:
 * the bits of another kind are no text, no address and no number. `says` follows the method's name in the message. */
FROGLET_SMALL static bool fletllvm_takes(const FrogletValue *argument, uint8_t kind, const char *m, const char *says, FrogletStatus *status) {
    if (argument->kind == kind)
        return true;
    fletllvm_fail_saying(status, FROGLET_NATIVE_ARGUMENT, "%s %s", m, says);
    return false;
}
#define FLETLLVM_TAKES_TEXT(INDEX) fletllvm_takes(&args[INDEX], FROGLET_STRING, m, "expects a String argument.", status)
#define FLETLLVM_TAKES_INT(INDEX, SAYS) fletllvm_takes(&args[INDEX], FROGLET_INTEGER, m, SAYS, status)

/* A length for truncate and resize: an Int from 0 to the longest List of the virtual machine. */
FROGLET_SMALL static bool fletllvm_takes_length(const FrogletValue *argument, const char *m, FrogletStatus *status) {
    if (argument->kind == FROGLET_INTEGER && froglet_as_i64(*argument) < 0)
        fletllvm_fail_saying(status, FROGLET_NATIVE_ARGUMENT, "%s length cannot be negative.", m);
    else if (argument->kind != FROGLET_INTEGER || froglet_as_i64(*argument) > 2147483591)
        fletllvm_fail_saying(status, FROGLET_NATIVE_ARGUMENT, "%s expects a length from 0 to 2147483591.", m);
    else
        return true;
    return false;
}

/* A call of the method `m`, whose number is `id`: it is written in each method's own function too (FLETLLVM_METHOD), where both
 * are known. */
static inline __attribute__((always_inline)) void fletllvm_method_known(FletLlvmModule *mod, const FrogletValue *receiver, const char *m,
    uint8_t id, FrogletValue *args, int32_t argc, FrogletValue *out, FrogletStatus *status) {
    (void)mod;
#ifdef FLETLLVM_PAGE
    if (fletllvm_gl_class_of(receiver) != NULL) {
        fletllvm_gl_member(receiver, m, args, argc, out, status);
        return;
    }
#endif
#ifdef FROGLET_RT_WORKERS
    if (receiver->kind == FROGLET_OBJECT && fletllvm_class_of(froglet_class_of((FrogletObject *)receiver->payload.reference)) == NULL) {
        FrogletValue member;
        if (froglet_workers_dynamic_member(*receiver, m, true, args, argc, &member, status)) {
            froglet_move(out, member);
            return;
        }
    }
#endif
    if (fletllvm_is_json(receiver)) {
        fletllvm_json_members(*receiver, m, args, argc, out, status);
        return;
    }
#if !defined(__wasm__)
    const FletLlvmHttpUse *http = fletllvm_http_use_of(receiver);
    if (http != NULL) {
        http->member(*receiver, m, args, argc, out, status);
        return;
    }
#endif
    if (fletllvm_is_sorted(receiver)) {
        if (!fletllvm_sorted_method(receiver, m, args, argc, out, status)) {
            fletllvm_fail_member(status, receiver, "method", m);
        }
        return;
    }
    /* String methods */
    if (receiver->kind == FROGLET_STRING) {
        if (id == FLETLLVM_M_substring && (argc == 1 || argc == 2)) {
            if (FLETLLVM_TAKES_INT(0, "start must be within the String bounds.") &&
                    (argc == 1 || FLETLLVM_TAKES_INT(1, "length must remain within the String bounds.")))
                froglet_move(out, fletllvm_text_substring(froglet_as_text(*receiver), froglet_as_i64(args[0]), argc == 2,
                    argc == 2 ? froglet_as_i64(args[1]) : 0, NULL, status));
        } else if (id == FLETLLVM_M_trim && argc == 0) {
            froglet_move(out, froglet_text_trim(*receiver, NULL, status));
        } else if (id == FLETLLVM_M_replace && argc == 2) {
            if (fletllvm_takes(&args[0], FROGLET_STRING, m, "expects two Strings and a non-empty search value.", status) &&
                    fletllvm_takes(&args[1], FROGLET_STRING, m, "expects two Strings and a non-empty search value.", status))
                froglet_move(out, froglet_text_replace(*receiver, args[0], args[1], NULL, status));
        } else if (id == FLETLLVM_M_contains && argc == 1) {
            if (FLETLLVM_TAKES_TEXT(0))
                froglet_move(out, froglet_from_bool(froglet_text_contains(*receiver, args[0])));
        } else if (id == FLETLLVM_M_startsWith && argc == 1) {
            if (FLETLLVM_TAKES_TEXT(0))
                froglet_move(out, froglet_from_bool(froglet_text_starts_with(*receiver, args[0])));
        } else if (id == FLETLLVM_M_endsWith && argc == 1) {
            if (FLETLLVM_TAKES_TEXT(0))
                froglet_move(out, froglet_from_bool(froglet_text_ends_with(*receiver, args[0])));
        } else if (id == FLETLLVM_M_indexOf && (argc == 1 || argc == 2)) {
            if (!FLETLLVM_TAKES_TEXT(0) || (argc == 2 && !FLETLLVM_TAKES_INT(1, "expects an Int start.")))
                return;
            int64_t from = argc == 2 ? froglet_as_i64(args[1]) : 0;
            const FrogletString *hay = froglet_as_text(*receiver);
            const FrogletString *ndl = froglet_as_text(args[0]);
            int64_t pos = from < 0 || from > hay->length ? -1 : fletllvm_text_search(hay, ndl, from);
            froglet_move(out, froglet_from_i64(pos));
        } else if (id == FLETLLVM_M_lastIndexOf && (argc == 1 || argc == 2)) {
            if (!FLETLLVM_TAKES_TEXT(0) || (argc == 2 && !FLETLLVM_TAKES_INT(1, "expects an Int start.")))
                return;
            const FrogletString *hay = froglet_as_text(*receiver);
            const FrogletString *ndl = froglet_as_text(args[0]);
            int64_t max_start = hay->length - ndl->length;
            if (argc == 2) {
                int64_t lim = froglet_as_i64(args[1]);
                if (lim < max_start) max_start = lim;
            }
            int64_t found = -1;
            for (int64_t i = max_start; i >= 0; i--) {
                bool eq = true;
                for (int64_t j = 0; j < ndl->length; j++) {
                    if (froglet_text_unit(hay, i + j) != froglet_text_unit(ndl, j)) { eq = false; break; }
                }
                if (eq) { found = i; break; }
            }
            froglet_move(out, froglet_from_i64(found));
        } else if (id == FLETLLVM_M_trimStart && argc == 0) {
            const FrogletString *s = froglet_as_text(*receiver);
            int64_t i = 0;
            while (i < s->length && isspace((int)(froglet_text_unit(s, i) & 0xFF)) && froglet_text_unit(s, i) < 128) i++;
            froglet_move(out, froglet_text_range(s, i, s->length - i, NULL, status));
        } else if (id == FLETLLVM_M_trimEnd && argc == 0) {
            const FrogletString *s = froglet_as_text(*receiver);
            int64_t n = s->length;
            while (n > 0 && froglet_text_unit(s, n - 1) < 128 && isspace((int)(froglet_text_unit(s, n - 1) & 0xFF))) n--;
            froglet_move(out, froglet_text_range(s, 0, n, NULL, status));
        } else if (id == FLETLLVM_M_repeat && argc == 1) {
            /* `s.repeat(count)`, and `s * count` that the compiler lowers to it: `count` copies end to end. */
            if (FLETLLVM_TAKES_INT(0, "expects an Int count."))
                froglet_move(out, fletllvm_text_repeat(*receiver, froglet_as_i64(args[0]), status));
        } else if ((id == FLETLLVM_M_padStart || id == FLETLLVM_M_padEnd) && (argc == 1 || argc == 2)) {
            if (FLETLLVM_TAKES_INT(0, "expects an Int width.") &&
                    (argc == 1 || fletllvm_takes(&args[1], FROGLET_STRING, m, "expects a String fill.", status)))
                froglet_move(out, fletllvm_text_pad(*receiver, froglet_as_i64(args[0]), argc == 2 ? froglet_as_text(args[1]) : NULL,
                    m[3] == 'S', status));
        } else if ((id == FLETLLVM_M_charCodeAt || id == FLETLLVM_M_codeUnitAt) && argc == 1) {
            if (!FLETLLVM_TAKES_INT(0, "expects an Int index."))
                return;
            const FrogletString *s = froglet_as_text(*receiver);
            int64_t idx = froglet_as_i64(args[0]);
            if (idx < 0 || idx >= s->length) froglet_fail(status, FROGLET_LIST_INDEX, "String index out of bounds.");
            else froglet_move(out, froglet_from_i64((int64_t)froglet_text_unit(s, idx)));
        } else if (id == FLETLLVM_M_toLower || id == FLETLLVM_M_toUpper) {
            /* ToUpperInvariant and ToLowerInvariant, as the virtual machine: every code point, through the .NET
               tables of fletllvm-case-tables.h. */
            bool up = id == FLETLLVM_M_toUpper;
            froglet_move(out, froglet_text_change_case(*receiver, false, up ? &flet_case_upper : &flet_case_lower,
                NULL, status));
        } else if (id == FLETLLVM_M_split && argc == 1 && args[0].kind == FROGLET_STRING) {
            const FrogletString *hay = froglet_as_text(*receiver);
            const FrogletString *sep = froglet_as_text(args[0]);
            FrogletValue res = froglet_list_new(&fletllvm_any_list_def, 4, status);
            if (!froglet_failed(status)) {
                FrogletList *l = froglet_as_list(res);
                if (sep->length == 0) {
                    for (int64_t i = 0; i < hay->length && !froglet_failed(status); i++) {
                        FrogletValue ch = fletllvm_text_range(hay, i, 1, status);
                        fletllvm_list_append_val(l, ch, status);
                        froglet_release(&ch);
                    }
                } else {
                    int64_t pos = 0;
                    while (!froglet_failed(status)) {
                        int64_t at = fletllvm_text_search(hay, sep, pos);
                        int64_t end = at < 0 ? hay->length : at;
                        FrogletValue part = froglet_text_range(hay, pos, end - pos, NULL, status);
                        fletllvm_list_append_val(l, part, status);
                        froglet_release(&part);
                        if (at < 0) break;
                        pos = at + sep->length;
                    }
                }
            }
            froglet_move(out, res);
        } else {
            fletllvm_fail_member(status, receiver, "method", m);
        }
        return;
    }
    /* List methods */
    if (receiver->kind == FROGLET_LIST) {
        FrogletList *list = froglet_as_list(*receiver);
        if ((id == FLETLLVM_M_add || id == FLETLLVM_M_push) && argc == 1) {
            fletllvm_list_append_val(list, args[0], status);
            froglet_move(out, froglet_null());
        } else if (id == FLETLLVM_M_clear && argc == 0) {
            if (list->count > 0)
                fletllvm_list_cut(list, 0, status);
            else
                list->version++;
            froglet_move(out, froglet_null());
        } else if (id == FLETLLVM_M_pop && argc == 0) {
            if (list->count == 0) froglet_fail(status, FROGLET_LIST_EMPTY, "pop() requires a non-empty List.");
            else {
                /* A row makes the record it gives: refused, the row keeps its own. */
                FrogletValue last = fletllvm_element(list, list->count - 1, status);
                if (froglet_failed(status))
                    return;
                fletllvm_list_drop(list, list->count - 1);
                froglet_move(out, last);
            }
        } else if (id == FLETLLVM_M_removeAt && argc == 1) {
            if (!FLETLLVM_TAKES_INT(0, "index must be within the List bounds."))
                return;
            int64_t idx = froglet_as_i64(args[0]);
            if (idx < 0)
                idx += list->count; /* counts from the end, as an index does */
            if (idx < 0 || idx >= list->count) froglet_fail(status, "FLET3002", "removeAt index must be within the List bounds.");
            else {
                FrogletValue removed = fletllvm_element(list, idx, status);
                if (froglet_failed(status))
                    return;
                fletllvm_list_drop(list, idx);
                froglet_move(out, removed);
            }
        } else if (id == FLETLLVM_M_contains && argc == 1) {
            froglet_move(out, froglet_from_bool(fletllvm_list_find(list, args[0], status) >= 0));
        } else if (id == FLETLLVM_M_indexOf && argc == 1) {
            froglet_move(out, froglet_from_i64(fletllvm_list_find(list, args[0], status)));
        } else if (id == FLETLLVM_M_join && (argc == 0 || argc == 1)) {
            if (argc == 1 && !fletllvm_takes(&args[0], FROGLET_STRING, m, "expects a String separator.", status))
                return;
            FrogletValue sep = argc == 1 ? froglet_retain(args[0]) : froglet_text_from_cstr("", status);
            if (fletllvm_in_row(list) && list->count > 0)
                froglet_fail(status, FROGLET_NATIVE_ARGUMENT, "join expects a List of Strings.");
            if (!froglet_failed(status))
                froglet_move(out, froglet_text_join(list, sep, NULL, status));
            froglet_release(&sep);
        } else if (id == FLETLLVM_M_insert && argc == 2) {
            if (!FLETLLVM_TAKES_INT(0, "expects an Int index."))
                return;
            int64_t idx = froglet_as_i64(args[0]);
            if (idx < 0 || idx > list->count) froglet_fail(status, FROGLET_LIST_INDEX, "List index out of bounds.");
            else {
                if (list->count >= list->capacity && !froglet_list_grow(list, status)) { return; }
                size_t size = list->definition->element_size;
                char *at = (char *)list->items + (size_t)idx * size;
                memmove(at + size, at, (size_t)(list->count - idx) * size);
                if (fletllvm_in_row(list))
                    fletllvm_row_write(list, idx, args[1], status);
                else
                    froglet_list_put(list, idx, froglet_retain(args[1]));
                list->count++;
                list->version++;
                froglet_move(out, froglet_null());
            }
        } else if (id == FLETLLVM_M_remove && argc == 1) {
            int64_t found = fletllvm_list_find(list, args[0], status);
            if (found >= 0) {
                fletllvm_list_drop(list, found);
                froglet_move(out, froglet_from_bool(true));
            } else {
                froglet_move(out, froglet_from_bool(false));
            }
        } else if (id == FLETLLVM_M_addAll && argc == 1 && args[0].kind == FROGLET_LIST) {
            FrogletList *src = froglet_as_list(args[0]);
            /* A list added to itself grows by what it had. */
            int64_t count = src->count;
            if (src->definition == list->definition && src != list && count > 0) {
                /* Held alike: the elements as they lie. */
                size_t size = list->definition->element_size;
                while (list->capacity - list->count < count && froglet_list_grow(list, status))
                    continue;
                if (froglet_failed(status))
                    return;
                memcpy((char *)list->items + (size_t)list->count * size, src->items, (size_t)count * size);
                if (!fletllvm_in_row(list))
                    for (int64_t i = 0; i < count; i++)
                        froglet_retain(froglet_list_lent(src, i));
                list->count += count;
                list->version += (int32_t)count;
                froglet_move(out, froglet_null());
                return;
            }
            for (int64_t i = 0; i < count && !froglet_failed(status); i++) {
                FrogletValue element = fletllvm_element(src, i, status);
                if (!froglet_failed(status))
                    fletllvm_list_append_val(list, element, status);
                froglet_release(&element);
            }
            froglet_move(out, froglet_null());
        } else if (id == FLETLLVM_M_truncate && argc == 1) {
            if (!fletllvm_takes_length(&args[0], m, status))
                return;
            if (froglet_as_i64(args[0]) < list->count)
                fletllvm_list_cut(list, froglet_as_i64(args[0]), status);
            froglet_move(out, froglet_null());
        } else if (id == FLETLLVM_M_resize && (argc == 1 || argc == 2)) {
            if (!fletllvm_takes_length(&args[0], m, status))
                return;
            int64_t new_len = froglet_as_i64(args[0]);
            FrogletValue fill = argc == 2 ? args[1] : froglet_null();
            if (new_len < list->count) {
                fletllvm_list_cut(list, new_len, status);
            } else {
                while (list->count < new_len && !froglet_failed(status))
                    fletllvm_list_append_val(list, fill, status);
            }
            froglet_move(out, froglet_null());
        } else if (id == FLETLLVM_M_sort && (argc == 0 || argc == 1)) {
            froglet_list_sort(*receiver, argc == 1 ? args[0] : froglet_null(), argc == 1, status);
            froglet_move(out, froglet_null());
        } else if (id == FLETLLVM_M_reverse && argc == 0) {
            size_t size = list->definition->element_size;
            for (int64_t i = 0, j = list->count - 1; i < j; i++, j--) {
                char kept[256], *a = (char *)list->items + (size_t)i * size, *b = (char *)list->items + (size_t)j * size;
                memcpy(kept, a, size);
                memcpy(a, b, size);
                memcpy(b, kept, size);
            }
            list->version++;
            froglet_move(out, froglet_null());
        } else {
            fletllvm_fail_member(status, receiver, "method", m);
        }
        return;
    }
    /* Map methods */
    if (receiver->kind == FROGLET_MAP) {
        FrogletMap *map = froglet_as_map(*receiver);
        if ((id == FLETLLVM_M_containsKey || id == FLETLLVM_M_has) && argc == 1) {
            froglet_move(out, froglet_from_bool(fletllvm_map_find(map, args[0], status) >= 0));
        } else if (id == FLETLLVM_M_get && (argc == 1 || argc == 2)) {
            int64_t slot = fletllvm_map_find(map, args[0], status);
            froglet_move(out, slot >= 0 ? fletllvm_map_value(map, slot) : argc == 2 ? froglet_retain(args[1]) : froglet_null());
        } else if (id == FLETLLVM_M_set && argc == 2) {
            fletllvm_map_set(map, args[0], args[1], status);
            froglet_assign(out, args[1]);
        } else if (id == FLETLLVM_M_remove && argc == 1) {
            froglet_move(out, froglet_from_bool(froglet_map_remove(map, fletllvm_map_find(map, args[0], status))));
        } else if (id == FLETLLVM_M_clear && argc == 0) {
            froglet_map_clear(map);
            froglet_move(out, froglet_null());
        } else if ((id == FLETLLVM_M_keys || id == FLETLLVM_M_values) && argc == 0) {
            FrogletValue res = froglet_list_new(&fletllvm_any_list_def, map->count, status);
            if (!froglet_failed(status)) {
                FrogletList *l = froglet_as_list(res);
                for (int64_t i = 0; i < map->count; i++) {
                    int64_t slot = froglet_map_iteration_slot(map, i);
                    ((FrogletValue *)l->items)[i] = id == FLETLLVM_M_keys ? fletllvm_map_key(map, slot) : fletllvm_map_value(map, slot);
                }
                l->count = map->count;
            }
            froglet_move(out, res);
        } else {
            fletllvm_fail_member(status, receiver, "method", m);
        }
        return;
    }
    /* Set methods */
    if (receiver->kind == FROGLET_SET) {
        FrogletMap *set = froglet_as_map(*receiver);
        if (id == FLETLLVM_M_add && argc == 1) {
            int64_t before = set->count;
            fletllvm_map_store(set, args[0], status);
            /* An added element moves the version (FletSet.Add); one already there does not. */
            if (set->count > before)
                froglet_map_touch(set);
            froglet_move(out, froglet_from_bool(set->count > before));
        } else if (id == FLETLLVM_M_contains && argc == 1) {
            froglet_move(out, froglet_from_bool(fletllvm_map_find(set, args[0], status) >= 0));
        } else if (id == FLETLLVM_M_remove && argc == 1) {
            froglet_move(out, froglet_from_bool(froglet_map_remove(set, fletllvm_map_find(set, args[0], status))));
        } else if (id == FLETLLVM_M_clear && argc == 0) {
            froglet_map_clear(set);
            froglet_move(out, froglet_null());
        } else {
            fletllvm_fail_member(status, receiver, "method", m);
        }
        return;
    }
    if (receiver->kind == FROGLET_PRIORITY_QUEUE || receiver->kind == FROGLET_PERSISTENT_LIST || receiver->kind == FROGLET_PERSISTENT_MAP ||
            receiver->kind == FROGLET_SLOT_MAP) {
        bool known = receiver->kind == FROGLET_PRIORITY_QUEUE ? fletllvm_queue_method(receiver, m, args, argc, out, status)
            : receiver->kind == FROGLET_PERSISTENT_LIST ? fletllvm_vector_method(receiver, m, args, argc, out, status)
            : receiver->kind == FROGLET_PERSISTENT_MAP ? fletllvm_champ_method(receiver, m, args, argc, out, status)
            : fletllvm_slots_method(receiver, m, args, argc, out, status);
        if (!known) {
            fletllvm_fail_member(status, receiver, "method", m);
        }
        return;
    }
    /* Deque methods: the C runtime's, as a gradual collection reaches them (pushBack, pushFront, popFront, popBack,
       clear). */
    if (receiver->kind == FROGLET_DEQUE) {
        froglet_move(out, froglet_dynamic_method(*receiver, m, args, argc, "The Deque has no method of that name.", status));
        return;
    }
    /* Future methods, as the virtual machine has them: then, detach and cancel. */
    if (froglet_is_future(*receiver)) {
        if (id == FLETLLVM_M_detach && argc == 0) {
            froglet_move(out, froglet_null());
        } else if (id == FLETLLVM_M_cancel && argc == 0) {
            froglet_move(out, froglet_from_bool(froglet_future_cancel(*receiver, status)));
        } else if (id == FLETLLVM_M_then && argc == 1) {
            froglet_future_then(*receiver, args[0], status);
            froglet_move(out, froglet_null());
        } else {
            fletllvm_fail_member(status, receiver, "method", m);
        }
        return;
    }
    /* Numeric toFixed */
    if ((receiver->kind == FROGLET_INTEGER || receiver->kind == FROGLET_FLOAT) && id == FLETLLVM_M_toFixed && argc == 1) {
        if (FLETLLVM_TAKES_INT(0, "expects a digit count from 0 to 20."))
            froglet_move(out, froglet_text_to_fixed_value(*receiver, froglet_as_i64(args[0]), status));
        return;
    }
    fletllvm_fail_member(status, receiver, "method", m);
}

static inline __attribute__((always_inline)) void fletllvm_method(FletLlvmModule *mod, const FrogletValue *receiver, const char *m,
    uint8_t id, FrogletValue *args, int32_t argc, FrogletValue *out, FrogletStatus *status) {
    if (FROGLET_IS_FAMILY_KIND(receiver->kind))
        fletllvm_family_of(receiver->kind)->method(mod, receiver, m, id, args, argc, out, status);
    else
        fletllvm_method_known(mod, receiver, m, id, args, argc, out, status);
}

/* A method of a value of any kind, another language's too, by its name after FLETLLVM_BY_NAME: in a program that calls one. */
void fletllvm_call_by_name(FletLlvmModule *mod, const FrogletValue *receiver, int32_t name_const_idx,
    FrogletValue *args, int32_t argc, FrogletValue *out, FrogletStatus *status) {
    const char *m = fletllvm_const_cstr(mod, name_const_idx);
    if (m == NULL) {
        froglet_fail(status, "FLET2005", "Invalid native method name.");
        return;
    }
    if (flet_dynamic_call(mod, receiver, ++m, args, argc, out, status))
        return;
#ifdef FLETLLVM_PAGE
    if (fletllvm_gl_class_of(receiver) != NULL) {
        fletllvm_gl_member(receiver, m, args, argc, out, status);
        return;
    }
#endif
    uint8_t id = fletllvm_method_id(mod, name_const_idx, m);
    if (id == FLETLLVM_M_OTHER)
        fletllvm_fail_saying(status, "FLET2005", "A value of type '%s' has no method '%.*s'.", fletllvm_runtime_type_name(mod, receiver),
            (int)strcspn(m, "\t"), m);
    else
        fletllvm_method(mod, receiver, m, id, args, argc, out, status);
}

void fletllvm_call_native_method(FletLlvmModule *mod, const FrogletValue *receiver, int32_t name_const_idx,
    FrogletValue *args, int32_t argc, FrogletValue *out, FrogletStatus *status) {
    const char *m = fletllvm_const_cstr(mod, name_const_idx);
#if defined(FROGLET_SHORT_CELLS)
    if (m == NULL)
        froglet_fail(status, "FLET2005", "Invalid native method name.");
    else
        fletllvm_method(mod, receiver, m, FLETLLVM_M_OTHER, args, argc, out, status); /* the same: a name that has no number */
#else
    if (m == NULL || m[0] == FLETLLVM_BY_NAME)
        fletllvm_call_by_name(mod, receiver, name_const_idx, args, argc, out, status);
    else
        fletllvm_method(mod, receiver, m, fletllvm_method_id(mod, name_const_idx, m), args, argc, out, status);
#endif
}

/* Each method's own function, which the code calls for a name it knows (FullWriter.methodSymbol). */
#define X(NAME) \
    void fletllvm_method_##NAME(FletLlvmModule *mod, const FrogletValue *receiver, int32_t name_const_idx, FrogletValue *args, int32_t argc, \
        FrogletValue *out, FrogletStatus *status) { \
        (void)name_const_idx; \
        fletllvm_method(mod, receiver, #NAME, FLETLLVM_M_##NAME, args, argc, out, status); \
    }
FLETLLVM_METHOD_NAMES(X)
#undef X

/* The same for the properties (FullWriter.propertySymbol). */
#define X(NAME) \
    void fletllvm_property_##NAME(FletLlvmModule *mod, const FrogletValue *receiver, int32_t name_const_idx, FrogletValue *out, FrogletStatus *status) { \
        (void)mod; \
        (void)name_const_idx; \
        if (FROGLET_IS_FAMILY_KIND(receiver->kind)) \
            fletllvm_family_of(receiver->kind)->property(receiver, #NAME, out, status); \
        else \
            fletllvm_property_known(receiver, #NAME, out, status); \
    }
X(length) X(isEmpty) X(first) X(last) X(count) X(utf8Length) X(code) X(message)
#undef X

/* Each family's own functions, where the kind is known. */
#define FLETLLVM_FAMILY(NAME, KIND, EQUAL, HASH) \
    static void fletllvm_family_##NAME##_index(const FrogletValue *container, const FrogletValue *index, FrogletValue *out, FrogletStatus *status) { \
        FrogletValue known = *container; \
        known.kind = KIND; \
        fletllvm_index_known(&known, index, out, status); \
    } \
    static void fletllvm_family_##NAME##_set_index(const FrogletValue *container, const FrogletValue *index, const FrogletValue *val, FrogletStatus *status) { \
        FrogletValue known = *container; \
        known.kind = KIND; \
        fletllvm_set_index_known(&known, index, val, status); \
    } \
    static void fletllvm_family_##NAME##_property(const FrogletValue *receiver, const char *prop, FrogletValue *out, FrogletStatus *status) { \
        FrogletValue known = *receiver; \
        known.kind = KIND; \
        fletllvm_property_known(&known, prop, out, status); \
    } \
    static void fletllvm_family_##NAME##_method(FletLlvmModule *mod, const FrogletValue *receiver, const char *m, uint8_t id, FrogletValue *args, \
        int32_t argc, FrogletValue *out, FrogletStatus *status) { \
        FrogletValue known = *receiver; \
        known.kind = KIND; \
        fletllvm_method_known(mod, &known, m, id, args, argc, out, status); \
    } \
    static bool fletllvm_family_##NAME##_iterable(const FrogletValue *container, int64_t *count, int64_t *version) { \
        FrogletValue known = *container; \
        known.kind = KIND; \
        return fletllvm_iterable_known(&known, count, version); \
    } \
    static void fletllvm_family_##NAME##_item(const FrogletValue *container, const FrogletValue *index, const FrogletValue *version, FrogletValue *out, \
        FrogletStatus *status) { \
        FrogletValue known = *container; \
        known.kind = KIND; \
        fletllvm_item_known(&known, index, version, out, status); \
    } \
    static void fletllvm_family_##NAME##_value(const FrogletValue *container, const FrogletValue *index, const FrogletValue *version, FrogletValue *out, \
        FrogletStatus *status) { \
        FrogletValue known = *container; \
        known.kind = KIND; \
        fletllvm_value_known(&known, index, version, out, status); \
    } \
    static const FletLlvmFamily fletllvm_family_##NAME = { fletllvm_family_##NAME##_index, fletllvm_family_##NAME##_set_index, \
        fletllvm_family_##NAME##_property, fletllvm_family_##NAME##_method, fletllvm_family_##NAME##_iterable, fletllvm_family_##NAME##_item, \
        fletllvm_family_##NAME##_value, EQUAL, HASH };
FLETLLVM_FAMILY(deque, FROGLET_DEQUE, NULL, NULL)
FLETLLVM_FAMILY(queue, FROGLET_PRIORITY_QUEUE, NULL, NULL)
FLETLLVM_FAMILY(sorted_set, FROGLET_SORTED_SET, NULL, NULL)
FLETLLVM_FAMILY(sorted_map, FROGLET_SORTED_MAP, NULL, NULL)
FLETLLVM_FAMILY(slots, FROGLET_SLOT_MAP, NULL, NULL)
FLETLLVM_FAMILY(vector, FROGLET_PERSISTENT_LIST, fletllvm_vector_equal, fletllvm_vector_hash)
FLETLLVM_FAMILY(champ, FROGLET_PERSISTENT_MAP, fletllvm_champ_equal, fletllvm_champ_hash)

void fletllvm_list_add(FletLlvmModule *mod, const FrogletValue *receiver, int32_t name_const_idx,
    FrogletValue *args, int32_t argc, FrogletValue *out, FrogletStatus *status) {
    if (receiver->kind == FROGLET_LIST && argc == 1) {
        fletllvm_list_append_val(froglet_as_list(*receiver), args[0], status);
        froglet_move(out, froglet_null());
        return;
    }
    fletllvm_method_add(mod, receiver, name_const_idx, args, argc, out, status);
}

/* The lists whose elements are being added, the innermost first. */
typedef struct FletLlvmOpenList {
    const FrogletList *list;
    const struct FletLlvmOpenList *outer;
} FletLlvmOpenList;

/* FletList.TryAppendChildren: null adds nothing, a List its elements, at any depth; one that holds itself is refused. */
static bool fletllvm_add_children(FrogletList *to, FrogletValue value, const FletLlvmOpenList *outer, FrogletStatus *status) {
    if (value.kind == FROGLET_NULL)
        return true;
    if (value.kind != FROGLET_LIST) {
        /* A struct is copied on its way into a list. */
        FrogletValue item = froglet_null();
        fletllvm_val_copy(fletllvm_active_mod, &value, &item, status);
        bool added = !froglet_failed(status) && fletllvm_list_append_val(to, item, status);
        froglet_release(&item);
        return added;
    }
    FletLlvmOpenList open = { froglet_as_list(value), outer };
    for (const FletLlvmOpenList *o = outer; o != NULL; o = o->outer) {
        if (o->list == open.list) {
            froglet_fail(status, "FLET2027", "A cyclic List cannot be flattened as children.");
            return false;
        }
    }
    for (int64_t i = 0; i < open.list->count; i++) {
        const char *at = (const char *)open.list->items + (size_t)i * open.list->definition->element_size;
        if (!fletllvm_add_children(to, froglet_element_boxed(open.list->definition, at), &open, status))
            return false;
    }
    return true;
}

/* AppendChildren: what a statement of the block after a call gives, added to the call's `children`. */
void fletllvm_append_children(const FrogletValue *parent, const FrogletValue *child, FrogletStatus *status) {
    if (parent->kind != FROGLET_LIST) {
        froglet_fail(status, "FLET9020", "Child accumulator must be a List.");
        return;
    }
    fletllvm_add_children(froglet_as_list(*parent), *child, NULL, status);
}

void fletllvm_future_create(FrogletValue *out, FrogletStatus *status) {
    froglet_move(out, froglet_future_new(status));
}

void fletllvm_future_complete(const FrogletValue *future, const FrogletValue *val, FrogletStatus *status) {
    froglet_future_complete(*future, *val, status);
}

void fletllvm_future_completed(const FrogletValue *val, int32_t is_err, FrogletValue *out, FrogletStatus *status) {
    froglet_move(out, froglet_future_completed(*val, is_err != 0, status));
}

void fletllvm_future_waits(const FrogletValue *future, const FrogletValue *what, int32_t how, FrogletValue *out, FrogletStatus *status) {
    (void)status;
    froglet_future_waits(*future, *what, how == 2);
    froglet_move(out, froglet_retain(*future));
}

void fletllvm_future_then(FletLlvmModule *mod, const FrogletValue *future, const FrogletValue *cb, FrogletStatus *status) {
    fletllvm_active_mod = mod;
    froglet_future_then(*future, *cb, status);
}

void fletllvm_future_await(FletLlvmModule *mod, const FrogletValue *future, const FrogletValue *cb, const FrogletValue *task, FrogletStatus *status) {
    fletllvm_active_mod = mod;
    froglet_future_await(*future, *cb, *task, status);
}

/* ── Extern functions ────────────────────────────────────────────────────────────────────────────────────── */

/* The call of a function of a native library, as the virtual machine makes it (Froglet/Runtime/FletExternCalls.cs) and
 * with its errors: the function is looked up at the first call, so that a library or a symbol that is missing is an
 * error of that call only, tried again at the next one. What crosses is said by letters (ExternDef in
 * Tools/FletLlvm/Bytecode/Module.flet); the call itself is made by the program's extern file. */

/* errno, and on Windows GetLastError: a program reads them with another extern, so what the runtime does around a call
 * must leave them as the function did. */
typedef struct FletLlvmLastError {
    int number;
#ifdef _WIN32
    DWORD system;
#endif
} FletLlvmLastError;

static FletLlvmLastError fletllvm_last_error(void) {
    FletLlvmLastError last;
#ifdef _WIN32
    last.system = GetLastError();
#endif
    last.number = errno;
    return last;
}

static void fletllvm_set_last_error(FletLlvmLastError last) {
    errno = last.number;
#ifdef _WIN32
    SetLastError(last.system);
#endif
}

/* "Extern function '<name>'", then the message. */
FROGLET_SMALL static void fletllvm_fail_extern(FrogletStatus *status, const char *code, const FletLlvmExtern *function, const char *format, ...) {
    FletLlvmText message = { NULL, 0 };
    fletllvm_say(&message, "Extern function '%s'", function->name);
    va_list values;
    va_start(values, format);
    fletllvm_say_list(&message, format, values);
    va_end(values);
    fletllvm_fail_with(status, code, message.text);
}

/* A library that was loaded, by the name it was asked for, and never unloaded. */
typedef struct FletLlvmLibrary {
    const char *name;
    void *handle;
    struct FletLlvmLibrary *next;
} FletLlvmLibrary;

static FletLlvmLibrary *fletllvm_libraries;

/* What a library's name becomes, in the order tried (FletNativeLibraries.PlatformFileNames). */
static const char *const fletllvm_library_names[][2] = {
#if defined(_WIN32)
    { "", ".dll" }, { "lib", ".dll" }
#elif defined(__APPLE__)
    { "lib", ".dylib" }, { "", ".dylib" }, { "lib", ".so" }
#else
    { "lib", ".so" }, { "", ".so" }
#endif
};

static void *fletllvm_open_library(const char *file) {
#ifdef _WIN32
    wchar_t *wide = froglet_win_to_wide(file);
    bool rooted = file[0] == '\\' || file[0] == '/' || (file[0] != '\0' && file[1] == ':');
    HMODULE module = NULL;
    if (wide != NULL && rooted) {
        module = LoadLibraryExW(wide, NULL, LOAD_WITH_ALTERED_SEARCH_PATH);
    } else if (wide != NULL) {
        /* The program's folder, Windows' own, then PATH's; not the current one, where anybody may have put a file of that name. */
        module = LoadLibraryExW(wide, NULL, LOAD_LIBRARY_SEARCH_DEFAULT_DIRS);
        wchar_t found[1024];
        const wchar_t *path = _wgetenv(L"PATH");
        DWORD length = module == NULL && path != NULL ? SearchPathW(path, wide, NULL, 1024, found, NULL) : 0;
        if (length > 0 && length < 1024)
            module = LoadLibraryExW(found, NULL, LOAD_WITH_ALTERED_SEARCH_PATH);
    }
    free(wide);
    return (void *)module;
#else
    return dlopen(file, RTLD_LAZY | RTLD_LOCAL);
#endif
}

/* Why the system refused a file that is there, made for another processor for one; NULL when it is not there. */
static const char *fletllvm_refused(const char *file) {
#ifdef _WIN32
    (void)file;
    return NULL;
#else
    const char *why = dlerror();
    return access(file, F_OK) == 0 && why != NULL ? why : NULL;
#endif
}

/* The folder of the program, or of the library, this runtime is in: "" when it is not known. */
static const char *fletllvm_own_folder(void) {
    static char folder[4096];
    static bool known;
    if (__atomic_load_n(&known, __ATOMIC_ACQUIRE))
        return folder;
    char path[sizeof folder] = "";
#ifdef _WIN32
    HMODULE module = NULL;
    wchar_t wide[2048];
    DWORD length = 0;
    if (GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
            (LPCWSTR)(void *)&fletllvm_own_folder, &module))
        length = GetModuleFileNameW(module, wide, 2048);
    if (length > 0 && length < 2048)
        WideCharToMultiByte(CP_UTF8, 0, wide, -1, path, (int)sizeof path - 1, NULL, NULL);
#else
    Dl_info image;
    if (dladdr((const void *)&fletllvm_library_names, &image) != 0 && image.dli_fname != NULL && image.dli_fname[0] == '/' &&
        strlen(image.dli_fname) < sizeof path)
        strcpy(path, image.dli_fname);
#ifdef __linux__
    if (path[0] == '\0') {
        ssize_t length = readlink("/proc/self/exe", path, sizeof path - 1);
        path[length > 0 ? length : 0] = '\0';
    }
#endif
#endif
    size_t end = strlen(path);
    while (end > 0 && path[end - 1] != '/' && path[end - 1] != '\\')
        end--;
    path[end > 1 ? end - 1 : end] = '\0';
    /* Two threads write the same bytes. */
    memcpy(folder, path, strlen(path) + 1);
    __atomic_store_n(&known, true, __ATOMIC_RELEASE);
    return folder;
}

/* Loads the file <folder>/<before><name><after>, else adds it to those tried. */
static void *fletllvm_try_library(FletLlvmText *tried, const char *folder, const char *before, const char *name, const char *after) {
    FletLlvmText file = { NULL, 0 };
    if (folder != NULL) {
        size_t length = strlen(folder);
        bool ended = length > 0 && (folder[length - 1] == '/' || folder[length - 1] == '\\');
#ifdef _WIN32
        fletllvm_say(&file, "%s%s", folder, ended ? "" : "\\");
#else
        fletllvm_say(&file, "%s%s", folder, ended ? "" : "/");
#endif
    }
    fletllvm_say(&file, "%s%s%s", before, name, after);
    void *handle = file.text != NULL ? fletllvm_open_library(file.text) : NULL;
    if (handle == NULL && file.text != NULL) {
        const char *why = fletllvm_refused(file.text);
        fletllvm_say(tried, "%s'%s'%s%s%s", tried->length > 0 ? ", " : "", file.text, why != NULL ? " (which is there: " : "", why != NULL ? why : "",
            why != NULL ? ")" : "");
    }
    free(file.text);
    return handle;
}

#ifdef _WIN32
/* The DLLs MinGW names after their version, lib<name>-<digits>.dll, in one folder, the highest first. */
static void *fletllvm_try_versions(FletLlvmText *tried, const char *folder, const char *name) {
    enum { most = 16, digits = 24 };
    char versions[most][digits];
    int count = 0;
    FletLlvmText pattern = { NULL, 0 };
    fletllvm_say(&pattern, "%s\\lib%s-*.dll", folder, name);
    wchar_t *wide = pattern.text != NULL ? froglet_win_to_wide(pattern.text) : NULL;
    free(pattern.text);
    if (wide == NULL)
        return NULL;
    WIN32_FIND_DATAW found;
    HANDLE search = FindFirstFileW(wide, &found);
    free(wide);
    if (search == INVALID_HANDLE_VALUE)
        return NULL;
    size_t start = strlen(name) + 4;
    do {
        size_t length = wcslen(found.cFileName);
        if (length <= start + 4 || length - start - 4 >= digits || count == most)
            continue;
        size_t size = length - start - 4;
        bool number = true;
        for (size_t k = 0; k < size; k++) {
            wchar_t unit = found.cFileName[start + k];
            number = number && unit >= L'0' && unit <= L'9';
            versions[count][k] = (char)unit;
        }
        versions[count][size] = '\0';
        if (number)
            count++;
    } while (FindNextFileW(search, &found));
    FindClose(search);
    void *handle = NULL;
    while (count > 0 && handle == NULL) {
        int best = 0;
        for (int k = 1; k < count; k++) {
            const char *a = versions[k] + strspn(versions[k], "0");
            const char *b = versions[best] + strspn(versions[best], "0");
            if (strlen(a) != strlen(b) ? strlen(a) > strlen(b) : strcmp(a, b) > 0)
                best = k;
        }
        FletLlvmText after = { NULL, 0 };
        fletllvm_say(&after, "-%s.dll", versions[best]);
        if (after.text != NULL)
            handle = fletllvm_try_library(tried, folder, "lib", name, after.text);
        free(after.text);
        memmove(versions[best], versions[--count], digits);
    }
    return handle;
}

static void *fletllvm_try_windows_names(FletLlvmText *tried, const char *folder, const char *name) {
    void *handle = folder != NULL ? fletllvm_try_versions(tried, folder, name) : NULL;
    const char *path = getenv("PATH");
    while (handle == NULL && path != NULL && *path != '\0') {
        size_t length = strcspn(path, ";");
        char *entry = length > 0 ? (char *)malloc(length + 1) : NULL;
        if (entry != NULL) {
            memcpy(entry, path, length);
            entry[length] = '\0';
            handle = fletllvm_try_versions(tried, entry, name);
            free(entry);
        }
        path += length + (path[length] == ';' ? 1 : 0);
    }
    /* zlib's own name follows neither convention. */
    return handle == NULL && strcmp(name, "z") == 0 ? fletllvm_try_library(tried, NULL, "", "zlib1", ".dll") : handle;
}
#endif

/* An exported program and its declared native libraries travel together. Resolve only the exact file
 * beside this executable, including when a launcher starts the program from another directory. */
static const char *fletllvm_placed_path(const char *file, char *path, size_t capacity) {
    static const char prefix[] = "@frog-executable/";
    if (strncmp(file, prefix, sizeof prefix - 1) != 0) return file;
    const char *base = file + sizeof prefix - 1;
    const char *folder = fletllvm_own_folder();
    if (!folder[0] || !base[0] || strchr(base, '/') || strchr(base, '\\') ||
        !strcmp(base, ".") || !strcmp(base, "..")) return NULL;
    int count = snprintf(path, capacity, "%s/%s", folder, base);
    return count < 0 || (size_t)count >= capacity ? NULL : path;
}

/* The library of an extern (FletNativeLibraries.GetCandidates): the file it names; the C library, the program's own when
 * it has not its usual name; else the names of the system's convention beside the source, beside the program, then where the
 * system looks. */
static void *fletllvm_find_library(const FletLlvmExtern *function, FletLlvmText *tried) {
    if (function->file != NULL) {
        char path[8192];
        const char *placed = fletllvm_placed_path(function->file, path, sizeof path);
        return placed ? fletllvm_try_library(tried, NULL, "", placed, "") : NULL;
    }
    if (strcmp(function->library, "c") == 0 || strcmp(function->library, "m") == 0) {
#if defined(_WIN32)
        return fletllvm_try_library(tried, NULL, "", "ucrtbase", ".dll");
#elif defined(__APPLE__)
        return fletllvm_try_library(tried, NULL, "", "/usr/lib/libSystem.B.dylib", "");
#else
        void *own = fletllvm_try_library(tried, NULL, "lib", function->library, ".so.6");
        return own != NULL ? own : dlopen(NULL, RTLD_LAZY);
#endif
    }
    size_t names = sizeof fletllvm_library_names / sizeof fletllvm_library_names[0];
    void *handle = NULL;
    for (size_t k = 0; function->folder != NULL && handle == NULL && k < names; k++)
        handle = fletllvm_try_library(tried, function->folder, fletllvm_library_names[k][0], function->library, fletllvm_library_names[k][1]);
    /* A program and its library that moved together. */
    const char *own = fletllvm_own_folder();
    for (size_t k = 0; own[0] != '\0' && (function->folder == NULL || strcmp(own, function->folder) != 0) && handle == NULL && k < names; k++)
        handle = fletllvm_try_library(tried, own, fletllvm_library_names[k][0], function->library, fletllvm_library_names[k][1]);
#ifdef __APPLE__
    /* Not by its name alone: dlopen would look in the current folder too, where anybody may have put a file of that name. */
    static const char *const places[] = { "/usr/lib", "/opt/homebrew/lib", "/usr/local/lib" };
    for (size_t k = 0; handle == NULL && k < sizeof places / sizeof places[0]; k++)
        handle = fletllvm_try_library(tried, places[k], "lib", function->library, ".dylib");
#else
    for (size_t k = 0; handle == NULL && k < names; k++)
        handle = fletllvm_try_library(tried, NULL, fletllvm_library_names[k][0], function->library, fletllvm_library_names[k][1]);
#endif
#ifdef _WIN32
    if (handle == NULL)
        handle = fletllvm_try_windows_names(tried, function->folder, function->library);
#endif
    return handle;
}

/* The extern's library, loaded once for the program; a failure, FLET3102, says every file tried. */
static void *fletllvm_library_of(const FletLlvmExtern *function, FrogletStatus *status) {
    const char *name = function->file != NULL ? function->file : function->library;
    for (FletLlvmLibrary *known = __atomic_load_n(&fletllvm_libraries, __ATOMIC_ACQUIRE); known != NULL; known = known->next) {
        if (strcmp(known->name, name) == 0)
            return known->handle;
    }
    FletLlvmText tried = { NULL, 0 };
    void *handle = fletllvm_find_library(function, &tried);
    if (handle == NULL)
        fletllvm_fail_extern(status, "FLET3102", function, ": Native library '%s' could not be loaded: tried %s.",
            function->library, tried.text != NULL ? tried.text : "");
    free(tried.text);
    FletLlvmLibrary *entry = handle != NULL ? (FletLlvmLibrary *)malloc(sizeof *entry) : NULL;
    if (entry != NULL) {
        entry->name = name;
        entry->handle = handle;
        entry->next = __atomic_load_n(&fletllvm_libraries, __ATOMIC_RELAXED);
        while (!__atomic_compare_exchange_n(&fletllvm_libraries, &entry->next, entry, false, __ATOMIC_RELEASE, __ATOMIC_RELAXED)) {}
    }
    return handle;
}

static void *fletllvm_symbol_of(const FletLlvmExtern *function, void *library, const char *symbol) {
#ifdef _WIN32
    void *found = (void *)GetProcAddress((HMODULE)library, symbol);
    /* The C runtime exports these POSIX functions with an underscore before their name, and the same signature. */
    static const char *const underscored[] = { "access", "chdir", "close", "dup", "dup2", "fdopen", "fileno", "getpid",
        "isatty", "putenv", "rmdir", "strdup", "stricmp", "strnicmp", "strlwr", "strupr", "umask", "unlink", "wcsdup",
        "j0", "j1", "jn", "y0", "y1", "yn" };
    if (found == NULL && (strcmp(function->library, "c") == 0 || strcmp(function->library, "m") == 0)) {
        for (size_t k = 0; k < sizeof underscored / sizeof underscored[0]; k++) {
            if (strcmp(symbol, underscored[k]) == 0) {
                char name[16];
                snprintf(name, sizeof name, "_%s", symbol);
                return (void *)GetProcAddress((HMODULE)library, name);
            }
        }
    }
    return found;
#else
    (void)function;
    return dlsym(library, symbol);
#endif
}

/* Whether what was loaded for a library the project places is the file it gives: DYLD_LIBRARY_PATH and LD_LIBRARY_PATH make
 * dlopen take another of the same name. */
static bool fletllvm_is_given(const FletLlvmExtern *function, void *address) {
#ifdef _WIN32
    (void)function;
    (void)address;
    return true;
#else
    Dl_info info;
    char *loaded = dladdr(address, &info) != 0 && info.dli_fname != NULL ? realpath(info.dli_fname, NULL) : NULL;
    char path[8192];
    const char *placed = fletllvm_placed_path(function->file, path, sizeof path);
    bool same = loaded != NULL && placed != NULL && strcmp(loaded, placed) == 0;
    free(loaded);
    return same;
#endif
}

/* Looks up the function, and the one that releases its String; NULL when one is missing, FLET3103. */
static void *fletllvm_bind_extern(FletLlvmExtern *function, FrogletStatus *status) {
    void *library = fletllvm_library_of(function, status);
    if (library == NULL)
        return NULL;
    void *address = fletllvm_symbol_of(function, library, function->symbol);
    if (address == NULL) {
        fletllvm_fail_extern(status, "FLET3103", function, ": Native library '%s' does not export a symbol named '%s'.",
            function->library, function->symbol);
        return NULL;
    }
    if (function->given && !fletllvm_is_given(function, address)) {
        fletllvm_fail_extern(status, "FLET3102", function, ": Native library '%s' could not be loaded: another file than '%s' came in its place.",
            function->library, function->file);
        return NULL;
    }
    if (function->release != NULL) {
        void *releaser = fletllvm_symbol_of(function, library, function->release);
        if (releaser == NULL) {
            fletllvm_fail_extern(status, "FLET3103", function, " releases its result with '%s': Native library '%s' does "
                "not export a symbol named '%s'.", function->release, function->library, function->release);
            return NULL;
        }
        __atomic_store_n(&function->releaser, releaser, __ATOMIC_RELAXED);
    }
    __atomic_store_n(&function->function, address, __ATOMIC_RELEASE);
    return address;
}

/* The integers by letter: their Froglet type, their C type and the values a Froglet Int may have for them. A UInt64
 * above INT64_MAX is no Int. */
#define FLETLLVM_C_INTEGERS(X) \
    X('a', "Int8", int8_t, INT8_MIN, INT8_MAX) X('s', "Int16", int16_t, INT16_MIN, INT16_MAX) \
    X('i', "Int32", int32_t, INT32_MIN, INT32_MAX) X('l', "Int64", int64_t, INT64_MIN, INT64_MAX) \
    X('h', "UInt8", uint8_t, 0, UINT8_MAX) X('t', "UInt16", uint16_t, 0, UINT16_MAX) \
    X('j', "UInt32", uint32_t, 0, UINT32_MAX) X('m', "UInt64", uint64_t, 0, INT64_MAX)

/* How one parameter crosses. */
typedef struct FletLlvmCrossing {
    char scalar;        /* the letter of the value, or of a list's elements; 0 for a record */
    char count;         /* the letter of a list's count; 0 for a list without */
    bool list;
    bool reference;
    bool nullable;
    const char *fields; /* a record's letters, up to the brace */
} FletLlvmCrossing;

/* Reads the parameter at `at`; where the next one starts. */
static const char *fletllvm_crossing(const char *at, FletLlvmCrossing *how) {
    memset(how, 0, sizeof *how);
    if (*at == '&') {
        how->reference = true;
        at++;
    }
    if (*at == '[') {
        how->list = true;
        how->scalar = at[1];
        how->count = how->reference ? 0 : at[2];
        return at + (how->reference ? 2 : 3);
    }
    if (*at == '{') {
        how->fields = at + 1;
        return strchr(at, '}') + 1;
    }
    if (*at == '?') {
        how->nullable = true;
        at++;
    }
    how->scalar = *at;
    return at + 1;
}

static const char *fletllvm_scalar_name(char scalar) {
    switch (scalar) {
#define X(LETTER, NAME, TYPE, LOW, HIGH) case LETTER: return NAME;
    FLETLLVM_C_INTEGERS(X)
#undef X
    case 'b': return "Bool";
    case 'f': return "Float32";
    case 'd': return "Float64";
    default: return "Pointer";
    }
}

static size_t fletllvm_scalar_width(char scalar) {
    switch (scalar) {
#define X(LETTER, NAME, TYPE, LOW, HIGH) case LETTER: return sizeof(TYPE);
    FLETLLVM_C_INTEGERS(X)
#undef X
    case 'b': return sizeof(bool);
    case 'f': return sizeof(float);
    default: return sizeof(double);
    }
}

static inline double fletllvm_real_of(FrogletValue value) {
    return value.kind == FROGLET_INTEGER ? (double)froglet_as_i64(value) : froglet_as_f64(value);
}

/* Writes a list's element or a ref's value at its C width; false when it is outside its C type. */
static inline bool fletllvm_scalar_out(char scalar, FrogletValue value, void *at) {
    int64_t whole = froglet_as_i64(value);
    double real = fletllvm_real_of(value);
    bool number = value.kind == FROGLET_INTEGER || value.kind == FROGLET_FLOAT;
    switch (scalar) {
#define X(LETTER, NAME, TYPE, LOW, HIGH) \
    case LETTER: \
        if (value.kind != FROGLET_INTEGER || whole < (LOW) || whole > (HIGH)) \
            return false; \
        *(TYPE *)at = (TYPE)whole; \
        return true;
    FLETLLVM_C_INTEGERS(X)
#undef X
    case 'b':
        *(bool *)at = froglet_as_bool(value);
        return value.kind == FROGLET_BOOL;
    case 'f':
        if (!number || !fletllvm_fits_single(real))
            return false;
        *(float *)at = (float)real;
        return true;
    default:
        *(double *)at = real;
        return number;
    }
}

/* The value the library left at `at`; false for a UInt64 that is no Int. */
static inline bool fletllvm_scalar_in(char scalar, const void *at, FrogletValue *value) {
    switch (scalar) {
#define X(LETTER, NAME, TYPE, LOW, HIGH) \
    case LETTER: \
        *value = froglet_from_i64((int64_t)*(const TYPE *)at); \
        return LETTER != 'm' || froglet_as_i64(*value) >= 0;
    FLETLLVM_C_INTEGERS(X)
#undef X
    case 'b':
        /* Any byte but 0 is true. */
        *value = froglet_from_bool(*(const uint8_t *)at != 0);
        return true;
    case 'f':
        *value = froglet_from_f64(*(const float *)at);
        return true;
    default:
        *value = froglet_from_f64(*(const double *)at);
        return true;
    }
}

/* The letters a list's elements and a record's fields have. */
#define FLETLLVM_C_SCALARS(X) X('a') X('s') X('i') X('l') X('h') X('t') X('j') X('m') X('b') X('f') X('d')

/* A list's elements at their C width; the index of the first one outside its C type, or -1. A loop for each letter, as
 * for the way back: a program that reads a socket has 64 KB go through both at every call. */
static int64_t fletllvm_elements_out(char scalar, const FrogletList *list, char *buffer) {
    if (fletllvm_holds_bytes(list)) {
        size_t width = fletllvm_scalar_width(scalar);
        for (int64_t i = 0; i < list->count; i++) {
            if (!fletllvm_scalar_out(scalar, froglet_from_i64(((const uint8_t *)list->items)[i]), buffer + (size_t)i * width))
                return i;
        }
        return -1;
    }
    const FrogletValue *items = (const FrogletValue *)list->items;
    switch (scalar) {
#define X(LETTER) \
    case LETTER: \
        for (int64_t i = 0; i < list->count; i++) { \
            if (!fletllvm_scalar_out(LETTER, items[i], buffer + (size_t)i * fletllvm_scalar_width(LETTER))) \
                return i; \
        } \
        return -1;
    FLETLLVM_C_SCALARS(X)
#undef X
    default: return -1;
    }
}

/* What the library left of a list's elements goes back in the list, which held scalars: nothing to release. */
static bool fletllvm_elements_in(char scalar, FrogletList *list, const char *buffer, int64_t count) {
    if (count > list->count)
        count = list->count;
    if (fletllvm_holds_bytes(list)) {
        size_t width = fletllvm_scalar_width(scalar);
        for (int64_t i = 0; i < count; i++) {
            FrogletValue value;
            if (!fletllvm_scalar_in(scalar, buffer + (size_t)i * width, &value))
                return false;
            ((uint8_t *)list->items)[i] = (uint8_t)froglet_as_i64(value);
        }
        return true;
    }
    FrogletValue *items = (FrogletValue *)list->items;
    switch (scalar) {
#define X(LETTER) \
    case LETTER: \
        for (int64_t i = 0; i < count; i++) { \
            FrogletValue value; \
            if (!fletllvm_scalar_in(LETTER, buffer + (size_t)i * fletllvm_scalar_width(LETTER), &value)) \
                return false; \
            items[i] = value; \
        } \
        return true;
    FLETLLVM_C_SCALARS(X)
#undef X
    default: return true;
    }
}

/* An argument, from its contract to what the library left. */
typedef struct FletLlvmLent {
    FletLlvmCrossing how;
    FrogletValue value; /* what was given; for a ref what its variable holds, counted, and then what goes back to it */
    FletLlvmSlot cell;  /* where a ref scalar or pointer is lent; for a list, where its elements are */
    void *buffer;       /* a String's or a list's C copy */
    int64_t count;      /* of a list's elements lent */
} FletLlvmLent;

/* Whether a value meets a parameter's contract, as the virtual machine holds the arguments of a function it enters to
 * it (IsRuntimeValueAssignableTo). Nothing else does natively, and C reads what it is given as the type declared. */
static bool fletllvm_accepts(const FletLlvmModule *mod, const FletLlvmCrossing *how, int32_t record, FrogletValue value) {
    FletLlvmSlot crossed;
    if (how->fields != NULL)
        return value.kind == FROGLET_RECORD && record >= 0 && record < mod->record_count &&
            froglet_definition_of(froglet_as_record(value)) == &mod->records[record].rt_def;
    if (how->list)
        return value.kind == FROGLET_LIST;
    if (value.kind == FROGLET_NULL)
        return how->nullable;
    if (how->scalar == 'p')
        return value.kind == FROGLET_INTEGER;
    if (how->scalar == 'z')
        return value.kind == FROGLET_STRING;
    return fletllvm_scalar_out(how->scalar, value, &crossed);
}

/* Takes an argument, whose parameter is written at `at`, when it meets its contract; where the next parameter starts. */
static const char *fletllvm_take(FletLlvmModule *mod, const FletLlvmParameter *parameter, const char *at, const FrogletValue *given, FletLlvmLent *lent, FrogletStatus *status) {
    memset(lent, 0, sizeof *lent);
    at = fletllvm_crossing(at, &lent->how);
    bool reference = given->kind == FROGLET_OBJECT && froglet_class_of(froglet_as_object(*given)) == &fletllvm_ref_class_def;
    if (reference != lent->how.reference) {
        fletllvm_fail_saying(status, "FLET2007", "Parameter '%s' %s a ref argument.", parameter->name, reference ? "does not accept" : "requires");
        return at;
    }
    if (reference)
        fletllvm_ref_load(mod, given, &lent->value, status);
    else
        lent->value = *given;
    if (!froglet_failed(status) && !fletllvm_accepts(mod, &lent->how, parameter->record, lent->value))
        fletllvm_fail_saying(status, "FLET2005", "Parameter '%s' expects '%s', but received '%s'.", parameter->name, parameter->type,
            fletllvm_runtime_type_name(mod, &lent->value));
    return at;
}

FROGLET_SMALL static void fletllvm_fail_misfit(FrogletStatus *status, const FletLlvmExtern *function, char scalar, int64_t index, FrogletValue value) {
    char *text = fletllvm_display(value);
    fletllvm_fail_extern(status, "FLET2005", function, " was given a 'List<%s>' whose element %lld is %s, outside its C type.",
        fletllvm_scalar_name(scalar), (long long)index, text != NULL ? text : "?");
    free(text);
}

static void fletllvm_lend_list(const FletLlvmExtern *function, FletLlvmLent *all, int32_t index, FletLlvmSlot *slot, FrogletStatus *status) {
    FletLlvmLent *lent = &all[index];
    const FletLlvmCrossing *how = &lent->how;
    FrogletList *list = froglet_as_list(lent->value);
    int64_t most = INT64_MAX;
    const char *count_type = "size_t";
    switch (how->count) {
#define X(LETTER, NAME, TYPE, LOW, HIGH) case LETTER: most = (int64_t)(HIGH); count_type = #TYPE; break;
    FLETLLVM_C_INTEGERS(X)
#undef X
    default: break;
    }
    if (list->count > most) {
        fletllvm_fail_extern(status, "FLET2005", function, " was given a 'List<%s>' of %lld elements, more than its count, a '%s', can hold.",
            fletllvm_scalar_name(how->scalar), (long long)list->count, count_type);
        return;
    }
    slot[0].address = NULL;
    if (how->count != 0)
        slot[1].whole = list->count;
    if (list->count == 0)
        return;
    /* A list given twice, to be read and to be written, is one array for the library too. */
    for (int32_t k = 0; k < index && slot[0].address == NULL; k++) {
        if (all[k].how.list && all[k].how.scalar == how->scalar && froglet_as_list(all[k].value) == list)
            slot[0].address = all[k].cell.address;
    }
    if (slot[0].address == NULL && how->scalar == 'h' && fletllvm_holds_bytes(list))
        slot[0].address = list->items;
    if (slot[0].address == NULL) {
        lent->buffer = malloc((size_t)list->count * fletllvm_scalar_width(how->scalar));
        if (lent->buffer == NULL) {
            froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A List could not be copied for a native function.");
            return;
        }
        int64_t misfit = fletllvm_elements_out(how->scalar, list, (char *)lent->buffer);
        if (misfit >= 0)
            fletllvm_fail_misfit(status, function, how->scalar, misfit, fletllvm_holds_bytes(list)
                ? froglet_from_i64(((const uint8_t *)list->items)[misfit]) : ((const FrogletValue *)list->items)[misfit]);
        slot[0].address = lent->buffer;
        lent->count = list->count;
    }
    lent->cell = slot[0];
}

static void *fletllvm_lend_text(const FletLlvmExtern *function, FrogletValue value, FrogletStatus *status) {
    const FrogletString *text = froglet_as_text(value);
    if (froglet_os_string_has_nul(text)) {
        fletllvm_fail_extern(status, "FLET2005", function, " was given a String containing U+0000, which a C string cannot hold; "
            "pass the bytes as a List<UInt8> instead.");
        return NULL;
    }
    char *bytes = froglet_text_to_cstr(text);
    if (bytes == NULL)
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A String could not be converted for a native function.");
    return bytes;
}

static void fletllvm_to_slot(char scalar, FrogletValue value, FletLlvmSlot *slot) {
    if (scalar == 'f')
        slot->single = (float)fletllvm_real_of(value);
    else if (scalar == 'd')
        slot->real = fletllvm_real_of(value);
    else if (scalar == 'p')
        slot->address = value.kind == FROGLET_NULL ? NULL : (void *)(intptr_t)froglet_as_i64(value);
    else
        slot->whole = froglet_as_i64(value);
}

/* A record's fields, each in its slot; how many. Each was held to its type when the record was made; again here, where
 * C would cut one that is not of it. */
static int32_t fletllvm_lend_record(FletLlvmModule *mod, const FletLlvmRecordDesc *definition, const FletLlvmLent *lent, FletLlvmSlot *slot, FrogletStatus *status) {
    const FrogletRecord *record = froglet_as_record(lent->value);
    const char *letters = lent->how.fields;
    int32_t count = 0;
    for (; letters[count] != '}'; count++) {
        FletLlvmSlot crossed;
        FrogletValue field = froglet_record_part(record, count);
        if (!fletllvm_scalar_out(letters[count], field, &crossed)) {
            fletllvm_fail_saying(status, "FLET2005", "Record field '%s.%s' expects '%s', but found '%s'.", definition->name,
                definition->field_names[count], definition->field_types[count], fletllvm_runtime_type_name(mod, &field));
            return count;
        }
        fletllvm_to_slot(letters[count], field, &slot[count]);
    }
    return count;
}

/* An argument that met its contract, in its slots; the slot after them. */
static FletLlvmSlot *fletllvm_lend(FletLlvmModule *mod, const FletLlvmExtern *function, FletLlvmLent *all, int32_t index, FletLlvmSlot *slot, FrogletStatus *status) {
    FletLlvmLent *lent = &all[index];
    const FletLlvmCrossing *how = &lent->how;
    if (how->fields != NULL)
        return slot + fletllvm_lend_record(mod, &mod->records[function->takes[index].record], lent, slot, status);
    if (how->list) {
        fletllvm_lend_list(function, all, index, slot, status);
        return slot + (how->count != 0 ? 2 : 1);
    }
    if (how->reference) {
        if (how->scalar == 'p')
            fletllvm_to_slot('p', lent->value, &lent->cell);
        else
            (void)fletllvm_scalar_out(how->scalar, lent->value, &lent->cell);
        slot->address = &lent->cell;
    } else if (how->scalar == 'z') {
        lent->buffer = lent->value.kind == FROGLET_NULL ? NULL : fletllvm_lend_text(function, lent->value, status);
        slot->address = lent->buffer;
    } else {
        fletllvm_to_slot(how->scalar, lent->value, slot);
    }
    return slot + 1;
}

FROGLET_SMALL static void fletllvm_fail_range(FrogletStatus *status, const FletLlvmExtern *function) {
    fletllvm_fail_extern(status, FROGLET_OVERFLOW, function, " %s a value outside the supported range: A UInt64 result above "
        "Int64.MaxValue cannot be held by a dynamic value.", strchr(function->parameters, '&') != NULL ? "wrote" : "returned");
}

/* What the library left in a list goes back to it; what it left in a ref's cell is the value that will. */
static void fletllvm_take_back(const FletLlvmExtern *function, FletLlvmLent *lent, FrogletStatus *status) {
    const FletLlvmCrossing *how = &lent->how;
    if (how->list) {
        if (lent->buffer != NULL && !fletllvm_elements_in(how->scalar, froglet_as_list(lent->value), (const char *)lent->buffer, lent->count))
            fletllvm_fail_range(status, function);
    } else if (how->reference && how->scalar != 'p') {
        if (!fletllvm_scalar_in(how->scalar, &lent->cell, &lent->value))
            fletllvm_fail_range(status, function);
    } else if (how->reference && lent->cell.address == NULL && !how->nullable) {
        fletllvm_fail_extern(status, "FLET3105", function, " left NULL in a 'ref Pointer'; declare it 'ref Pointer?' if the "
            "library may write none.");
    } else if (how->reference) {
        lent->value = lent->cell.address == NULL ? froglet_null() : froglet_from_i64((int64_t)(intptr_t)lent->cell.address);
    }
}

static FrogletValue fletllvm_from_slot(const FletLlvmExtern *function, char scalar, const FletLlvmSlot *slot, FrogletStatus *status) {
    switch (scalar) {
    case 'v': return froglet_null();
    case 'b': return froglet_from_bool(slot->whole != 0);
    case 'f': return froglet_from_f64(slot->single);
    case 'd': return froglet_from_f64(slot->real);
    case 'p': return froglet_from_i64((int64_t)(intptr_t)slot->address);
    case 'z': return froglet_text_from_utf8((const uint8_t *)slot->address, strlen((const char *)slot->address), status);
    default:
        if (scalar == 'm' && slot->whole < 0)
            fletllvm_fail_range(status, function);
        return froglet_from_i64(slot->whole);
    }
}

static void fletllvm_extern_result(FletLlvmModule *mod, const FletLlvmExtern *function, const FletLlvmSlot *slots, FrogletValue *out, FrogletStatus *status) {
    const char *how = function->returns;
    if (*how == '{') {
        int32_t count = (int32_t)strlen(how) - 2;
        FrogletValue few[16];
        FrogletValue *fields = count <= 16 ? few : (FrogletValue *)malloc((size_t)count * sizeof *fields);
        if (fields == NULL) {
            froglet_fail(status, FROGLET_OUT_OF_MEMORY, "Out of memory.");
            return;
        }
        for (int32_t k = 0; k < count; k++)
            fields[k] = fletllvm_from_slot(function, how[k + 1], &slots[k], status);
        if (!froglet_failed(status))
            fletllvm_make_record(mod, function->record, fields, count, out, status);
        if (fields != few)
            free(fields);
        return;
    }
    bool nullable = *how == '?';
    if (nullable)
        how++;
    if ((*how == 'p' || *how == 'z') && slots[0].address == NULL) {
        const char *type = *how == 'p' ? "Pointer" : "String";
        if (!nullable)
            fletllvm_fail_extern(status, "FLET3105", function, " returned NULL where it promises a %s; declare '%s?' if the library "
                "may return none.", type, type);
        froglet_move(out, froglet_null());
        return;
    }
    froglet_move(out, fletllvm_from_slot(function, *how, &slots[0], status));
}

void fletllvm_call_extern(FletLlvmModule *mod, FletLlvmExtern *function, const FrogletValue *args, int32_t argc, FrogletValue *out, FrogletStatus *status) {
    FletLlvmLastError last = fletllvm_last_error();
    /* Each letter is at most one slot: a list's bracket makes up for its count. */
    FletLlvmSlot few_slots[32];
    FletLlvmLent few_lent[8];
    size_t given = strlen(function->parameters);
    size_t room = given + strlen(function->returns);
    FletLlvmSlot *slots = room <= 32 ? few_slots : (FletLlvmSlot *)malloc(room * sizeof *slots);
    FletLlvmLent *lent = argc <= 8 ? few_lent : (FletLlvmLent *)malloc((size_t)argc * sizeof *lent);
    int32_t taken = 0;
    void *address = NULL;
    if (slots == NULL || lent == NULL) {
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "Out of memory.");
    } else {
        /* Every contract before the library is looked for, and the library before anything is copied for it. */
        const char *at = function->parameters;
        for (; taken < argc && *at != '\0' && !froglet_failed(status); taken++)
            at = fletllvm_take(mod, &function->takes[taken], at, &args[taken], &lent[taken], status);
        if (!froglet_failed(status)) {
            address = __atomic_load_n(&function->function, __ATOMIC_ACQUIRE);
            if (address == NULL)
                address = fletllvm_bind_extern(function, status);
        }
    }
    if (address != NULL) {
        FletLlvmSlot *next = slots;
        for (int32_t k = 0; k < taken && !froglet_failed(status); k++)
            next = fletllvm_lend(mod, function, lent, k, next, status);
        if (!froglet_failed(status)) {
            FletLlvmSlot *results = slots + given;
            FrogletValue result = froglet_null();
            fletllvm_set_last_error(last);
            function->call(address, slots, results);
            last = fletllvm_last_error();
            /* A call that fails now leaves the refs as they were: they are written once all it gave is read. */
            for (int32_t k = 0; k < taken && !froglet_failed(status); k++)
                fletllvm_take_back(function, &lent[k], status);
            if (!froglet_failed(status))
                fletllvm_extern_result(mod, function, results, &result, status);
            /* An owned String is released once, whatever was made of it. */
            if (function->release != NULL && results[0].address != NULL)
                ((void (*)(void *))function->releaser)(results[0].address);
            for (int32_t k = 0; k < taken && !froglet_failed(status); k++) {
                if (lent[k].how.reference && !lent[k].how.list)
                    fletllvm_ref_store(mod, &args[k], &lent[k].value, status);
            }
            if (froglet_failed(status))
                froglet_release(&result);
            else
                froglet_move(out, result);
        }
    }
    for (int32_t k = 0; k < taken; k++) {
        free(lent[k].buffer);
        if (lent[k].how.reference)
            froglet_release(&lent[k].value);
    }
    if (slots != few_slots)
        free(slots);
    if (lent != few_lent)
        free(lent);
    fletllvm_set_last_error(last);
}

/* ── Files of other languages ────────────────────────────────────────────────────────────────────────────── */

static const char *fletllvm_failure_mark;
#include "fletllvm-foreign-rt.h"

/* ── A module's tables, as data ──────────────────────────────────────────────────────────────────────────── */

/* (With the header of 8 bytes only: the code that brings such tables was written for it, and must not link with the other.) */
#if defined(FROGLET_SHORT_CELLS)
/* What is left to read of the tables that TableWriter (FullEmitter.flet) wrote. */
typedef struct FletLlvmTables {
    const uint8_t *start;
    const uint8_t *at;
} FletLlvmTables;

/* A number: 7 bits in each byte, the lowest first, and 128 in every byte but the last. */
FROGLET_SMALL static uint64_t fletllvm_next(FletLlvmTables *tables) {
    uint64_t value = 0;
    int shift = 0;
    for (; *tables->at & 128; shift += 7)
        value |= (uint64_t)(*tables->at++ & 127) << shift;
    return value | (uint64_t)*tables->at++ << shift;
}

FROGLET_SMALL static int32_t fletllvm_next_int(FletLlvmTables *tables) { return (int32_t)fletllvm_next(tables); }

/* A number that may be below 0: twice it, or one less than twice its opposite. */
FROGLET_SMALL static int64_t fletllvm_next_signed(FletLlvmTables *tables) {
    uint64_t value = fletllvm_next(tables);
    return (int64_t)(value >> 1 ^ (0 - (value & 1)));
}

FROGLET_SMALL static double fletllvm_next_real(FletLlvmTables *tables) {
    uint64_t bits = 0;
    double real;
    for (int shift = 0; shift < 64; shift += 8)
        bits |= (uint64_t)*tables->at++ << shift;
    memcpy(&real, &bits, sizeof real);
    return real;
}

/* A text: 0 is NULL; 1 is followed by its length, its bytes and a 0; any other number is, but for 2, the place of the length of
 * a text already read. */
FROGLET_SMALL static const char *fletllvm_next_text(FletLlvmTables *tables, int64_t *length) {
    uint64_t place = fletllvm_next(tables);
    if (place == 0)
        return NULL;
    FletLlvmTables before = { tables->start, tables->start + (place > 1 ? place - 2 : 0) };
    FletLlvmTables *from = place > 1 ? &before : tables;
    *length = (int64_t)fletllvm_next(from);
    const char *text = (const char *)from->at;
    if (place == 1)
        tables->at += *length + 1;
    return text;
}

/* `count` numbers of 32 bits, on the heap; NULL without memory. */
FROGLET_SMALL static uint32_t *fletllvm_next_words(FletLlvmTables *tables, int32_t count, FrogletStatus *status) {
    uint32_t *words = (uint32_t *)calloc((size_t)count + 1, sizeof *words);
    if (words == NULL) {
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "Out of memory initializing module metadata.");
        return NULL;
    }
    for (int32_t i = 0; i < count; i++)
        words[i] = (uint32_t)fletllvm_next(tables);
    return words;
}

FROGLET_SMALL static void fletllvm_load_constants(FletLlvmModule *mod, FletLlvmTables *tables, FrogletStatus *status) {
    int64_t length = 0;
    for (int32_t i = 0; i < mod->const_count; i++) {
        switch (fletllvm_next(tables)) {
            case 1: mod->consts[i] = froglet_from_bool(false); break;
            case 2: mod->consts[i] = froglet_from_bool(true); break;
            case 3: mod->consts[i] = froglet_from_i64(fletllvm_next_signed(tables)); break;
            case 4: mod->consts[i] = froglet_from_f64(fletllvm_next_real(tables)); break;
            case 5: {
                const char *text = fletllvm_next_text(tables, &length);
                fletllvm_mod_set_const_str(mod, i, text, length, status);
                break;
            }
            case 6: {
                double value = fletllvm_next_real(tables);
                mod->consts[i] = froglet_from_length(value, (uint8_t)fletllvm_next(tables));
                break;
            }
            case 7: mod->consts[i] = froglet_from_length_unit((uint8_t)fletllvm_next(tables)); break;
            default: mod->consts[i] = froglet_null(); break;
        }
    }
}

FROGLET_SMALL static void fletllvm_load_class(FletLlvmModule *mod, int32_t index, FletLlvmTables *tables, FrogletStatus *status) {
    int64_t length = 0;
    int32_t id = fletllvm_next_int(tables);
    const char *name = fletllvm_next_text(tables, &length);
    int32_t base = (int32_t)fletllvm_next_signed(tables);
    uint64_t flags = fletllvm_next(tables);
    int32_t fields = fletllvm_next_int(tables), methods = fletllvm_next_int(tables), assignable = fletllvm_next_int(tables);
    fletllvm_mod_set_class(mod, index, id, name, base, (flags & 1) != 0, (flags & 2) != 0, fields, methods, assignable);
    for (int32_t i = 0; i < fields; i++) {
        name = fletllvm_next_text(tables, &length);
        int32_t kind = fletllvm_next_int(tables);
        int64_t whole = kind == 3 ? fletllvm_next_signed(tables) : 0;
        double real = kind == 4 ? fletllvm_next_real(tables) : 0;
        const char *text = kind == 5 ? fletllvm_next_text(tables, &length) : NULL;
        fletllvm_set_class_field(mod, index, i, name, NULL, false, kind, whole, real, text, length, status);
        if (kind >= 100)
            fletllvm_mod_set_class_field_form(mod, index, i, fletllvm_next_int(tables));
    }
    for (int32_t i = 0; i < methods; i++) {
        name = fletllvm_next_text(tables, &length);
        int32_t function = (int32_t)fletllvm_next_signed(tables);
        fletllvm_mod_set_class_method(mod, index, i, name, function, fletllvm_next_int(tables));
    }
    for (int32_t i = 0; i < assignable; i++)
        fletllvm_mod_set_class_assignable(mod, index, i, fletllvm_next_text(tables, &length));
}

FROGLET_SMALL static void fletllvm_load_record(FletLlvmModule *mod, int32_t index, FletLlvmTables *tables) {
    int64_t length = 0;
    int32_t id = fletllvm_next_int(tables);
    const char *name = fletllvm_next_text(tables, &length);
    int32_t fields = fletllvm_next_int(tables);
    fletllvm_mod_set_record(mod, index, id, name, fields);
    fletllvm_mod_set_record_key(mod, index, fletllvm_next_text(tables, &length));
    for (int32_t i = 0; i < fields; i++) {
        name = fletllvm_next_text(tables, &length);
        fletllvm_mod_set_record_field(mod, index, i, name, fletllvm_next_text(tables, &length));
    }
}

/* What FullEmitter.flet's typeRows wrote. */
FROGLET_SMALL static void fletllvm_load_types(FletLlvmModule *mod, FletLlvmTables *tables) {
    int64_t length = 0;
    uint64_t which = fletllvm_next(tables);
    for (int32_t i = 0; (which & 1) != 0 && i < mod->func_count; i++)
        for (int32_t p = 0; p < mod->funcs[i].param_count; p++) {
            const char *name = fletllvm_next_text(tables, &length), *type = fletllvm_next_text(tables, &length);
            fletllvm_mod_set_func_param(mod, i, p, name, type, false);
            type = fletllvm_next_text(tables, &length);
            if (mod->funcs[i].params != NULL)
                mod->funcs[i].params[p].runtime_type = type;
        }
    for (int32_t i = 0; (which & 1) != 0 && i < mod->class_count; i++)
        for (int32_t f = 0; f < mod->classes[i].field_count; f++) {
            mod->classes[i].fields[f].type_name = fletllvm_next_text(tables, &length);
            mod->classes[i].fields[f].runtime_type = fletllvm_next_text(tables, &length);
        }
    for (int32_t i = 0; (which & 2) != 0 && i < mod->enum_count; i++)
        for (int32_t v = 0; v < mod->enums[i].variant_count; v++)
            for (int32_t p = 0; mod->enums[i].arities != NULL && p < mod->enums[i].arities[v]; p++)
                fletllvm_mod_set_enum_type(mod, i, v, p, fletllvm_next_text(tables, &length));
    for (int32_t i = 0; (which & 2) != 0 && i < mod->record_count; i++)
        for (int32_t f = 0; f < mod->records[i].field_count; f++)
            fletllvm_mod_set_record_type(mod, i, f, fletllvm_next_text(tables, &length));
}

typedef void (*FletLlvmCode)(void);

/* Fills a module from its tables (FullEmitter.flet, emitModuleInit), which stay as long as the program. `code`: of each function that
 * has them, one after the other, its common entry and its direct one. `empties`: what makes the collections that the classes'
 * fields start with, as fletllvm_empties has them; NULL when none does. A worker reads its own constants and texts, and shares the rest. */
FROGLET_SMALL void fletllvm_mod_load(FletLlvmModule *mod, const uint8_t *data, const FletLlvmCode *code, const FletLlvmMake *empties, FrogletStatus *status) {
    FletLlvmTables reader = { data, data }, *tables = &reader;
    int32_t counts[7];
    int64_t length = 0;
    for (int32_t i = 0; i < 7; i++)
        counts[i] = fletllvm_next_int(tables);
    fletllvm_mod_init(mod, counts[0], counts[1], counts[2], counts[3], counts[4], counts[5], counts[6], status);
    if (froglet_failed(status))
        return;
    for (int32_t i = 0; empties != NULL && !mod->shared && i < 9; i++)
        fletllvm_empties[i] = empties[i];
    for (int32_t i = 0; i < counts[6]; i++) {
        const char *name = fletllvm_next_text(tables, &length);
#ifdef FLETLLVM_PAGE
        fletllvm_mod_set_native(mod, i, name);
#else
        /* Its number is not looked for: the code calls the natives' own functions. */
        if (!mod->shared)
            mod->natives[i] = name;
#endif
    }
#ifndef FLETLLVM_PAGE
    if (!mod->shared) {
        free(mod->native_ids);
        mod->native_ids = NULL;
    }
#endif
    fletllvm_load_constants(mod, tables, status);
    for (int32_t i = 0; i < counts[2]; i++) {
        const char *name = fletllvm_next_text(tables, &length);
        int32_t shape = fletllvm_next_int(tables);
        FletLlvmFn entry = shape & 1 ? (FletLlvmFn)*code++ : fletllvm_unreached_fn;
        fletllvm_mod_set_func(mod, i, entry, name, shape >> 2, fletllvm_next_int(tables), NULL);
        if (shape & 2)
            fletllvm_mod_set_direct(mod, i, (FletLlvmDirect)*code++);
    }
    for (int32_t i = 0; i < counts[3]; i++)
        fletllvm_load_class(mod, i, tables, status);
    for (int32_t i = 0; i < counts[4]; i++) {
        int32_t id = fletllvm_next_int(tables);
        const char *name = fletllvm_next_text(tables, &length);
        int32_t variants = fletllvm_next_int(tables);
        fletllvm_mod_set_enum(mod, i, id, name, variants);
        const FletLlvmEnumDesc *e = &mod->enums[i];
        if (variants > 0 && (e->variant_names == NULL || e->variant_defs == NULL)) {
            froglet_fail(status, FROGLET_OUT_OF_MEMORY, "Out of memory initializing module metadata.");
            return;
        }
        for (int32_t v = 0; v < variants; v++) {
            fletllvm_mod_set_enum_variant(mod, i, v, fletllvm_next_text(tables, &length));
            int32_t arity = fletllvm_next_int(tables);
            if (arity > 0) {
                fletllvm_mod_set_enum_arity(mod, i, v, arity);
                if (e->arities == NULL) {
                    froglet_fail(status, FROGLET_OUT_OF_MEMORY, "Out of memory initializing module metadata.");
                    return;
                }
            }
        }
    }
    for (int32_t i = 0; i < counts[5]; i++)
        fletllvm_load_record(mod, i, tables);
    for (int32_t i = 0; i < counts[5]; i++) {
        int32_t words = fletllvm_next_int(tables);
        if (words == 0)
            continue;
        fletllvm_mod_set_record_row(mod, i, words - 1);
        for (int32_t f = fletllvm_next_int(tables), at = 0; at < f; at++) {
            int32_t kind = fletllvm_next_int(tables), word = fletllvm_next_int(tables);
            fletllvm_mod_set_record_part(mod, i, at, kind, word, (int32_t)fletllvm_next_signed(tables));
        }
    }
    int32_t count = fletllvm_next_int(tables);
    uint32_t *orders = fletllvm_next_words(tables, count, status);
    fletllvm_mod_types(mod, count > 0 ? (const int32_t *)orders : NULL, status);
    free(orders);
    count = fletllvm_next_int(tables);
    uint32_t *places = fletllvm_next_words(tables, count, status);
    if (count > 0 && places != NULL)
        fletllvm_mod_places(mod, places, count, status);
    free(places);
    if (!mod->shared && !froglet_failed(status))
        fletllvm_load_types(mod, tables);
}
#endif

/* ── std.workers ─────────────────────────────────────────────────────────────────────────────────────────── */

#ifdef FROGLET_RT_WORKERS
/* A worker shares the main thread's descriptors (functions, classes, enums, records), so that a value
   crossing between runtimes keeps the definitions it was built with, and owns its globals and constants. */
static FROGLET_RT_TLS FletLlvmModule fletllvm_worker_mod;

static FrogletValue fletllvm_global_shared_value(FrogletValue value) {
    if (value.kind == FROGLET_OBJECT && froglet_class_of((FrogletObject *)value.payload.reference) == &fletllvm_cell_box_class_def)
        return ((FletLlvmCellBox *)value.payload.reference)->value;
    return value;
}

/* Whether `value` can be given to the runtime as an Affinity, which it reads by the name of its case: a case of the enum of that
   name, not one of another enum that is written the same. */
static bool fletllvm_is_affinity(const FletLlvmModule *mod, FrogletValue value) {
    if (value.kind != FROGLET_ENUM || mod == NULL)
        return true;
    const FrogletRecordDef *definition = froglet_definition_of(froglet_as_record(value));
    for (int32_t i = 0; i < mod->enum_count; i++) {
        const FletLlvmEnumDesc *e = &mod->enums[i];
        if (fletllvm_name_is(e->name, "Affinity") && definition >= e->variant_defs && definition < e->variant_defs + e->variant_count)
            return true;
    }
    return false;
}

static void fletllvm_worker_start(void) {
    FrogletStatus status = FROGLET_OK;
    FletLlvmModule *mod = &fletllvm_worker_mod;
    fletllvm_init_module(mod, &status);
    fletllvm_active_mod = mod;
    fletllvm_bind_results(mod);
}

static void fletllvm_worker_export(FrogletParcel *parcel) {
    FletLlvmModule *mod = fletllvm_active_mod;
    for (int32_t i = 0; mod != NULL && i < mod->global_count; i++)
        froglet_parcel_put_global(parcel, i, fletllvm_global_shared_value(mod->globals[i]));
}

static void fletllvm_worker_import(int32_t index, FrogletValue value, FrogletStatus *status) {
    (void)status;
    FletLlvmModule *mod = fletllvm_active_mod;
    if (mod != NULL && index >= 0 && index < mod->global_count)
        froglet_assign(&mod->globals[index], value);
}

static void fletllvm_worker_release(void) {
    FletLlvmModule *mod = &fletllvm_worker_mod;
    flet_forget_callbacks();
    while (fletllvm_caught_count > 0)
        fletllvm_leave_catch();
    free(fletllvm_caught);
    fletllvm_caught = NULL;
    fletllvm_caught_capacity = 0;
    for (int32_t i = 0; i < mod->global_count; i++)
        froglet_release(&mod->globals[i]);
    for (int32_t i = 0; i < mod->const_count; i++)
        froglet_release(&mod->consts[i]);
    for (int32_t c = 0; mod->own_classes != NULL && c < mod->class_count; c++) {
        for (int32_t i = 0; mod->own_classes[c].fields != NULL && i < mod->own_classes[c].field_count; i++)
            froglet_release(&mod->own_classes[c].fields[i].default_value);
        free(mod->own_classes[c].fields);
    }
    fletllvm_free_made_errors(mod);
    fletllvm_drop_thrown(fletllvm_take_thrown());
    froglet_error_objects_release();
    /* What the worker's module had of its own (fletllvm_mod_init, fletllvm_mod_types, and what is made on first use). */
    for (int32_t i = 0; mod->const_cstrs != NULL && i < mod->const_count; i++)
        free(mod->const_cstrs[i]);
    free(mod->const_cstrs);
    free(mod->type_tests);
    free(mod->method_ids);
    free(mod->own_classes);
    free(mod->enum_cells);
    free(mod->globals);
    free(mod->consts);
    memset(mod, 0, sizeof *mod);
    fletllvm_active_mod = NULL;
}

static const FrogletWorkerProgram fletllvm_worker_program = {
    fletllvm_worker_start, fletllvm_worker_export, fletllvm_worker_import, fletllvm_worker_release
};
#endif

/* ── Standalone main entry point ─────────────────────────────────────────────────────────────────────────── */

#ifndef FLETLLVM_NO_MAIN
#ifdef _WIN32
#include <windows.h>
#include <corecrt_startup.h>

/* The program's arguments in UTF-8, as every text of the runtime; main's are in the code page of the machine, where an
 * accent or another script is lost. Null when Windows does not give them. */
static char **fletllvm_utf8_arguments(int argc) {
    if (_configure_wide_argv(_crt_argv_unexpanded_arguments) != 0 || __argc != argc || __wargv == NULL)
        return NULL;
    char **made = calloc((size_t)argc + 1, sizeof *made);
    for (int i = 0; made != NULL && i < argc; i++) {
        int size = WideCharToMultiByte(CP_UTF8, 0, __wargv[i], -1, NULL, 0, NULL, NULL);
        made[i] = size > 0 ? malloc((size_t)size) : NULL;
        if (made[i] == NULL)
            return NULL;
        WideCharToMultiByte(CP_UTF8, 0, __wargv[i], -1, made[i], size, NULL, NULL);
    }
    return made;
}
#endif

#ifndef _WIN32
#include <signal.h>

static void fletllvm_out_of_time(int signal_number) {
    (void)signal_number;
    static const char message[] = "\x1e" "FLET5001: The time limit was exceeded: the program was stopped before it ended.\n";
    ssize_t written = write(2, message, sizeof message - 1);
    (void)written;
    _exit(2);
}
#endif

/* What a program whose entry was chosen writes last on standard error, a record separator, and its failure after it when
 * it has one: whoever started it (frog test) tells the failure from what the program wrote there itself, and a program
 * that ran its entry to the end from one that ended before, whatever its exit code. */
static const char *fletllvm_failure_mark = "";

/* Which of its `count` entries a program built with several of them runs (frog test: one per test): the first number of
 * FROGLET_ENTRY, `<entry> <seconds>`. The second one is how long the program may last, 0 for no limit (POSIX only). The
 * variable is taken away: a program this one starts is not concerned. What is printed goes out line by line, so that a
 * crash loses none of it. */
int64_t fletllvm_chosen_entry(int64_t count) {
    fletllvm_failure_mark = "\x1e";
    const char *text = getenv("FROGLET_ENTRY");
    char *rest = NULL;
    long long entry = text != NULL ? strtoll(text, &rest, 10) : -1;
    if (text == NULL || rest == text || (count > 0 && (entry < 0 || entry >= count))) {
        fprintf(stderr, "%sFLET4008: FROGLET_ENTRY names none of the %lld entries of this program.\n", fletllvm_failure_mark,
            (long long)count);
        exit(2);
    }
#ifdef _WIN32
    _putenv("FROGLET_ENTRY=");
#else
    long seconds = strtol(rest, NULL, 10);
    unsetenv("FROGLET_ENTRY");
    setvbuf(stdout, NULL, _IOLBF, BUFSIZ);
    if (seconds > 0) {
        signal(SIGALRM, fletllvm_out_of_time);
        alarm((unsigned)seconds);
    }
#endif
    return (int64_t)entry;
}

/* Runs the program's `on runtime.error` handlers (the IR's @fletllvm_program_failed); NULL: it has none. */
static void (*fletllvm_uncaught_handlers)(FletLlvmModule *mod, FrogletStatus *status) = NULL;

void fletllvm_on_uncaught(void (*handlers)(FletLlvmModule *mod, FrogletStatus *status)) {
    fletllvm_uncaught_handlers = handlers;
}

/* What ended the program, kept while its `runtime.error` handlers run: they may make errors of their own. */
static froglet_error_value fletllvm_uncaught_error;

/* The program still ends on its first failure, whatever its handlers did. */
void fletllvm_uncaught_end(FrogletStatus *status, FrogletValue *error) {
    froglet_release(error);
    status->code = fletllvm_uncaught_error.code;
    status->message = fletllvm_uncaught_error.message;
}

static int32_t fletllvm_entry_int;

/* What a function the program starts from gave: an Int is the program's exit code, and any other value is shown. A future
 * is not: what it holds is not known yet. */
void fletllvm_entry_gave(FrogletValue *given, FrogletStatus *status) {
    if (given->kind == FROGLET_INTEGER) {
        fletllvm_entry_int = (int32_t)given->payload.bits;
    } else if (!froglet_failed(status) && given->kind != FROGLET_NULL && !froglet_is_future(*given)) {
        FrogletValue shown = froglet_text_display_value(*given, status);
        if (!froglet_failed(status)) {
            froglet_print_whole_text(shown);
            froglet_print_end();
        }
        froglet_release(&shown);
    }
    froglet_release(given);
}

int32_t fletllvm_entry_code(void) { return fletllvm_entry_int; }

/* The error a program ends on, for its handlers, and a clean status; 0 when no handler is told. FLET9032 and FLET9033 are
 * this runtime's own stops, which the virtual machine never reaches. */
int32_t fletllvm_uncaught(FrogletStatus *status, FrogletValue *out) {
    if (strcmp(status->code, "FLET9032") == 0 || strcmp(status->code, "FLET9033") == 0)
        return 0;
    int32_t site = fletllvm_site_of(status);
    fletllvm_uncaught_error = froglet_catch(status);
    fletllvm_uncaught_error.site = site;
    froglet_error_value *error = &fletllvm_uncaught_error;
    char *code = strdup(error->code), *message = error->message != NULL ? strdup(error->message) : NULL;
    if (code != NULL)
        error->code = code;
    if (message != NULL)
        error->message = message;
    froglet_move(out, froglet_error_box(*error, status));
    while (fletllvm_caught_count > 0)
        fletllvm_leave_catch();
    if (!froglet_failed(status))
        return 1;
    fletllvm_uncaught_end(status, out);
    return 0;
}

#ifdef FLETLLVM_DIAGNOSE
#include "fletllvm-diagnose.h"
#endif

FROGLET_SMALL int main(int argc, char **argv) {
#ifdef _WIN32
    char **utf8 = fletllvm_utf8_arguments(argc);
    if (utf8 != NULL)
        argv = utf8;
#endif
#ifdef FLETLLVM_DIAGNOSE
    if (!flet_profile_begin(&argc, argv)) return 1;
#endif
    froglet_cli_set_args(argc, argv);
    froglet_cli_sync_pwd();
#if !defined(__wasm__)
    fletllvm_http_take_port();
#endif
    /* Not in this frame: what another language calls when the process ends (atexit) may be a function of the program. */
    static FletLlvmModule mod;
    FrogletStatus status = FROGLET_OK;
    fletllvm_init_module(&mod, &status);
    fletllvm_bind_results(&mod);
    fletllvm_mark_error_classes(&mod);
#ifdef FROGLET_RT_WORKERS
    fletllvm_main_mod = &mod;
    froglet_workers_program(&fletllvm_worker_program);
#endif
    int exit_code = 0;
    if (status.code == NULL)
        exit_code = (int)fletllvm_program_main(&mod, &status);
    bool served = false;
#if !defined(__wasm__)
    /* A program that made a server answers its requests once all it began with is over; one test of it does not. What a
     * handler left behind when it failed is not waited for: the servers were told to stop. */
    if (status.code == NULL && fletllvm_http_made > 0 && fletllvm_failure_mark[0] == 0) {
        froglet_futures_drain(&status);
        served = status.code == NULL && fletllvm_http_listening != NULL;
        if (served)
            fletllvm_http_in_use()->serve(&mod, &status);
    }
#endif
    /* As the virtual machine's drain: run what the timers and completed futures still hold. */
    if (status.code == NULL && !served)
        froglet_futures_settle(&status);
    int32_t site = status.code != NULL ? fletllvm_site_of(&status) : -1;
    if (status.code != NULL && fletllvm_uncaught_handlers != NULL)
        fletllvm_uncaught_handlers(&mod, &status);
    /* sys.exit() of a Python file: its status, without the message of an Error. */
    const FletDynamic *members = flet_members();
    if (status.code != NULL && (members == NULL || !members->exits(&status, &exit_code))) {
        /* frog test writes the word and the summary itself. */
        bool whole = fletllvm_places != NULL && fletllvm_failure_mark[0] == 0;
        fflush(stdout);
        fprintf(stderr, "%s%s%s: %s\n", fletllvm_failure_mark, whole ? "error " : "", status.code,
            status.message != NULL ? status.message : "");
        if (members != NULL)
            members->show_where(&status);
        fletllvm_say_place(site, !whole);
        if (whole)
            fputs("error: Runtime error\n", stderr);
        exit_code = 2;
    } else if (status.code == NULL && fletllvm_failure_mark[0] != 0) {
        fflush(stdout);
        fputs(fletllvm_failure_mark, stderr);
    }
    /* What the program still holds goes with the process; a counted build gives it back first, to show what leaks. */
#ifdef FROGLET_TRACK_ALLOCATIONS
    fletllvm_free_made_errors(&mod);
    fletllvm_keep_thrown(froglet_null());
    for (int32_t i = 0; i < mod.global_count; i++)
        froglet_release(&mod.globals[i]);
    for (int32_t i = 0; i < mod.const_count; i++)
        froglet_release(&mod.consts[i]);
    froglet_collect_cycles();
#endif
#ifdef FLETLLVM_DIAGNOSE
    if (!flet_profile_end(exit_code) && exit_code == 0) exit_code = 1;
#endif
    froglet_process_ends();
    return exit_code;
}

#ifdef FROGLET_START
/* What a program that fletobj links holds in place of Microsoft's start-up code, which lld takes from libcmt.lib: these
 * objects are compiled for the ucrtbase.dll of Windows itself (-D_DLL), and no library is read. */
int _fltused = 0x9875; /* asked for by code that uses floating point */
unsigned long _tls_index;
#pragma section(".tls$ZZZ", read, write)
__declspec(allocate(".tls")) char fletllvm_tls_first = 0;
__declspec(allocate(".tls$ZZZ")) char fletllvm_tls_last = 0;
const IMAGE_TLS_DIRECTORY64 _tls_used = {(ULONGLONG)&fletllvm_tls_first, (ULONGLONG)&fletllvm_tls_last, (ULONGLONG)&_tls_index, 0, 0, {0}};

void mainCRTStartup(void) {
    _set_app_type(_crt_console_app);
    _configure_narrow_argv(_crt_argv_unexpanded_arguments);
    _initialize_narrow_environment();
    exit(main(__argc, __argv));
}
#endif
#endif

#ifndef FROGLET_SHORT_CELLS
#define FLETLLVM_OLDER_BODIES
#include "fletllvm-older.h"
#endif
