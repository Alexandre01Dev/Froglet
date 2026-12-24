/* .NET in a Froglet program that calls C#. The one C file that frog writes for a program's C# files includes this
 * (Tools/FletSelfHost/Foreign/CSharpPlan.flet): it holds their compiled assembly, finds .NET on the machine, starts it at the
 * first call and gives the assembly the functions of fletllvm-foreign.h. Nothing of .NET is needed to compile it.
 *
 * .NET is started once and never stopped. */
#ifndef FLETLLVM_DOTNET_H
#define FLETLLVM_DOTNET_H

/* Linux declares dladdr for this only. */
#ifndef _GNU_SOURCE
#define _GNU_SOURCE 1
#endif
#include "fletllvm-foreign.h"
#include <dirent.h>
#include <dlfcn.h>
#include <limits.h>
#include <pthread.h>
#include <stdarg.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <unistd.h>

/* What an entry point of the assembly takes, as the shim's function is given it. */
typedef void (*FletDotnetEntry)(void *module, const FletValue *args, FletValue *result, void *status);

/* An assembly inside the program: the first is that of the C# files, the others are the packages it uses. */
typedef struct FletDotnetFile {
    const char *start, *end;
} FletDotnetFile;

typedef struct FletDotnet {
    const FletDotnetFile *files;
    int32_t file_count;
    /* For each C# file, the numbers of its records, classes and enums in the program. */
    const int32_t *const *numbers;
    FletDotnetEntry *entries;
    int32_t entry_count;
    /* The version it was compiled for, and the folder .NET was in when it was. */
    int32_t major;
    const char *root;
    /* Once it is started; or why it cannot be. */
    int32_t started;
    char *failure;
} FletDotnet;

/* Puts the file at PATH in the program, as FLET_DOTNET_FILE(NUMBER). */
#if defined(__APPLE__)
#define FLET_DOTNET_SECTION ".section __DATA,__const\n"
#define FLET_DOTNET_NAME(NUMBER) "_flet_dotnet_" #NUMBER
#else
#define FLET_DOTNET_SECTION ".section .rodata\n"
#define FLET_DOTNET_NAME(NUMBER) "flet_dotnet_" #NUMBER
#endif
#define FLET_DOTNET_EMBED(NUMBER, PATH) \
    __asm__(FLET_DOTNET_SECTION ".p2align 4\n" FLET_DOTNET_NAME(NUMBER) "_start:\n.incbin \"" PATH "\"\n" FLET_DOTNET_NAME(NUMBER) "_end:\n.byte 0\n.text\n"); \
    extern const char flet_dotnet_##NUMBER##_start[], flet_dotnet_##NUMBER##_end[];
#define FLET_DOTNET_FILE(NUMBER) { flet_dotnet_##NUMBER##_start, flet_dotnet_##NUMBER##_end }

/* What C# prints goes with what the program prints, in the order of the calls; to a terminal, at once. */
static void flet_dotnet_print(const char *text, int32_t length) {
    fwrite(text, 1, (size_t)length, stdout);
    if (isatty(STDOUT_FILENO))
        fflush(stdout);
}

/* The functions the assembly calls, in the order of its own table (CSharpGlue.flet, `Functions`). */
static const void *const flet_dotnet_functions[] = {
    (const void *)flet_begin, (const void *)flet_end, (const void *)flet_failed, (const void *)flet_fail, (const void *)flet_take_error,
    (const void *)flet_throw, (const void *)flet_error_texts, (const void *)flet_kind, (const void *)flet_number, (const void *)flet_to_int, (const void *)flet_to_real, (const void *)flet_to_single, (const void *)flet_to_bool,
    (const void *)flet_to_bytes, (const void *)flet_is_null, (const void *)flet_is_record, (const void *)flet_is_variant, (const void *)flet_field,
    (const void *)flet_count, (const void *)flet_item, (const void *)flet_next_entry, (const void *)flet_set_items, (const void *)flet_lend_numbers,
    (const void *)flet_load_ref, (const void *)flet_store_ref, (const void *)flet_drop, (const void *)flet_give_null, (const void *)flet_give_bool,
    (const void *)flet_give_int, (const void *)flet_give_unsigned, (const void *)flet_give_real, (const void *)flet_give_bytes, (const void *)flet_give_list,
    (const void *)flet_give_numbers, (const void *)flet_give_set, (const void *)flet_give_map, (const void *)flet_give_record, (const void *)flet_give_variant,
    (const void *)flet_give_error, (const void *)flet_give_held, (const void *)flet_give_loose, (const void *)flet_to_held, (const void *)flet_peek_held, (const void *)flet_dispose_held,
    (const void *)flet_hold_callback, (const void *)flet_forget, (const void *)flet_enter, (const void *)flet_call_back, (const void *)flet_leave, (const void *)flet_dotnet_print,
};

