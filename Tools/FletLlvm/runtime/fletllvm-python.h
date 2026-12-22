/* What the shims of a program's Python files stand on (Tools/FletSelfHost/Foreign/PythonPlan.flet): libpython, loaded by the
 * first call that needs it, and the values that cross. A shim holds only tables, of what each function takes and gives; the
 * functions here read them. No header of Python is needed to build: libpython's functions are looked up by name, and what is
 * inside its objects is never read.
 *
 * Each shim includes the first part. The second is compiled once in a program, by the C file that defines
 * FLETLLVM_PYTHON_RUNTIME and flet_python_home. */
#ifndef FLETLLVM_PYTHON_H
#define FLETLLVM_PYTHON_H

#include "fletllvm-foreign.h"

/* ── The tables of a shim ── */

enum {
    FLET_PY_NONE, FLET_PY_BOOL, FLET_PY_INT, FLET_PY_FLOAT, FLET_PY_TEXT, FLET_PY_BYTES, FLET_PY_LIST, FLET_PY_TUPLE, FLET_PY_SET,
    FLET_PY_DICT, FLET_PY_OPTION, FLET_PY_RECORD, FLET_PY_ENUM, FLET_PY_OBJECT, FLET_PY_FUNCTION, FLET_PY_ANY
};

typedef struct FletPythonType {
    int32_t kind;
    const char *written;                            /* the annotation, for a message */
    const struct FletPythonType *first, *second;    /* an element, the value of an optional one; a dict's key and value */
    void *made;                                     /* a FletPythonRecord, FletPythonEnum, FletPythonClass or FletPythonTakes */
} FletPythonType;

/* A file of the project, whose text the program holds. */
typedef struct FletPythonFile {
    const char *name, *path;
    const char *text;
    size_t length;
    bool is_package;
} FletPythonFile;

typedef struct FletPythonModule {
    const char *name;                               /* as Python imports it */
    const FletPythonFile *files;                    /* those it is made of, when it is the project's */
    int32_t file_count;
    const char *const *folders;                     /* where Python looks for what those import besides, NULL last */
    struct FletPythonRecord *const *records;        /* the types it gives the program, NULL last */
    struct FletPythonEnum *const *enums;
    struct FletPythonClass *const *classes;
    void *loaded;                                   /* the module, once imported */
} FletPythonModule;

typedef struct FletPythonField {
    const char *name;
    const FletPythonType *type;
} FletPythonField;

/* `number` is the type's place in the program's own tables (ForeignBuild's shims.c). */
enum { FLET_PY_FIELDS, FLET_PY_PLACES, FLET_PY_KEYS };
typedef struct FletPythonRecord {
    FletPythonModule *module;
    const char *name;
    const int32_t *number;
    int32_t shape;                                  /* an object with these fields, a tuple of them, or a dict with these keys */
    int32_t count;
    const FletPythonField *fields;
    void *class_, *names;
} FletPythonRecord;

typedef struct FletPythonEnum {
    FletPythonModule *module;
    const char *name;
    const int32_t *number;
    int32_t count;
    const char *const *members;
    void *class_, **values;
} FletPythonEnum;

typedef struct FletPythonClass {
    FletPythonModule *module;
    const char *name;
    const int32_t *number;
    void *class_;
} FletPythonClass;

/* What a function of the program that Python calls takes and gives. */
typedef struct FletPythonTakes {
    int32_t count;
    const FletPythonType *const *parameters;
    const FletPythonType *result;
} FletPythonTakes;

enum { FLET_PY_PLACED, FLET_PY_NAMED, FLET_PY_REST, FLET_PY_OTHERS };
typedef struct FletPythonParameter {
    const char *name;
    const FletPythonType *type;
    int32_t at;                                     /* its place among the program's arguments */
    int32_t how;                                    /* by its place, by its name, `*name`, `**name` */
    bool may_lack;                                  /* null is one not given: Python's own default is used */
    bool only_placed;
} FletPythonParameter;

enum { FLET_PY_CALL, FLET_PY_MAKE, FLET_PY_METHOD, FLET_PY_READ, FLET_PY_WRITE, FLET_PY_READ_OF, FLET_PY_WRITE_OF };
typedef struct FletPythonFunction {
    FletPythonModule *module;
    FletPythonClass *owner;                         /* the class it belongs to, or NULL */
    const char *name;
    int32_t act;                                    /* the last two are of an object, which is the first argument */
    int32_t count;
    const FletPythonParameter *parameters;
    const FletPythonType *result;
    const int32_t *outcome;                         /* the program's Result, when an exception is its Err; or NULL */
    void *target, *known;
} FletPythonFunction;

void flet_python_run(FletPythonFunction *function, void *module, const FletValue *args, FletValue *result, void *status);

/* Which Python the build found, and where another one may be when it is gone: Tools/FletSelfHost/Foreign/PythonHome.flet. */
typedef struct FletPythonHome {
    const char *library, *executable;
    int32_t minor;
    const char *const *places;                      /* folders of installations, `%` for 3's minor version, NULL last */
    const char *const *libraries;                   /* libpython in such a folder */
    FletPythonModule *const *modules;               /* the program's Python modules, NULL last */
} FletPythonHome;

