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
    FLET_PY_NONE, FLET_PY_BOOL, FLET_PY_INT, FLET_PY_FLOAT, FLET_PY_TEXT, FLET_PY_BYTES, FLET_PY_LIST, FLET_PY_TUPLE, FLET_PY_ITERATOR,
    FLET_PY_SET, FLET_PY_DICT, FLET_PY_OPTION, FLET_PY_RECORD, FLET_PY_ENUM, FLET_PY_FLAG, FLET_PY_OBJECT, FLET_PY_FUNCTION, FLET_PY_ANY
};

typedef struct FletPythonType {
    int32_t kind;
    const char *written;                            /* the annotation, for a message */
    int32_t count;                                  /* how many a tuple has, 0 for any; of a set, 1 when it is frozen */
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
    const int32_t *number;                          /* NULL for a Flag, whose objects are numbers in the program */
    bool is_any;                                    /* froglet.python's PyObject, which any object is */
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

/* What a function does. CALL: calls a function. MAKE and FILL: call a class, to keep its object in the instance being made, or in
 * the one given first. METHOD: calls a method of the object that the first argument holds. READ: an attribute of the module, or of the
 * class. OPEN: the same, or a call when it is a function. ITSELF, ATTRIBUTE, CALL_NAMED: the module, and what it has under the name
 * given first. The others ask the object that the first argument holds: an attribute, to change one, its str, ==, its hash. */
enum {
    FLET_PY_CALL, FLET_PY_MAKE, FLET_PY_FILL, FLET_PY_METHOD, FLET_PY_READ, FLET_PY_OPEN, FLET_PY_ITSELF, FLET_PY_ATTRIBUTE, FLET_PY_CALL_NAMED,
    FLET_PY_READ_OF, FLET_PY_WRITE_OF, FLET_PY_SHOW, FLET_PY_SAME, FLET_PY_HASH
};
typedef struct FletPythonFunction {
    FletPythonModule *module;
    FletPythonClass *owner;                         /* the class it belongs to, or NULL */
    const char *name;
    int32_t act;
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
#include <signal.h>
#include <stdarg.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/stat.h>
#include <unistd.h>
#include <wchar.h>
#ifdef __APPLE__
#include <mach-o/dyld.h>
#else
#include <sys/syscall.h>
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

enum { METH_KEYWORDS = 0x0002, METH_FASTCALL = 0x0080, Py_file_input = 257, Py_LT = 0, Py_LE = 1, Py_EQ = 2, Py_GT = 4, Py_GE = 5 };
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
    X(void, PyThreadState_Clear, (void *)) \
    X(void, PyThreadState_DeleteCurrent, (void)) \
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
    X(int, PyObject_HasAttrString, (PyObject *, const char *)) \
    X(PyObject *, PyObject_GetItem, (PyObject *, PyObject *)) \
    X(int, PyObject_SetItem, (PyObject *, PyObject *, PyObject *)) \
    X(PyObject *, PyObject_GetIter, (PyObject *)) \
    X(Py_ssize_t, PyObject_Size, (PyObject *)) \
    X(PyObject *, PyObject_Call, (PyObject *, PyObject *, PyObject *)) \
    X(PyObject *, PyObject_VectorcallMethod, (PyObject *, PyObject *const *, size_t, PyObject *)) \
    X(PyObject *, PyObject_Str, (PyObject *)) \
    X(PyObject *, PyObject_Type, (PyObject *)) \
    X(Py_ssize_t, PyObject_Hash, (PyObject *)) \
    X(int, PyObject_RichCompareBool, (PyObject *, PyObject *, int)) \
    X(int, PyObject_IsInstance, (PyObject *, PyObject *)) \
    X(int, PyObject_IsTrue, (PyObject *)) \
    X(int, PyCallable_Check, (PyObject *)) \
    X(PyObject *, PyNumber_Add, (PyObject *, PyObject *)) \
    X(PyObject *, PyNumber_Subtract, (PyObject *, PyObject *)) \
    X(PyObject *, PyNumber_Multiply, (PyObject *, PyObject *)) \
    X(PyObject *, PyNumber_TrueDivide, (PyObject *, PyObject *)) \
    X(PyObject *, PyNumber_Remainder, (PyObject *, PyObject *)) \
    X(PyObject *, PyNumber_Negative, (PyObject *)) \
    X(PyObject *, PySlice_New, (PyObject *, PyObject *, PyObject *)) \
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
    X(PyObject *, PySequence_Tuple, (PyObject *)) \
    X(PyObject *, PyMapping_Items, (PyObject *)) \
    X(PyObject *, PyDict_New, (void)) \
    X(int, PyDict_SetItem, (PyObject *, PyObject *, PyObject *)) \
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
    X(PyObject *, PyObject_Vectorcall, (PyObject *, PyObject *const *, size_t, PyObject *)) \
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
    PyObject *long_, *float_, *str, *bytes, *bytearray, *list, *tuple, *dict, *set, *frozenset;
    PyObject *runtime_error, *type_error;
    PyObject *froglet_error, *add_files, *enum_;
    PyObject *call, *function, *method;
} py_known;

/* What a thread that calls Python keeps from one call to the next. */
typedef struct FletPyThread {
    uint64_t number;        /* no other thread of the program ever has it */
    void *state;
    int ensured;
    bool holds;
    int32_t inside;         /* how many calls of Python are waiting for the program */
} FletPyThread;

/* A value of the program that Python let go on another thread than the one it belongs to, which drops it. */
typedef struct FletPyLeft {
    struct FletPyLeft *next;
    uint64_t owner;
    FletCallback *kept;
    FletValue value;
} FletPyLeft;

static struct {
    pthread_mutex_t lock;
    int32_t ready;
    bool is_ours;           /* started here, not found running in the process */
    bool has_ended;
    bool has_written;       /* Python wrote since the last flush */
    uint64_t starter;
    uint64_t threads;
    pthread_key_t ends;     /* gives back a thread's state when the thread ends */
    FletPyLeft *left;
} flet_py = { .lock = PTHREAD_MUTEX_INITIALIZER };

static _Thread_local FletPyThread *flet_py_thread;
/* This thread writes what Python prints on the program's own stream. */
static _Thread_local bool flet_py_prints;

#define FLET_PY_NO_MEMORY "FLET9030"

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

static void flet_py_fail_saying(FletCall *call, const char *code, const char *format, ...) {
    va_list values;
    char message[1024];
    va_start(values, format);
    vsnprintf(message, sizeof message, format, values);
    va_end(values);
    flet_fail(call, code, message);
}

/* ── Python's lock ── */

/* A thread's state goes with it: a program may start any number of workers. PyGILState_Release would look for it in what the
 * thread had of its own, which may be gone already. */
static void flet_py_thread_ends(void *ending) {
    FletPyThread *thread = (FletPyThread *)ending;
    if (!flet_py.has_ended && flet_py.is_ours && thread->state != NULL && thread->number != flet_py.starter) {
        py.PyEval_RestoreThread(thread->state);
        py.PyThreadState_Clear(thread->state);
        py.PyThreadState_DeleteCurrent();
    }
    free(thread);
}

static bool flet_py_know_thread(FletCall *call) {
    if (flet_py_thread != NULL)
        return true;
    FletPyThread *made = (FletPyThread *)calloc(1, sizeof *made);
    if (made == NULL) {
        if (call != NULL)
            flet_fail(call, FLET_PY_NO_MEMORY, "Out of memory.");
        return false;
    }
    made->number = __atomic_add_fetch(&flet_py.threads, 1, __ATOMIC_RELAXED);
    flet_py_thread = made;
    pthread_setspecific(flet_py.ends, made);
    return true;
}

/* Takes Python's lock for this thread, unless it has it; whether it took it, for flet_py_let. */
static bool flet_py_take(void) {
    FletCall *none = NULL;
    if (!flet_py_know_thread(none))
        abort();
    FletPyThread *thread = flet_py_thread;
    if (thread->holds)
        return false;
    if (flet_py.is_ours && thread->state != NULL)
        py.PyEval_RestoreThread(thread->state);
    else
        thread->ensured = py.PyGILState_Ensure();
    thread->holds = true;
    return true;
}

static void flet_py_let(bool took) {
    FletPyThread *thread = flet_py_thread;
    if (!took)
        return;
    thread->holds = false;
    if (flet_py.is_ours)
        thread->state = py.PyEval_SaveThread();
    else
        py.PyGILState_Release(thread->ensured);
}

/* ── What Python holds of the program ── */

static void flet_py_drop_left(void) {
    FletPyLeft *mine = NULL;
    pthread_mutex_lock(&flet_py.lock);
    for (FletPyLeft **at = &flet_py.left; *at != NULL;) {
        FletPyLeft *left = *at;
        if (left->owner == flet_py_thread->number) {
            *at = left->next;
            left->next = mine;
            mine = left;
        } else {
            at = &left->next;
        }
    }
    pthread_mutex_unlock(&flet_py.lock);
    while (mine != NULL) {
        FletPyLeft *left = mine;
        mine = left->next;
        flet_forget(left->kept);
        flet_drop(&left->value);
        free(left);
    }
}

/* Python no longer needs a function of the program (`kept`) or a value: its thread lets it go, now or when it calls again. */
static void flet_py_let_go(uint64_t owner, FletCallback *kept, FletValue *value) {
    if (flet_py.has_ended)
        return;
    if (flet_py_thread != NULL && flet_py_thread->number == owner) {
        flet_forget(kept);
        flet_drop(value);
        return;
    }
    FletPyLeft *left = (FletPyLeft *)malloc(sizeof *left);
    if (left == NULL)
        return;
    left->owner = owner;
    left->kept = kept;
    left->value = *value;
    pthread_mutex_lock(&flet_py.lock);
    left->next = flet_py.left;
    flet_py.left = left;
    pthread_mutex_unlock(&flet_py.lock);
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
    PyObject *class_ = py.PyObject_Type(object);
    char *name = flet_py_text_of(class_, "__name__");
    py.Py_DecRef(class_);
    return name;
}

#define FLET_PY_ERROR "froglet.error"
#define FLET_PY_CALLED "froglet.function"

typedef struct FletPyError {
    FletValue error;
    uint64_t thread;
} FletPyError;

static void flet_py_error_ends(PyObject *capsule) {
    FletPyError *held = (FletPyError *)py.PyCapsule_GetPointer(capsule, FLET_PY_ERROR);
    if (held != NULL)
        flet_py_let_go(held->thread, NULL, &held->error);
    free(held);
}

/* The FrogletError for an Error, which it takes: it holds the Error itself, for the call it comes out of. */
static PyObject *flet_py_error_object(FletCall *call, FletValue *error) {
    const char *texts[2];
    flet_error_texts(call, error, &texts[0], &texts[1]);
    PyObject *given[2] = { py.PyUnicode_DecodeUTF8(texts[0], (Py_ssize_t)strlen(texts[0]), "replace"),
        py.PyUnicode_DecodeUTF8(texts[1], (Py_ssize_t)strlen(texts[1]), "replace") };
    PyObject *made = given[0] == NULL || given[1] == NULL ? NULL : py.PyObject_Vectorcall(py_known.froglet_error, given, 2, NULL);
    py.Py_DecRef(given[0]);
    py.Py_DecRef(given[1]);
    FletPyError *held = made == NULL ? NULL : (FletPyError *)malloc(sizeof *held);
    if (held == NULL) {
        flet_drop(error);
        return made;
    }
    held->error = *error;
    held->thread = flet_py_thread->number;
    PyObject *capsule = py.PyCapsule_New(held, FLET_PY_ERROR, flet_py_error_ends);
    if (capsule == NULL || py.PyObject_SetAttrString(made, "_held", capsule) != 0)
        py.PyErr_Clear();
    py.Py_DecRef(capsule);
    return made;
}

/* The Error a FrogletError holds, when it is of this thread. */
static bool flet_py_own_error(PyObject *raised, FletValue *error) {
    if (py.PyObject_IsInstance(raised, py_known.froglet_error) != 1)
        return false;
    PyObject *capsule = py.PyObject_GetAttrString(raised, "_held");
    FletPyError *held = capsule == NULL ? NULL : (FletPyError *)py.PyCapsule_GetPointer(capsule, FLET_PY_ERROR);
    bool own = held != NULL && held->thread == flet_py_thread->number;
    if (own)
        *error = flet_hold_value(&held->error);
    py.Py_DecRef(capsule);
    py.PyErr_Clear();
    return own;
}

/* Says in which function, file and line an exception was raised. */
static void flet_py_say_where(FletCall *call, PyObject *raised) {
    enum { TRACE, NEXT, FRAME, LINE, CODE, FILE_NAME, FUNCTION, COUNT };
    static const char *const names[COUNT] = { "__traceback__", "tb_next", "tb_frame", "tb_lineno", "f_code", "co_filename", "co_name" };
    static PyObject *known[COUNT];
    for (int k = 0; k < COUNT; k++) {
        if (known[k] == NULL && (known[k] = py.PyUnicode_InternFromString(names[k])) == NULL)
            return;
    }
    PyObject *trace = py.PyObject_GetAttr(raised, known[TRACE]);
    for (bool last = trace == NULL || trace == py_known.none; !last;) {
        PyObject *next = py.PyObject_GetAttr(trace, known[NEXT]);
        last = next == NULL || next == py_known.none;
        py.Py_DecRef(last ? next : trace);
        trace = last ? trace : next;
    }
    PyObject *frame = trace == NULL || trace == py_known.none ? NULL : py.PyObject_GetAttr(trace, known[FRAME]);
    PyObject *line = frame == NULL ? NULL : py.PyObject_GetAttr(trace, known[LINE]);
    PyObject *code = line == NULL ? NULL : py.PyObject_GetAttr(frame, known[CODE]);
    PyObject *file = code == NULL ? NULL : py.PyObject_GetAttr(code, known[FILE_NAME]);
    PyObject *function = file == NULL ? NULL : py.PyObject_GetAttr(code, known[FUNCTION]);
    const char *path = function == NULL ? NULL : py.PyUnicode_AsUTF8AndSize(file, NULL);
    const char *name = path == NULL ? NULL : py.PyUnicode_AsUTF8AndSize(function, NULL);
    if (name != NULL) {
        int over = 0;
        char where[1024];
        snprintf(where, sizeof where, "at %s (%s:%lld)", name, path, py.PyLong_AsLongLongAndOverflow(line, &over));
        flet_say_where(call, where);
    }
    PyObject *used[6] = { function, file, code, line, frame, trace };
    for (int k = 0; k < 6; k++)
        py.Py_DecRef(used[k]);
    py.PyErr_Clear();
}

/* sys.exit(3) ends the program with 3, sys.exit() with 0, and sys.exit("why") with 1 after its text, when nothing catches it. */
static void flet_py_say_exit(FletCall *call, PyObject *raised, const char *text) {
    PyObject *asked = py.PyObject_GetAttrString(raised, "code");
    int over = 0;
    long long number = asked == NULL || asked == py_known.none ? 0 : py.PyLong_AsLongLongAndOverflow(asked, &over);
    bool is_text = py.PyErr_Occurred() != NULL && asked != NULL;
    flet_say_exit(call, is_text ? 1 : over != 0 ? -1 : (int32_t)number, is_text ? text : NULL);
    py.Py_DecRef(asked);
    py.PyErr_Clear();
}

/* The exception now raised is the call's failure: an Error whose code is the name of its class. */
static void flet_py_fail_raised(FletCall *call) {
    FletValue own;
    PyObject *raised = flet_py_raised();
    if (raised == NULL) {
        flet_fail(call, "FLET3110", "Python failed without saying why.");
        return;
    }
    if (flet_py_own_error(raised, &own)) {
        flet_throw(call, &own);
    } else {
        char *code = flet_py_type_name(raised);
        char *message = flet_py_text_of(raised, NULL);
        flet_fail(call, code != NULL ? code : "PythonError", message != NULL ? message : "");
        if (code != NULL && strcmp(code, "SystemExit") == 0)
            flet_py_say_exit(call, raised, message);
        else
            flet_py_say_where(call, raised);
        free(code);
        free(message);
    }
    py.Py_DecRef(raised);
}

/* `object`, or the call's failure when Python gave NULL; without a call, nothing is said of it. */
static PyObject *flet_py_made(FletCall *call, PyObject *object) {
    if (object == NULL && call != NULL)
        flet_py_fail_raised(call);
    else if (object == NULL)
        py.PyErr_Clear();
    return object;
}

/* The class of an object, which holds it: borrowed. */
static PyObject *flet_py_class_of(PyObject *object) {
    PyObject *class_ = py.PyObject_Type(object);
    py.Py_DecRef(class_);
    return class_;
}

/* The name of a call from Python to the program, which has none of its own. */
static const char flet_py_called_name[] = "a function of the Froglet program";

/* What Python gave is not of the type its annotation says. */
static void flet_py_misfit(FletCall *call, const FletPythonType *type, PyObject *object) {
    py.PyErr_Clear();
    char *name = flet_py_type_name(object);
    char counted[32] = "";
    if (type->kind == FLET_PY_TUPLE || type->kind == FLET_PY_RECORD) {
        /* A tuple may be of another length than it says. */
        Py_ssize_t size = flet_py_class_of(object) == py_known.tuple ? py.PyTuple_Size(object) : -1;
        if (size >= 0)
            snprintf(counted, sizeof counted, " of %lld", (long long)size);
    }
    /* Two modules may have a class of one name. */
    char *module = name != NULL && strcmp(name, type->written) == 0 ? flet_py_text_of(flet_py_class_of(object), "__module__") : NULL;
    if (module != NULL)
        snprintf(counted, sizeof counted, " of %.27s", module);
    flet_py_fail_saying(call, "FLET2005", call->name == flet_py_called_name ? "%s takes '%s', and Python gave it '%s'%s."
        : "'%s' says it gives '%s', and gave '%s'%s.", call->name, type->written, name != NULL ? name : "?", counted);
    free(module);
    free(name);
}

/* Python's own limit, which stops a value that holds itself; too deep for Python to say it. */
static bool flet_py_go_deeper(FletCall *call) {
    if (py.Py_EnterRecursiveCall("") == 0)
        return true;
    py.PyErr_Clear();
    flet_py_fail_saying(call, "RecursionError", "'%s' has a value that holds itself, or that is nested too deep.", call->name);
    return false;
}

/* ── Modules, and what is found in them ── */

static PyObject *flet_py_out(FletCall *call, const FletPythonType *type, const FletValue *value);
static void flet_py_in(FletCall *call, const FletPythonType *type, PyObject *object, FletValue *to);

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

/* Gives Python the texts of the project's files that `module` is made of. */
static bool flet_py_add_files(FletCall *call, const FletPythonModule *module) {
    int32_t folders = 0;
    while (module->folders[folders] != NULL)
        folders++;
    PyObject *given[2] = { py.PyList_New(module->file_count), py.PyList_New(folders) };
    for (int32_t k = 0; given[0] != NULL && k < module->file_count; k++)
        py.PyList_SetItem(given[0], k, flet_py_file_row(&module->files[k]));
    for (int32_t k = 0; given[1] != NULL && k < folders; k++)
        py.PyList_SetItem(given[1], k, flet_py_str(module->folders[k]));
    PyObject *done = flet_py_made(call, py.PyErr_Occurred() != NULL ? NULL : py.PyObject_Vectorcall(py_known.add_files, given, 2, NULL));
    py.Py_DecRef(given[0]);
    py.Py_DecRef(given[1]);
    py.Py_DecRef(done);
    return done != NULL;
}

static PyObject *flet_py_import(FletCall *call, FletPythonModule *module) {
    PyObject *loaded = (PyObject *)__atomic_load_n(&module->loaded, __ATOMIC_ACQUIRE);
    if (loaded != NULL || (module->file_count > 0 && !flet_py_add_files(call, module)))
        return loaded;
    loaded = flet_py_made(call, py.PyImport_ImportModule(module->name));
    __atomic_store_n(&module->loaded, loaded, __ATOMIC_RELEASE);
    return loaded;
}

/* An attribute of a module or of a class, kept in `*place`. */
static PyObject *flet_py_find(FletCall *call, FletPythonModule *module, FletPythonClass *owner, const char *name, void **place) {
    PyObject *known = (PyObject *)__atomic_load_n(place, __ATOMIC_ACQUIRE);
    if (known != NULL)
        return known;
    PyObject *in = owner != NULL ? flet_py_find(call, module, NULL, owner->name, &owner->class_) : flet_py_import(call, module);
    if (in != NULL)
        known = flet_py_made(call, py.PyObject_GetAttrString(in, name));
    __atomic_store_n(place, known, __ATOMIC_RELEASE);
    return known;
}

/* A str, made once. */
static PyObject *flet_py_name(FletCall *call, const char *name, void **place) {
    PyObject *known = (PyObject *)__atomic_load_n(place, __ATOMIC_ACQUIRE);
    if (known == NULL) {
        known = flet_py_made(call, py.PyUnicode_InternFromString(name));
        __atomic_store_n(place, known, __ATOMIC_RELEASE);
    }
    return known;
}

static PyObject *flet_py_record_class(FletCall *call, FletPythonRecord *record) {
    return flet_py_find(call, record->module, NULL, record->name, &record->class_);
}

/* The names of a record's fields, as a call gives them. */
static PyObject *flet_py_record_names(FletCall *call, FletPythonRecord *record) {
    PyObject *known = (PyObject *)__atomic_load_n(&record->names, __ATOMIC_ACQUIRE);
    if (known != NULL)
        return known;
    known = flet_py_made(call, py.PyTuple_New(record->count));
    for (int32_t k = 0; known != NULL && k < record->count; k++)
        py.PyTuple_SetItem(known, k, py.PyUnicode_InternFromString(record->fields[k].name));
    __atomic_store_n(&record->names, known, __ATOMIC_RELEASE);
    return known;
}

/* The members of an Enum, in the order of the program's variants. */
static PyObject **flet_py_enum_values(FletCall *call, FletPythonEnum *of) {
    PyObject **known = (PyObject **)__atomic_load_n(&of->values, __ATOMIC_ACQUIRE);
    PyObject *class_ = known != NULL ? NULL : flet_py_find(call, of->module, NULL, of->name, &of->class_);
    if (known != NULL || class_ == NULL)
        return known;
    known = (PyObject **)calloc((size_t)of->count + 1, sizeof *known);
    for (int32_t k = 0; known != NULL && k < of->count; k++) {
        known[k] = flet_py_made(call, py.PyObject_GetAttrString(class_, of->members[k]));
        if (known[k] == NULL) {
            free(known);
            return NULL;
        }
    }
    __atomic_store_n(&of->values, (void **)known, __ATOMIC_RELEASE);
    return known;
}

static void flet_py_release(void *object) {
    FletCall *none = NULL;
    if (flet_py.has_ended || !flet_py_know_thread(none))
        return;
    bool took = flet_py_take();
    py.Py_DecRef((PyObject *)object);
    flet_py_let(took);
}

/* ── Objects an Any holds ── */

static void flet_py_open_text(FletCall *call, void *object, FletValue *to) {
    bool took = flet_py_take();
    PyObject *text = flet_py_made(call, py.PyObject_Str((PyObject *)object)), *held = NULL;
    Py_ssize_t length = 0;
    const char *utf8 = flet_py_utf8(text, &length, &held);
    if (utf8 != NULL)
        flet_give_bytes(call, to, utf8, (size_t)length);
    py.Py_DecRef(held);
    py.Py_DecRef(text);
    flet_py_let(took);
}

static bool flet_py_open_equals(FletCall *call, void *object, void *other) {
    bool took = flet_py_take();
    int same = py.PyObject_RichCompareBool((PyObject *)object, (PyObject *)other, Py_EQ);
    if (same < 0)
        flet_py_fail_raised(call);
    flet_py_let(took);
    return same == 1;
}

static int64_t flet_py_open_hash(FletCall *call, void *object) {
    bool took = flet_py_take();
    int64_t hash = py.PyObject_Hash((PyObject *)object);
    if (hash == -1)
        flet_py_fail_raised(call);
    flet_py_let(took);
    return hash;
}

static void flet_py_open_call(FletCall *call, void *object, const char *name, const FletValue *args, int32_t count, const char *const *names, int32_t named, FletValue *to);
static void flet_py_open_get(FletCall *call, void *object, const char *name, FletValue *to);
static void flet_py_open_set(FletCall *call, void *object, const char *name, const FletValue *value);
static void flet_py_open_item(FletCall *call, void *object, const FletValue *key, FletValue *to);
static void flet_py_open_set_item(FletCall *call, void *object, const FletValue *key, const FletValue *value);
static void flet_py_open_items(FletCall *call, void *object, FletValue *to);
static void flet_py_open_slice(FletCall *call, void *object, const FletValue *start, const FletValue *end, const FletValue *step, FletValue *to);
static void flet_py_open_operate(FletCall *call, char operation, const FletValue *left, const FletValue *right, FletValue *to);

static const FletOpen flet_py_open_kind = {
    .language = "Python", .release = flet_py_release, .text = flet_py_open_text, .equals = flet_py_open_equals, .hash = flet_py_open_hash,
    .call = flet_py_open_call, .get = flet_py_open_get, .set = flet_py_open_set, .item = flet_py_open_item, .set_item = flet_py_open_set_item,
    .items = flet_py_open_items, .slice = flet_py_open_slice, .operate = flet_py_open_operate
};

/* ── Functions of the program that Python calls ── */

typedef struct FletPyCallback {
    FletCallback *kept;
    const FletPythonTakes *takes;       /* NULL: what it takes is not said */
    uint64_t thread;
} FletPyCallback;

static const FletPythonType flet_py_any = { FLET_PY_ANY, "Any", 0, NULL, NULL, NULL };

static void flet_py_callback_ends(PyObject *capsule) {
    FletPyCallback *callback = (FletPyCallback *)py.PyCapsule_GetPointer(capsule, FLET_PY_CALLED);
    FletValue nothing;
    flet_give_null(&nothing);
    if (callback != NULL)
        flet_py_let_go(callback->thread, callback->kept, &nothing);
    free(callback);
}

/* What stops Python from calling a function of the program, or NULL. */
static const char *flet_py_refusal(const FletPyCallback *callback, Py_ssize_t count, PyObject *names) {
    if (callback == NULL || flet_py.has_ended)
        return "the Froglet program this function belongs to has ended";
    if (flet_py_thread == NULL || flet_py_thread->number != callback->thread || !flet_py_thread->holds)
        return "FLET3108: a function of the Froglet program was called from another thread than the one that gave it";
    if (names != NULL && py.PyTuple_Size(names) > 0)
        return "a function of the Froglet program takes its arguments by their places, not by their names";
    if (callback->takes != NULL && callback->takes->count != count)
        return "a function of the Froglet program was called with another number of arguments than it takes";
    return NULL;
}

static PyObject *flet_py_called(PyObject *capsule, PyObject *const *args, Py_ssize_t count, PyObject *names) {
    FletPyCallback *callback = (FletPyCallback *)py.PyCapsule_GetPointer(capsule, FLET_PY_CALLED);
    const char *refusal = flet_py_refusal(callback, count, names);
    if (refusal != NULL) {
        py.PyErr_SetString(callback == NULL || names != NULL || (callback->takes != NULL && callback->takes->count != count)
            ? py_known.type_error : py_known.runtime_error, refusal);
        return NULL;
    }
    /* Python may let go of the function while it runs, iter(read, "") for one. */
    py.Py_IncRef(capsule);
    FletCall state, *call = flet_enter(callback->kept, &state, flet_py_called_name);
    if (flet_has_ended(call)) {
        FletValue empty = {0};
        flet_leave(call, &empty);
        py.Py_DecRef(capsule);
        py.PyErr_SetString(py_known.runtime_error, "FLET3108: the Froglet callback has been released");
        return NULL;
    }
    /* Python may call while the call it runs in has failed: that failure is not this function's. */
    FletValue before, failure, back;
    bool had_failed = flet_take_error(call, &before);
    FletValue *given = (FletValue *)flet_room(call, (size_t)count * sizeof *given);
    for (Py_ssize_t k = 0; given != NULL && k < count; k++)
        flet_py_in(call, callback->takes == NULL ? &flet_py_any : callback->takes->parameters[k], args[k], &given[k]);
    /* Other threads may use Python while the program runs. */
    flet_py_thread->inside++;
    flet_py_let(true);
    flet_call_back(call, callback->kept, given, given == NULL ? 0 : (int32_t)count, &back);
    flet_py_take();
    flet_py_thread->inside--;
    PyObject *answer = flet_failed(call) ? NULL : flet_py_out(call, callback->takes == NULL ? &flet_py_any : callback->takes->result, &back);
    if (flet_take_error(call, &failure)) {
        PyObject *raised = flet_py_error_object(call, &failure);
        if (raised != NULL)
            py.PyErr_SetObject(py_known.froglet_error, raised);
        py.Py_DecRef(raised);
        py.Py_DecRef(answer);
        answer = NULL;
    } else if (flet_failed(call)) {
        /* What no program may catch, memory that ran out for one: Python unwinds, and the call stays failed. */
        py.PyErr_SetString(py_known.runtime_error, "the Froglet program is stopping");
        py.Py_DecRef(answer);
        answer = NULL;
    }
    if (had_failed)
        flet_throw(call, &before);
    flet_leave(call, &back);
    py.Py_DecRef(capsule);
    return answer;
}

static PyMethodDef flet_py_called_method = {
    "froglet_function", (void *)flet_py_called, METH_FASTCALL | METH_KEYWORDS,
    "froglet_function(*arguments)\n--\n\nA function of the Froglet program."
};

static PyObject *flet_py_function(FletCall *call, const FletPythonTakes *takes, const FletValue *value) {
    PyObject *own = (PyObject *)flet_open_address(call, value, &flet_py_open_kind);
    if (own != NULL) {
        py.Py_IncRef(own);
        return own;
    }
    FletPyCallback *callback = (FletPyCallback *)calloc(1, sizeof *callback);
    FletCallback *kept = callback == NULL ? NULL : flet_hold_callback(call, value);
    if (kept == NULL) {
        free(callback);
        flet_fail(call, FLET_PY_NO_MEMORY, "Out of memory.");
        return NULL;
    }
    callback->kept = kept;
    callback->takes = takes;
    callback->thread = flet_py_thread->number;
    PyObject *capsule = flet_py_made(call, py.PyCapsule_New(callback, FLET_PY_CALLED, flet_py_callback_ends));
    if (capsule == NULL) {
        flet_forget(kept);
        free(callback);
        return NULL;
    }
    PyObject *function = flet_py_made(call, py.PyCFunction_NewEx(&flet_py_called_method, capsule, NULL));
    py.Py_DecRef(capsule);
    return function;
}

/* ── The program's values, given to Python ── */

static PyObject *flet_py_new(PyObject *known) {
    py.Py_IncRef(known);
    return known;
}

static PyObject *flet_py_give_text(FletCall *call, const FletValue *value) {
    size_t length = 0;
    const char *given = flet_to_bytes(call, value, &length);
    return given == NULL ? NULL : flet_py_made(call, py.PyUnicode_DecodeUTF8(given, (Py_ssize_t)length, "replace"));
}

static PyObject *flet_py_give_bytes(FletCall *call, const FletValue *value) {
    size_t length = 0;
    const char *given = (const char *)flet_lend_numbers(call, value, 'h', -1, &length);
    return flet_failed(call) ? NULL : flet_py_made(call, py.PyBytes_FromStringAndSize(given, (Py_ssize_t)length));
}

/* The Python object of a value that a list or a record of the program holds: a constructor written in Python may call the program, which may
 * then change that list. */
static PyObject *flet_py_out_held(FletCall *call, const FletPythonType *type, const FletValue *value) {
    FletValue held = flet_hold_value(value);
    PyObject *made = flet_py_out(call, type, &held);
    flet_drop(&held);
    return made;
}

/* A list of a List's elements; `exact`, when it is not 0: how many it must have. */
static PyObject *flet_py_give_list(FletCall *call, const FletPythonType *element, const FletValue *value, int32_t exact) {
    if (exact > 0 && !flet_has_count(call, value, exact))
        return NULL;
    size_t count = flet_count(call, value);
    PyObject *list = flet_failed(call) ? NULL : flet_py_made(call, py.PyList_New((Py_ssize_t)count));
    for (size_t k = 0; list != NULL && k < count; k++) {
        FletValue item = flet_item(call, value, (int64_t)k);
        PyObject *made = flet_py_out_held(call, element, &item);
        if (made != NULL && flet_size(value) != (int64_t)count) {
            flet_fail_changed(call, value);
            py.Py_DecRef(made);
            made = NULL;
        }
        if (made == NULL) {
            py.Py_DecRef(list);
            return NULL;
        }
        py.PyList_SetItem(list, (Py_ssize_t)k, made);
    }
    return list;
}

/* `made` of `object`, which is taken: a tuple, an iterator, a frozenset. */
static PyObject *flet_py_turn(FletCall *call, PyObject *object, PyObject *(*made)(PyObject *)) {
    PyObject *turned = object == NULL ? NULL : flet_py_made(call, made(object));
    py.Py_DecRef(object);
    return turned;
}

static PyObject *flet_py_frozen(PyObject *set) {
    return py.PyObject_Vectorcall(py_known.frozenset, &set, 1, NULL);
}

static PyObject *flet_py_give_set(FletCall *call, const FletPythonType *element, const FletValue *value, bool frozen) {
    FletValue members = flet_set_items(call, value);
    PyObject *list = flet_failed(call) ? NULL : flet_py_give_list(call, element, &members, 0);
    flet_drop(&members);
    PyObject *set = flet_py_turn(call, list, py.PySet_New);
    return frozen ? flet_py_turn(call, set, flet_py_frozen) : set;
}

static PyObject *flet_py_give_dict(FletCall *call, const FletPythonType *key, const FletPythonType *element, const FletValue *value) {
    PyObject *dict = flet_py_made(call, py.PyDict_New());
    FletValue name, held;
    int64_t count = flet_size(value);
    for (int64_t at = 0; dict != NULL && flet_next_entry(call, value, &at, &name, &held);) {
        name = flet_hold_value(&name);
        held = flet_hold_value(&held);
        PyObject *made = flet_py_out(call, key, &name);
        PyObject *kept = made == NULL ? NULL : flet_py_out(call, element, &held);
        flet_drop(&name);
        flet_drop(&held);
        if (kept != NULL && py.PyDict_SetItem(dict, made, kept) != 0)
            flet_py_fail_raised(call);
        else if (kept != NULL && flet_size(value) != count)
            flet_fail_changed(call, value);
        py.Py_DecRef(made);
        py.Py_DecRef(kept);
        if (flet_failed(call))
            break;
    }
    if (flet_failed(call)) {
        py.Py_DecRef(dict);
        return NULL;
    }
    return dict;
}

static PyObject *flet_py_give_record(FletCall *call, FletPythonRecord *record, const FletValue *value) {
    if (!flet_is_record(call, value, *record->number))
        return NULL;
    PyObject *names = record->shape == FLET_PY_PLACES ? NULL : flet_py_record_names(call, record);
    PyObject *class_ = record->shape == FLET_PY_FIELDS ? flet_py_record_class(call, record) : NULL;
    PyObject **fields = (PyObject **)flet_room(call, (size_t)record->count * sizeof *fields);
    PyObject *made = NULL;
    for (int32_t k = 0; fields != NULL && k < record->count && !flet_failed(call); k++) {
        FletValue field = flet_field(value, k);
        fields[k] = flet_py_out_held(call, record->fields[k].type, &field);
    }
    if (!flet_failed(call) && record->shape == FLET_PY_FIELDS) {
        made = flet_py_made(call, py.PyObject_Vectorcall(class_, fields, 0, names));
    } else if (!flet_failed(call)) {
        made = flet_py_made(call, record->shape == FLET_PY_PLACES ? py.PyTuple_New(record->count) : py.PyDict_New());
        for (int32_t k = 0; made != NULL && k < record->count; k++) {
            if (record->shape == FLET_PY_PLACES)
                py.PyTuple_SetItem(made, k, flet_py_new(fields[k]));
            else if (fields[k] != py_known.none || record->fields[k].type->kind != FLET_PY_OPTION)
                py.PyDict_SetItem(made, py.PyTuple_GetItem(names, k), fields[k]);
        }
    }
    for (int32_t k = 0; fields != NULL && k < record->count; k++)
        py.Py_DecRef(fields[k]);
    return made;
}

static PyObject *flet_py_give_enum(FletCall *call, FletPythonEnum *of, const FletValue *value) {
    int32_t variant = flet_is_variant(call, value, *of->number);
    PyObject **members = variant < 0 ? NULL : flet_py_enum_values(call, of);
    return members == NULL ? NULL : flet_py_new(members[variant]);
}

/* The members of a Flag that a number is made of. */
static PyObject *flet_py_give_flag(FletCall *call, FletPythonClass *of, const FletValue *value) {
    PyObject *class_ = flet_py_find(call, of->module, NULL, of->name, &of->class_);
    int64_t given = flet_to_int(call, value, 'l');
    PyObject *number = flet_failed(call) ? NULL : flet_py_made(call, py.PyLong_FromLongLong(given));
    PyObject *made = number == NULL ? NULL : flet_py_made(call, py.PyObject_Vectorcall(class_, &number, 1, NULL));
    py.Py_DecRef(number);
    return made;
}

/* A value whose type is not said. */
static PyObject *flet_py_give_any(FletCall *call, const FletValue *value) {
    static const FletPythonType whole = { FLET_PY_INT, "int", 0, NULL, NULL, NULL }, real = { FLET_PY_FLOAT, "float", 0, NULL, NULL, NULL },
        truth = { FLET_PY_BOOL, "bool", 0, NULL, NULL, NULL };
    int32_t number = flet_number(call, value);
    switch (flet_kind(value)) {
    case FLET_IS_NULL: return flet_py_new(py_known.none);
    case FLET_IS_BOOL: return flet_py_out(call, &truth, value);
    case FLET_IS_INT: return flet_py_out(call, &whole, value);
    case FLET_IS_REAL: return flet_py_out(call, &real, value);
    case FLET_IS_TEXT: return flet_py_give_text(call, value);
    /* What Python gave goes back as Python gave it: a tuple, bytes, a frozenset. */
    case FLET_IS_LIST: {
        FletOrigin origin = flet_origin(value);
        if (origin == FLET_FROM_BYTES)
            return flet_py_give_bytes(call, value);
        PyObject *list = flet_py_give_list(call, &flet_py_any, value, 0);
        return origin == FLET_FROM_TUPLE ? flet_py_turn(call, list, py.PySequence_Tuple) : list;
    }
    case FLET_IS_SET: return flet_py_give_set(call, &flet_py_any, value, flet_origin(value) == FLET_FROM_FROZEN);
    case FLET_IS_MAP: return flet_py_give_dict(call, &flet_py_any, &flet_py_any, value);
    case FLET_IS_FUNCTION: return flet_py_function(call, NULL, value);
    case FLET_IS_RECORD:
        for (FletPythonModule *const *module = flet_python_home.modules; *module != NULL; module++) {
            for (FletPythonRecord *const *record = (*module)->records; *record != NULL; record++) {
                if (*(*record)->number == number)
                    return flet_py_give_record(call, *record, value);
            }
        }
        break;
    case FLET_IS_ENUM:
        for (FletPythonModule *const *module = flet_python_home.modules; *module != NULL; module++) {
            for (FletPythonEnum *const *of = (*module)->enums; *of != NULL; of++) {
                if (*(*of)->number == number)
                    return flet_py_give_enum(call, *of, value);
            }
        }
        break;
    case FLET_IS_OBJECT: {
        PyObject *own = (PyObject *)flet_open_address(call, value, &flet_py_open_kind);
        if (own != NULL)
            return flet_py_new(own);
        break;
    }
    case FLET_IS_ERROR: {
        FletValue error = flet_hold_value(value);
        return flet_py_made(call, flet_py_error_object(call, &error));
    }
    case FLET_IS_OTHER: break;
    }
    flet_py_fail_saying(call, "FLET2005", "'%s' was given a '%s', which Python does not know: give what it holds, in a List or a Map.", call->name,
        flet_type_name(call, value));
    return NULL;
}

static PyObject *flet_py_out_deep(FletCall *call, const FletPythonType *type, const FletValue *value) {
    switch (type->kind) {
    case FLET_PY_LIST: return flet_py_give_list(call, type->first, value, 0);
    case FLET_PY_TUPLE: return flet_py_turn(call, flet_py_give_list(call, type->first, value, type->count), py.PySequence_Tuple);
    case FLET_PY_ITERATOR: return flet_py_turn(call, flet_py_give_list(call, type->first, value, 0), py.PyObject_GetIter);
    case FLET_PY_SET: return flet_py_give_set(call, type->first, value, type->count != 0);
    case FLET_PY_DICT: return flet_py_give_dict(call, type->first, type->second, value);
    case FLET_PY_RECORD: return flet_py_give_record(call, (FletPythonRecord *)type->made, value);
    default: return flet_py_give_any(call, value);
    }
}

/* The Python object of a value of the program, a new reference; NULL when the call fails. */
static PyObject *flet_py_out(FletCall *call, const FletPythonType *type, const FletValue *value) {
    if (flet_failed(call))
        return NULL;
    if (flet_is_null(value)) {
        if (type->kind == FLET_PY_OPTION || type->kind == FLET_PY_NONE || type->kind == FLET_PY_ANY)
            return flet_py_new(py_known.none);
        flet_py_fail_saying(call, "FLET2005", "'%s' expects '%s', and was given null.", call->name, type->written);
        return NULL;
    }
    switch (type->kind) {
    case FLET_PY_NONE: return flet_py_new(py_known.none);
    case FLET_PY_OPTION: return flet_py_out(call, type->first, value);
    case FLET_PY_BOOL: {
        bool given = flet_to_bool(call, value);
        return flet_failed(call) ? NULL : flet_py_new(given ? py_known.yes : py_known.no);
    }
    case FLET_PY_INT: {
        int64_t given = flet_to_int(call, value, 'l');
        return flet_failed(call) ? NULL : flet_py_made(call, py.PyLong_FromLongLong(given));
    }
    case FLET_PY_FLOAT: {
        double given = flet_to_real(call, value);
        return flet_failed(call) ? NULL : flet_py_made(call, py.PyFloat_FromDouble(given));
    }
    case FLET_PY_TEXT: return flet_py_give_text(call, value);
    case FLET_PY_BYTES: return flet_py_give_bytes(call, value);
    case FLET_PY_ENUM: return flet_py_give_enum(call, (FletPythonEnum *)type->made, value);
    case FLET_PY_FLAG: return flet_py_give_flag(call, (FletPythonClass *)type->made, value);
    case FLET_PY_FUNCTION: return flet_py_function(call, (const FletPythonTakes *)type->made, value);
    case FLET_PY_OBJECT: {
        PyObject *held = (PyObject *)flet_to_held(call, value, *((FletPythonClass *)type->made)->number);
        return held == NULL ? NULL : flet_py_new(held);
    }
    default: break;
    }
    /* What holds other values may hold itself. */
    if (!flet_py_go_deeper(call))
        return NULL;
    PyObject *made = flet_py_out_deep(call, type, value);
    py.Py_LeaveRecursiveCall();
    return made;
}

/* ── Python's objects, made values of the program ── */

static void flet_py_take_text(FletCall *call, const FletPythonType *type, PyObject *object, FletValue *to) {
    PyObject *held;
    Py_ssize_t length = 0;
    const char *given = flet_py_utf8(object, &length, &held);
    if (given == NULL)
        flet_py_misfit(call, type, object);
    else if (held != NULL)
        flet_py_fail_saying(call, "FLET2005", "'%s' gave a text that is not valid Unicode, as Python reads a file name of other bytes: give the bytes, with os.fsencode().", call->name);
    else
        flet_give_bytes(call, to, given, (size_t)length);
    py.Py_DecRef(held);
}

static void flet_py_take_bytes(FletCall *call, const FletPythonType *type, PyObject *object, FletValue *to) {
    char *bytes = NULL;
    Py_ssize_t length = 0;
    PyObject *plain = py.PyBytes_FromObject(object);
    if (plain == NULL || py.PyBytes_AsStringAndSize(plain, &bytes, &length) != 0)
        flet_py_misfit(call, type, object);
    else
        flet_give_numbers(call, to, 'h', bytes, (size_t)length);
    flet_set_origin(to, FLET_FROM_BYTES);
    py.Py_DecRef(plain);
}

/* A new list of what an iterable gives, `exact` elements when that is not 0; NULL when the call fails. */
static PyObject *flet_py_listed(FletCall *call, const FletPythonType *type, PyObject *object, int32_t exact) {
    PyObject *class_ = flet_py_class_of(object), *list = NULL;
    if (class_ == py_known.list || class_ == py_known.tuple) {
        list = flet_py_made(call, py.PySequence_List(object));
    } else if (py.PyObject_IsInstance(object, py_known.str) != 1) {
        /* A str gives its characters: one text where a list is expected is a mistake. */
        PyObject *iterator = py.PyObject_GetIter(object);
        list = iterator == NULL ? NULL : flet_py_made(call, py.PySequence_List(iterator));
        py.Py_DecRef(iterator);
    }
    if (!flet_failed(call) && (list == NULL || (exact > 0 && py.PyList_Size(list) != exact))) {
        flet_py_misfit(call, type, object);
        py.Py_DecRef(list);
        return NULL;
    }
    return list;
}

/* The elements of an iterable, in memory of the call, or NULL. */
static FletValue *flet_py_take_items(FletCall *call, const FletPythonType *type, const FletPythonType *element, PyObject *object, int32_t exact, int64_t *count) {
    PyObject *list = flet_py_listed(call, type, object, exact);
    int64_t size = list == NULL ? 0 : (int64_t)py.PyList_Size(list);
    *count = 0;
    if (list == NULL)
        return NULL;
    FletValue *items = (FletValue *)flet_room(call, (size_t)size * sizeof *items);
    for (int64_t k = 0; items != NULL && k < size; k++)
        flet_py_in(call, element, py.PyList_GetItem(list, (Py_ssize_t)k), &items[k]);
    py.Py_DecRef(list);
    *count = items == NULL ? 0 : size;
    return items;
}

static void flet_py_take_dict(FletCall *call, const FletPythonType *type, const FletPythonType *key, const FletPythonType *element, PyObject *object, FletValue *to) {
    PyObject *entries = py.PyMapping_Items(object);
    if (entries == NULL) {
        flet_py_misfit(call, type, object);
        return;
    }
    Py_ssize_t count = py.PyList_Size(entries);
    FletValue *pairs = (FletValue *)flet_room(call, (size_t)count * 2 * sizeof *pairs);
    for (Py_ssize_t k = 0; pairs != NULL && k < count; k++) {
        PyObject *entry = py.PyList_GetItem(entries, k);
        /* A mapping of a class of its own may give anything. */
        if (!flet_failed(call) && (flet_py_class_of(entry) != py_known.tuple || py.PyTuple_Size(entry) != 2))
            flet_py_misfit(call, type, object);
        flet_py_in(call, key, flet_failed(call) ? NULL : py.PyTuple_GetItem(entry, 0), &pairs[2 * k]);
        flet_py_in(call, element, flet_failed(call) ? NULL : py.PyTuple_GetItem(entry, 1), &pairs[2 * k + 1]);
    }
    py.Py_DecRef(entries);
    if (pairs != NULL)
        flet_give_map(call, to, pairs, count);
}

/* An object that is not of a record's own class. A copy of one that extends it would lose what makes it another. */
static void flet_py_not_record(FletCall *call, const FletPythonType *type, PyObject *class_, PyObject *object) {
    if (py.PyObject_IsInstance(object, class_) != 1) {
        flet_py_misfit(call, type, object);
        return;
    }
    char *name = flet_py_type_name(object), *base = flet_py_text_of(class_, "__name__");
    flet_py_fail_saying(call, "FLET2005", "'%s' gave a '%s' where it says '%s', which '%s' extends: a '%s' is a record here, whose copy would lose the rest. Write the two classes "
        "in one file: then both are classes.", call->name, name != NULL ? name : "?", type->written, name != NULL ? name : "?", base != NULL ? base : "?");
    free(name);
    free(base);
}

static void flet_py_take_record(FletCall *call, const FletPythonType *type, FletPythonRecord *record, PyObject *object, FletValue *to) {
    PyObject *class_ = record->shape == FLET_PY_FIELDS ? flet_py_record_class(call, record) : NULL;
    PyObject *names = record->shape == FLET_PY_PLACES ? NULL : flet_py_record_names(call, record);
    if (flet_failed(call))
        return;
    if (record->shape == FLET_PY_PLACES) {
        PyObject *list = flet_py_listed(call, type, object, record->count);
        FletValue *fields = list == NULL ? NULL : (FletValue *)flet_room(call, (size_t)record->count * sizeof *fields);
        for (int32_t k = 0; fields != NULL && k < record->count; k++)
            flet_py_in(call, record->fields[k].type, py.PyList_GetItem(list, k), &fields[k]);
        if (fields != NULL)
            flet_give_record(call, to, *record->number, fields, record->count);
        py.Py_DecRef(list);
        return;
    }
    if (class_ != NULL && flet_py_class_of(object) != class_) {
        flet_py_not_record(call, type, class_, object);
        return;
    }
    FletValue *fields = (FletValue *)flet_room(call, (size_t)record->count * sizeof *fields);
    for (int32_t k = 0; fields != NULL && k < record->count; k++) {
        PyObject *name = py.PyTuple_GetItem(names, k);
        PyObject *field = record->shape == FLET_PY_FIELDS ? py.PyObject_GetAttr(object, name) : py.PyObject_GetItem(object, name);
        flet_give_null(&fields[k]);
        if (field == NULL && record->shape == FLET_PY_KEYS && record->fields[k].type->kind == FLET_PY_OPTION)
            py.PyErr_Clear();
        else if (flet_py_made(call, field) != NULL)
            flet_py_in(call, record->fields[k].type, field, &fields[k]);
        py.Py_DecRef(field);
    }
    if (fields != NULL)
        flet_give_record(call, to, *record->number, fields, record->count);
}

static void flet_py_take_enum(FletCall *call, const FletPythonType *type, FletPythonEnum *of, PyObject *object, FletValue *to) {
    PyObject **members = flet_py_enum_values(call, of);
    for (int32_t k = 0; members != NULL && k < of->count; k++) {
        if (members[k] == object) {
            flet_give_variant(call, to, *of->number, k, NULL, 0);
            return;
        }
    }
    if (!flet_failed(call))
        flet_py_misfit(call, type, object);
}

/* The class of the program for objects of `class_`, one of its Python files' own; NULL when it has none. */
static FletPythonClass *flet_py_known_class(PyObject *class_) {
    for (FletPythonModule *const *module = flet_python_home.modules; *module != NULL; module++) {
        for (FletPythonClass *const *of = (*module)->classes; (*module)->loaded != NULL && *of != NULL; of++) {
            if (!(*of)->is_any && (*of)->number != NULL && flet_py_find(NULL, *module, NULL, (*of)->name, &(*of)->class_) == class_)
                return *of;
        }
    }
    return NULL;
}

static void flet_py_take_object(FletCall *call, const FletPythonType *type, FletPythonClass *of, PyObject *object, FletValue *to) {
    PyObject *class_ = of->is_any ? NULL : flet_py_find(call, of->module, NULL, of->name, &of->class_);
    if (flet_failed(call))
        return;
    if (class_ != NULL && py.PyObject_IsInstance(object, class_) != 1) {
        flet_py_misfit(call, type, object);
        return;
    }
    /* An object of a class that extends the one that is said is an instance of that class in the program too. */
    PyObject *own = class_ == NULL ? NULL : flet_py_class_of(object);
    FletPythonClass *known = own == class_ ? NULL : flet_py_known_class(own);
    int32_t number = known != NULL && flet_extends(call, *known->number, *of->number) ? *known->number : *of->number;
    flet_give_held(call, to, number, flet_py_new(object), flet_py_release);
}

static void flet_py_take_flag(FletCall *call, const FletPythonType *type, FletPythonClass *of, PyObject *object, FletValue *to) {
    PyObject *class_ = flet_py_find(call, of->module, NULL, of->name, &of->class_);
    if (flet_failed(call))
        return;
    if (py.PyObject_IsInstance(object, class_) != 1) {
        flet_py_misfit(call, type, object);
        return;
    }
    static const FletPythonType whole = { FLET_PY_INT, "int", 0, NULL, NULL, NULL };
    PyObject *number = flet_py_made(call, py.PyObject_GetAttrString(object, "value"));
    if (number != NULL)
        flet_py_in(call, &whole, number, to);
    py.Py_DecRef(number);
}

/* An object of a class that one of the program's Python files declares, as the type the program knows it by. */
static bool flet_py_take_known(FletCall *call, PyObject *object, PyObject *class_, FletValue *to) {
    for (FletPythonModule *const *module = flet_python_home.modules; *module != NULL; module++) {
        if ((*module)->loaded == NULL)
            continue;
        for (FletPythonRecord *const *record = (*module)->records; *record != NULL; record++) {
            if ((*record)->shape == FLET_PY_FIELDS && flet_py_record_class(NULL, *record) == class_) {
                flet_py_take_record(call, &flet_py_any, *record, object, to);
                return true;
            }
        }
        for (FletPythonEnum *const *of = (*module)->enums; *of != NULL; of++) {
            if (flet_py_enum_values(NULL, *of) != NULL && (*of)->class_ == class_) {
                flet_py_take_enum(call, &flet_py_any, *of, object, to);
                return true;
            }
        }
        for (FletPythonClass *const *of = (*module)->classes; *of != NULL; of++) {
            if ((*of)->number == NULL && flet_py_find(NULL, *module, NULL, (*of)->name, &(*of)->class_) == class_) {
                flet_py_take_flag(call, &flet_py_any, *of, object, to);
                return true;
            }
        }
    }
    FletPythonClass *known = flet_py_known_class(class_);
    if (known != NULL)
        flet_py_take_object(call, &flet_py_any, known, object, to);
    return known != NULL;
}

/* A number of numpy, which has a class of its own for each width, as the int, the float or the bool it stands for. */
static PyObject *flet_py_plain_number(PyObject *object) {
    char *module = flet_py_text_of(flet_py_class_of(object), "__module__");
    bool number = module != NULL && strcmp(module, "numpy") == 0 && py.PyObject_HasAttrString(object, "item") && !py.PyObject_HasAttrString(object, "__len__");
    free(module);
    PyObject *item = number ? py.PyObject_GetAttrString(object, "item") : NULL;
    PyObject *plain = item == NULL ? NULL : py.PyObject_Vectorcall(item, NULL, 0, NULL);
    py.Py_DecRef(item);
    py.PyErr_Clear();
    return plain;
}

static bool flet_py_is_a(PyObject *object, PyObject *class_) {
    return class_ != NULL && py.PyObject_IsInstance(object, class_) == 1;
}

/* An object whose type is not said: a value when it is one of Python's plain types, else the object, which an Any holds. */
static void flet_py_take_any(FletCall *call, PyObject *object, FletValue *to) {
    static const FletPythonType real = { FLET_PY_FLOAT, "float", 0, NULL, NULL, NULL };
    PyObject *class_ = flet_py_class_of(object);
    if (object == py_known.yes || object == py_known.no) {
        flet_give_bool(to, object == py_known.yes);
        return;
    }
    bool is_member = class_ != py_known.long_ && class_ != py_known.str && flet_py_is_a(object, py_known.enum_);
    /* `class Celsius(float)` of one of the program's files is that class, not a float. */
    bool is_plain = class_ == py_known.long_ || class_ == py_known.float_ || class_ == py_known.str || class_ == py_known.list || class_ == py_known.dict;
    if (!is_plain && !is_member && (flet_py_is_a(object, py_known.long_) || flet_py_is_a(object, py_known.float_) || flet_py_is_a(object, py_known.str)) &&
            flet_py_take_known(call, object, class_, to))
        return;
    if (class_ == py_known.long_ || (!is_member && flet_py_is_a(object, py_known.long_))) {
        int over = 0;
        long long given = py.PyLong_AsLongLongAndOverflow(object, &over);
        if (over == 0) {
            flet_give_int(to, given);
            return;
        }
        flet_give_open(call, to, flet_py_new(object), &flet_py_open_kind);
        return;
    }
    if (class_ == py_known.float_ || flet_py_is_a(object, py_known.float_)) {
        flet_py_in(call, &real, object, to);
    } else if (class_ == py_known.str || (!is_member && flet_py_is_a(object, py_known.str))) {
        flet_py_take_text(call, &flet_py_any, object, to);
    } else if (class_ == py_known.list || class_ == py_known.tuple || class_ == py_known.set || class_ == py_known.frozenset) {
        int64_t count = 0;
        FletValue *items = flet_py_take_items(call, &flet_py_any, &flet_py_any, object, 0, &count);
        if (items == NULL)
            return;
        if (class_ == py_known.list || class_ == py_known.tuple)
            flet_give_list(call, to, items, count);
        else
            flet_give_set(call, to, items, count);
        flet_set_origin(to, class_ == py_known.tuple ? FLET_FROM_TUPLE : class_ == py_known.frozenset ? FLET_FROM_FROZEN : FLET_FROM_LIST);
    } else if (class_ == py_known.dict) {
        flet_py_take_dict(call, &flet_py_any, &flet_py_any, &flet_py_any, object, to);
    } else if (class_ == py_known.bytes || class_ == py_known.bytearray) {
        flet_py_take_bytes(call, &flet_py_any, object, to);
    } else if (!flet_py_take_known(call, object, class_, to)) {
        PyObject *plain = flet_py_plain_number(object);
        if (plain != NULL)
            flet_py_in(call, &flet_py_any, plain, to);
        else
            flet_give_open(call, to, flet_py_new(object), &flet_py_open_kind);
        py.Py_DecRef(plain);
    }
}

static void flet_py_in_deep(FletCall *call, const FletPythonType *type, PyObject *object, FletValue *to) {
    int64_t count = 0;
    FletValue *items;
    switch (type->kind) {
    case FLET_PY_LIST: case FLET_PY_TUPLE: case FLET_PY_ITERATOR:
        items = flet_py_take_items(call, type, type->first, object, type->kind == FLET_PY_TUPLE ? type->count : 0, &count);
        if (items != NULL)
            flet_give_list(call, to, items, count);
        if (flet_py_class_of(object) == py_known.tuple)
            flet_set_origin(to, FLET_FROM_TUPLE);
        return;
    case FLET_PY_SET:
        items = flet_py_take_items(call, type, type->first, object, 0, &count);
        if (items != NULL)
            flet_give_set(call, to, items, count);
        if (flet_py_class_of(object) == py_known.frozenset)
            flet_set_origin(to, FLET_FROM_FROZEN);
        return;
    case FLET_PY_DICT: flet_py_take_dict(call, type, type->first, type->second, object, to); return;
    case FLET_PY_RECORD: flet_py_take_record(call, type, (FletPythonRecord *)type->made, object, to); return;
    default: flet_py_take_any(call, object, to); return;
    }
}

/* The value of the program for a Python object, which is borrowed: null when the call fails. */
static void flet_py_in(FletCall *call, const FletPythonType *type, PyObject *object, FletValue *to) {
    flet_give_null(to);
    if (flet_failed(call))
        return;
    if (object == NULL) {
        flet_py_fail_raised(call);
        return;
    }
    switch (type->kind) {
    case FLET_PY_NONE:
        return;
    case FLET_PY_OPTION:
        if (object != py_known.none)
            flet_py_in(call, type->first, object, to);
        return;
    case FLET_PY_BOOL: {
        PyObject *plain = object == py_known.yes || object == py_known.no ? NULL : flet_py_plain_number(object);
        PyObject *truth = plain != NULL ? plain : object;
        if (truth == py_known.yes || truth == py_known.no)
            flet_give_bool(to, truth == py_known.yes);
        else
            flet_py_misfit(call, type, object);
        py.Py_DecRef(plain);
        return;
    }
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
    case FLET_PY_TEXT: flet_py_take_text(call, type, object, to); return;
    case FLET_PY_BYTES: flet_py_take_bytes(call, type, object, to); return;
    case FLET_PY_ENUM: flet_py_take_enum(call, type, (FletPythonEnum *)type->made, object, to); return;
    case FLET_PY_FLAG: flet_py_take_flag(call, type, (FletPythonClass *)type->made, object, to); return;
    case FLET_PY_OBJECT: flet_py_take_object(call, type, (FletPythonClass *)type->made, object, to); return;
    default: break;
    }
    if (object == py_known.none && type->kind == FLET_PY_ANY)
        return;
    if (!flet_py_go_deeper(call))
        return;
    flet_py_in_deep(call, type, object, to);
    py.Py_LeaveRecursiveCall();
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
    if (count >= 2 && py.PyBytes_AsStringAndSize(args[1], &bytes, &length) != 0)
        return NULL;
    flet_py_prints = true;
    if (number == 2)
        fflush(stdout);
    if (count < 2) {
        fflush(stream);
    } else {
        fwrite(bytes, 1, (size_t)length, stream);
        flet_py.has_written = true;
    }
    flet_py_prints = false;
    return flet_py_new(py_known.none);
}

static PyMethodDef flet_py_write_method = { "write", (void *)flet_py_write, METH_FASTCALL, NULL };

static const char flet_py_prelude[] =
    "import _signal, enum, io, os, sys\n"
    "import _frozen_importlib as _machinery, _frozen_importlib_external as _external\n"
    "\n"
    "class FrogletError(Exception):\n"
    "    '''An Error of the Froglet program, on its way through Python.'''\n"
    "    __module__ = 'froglet'\n"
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
    "def own_process():\n"
    "    # Python takes Ctrl-C when _signal is loaded, by any module: it stays the program's.\n"
    "    if _signal.getsignal(_signal.SIGINT) is _signal.default_int_handler:\n"
    "        _signal.signal(_signal.SIGINT, _signal.SIG_DFL)\n"
    "    sys.stdout = sys.__stdout__ = _open(1, '<stdout>', sys.stdout, write_through=True)\n"
    "    sys.stderr = sys.__stderr__ = _open(2, '<stderr>', sys.stderr, line_buffering=True)\n"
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
    "class _Froglet:\n"
    "    '''`from froglet import FrogletError`, when no package of that name is installed.'''\n"
    "    def find_spec(self, name, path=None, target=None):\n"
    "        return _machinery.ModuleSpec(name, self) if name == 'froglet' else None\n"
    "    def create_module(self, spec):\n"
    "        return None\n"
    "    def exec_module(self, module):\n"
    "        module.FrogletError = FrogletError\n"
    "\n"
    "_files = _Files()\n"
    "sys.meta_path.insert(0, _files)\n"
    "sys.meta_path.append(_Froglet())\n"
    "\n"
    "def add_files(files, folders):\n"
    "    for name, path, text, is_package in files:\n"
    "        _files.files.setdefault(name, (path, text, is_package))\n"
    "    # A folder without an __init__.py is a package all the same.\n"
    "    for name, path, text, is_package in files:\n"
    "        path = os.path.dirname(os.path.dirname(path) if is_package else path)\n"
    "        while '.' in name:\n"
    "            name = name.rpartition('.')[0]\n"
    "            _files.files.setdefault(name, (os.path.join(path, '__init__.py'), b'', True))\n"
    "            path = os.path.dirname(path)\n"
    "    for folder in folders:\n"
    "        if folder not in sys.path and os.path.isdir(folder):\n"
    "            sys.path.insert(0, folder)\n"
    "\n"
    "def call(function, /, *args, **named):\n"
    "    # The caller that a function of a package may look for: pandas' query reads its variables.\n"
    "    return function(*args, **named)\n"
    "\n"
    "Function = type(call)\n"
    "Method = type(_files.is_package)\n"
    "Enum = enum.Enum\n";

/* ── Which Python ── */

/* One to try: its library, the python that says where its packages are, and the minor version when it is known. */
typedef struct FletPyFound {
    char *library, *executable;
    int minor;
} FletPyFound;

static bool flet_py_exists(const char *path) {
    struct stat found;
    return path != NULL && stat(path, &found) == 0;
}

static char *flet_py_join(const char *folder, const char *name) {
    FletPyText made = { 0 };
    flet_py_say(&made, "%s/%s", folder, name);
    return made.text;
}

/* `path` without its last `count` names. */
static char *flet_py_above(const char *path, int count) {
    char *made = path == NULL ? NULL : strdup(path);
    for (; made != NULL && count > 0; count--) {
        char *last = strrchr(made, '/');
        if (last != NULL)
            *last = '\0';
    }
    return made;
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

/* Replaces `path/start*` by the last name, in the order of the letters, that starts so; false without one. */
static bool flet_py_expand(char **path) {
    size_t length = *path == NULL ? 0 : strlen(*path);
    if (length == 0 || (*path)[length - 1] != '*')
        return length > 0;
    char *folder = flet_py_above(*path, 1), *best = NULL;
    const char *start = strrchr(*path, '/') + 1;
    size_t same = strlen(start) - 1;
    DIR *entries = folder == NULL ? NULL : opendir(folder);
    for (struct dirent *entry; entries != NULL && (entry = readdir(entries)) != NULL;) {
        if (strncmp(entry->d_name, start, same) == 0 && (best == NULL || strcmp(entry->d_name, best) > 0)) {
            free(best);
            best = strdup(entry->d_name);
        }
    }
    if (entries != NULL)
        closedir(entries);
    char *made = best == NULL ? NULL : flet_py_join(folder, best);
    free(folder);
    free(best);
    free(*path);
    *path = made;
    return made != NULL;
}

/* The Python 3.`minor` installed in `folder`. */
static bool flet_py_look_in(const char *folder, int minor, FletPyFound *found) {
    for (const char *const *pattern = flet_python_home.libraries; folder != NULL && *pattern != NULL; pattern++) {
        char *file = flet_py_fill(*pattern, minor);
        char *library = file == NULL ? NULL : flet_py_join(folder, file);
        free(file);
        if (!flet_py_exists(library)) {
            free(library);
            continue;
        }
        char name[32];
        snprintf(name, sizeof name, "bin/python3.%d", minor);
        found->library = library;
        found->executable = flet_py_join(folder, name);
        found->minor = minor;
        return true;
    }
    return false;
}

/* The value of `name = value` in the text of a pyvenv.cfg, copied. */
static char *flet_py_setting(const char *text, const char *name) {
    size_t length = strlen(name);
    for (const char *line = text; line != NULL; line = strchr(line, '\n') != NULL ? strchr(line, '\n') + 1 : NULL) {
        const char *at = line + length;
        if (strncmp(line, name, length) != 0)
            continue;
        at += strspn(at, " \t");
        if (*at != '=')
            continue;
        at++;
        at += strspn(at, " \t");
        return strndup(at, strcspn(at, "\r\n"));
    }
    return NULL;
}

static char *flet_py_read(const char *path) {
    FILE *file = path == NULL ? NULL : fopen(path, "rb");
    char *text = file == NULL ? NULL : (char *)calloc(1, 65536);
    if (text != NULL)
        (void)fread(text, 1, 65535, file);
    if (file != NULL)
        fclose(file);
    return text;
}

/* The virtual environment in `folder`. */
static bool flet_py_look_in_environment(const char *folder, FletPyFound *found) {
    char *path = folder == NULL || *folder == '\0' ? NULL : flet_py_join(folder, "pyvenv.cfg");
    char *text = flet_py_read(path);
    char *home = text == NULL ? NULL : flet_py_setting(text, "home");
    char *version = text == NULL ? NULL : flet_py_setting(text, "version_info");
    if (version == NULL && text != NULL)
        version = flet_py_setting(text, "version");
    char *base = flet_py_above(home, 1);
    const char *dot = version == NULL ? NULL : strchr(version, '.');
    bool good = dot != NULL && flet_py_look_in(base, atoi(dot + 1), found);
    if (good) {
        free(found->executable);
        found->executable = flet_py_join(folder, "bin/python");
    }
    free(path);
    free(text);
    free(home);
    free(version);
    free(base);
    return good;
}

/* Every version, the newest first. */
static bool flet_py_look_in_all(const char *folder, FletPyFound *found) {
    for (int minor = 30; minor >= 9; minor--) {
        if (flet_py_look_in(folder, minor, found))
            return true;
    }
    return false;
}

/* What FROG_PYTHON names: a python, the folder of an environment, or that of an installation. */
static bool flet_py_look_named(const char *named, FletPyFound *found) {
    struct stat what;
    if (named == NULL || *named == '\0' || stat(named, &what) != 0)
        return false;
    char *folder = S_ISDIR(what.st_mode) ? strdup(named) : flet_py_above(named, 2);
    bool good = flet_py_look_in_environment(folder, found) || flet_py_look_in_all(folder, found);
    free(folder);
    if (!good && !S_ISDIR(what.st_mode)) {
        char *real = realpath(named, NULL);
        folder = flet_py_above(real, 2);
        good = flet_py_look_in_all(folder, found);
        free(folder);
        free(real);
    }
    return good;
}

/* The environment in the folder of the program itself, which may have moved with it. */
static bool flet_py_look_beside(FletPyFound *found) {
    char path[4096];
    path[0] = '\0';
#ifdef __APPLE__
    uint32_t size = sizeof path;
    if (_NSGetExecutablePath(path, &size) != 0)
        return false;
#else
    ssize_t length = readlink("/proc/self/exe", path, sizeof path - 1);
    path[length > 0 ? length : 0] = '\0';
#endif
    char *real = realpath(path, NULL), *folder = flet_py_above(real, 1);
    bool good = false;
    for (int k = 0; k < 2 && !good; k++) {
        char *environment = folder == NULL ? NULL : flet_py_join(folder, k == 0 ? ".venv" : "venv");
        good = flet_py_look_in_environment(environment, found);
        free(environment);
    }
    free(real);
    free(folder);
    return good;
}

/* `round` 0: only the version the program was built with, whose packages fit; 1: any. */
static bool flet_py_look_installed(int round, FletPyFound *found) {
    for (int minor = round == 0 ? flet_python_home.minor : 30; minor >= (round == 0 ? flet_python_home.minor : 9) && minor > 0; minor--) {
        for (const char *const *place = flet_python_home.places; *place != NULL; place++) {
            char *folder = flet_py_fill(*place, minor);
            bool good = flet_py_expand(&folder) && flet_py_look_in(folder, minor, found);
            free(folder);
            if (good)
                return true;
        }
    }
    return false;
}

static void flet_py_let_found(FletPyFound *found) {
    free(found->library);
    free(found->executable);
    found->library = found->executable = NULL;
}

/* What FROG_PYTHON asks for, or NULL: another one is not taken in its place. FROGLET_PYTHON is its name before. */
static const char *flet_py_asked(void) {
    const char *asked = getenv("FROG_PYTHON");
    asked = asked != NULL && *asked != '\0' ? asked : getenv("FROGLET_PYTHON");
    return asked != NULL && *asked != '\0' ? asked : NULL;
}

static bool flet_py_look_step(int step, FletPyFound *found) {
    switch (step) {
    case 0: return flet_py_look_named(flet_py_asked(), found);
    case 1:
        if (flet_python_home.library == NULL || !flet_py_exists(flet_python_home.library) || !flet_py_exists(flet_python_home.executable))
            return false;
        found->library = strdup(flet_python_home.library);
        found->executable = strdup(flet_python_home.executable);
        return true;
    case 2: return flet_py_look_beside(found);
    case 3: return flet_py_look_in_environment(getenv("VIRTUAL_ENV"), found);
    case 4: return flet_py_look_installed(0, found);
    default: return flet_py_look_installed(1, found);
    }
}

/* Loads the first Python that works. The names are global: Python's own modules look for its functions there. */
static void *flet_py_load(FletPyFound *found, FletPyText *problem) {
    for (int step = 0; step < (flet_py_asked() != NULL ? 1 : 6); step++) {
        if (!flet_py_look_step(step, found))
            continue;
        void *handle = dlopen(found->library, RTLD_NOW | RTLD_GLOBAL);
        if (handle != NULL)
            return handle;
        const char *said = dlerror();
        flet_py_say(problem, "%s%s", problem->length > 0 ? "; " : "", said != NULL ? said : found->library);
        flet_py_let_found(found);
    }
    return NULL;
}

static void flet_py_fail_missing(FletCall *call, FletPyText *problem) {
    FletPyText text = { 0 };
    if (flet_py_asked() != NULL) {
        flet_py_say(&text, "'%s' is Python, and FROG_PYTHON names %s, where there is no Python 3.9 or later with its library.", call->name, flet_py_asked());
    } else {
        flet_py_say(&text, "'%s' is Python, and none that can be used was found: not ", call->name);
        if (flet_python_home.library != NULL)
            flet_py_say(&text, "where it was when the program was built (%s), nor ", flet_python_home.library);
        flet_py_say(&text, "in a .venv beside the program or VIRTUAL_ENV, nor in the folders of Homebrew, python.org, uv, pyenv, /usr and /usr/local. "
            "Install Python 3.9 or later with its library, or set FROG_PYTHON to its python.");
    }
    if (problem->length > 0)
        flet_py_say(&text, " %s.", problem->text);
    flet_fail(call, "FLET3110", text.text != NULL ? text.text : "No Python was found.");
    free(text.text);
}

/* ── Starting ── */

/* PyObject_Vectorcall, which 3.9 and 3.10 have in their headers only. */
static PyObject *flet_py_call_older(PyObject *target, PyObject *const *args, size_t count, PyObject *names) {
    Py_ssize_t placed = (Py_ssize_t)(count & ~PY_VECTORCALL_ARGUMENTS_OFFSET), named = names == NULL ? 0 : py.PyTuple_Size(names);
    PyObject *given = py.PyTuple_New(placed), *others = named == 0 ? NULL : py.PyDict_New();
    for (Py_ssize_t k = 0; given != NULL && k < placed; k++)
        py.PyTuple_SetItem(given, k, flet_py_new(args[k]));
    for (Py_ssize_t k = 0; others != NULL && k < named; k++)
        py.PyDict_SetItem(others, py.PyTuple_GetItem(names, k), args[placed + k]);
    PyObject *answer = given == NULL || (others == NULL && named > 0) ? NULL : py.PyObject_Call(target, given, others);
    py.Py_DecRef(given);
    py.Py_DecRef(others);
    return answer;
}

/* A write to a pipe or a connection that its other side has closed; the signal comes to the thread that writes. Python code gets
 * its BrokenPipeError, which it counts on; the program ends, as it does without Python, when it is the one that writes. */
static void flet_py_pipe_closed(int number) {
    bool in_python = flet_py_thread == NULL || flet_py_thread->holds;
    if (in_python && !flet_py_prints && !flet_py.has_ended)
        return;
    struct sigaction usual;
    memset(&usual, 0, sizeof usual);
    usual.sa_handler = SIG_DFL;
    sigemptyset(&usual.sa_mask);
    sigaction(number, &usual, NULL);
    raise(number);
}

/* Unless the program has its own way with that signal. */
static void flet_py_watch_pipes(void) {
    struct sigaction now, ours;
    if (sigaction(SIGPIPE, NULL, &now) != 0 || (now.sa_flags & SA_SIGINFO) != 0 || now.sa_handler != SIG_DFL)
        return;
    memset(&ours, 0, sizeof ours);
    ours.sa_handler = flet_py_pipe_closed;
    ours.sa_flags = SA_RESTART;
    sigemptyset(&ours.sa_mask);
    sigaction(SIGPIPE, &ours, NULL);
}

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
    if (py.PyObject_Vectorcall == NULL)
        py.PyObject_Vectorcall = flet_py_call_older;
    static const struct { const char *name; PyObject **place; } objects[] = {
        { "_Py_NoneStruct", &py_known.none }, { "_Py_TrueStruct", &py_known.yes }, { "_Py_FalseStruct", &py_known.no },
        { "PyLong_Type", &py_known.long_ }, { "PyFloat_Type", &py_known.float_ }, { "PyUnicode_Type", &py_known.str },
        { "PyBytes_Type", &py_known.bytes }, { "PyByteArray_Type", &py_known.bytearray }, { "PyList_Type", &py_known.list },
        { "PyTuple_Type", &py_known.tuple }, { "PyDict_Type", &py_known.dict }, { "PySet_Type", &py_known.set },
        { "PyFrozenSet_Type", &py_known.frozenset }
    };
    for (size_t k = 0; k < sizeof objects / sizeof objects[0]; k++) {
        *objects[k].place = (PyObject *)dlsym(handle, objects[k].name);
        if (*objects[k].place == NULL && problem->length == 0)
            flet_py_say(problem, "it has no %s", objects[k].name);
    }
    PyObject **runtime_error = (PyObject **)dlsym(handle, "PyExc_RuntimeError"), **type_error = (PyObject **)dlsym(handle, "PyExc_TypeError");
    if (runtime_error == NULL || type_error == NULL)
        flet_py_say(problem, "it has no exceptions");
    const char *version = problem->length > 0 ? "" : py.Py_GetVersion();
    if (problem->length == 0 && (strncmp(version, "3.", 2) != 0 || atoi(version + 2) < 9))
        flet_py_say(problem, "it is Python %.*s, and frog calls 3.9 and later", (int)strcspn(version, " "), version);
    return problem->length == 0;
}

/* These are variables that Python fills when it starts. */
static void flet_py_look_up_errors(void *handle) {
    py_known.runtime_error = *(PyObject **)dlsym(handle, "PyExc_RuntimeError");
    py_known.type_error = *(PyObject **)dlsym(handle, "PyExc_TypeError");
}

/* Python 3.14 and later say why they cannot start; the older ones would end the process. What Python does with the signals,
 * its options and its variables of the environment is left alone: they are the program's. */
static bool flet_py_initialize(void *handle, const char *executable, FletPyText *problem) {
    if (py.PyInitConfig_Create != NULL && py.Py_InitializeFromInitConfig != NULL) {
        void *config = py.PyInitConfig_Create();
        const char *said = NULL;
        char *arguments[1] = { (char *)"" };
        bool good = config != NULL && py.PyInitConfig_SetStr(config, "executable", executable) == 0 &&
            py.PyInitConfig_SetInt(config, "utf8_mode", 1) == 0 && py.PyInitConfig_SetInt(config, "isolated", 0) == 0 &&
            py.PyInitConfig_SetInt(config, "use_environment", 0) == 0 && py.PyInitConfig_SetInt(config, "user_site_directory", 1) == 0 &&
            py.PyInitConfig_SetInt(config, "safe_path", 1) == 0 && py.PyInitConfig_SetInt(config, "install_signal_handlers", 0) == 0 &&
            py.PyInitConfig_SetStrList(config, "argv", 1, arguments) == 0 && py.Py_InitializeFromInitConfig(config) == 0;
        if (!good && config != NULL)
            py.PyInitConfig_GetError(config, &said);
        if (!good)
            flet_py_say(problem, "it does not start: %s", said != NULL ? said : "out of memory");
        if (config != NULL)
            py.PyInitConfig_Free(config);
        return good;
    }
    int *flags[2] = { (int *)dlsym(handle, "Py_IgnoreEnvironmentFlag"), (int *)dlsym(handle, "Py_UTF8Mode") };
    for (int k = 0; k < 2; k++) {
        if (flags[k] != NULL)
            *flags[k] = 1;
    }
    static wchar_t name[4096];
    if (py.Py_SetProgramName != NULL && mbstowcs(name, executable, sizeof name / sizeof name[0] - 1) != (size_t)-1)
        py.Py_SetProgramName(name);
    py.Py_InitializeEx(0);
    return true;
}

/* `object`, or, when Python gave NULL, its reason added to `problem`. */
static PyObject *flet_py_need(FletPyText *problem, PyObject *object) {
    if (object == NULL && problem->length == 0) {
        PyObject *raised = flet_py_raised();
        char *name = raised == NULL ? NULL : flet_py_type_name(raised), *text = flet_py_text_of(raised, NULL);
        flet_py_say(problem, "%s: %s", name != NULL ? name : "it does not say why", text != NULL ? text : "");
        free(name);
        free(text);
        py.Py_DecRef(raised);
    }
    return object;
}

static bool flet_py_run_prelude(FletPyText *problem) {
    PyObject *module = flet_py_need(problem, py.PyImport_AddModule("_froglet"));
    PyObject *names = module == NULL ? NULL : py.PyModule_GetDict(module);
    PyObject *write = names == NULL ? NULL : flet_py_need(problem, py.PyCFunction_NewEx(&flet_py_write_method, NULL, NULL));
    PyObject *code = write == NULL || py.PyObject_SetAttrString(module, "_write", write) != 0 ? NULL
        : flet_py_need(problem, py.Py_CompileString(flet_py_prelude, "<froglet>", Py_file_input));
    PyObject *done = code == NULL ? NULL : flet_py_need(problem, py.PyEval_EvalCode(code, names, names));
    py.Py_DecRef(write);
    py.Py_DecRef(code);
    py.Py_DecRef(done);
    if (done == NULL)
        return false;
    py_known.froglet_error = flet_py_need(problem, py.PyObject_GetAttrString(module, "FrogletError"));
    py_known.add_files = flet_py_need(problem, py.PyObject_GetAttrString(module, "add_files"));
    py_known.enum_ = flet_py_need(problem, py.PyObject_GetAttrString(module, "Enum"));
    py_known.call = flet_py_need(problem, py.PyObject_GetAttrString(module, "call"));
    py_known.function = flet_py_need(problem, py.PyObject_GetAttrString(module, "Function"));
    py_known.method = flet_py_need(problem, py.PyObject_GetAttrString(module, "Method"));
    PyObject *own = flet_py.is_ours ? flet_py_need(problem, py.PyObject_GetAttrString(module, "own_process")) : NULL;
    done = own == NULL ? NULL : flet_py_need(problem, py.PyObject_Vectorcall(own, NULL, 0, NULL));
    py.Py_DecRef(own);
    py.Py_DecRef(done);
    return problem->length == 0;
}

/* Starts Python, on the thread that will end it. */
static bool flet_py_begin(void *handle, const char *executable, FletPyText *problem) {
    FletCall *none = NULL;
    if (flet_py.is_ours && !flet_py_initialize(handle, executable, problem))
        return false;
    flet_py_look_up_errors(handle);
    if (!flet_py_know_thread(none)) {
        flet_py_say(problem, "there is no memory left");
        return false;
    }
    flet_py.starter = flet_py_thread->number;
    bool took = true;
    if (flet_py.is_ours)
        flet_py_thread->holds = true;
    else
        took = flet_py_take();
    bool good = flet_py_run_prelude(problem);
    flet_py_let(took);
    return good;
}

/* Only the thread that started Python may end it. When a worker is the first to call it, which may be gone by then, Python has a
 * thread of its own, which does nothing in between. */
enum { FLET_PY_NOT_KEPT, FLET_PY_BEGINS, FLET_PY_FAILED, FLET_PY_RUNS, FLET_PY_ENDS };
static struct {
    pthread_mutex_t lock;
    pthread_cond_t changed;
    pthread_t thread;
    int32_t state;
    void *handle;
    const char *executable;
    FletPyText *problem;
} flet_py_keeper = { .lock = PTHREAD_MUTEX_INITIALIZER, .changed = PTHREAD_COND_INITIALIZER };

static void flet_py_keeper_is(int32_t state) {
    pthread_mutex_lock(&flet_py_keeper.lock);
    flet_py_keeper.state = state;
    pthread_cond_broadcast(&flet_py_keeper.changed);
    pthread_mutex_unlock(&flet_py_keeper.lock);
}

/* Waits until the keeper is no longer in `state`; what it is then. */
static int32_t flet_py_keeper_after(int32_t state) {
    pthread_mutex_lock(&flet_py_keeper.lock);
    while (flet_py_keeper.state == state)
        pthread_cond_wait(&flet_py_keeper.changed, &flet_py_keeper.lock);
    int32_t now = flet_py_keeper.state;
    pthread_mutex_unlock(&flet_py_keeper.lock);
    return now;
}

static void *flet_py_keep(void *unused) {
    (void)unused;
    bool good = flet_py_begin(flet_py_keeper.handle, flet_py_keeper.executable, flet_py_keeper.problem);
    flet_py_keeper_is(good ? FLET_PY_RUNS : FLET_PY_FAILED);
    if (good && flet_py_keeper_after(FLET_PY_RUNS) == FLET_PY_ENDS) {
        flet_py_take();
        py.Py_FinalizeEx();
    }
    return NULL;
}

static bool flet_py_begin_apart(void *handle, const char *executable, FletPyText *problem) {
    flet_py_keeper.handle = handle;
    flet_py_keeper.executable = executable;
    flet_py_keeper.problem = problem;
    flet_py_keeper.state = FLET_PY_BEGINS;
    pthread_attr_t attributes;
    pthread_attr_init(&attributes);
    pthread_attr_setstacksize(&attributes, (size_t)8 << 20);
    bool made = pthread_create(&flet_py_keeper.thread, &attributes, flet_py_keep, NULL) == 0;
    pthread_attr_destroy(&attributes);
    if (!made) {
        flet_py_keeper.state = FLET_PY_NOT_KEPT;
        flet_py_say(problem, "there is no thread left for it");
        return false;
    }
    bool good = flet_py_keeper_after(FLET_PY_BEGINS) == FLET_PY_RUNS;
    if (!good)
        pthread_join(flet_py_keeper.thread, NULL);
    return good;
}

static bool flet_py_is_main_thread(void) {
#ifdef __APPLE__
    return pthread_main_np() != 0;
#else
    return (long)getpid() == syscall(SYS_gettid);
#endif
}

/* The program ends: Python runs what was to run then (atexit), closes its files and waits for its threads, as when a program
 * of its own ends; not from inside one of its calls. */
static void flet_py_end(void) {
    FletPyThread *thread = flet_py_thread;
    if (flet_py.has_ended || (thread != NULL && (thread->holds || thread->inside > 0)))
        return;
    if (flet_py_keeper.state == FLET_PY_RUNS) {
        flet_py.has_ended = true;
        flet_py_keeper_is(FLET_PY_ENDS);
        pthread_join(flet_py_keeper.thread, NULL);
    } else if (thread != NULL && thread->number == flet_py.starter) {
        flet_py_take();
        flet_py.has_ended = true;
        py.Py_FinalizeEx();
    }
    fflush(stdout);
}

static bool flet_py_start_locked(FletCall *call) {
    static bool has_key = false;
    FletPyText problem = { 0 };
    FletPyFound found = { 0 };
    /* A program that is a library may have been loaded by Python itself. */
    int (*running)(void) = (int (*)(void))dlsym(RTLD_DEFAULT, "Py_IsInitialized");
    flet_py.is_ours = running == NULL || !running();
    void *handle = flet_py.is_ours ? flet_py_load(&found, &problem) : RTLD_DEFAULT;
    if (handle == NULL) {
        flet_py_fail_missing(call, &problem);
        free(problem.text);
        return false;
    }
    problem.length = 0;
    has_key = has_key || pthread_key_create(&flet_py.ends, flet_py_thread_ends) == 0;
    bool good = flet_py_look_up(handle, &problem) && (flet_py.is_ours && !flet_py_is_main_thread() ? flet_py_begin_apart(handle, found.executable, &problem)
        : flet_py_begin(handle, found.executable, &problem));
    if (!good)
        flet_py_fail_saying(call, "FLET3110", "The Python of %s cannot be used: %s.", found.library != NULL ? found.library : "this process", problem.text);
    flet_py_let_found(&found);
    free(problem.text);
    if (good) {
        flet_know_language(&flet_py_open_kind);
        if (flet_py.is_ours) {
            flet_py_watch_pipes();
            atexit(flet_py_end);
        }
        __atomic_store_n(&flet_py.ready, 1, __ATOMIC_RELEASE);
    }
    return good;
}

static bool flet_py_start(FletCall *call) {
    if (__atomic_load_n(&flet_py.ready, __ATOMIC_ACQUIRE))
        return flet_py_know_thread(call);
    pthread_mutex_lock(&flet_py.lock);
    bool good = flet_py.ready || flet_py_start_locked(call);
    pthread_mutex_unlock(&flet_py.lock);
    return good && flet_py_know_thread(call);
}

/* ── Calls ── */

/* The arguments of one call: those given by their places, then those given by their names. */
typedef struct FletPyGiven {
    PyObject **all, **names;        /* the first place of `all` is Python's to use */
    int32_t placed, named, room;
    PyObject *few[13], *few_names[12];
} FletPyGiven;

/* Adds an argument, and its name or NULL; takes both. */
static bool flet_py_push(FletCall *call, FletPyGiven *given, PyObject *made, PyObject *name) {
    int32_t count = given->placed + given->named;
    if (made != NULL && count == given->room) {
        PyObject **all = (PyObject **)flet_room(call, ((size_t)given->room * 2 + 1) * sizeof *all);
        PyObject **names = (PyObject **)flet_room(call, (size_t)given->room * 2 * sizeof *names);
        if (names != NULL) {
            memcpy(all, given->all, ((size_t)count + 1) * sizeof *all);
            memcpy(names, given->names, (size_t)given->named * sizeof *names);
            given->all = all;
            given->names = names;
            given->room *= 2;
        }
    }
    if (made == NULL || count == given->room) {
        py.Py_DecRef(made);
        py.Py_DecRef(name);
        return false;
    }
    given->all[count + 1] = made;
    if (name == NULL)
        given->placed++;
    else
        given->names[given->named++] = name;
    return true;
}

/* The names of a function's parameters, made once. */
static PyObject **flet_py_parameter_names(FletCall *call, FletPythonFunction *function) {
    PyObject **known = (PyObject **)__atomic_load_n(&function->known, __ATOMIC_ACQUIRE);
    if (known != NULL)
        return known;
    known = (PyObject **)calloc((size_t)function->count + 1, sizeof *known);
    for (int32_t k = 0; known != NULL && k < function->count; k++)
        known[k] = flet_py_made(call, py.PyUnicode_InternFromString(function->parameters[k].name));
    __atomic_store_n(&function->known, (void *)known, __ATOMIC_RELEASE);
    return known;
}

/* `*name`: each element is an argument. */
static void flet_py_push_rest(FletCall *call, FletPyGiven *given, const FletPythonParameter *parameter, const FletValue *value) {
    size_t count = flet_count(call, value);
    for (size_t k = 0; k < count && !flet_failed(call); k++) {
        FletValue item = flet_item(call, value, (int64_t)k);
        flet_py_push(call, given, flet_py_out_held(call, parameter->type, &item), NULL);
        if (flet_size(value) != (int64_t)count)
            flet_fail_changed(call, value);
    }
}

/* `**name`: each entry is an argument given by its name. */
static void flet_py_push_others(FletCall *call, FletPyGiven *given, const FletPythonParameter *parameter, const FletValue *value) {
    FletValue name, held;
    int64_t count = flet_size(value);
    for (int64_t at = 0; !flet_failed(call) && flet_next_entry(call, value, &at, &name, &held);) {
        PyObject *made = flet_py_give_text(call, &name);
        if (made != NULL)
            flet_py_push(call, given, flet_py_out_held(call, parameter->type, &held), made);
        if (flet_size(value) != count)
            flet_fail_changed(call, value);
    }
}

static bool flet_py_gather(FletCall *call, FletPythonFunction *function, const FletValue *args, FletPyGiven *given) {
    const char *lacking = NULL;
    for (int32_t k = 0; k < function->count && !flet_failed(call); k++) {
        const FletPythonParameter *parameter = &function->parameters[k];
        const FletValue *value = &args[parameter->at];
        bool placed = parameter->how == FLET_PY_PLACED;
        if (parameter->may_lack && flet_is_null(value)) {
            lacking = placed ? parameter->name : lacking;
        } else if (parameter->how == FLET_PY_OTHERS) {
            flet_py_push_others(call, given, parameter, value);
        } else if (lacking != NULL && (parameter->only_placed || (parameter->how == FLET_PY_REST && flet_count(call, value) > 0))) {
            flet_py_fail_saying(call, "FLET2005", "'%s' takes `%s` by its place, after `%s`: give `%s` too.", call->name, parameter->name, lacking, lacking);
        } else if (parameter->how == FLET_PY_REST) {
            flet_py_push_rest(call, given, parameter, value);
        } else {
            PyObject **names = placed && lacking == NULL ? NULL : flet_py_parameter_names(call, function);
            flet_py_push(call, given, flet_py_out(call, parameter->type, value), names == NULL ? NULL : flet_py_new(names[k]));
        }
    }
    return !flet_failed(call);
}

static PyObject *flet_py_names_of(FletCall *call, FletPyGiven *given) {
    PyObject *names = given->named == 0 ? NULL : flet_py_made(call, py.PyTuple_New(given->named));
    for (int32_t k = 0; names != NULL && k < given->named; k++)
        py.PyTuple_SetItem(names, k, flet_py_new(given->names[k]));
    return names;
}

static void flet_py_begin_given(FletPyGiven *given) {
    given->all = given->few;
    given->names = given->few_names;
    given->placed = given->named = 0;
    given->room = 12;
}

static void flet_py_end_given(FletPyGiven *given) {
    for (int32_t k = 0; k < given->placed + given->named; k++)
        py.Py_DecRef(given->all[k + 1]);
    for (int32_t k = 0; k < given->named; k++)
        py.Py_DecRef(given->names[k]);
}

/* Calls `target`, a thing of a package: one written in Python has a caller that is Python too, as it always has there. */
static PyObject *flet_py_call_apart(FletCall *call, PyObject *target, FletPyGiven *given) {
    PyObject *class_ = flet_py_class_of(target);
    bool written = class_ == py_known.function || class_ == py_known.method;
    PyObject *names = flet_py_names_of(call, given), *answer = NULL;
    given->all[0] = target;
    if (!flet_failed(call))
        answer = flet_py_made(call, written ? py.PyObject_Vectorcall(py_known.call, given->all, (size_t)given->placed + 1, names)
            : py.PyObject_Vectorcall(target, given->all + 1, (size_t)given->placed | PY_VECTORCALL_ARGUMENTS_OFFSET, names));
    py.Py_DecRef(names);
    return answer;
}

/* Calls `target`, or the method of that name of the first argument. */
static PyObject *flet_py_call_given(FletCall *call, PyObject *target, FletPyGiven *given, bool is_method) {
    PyObject *names = flet_py_names_of(call, given), *answer = NULL;
    size_t count = (size_t)given->placed | PY_VECTORCALL_ARGUMENTS_OFFSET;
    if (!flet_failed(call))
        answer = flet_py_made(call, is_method ? py.PyObject_VectorcallMethod(target, given->all + 1, count, names)
            : py.PyObject_Vectorcall(target, given->all + 1, count, names));
    py.Py_DecRef(names);
    return answer;
}

/* What a function, a method or a class gives when it is called: a new reference, or NULL when the call fails. */
static PyObject *flet_py_invoke(FletCall *call, FletPythonFunction *function, const FletValue *args) {
    FletPyGiven given;
    flet_py_begin_given(&given);
    FletPythonClass *owner = function->owner;
    PyObject *target = NULL, *answer = NULL;
    if (function->act == FLET_PY_METHOD) {
        PyObject *self = (PyObject *)flet_to_held(call, &args[0], *owner->number);
        target = self == NULL ? NULL : flet_py_name(call, function->name, &function->target);
        if (target != NULL)
            flet_py_push(call, &given, flet_py_new(self), NULL);
    } else if (function->act == FLET_PY_MAKE || function->act == FLET_PY_FILL) {
        target = flet_py_find(call, function->module, NULL, owner->name, &owner->class_);
    } else {
        target = flet_py_find(call, function->module, owner, function->name, &function->target);
    }
    if (target != NULL && flet_py_gather(call, function, args, &given)) {
        bool is_apart = function->act == FLET_PY_CALL && function->module->file_count == 0;
        answer = is_apart ? flet_py_call_apart(call, target, &given) : flet_py_call_given(call, target, &given, function->act == FLET_PY_METHOD);
    }
    flet_py_end_given(&given);
    return answer;
}

/* What is asked of an object without a call: an attribute, its text, whether it equals another, its hash. */
static PyObject *flet_py_ask(FletCall *call, FletPythonFunction *function, const FletValue *args) {
    PyObject *self = (PyObject *)flet_to_held(call, &args[0], *function->owner->number);
    PyObject *name = self == NULL ? NULL : flet_py_name(call, function->name, &function->target);
    if (name == NULL)
        return NULL;
    if (function->act == FLET_PY_READ_OF)
        return flet_py_made(call, py.PyObject_GetAttr(self, name));
    if (function->act == FLET_PY_SHOW)
        return flet_py_made(call, py.PyObject_Str(self));
    if (function->act == FLET_PY_HASH) {
        Py_ssize_t hash = py.PyObject_Hash(self);
        return hash == -1 ? flet_py_made(call, NULL) : flet_py_made(call, py.PyLong_FromLongLong(hash));
    }
    if (function->act == FLET_PY_SAME) {
        PyObject *other = (PyObject *)flet_to_held(call, &args[1], *function->owner->number);
        int same = other == NULL ? 0 : py.PyObject_RichCompareBool(self, other, Py_EQ);
        return flet_failed(call) ? NULL : same < 0 ? flet_py_made(call, NULL) : flet_py_new(same ? py_known.yes : py_known.no);
    }
    PyObject *value = flet_py_out(call, function->parameters[0].type, &args[function->parameters[0].at]);
    if (value != NULL && py.PyObject_SetAttr(self, name, value) != 0)
        flet_py_fail_raised(call);
    py.Py_DecRef(value);
    return flet_failed(call) ? NULL : flet_py_new(py_known.none);
}

/* A function, which is called without arguments too, rather than given as an object. */
static bool flet_py_is_function(PyObject *object) {
    static const char *const kinds[] = { "function", "builtin_function_or_method", "method", "type", "ufunc", "partial", "_lru_cache_wrapper", "method-wrapper" };
    char *kind = flet_py_type_name(object);
    bool found = false;
    for (size_t k = 0; kind != NULL && k < sizeof kinds / sizeof kinds[0]; k++)
        found = found || strcmp(kind, kinds[k]) == 0;
    free(kind);
    return found;
}

/* Calls `target`, which is taken, with `count` values by their places, then those of a map. */
static PyObject *flet_py_call_loosely(FletCall *call, PyObject *target, const FletValue *values, int32_t count, const FletValue *named) {
    static const FletPythonParameter any = { "", &flet_py_any, 0, FLET_PY_REST, false, false };
    FletPyGiven given;
    flet_py_begin_given(&given);
    for (int32_t k = 0; k < count && !flet_failed(call); k++)
        flet_py_push(call, &given, flet_py_out(call, &flet_py_any, &values[k]), NULL);
    if (!flet_failed(call) && !flet_is_null(named))
        flet_py_push_others(call, &given, &any, named);
    PyObject *answer = flet_failed(call) ? NULL : flet_py_call_apart(call, target, &given);
    flet_py_end_given(&given);
    py.Py_DecRef(target);
    return answer;
}

/* An attribute of the module or of a class, as it is now, or what calling it gives. */
static PyObject *flet_py_look_at(FletCall *call, FletPythonFunction *function, const FletValue *args) {
    FletPythonClass *owner = function->owner;
    PyObject *in = owner != NULL ? flet_py_find(call, function->module, NULL, owner->name, &owner->class_) : flet_py_import(call, function->module);
    if (in == NULL || function->act == FLET_PY_ITSELF)
        return in == NULL ? NULL : flet_py_new(in);
    bool is_named = function->act == FLET_PY_ATTRIBUTE || function->act == FLET_PY_CALL_NAMED;
    PyObject *name = is_named ? flet_py_give_text(call, &args[0]) : flet_py_name(call, function->name, &function->target);
    PyObject *found = name == NULL ? NULL : flet_py_made(call, py.PyObject_GetAttr(in, name));
    if (is_named)
        py.Py_DecRef(name);
    if (found == NULL || function->act == FLET_PY_READ || function->act == FLET_PY_ATTRIBUTE)
        return found;
    if (function->act == FLET_PY_CALL_NAMED) {
        int32_t count = flet_is_null(&args[1]) ? 0 : (int32_t)flet_count(call, &args[1]);
        FletValue *values = (FletValue *)flet_room(call, (size_t)count * sizeof *values);
        for (int32_t k = 0; values != NULL && k < count; k++) {
            FletValue item = flet_item(call, &args[1], k);
            values[k] = flet_hold_value(&item);
        }
        PyObject *answer = flet_py_call_loosely(call, found, values, count, &args[2]);
        for (int32_t k = 0; values != NULL && k < count; k++)
            flet_drop(&values[k]);
        return answer;
    }
    /* What is given: up to the last one that is not null. */
    int32_t count = 6;
    while (count > 0 && flet_is_null(&args[count - 1]))
        count--;
    return count == 0 && flet_is_null(&args[6]) && !flet_py_is_function(found) ? found : flet_py_call_loosely(call, found, args, count, &args[6]);
}

/* What the program asks, by name, of an object that an Any holds. */

/* The end of a call into Python that a thread began: what Python wrote is seen now. */
static void flet_py_leave(bool took) {
    flet_py_let(took);
    if (took && flet_py.has_written) {
        flet_py.has_written = false;
        fflush(stdout);
    }
}

static void flet_py_open_call(FletCall *call, void *object, const char *name, const FletValue *args, int32_t count, const char *const *names, int32_t named, FletValue *to) {
    bool took = flet_py_take();
    PyObject *target = name == NULL ? flet_py_new((PyObject *)object) : flet_py_made(call, py.PyObject_GetAttrString((PyObject *)object, name));
    FletPyGiven given;
    flet_py_begin_given(&given);
    for (int32_t k = 0; target != NULL && k < count && !flet_failed(call); k++) {
        PyObject *shown = k < count - named ? NULL : flet_py_made(call, py.PyUnicode_InternFromString(names[k - (count - named)]));
        flet_py_push(call, &given, flet_py_out(call, &flet_py_any, &args[k]), shown);
    }
    PyObject *answer = target == NULL || flet_failed(call) ? NULL : flet_py_call_apart(call, target, &given);
    flet_py_end_given(&given);
    flet_py_in(call, &flet_py_any, answer, to);
    py.Py_DecRef(answer);
    py.Py_DecRef(target);
    flet_py_leave(took);
}

static void flet_py_open_get(FletCall *call, void *object, const char *name, FletValue *to) {
    bool took = flet_py_take();
    PyObject *found = py.PyObject_GetAttrString((PyObject *)object, name);
    if (found == NULL && (strcmp(name, "length") == 0 || strcmp(name, "isEmpty") == 0)) {
        /* What a List has, for what has a len(). */
        py.PyErr_Clear();
        Py_ssize_t size = py.PyObject_Size((PyObject *)object);
        found = size < 0 ? NULL : name[0] == 'l' ? py.PyLong_FromLongLong(size) : flet_py_new(size == 0 ? py_known.yes : py_known.no);
    }
    flet_py_in(call, &flet_py_any, flet_py_made(call, found), to);
    py.Py_DecRef(found);
    flet_py_leave(took);
}

static void flet_py_open_set(FletCall *call, void *object, const char *name, const FletValue *value) {
    bool took = flet_py_take();
    PyObject *made = flet_py_out(call, &flet_py_any, value);
    if (made != NULL && py.PyObject_SetAttrString((PyObject *)object, name, made) != 0)
        flet_py_fail_raised(call);
    py.Py_DecRef(made);
    flet_py_leave(took);
}

static void flet_py_open_item(FletCall *call, void *object, const FletValue *key, FletValue *to) {
    bool took = flet_py_take();
    PyObject *made = flet_py_out(call, &flet_py_any, key);
    PyObject *found = made == NULL ? NULL : flet_py_made(call, py.PyObject_GetItem((PyObject *)object, made));
    flet_py_in(call, &flet_py_any, found, to);
    py.Py_DecRef(found);
    py.Py_DecRef(made);
    flet_py_leave(took);
}

static void flet_py_open_set_item(FletCall *call, void *object, const FletValue *key, const FletValue *value) {
    bool took = flet_py_take();
    PyObject *made = flet_py_out(call, &flet_py_any, key), *held = made == NULL ? NULL : flet_py_out(call, &flet_py_any, value);
    if (held != NULL && py.PyObject_SetItem((PyObject *)object, made, held) != 0)
        flet_py_fail_raised(call);
    py.Py_DecRef(held);
    py.Py_DecRef(made);
    flet_py_leave(took);
}

static void flet_py_open_items(FletCall *call, void *object, FletValue *to) {
    static const FletPythonType items = { FLET_PY_LIST, "an iterable", 0, &flet_py_any, NULL, NULL };
    bool took = flet_py_take();
    flet_py_in(call, &items, (PyObject *)object, to);
    flet_py_leave(took);
}

static void flet_py_open_slice(FletCall *call, void *object, const FletValue *start, const FletValue *end, const FletValue *step, FletValue *to) {
    bool took = flet_py_take();
    PyObject *parts[3] = { flet_py_out(call, &flet_py_any, start), flet_py_out(call, &flet_py_any, end), flet_py_out(call, &flet_py_any, step) };
    PyObject *slice = flet_failed(call) ? NULL : flet_py_made(call, py.PySlice_New(parts[0], parts[1], parts[2]));
    PyObject *found = slice == NULL ? NULL : flet_py_made(call, py.PyObject_GetItem((PyObject *)object, slice));
    flet_py_in(call, &flet_py_any, found, to);
    py.Py_DecRef(found);
    py.Py_DecRef(slice);
    for (int k = 0; k < 3; k++)
        py.Py_DecRef(parts[k]);
    flet_py_leave(took);
}

static PyObject *flet_py_operated(char operation, PyObject *left, PyObject *right) {
    switch (operation) {
    case '+': return py.PyNumber_Add(left, right);
    case '-': return py.PyNumber_Subtract(left, right);
    case '*': return py.PyNumber_Multiply(left, right);
    case '/': return py.PyNumber_TrueDivide(left, right);
    case '%': return py.PyNumber_Remainder(left, right);
    case '_': return py.PyNumber_Negative(left);
    default: break;
    }
    int holds = py.PyObject_RichCompareBool(left, right, operation == '=' ? Py_EQ : operation == '<' ? Py_LT : operation == 'l' ? Py_LE : operation == '>' ? Py_GT : Py_GE);
    return holds < 0 ? NULL : flet_py_new(holds ? py_known.yes : py_known.no);
}

static void flet_py_open_operate(FletCall *call, char operation, const FletValue *left, const FletValue *right, FletValue *to) {
    bool took = flet_py_take();
    PyObject *first = flet_py_out(call, &flet_py_any, left), *second = right == NULL ? NULL : flet_py_out(call, &flet_py_any, right);
    PyObject *made = flet_failed(call) ? NULL : flet_py_made(call, flet_py_operated(operation, first, second));
    flet_py_in(call, &flet_py_any, made, to);
    py.Py_DecRef(made);
    py.Py_DecRef(second);
    py.Py_DecRef(first);
    flet_py_leave(took);
}

/* The program's Result: what the call gave, or its failure. */
static void flet_py_settle(FletCall *call, const FletPythonFunction *function, FletValue *result) {
    FletValue error, given = *result;
    bool failed = flet_take_error(call, &error);
    if (failed)
        flet_drop(&given);
    flet_give_variant(call, result, *function->outcome, failed ? 1 : 0, failed ? &error : &given, 1);
}

void flet_python_run(FletPythonFunction *function, void *module, const FletValue *args, FletValue *result, void *status) {
    FletCall state, *call = flet_begin(&state, module, status, function->name);
    flet_give_null(result);
    if (!flet_failed(call) && flet_py_start(call)) {
        bool took = flet_py_take();
        if (__atomic_load_n(&flet_py.left, __ATOMIC_RELAXED) != NULL)
            flet_py_drop_left();
        PyObject *answer = function->act < FLET_PY_READ ? flet_py_invoke(call, function, args)
            : function->act < FLET_PY_READ_OF ? flet_py_look_at(call, function, args) : flet_py_ask(call, function, args);
        if (answer != NULL && function->act == FLET_PY_MAKE) {
            flet_give_loose(call, result, answer, flet_py_release);
        } else if (answer != NULL && function->act == FLET_PY_FILL) {
            flet_hold(call, &args[0], answer, flet_py_release);
        } else {
            flet_py_in(call, function->result, answer, result);
            py.Py_DecRef(answer);
        }
        flet_py_leave(took);
    }
    if (function->outcome != NULL)
        flet_py_settle(call, function, result);
    flet_end(call);
}

#endif /* FLETLLVM_PYTHON_RUNTIME */