/* ── What is said when it cannot start ── */

typedef struct FletDotnetText {
    char text[4096];
    size_t length;
} FletDotnetText;

static void flet_dotnet_say(FletDotnetText *to, const char *format, ...) {
    va_list values;
    va_start(values, format);
    int written = vsnprintf(to->text + to->length, sizeof to->text - to->length, format, values);
    va_end(values);
    if (written > 0)
        to->length += (size_t)written < sizeof to->text - to->length ? (size_t)written : sizeof to->text - to->length - 1;
}

/* What hostfxr says of a failure, a line at a time. */
static __thread FletDotnetText *flet_dotnet_listener;

static void flet_dotnet_hear(const char *message) {
    if (flet_dotnet_listener != NULL && message[0] != '\0')
        flet_dotnet_say(flet_dotnet_listener, " %s", message);
}

/* ── Where .NET is ── */

typedef struct FletDotnetVersion {
    int part[3];
} FletDotnetVersion;

/* The name of the newest version in a folder whose names are versions; false when it holds none. */
static bool flet_dotnet_newest(const char *folder, char *name, size_t size, FletDotnetVersion *version) {
    DIR *open_folder = opendir(folder);
    if (open_folder == NULL)
        return false;
    bool found = false;
    for (struct dirent *entry; (entry = readdir(open_folder)) != NULL;) {
        int part[3];
        if (sscanf(entry->d_name, "%d.%d.%d", &part[0], &part[1], &part[2]) != 3)
            continue;
        bool newer = !found;
        for (int k = 0; found && !newer && k < 3 && part[k] >= version->part[k]; k++)
            newer = part[k] > version->part[k];
        if (newer) {
            memcpy(version->part, part, sizeof part);
            snprintf(name, size, "%s", entry->d_name);
            found = true;
        }
    }
    closedir(open_folder);
    return found;
}

#if defined(__APPLE__)
#define FLET_DOTNET_LIBRARY "libhostfxr.dylib"
#else
#define FLET_DOTNET_LIBRARY "libhostfxr.so"
#endif

typedef struct FletDotnetSearch {
    int32_t major;
    /* What was found: the folder of .NET, and hostfxr in it. */
    char root[PATH_MAX], library[PATH_MAX];
    FletDotnetText looked;
} FletDotnetSearch;

/* Whether `root` holds .NET, of a version that will do; `shown` is how a message names the place. */
static bool flet_dotnet_look(FletDotnetSearch *search, const char *root, const char *shown) {
    char folder[PATH_MAX], name[256];
    FletDotnetVersion runtime = { { 0, 0, 0 } }, host = { { 0, 0, 0 } };
    flet_dotnet_say(&search->looked, "%s%s", search->looked.length == 0 ? "" : ", ", shown);
    snprintf(folder, sizeof folder, "%s/shared/Microsoft.NETCore.App", root);
    if (!flet_dotnet_newest(folder, name, sizeof name, &runtime))
        return false;
    if (runtime.part[0] < search->major) {
        flet_dotnet_say(&search->looked, " (.NET %s)", name);
        return false;
    }
    snprintf(folder, sizeof folder, "%s/host/fxr", root);
    if (!flet_dotnet_newest(folder, name, sizeof name, &host))
        return false;
    snprintf(search->root, sizeof search->root, "%s", root);
    snprintf(search->library, sizeof search->library, "%s/%s/" FLET_DOTNET_LIBRARY, folder, name);
    return access(search->library, R_OK) == 0;
}

/* The `dotnet` of the PATH: the folder it is in once links are followed, or the libexec beside that one, since Homebrew's
 * `dotnet` is a script. */