extern const FletPythonHome flet_python_home;

#endif /* FLETLLVM_PYTHON_H */

/* ═════════════════════════════════════════════════════════════════════════════════════════════════════════════════════ */

#ifdef FLETLLVM_PYTHON_RUNTIME

#include <dirent.h>
#include <dlfcn.h>
#include <pthread.h>
#include <stdarg.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/stat.h>
#include <unistd.h>
#include <wchar.h>
#ifdef __APPLE__
#include <mach-o/dyld.h>
#endif

typedef struct PyObject PyObject;
typedef ptrdiff_t Py_ssize_t;

/* As Python's stable ABI lays it out. */
typedef struct PyMethodDef {
    const char *ml_name;
    void *ml_meth;
    int ml_flags;
    const char *ml_doc;
} PyMethodDef;

enum { METH_NOARGS = 0x0004, METH_KEYWORDS = 0x0002, METH_FASTCALL = 0x0080, Py_file_input = 257 };
#define PY_VECTORCALL_ARGUMENTS_OFFSET ((size_t)1 << (8 * sizeof(size_t) - 1))

/* What is used of libpython, by name: every function here is in the versions from 3.9 on. */
#define FLET_PY_FUNCTIONS(X) \
    X(const char *, Py_GetVersion, (void)) \
    X(int, Py_IsInitialized, (void)) \
    X(void, Py_InitializeEx, (int)) \
    X(int, Py_FinalizeEx, (void)) \
    X(void *, PyEval_SaveThread, (void)) \
    X(void, PyEval_RestoreThread, (void *)) \
    X(int, PyGILState_Ensure, (void)) \
    X(void, PyGILState_Release, (int)) \
    X(PyObject *, Py_CompileString, (const char *, const char *, int)) \
    X(PyObject *, PyEval_EvalCode, (PyObject *, PyObject *, PyObject *)) \
    X(PyObject *, PyImport_ImportModule, (const char *)) \
    X(PyObject *, PyImport_AddModule, (const char *)) \
    X(PyObject *, PyModule_GetDict, (PyObject *)) \
    X(void, Py_IncRef, (PyObject *)) \
    X(void, Py_DecRef, (PyObject *)) \
    X(PyObject *, PyObject_GetAttr, (PyObject *, PyObject *)) \
    X(int, PyObject_SetAttr, (PyObject *, PyObject *, PyObject *)) \
    X(PyObject *, PyObject_GetAttrString, (PyObject *, const char *)) \
    X(int, PyObject_SetAttrString, (PyObject *, const char *, PyObject *)) \
    X(PyObject *, PyObject_Vectorcall, (PyObject *, PyObject *const *, size_t, PyObject *)) \
    X(PyObject *, PyObject_VectorcallMethod, (PyObject *, PyObject *const *, size_t, PyObject *)) \
    X(PyObject *, PyObject_Str, (PyObject *)) \
    X(PyObject *, PyObject_Type, (PyObject *)) \
    X(int, PyObject_IsInstance, (PyObject *, PyObject *)) \
    X(int, PyObject_IsTrue, (PyObject *)) \
    X(int, PyCallable_Check, (PyObject *)) \
    X(PyObject *, PyLong_FromLongLong, (long long)) \
    X(long long, PyLong_AsLongLongAndOverflow, (PyObject *, int *)) \
    X(PyObject *, PyFloat_FromDouble, (double)) \
    X(double, PyFloat_AsDouble, (PyObject *)) \
    X(PyObject *, PyBool_FromLong, (long)) \
    X(PyObject *, PyUnicode_DecodeUTF8, (const char *, Py_ssize_t, const char *)) \
    X(PyObject *, PyUnicode_InternFromString, (const char *)) \
    X(const char *, PyUnicode_AsUTF8AndSize, (PyObject *, Py_ssize_t *)) \
    X(PyObject *, PyUnicode_AsEncodedString, (PyObject *, const char *, const char *)) \
    X(PyObject *, PyBytes_FromStringAndSize, (const char *, Py_ssize_t)) \
    X(PyObject *, PyBytes_FromObject, (PyObject *)) \
    X(int, PyBytes_AsStringAndSize, (PyObject *, char **, Py_ssize_t *)) \
    X(PyObject *, PyList_New, (Py_ssize_t)) \
    X(int, PyList_SetItem, (PyObject *, Py_ssize_t, PyObject *)) \
    X(PyObject *, PyList_GetItem, (PyObject *, Py_ssize_t)) \
    X(Py_ssize_t, PyList_Size, (PyObject *)) \
    X(PyObject *, PyTuple_New, (Py_ssize_t)) \
    X(int, PyTuple_SetItem, (PyObject *, Py_ssize_t, PyObject *)) \
    X(PyObject *, PyTuple_GetItem, (PyObject *, Py_ssize_t)) \
    X(Py_ssize_t, PyTuple_Size, (PyObject *)) \
    X(PyObject *, PySequence_List, (PyObject *)) \
    X(PyObject *, PyDict_New, (void)) \
    X(int, PyDict_SetItem, (PyObject *, PyObject *, PyObject *)) \
    X(PyObject *, PyDict_GetItemWithError, (PyObject *, PyObject *)) \
    X(int, PyDict_Next, (PyObject *, Py_ssize_t *, PyObject **, PyObject **)) \
    X(Py_ssize_t, PyDict_Size, (PyObject *)) \
    X(PyObject *, PySet_New, (PyObject *)) \
    X(int, PySet_Add, (PyObject *, PyObject *)) \
    X(PyObject *, PyErr_Occurred, (void)) \
    X(void, PyErr_Clear, (void)) \
    X(void, PyErr_SetObject, (PyObject *, PyObject *)) \
    X(void, PyErr_SetString, (PyObject *, const char *)) \
    X(PyObject *, PyCFunction_NewEx, (PyMethodDef *, PyObject *, PyObject *)) \
    X(PyObject *, PyCapsule_New, (void *, const char *, void (*)(PyObject *))) \
    X(void *, PyCapsule_GetPointer, (PyObject *, const char *)) \
    X(int, Py_EnterRecursiveCall, (const char *)) \
    X(void, Py_LeaveRecursiveCall, (void))

