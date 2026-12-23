/* What the C of a program's extern functions stands on (FROGLET_SPEC.md §14.6). Cli/ExternUnit.flet writes one C
 * function a declaration: it turns the Froglet values into C ones with what is here, calls the library, and turns the
 * answer back. A value that does not fit its C type fails with FLET2005 before the call: nothing is cut short.
 *
 * Who owns what: a String goes in as a copy freed after the call; a list's elements go in as a copy at their C width,
 * freed after the call, and what the library left there goes back into the list. The library cannot be told where the
 * copy ends but by the count it is given, so what it writes past it is not seen here: a binding checks its lengths.
 */
#ifndef FLETLLVM_EXTERN_H
#define FLETLLVM_EXTERN_H

#include <dlfcn.h>
#include <float.h>
#include <stdatomic.h>
#include <stdio.h>
#include <string.h>
#include <sys/stat.h>
#ifdef __APPLE__
#include <mach-o/dyld.h>
#endif
#include "fletllvm-full-rt.h"

#define FLETLLVM_EXTERN_UNUSED __attribute__((unused)) static

/* A library: the name the program gives it and its file, a full path without links worked out when the program was
 * built from the project's manifest. Nothing else says where it is. */
typedef struct FletLlvmLibrary {
    const char *name;
    const char *path;
    void *_Atomic handle;
    char *_Atomic failure;
} FletLlvmLibrary;

typedef struct FletLlvmSymbol {
    FletLlvmLibrary *library;
    const char *name;
    void *_Atomic address;
    char *_Atomic failure;
} FletLlvmSymbol;

/* A failure's text lasts as long as the program, whoever still holds the Error: one a library or a symbol. */
static const char *extern_failure(char *_Atomic *kept, const char *what, const char *name, const char *in, const char *why) {
    char *text = *kept;
    if (text != NULL)
        return text;
    size_t size = strlen(what) + strlen(name) + strlen(in) + strlen(why) + 32;
    text = (char *)malloc(size);
    if (text == NULL)
        return "A native library is missing.";
    snprintf(text, size, what, name, in, why);
    char *none = NULL;
    if (!atomic_compare_exchange_strong(kept, &none, text)) {
        free(text);
        text = none;
    }
    return text;
}

/* Whether the file at `path` is in the process: DYLD_LIBRARY_PATH makes dlopen take another file of the same name. */
static bool extern_is_loaded(const char *path) {
#ifdef __APPLE__
    struct stat wanted, found;
    const char *base = strrchr(path, '/');
    if (base == NULL || stat(path, &wanted) != 0)
        return false;
    for (uint32_t i = 0; i < _dyld_image_count(); i++) {
        const char *name = _dyld_get_image_name(i);
        const char *end = name != NULL ? strrchr(name, '/') : NULL;
        if (end != NULL && strcmp(end, base) == 0 && stat(name, &found) == 0 && found.st_ino == wanted.st_ino && found.st_dev == wanted.st_dev)
            return true;
    }
    return false;
#else
    (void)path;
    return true;
#endif
}

/* The address of a symbol, the library loaded at the first call that needs it. NULL after a failure: the next call
 * tries again. */
FLETLLVM_EXTERN_UNUSED void *extern_symbol(FletLlvmSymbol *symbol, FrogletStatus *status) {
    void *address = symbol->address;
    if (address != NULL)
        return address;
    FletLlvmLibrary *library = symbol->library;
    void *handle = library->handle;
    if (handle == NULL) {
        handle = dlopen(library->path, RTLD_NOW | RTLD_LOCAL);
        if (handle == NULL || !extern_is_loaded(library->path)) {
            const char *why = handle == NULL ? dlerror() : "another file of that name was loaded in its place";
            froglet_fail(status, "FLET3102", extern_failure(&library->failure, "Native library '%s' could not be loaded from '%s': %s.",
                library->name, library->path, why != NULL ? why : "no reason given"));
            return NULL;
        }
        library->handle = handle;
    }
    address = dlsym(handle, symbol->name);
    if (address == NULL) {
        froglet_fail(status, "FLET3103", extern_failure(&symbol->failure, "Native library '%s' ('%s') has no symbol '%s'.",
            library->name, library->path, symbol->name));
        return NULL;
    }
    symbol->address = address;
    return address;
}