static bool flet_dotnet_look_on_path(FletDotnetSearch *search) {
    const char *path = getenv("PATH");
    char *folders = strdup(path != NULL ? path : ""), *rest = NULL;
    bool found = false;
    flet_dotnet_say(&search->looked, ", the `dotnet` of PATH");
    FletDotnetText looked = search->looked;
    for (char *at = folders == NULL ? NULL : strtok_r(folders, ":", &rest); at != NULL && !found; at = strtok_r(NULL, ":", &rest)) {
        char file[PATH_MAX], real[PATH_MAX], beside[PATH_MAX + 16];
        snprintf(file, sizeof file, "%s/dotnet", at);
        if (at[0] != '/' || realpath(file, real) == NULL)
            continue;
        *strrchr(real, '/') = '\0';
        snprintf(beside, sizeof beside, "%s/../libexec", real);
        found = flet_dotnet_look(search, real, real) || flet_dotnet_look(search, beside, beside);
    }
    free(folders);
    if (!found)
        search->looked = looked;
    return found;
}

static bool flet_dotnet_look_registered(FletDotnetSearch *search, const char *path) {
    char line[PATH_MAX];
    FILE *file = fopen(path, "r");
    if (file == NULL)
        return false;
    bool read = fgets(line, sizeof line, file) != NULL;
    fclose(file);
    line[read ? strcspn(line, "\r\n") : 0] = '\0';
    return read && flet_dotnet_look(search, line, line);
}

/* Homebrew keeps each version in a folder of its own: dotnet, dotnet@10. */
static bool flet_dotnet_look_brewed(FletDotnetSearch *search, const char *folder) {
    DIR *open_folder = opendir(folder);
    bool found = false;
    if (open_folder == NULL)
        return false;
    for (struct dirent *entry; !found && (entry = readdir(open_folder)) != NULL;) {
        char root[PATH_MAX];
        snprintf(root, sizeof root, "%s/%s/libexec", folder, entry->d_name);
        found = strncmp(entry->d_name, "dotnet", 6) == 0 && flet_dotnet_look(search, root, root);
    }
    closedir(open_folder);
    return found;
}

static bool flet_dotnet_find(FletDotnetSearch *search, const char *built) {
#if defined(__aarch64__)
    const char *own = getenv("DOTNET_ROOT_ARM64");
    const char *registered = "/etc/dotnet/install_location_arm64";
#else
    const char *own = getenv("DOTNET_ROOT_X64");
    const char *registered = "/etc/dotnet/install_location_x64";
#endif
    const char *root = own != NULL && own[0] != '\0' ? own : getenv("DOTNET_ROOT");
    if (root != NULL && root[0] != '\0') {
        /* As for every program of .NET: no other place then. */
        char shown[PATH_MAX];
        snprintf(shown, sizeof shown, "DOTNET_ROOT, %s", root);
        return flet_dotnet_look(search, root, shown);
    }
    if (flet_dotnet_look(search, built, built) || flet_dotnet_look_on_path(search) || flet_dotnet_look_registered(search, registered) ||
        flet_dotnet_look_registered(search, "/etc/dotnet/install_location"))
        return true;
    static const char *const usual[] = {
#if defined(__APPLE__)
        "/usr/local/share/dotnet",
#else
        "/usr/share/dotnet", "/usr/lib/dotnet", "/usr/lib64/dotnet", "/snap/dotnet/current",
#endif
    };
    for (size_t k = 0; k < sizeof usual / sizeof usual[0]; k++) {
        if (flet_dotnet_look(search, usual[k], usual[k]))
            return true;
    }
    if (flet_dotnet_look_brewed(search, "/opt/homebrew/opt") || flet_dotnet_look_brewed(search, "/usr/local/opt") ||
        flet_dotnet_look_brewed(search, "/home/linuxbrew/.linuxbrew/opt"))
        return true;
    const char *home = getenv("HOME");
    char folder[PATH_MAX];
    snprintf(folder, sizeof folder, "%s/.dotnet", home != NULL ? home : "");
    return home != NULL && flet_dotnet_look(search, folder, folder);
}

/* ── Starting it (hostfxr.h, coreclr_delegates.h) ── */

typedef struct FletDotnetParameters {
    size_t size;
    const char *host_path, *dotnet_root;
} FletDotnetParameters;

enum { FLET_DOTNET_GET_FUNCTION = 6, FLET_DOTNET_LOAD_BYTES = 8 };