/* Those that some versions lack: NULL there. */
#define FLET_PY_FUNCTIONS_OF_SOME(X) \
    X(void *, PyInitConfig_Create, (void)) \
    X(void, PyInitConfig_Free, (void *)) \
    X(int, PyInitConfig_SetInt, (void *, const char *, int64_t)) \
    X(int, PyInitConfig_SetStr, (void *, const char *, const char *)) \
    X(int, PyInitConfig_SetStrList, (void *, const char *, size_t, char *const *)) \
    X(int, PyInitConfig_GetError, (void *, const char **)) \
    X(int, Py_InitializeFromInitConfig, (void *)) \
    X(void, Py_SetProgramName, (const wchar_t *)) \
    X(PyObject *, PyErr_GetRaisedException, (void)) \
    X(void, PyErr_Fetch, (PyObject **, PyObject **, PyObject **)) \
    X(void, PyErr_NormalizeException, (PyObject **, PyObject **, PyObject **))

static struct {
#define X(RESULT, NAME, TAKES) RESULT (*NAME) TAKES;
    FLET_PY_FUNCTIONS(X)
    FLET_PY_FUNCTIONS_OF_SOME(X)
#undef X
} py;

/* Python's own objects the code below compares with, and what the prelude gives. */
static struct {
    PyObject *none, *yes, *no;
    PyObject *type, *long_, *float_, *str, *bytes, *bytearray, *list, *tuple, *dict, *set, *frozenset;
    PyObject *runtime_error, *type_error;
    PyObject *froglet_error, *own_error, *add_files;
} py_known;

static struct {
    pthread_mutex_t lock;
    int32_t ready;
    bool is_ours;           /* started here, not found running in the process */
    bool has_ended;
    bool has_written;       /* Python wrote since the last flush */
    pthread_t starter;
    pthread_key_t ends;     /* gives back a thread's state when the thread ends */
} flet_py = { .lock = PTHREAD_MUTEX_INITIALIZER };

/* ── Texts ── */

typedef struct FletPyText {
    char *text;
    size_t length, room;
} FletPyText;

static void flet_py_say(FletPyText *to, const char *format, ...) {
    va_list values, again;
    va_start(values, format);
    va_copy(again, values);
    int size = vsnprintf(NULL, 0, format, values);
    va_end(values);
    if (size >= 0 && to->length + (size_t)size + 1 > to->room) {
        size_t room = (to->length + (size_t)size + 1) * 2;
        char *grown = (char *)realloc(to->text, room);
        if (grown != NULL) {
            to->text = grown;
            to->room = room;
        }
    }
    if (size >= 0 && to->length + (size_t)size + 1 <= to->room) {
        vsnprintf(to->text + to->length, (size_t)size + 1, format, again);
        to->length += (size_t)size;
    }
    va_end(again);
}

/* ── Python's lock ── */

static _Thread_local struct {
    void *state;            /* this thread's, kept from one call to the next */
    int ensured;
    bool holds;
} flet_py_thread;

/* Takes Python's lock for this thread, unless it has it; whether it took it, for flet_py_let. */
static bool flet_py_take(void) {
    if (flet_py_thread.holds)
        return false;
    if (flet_py.is_ours && flet_py_thread.state != NULL) {
        py.PyEval_RestoreThread(flet_py_thread.state);
    } else {
        flet_py_thread.ensured = py.PyGILState_Ensure();
        if (flet_py.is_ours)
            pthread_setspecific(flet_py.ends, &flet_py);
    }
    flet_py_thread.holds = true;
    return true;
}

static void flet_py_let(bool took) {
    if (!took)
        return;
    flet_py_thread.holds = false;
    if (flet_py.is_ours)
        flet_py_thread.state = py.PyEval_SaveThread();
    else
        py.PyGILState_Release(flet_py_thread.ensured);
}