/* `wrong` is the text of the failure, written with the program: it names the parameter and its type. */
FLETLLVM_EXTERN_UNUSED bool extern_flag(const FrogletValue *arg, const char *wrong, FrogletStatus *status) {
    if (arg->kind != FROGLET_BOOL) {
        froglet_fail(status, "FLET2005", wrong);
        return false;
    }
    return froglet_as_bool(*arg);
}

FLETLLVM_EXTERN_UNUSED int64_t extern_whole(const FrogletValue *arg, int64_t least, int64_t most, const char *wrong, FrogletStatus *status) {
    if (arg->kind != FROGLET_INTEGER || froglet_as_i64(*arg) < least || froglet_as_i64(*arg) > most) {
        froglet_fail(status, "FLET2005", wrong);
        return 0;
    }
    return froglet_as_i64(*arg);
}

/* `most`: DBL_MAX for a Float, FLT_MAX for a Float32. The infinities and NaN are numbers of both. */
FLETLLVM_EXTERN_UNUSED double extern_real(const FrogletValue *arg, double most, const char *wrong, FrogletStatus *status) {
    double value = arg->kind == FROGLET_INTEGER ? (double)froglet_as_i64(*arg) : arg->kind == FROGLET_FLOAT ? froglet_as_f64(*arg) : 0.0;
    if ((arg->kind != FROGLET_INTEGER && arg->kind != FROGLET_FLOAT) || (isfinite(value) && fabs(value) > most)) {
        froglet_fail(status, "FLET2005", wrong);
        return 0.0;
    }
    return value;
}

/* A String as a copy in UTF-8 ending with a zero, to be freed. */
FLETLLVM_EXTERN_UNUSED char *extern_text(const FrogletValue *arg, bool nullable, const char *wrong, FrogletStatus *status) {
    if (arg->kind == FROGLET_NULL && nullable)
        return NULL;
    if (arg->kind != FROGLET_STRING) {
        froglet_fail(status, "FLET2005", wrong);
        return NULL;
    }
    const FrogletString *text = froglet_as_text(*arg);
    for (int64_t i = 0; i < text->length; i++) {
        if (froglet_text_unit(text, i) == 0) {
            froglet_fail(status, "FLET2005", "A String holding U+0000 cannot be a C string, which ends there: pass its bytes as a list.");
            return NULL;
        }
    }
    char *copy = froglet_text_to_cstr(text);
    if (copy == NULL)
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A String could not be copied for a native library.");
    return copy;
}

FLETLLVM_EXTERN_UNUSED void *extern_pointer(const FrogletValue *arg, const char *wrong, FrogletStatus *status) {
    return (void *)(intptr_t)extern_whole(arg, INT64_MIN, INT64_MAX, wrong, status);
}

typedef enum FletLlvmElement { EXTERN_INT32, EXTERN_UINT32, EXTERN_FLOAT32, EXTERN_FLOAT64 } FletLlvmElement;

/* A list given to a library: the list, kept while the call lasts, and its elements at their C width. */
typedef struct FletLlvmArray {
    FrogletValue list;
    void *items;
    int64_t count;
    FletLlvmElement element;
} FletLlvmArray;