typedef int32_t (*FletDotnetInitialize)(const char *config, const FletDotnetParameters *parameters, void **context);
typedef int32_t (*FletDotnetSetProperty)(void *context, const char *name, const char *value);
typedef int32_t (*FletDotnetGetDelegate)(void *context, int32_t type, void **delegate);
typedef int32_t (*FletDotnetClose)(void *context);
typedef void (*FletDotnetWriter)(const char *message);
typedef FletDotnetWriter (*FletDotnetSetWriter)(FletDotnetWriter writer);
typedef int32_t (*FletDotnetLoadBytes)(const void *bytes, size_t size, const void *symbols, size_t symbols_size, void *load_context, void *reserved);
typedef int32_t (*FletDotnetGetFunction)(const char *type, const char *method, const char *delegate_type, void *load_context, void *reserved, void **function);
typedef int32_t (*FletDotnetBind)(const FletDotnetFile *files, int32_t file_count, const void *const *functions, int32_t function_count, const int32_t *const *numbers,
    FletDotnetEntry *entries, int32_t entry_count);

/* The folder the program is in, with its last `/`: AppContext.BaseDirectory. */
static void flet_dotnet_own_folder(char *folder, size_t size) {
    Dl_info info;
    char real[PATH_MAX];
    folder[0] = '\0';
    if (dladdr((const void *)flet_dotnet_functions, &info) != 0 && info.dli_fname != NULL && realpath(info.dli_fname, real) != NULL) {
        strrchr(real, '/')[1] = '\0';
        snprintf(folder, size, "%s", real);
    }
}

/* A new folder for the files of a moment, in TMPDIR, or in /tmp when nothing can be written there. */
static bool flet_dotnet_make_folder(char *folder, size_t size, FletDotnetText *why) {
    const char *places[] = { getenv("TMPDIR"), "/tmp" };
    for (size_t k = 0; k < sizeof places / sizeof places[0]; k++) {
        if (places[k] == NULL || places[k][0] != '/')
            continue;
        snprintf(folder, size, "%s/froglet-dotnet-XXXXXX", places[k]);
        if (mkdtemp(folder) != NULL)
            return true;
    }
    flet_dotnet_say(why, " It needs a file of its own for a moment, and none can be written in TMPDIR nor in /tmp.");
    return false;
}

/* hostfxr reads which .NET a program needs from a file, and from nowhere else: one of a folder of its own, removed at once. */
static int32_t flet_dotnet_initialize(FletDotnetInitialize initialize, const FletDotnetSearch *search, void **context, FletDotnetText *why) {
    char folder[PATH_MAX - 32], path[PATH_MAX];
    if (!flet_dotnet_make_folder(folder, sizeof folder, why))
        return -1;
    snprintf(path, sizeof path, "%s/froglet.runtimeconfig.json", folder);
    FILE *file = fopen(path, "w");
    int32_t code = -1;
    if (file != NULL) {
        fprintf(file, "{\"runtimeOptions\":{\"framework\":{\"name\":\"Microsoft.NETCore.App\",\"version\":\"%d.0.0\"},\"rollForward\":\"Major\"}}", (int)search->major);
        fclose(file);
        FletDotnetParameters parameters = { sizeof parameters, NULL, search->root };
        code = initialize(path, &parameters, context);
    }
    unlink(path);
    rmdir(folder);
    return code;
}