static void flet_py_thread_ends(void *unused) {
    (void)unused;
    if (flet_py.has_ended || flet_py_thread.state == NULL)
        return;
    py.PyEval_RestoreThread(flet_py_thread.state);
    flet_py_thread.state = NULL;
    py.PyGILState_Release(flet_py_thread.ensured);
}

/* ── Exceptions ── */

/* The exception now raised, which is no longer; NULL when there is none. */
static PyObject *flet_py_raised(void) {
    if (py.PyErr_GetRaisedException != NULL)
        return py.PyErr_GetRaisedException();
    PyObject *type = NULL, *value = NULL, *trace = NULL;
    py.PyErr_Fetch(&type, &value, &trace);
    py.PyErr_NormalizeException(&type, &value, &trace);
    if (value != NULL && trace != NULL)
        py.PyObject_SetAttrString(value, "__traceback__", trace);
    py.Py_DecRef(type);
    py.Py_DecRef(trace);
    return value;
}

/* The UTF-8 of a str, and in `*held` what holds it; NULL when it is not one. A lone surrogate becomes `?`. */
static const char *flet_py_utf8(PyObject *text, Py_ssize_t *length, PyObject **held) {
    *held = NULL;
    const char *utf8 = text == NULL ? NULL : py.PyUnicode_AsUTF8AndSize(text, length);
    if (utf8 != NULL || text == NULL)
        return utf8;
    py.PyErr_Clear();
    char *bytes = NULL;
    *held = py.PyUnicode_AsEncodedString(text, "utf-8", "replace");
    if (*held == NULL || py.PyBytes_AsStringAndSize(*held, &bytes, length) != 0)
        py.PyErr_Clear();
    return bytes;
}

/* An attribute of `object` that is a str, or str(object) when `name` is NULL, copied; NULL when there is none. */
static char *flet_py_text_of(PyObject *object, const char *name) {
    PyObject *text = object == NULL ? NULL : name == NULL ? py.PyObject_Str(object) : py.PyObject_GetAttrString(object, name);
    PyObject *held = NULL;
    Py_ssize_t length = 0;
    const char *utf8 = flet_py_utf8(text, &length, &held);
    char *copied = utf8 == NULL ? NULL : (char *)malloc((size_t)length + 1);
    if (copied != NULL) {
        memcpy(copied, utf8, (size_t)length);
        copied[length] = '\0';
    }
    py.Py_DecRef(held);
    py.Py_DecRef(text);
    py.PyErr_Clear();
    return copied;
}

static char *flet_py_type_name(PyObject *object) {
    PyObject *type = py.PyObject_Type(object);
    char *name = flet_py_text_of(type, "__name__");
    py.Py_DecRef(type);
    return name;
}

/* The exception now raised is the call's failure: an Error whose code is the name of its class. */
static void flet_py_fail_raised(FletCall *call) {
    PyObject *raised = flet_py_raised();
    if (raised == NULL) {
        flet_fail(call, "FLET3110", "Python failed without saying why.");
        return;
    }
    char *code = flet_py_type_name(raised);
    char *message = flet_py_text_of(raised, NULL);
    flet_fail(call, code != NULL ? code : "PythonError", message != NULL ? message : "");
    free(code);
    free(message);
    py.Py_DecRef(raised);
}

static PyObject *flet_py_made(FletCall *call, PyObject *object) {
    if (object == NULL)
        flet_py_fail_raised(call);
    return object;
}

static void flet_py_fail_saying(FletCall *call, const char *code, const char *format, ...) {
    va_list values;
    char message[1024];
    va_start(values, format);
    vsnprintf(message, sizeof message, format, values);
    va_end(values);
    flet_fail(call, code, message);
}

/* What Python gave is not of the type its annotation says. */
static void flet_py_misfit(FletCall *call, const FletPythonType *type, PyObject *object) {
    py.PyErr_Clear();
    char *name = flet_py_type_name(object);
    flet_py_fail_saying(call, "FLET2005", "'%s' says it gives '%s', and gave '%s'.", call->name, type->written, name != NULL ? name : "?");
    free(name);
}

/* ── Which Python ── */

static bool flet_py_is_file(const char *path) {
    struct stat found;
    return stat(path, &found) == 0 && !S_ISDIR(found.st_mode);
}

/* `pattern` with `%` replaced by the minor version, and a leading `~` by the home folder. */
static char *flet_py_fill(const char *pattern, int minor) {
    FletPyText made = { 0 };
    const char *home = getenv("HOME");
    if (*pattern == '~') {
        flet_py_say(&made, "%s", home != NULL ? home : "");
        pattern++;
    }
    for (; *pattern != '\0'; pattern++) {
        if (*pattern == '%')
            flet_py_say(&made, "%d", minor);
        else
            flet_py_say(&made, "%c", *pattern);
    }
    return made.text;
}

static void *flet_py_open(const char *library, FletPyText *tried) {
    void *handle = library != NULL && flet_py_is_file(library) ? dlopen(library, RTLD_NOW | RTLD_GLOBAL) : NULL;
    if (handle == NULL && library != NULL)
        flet_py_say(tried, "%s%s", tried->length > 0 ? ", " : "", library);
    return handle;
}