/* `reference`: the parameter is `ref`, and the argument the place the list is in. */
FLETLLVM_EXTERN_UNUSED void extern_open(FletLlvmModule *mod, FletLlvmArray *array, FletLlvmElement element, const FrogletValue *arg, bool reference,
    const char *wrong, FrogletStatus *status) {
    array->element = element;
    if (froglet_failed(status))
        return;
    if (reference)
        fletllvm_ref_load(mod, arg, &array->list, status);
    else
        froglet_assign(&array->list, *arg);
    if (froglet_failed(status))
        return;
    FrogletList *list = array->list.kind == FROGLET_LIST ? froglet_as_list(array->list) : NULL;
    if (list == NULL || !list->definition->holds_references) {
        froglet_fail(status, "FLET2005", wrong);
        return;
    }
    size_t width = element == EXTERN_FLOAT64 ? sizeof(double) : sizeof(uint32_t);
    /* One element at least: a library that is told 0 still gets an address of its own. */
    array->items = malloc(((size_t)list->count + 1) * width);
    if (array->items == NULL) {
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A list could not be copied for a native library.");
        return;
    }
    const FrogletValue *from = (const FrogletValue *)list->items;
    for (int64_t i = 0; i < list->count && !froglet_failed(status); i++) {
        switch (element) {
        case EXTERN_INT32:
            ((int32_t *)array->items)[i] = (int32_t)extern_whole(&from[i], INT32_MIN, INT32_MAX, wrong, status);
            break;
        case EXTERN_UINT32:
            ((uint32_t *)array->items)[i] = (uint32_t)extern_whole(&from[i], 0, UINT32_MAX, wrong, status);
            break;
        case EXTERN_FLOAT32:
            ((float *)array->items)[i] = (float)extern_real(&from[i], FLT_MAX, wrong, status);
            break;
        case EXTERN_FLOAT64:
            ((double *)array->items)[i] = extern_real(&from[i], DBL_MAX, wrong, status);
            break;
        }
    }
    array->count = list->count;
}

/* What the library left in the elements, back in the list when the call was made, and the copy freed. The list still
 * holds the numbers it held: a number has nothing to release. */
FLETLLVM_EXTERN_UNUSED void extern_close(FletLlvmArray *array, bool called) {
    if (called) {
        FrogletList *list = froglet_as_list(array->list);
        FrogletValue *to = (FrogletValue *)list->items;
        for (int64_t i = 0; i < array->count && i < list->count; i++) {
            switch (array->element) {
            case EXTERN_INT32:
                to[i] = froglet_from_i64(((const int32_t *)array->items)[i]);
                break;
            case EXTERN_UINT32:
                to[i] = froglet_from_i64(((const uint32_t *)array->items)[i]);
                break;
            case EXTERN_FLOAT32:
                to[i] = froglet_from_f64(((const float *)array->items)[i]);
                break;
            case EXTERN_FLOAT64:
                to[i] = froglet_from_f64(((const double *)array->items)[i]);
                break;
            }
        }
    }
    free(array->items);
    froglet_release(&array->list);
}

FLETLLVM_EXTERN_UNUSED void extern_give_text(const char *text, bool nullable, const char *missing, FrogletValue *out, FrogletStatus *status) {
    if (text != NULL)
        froglet_move(out, froglet_text_from_utf8((const uint8_t *)text, strlen(text), status));
    else if (nullable)
        froglet_move(out, froglet_null());
    else
        froglet_fail(status, "FLET3105", missing);
}

FLETLLVM_EXTERN_UNUSED void extern_give_pointer(const void *pointer, const char *missing, FrogletValue *out, FrogletStatus *status) {
    if (pointer != NULL)
        froglet_move(out, froglet_from_i64((int64_t)(intptr_t)pointer));
    else
        froglet_fail(status, "FLET3105", missing);
}

FLETLLVM_EXTERN_UNUSED void extern_give_large(uint64_t value, FrogletValue *out, FrogletStatus *status) {
    if (value <= (uint64_t)INT64_MAX)
        froglet_move(out, froglet_from_i64((int64_t)value));
    else
        froglet_fail(status, "FLET2003", "A native library returned a UInt64 past what an Int holds.");
}

#endif