static bool flet_dotnet_load(FletDotnet *net, const FletDotnetSearch *search, FletDotnetText *why) {
    /* A trace has a line for each method only when none is compiled into another. */
    const char *traced = getenv("FROGLET_CSHARP_TRACE");
    if (traced != NULL && strcmp(traced, "1") == 0)
        setenv("DOTNET_JITMinOpts", "1", 0);
    void *library = dlopen(search->library, RTLD_NOW | RTLD_LOCAL);
    if (library == NULL) {
        flet_dotnet_say(why, " %s", dlerror());
        return false;
    }
    FletDotnetInitialize initialize = (FletDotnetInitialize)dlsym(library, "hostfxr_initialize_for_runtime_config");
    FletDotnetSetProperty set_property = (FletDotnetSetProperty)dlsym(library, "hostfxr_set_runtime_property_value");
    FletDotnetGetDelegate get_delegate = (FletDotnetGetDelegate)dlsym(library, "hostfxr_get_runtime_delegate");
    FletDotnetClose close_context = (FletDotnetClose)dlsym(library, "hostfxr_close");
    FletDotnetSetWriter set_writer = (FletDotnetSetWriter)dlsym(library, "hostfxr_set_error_writer");
    if (initialize == NULL || set_property == NULL || get_delegate == NULL || close_context == NULL || set_writer == NULL) {
        flet_dotnet_say(why, " %s is not the hostfxr of .NET.", search->library);
        return false;
    }
    flet_dotnet_listener = why;
    FletDotnetWriter before = set_writer(flet_dotnet_hear);
    void *context = NULL;
    FletDotnetLoadBytes load = NULL;
    FletDotnetGetFunction get_function = NULL;
    FletDotnetBind bind = NULL;
    const char *step = "hostfxr_initialize_for_runtime_config";
    int32_t code = flet_dotnet_initialize(initialize, search, &context, why);
    if (code >= 0 && context != NULL) {
        char folder[PATH_MAX];
        flet_dotnet_own_folder(folder, sizeof folder);
        /* Refused, and of no use, when another library of the program has started .NET. */
        if (code == 0 && folder[0] != '\0')
            set_property(context, "APP_CONTEXT_BASE_DIRECTORY", folder);
        step = "hostfxr_get_runtime_delegate";
        code = get_delegate(context, FLET_DOTNET_LOAD_BYTES, (void **)&load);
        if (code == 0)
            code = get_delegate(context, FLET_DOTNET_GET_FUNCTION, (void **)&get_function);
    }
    if (context != NULL)
        close_context(context);
    if (code == 0) {
        step = "load_assembly_bytes";
        code = load(net->files[0].start, (size_t)(net->files[0].end - net->files[0].start), NULL, 0, NULL, NULL);
    }
    if (code == 0) {
        step = "get_function_pointer";
        code = get_function("FrogletGlue.Start, froglet-foreign", "Bind", (const char *)-1, NULL, NULL, (void **)&bind);
    }
    if (code == 0) {
        step = "FrogletGlue.Start.Bind";
        code = bind(net->files, net->file_count, flet_dotnet_functions, (int32_t)(sizeof flet_dotnet_functions / sizeof flet_dotnet_functions[0]), net->numbers,
            net->entries, net->entry_count);
    }
    set_writer(before);
    flet_dotnet_listener = NULL;
    if (code != 0)
        flet_dotnet_say(why, " %s gave 0x%08x.", step, (unsigned)code);
    return code == 0;
}

static pthread_mutex_t flet_dotnet_lock = PTHREAD_MUTEX_INITIALIZER;

static bool flet_dotnet_start(FletDotnet *net, void *module, FletValue *result, void *status) {
    pthread_mutex_lock(&flet_dotnet_lock);
    if (!net->started && net->failure == NULL) {
        FletDotnetSearch *search = (FletDotnetSearch *)calloc(1, sizeof *search);
        FletDotnetText *why = (FletDotnetText *)calloc(1, sizeof *why);
        if (search != NULL && why != NULL) {
            search->major = net->major;
            if (!flet_dotnet_find(search, net->root))
                flet_dotnet_say(why, "C# needs .NET %d or later, which was not found: https://dotnet.microsoft.com/download installs it, or set DOTNET_ROOT to its folder. "
                    "Looked in: %s.", (int)net->major, search->looked.text);
            else {
                flet_dotnet_say(why, ".NET, found in %s, does not start.", search->root);
                if (flet_dotnet_load(net, search, why))
                    __atomic_store_n(&net->started, 1, __ATOMIC_RELEASE);
            }
            if (!net->started)
                net->failure = strdup(why->text);
        }
        free(search);
        free(why);
    }
    pthread_mutex_unlock(&flet_dotnet_lock);
    if (net->started)
        return true;
    FletCall state, *call = flet_begin(&state, module, status, ".NET");
    flet_fail(call, "FLET3110", net->failure != NULL ? net->failure : "Out of memory.");
    flet_give_null(result);
    flet_end(call);
    return false;
}

static void flet_dotnet_call(FletDotnet *net, int32_t entry, void *module, const FletValue *args, FletValue *result, void *status) {
    if (__atomic_load_n(&net->started, __ATOMIC_ACQUIRE) || flet_dotnet_start(net, module, result, status))
        net->entries[entry](module, args, result, status);
}

#endif /* FLETLLVM_DOTNET_H */