/* ── Values ── */

static PyObject *flet_py_out(FletCall *call, const FletPythonType *type, const FletValue *value);
static void flet_py_in(FletCall *call, const FletPythonType *type, PyObject *object, FletValue *to);
static bool flet_py_import(FletCall *call, FletPythonModule *module);

/* An attribute of a module, kept in `*place`. */
static PyObject *flet_py_find(FletCall *call, FletPythonModule *module, const char *name, void **place) {
    PyObject *known = (PyObject *)__atomic_load_n(place, __ATOMIC_ACQUIRE);
    if (known != NULL || !flet_py_import(call, module))
        return known;
    known = flet_py_made(call, py.PyObject_GetAttrString((PyObject *)module->loaded, name));
    __atomic_store_n(place, known, __ATOMIC_RELEASE);
    return known;
}

static void flet_py_release(void *object) {
    if (flet_py.has_ended)
        return;
    bool took = flet_py_take();
    py.Py_DecRef((PyObject *)object);
    flet_py_let(took);
}

static void flet_py_drop_all(FletValue *values, int64_t count) {
    for (int64_t k = 0; k < count; k++)
        flet_drop(&values[k]);
}

/* The Python object of a value of the program, a new reference; NULL when the call fails. */
static PyObject *flet_py_out(FletCall *call, const FletPythonType *type, const FletValue *value) {
    if (flet_failed(call))
        return NULL;
    if (flet_is_null(value) && type->kind != FLET_PY_OPTION && type->kind != FLET_PY_NONE) {
        flet_py_fail_saying(call, "FLET2005", "'%s' expects '%s', and was given null.", call->name, type->written);
        return NULL;
    }
    switch (type->kind) {
    case FLET_PY_NONE:
        py.Py_IncRef(py_known.none);
        return py_known.none;
    case FLET_PY_OPTION:
        if (flet_is_null(value)) {
            py.Py_IncRef(py_known.none);
            return py_known.none;
        }
        return flet_py_out(call, type->first, value);
    case FLET_PY_BOOL: {
        bool given = flet_to_bool(call, value);
        return flet_failed(call) ? NULL : flet_py_made(call, py.PyBool_FromLong(given));
    }
    case FLET_PY_INT: {
        int64_t given = flet_to_int(call, value, 'l');
        return flet_failed(call) ? NULL : flet_py_made(call, py.PyLong_FromLongLong(given));
    }
    case FLET_PY_FLOAT: {
        double given = flet_to_real(call, value);
        return flet_failed(call) ? NULL : flet_py_made(call, py.PyFloat_FromDouble(given));
    }
    case FLET_PY_TEXT: {
        size_t length = 0;
        const char *given = flet_to_bytes(call, value, &length);
        return given == NULL ? NULL : flet_py_made(call, py.PyUnicode_DecodeUTF8(given, (Py_ssize_t)length, "replace"));
    }
    case FLET_PY_LIST: {
        size_t count = flet_count(call, value);
        PyObject *list = flet_failed(call) ? NULL : flet_py_made(call, py.PyList_New((Py_ssize_t)count));
        for (size_t k = 0; list != NULL && k < count; k++) {
            FletValue item = flet_item(call, value, (int64_t)k);
            PyObject *made = flet_py_out(call, type->first, &item);
            if (made == NULL) {
                py.Py_DecRef(list);
                return NULL;
            }
            py.PyList_SetItem(list, (Py_ssize_t)k, made);
        }
        return list;
    }
    }
    flet_py_fail_saying(call, "FLET3110", "'%s' takes '%s', which frog does not give to Python.", call->name, type->written);
    return NULL;
}

/* The value of the program for a Python object, which is borrowed: null when the call fails. */
static void flet_py_in(FletCall *call, const FletPythonType *type, PyObject *object, FletValue *to) {
    flet_give_null(to);
    if (flet_failed(call) || object == NULL)
        return;
    switch (type->kind) {
    case FLET_PY_NONE:
        return;
    case FLET_PY_OPTION:
        if (object != py_known.none)
            flet_py_in(call, type->first, object, to);
        return;
    case FLET_PY_BOOL:
        if (object == py_known.yes || object == py_known.no)
            flet_give_bool(to, object == py_known.yes);
        else
            flet_py_misfit(call, type, object);
        return;
    case FLET_PY_INT: {
        int over = 0;
        long long given = py.PyLong_AsLongLongAndOverflow(object, &over);
        if (over != 0)
            flet_py_fail_saying(call, "FLET2003", "'%s' gave an int of more than 64 bits, which an Int cannot hold.", call->name);
        else if (given == -1 && py.PyErr_Occurred() != NULL)
            flet_py_misfit(call, type, object);
        else
            flet_give_int(to, given);
        return;
    }
    case FLET_PY_FLOAT: {
        double given = py.PyFloat_AsDouble(object);
        if (given == -1 && py.PyErr_Occurred() != NULL)
            flet_py_misfit(call, type, object);
        else
            flet_give_real(to, given);
        return;
    }
    case FLET_PY_TEXT: {
        PyObject *held;
        Py_ssize_t length = 0;
        const char *given = flet_py_utf8(object, &length, &held);
        if (given == NULL)
            flet_py_misfit(call, type, object);
        else
            flet_give_bytes(call, to, given, (size_t)length);
        py.Py_DecRef(held);
        return;
    }
    case FLET_PY_LIST: {
        PyObject *list = flet_py_made(call, py.PySequence_List(object));
        Py_ssize_t count = list == NULL ? 0 : py.PyList_Size(list);
        FletValue *items = list == NULL ? NULL : (FletValue *)flet_room(call, (size_t)count * sizeof *items);
        for (Py_ssize_t k = 0; items != NULL && k < count; k++)
            flet_py_in(call, type->first, py.PyList_GetItem(list, k), &items[k]);
        if (items != NULL)
            flet_give_list(call, to, items, count);
        py.Py_DecRef(list);
        return;
    }
    }
    flet_py_fail_saying(call, "FLET3110", "'%s' gives '%s', which frog does not take from Python.", call->name, type->written);
}

/* ── What Python writes ── */

/* Goes to the C library's own stream, as what the program prints does: in the order of the calls. */
static PyObject *flet_py_write(PyObject *self, PyObject *const *args, Py_ssize_t count) {
    (void)self;
    int over = 0;
    long long number = count > 0 ? py.PyLong_AsLongLongAndOverflow(args[0], &over) : 0;
    FILE *stream = number == 2 ? stderr : stdout;
    char *bytes = NULL;
    Py_ssize_t length = 0;
    if (number == 2)
        fflush(stdout);
    if (count < 2) {
        fflush(stream);
    } else if (py.PyBytes_AsStringAndSize(args[1], &bytes, &length) != 0) {
        return NULL;
    } else {
        fwrite(bytes, 1, (size_t)length, stream);
        flet_py.has_written = true;
    }
    py.Py_IncRef(py_known.none);
    return py_known.none;
}

static PyMethodDef flet_py_write_method = { "write", (void *)flet_py_write, METH_FASTCALL, NULL };

static const char flet_py_prelude[] =
    "import io, os, sys\n"
    "import _frozen_importlib as _machinery, _frozen_importlib_external as _external\n"
    "\n"
    "class FrogletError(Exception):\n"
    "    '''An Error of the Froglet program, on its way through Python.'''\n"
    "    def __init__(self, code, message):\n"
    "        super().__init__(code, message)\n"
    "        self.code = code\n"
    "        self.message = message\n"
    "    def __str__(self):\n"
    "        return f'{self.code}: {self.message}'\n"
    "\n"
    "class _Stream(io.RawIOBase):\n"
    "    def __init__(self, number, name):\n"
    "        self.number = number\n"
    "        self.name = name\n"
    "    def writable(self):\n"
    "        return True\n"
    "    def fileno(self):\n"
    "        return self.number\n"
    "    def isatty(self):\n"
    "        return os.isatty(self.number)\n"
    "    def write(self, data):\n"
    "        data = bytes(data)\n"
    "        _write(self.number, data)\n"
    "        return len(data)\n"
    "    def flush(self):\n"
    "        _write(self.number)\n"
    "\n"
    "def _open(number, name, old, **how):\n"
    "    errors = getattr(old, 'errors', None) or 'backslashreplace'\n"
    "    return io.TextIOWrapper(_Stream(number, name), encoding='utf-8', errors=errors, newline='\\n', **how)\n"
    "\n"
    "sys.stdout = sys.__stdout__ = _open(1, '<stdout>', sys.stdout, write_through=True)\n"
    "sys.stderr = sys.__stderr__ = _open(2, '<stderr>', sys.stderr, line_buffering=True)\n"
    "\n"
    "class _Files(_external.SourceLoader):\n"
    "    '''The project's own files, from the text the program holds of them.'''\n"
    "    def __init__(self):\n"
    "        self.files = {}\n"
    "    def find_spec(self, name, path=None, target=None):\n"
    "        if name not in self.files:\n"
    "            return None\n"
    "        path, text, is_package = self.files[name]\n"
    "        spec = _machinery.ModuleSpec(name, self, origin=path, is_package=is_package)\n"
    "        spec.has_location = True\n"
    "        if is_package:\n"
    "            spec.submodule_search_locations.append(os.path.dirname(path))\n"
    "        return spec\n"
    "    def is_package(self, name):\n"
    "        return self.files[name][2]\n"
    "    def get_filename(self, name):\n"
    "        return self.files[name][0]\n"
    "    def get_source(self, name):\n"
    "        return _external.decode_source(self.files[name][1])\n"
    "    def get_data(self, path):\n"
    "        for file in self.files.values():\n"
    "            if file[0] == path:\n"
    "                return file[1]\n"
    "        with io.FileIO(path) as file:\n"
    "            return file.read()\n"
    "\n"
    "_files = _Files()\n"
    "sys.meta_path.insert(0, _files)\n"
    "\n"
    "def add_files(files, folders):\n"
    "    for name, path, text, is_package in files:\n"
    "        _files.files.setdefault(name, (path, text, is_package))\n"
    "    for folder in folders:\n"
    "        if folder not in sys.path and os.path.isdir(folder):\n"
    "            sys.path.insert(0, folder)\n";

/* ── Starting ── */

static bool flet_py_look_up(void *handle, FletPyText *problem) {
#define X(RESULT, NAME, TAKES) \
    *(void **)&py.NAME = dlsym(handle, #NAME); \
    if (py.NAME == NULL && problem->length == 0) \
        flet_py_say(problem, "it has no function %s", #NAME);
    FLET_PY_FUNCTIONS(X)
#undef X
#define X(RESULT, NAME, TAKES) *(void **)&py.NAME = dlsym(handle, #NAME);
    FLET_PY_FUNCTIONS_OF_SOME(X)
#undef X
    static const struct { const char *name; PyObject **place; bool points; } objects[] = {
        { "_Py_NoneStruct", &py_known.none, false }, { "_Py_TrueStruct", &py_known.yes, false }, { "_Py_FalseStruct", &py_known.no, false },
        { "PyType_Type", &py_known.type, false }, { "PyLong_Type", &py_known.long_, false }, { "PyFloat_Type", &py_known.float_, false },
        { "PyUnicode_Type", &py_known.str, false }, { "PyBytes_Type", &py_known.bytes, false },
        { "PyByteArray_Type", &py_known.bytearray, false }, { "PyList_Type", &py_known.list, false }, { "PyTuple_Type", &py_known.tuple, false },
        { "PyDict_Type", &py_known.dict, false }, { "PySet_Type", &py_known.set, false }, { "PyFrozenSet_Type", &py_known.frozenset, false },
        { "PyExc_RuntimeError", &py_known.runtime_error, true }, { "PyExc_TypeError", &py_known.type_error, true }
    };
    for (size_t k = 0; k < sizeof objects / sizeof objects[0]; k++) {
        void *found = dlsym(handle, objects[k].name);
        if (found == NULL && problem->length == 0)
            flet_py_say(problem, "it has no %s", objects[k].name);
        *objects[k].place = objects[k].points && found != NULL ? *(PyObject **)found : (PyObject *)found;
    }
    return problem->length == 0;
}

/* Python 3.14 and later say why they cannot start; the older ones would end the process. */
static bool flet_py_initialize(const char *executable, FletPyText *problem) {
    if (py.PyInitConfig_Create != NULL && py.Py_InitializeFromInitConfig != NULL) {
        void *config = py.PyInitConfig_Create();
        const char *said = NULL;
        bool good = config != NULL && py.PyInitConfig_SetStr(config, "executable", executable) == 0 &&
            py.PyInitConfig_SetInt(config, "utf8_mode", 1) == 0 && py.Py_InitializeFromInitConfig(config) == 0;
        if (!good && config != NULL)
            py.PyInitConfig_GetError(config, &said);
        if (!good)
            flet_py_say(problem, "it does not start: %s", said != NULL ? said : "out of memory");
        if (config != NULL)
            py.PyInitConfig_Free(config);
        return good;
    }
    static wchar_t name[4096];
    if (py.Py_SetProgramName != NULL && mbstowcs(name, executable, sizeof name / sizeof name[0] - 1) != (size_t)-1)
        py.Py_SetProgramName(name);
    py.Py_InitializeEx(0);
    return true;
}

static bool flet_py_run_prelude(FletCall *call) {
    PyObject *module = flet_py_made(call, py.PyImport_AddModule("_froglet"));
    PyObject *names = module == NULL ? NULL : py.PyModule_GetDict(module);
    PyObject *write = names == NULL ? NULL : flet_py_made(call, py.PyCFunction_NewEx(&flet_py_write_method, NULL, NULL));
    if (write == NULL || py.PyObject_SetAttrString(module, "_write", write) != 0)
        return false;
    py.Py_DecRef(write);
    PyObject *code = flet_py_made(call, py.Py_CompileString(flet_py_prelude, "<froglet>", Py_file_input));
    PyObject *done = code == NULL ? NULL : flet_py_made(call, py.PyEval_EvalCode(code, names, names));
    py.Py_DecRef(code);
    if (done == NULL)
        return false;
    py.Py_DecRef(done);
    py_known.froglet_error = flet_py_made(call, py.PyObject_GetAttrString(module, "FrogletError"));
    py_known.add_files = flet_py_made(call, py.PyObject_GetAttrString(module, "add_files"));
    return py_known.froglet_error != NULL && py_known.add_files != NULL;
}

/* The program ends: Python runs what was to run then (atexit), closes its files and waits for its threads, as when a
 * program of its own ends. Only the thread that started it may. */
static void flet_py_end(void) {
    if (flet_py.has_ended || !pthread_equal(flet_py.starter, pthread_self()))
        return;
    flet_py_take();
    flet_py.has_ended = true;
    py.Py_FinalizeEx();
}

static bool flet_py_start_locked(FletCall *call) {
    FletPyText problem = { 0 };
    void *handle = flet_py_open(flet_python_home.library, &problem);
    if (handle == NULL) {
        flet_py_fail_saying(call, "FLET3110", "No Python was found: looked for %s.", problem.text);
        free(problem.text);
        return false;
    }
    problem.length = 0;
    if (!flet_py_look_up(handle, &problem) || !flet_py_initialize(flet_python_home.executable, &problem)) {
        flet_py_fail_saying(call, "FLET3110", "%s cannot be used: %s.", flet_python_home.library, problem.text);
        free(problem.text);
        return false;
    }
    free(problem.text);
    flet_py.is_ours = true;
    flet_py.starter = pthread_self();
    pthread_key_create(&flet_py.ends, flet_py_thread_ends);
    flet_py_thread.holds = true;
    bool good = flet_py_run_prelude(call);
    flet_py_thread.holds = false;
    flet_py_thread.state = py.PyEval_SaveThread();
    if (good) {
        atexit(flet_py_end);
        __atomic_store_n(&flet_py.ready, 1, __ATOMIC_RELEASE);
    }
    return good;
}

static bool flet_py_start(FletCall *call) {
    if (__atomic_load_n(&flet_py.ready, __ATOMIC_ACQUIRE))
        return true;
    pthread_mutex_lock(&flet_py.lock);
    bool good = flet_py.ready || flet_py_start_locked(call);
    pthread_mutex_unlock(&flet_py.lock);
    return good;
}

/* ── Modules ── */

static PyObject *flet_py_str(const char *text) {
    return py.PyUnicode_DecodeUTF8(text, (Py_ssize_t)strlen(text), "replace");
}

static PyObject *flet_py_file_row(const FletPythonFile *file) {
    PyObject *row = py.PyTuple_New(4);
    if (row != NULL) {
        py.PyTuple_SetItem(row, 0, flet_py_str(file->name));
        py.PyTuple_SetItem(row, 1, flet_py_str(file->path));
        py.PyTuple_SetItem(row, 2, py.PyBytes_FromStringAndSize(file->text, (Py_ssize_t)file->length));
        py.PyTuple_SetItem(row, 3, py.PyBool_FromLong(file->is_package));
    }
    return row;
}

static bool flet_py_import(FletCall *call, FletPythonModule *module) {
    if (__atomic_load_n(&module->loaded, __ATOMIC_ACQUIRE) != NULL)
        return true;
    if (module->file_count > 0) {
        int32_t folders = 0;
        while (module->folders[folders] != NULL)
            folders++;
        PyObject *given[2] = { py.PyList_New(module->file_count), py.PyList_New(folders) };
        for (int32_t k = 0; given[0] != NULL && k < module->file_count; k++)
            py.PyList_SetItem(given[0], k, flet_py_file_row(&module->files[k]));
        for (int32_t k = 0; given[1] != NULL && k < folders; k++)
            py.PyList_SetItem(given[1], k, flet_py_str(module->folders[k]));
        PyObject *done = py.PyErr_Occurred() != NULL ? NULL : py.PyObject_Vectorcall(py_known.add_files, given, 2, NULL);
        py.Py_DecRef(given[0]);
        py.Py_DecRef(given[1]);
        if (flet_py_made(call, done) == NULL)
            return false;
        py.Py_DecRef(done);
    }
    PyObject *loaded = flet_py_made(call, py.PyImport_ImportModule(module->name));
    __atomic_store_n(&module->loaded, loaded, __ATOMIC_RELEASE);
    return loaded != NULL;
}

/* ── Calls ── */

static void flet_py_call(FletCall *call, FletPythonFunction *function, const FletValue *args, FletValue *result) {
    PyObject *target = flet_py_find(call, function->module, function->name, &function->target);
    PyObject *few[9], **given = few + 1;
    int32_t count = 0;
    if (function->count > 8)
        given = (PyObject **)flet_room(call, ((size_t)function->count + 1) * sizeof *given) + 1;
    for (; target != NULL && count < function->count; count++) {
        given[count] = flet_py_out(call, function->parameters[count].type, &args[function->parameters[count].at]);
        if (given[count] == NULL)
            break;
    }
    PyObject *answer = flet_failed(call) ? NULL
        : flet_py_made(call, py.PyObject_Vectorcall(target, given, (size_t)count | PY_VECTORCALL_ARGUMENTS_OFFSET, NULL));
    for (int32_t k = 0; k < count; k++)
        py.Py_DecRef(given[k]);
    flet_py_in(call, function->result, answer, result);
    py.Py_DecRef(answer);
}

void flet_python_run(FletPythonFunction *function, void *module, const FletValue *args, FletValue *result, void *status) {
    FletCall state, *call = flet_begin(&state, module, status, function->name);
    flet_give_null(result);
    if (!flet_failed(call) && flet_py_start(call)) {
        bool took = flet_py_take();
        flet_py_call(call, function, args, result);
        flet_py_let(took);
        if (took && flet_py.has_written) {
            flet_py.has_written = false;
            fflush(stdout);
        }
    }
    flet_end(call);
}

#endif /* FLETLLVM_PYTHON_RUNTIME */
