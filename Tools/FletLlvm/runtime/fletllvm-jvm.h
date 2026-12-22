/* How a native program calls Java: what the shim of its Java classes (Tools/FletSelfHost/Foreign/JavaPlan.flet) includes, and
 * nothing else does. The shim is tables: one row for each function, whose types are written in letters, which the functions
 * below read. So every value crosses in one place, and a program of a thousand Java methods compiles no more code than one of
 * two.
 *
 * Nothing of a JDK is needed to compile this: JNI's types and the places of its functions are given here, as its
 * specification fixes them for every version since Java 1.2. The machine (libjvm) is looked for, loaded and started by the
 * first call, on a thread of its own, and never stopped. The classes of the program and the jars it depends on are in the
 * program; fletllvm-jvm.java, compiled beside it, reads them there.
 *
 * The letters:
 *   Z B C S I J F D V   a primitive, as in a descriptor; C is a text of one character
 *   z b c s i j f d     the box of one: java.lang.Integer...
 *   T  String      Q  a CharSequence, read by its toString    X  char[], a text    Y  byte[], a list of bytes
 *   K  a class, by its name
 *   aI aJ aD...    an array of a primitive      [n;e  an array of the class n, whose elements are e
 *   Lke Uke Mkkv   a List, a Set, a Map of the kind k (a array, l linked, h hashed, t sorted, c concurrent)
 *   Oe  an Optional     oI oJ oD  OptionalInt, OptionalLong, OptionalDouble
 *   ?e  the same as e, or null        *e  the same as e, an empty one for null: the last arguments of a method with `...`
 *   !e  the same as e, and never null, where A would be
 *   Rn; En; Hn;    the record, the enum, the object (of a class or an interface) of the row n of the unit's types
 *   Gn;            a function of the program, as the interface of the row n
 *   A              any object      Nn;  any object that is of the class of the row n */
#ifndef FLETLLVM_JVM_H
#define FLETLLVM_JVM_H

#include "fletllvm-foreign.h"
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#ifdef _WIN32
#include <windows.h>
#else
#include <dirent.h>
#include <dlfcn.h>
#include <pthread.h>
#endif

/* ── JNI ── */

typedef union FletJavaValue {
    uint8_t z;
    int8_t b;
    uint16_t c;
    int16_t s;
    int32_t i;
    int64_t j;
    float f;
    double d;
    void *l;
} FletJavaValue;

/* JNIEnv * and JavaVM *: the address of a table of functions. */
typedef void *const **FletJavaEnv;
typedef void *const **FletJavaMachine;

typedef struct FletJavaNative {
    char *name;
    char *signature;
    void *function;
} FletJavaNative;

/* Each function used, and its place in the table (JNI specification, chapter 4). */
#define FLET_JNI_FUNCTIONS(F) \
    F(DefineClass, 5, void *, const char *, void *, const int8_t *, int32_t) \
    F(FindClass, 6, void *, const char *) \
    F(Throw, 13, int32_t, void *) \
    F(ExceptionOccurred, 15, void *) \
    F(ExceptionClear, 17, void) \
    F(PushLocalFrame, 19, int32_t, int32_t) \
    F(PopLocalFrame, 20, void *, void *) \
    F(NewGlobalRef, 21, void *, void *) \
    F(DeleteGlobalRef, 22, void, void *) \
    F(DeleteLocalRef, 23, void, void *) \
    F(IsSameObject, 24, uint8_t, void *, void *) \
    F(NewLocalRef, 25, void *, void *) \
    F(NewObjectA, 30, void *, void *, void *, const FletJavaValue *) \
    F(IsInstanceOf, 32, uint8_t, void *, void *) \
    F(GetMethodID, 33, void *, void *, const char *, const char *) \
    F(CallObjectMethodA, 36, void *, void *, void *, const FletJavaValue *) \
    F(CallBooleanMethodA, 39, uint8_t, void *, void *, const FletJavaValue *) \
    F(CallByteMethodA, 42, int8_t, void *, void *, const FletJavaValue *) \
    F(CallCharMethodA, 45, uint16_t, void *, void *, const FletJavaValue *) \
    F(CallShortMethodA, 48, int16_t, void *, void *, const FletJavaValue *) \
    F(CallIntMethodA, 51, int32_t, void *, void *, const FletJavaValue *) \
    F(CallLongMethodA, 54, int64_t, void *, void *, const FletJavaValue *) \
    F(CallFloatMethodA, 57, float, void *, void *, const FletJavaValue *) \
    F(CallDoubleMethodA, 60, double, void *, void *, const FletJavaValue *) \
    F(CallVoidMethodA, 63, void, void *, void *, const FletJavaValue *) \
    F(GetFieldID, 94, void *, void *, const char *, const char *) \
    F(GetObjectField, 95, void *, void *, void *) \
    F(GetBooleanField, 96, uint8_t, void *, void *) \
    F(GetByteField, 97, int8_t, void *, void *) \
    F(GetCharField, 98, uint16_t, void *, void *) \
    F(GetShortField, 99, int16_t, void *, void *) \
    F(GetIntField, 100, int32_t, void *, void *) \
    F(GetLongField, 101, int64_t, void *, void *) \
    F(GetFloatField, 102, float, void *, void *) \
    F(GetDoubleField, 103, double, void *, void *) \
    F(SetObjectField, 104, void, void *, void *, void *) \
    F(SetBooleanField, 105, void, void *, void *, uint8_t) \
    F(SetByteField, 106, void, void *, void *, int8_t) \
    F(SetCharField, 107, void, void *, void *, uint16_t) \
    F(SetShortField, 108, void, void *, void *, int16_t) \
    F(SetIntField, 109, void, void *, void *, int32_t) \
    F(SetLongField, 110, void, void *, void *, int64_t) \
    F(SetFloatField, 111, void, void *, void *, float) \
    F(SetDoubleField, 112, void, void *, void *, double) \
    F(GetStaticMethodID, 113, void *, void *, const char *, const char *) \
    F(CallStaticObjectMethodA, 116, void *, void *, void *, const FletJavaValue *) \
    F(CallStaticBooleanMethodA, 119, uint8_t, void *, void *, const FletJavaValue *) \
    F(CallStaticByteMethodA, 122, int8_t, void *, void *, const FletJavaValue *) \
    F(CallStaticCharMethodA, 125, uint16_t, void *, void *, const FletJavaValue *) \
    F(CallStaticShortMethodA, 128, int16_t, void *, void *, const FletJavaValue *) \
    F(CallStaticIntMethodA, 131, int32_t, void *, void *, const FletJavaValue *) \
    F(CallStaticLongMethodA, 134, int64_t, void *, void *, const FletJavaValue *) \
    F(CallStaticFloatMethodA, 137, float, void *, void *, const FletJavaValue *) \
    F(CallStaticDoubleMethodA, 140, double, void *, void *, const FletJavaValue *) \
    F(CallStaticVoidMethodA, 143, void, void *, void *, const FletJavaValue *) \
    F(GetStaticFieldID, 144, void *, void *, const char *, const char *) \
    F(GetStaticObjectField, 145, void *, void *, void *) \
    F(GetStaticBooleanField, 146, uint8_t, void *, void *) \
    F(GetStaticByteField, 147, int8_t, void *, void *) \
    F(GetStaticCharField, 148, uint16_t, void *, void *) \
    F(GetStaticShortField, 149, int16_t, void *, void *) \
    F(GetStaticIntField, 150, int32_t, void *, void *) \
    F(GetStaticLongField, 151, int64_t, void *, void *) \
    F(GetStaticFloatField, 152, float, void *, void *) \
    F(GetStaticDoubleField, 153, double, void *, void *) \
    F(SetStaticObjectField, 154, void, void *, void *, void *) \
    F(SetStaticBooleanField, 155, void, void *, void *, uint8_t) \
    F(SetStaticByteField, 156, void, void *, void *, int8_t) \
    F(SetStaticCharField, 157, void, void *, void *, uint16_t) \
    F(SetStaticShortField, 158, void, void *, void *, int16_t) \
    F(SetStaticIntField, 159, void, void *, void *, int32_t) \
    F(SetStaticLongField, 160, void, void *, void *, int64_t) \
    F(SetStaticFloatField, 161, void, void *, void *, float) \
    F(SetStaticDoubleField, 162, void, void *, void *, double) \
    F(NewString, 163, void *, const uint16_t *, int32_t) \
    F(GetStringLength, 164, int32_t, void *) \
    F(GetArrayLength, 171, int32_t, void *) \
    F(NewObjectArray, 172, void *, int32_t, void *, void *) \
    F(GetObjectArrayElement, 173, void *, void *, int32_t) \
    F(SetObjectArrayElement, 174, void, void *, int32_t, void *) \
    F(NewBooleanArray, 175, void *, int32_t) \
    F(NewByteArray, 176, void *, int32_t) \
    F(NewCharArray, 177, void *, int32_t) \
    F(NewShortArray, 178, void *, int32_t) \
    F(NewIntArray, 179, void *, int32_t) \
    F(NewLongArray, 180, void *, int32_t) \
    F(NewFloatArray, 181, void *, int32_t) \
    F(NewDoubleArray, 182, void *, int32_t) \
    F(GetBooleanArrayRegion, 199, void, void *, int32_t, int32_t, void *) \
    F(GetByteArrayRegion, 200, void, void *, int32_t, int32_t, void *) \
    F(GetCharArrayRegion, 201, void, void *, int32_t, int32_t, void *) \
    F(GetShortArrayRegion, 202, void, void *, int32_t, int32_t, void *) \
    F(GetIntArrayRegion, 203, void, void *, int32_t, int32_t, void *) \
    F(GetLongArrayRegion, 204, void, void *, int32_t, int32_t, void *) \
    F(GetFloatArrayRegion, 205, void, void *, int32_t, int32_t, void *) \
    F(GetDoubleArrayRegion, 206, void, void *, int32_t, int32_t, void *) \
    F(SetBooleanArrayRegion, 207, void, void *, int32_t, int32_t, const void *) \
    F(SetByteArrayRegion, 208, void, void *, int32_t, int32_t, const void *) \
    F(SetCharArrayRegion, 209, void, void *, int32_t, int32_t, const void *) \
    F(SetShortArrayRegion, 210, void, void *, int32_t, int32_t, const void *) \
    F(SetIntArrayRegion, 211, void, void *, int32_t, int32_t, const void *) \
    F(SetLongArrayRegion, 212, void, void *, int32_t, int32_t, const void *) \
    F(SetFloatArrayRegion, 213, void, void *, int32_t, int32_t, const void *) \
    F(SetDoubleArrayRegion, 214, void, void *, int32_t, int32_t, const void *) \
    F(RegisterNatives, 215, int32_t, void *, const FletJavaNative *, int32_t) \
    F(GetJavaVM, 219, int32_t, FletJavaMachine *) \
    F(GetStringRegion, 220, void, void *, int32_t, int32_t, uint16_t *) \
    F(ExceptionCheck, 228, uint8_t) \
    F(NewDirectByteBuffer, 229, void *, const void *, int64_t)

#define FLET_JNI_TYPE(NAME, PLACE, RESULT, ...) \
    typedef RESULT (*FletJni##NAME)(FletJavaEnv, ##__VA_ARGS__); \
    enum { FletJniPlace##NAME = PLACE };
FLET_JNI_FUNCTIONS(FLET_JNI_TYPE)
#undef FLET_JNI_TYPE

/* A call of JNI, with the environment in `env`. */
#define JNI(NAME, ...) ((FletJni##NAME)(*env)[FletJniPlace##NAME])(env, ##__VA_ARGS__)

/* ── What a shim writes ── */

struct FletJavaUnit;

/* A component of a record (its reader and the letters of its type), a constant of an enum (its name), a parameter of a
 * function (its letters), whose last part is its result. */
typedef struct FletJavaPart {
    const char *name;
    const char *descriptor;
    const char *code;
    void *found;
} FletJavaPart;

typedef struct FletJavaType {
    char kind;                  /* R record, E enum, H class, I interface, G function, C a class that is only named */
    const char *name;           /* as the JVM names it */
    const int32_t *number;      /* where the number the program gives it is: an interface's is that of the class of its objects */
    const char *descriptor;     /* of a record's constructor */
    FletJavaPart *parts;
    int32_t count;
    const int32_t *above;       /* the rows of the classes and interfaces that every instance of it is of, up to -1 */
    const struct FletJavaUnit *unit;    /* of a function */
    void *found;                /* the class, once looked for: a global reference */
    void *made;                 /* a record's constructor */
} FletJavaType;

typedef struct FletJavaFunction {
    const char *name;           /* `Geometry.area`, for a message */
    char how;                   /* s static, v virtual, n constructor, c close, e equals, g p a static field read and written, r w an instance's */
    int32_t owner;              /* the row of its class */
    const char *member;
    const char *descriptor;
    const char *takes;          /* the letters of each argument, the object it is called on first */
    const char *gives;
    void *id;
} FletJavaFunction;

typedef struct FletJavaUnit {
    FletJavaType *types;
    int32_t count;
    FletJavaFunction *functions;
} FletJavaUnit;

typedef struct FletJavaProgram {
    const char *home;           /* the JDK the program was built with */
    int32_t needs;              /* the oldest Java that runs its classes */
    const FletJavaUnit *const *units;   /* up to a NULL */
    const char *const *jars;    /* where each jar starts and ends, up to a NULL */
    const char *loader;         /* the classes that read them: a length, then the bytes, one after the other */
    const char *loader_end;
} FletJavaProgram;
static const FletJavaProgram flet_java_program;

/* The bytes of a file, in the program: `NAME`, up to `NAME_end`. */
#if defined(__APPLE__)
#define FLET_JAVA_FILE(NAME, PATH) \
    __asm__(".section __DATA,__const\n.balign 16\n_" #NAME ":\n.incbin \"" PATH "\"\n_" #NAME "_end:\n.byte 0\n.text\n"); \
    extern const char NAME[], NAME##_end[];
#elif defined(_WIN32)
#define FLET_JAVA_FILE(NAME, PATH) \
    __asm__(".section .rdata,\"dr\"\n.balign 16\n" #NAME ":\n.incbin \"" PATH "\"\n" #NAME "_end:\n.byte 0\n.text\n"); \
    extern const char NAME[], NAME##_end[];
#else
#define FLET_JAVA_FILE(NAME, PATH) \
    __asm__(".section .rodata\n.balign 16\n" #NAME ":\n.incbin \"" PATH "\"\n" #NAME "_end:\n.byte 0\n.text\n"); \
    extern const char NAME[], NAME##_end[];
#endif

/* What the program printed goes out before Java prints: the C library of Windows alone holds back whole lines. */
static void flet_java_print_first(void) {
#ifdef _WIN32
    fflush(stdout);
#endif
}

/* ── A text that grows ── */

typedef struct FletJavaText {
    char *text;
    size_t length, room;
} FletJavaText;

static void flet_java_say(FletJavaText *to, const char *format, const char *a, const char *b) {
    size_t needed = strlen(format) + (a == NULL ? 0 : strlen(a)) + (b == NULL ? 0 : strlen(b)) + 1;
    if (to->length + needed > to->room) {
        size_t room = (to->length + needed) * 2;
        char *grown = (char *)realloc(to->text, room);
        if (grown == NULL)
            return;
        to->text = grown;
        to->room = room;
    }
    int written = snprintf(to->text + to->length, needed, format, a, b);
    if (written > 0)
        to->length += (size_t)written;
}

static char *flet_java_joined(const char *format, const char *a, const char *b) {
    FletJavaText made = { NULL, 0, 0 };
    flet_java_say(&made, format, a, b);
    return made.text;
}

/* ── The Java of the machine ── */

#ifdef _WIN32
#define FLET_JAVA_PROGRAM "java.exe"
#define FLET_JAVA_PATHS ';'
static const char *const flet_java_libraries[] = { "bin/server/jvm.dll", "jre/bin/server/jvm.dll", NULL };
#else
#define FLET_JAVA_PROGRAM "java"
#define FLET_JAVA_PATHS ':'
#ifdef __APPLE__
#define FLET_JAVA_LIBRARY "libjvm.dylib"
#else
#define FLET_JAVA_LIBRARY "libjvm.so"
#endif
#if defined(__aarch64__)
#define FLET_JAVA_PROCESSOR "aarch64"
#else
#define FLET_JAVA_PROCESSOR "amd64"
#endif
/* Java 9 and later, then Java 8, a JDK then a JRE. */
static const char *const flet_java_libraries[] = { "lib/server/" FLET_JAVA_LIBRARY, "jre/lib/server/" FLET_JAVA_LIBRARY,
    "jre/lib/" FLET_JAVA_PROCESSOR "/server/" FLET_JAVA_LIBRARY, "lib/" FLET_JAVA_PROCESSOR "/server/" FLET_JAVA_LIBRARY, NULL };
#endif

/* Where a home may be in the folder that a variable or an installer names. */
static const char *const flet_java_inside[] = { "", "/libexec/openjdk.jdk/Contents/Home", "/Contents/Home", NULL };

/* The folders that hold one folder for each Java, or that are one, for each system: `~` is the user's. */
static const char *const flet_java_places[] = {
#if defined(__APPLE__)
    "/opt/homebrew/opt/openjdk*", "/usr/local/opt/openjdk*", "/Library/Java/JavaVirtualMachines/*", "~/Library/Java/JavaVirtualMachines/*",
#elif defined(_WIN32)
    "C:/Program Files/Java/*", "C:/Program Files/Eclipse Adoptium/*", "C:/Program Files/Microsoft/jdk*", "C:/Program Files/Zulu/*",
    "C:/Program Files/Amazon Corretto/*",
#else
    "/usr/lib/jvm/*", "/usr/java/*", "/opt/java/*", "/home/linuxbrew/.linuxbrew/opt/openjdk*",
#endif
    "~/.sdkman/candidates/java/*", "~/.jdks/*", NULL
};

static bool flet_java_exists(const char *path) {
    FILE *file = fopen(path, "rb");
    if (file != NULL)
        fclose(file);
    return file != NULL;
}

/* What was looked at, for the message of a program that finds no Java. */
typedef struct FletJavaSearch {
    char *home;                 /* the best one until now, and its library */
    char *library;
    int32_t version;
    FletJavaText seen;
} FletJavaSearch;

/* The version in the `release` file of a home: 25, 8 for 1.8.0; 0 when it does not say. */
static int32_t flet_java_version(const char *home) {
    char *path = flet_java_joined("%s%s", home, "/release");
    FILE *file = path == NULL ? NULL : fopen(path, "rb");
    free(path);
    if (file == NULL)
        return 0;
    char line[512];
    int32_t version = 0;
    while (version == 0 && fgets(line, sizeof line, file) != NULL) {
        if (strncmp(line, "JAVA_VERSION=", 13) == 0) {
            const char *at = line + 13 + (line[13] == '"');
            version = (int32_t)strtol(strncmp(at, "1.", 2) == 0 ? at + 2 : at, NULL, 10);
        }
    }
    fclose(file);
    return version;
}

/* Looks for a Java in `folder`, and keeps it when it is new enough and better than the one found. False when there is none. */
static bool flet_java_look(FletJavaSearch *search, const char *folder) {
    bool found = false;
    for (int k = 0; flet_java_inside[k] != NULL; k++) {
        char *home = flet_java_joined("%s%s", folder, flet_java_inside[k]);
        for (int n = 0; home != NULL && flet_java_libraries[n] != NULL; n++) {
            char *library = flet_java_joined("%s/%s", home, flet_java_libraries[n]);
            if (library == NULL || !flet_java_exists(library)) {
                free(library);
                continue;
            }
            found = true;
            int32_t version = flet_java_version(home);
            if (version != 0 && version < flet_java_program.needs) {
                char number[16];
                snprintf(number, sizeof number, "%d", (int)version);
                flet_java_say(&search->seen, "\n  %s is Java %s, too old", home, number);
                free(library);
            } else if (search->home == NULL || version > search->version) {
                free(search->home);
                free(search->library);
                search->home = home;
                search->library = library;
                search->version = version;
                return true;
            } else {
                free(library);
            }
            break;
        }
        free(home);
    }
    return found;
}

/* Every folder that `pattern` stands for, whose last name may end with `*`. */
static void flet_java_look_all(FletJavaSearch *search, const char *pattern) {
    const char *user = getenv("HOME");
#ifdef _WIN32
    if (user == NULL)
        user = getenv("USERPROFILE");
#endif
    if (pattern[0] == '~' && user == NULL)
        return;
    char *whole = pattern[0] == '~' ? flet_java_joined("%s%s", user, pattern + 1) : flet_java_joined("%s%s", pattern, "");
    char *name = whole == NULL ? NULL : strrchr(whole, '/');
    if (name == NULL)
        return;
    *name++ = '\0';
    name[strlen(name) - 1] = '\0';
#ifdef _WIN32
    char *asked = flet_java_joined("%s/%s*", whole, name);
    WIN32_FIND_DATAA entry;
    HANDLE listing = asked == NULL ? INVALID_HANDLE_VALUE : FindFirstFileA(asked, &entry);
    free(asked);
    while (listing != INVALID_HANDLE_VALUE) {
        char *folder = entry.cFileName[0] == '.' ? NULL : flet_java_joined("%s/%s", whole, entry.cFileName);
        if (folder != NULL)
            flet_java_look(search, folder);
        free(folder);
        if (!FindNextFileA(listing, &entry)) {
            FindClose(listing);
            break;
        }
    }
#else
    DIR *listing = opendir(whole);
    for (struct dirent *entry = listing == NULL ? NULL : readdir(listing); entry != NULL; entry = readdir(listing)) {
        if (entry->d_name[0] == '.' || strncmp(entry->d_name, name, strlen(name)) != 0)
            continue;
        char *folder = flet_java_joined("%s/%s", whole, entry->d_name);
        if (folder != NULL)
            flet_java_look(search, folder);
        free(folder);
    }
    if (listing != NULL)
        closedir(listing);
#endif
    free(whole);
}

/* The home of the first `java` of PATH. On a Mac, the one of /usr/bin only asks to install Java. */
static void flet_java_look_path(FletJavaSearch *search) {
    const char *paths = getenv("PATH");
    while (paths != NULL && *paths != '\0' && search->home == NULL) {
        const char *end = strchr(paths, FLET_JAVA_PATHS);
        size_t length = end == NULL ? strlen(paths) : (size_t)(end - paths);
        char *folder = (char *)malloc(length + 1);
        if (folder == NULL)
            return;
        memcpy(folder, paths, length);
        folder[length] = '\0';
        paths = end == NULL ? NULL : end + 1;
        char *program = flet_java_joined("%s/%s", folder, FLET_JAVA_PROGRAM);
        bool usable = length > 0 && program != NULL && flet_java_exists(program);
#ifdef __APPLE__
        usable = usable && strcmp(folder, "/usr/bin") != 0;
#endif
#ifndef _WIN32
        /* A link leads to the JDK. */
        char *real = usable ? realpath(program, NULL) : NULL;
        if (real != NULL) {
            free(program);
            program = real;
        }
#endif
        for (int up = 0; usable && up < 2; up++) {
            char *slash = strrchr(program, '/');
            char *back = strrchr(program, '\\');
            slash = back > slash ? back : slash;
            if (slash == NULL)
                usable = false;
            else
                *slash = '\0';
        }
        if (usable)
            flet_java_look(search, program);
        free(program);
        free(folder);
    }
}

/* ── The machine ── */

enum { FLET_JAVA_HOST_ENTER, FLET_JAVA_HOST_FIND, FLET_JAVA_HOST_FAILURE, FLET_JAVA_HOST_PARKED, FLET_JAVA_HOST_ERROR, FLET_JAVA_HOST_BOX,
    FLET_JAVA_HOST_REAL, FLET_JAVA_HOST_WHOLE, FLET_JAVA_HOST_DECIMAL, FLET_JAVA_HOST_KIND, FLET_JAVA_HOST_PRESENT, FLET_JAVA_HOST_OPTIONAL,
    FLET_JAVA_HOST_ITEMS, FLET_JAVA_HOST_PAIRS, FLET_JAVA_HOST_LIST, FLET_JAVA_HOST_SET, FLET_JAVA_HOST_MAP, FLET_JAVA_HOST_CHANGED,
    FLET_JAVA_HOST_COPY, FLET_JAVA_HOST_FUNCTION, FLET_JAVA_HOST_WHOLES, FLET_JAVA_HOST_DECIMALS, FLET_JAVA_HOST_BOXES, FLET_JAVA_HOST_REALS,
    FLET_JAVA_HOST_NAME, FLET_JAVA_HOST_COUNT };

/* The methods of dev.froglet.host.Host. */
static const char *const flet_java_host_methods[FLET_JAVA_HOST_COUNT][2] = {
    [FLET_JAVA_HOST_ENTER] = { "enter", "()V" },
    [FLET_JAVA_HOST_FIND] = { "find", "(Ljava/lang/String;)Ljava/lang/Class;" },
    [FLET_JAVA_HOST_FAILURE] = { "failure", "(Ljava/lang/Throwable;)[Ljava/lang/String;" },
    [FLET_JAVA_HOST_PARKED] = { "parked", "(Ljava/lang/Throwable;)J" },
    [FLET_JAVA_HOST_ERROR] = { "error", "(Ljava/lang/String;Ljava/lang/String;J)Ljava/lang/Throwable;" },
    [FLET_JAVA_HOST_BOX] = { "box", "(CJ)Ljava/lang/Object;" },
    [FLET_JAVA_HOST_REAL] = { "real", "(CD)Ljava/lang/Object;" },
    [FLET_JAVA_HOST_WHOLE] = { "whole", "(Ljava/lang/Object;)J" },
    [FLET_JAVA_HOST_DECIMAL] = { "decimal", "(Ljava/lang/Object;)D" },
    [FLET_JAVA_HOST_KIND] = { "kind", "(Ljava/lang/Object;)C" },
    [FLET_JAVA_HOST_PRESENT] = { "present", "(Ljava/lang/Object;)Ljava/lang/Object;" },
    [FLET_JAVA_HOST_OPTIONAL] = { "optional", "(CLjava/lang/Object;)Ljava/lang/Object;" },
    [FLET_JAVA_HOST_ITEMS] = { "items", "(Ljava/lang/Object;)[Ljava/lang/Object;" },
    [FLET_JAVA_HOST_PAIRS] = { "pairs", "(Ljava/util/Map;)[Ljava/lang/Object;" },
    [FLET_JAVA_HOST_LIST] = { "list", "(C[Ljava/lang/Object;)Ljava/lang/Object;" },
    [FLET_JAVA_HOST_SET] = { "set", "(C[Ljava/lang/Object;)Ljava/lang/Object;" },
    [FLET_JAVA_HOST_MAP] = { "map", "(C[Ljava/lang/Object;)Ljava/lang/Object;" },
    [FLET_JAVA_HOST_CHANGED] = { "changed", "(Ljava/lang/Object;[Ljava/lang/Object;)[Ljava/lang/Object;" },
    [FLET_JAVA_HOST_COPY] = { "copy", "([Ljava/lang/Object;)[Ljava/lang/Object;" },
    [FLET_JAVA_HOST_FUNCTION] = { "function", "(Ljava/lang/Class;JJ)Ljava/lang/Object;" },
    [FLET_JAVA_HOST_WHOLES] = { "wholes", "([Ljava/lang/Object;)[J" },
    [FLET_JAVA_HOST_DECIMALS] = { "decimals", "([Ljava/lang/Object;)[D" },
    [FLET_JAVA_HOST_BOXES] = { "boxes", "(C[J)[Ljava/lang/Object;" },
    [FLET_JAVA_HOST_REALS] = { "reals", "(C[D)[Ljava/lang/Object;" },
    [FLET_JAVA_HOST_NAME] = { "name", "(Ljava/lang/Object;)Ljava/lang/String;" }
};

static struct {
    FletJavaMachine machine;
    char *trouble;              /* why there is none: the message of every call */
    void *host, *object;        /* dev.froglet.host.Host, java.lang.Object */
    void *methods[FLET_JAVA_HOST_COUNT];
} flet_java;
static int flet_java_state = 0; /* 0 not started, 1 ready, 2 cannot start */
static _Thread_local FletJavaEnv flet_java_env = NULL;

static void *flet_java_called(FletJavaEnv env, void *host, int64_t kept, int64_t shape, void *given);
static void flet_java_let_go(FletJavaEnv env, void *host, int64_t kept);

static void *flet_java_new_text(FletJavaEnv env, const char *text, size_t length);
static char *flet_java_read_text(FletJavaEnv env, void *text, size_t *length);

/* What was thrown while the machine started. */
static char *flet_java_first_failure(FletJavaEnv env, const char *what) {
    void *thrown = JNI(ExceptionOccurred);
    char *said = NULL;
    if (thrown != NULL) {
        JNI(ExceptionClear);
        void *object = JNI(FindClass, "java/lang/Object");
        void *id = object == NULL ? NULL : JNI(GetMethodID, object, "toString", "()Ljava/lang/String;");
        void *text = id == NULL ? NULL : JNI(CallObjectMethodA, thrown, id, NULL);
        said = text == NULL ? NULL : flet_java_read_text(env, text, NULL);
        JNI(ExceptionClear);
    }
    char *made = flet_java_joined("Java starts and %s: %s", what, said == NULL ? "it does not say why" : said);
    free(said);
    return made;
}

/* The loader of the program's classes: its own classes are defined one by one, then it finds the others. */
static void *flet_java_open_loader(FletJavaEnv env) {
    void *type = JNI(FindClass, "java/lang/ClassLoader");
    void *id = type == NULL ? NULL : JNI(GetStaticMethodID, type, "getSystemClassLoader", "()Ljava/lang/ClassLoader;");
    void *system = id == NULL ? NULL : JNI(CallStaticObjectMethodA, type, id, NULL);
    void *up = system == NULL ? NULL : JNI(GetMethodID, type, "getParent", "()Ljava/lang/ClassLoader;");
    void *parent = up == NULL ? NULL : JNI(CallObjectMethodA, system, up, NULL);
    void *loader = NULL;
    for (const char *at = flet_java_program.loader; up != NULL && at + 4 <= flet_java_program.loader_end;) {
        const uint8_t *size = (const uint8_t *)at;
        int32_t length = (int32_t)((uint32_t)size[0] << 24 | (uint32_t)size[1] << 16 | (uint32_t)size[2] << 8 | size[3]);
        void *defined = JNI(DefineClass, NULL, system, (const int8_t *)at + 4, length);
        if (defined == NULL)
            return NULL;
        loader = loader == NULL ? defined : loader;
        at += 4 + length;
    }
    int32_t count = 0;
    while (flet_java_program.jars[count] != NULL)
        count += 2;
    void *object = JNI(FindClass, "java/lang/Object");
    void *jars = loader == NULL || object == NULL ? NULL : JNI(NewObjectArray, count / 2, object, NULL);
    for (int32_t k = 0; jars != NULL && k < count; k += 2) {
        void *buffer = JNI(NewDirectByteBuffer, flet_java_program.jars[k], flet_java_program.jars[k + 1] - flet_java_program.jars[k]);
        if (buffer == NULL)
            return NULL;
        JNI(SetObjectArrayElement, jars, k / 2, buffer);
    }
    void *make = jars == NULL ? NULL : JNI(GetMethodID, loader, "<init>", "(Ljava/lang/ClassLoader;[Ljava/lang/Object;)V");
    FletJavaValue given[2] = { { .l = parent }, { .l = jars } };
    return make == NULL ? NULL : JNI(NewObjectA, loader, make, given);
}

static bool flet_java_open_host(FletJavaEnv env) {
    void *loader = flet_java_open_loader(env);
    void *type = loader == NULL ? NULL : JNI(FindClass, "java/lang/ClassLoader");
    void *load = type == NULL ? NULL : JNI(GetMethodID, type, "loadClass", "(Ljava/lang/String;)Ljava/lang/Class;");
    FletJavaValue name = { .l = load == NULL ? NULL : flet_java_new_text(env, "dev.froglet.host.Host", 21) };
    void *host = name.l == NULL ? NULL : JNI(CallObjectMethodA, loader, load, &name);
    if (host == NULL || JNI(ExceptionCheck))
        return false;
    FletJavaNative natives[2] = {
        { (char *)"call", (char *)"(JJ[Ljava/lang/Object;)Ljava/lang/Object;", (void *)flet_java_called },
        { (char *)"letGo", (char *)"(J)V", (void *)flet_java_let_go }
    };
    if (JNI(RegisterNatives, host, natives, 2) != 0)
        return false;
    for (int k = 0; k < FLET_JAVA_HOST_COUNT; k++) {
        flet_java.methods[k] = JNI(GetStaticMethodID, host, flet_java_host_methods[k][0], flet_java_host_methods[k][1]);
        if (flet_java.methods[k] == NULL)
            return false;
    }
    void *object = JNI(FindClass, "java/lang/Object");
    flet_java.host = JNI(NewGlobalRef, host);
    flet_java.object = object == NULL ? NULL : JNI(NewGlobalRef, object);
    return flet_java.host != NULL && flet_java.object != NULL;
}

typedef struct FletJavaOption {
    char *text;
    void *extra;
} FletJavaOption;

typedef struct FletJavaOptions {
    int32_t version, count;
    FletJavaOption *options;
    uint8_t ignores_unknown;
} FletJavaOptions;

/* Finds Java and starts its machine, on a thread that ends then: Java's own launcher does not start it on the first thread of
 * a process either, whose stack the system lays out in its own way. */
static void *flet_java_start(void *nothing) {
    (void)nothing;
    FletJavaSearch search = { NULL, NULL, 0, { NULL, 0, 0 } };
    const char *asked = getenv("JAVA_HOME");
    char needed[16];
    snprintf(needed, sizeof needed, "%d", (int)flet_java_program.needs);
    if (asked != NULL && *asked != '\0') {
        /* Another Java than the one that is asked for would hide the mistake. */
        if (!flet_java_look(&search, asked))
            flet_java.trouble = flet_java_joined("this program calls Java, and JAVA_HOME is %s, which holds none: correct it, or unset it.%s", asked, "");
        else if (search.home == NULL)
            flet_java.trouble = flet_java_joined("this program calls Java %s or later, and JAVA_HOME is an older one:%s. `--java-release` builds a program that "
                "runs on it.", needed, search.seen.text);
        if (flet_java.trouble != NULL)
            return NULL;
    }
    if (search.home == NULL && flet_java_program.home != NULL)
        flet_java_look(&search, flet_java_program.home);
    if (search.home == NULL)
        flet_java_look_path(&search);
    for (int k = 0; search.home == NULL && flet_java_places[k] != NULL; k++)
        flet_java_look_all(&search, flet_java_places[k]);
    if (search.home == NULL) {
        FletJavaText why = { NULL, 0, 0 };
        flet_java_say(&why, "this program calls Java, and finds no Java %s or later on this machine. It looked at", needed, NULL);
        flet_java_say(&why, " JAVA_HOME (not set), the `java` of PATH, and", NULL, NULL);
        for (int k = 0; flet_java_places[k] != NULL; k++)
            flet_java_say(&why, k == 0 ? " %s" : ", %s", flet_java_places[k], NULL);
        flet_java_say(&why, ". Install a Java, or set JAVA_HOME to where it is.%s", search.seen.text == NULL ? "" : search.seen.text, NULL);
        flet_java.trouble = why.text;
        return NULL;
    }
    int32_t (*create)(FletJavaMachine *, void **, void *) = NULL;
#ifdef _WIN32
    /* jvm.dll needs the libraries of bin. */
    char *bin = flet_java_joined("%s%s", search.home, strstr(search.library, "/jre/") != NULL ? "/jre/bin" : "/bin");
    SetDllDirectoryA(bin);
    HMODULE library = LoadLibraryA(search.library);
    SetDllDirectoryA(NULL);
    free(bin);
    if (library != NULL)
        create = (int32_t (*)(FletJavaMachine *, void **, void *))(void *)GetProcAddress(library, "JNI_CreateJavaVM");
    const char *reason = "Windows does not load it";
#else
    void *library = dlopen(search.library, RTLD_NOW | RTLD_GLOBAL);
    if (library != NULL)
        create = (int32_t (*)(FletJavaMachine *, void **, void *))dlsym(library, "JNI_CreateJavaVM");
    const char *reason = dlerror();
#endif
    if (create == NULL) {
        flet_java.trouble = flet_java_joined("this program calls Java, and cannot load %s: %s.", search.library, reason == NULL ? "it is no libjvm" : reason);
        return NULL;
    }
    /* Where Java looks for classes by itself: nowhere, rather than the folder the program is run in. */
    char *nowhere = flet_java_joined("-Djava.class.path=%s%s", search.home, "/none");
    FletJavaOption options[] = {
        { nowhere, NULL }, { (char *)"-Xrs", NULL }, { (char *)"-Dfile.encoding=UTF-8", NULL },
        { (char *)(search.version >= 19 ? "-Dstdout.encoding=UTF-8" : "-Dsun.stdout.encoding=UTF-8"), NULL },
        { (char *)(search.version >= 19 ? "-Dstderr.encoding=UTF-8" : "-Dsun.stderr.encoding=UTF-8"), NULL },
#ifdef __APPLE__
        /* Windows of Java need the first thread of the process, which runs the program. */
        { (char *)"-Djava.awt.headless=true", NULL },
#endif
        { (char *)"--enable-native-access=ALL-UNNAMED", NULL }
    };
    int32_t count = (int32_t)(sizeof options / sizeof options[0]) - (search.version >= 22 ? 0 : 1);
    FletJavaOptions given = { 0x00010008, count, options, 1 };
    FletJavaEnv env = NULL;
    FletJavaMachine machine = NULL;
    int32_t answer = create(&machine, (void **)&env, &given);
    if (answer != 0) {
        char number[16];
        snprintf(number, sizeof number, "%d", (int)answer);
        flet_java.trouble = flet_java_joined("the Java in %s does not start (JNI_CreateJavaVM gives %s).", search.home, number);
    } else if (!flet_java_open_host(env)) {
        flet_java.trouble = flet_java_first_failure(env, "does not read the program's classes");
    } else {
        flet_java.machine = machine;
    }
    if (answer == 0)
        ((int32_t (*)(FletJavaMachine))(*machine)[5])(machine); /* DetachCurrentThread */
    free(nowhere);
    free(search.home);
    free(search.library);
    free(search.seen.text);
    return NULL;
}

#ifdef _WIN32
static SRWLOCK flet_java_lock = SRWLOCK_INIT;
static DWORD WINAPI flet_java_start_thread(LPVOID nothing) {
    flet_java_start(nothing);
    return 0;
}
static void flet_java_prepare(void) {
    AcquireSRWLockExclusive(&flet_java_lock);
    if (flet_java_state == 0) {
        HANDLE thread = CreateThread(NULL, 16 << 20, flet_java_start_thread, NULL, STACK_SIZE_PARAM_IS_A_RESERVATION, NULL);
        if (thread != NULL) {
            WaitForSingleObject(thread, INFINITE);
            CloseHandle(thread);
        }
        __atomic_store_n(&flet_java_state, flet_java.machine != NULL ? 1 : 2, __ATOMIC_RELEASE);
    }
    ReleaseSRWLockExclusive(&flet_java_lock);
}
static void flet_java_leave_later(void) {
}
#else
static pthread_mutex_t flet_java_lock = PTHREAD_MUTEX_INITIALIZER;
static pthread_key_t flet_java_key;
static void flet_java_leave(void *machine) {
    FletJavaMachine of = (FletJavaMachine)machine;
    flet_java_env = NULL;
    ((int32_t (*)(FletJavaMachine))(*of)[5])(of);
}
static void flet_java_prepare(void) {
    pthread_mutex_lock(&flet_java_lock);
    if (flet_java_state == 0) {
        pthread_t thread;
        pthread_attr_t large;
        pthread_attr_init(&large);
        pthread_attr_setstacksize(&large, (size_t)16 << 20);
        pthread_key_create(&flet_java_key, flet_java_leave);
        if (pthread_create(&thread, &large, flet_java_start, NULL) == 0)
            pthread_join(thread, NULL);
        pthread_attr_destroy(&large);
        __atomic_store_n(&flet_java_state, flet_java.machine != NULL ? 1 : 2, __ATOMIC_RELEASE);
    }
    pthread_mutex_unlock(&flet_java_lock);
}
/* A worker of the program that ends tells Java so. */
static void flet_java_leave_later(void) {
    pthread_setspecific(flet_java_key, (void *)flet_java.machine);
}
#endif

/* Java, for the thread that runs: started by the first call of the program, attached by the first one of the thread. */
static FletJavaEnv flet_java_attach(void) {
    FletJavaEnv env = flet_java_env;
    if (env != NULL)
        return env;
    if (__atomic_load_n(&flet_java_state, __ATOMIC_ACQUIRE) == 0)
        flet_java_prepare();
    if (flet_java_state != 1)
        return NULL;
    /* AttachCurrentThreadAsDaemon: a program that ends does not wait for it. */
    if (((int32_t (*)(FletJavaMachine, void **, void *))(*flet_java.machine)[7])(flet_java.machine, (void **)&env, NULL) != 0)
        return NULL;
    flet_java_env = env;
    flet_java_leave_later();
    JNI(CallStaticVoidMethodA, flet_java.host, flet_java.methods[FLET_JAVA_HOST_ENTER], NULL);
    JNI(ExceptionClear);
    return env;
}

static FletJavaEnv flet_java_enter(FletCall *call) {
    FletJavaEnv env = flet_failed(call) ? NULL : flet_java_attach();
    if (env == NULL)
        flet_fail(call, "FLET3110", flet_java.trouble == NULL ? "this program calls Java, whose machine does not take this thread." : flet_java.trouble);
    return env;
}

/* ── Errors ── */

static void flet_java_fail(FletCall *call, const char *code, const char *format, const char *a, const char *b) {
    FletJavaText why = { NULL, 0, 0 };
    flet_java_say(&why, "'%s' ", call->name, NULL);
    flet_java_say(&why, format, a, b);
    flet_fail(call, code, why.text == NULL ? "" : why.text);
    free(why.text);
}

/* The Error of the program that Java was going through, when its code let it pass: the last one alone is kept, so that one
 * that Java catches costs nothing. */
static _Thread_local FletValue flet_java_parked;
static _Thread_local int64_t flet_java_parked_number = 0;

/* Makes what Java threw the Error of the call; false when it threw nothing. */
static bool flet_java_thrown(FletCall *call, FletJavaEnv env) {
    if (!JNI(ExceptionCheck))
        return false;
    FletJavaValue thrown = { .l = JNI(ExceptionOccurred) };
    JNI(ExceptionClear);
    int64_t parked = JNI(CallStaticLongMethodA, flet_java.host, flet_java.methods[FLET_JAVA_HOST_PARKED], &thrown);
    if (parked != 0 && parked == flet_java_parked_number && !flet_is_null(&flet_java_parked)) {
        FletValue error = flet_java_parked;
        flet_give_null(&flet_java_parked);
        flet_throw(call, &error);
    } else {
        void *said = JNI(CallStaticObjectMethodA, flet_java.host, flet_java.methods[FLET_JAVA_HOST_FAILURE], &thrown);
        void *first = said == NULL ? NULL : JNI(GetObjectArrayElement, said, 0);
        void *second = said == NULL ? NULL : JNI(GetObjectArrayElement, said, 1);
        void *third = said == NULL ? NULL : JNI(GetObjectArrayElement, said, 2);
        char *code = first == NULL ? NULL : flet_java_read_text(env, first, NULL);
        char *message = second == NULL ? NULL : flet_java_read_text(env, second, NULL);
        char *where = third == NULL ? NULL : flet_java_read_text(env, third, NULL);
        flet_fail(call, code == NULL ? "Throwable" : code, message == NULL ? "" : message);
        if (where != NULL)
            flet_say_where(call, where);
        free(code);
        free(message);
        free(where);
        JNI(DeleteLocalRef, first);
        JNI(DeleteLocalRef, second);
        JNI(DeleteLocalRef, third);
        JNI(DeleteLocalRef, said);
    }
    JNI(ExceptionClear);
    JNI(DeleteLocalRef, thrown.l);
    return true;
}

/* ── Texts ──
 * Java's own functions for them read and write a UTF-8 of its own, which breaks every character beyond U+FFFF: these go through
 * UTF-16. A half of a character alone is U+FFFD. */

static size_t flet_java_to_utf16(const char *text, size_t length, uint16_t *out) {
    size_t made = 0;
    const uint8_t *at = (const uint8_t *)text, *end = at + length;
    while (at < end) {
        uint32_t c = *at++;
        int more = c < 0x80 ? 0 : c < 0xE0 ? 1 : c < 0xF0 ? 2 : 3;
        if (more > 0) {
            c &= 0x3F >> more;
            while (more > 0 && at < end && (*at & 0xC0) == 0x80) {
                c = c << 6 | (*at++ & 0x3F);
                more--;
            }
            c = more > 0 ? 0xFFFD : c;
        }
        if (c >= 0x10000) {
            out[made++] = (uint16_t)(0xD800 + ((c - 0x10000) >> 10));
            out[made++] = (uint16_t)(0xDC00 + ((c - 0x10000) & 0x3FF));
        } else {
            out[made++] = (uint16_t)c;
        }
    }
    return made;
}

static void *flet_java_new_text(FletJavaEnv env, const char *text, size_t length) {
    uint16_t few[256], *units = length <= 256 ? few : length > INT32_MAX ? NULL : (uint16_t *)malloc(length * sizeof *units);
    void *made = NULL;
    if (units != NULL)
        made = JNI(NewString, units, (int32_t)flet_java_to_utf16(text, length, units));
    if (units != few)
        free(units);
    return made;
}

static size_t flet_java_to_utf8(const uint16_t *units, size_t length, char *out) {
    uint8_t *to = (uint8_t *)out;
    for (size_t k = 0; k < length; k++) {
        uint32_t c = units[k];
        if (c >= 0xD800 && c < 0xDC00 && k + 1 < length && units[k + 1] >= 0xDC00 && units[k + 1] < 0xE000)
            c = 0x10000 + ((c - 0xD800) << 10) + (units[++k] - 0xDC00u);
        else if (c >= 0xD800 && c < 0xE000)
            c = 0xFFFD;
        if (c < 0x80) {
            *to++ = (uint8_t)c;
        } else if (c < 0x800) {
            *to++ = (uint8_t)(0xC0 | c >> 6);
            *to++ = (uint8_t)(0x80 | (c & 0x3F));
        } else if (c < 0x10000) {
            *to++ = (uint8_t)(0xE0 | c >> 12);
            *to++ = (uint8_t)(0x80 | (c >> 6 & 0x3F));
            *to++ = (uint8_t)(0x80 | (c & 0x3F));
        } else {
            *to++ = (uint8_t)(0xF0 | c >> 18);
            *to++ = (uint8_t)(0x80 | (c >> 12 & 0x3F));
            *to++ = (uint8_t)(0x80 | (c >> 6 & 0x3F));
            *to++ = (uint8_t)(0x80 | (c & 0x3F));
        }
    }
    return (size_t)(to - (uint8_t *)out);
}

/* The text in UTF-8, ended by a zero, to free; NULL when there is no memory for it. */
static char *flet_java_read_text(FletJavaEnv env, void *text, size_t *length) {
    size_t count = (size_t)JNI(GetStringLength, text);
    char *made = (char *)malloc(count * 3 + count * sizeof(uint16_t) + 2);
    if (made == NULL)
        return NULL;
    /* The units are read behind the place of the bytes, which never catch up with them. */
    uint16_t *units = (uint16_t *)(void *)(made + count * 3 + (count & 1));
    JNI(GetStringRegion, text, 0, (int32_t)count, units);
    size_t size = flet_java_to_utf8(units, count, made);
    made[size] = '\0';
    if (length != NULL)
        *length = size;
    return made;
}

/* ── Letters ── */

static int32_t flet_java_row(const char **code) {
    int32_t row = 0;
    while (**code != ';')
        row = row * 10 + *(*code)++ - '0';
    (*code)++;
    return row;
}

/* Past the letters of one type. */
static void flet_java_skip(const char **code) {
    char c = *(*code)++;
    switch (c) {
    case '?': case '!': case '*': case 'O': flet_java_skip(code); break;
    case 'a': case 'o': (*code)++; break;
    case 'L': case 'U': (*code)++; flet_java_skip(code); break;
    case 'M': (*code)++; flet_java_skip(code); flet_java_skip(code); break;
    case '[': flet_java_row(code); flet_java_skip(code); break;
    case 'R': case 'E': case 'H': case 'G': case 'N': flet_java_row(code); break;
    default: break;
    }
}

/* The letter by which the runtime lends a list of numbers as a C array (flet_lend_numbers), and the width of one. */
static char flet_java_width(char primitive, size_t *width) {
    switch (primitive) {
    case 'Z': *width = 1; return 'b';
    case 'B': *width = 1; return 'h';
    case 'S': *width = 2; return 's';
    case 'I': *width = 4; return 'i';
    case 'J': *width = 8; return 'l';
    case 'F': *width = 4; return 'f';
    default: *width = 8; return 'd';
    }
}

static void *flet_java_new_array(FletJavaEnv env, char primitive, int32_t count) {
    switch (primitive) {
    case 'Z': return JNI(NewBooleanArray, count);
    case 'B': return JNI(NewByteArray, count);
    case 'S': return JNI(NewShortArray, count);
    case 'I': return JNI(NewIntArray, count);
    case 'J': return JNI(NewLongArray, count);
    case 'F': return JNI(NewFloatArray, count);
    default: return JNI(NewDoubleArray, count);
    }
}

static void flet_java_put_array(FletJavaEnv env, char primitive, void *array, int32_t count, const void *from) {
    switch (primitive) {
    case 'Z': JNI(SetBooleanArrayRegion, array, 0, count, from); break;
    case 'B': JNI(SetByteArrayRegion, array, 0, count, from); break;
    case 'S': JNI(SetShortArrayRegion, array, 0, count, from); break;
    case 'I': JNI(SetIntArrayRegion, array, 0, count, from); break;
    case 'J': JNI(SetLongArrayRegion, array, 0, count, from); break;
    case 'F': JNI(SetFloatArrayRegion, array, 0, count, from); break;
    default: JNI(SetDoubleArrayRegion, array, 0, count, from); break;
    }
}

static void flet_java_get_array(FletJavaEnv env, char primitive, void *array, int32_t count, void *to) {
    switch (primitive) {
    case 'Z': JNI(GetBooleanArrayRegion, array, 0, count, to); break;
    case 'B': JNI(GetByteArrayRegion, array, 0, count, to); break;
    case 'S': JNI(GetShortArrayRegion, array, 0, count, to); break;
    case 'I': JNI(GetIntArrayRegion, array, 0, count, to); break;
    case 'J': JNI(GetLongArrayRegion, array, 0, count, to); break;
    case 'F': JNI(GetFloatArrayRegion, array, 0, count, to); break;
    default: JNI(GetDoubleArrayRegion, array, 0, count, to); break;
    }
}

/* ── Classes ── */

static void flet_java_release(void *held);
/* An object that an Any holds, whose class the program does not know: Java answers for it. */
static void flet_java_open_text(FletCall *call, void *held, FletValue *to);
static bool flet_java_open_equals(FletCall *call, void *held, void *other);
static int64_t flet_java_open_hash(FletCall *call, void *held);
static const FletOpen flet_java_open = { "Java", flet_java_release, flet_java_open_text, flet_java_open_equals, flet_java_open_hash };

/* The class of a row, looked for once. */
static void *flet_java_class(FletCall *call, FletJavaEnv env, FletJavaType *type) {
    void *found = __atomic_load_n(&type->found, __ATOMIC_ACQUIRE);
    if (found != NULL || flet_failed(call))
        return found;
    FletJavaValue name = { .l = flet_java_new_text(env, type->name, strlen(type->name)) };
    void *local = name.l == NULL ? NULL : JNI(CallStaticObjectMethodA, flet_java.host, flet_java.methods[FLET_JAVA_HOST_FIND], &name);
    if (flet_java_thrown(call, env) || local == NULL)
        return NULL;
    found = JNI(NewGlobalRef, local);
    JNI(DeleteLocalRef, local);
    JNI(DeleteLocalRef, name.l);
    __atomic_store_n(&type->found, found, __ATOMIC_RELEASE);
    return found;
}

static void *flet_java_method(FletCall *call, FletJavaEnv env, void **known, void *type, bool is_static, const char *name, const char *descriptor) {
    void *id = __atomic_load_n(known, __ATOMIC_ACQUIRE);
    if (id != NULL || type == NULL)
        return id;
    id = is_static ? JNI(GetStaticMethodID, type, name, descriptor) : JNI(GetMethodID, type, name, descriptor);
    if (flet_java_thrown(call, env))
        return NULL;
    __atomic_store_n(known, id, __ATOMIC_RELEASE);
    return id;
}

/* The object that an instance of the program holds, for the row `type`: a global reference, or NULL. */
static void *flet_java_held(FletCall *call, const FletJavaType *type, const FletValue *value) {
    if (type->kind == 'H')
        return flet_to_held(call, value, *type->number);
    /* An instance of any class that has the interface, the program's own ones too. */
    void *held = flet_open_address(call, value, &flet_java_open);
    if (held == NULL)
        flet_java_fail(call, "FLET3107", "expects an object that Java made, and was given a '%s' that holds none: it was disposed, or its class is the program's own.",
            flet_type_name(call, value), NULL);
    return held;
}

/* A constant of an enum: a global reference, read once. */
static void *flet_java_constant(FletCall *call, FletJavaEnv env, FletJavaType *type, int32_t variant) {
    FletJavaPart *part = &type->parts[variant];
    void *known = __atomic_load_n(&part->found, __ATOMIC_ACQUIRE);
    if (known != NULL)
        return known;
    void *of = flet_java_class(call, env, type);
    char *descriptor = flet_java_joined("L%s;", type->name, NULL);
    void *field = of == NULL || descriptor == NULL ? NULL : JNI(GetStaticFieldID, of, part->name, descriptor);
    free(descriptor);
    void *local = field == NULL ? NULL : JNI(GetStaticObjectField, of, field);
    if (flet_java_thrown(call, env) || local == NULL)
        return NULL;
    known = JNI(NewGlobalRef, local);
    JNI(DeleteLocalRef, local);
    __atomic_store_n(&part->found, known, __ATOMIC_RELEASE);
    return known;
}

/* Lets go of an object the program held: the last use of its instance is gone, or dispose() asked. */
static void flet_java_release(void *held) {
    FletJavaEnv env = flet_java_attach();
    if (env != NULL)
        JNI(DeleteGlobalRef, held);
}

static void *flet_java_host_object(FletCall *call, FletJavaEnv env, int method, const FletJavaValue *given) {
    void *made = JNI(CallStaticObjectMethodA, flet_java.host, flet_java.methods[method], given);
    return flet_java_thrown(call, env) ? NULL : made;
}

/* ── From the program to Java ── */

static void *flet_java_take(FletCall *call, FletJavaEnv env, const FletJavaUnit *unit, const char **code, const FletValue *value);

static void *flet_java_take_text(FletCall *call, FletJavaEnv env, const FletValue *value) {
    size_t length = 0;
    const char *text = flet_to_bytes(call, value, &length);
    void *made = text == NULL ? NULL : flet_java_new_text(env, text, length);
    flet_java_thrown(call, env);
    return made;
}

/* A text of one character, as a char. */
static uint16_t flet_java_take_char(FletCall *call, const FletValue *value) {
    size_t length = 0;
    const char *text = flet_to_bytes(call, value, &length);
    uint16_t units[8];
    size_t count = text == NULL || length > 4 ? 0 : flet_java_to_utf16(text, length, units);
    if (count != 1)
        flet_java_fail(call, "FLET2005", count == 2 ? "takes a char, and was given a character that Java writes with two of them." :
            "takes a char, a text of one character.", NULL, NULL);
    return count == 1 ? units[0] : 0;
}

static void *flet_java_box(FletCall *call, FletJavaEnv env, char letter, const FletValue *value) {
    FletJavaValue given[2];
    given[0].c = (uint8_t)letter;
    if (letter == 'f' || letter == 'd') {
        given[1].d = letter == 'f' ? (double)flet_to_single(call, value) : flet_to_real(call, value);
        return flet_failed(call) ? NULL : flet_java_host_object(call, env, FLET_JAVA_HOST_REAL, given);
    }
    given[1].j = letter == 'z' ? flet_to_bool(call, value) : letter == 'c' ? flet_java_take_char(call, value) :
        flet_to_int(call, value, letter == 'b' ? 'a' : letter == 'j' ? 'l' : letter);
    return flet_failed(call) ? NULL : flet_java_host_object(call, env, FLET_JAVA_HOST_BOX, given);
}

static void *flet_java_take_numbers(FletCall *call, FletJavaEnv env, char primitive, const FletValue *value) {
    size_t count = 0, width;
    char letter = flet_java_width(primitive, &width);
    void *numbers = flet_lend_numbers(call, value, letter, -1, &count);
    if (flet_failed(call) || count > INT32_MAX)
        return NULL;
    void *made = flet_java_new_array(env, primitive, (int32_t)count);
    if (made != NULL && count > 0)
        flet_java_put_array(env, primitive, made, (int32_t)count, numbers);
    flet_java_thrown(call, env);
    return made;
}

/* The elements of a list, each read by the letters `code`, in an array of the class `of`. */
static void *flet_java_take_items(FletCall *call, FletJavaEnv env, const FletJavaUnit *unit, const char *code, const FletValue *list, void *of) {
    size_t count = flet_count(call, list);
    if (flet_failed(call) || count > INT32_MAX)
        return NULL;
    /* Many numbers cross at once. */
    if (count > 4 && strchr("ijd", *code) != NULL && of == flet_java.object) {
        FletJavaValue given[2];
        given[0].c = (uint8_t)*code;
        /* The width is checked here: Integer has its own. */
        size_t width;
        flet_java_width((char)(*code - 'a' + 'A'), &width);
        if (*code == 'i')
            flet_lend_numbers(call, list, 'i', -1, NULL);
        given[1].l = flet_failed(call) ? NULL : flet_java_take_numbers(call, env, *code == 'd' ? 'D' : 'J', list);
        return flet_failed(call) ? NULL : flet_java_host_object(call, env, *code == 'd' ? FLET_JAVA_HOST_REALS : FLET_JAVA_HOST_BOXES, given);
    }
    void *made = of == NULL ? NULL : JNI(NewObjectArray, (int32_t)count, of, NULL);
    for (size_t k = 0; made != NULL && k < count; k++) {
        FletValue item = flet_item(call, list, (int64_t)k);
        const char *at = code;
        void *one = flet_java_take(call, env, unit, &at, &item);
        if (flet_failed(call))
            return NULL;
        JNI(SetObjectArrayElement, made, (int32_t)k, one);
        JNI(DeleteLocalRef, one);
        if (flet_java_thrown(call, env))
            return NULL;
    }
    flet_java_thrown(call, env);
    return made;
}

static void *flet_java_take_map(FletCall *call, FletJavaEnv env, const FletJavaUnit *unit, char kind, const char *key, const char *held, const FletValue *map) {
    FletValue k, v;
    int64_t at = 0;
    int32_t count = 0;
    while (flet_next_entry(call, map, &at, &k, &v))
        count += 2;
    if (flet_failed(call))
        return NULL;
    FletJavaValue given[2];
    given[0].c = (uint8_t)kind;
    given[1].l = JNI(NewObjectArray, count, flet_java.object, NULL);
    int32_t place = 0;
    at = 0;
    while (given[1].l != NULL && place < count && flet_next_entry(call, map, &at, &k, &v)) {
        const char *codes[2] = { key, held };
        const FletValue *values[2] = { &k, &v };
        for (int side = 0; side < 2; side++) {
            void *one = flet_java_take(call, env, unit, &codes[side], values[side]);
            if (flet_failed(call))
                return NULL;
            JNI(SetObjectArrayElement, given[1].l, place++, one);
            JNI(DeleteLocalRef, one);
        }
    }
    return flet_java_thrown(call, env) ? NULL : flet_java_host_object(call, env, FLET_JAVA_HOST_MAP, given);
}

/* A primitive read into the slot of an argument. */
static void flet_java_take_primitive(FletCall *call, char letter, const FletValue *value, FletJavaValue *to) {
    switch (letter) {
    case 'Z': to->z = flet_to_bool(call, value); break;
    case 'B': to->b = (int8_t)flet_to_int(call, value, 'a'); break;
    case 'C': to->c = flet_java_take_char(call, value); break;
    case 'S': to->s = (int16_t)flet_to_int(call, value, 's'); break;
    case 'I': to->i = (int32_t)flet_to_int(call, value, 'i'); break;
    case 'J': to->j = flet_to_int(call, value, 'l'); break;
    case 'F': to->f = flet_to_single(call, value); break;
    default: to->d = flet_to_real(call, value); break;
    }
}

static bool flet_java_is_primitive(char letter) {
    return letter != '\0' && strchr("ZBCSIJFD", letter) != NULL;
}

static void *flet_java_take_record(FletCall *call, FletJavaEnv env, const FletJavaUnit *unit, FletJavaType *type, const FletValue *value) {
    if (!flet_is_record(call, value, *type->number))
        return NULL;
    void *of = flet_java_class(call, env, type);
    void *make = flet_java_method(call, env, &type->made, of, false, "<init>", type->descriptor);
    FletJavaValue *parts = make == NULL ? NULL : (FletJavaValue *)flet_room(call, (size_t)(type->count + 1) * sizeof *parts);
    for (int32_t k = 0; parts != NULL && k < type->count; k++) {
        FletValue part = flet_field(value, k);
        const char *code = type->parts[k].code;
        if (flet_java_is_primitive(*code))
            flet_java_take_primitive(call, *code, &part, &parts[k]);
        else
            parts[k].l = flet_java_take(call, env, unit, &code, &part);
    }
    if (parts == NULL || flet_failed(call))
        return NULL;
    void *made = JNI(NewObjectA, of, make, parts);
    for (int32_t k = 0; k < type->count; k++)
        if (!flet_java_is_primitive(*type->parts[k].code))
            JNI(DeleteLocalRef, parts[k].l);
    return flet_java_thrown(call, env) ? NULL : made;
}

static void *flet_java_take_any(FletCall *call, FletJavaEnv env, const FletValue *value) {
    static const FletJavaUnit none = { NULL, 0, NULL };
    const char *code;
    switch (flet_kind(value)) {
    case FLET_IS_NULL: return NULL;
    case FLET_IS_BOOL: return flet_java_box(call, env, 'z', value);
    case FLET_IS_INT: return flet_java_box(call, env, 'j', value);
    case FLET_IS_REAL: return flet_java_box(call, env, 'd', value);
    case FLET_IS_TEXT: return flet_java_take_text(call, env, value);
    case FLET_IS_LIST: code = "LaA"; return flet_java_take(call, env, &none, &code, value);
    case FLET_IS_SET: code = "UhA"; return flet_java_take(call, env, &none, &code, value);
    case FLET_IS_MAP: code = "MhAA"; return flet_java_take(call, env, &none, &code, value);
    case FLET_IS_RECORD: case FLET_IS_ENUM: {
        int32_t number = flet_number(call, value);
        bool is_record = flet_kind(value) == FLET_IS_RECORD;
        for (const FletJavaUnit *const *unit = flet_java_program.units; *unit != NULL; unit++) {
            for (int32_t k = 0; k < (*unit)->count; k++) {
                FletJavaType *type = &(*unit)->types[k];
                if (type->kind == (is_record ? 'R' : 'E') && *type->number == number) {
                    if (is_record)
                        return flet_java_take_record(call, env, *unit, type, value);
                    int32_t variant = flet_is_variant(call, value, number);
                    void *constant = variant < 0 ? NULL : flet_java_constant(call, env, type, variant);
                    return constant == NULL ? NULL : JNI(NewLocalRef, constant);
                }
            }
        }
        break;
    }
    case FLET_IS_OBJECT: {
        void *held = flet_open_address(call, value, &flet_java_open);
        if (held != NULL)
            return JNI(NewLocalRef, held);
        break;
    }
    default: break;
    }
    flet_java_fail(call, "FLET2005", "was given a '%s', which Java does not know: numbers, texts, Bool, lists, sets, maps and the types of its own modules cross.",
        flet_type_name(call, value), NULL);
    return NULL;
}

/* The object of Java that `value` is, a local reference; NULL for null, or when the call has failed. `code` is left anywhere in
 * the letters: flet_java_skip goes past them. */
static void *flet_java_take(FletCall *call, FletJavaEnv env, const FletJavaUnit *unit, const char **code, const FletValue *value) {
    if (flet_failed(call))
        return NULL;
    char c = *(*code)++;
    if (c == '?') {
        if (flet_is_null(value))
            return NULL;
        c = *(*code)++;
    } else if (c == '*') {
        FletValue empty;
        flet_give_list(call, &empty, NULL, 0);
        void *made = flet_java_take(call, env, unit, code, flet_is_null(value) ? &empty : value);
        flet_drop(&empty);
        return made;
    } else if (flet_is_null(value) && c != 'A' && c != 'O' && c != 'o') {
        flet_java_fail(call, "FLET2005", "was given null where Java's declaration allows none.", NULL, NULL);
        return NULL;
    }
    FletJavaValue given[3];
    switch (c) {
    case 'T': case 'Q': return flet_java_take_text(call, env, value);
    case 'X': {
        size_t length = 0;
        const char *text = flet_to_bytes(call, value, &length);
        uint16_t *units = text == NULL ? NULL : (uint16_t *)flet_room(call, (length + 1) * sizeof *units);
        int32_t count = units == NULL ? 0 : (int32_t)flet_java_to_utf16(text, length, units);
        void *made = units == NULL ? NULL : JNI(NewCharArray, count);
        if (made != NULL)
            JNI(SetCharArrayRegion, made, 0, count, units);
        return flet_java_thrown(call, env) ? NULL : made;
    }
    case 'Y': return flet_java_take_numbers(call, env, 'B', value);
    case 'a': return flet_java_take_numbers(call, env, *(*code)++, value);
    case 'K':
        given[0].l = flet_java_take_text(call, env, value);
        return given[0].l == NULL ? NULL : flet_java_host_object(call, env, FLET_JAVA_HOST_FIND, given);
    case '[': {
        void *of = flet_java_class(call, env, &unit->types[flet_java_row(code)]);
        return of == NULL ? NULL : flet_java_take_items(call, env, unit, *code, value, of);
    }
    case 'L': case 'U': {
        given[0].c = (uint8_t)*(*code)++;
        FletValue items = c == 'U' ? flet_set_items(call, value) : *value;
        given[1].l = flet_java_take_items(call, env, unit, *code, &items, flet_java.object);
        if (c == 'U')
            flet_drop(&items);
        return flet_failed(call) ? NULL : flet_java_host_object(call, env, c == 'L' ? FLET_JAVA_HOST_LIST : FLET_JAVA_HOST_SET, given);
    }
    case 'M': {
        char kind = *(*code)++;
        const char *key = *code;
        flet_java_skip(code);
        return flet_java_take_map(call, env, unit, kind, key, *code, value);
    }
    case 'O': case 'o':
        given[0].c = c == 'o' ? (uint8_t)*(*code)++ : 'O';
        given[1].l = NULL;
        if (!flet_is_null(value)) {
            if (c == 'O')
                given[1].l = flet_java_take(call, env, unit, code, value);
            else
                given[1].l = flet_java_box(call, env, given[0].c == 'I' ? 'i' : given[0].c == 'J' ? 'j' : 'd', value);
        }
        return flet_failed(call) ? NULL : flet_java_host_object(call, env, FLET_JAVA_HOST_OPTIONAL, given);
    case 'R': return flet_java_take_record(call, env, unit, &unit->types[flet_java_row(code)], value);
    case 'E': {
        FletJavaType *type = &unit->types[flet_java_row(code)];
        int32_t variant = flet_is_variant(call, value, *type->number);
        void *constant = variant < 0 ? NULL : flet_java_constant(call, env, type, variant);
        return constant == NULL ? NULL : JNI(NewLocalRef, constant);
    }
    case 'H': {
        FletJavaType *type = &unit->types[flet_java_row(code)];
        void *held = flet_java_held(call, type, value);
        void *of = held == NULL ? NULL : flet_java_class(call, env, type);
        if (of != NULL && !JNI(IsInstanceOf, held, of))
            flet_java_fail(call, "FLET2005", "expects a `%s`, and was given another object of Java, a '%s'.", type->name, flet_type_name(call, value));
        return held == NULL || flet_failed(call) ? NULL : JNI(NewLocalRef, held);
    }
    case 'G': {
        FletJavaType *type = &unit->types[flet_java_row(code)];
        given[0].l = flet_java_class(call, env, type);
        FletCallback *kept = given[0].l == NULL ? NULL : flet_hold_callback(call, value);
        given[1].j = (int64_t)(intptr_t)kept;
        given[2].j = (int64_t)(intptr_t)type;
        void *made = kept == NULL ? NULL : flet_java_host_object(call, env, FLET_JAVA_HOST_FUNCTION, given);
        if (made == NULL && kept != NULL)
            flet_forget(kept);
        return made;
    }
    case 'A': return flet_java_take_any(call, env, value);
    case 'N': {
        FletJavaType *type = &unit->types[flet_java_row(code)];
        void *of = flet_java_class(call, env, type), *made = flet_java_take_any(call, env, value);
        if (made != NULL && of != NULL && !JNI(IsInstanceOf, made, of)) {
            flet_java_fail(call, "FLET2005", "expects a `%s`, and was given a '%s'.", type->name, flet_type_name(call, value));
            return NULL;
        }
        return made;
    }
    default: return flet_java_box(call, env, c, value);
    }
}

/* ── From Java to the program ── */

static void flet_java_give(FletCall *call, FletJavaEnv env, const FletJavaUnit *unit, const char **code, void *object, FletValue *to);

static void flet_java_give_text(FletCall *call, FletJavaEnv env, void *text, FletValue *to) {
    size_t length = 0;
    char *read = flet_java_read_text(env, text, &length);
    if (read == NULL)
        flet_fail(call, "FLET9030", "Out of memory.");
    flet_give_bytes(call, to, read, length);
    free(read);
}

static void flet_java_give_char(FletCall *call, uint16_t unit, FletValue *to) {
    char text[4];
    flet_give_bytes(call, to, text, flet_java_to_utf8(&unit, 1, text));
}

static void flet_java_give_primitive(FletCall *call, char letter, FletJavaValue from, FletValue *to) {
    switch (letter) {
    case 'Z': flet_give_bool(to, from.z != 0); break;
    case 'B': flet_give_int(to, from.b); break;
    case 'C': flet_java_give_char(call, from.c, to); break;
    case 'S': flet_give_int(to, from.s); break;
    case 'I': flet_give_int(to, from.i); break;
    case 'J': flet_give_int(to, from.j); break;
    case 'F': flet_give_real(to, from.f); break;
    case 'D': flet_give_real(to, from.d); break;
    default: flet_give_null(to); break;
    }
}

static void flet_java_give_numbers(FletCall *call, FletJavaEnv env, char primitive, void *array, FletValue *to) {
    int32_t count = JNI(GetArrayLength, array);
    size_t width;
    char letter = flet_java_width(primitive, &width);
    void *numbers = flet_room(call, (size_t)count * width);
    if (numbers != NULL && count > 0)
        flet_java_get_array(env, primitive, array, count, numbers);
    flet_give_numbers(call, to, letter, numbers, numbers == NULL ? 0 : (size_t)count);
}

/* The objects of an array, each read by the letters `code`, as values to give; their count. */
static FletValue *flet_java_give_items(FletCall *call, FletJavaEnv env, const FletJavaUnit *unit, const char *first, const char *second, void *array, int32_t *count) {
    *count = JNI(GetArrayLength, array);
    FletValue *items = (FletValue *)flet_room(call, (size_t)*count * sizeof *items);
    if (items == NULL)
        *count = 0;
    for (int32_t k = 0; k < *count; k++) {
        flet_give_null(&items[k]);
        if (flet_failed(call))
            continue;
        const char *at = second != NULL && k % 2 == 1 ? second : first;
        void *one = JNI(GetObjectArrayElement, array, k);
        if (one == NULL && strchr("?A", *at) == NULL)
            flet_java_fail(call, "FLET3111", "gave null among several values, which its declaration does not say: write @Nullable before the type of the elements.", NULL, NULL);
        flet_java_give(call, env, unit, &at, one, &items[k]);
        JNI(DeleteLocalRef, one);
    }
    return items;
}

static void flet_java_give_list(FletCall *call, FletJavaEnv env, const FletJavaUnit *unit, const char *code, void *array, FletValue *to) {
    int32_t count = JNI(GetArrayLength, array);
    if (count > 4 && strchr("bsijfd", *code) != NULL) {
        /* Many numbers cross at once; null among them gives none. */
        bool real = *code == 'f' || *code == 'd';
        FletJavaValue given = { .l = array };
        void *numbers = flet_java_host_object(call, env, real ? FLET_JAVA_HOST_DECIMALS : FLET_JAVA_HOST_WHOLES, &given);
        if (numbers != NULL) {
            flet_java_give_numbers(call, env, real ? 'D' : 'J', numbers, to);
            JNI(DeleteLocalRef, numbers);
            return;
        }
    }
    FletValue *items = flet_java_give_items(call, env, unit, code, NULL, array, &count);
    flet_give_list(call, to, items, count);
}

/* How precise the row `k` is for an object: how many others it is made from; a class before an interface. -1 when an instance of
 * it is not one of `row` (any, for -1). */
static int32_t flet_java_precision(const FletJavaUnit *unit, int32_t k, int32_t row) {
    const FletJavaType *type = &unit->types[k];
    if (type->kind != 'H' && type->kind != 'I')
        return -1;
    int32_t count = 0;
    bool fits = row < 0 || k == row;
    for (const int32_t *above = type->above; *above >= 0; above++) {
        fits = fits || *above == row;
        count++;
    }
    return fits ? count * 2 + (type->kind == 'H' ? 1 : 0) : -1;
}

/* An object of the class of the row `row`: an instance of the class of the module that is the nearest to its own. */
static void flet_java_give_held(FletCall *call, FletJavaEnv env, const FletJavaUnit *unit, int32_t row, void *object, FletValue *to) {
    int32_t best = -1, most = -1;
    for (int32_t k = 0; k < unit->count; k++) {
        int32_t precision = flet_java_precision(unit, k, row);
        void *of = precision > most ? flet_java_class(call, env, &unit->types[k]) : NULL;
        if (of != NULL && JNI(IsInstanceOf, object, of)) {
            best = k;
            most = precision;
        }
    }
    if (best < 0)
        flet_java_fail(call, "FLET2006", "gave an object that is no `%s`.", unit->types[row].name, NULL);
    void *held = flet_failed(call) ? NULL : JNI(NewGlobalRef, object);
    if (held == NULL)
        flet_give_null(to);
    else
        flet_give_held(call, to, *unit->types[best].number, held, flet_java_release);
}

static void flet_java_give_record(FletCall *call, FletJavaEnv env, const FletJavaUnit *unit, FletJavaType *type, void *object, FletValue *to) {
    void *of = flet_java_class(call, env, type);
    if (of != NULL && !JNI(IsInstanceOf, object, of))
        flet_java_fail(call, "FLET2006", "gave an object that is no `%s`.", type->name, NULL);
    FletValue *parts = (FletValue *)flet_room(call, (size_t)(type->count + 1) * sizeof *parts);
    int32_t count = parts == NULL ? 0 : type->count;
    for (int32_t k = 0; k < count; k++) {
        flet_give_null(&parts[k]);
        FletJavaPart *part = &type->parts[k];
        void *id = flet_failed(call) ? NULL : flet_java_method(call, env, &part->found, of, false, part->name, part->descriptor);
        if (id == NULL)
            continue;
        const char *code = part->code;
        FletJavaValue read;
        switch (*code) {
        case 'Z': read.z = JNI(CallBooleanMethodA, object, id, NULL); break;
        case 'B': read.b = JNI(CallByteMethodA, object, id, NULL); break;
        case 'C': read.c = JNI(CallCharMethodA, object, id, NULL); break;
        case 'S': read.s = JNI(CallShortMethodA, object, id, NULL); break;
        case 'I': read.i = JNI(CallIntMethodA, object, id, NULL); break;
        case 'J': read.j = JNI(CallLongMethodA, object, id, NULL); break;
        case 'F': read.f = JNI(CallFloatMethodA, object, id, NULL); break;
        case 'D': read.d = JNI(CallDoubleMethodA, object, id, NULL); break;
        default: read.l = JNI(CallObjectMethodA, object, id, NULL); break;
        }
        if (flet_java_thrown(call, env))
            continue;
        if (flet_java_is_primitive(*code)) {
            flet_java_give_primitive(call, *code, read, &parts[k]);
        } else {
            flet_java_give(call, env, unit, &code, read.l, &parts[k]);
            JNI(DeleteLocalRef, read.l);
        }
    }
    flet_give_record(call, to, *type->number, parts, count);
}

static void flet_java_give_enum(FletCall *call, FletJavaEnv env, FletJavaType *type, void *object, FletValue *to) {
    for (int32_t k = 0; k < type->count && !flet_failed(call); k++) {
        void *constant = flet_java_constant(call, env, type, k);
        if (constant != NULL && JNI(IsSameObject, object, constant)) {
            FletValue none;
            flet_give_variant(call, to, *type->number, k, &none, 0);
            return;
        }
    }
    flet_java_fail(call, "FLET2006", "gave a constant of `%s` that this program does not know: it was built with another version.", type->name, NULL);
    flet_give_null(to);
}

/* An object of a type that Java did not say: what it is decides. */
static void flet_java_give_any(FletCall *call, FletJavaEnv env, void *object, FletValue *to) {
    static const FletJavaUnit none = { NULL, 0, NULL };
    flet_give_null(to);
    FletJavaValue given = { .l = object };
    uint16_t kind = JNI(CallStaticCharMethodA, flet_java.host, flet_java.methods[FLET_JAVA_HOST_KIND], &given);
    if (flet_java_thrown(call, env) || kind == 0)
        return;
    if (kind != 'H') {
        const char *code = kind == 'L' ? "LaA" : kind == 'U' ? "UhA" : kind == 'M' ? "MhAA" : kind == 'O' ? "OA" : kind == 'T' ? "T" : kind == 'X' ? "X" :
            kind == 'Y' ? "Y" : kind == 'z' ? "z" : kind == 'j' ? "j" : kind == 'c' ? "c" : "d";
        flet_java_give(call, env, &none, &code, object, to);
        return;
    }
    /* The most precise class of the program's modules. */
    const FletJavaUnit *best = NULL;
    int32_t row = -1, most = -1;
    for (const FletJavaUnit *const *unit = flet_java_program.units; *unit != NULL; unit++) {
        for (int32_t k = 0; k < (*unit)->count; k++) {
            FletJavaType *type = &(*unit)->types[k];
            int32_t precision = type->kind == 'R' || type->kind == 'E' ? 1000000 : flet_java_precision(*unit, k, -1);
            void *of = precision > most ? flet_java_class(call, env, type) : NULL;
            if (of != NULL && JNI(IsInstanceOf, object, of)) {
                best = *unit;
                row = k;
                most = precision;
            }
        }
    }
    if (flet_failed(call))
        return;
    if (best != NULL && best->types[row].kind == 'R') {
        flet_java_give_record(call, env, best, &best->types[row], object, to);
    } else if (best != NULL && best->types[row].kind == 'E') {
        flet_java_give_enum(call, env, &best->types[row], object, to);
    } else {
        void *held = JNI(NewGlobalRef, object);
        if (held != NULL && best != NULL)
            flet_give_held(call, to, *best->types[row].number, held, flet_java_release);
        else if (held != NULL)
            flet_give_open(call, to, held, &flet_java_open);
    }
}

/* The value that `object` is, in `to`. */
static void flet_java_give(FletCall *call, FletJavaEnv env, const FletJavaUnit *unit, const char **code, void *object, FletValue *to) {
    flet_give_null(to);
    if (flet_failed(call))
        return;
    char c = *(*code)++;
    bool never = c == '!';
    if (never)
        c = *(*code)++;
    if (c == '?') {
        if (object == NULL)
            return;
        c = *(*code)++;
        if (c == '!')
            c = *(*code)++;
    } else if (object == NULL) {
        if (never || (c != 'A' && c != 'N' && c != 'V'))
            flet_java_fail(call, "FLET3111", "gave null, which its declaration does not say: write @Nullable before the type, or give an Optional.", NULL, NULL);
        return;
    }
    FletJavaValue given[1] = { { .l = object } };
    switch (c) {
    case 'V': return;
    case 'T': flet_java_give_text(call, env, object, to); return;
    case 'Q': case 'K': {
        void *text = flet_java_host_object(call, env, FLET_JAVA_HOST_NAME, given);
        if (text != NULL)
            flet_java_give_text(call, env, text, to);
        JNI(DeleteLocalRef, text);
        return;
    }
    case 'X': {
        int32_t count = JNI(GetArrayLength, object);
        uint16_t *units = (uint16_t *)flet_room(call, ((size_t)count + 1) * sizeof *units);
        char *text = (char *)flet_room(call, (size_t)count * 3 + 1);
        if (text == NULL)
            return;
        JNI(GetCharArrayRegion, object, 0, count, units);
        flet_give_bytes(call, to, text, flet_java_to_utf8(units, (size_t)count, text));
        return;
    }
    case 'Y': flet_java_give_numbers(call, env, 'B', object, to); return;
    case 'a': flet_java_give_numbers(call, env, *(*code)++, object, to); return;
    case '[':
        flet_java_row(code);
        flet_java_give_list(call, env, unit, *code, object, to);
        return;
    case 'L': case 'U': {
        (*code)++;
        void *items = flet_java_host_object(call, env, FLET_JAVA_HOST_ITEMS, given);
        if (items == NULL)
            return;
        if (c == 'L') {
            flet_java_give_list(call, env, unit, *code, items, to);
        } else {
            int32_t count;
            FletValue *values = flet_java_give_items(call, env, unit, *code, NULL, items, &count);
            flet_give_set(call, to, values, count);
        }
        JNI(DeleteLocalRef, items);
        return;
    }
    case 'M': {
        (*code)++;
        const char *key = *code;
        flet_java_skip(code);
        void *pairs = flet_java_host_object(call, env, FLET_JAVA_HOST_PAIRS, given);
        if (pairs == NULL)
            return;
        int32_t count;
        FletValue *values = flet_java_give_items(call, env, unit, key, *code, pairs, &count);
        flet_give_map(call, to, values, count / 2);
        JNI(DeleteLocalRef, pairs);
        return;
    }
    case 'O': case 'o': {
        void *present = flet_java_host_object(call, env, FLET_JAVA_HOST_PRESENT, given);
        if (present == NULL)
            return;
        const char *inside = c == 'O' ? *code : **code == 'I' ? "i" : **code == 'J' ? "j" : "d";
        flet_java_give(call, env, unit, &inside, present, to);
        JNI(DeleteLocalRef, present);
        return;
    }
    case 'R': flet_java_give_record(call, env, unit, &unit->types[flet_java_row(code)], object, to); return;
    case 'E': flet_java_give_enum(call, env, &unit->types[flet_java_row(code)], object, to); return;
    case 'H': flet_java_give_held(call, env, unit, flet_java_row(code), object, to); return;
    case 'A': case 'N': flet_java_give_any(call, env, object, to); return;
    case 'f': case 'd': {
        double value = JNI(CallStaticDoubleMethodA, flet_java.host, flet_java.methods[FLET_JAVA_HOST_DECIMAL], given);
        if (!flet_java_thrown(call, env))
            flet_give_real(to, value);
        return;
    }
    default: {
        int64_t value = JNI(CallStaticLongMethodA, flet_java.host, flet_java.methods[FLET_JAVA_HOST_WHOLE], given);
        if (flet_java_thrown(call, env))
            return;
        if (c == 'z')
            flet_give_bool(to, value != 0);
        else if (c == 'c')
            flet_java_give_char(call, (uint16_t)value, to);
        else
            flet_give_int(to, value);
    }
    }
}

static void flet_java_open_text(FletCall *call, void *held, FletValue *to) {
    FletJavaEnv env = flet_java_enter(call);
    const char *code = "Q";
    static const FletJavaUnit none = { NULL, 0, NULL };
    if (env != NULL)
        flet_java_give(call, env, &none, &code, held, to);
}

static bool flet_java_open_equals(FletCall *call, void *held, void *other) {
    FletJavaEnv env = flet_java_enter(call);
    static void *id = NULL;
    FletJavaValue given = { .l = other };
    void *equals = env == NULL ? NULL : flet_java_method(call, env, &id, flet_java.object, false, "equals", "(Ljava/lang/Object;)Z");
    bool same = equals != NULL && JNI(CallBooleanMethodA, held, equals, &given);
    return env != NULL && !flet_java_thrown(call, env) && same;
}

static int64_t flet_java_open_hash(FletCall *call, void *held) {
    FletJavaEnv env = flet_java_enter(call);
    static void *id = NULL;
    void *hash = env == NULL ? NULL : flet_java_method(call, env, &id, flet_java.object, false, "hashCode", "()I");
    int32_t value = hash == NULL ? 0 : JNI(CallIntMethodA, held, hash, NULL);
    return env == NULL || flet_java_thrown(call, env) ? 0 : value;
}

/* ── Functions of the program that Java calls ── */

static void flet_java_let_go(FletJavaEnv env, void *host, int64_t kept) {
    (void)env;
    (void)host;
    flet_forget((FletCallback *)(intptr_t)kept);
}

/* Host.call: a method of an interface that a function of the program stands for. Host has seen to the thread. */
static void *flet_java_called(FletJavaEnv env, void *host, int64_t kept, int64_t shape, void *given) {
    (void)host;
    const FletJavaType *type = (const FletJavaType *)(intptr_t)shape;
    FletCall state, *call = flet_enter((FletCallback *)(intptr_t)kept, &state, type->name);
    int32_t count = type->count - 1;
    FletValue few[8], *values = count <= 8 ? few : (FletValue *)flet_room(call, (size_t)count * sizeof *values), back;
    if (values == NULL)
        count = 0;
    for (int32_t k = 0; k < count; k++) {
        const char *code = type->parts[k].code;
        void *one = JNI(GetObjectArrayElement, given, k);
        flet_java_give(call, env, type->unit, &code, one, &values[k]);
        JNI(DeleteLocalRef, one);
    }
    flet_call_back(call, (FletCallback *)(intptr_t)kept, values, count, &back);
    flet_java_print_first();
    const char *code = type->parts[type->count - 1].code;
    void *made = flet_failed(call) || *code == 'V' ? NULL : flet_java_take(call, env, type->unit, &code, &back);
    if (flet_failed(call)) {
        /* Java code may catch it, and go on: the Error leaves the call and waits beside its exception. */
        FletValue error;
        flet_take_error(call, &error);
        const char *name, *message;
        flet_error_texts(call, &error, &name, &message);
        if (flet_java_parked_number != 0)
            flet_drop(&flet_java_parked);
        flet_java_parked = error;
        flet_java_parked_number++;
        FletJavaValue said[3] = { { .l = flet_java_new_text(env, name, strlen(name)) }, { .l = flet_java_new_text(env, message, strlen(message)) },
            { .j = flet_java_parked_number } };
        void *thrown = JNI(CallStaticObjectMethodA, flet_java.host, flet_java.methods[FLET_JAVA_HOST_ERROR], said);
        if (thrown != NULL)
            JNI(Throw, thrown);
        made = NULL;
    }
    flet_leave(call, &back);
    return made;
}

/* ── Calls ── */

/* The letters of a type without the one that says null is allowed. */
static const char *flet_java_whole(const char *code) {
    return *code == '?' || *code == '*' ? code + 1 : code;
}

/* What a list or an array given to a method holds after the call: Java may have changed it, as it changes its own. */
static void flet_java_bring_back(FletCall *call, FletJavaEnv env, const FletJavaUnit *unit, const char *code, const FletValue *value, void *given, void *before) {
    code = flet_java_whole(code);
    if (given == NULL || flet_is_null(value))
        return;
    if (*code == 'a' || *code == 'Y') {
        char primitive = *code == 'Y' ? 'B' : code[1];
        size_t width, count = 0;
        char letter = flet_java_width(primitive, &width);
        const void *was = flet_lend_numbers(call, value, letter, -1, &count);
        int32_t length = JNI(GetArrayLength, given);
        void *now = count == 0 || (size_t)length != count ? NULL : flet_room(call, count * width);
        if (now == NULL)
            return;
        flet_java_get_array(env, primitive, given, length, now);
        if (memcmp(was, now, count * width) != 0)
            flet_take_numbers(call, value, letter, now);
        return;
    }
    FletJavaValue asked[2] = { { .l = given }, { .l = before } };
    void *items = flet_java_host_object(call, env, FLET_JAVA_HOST_CHANGED, asked);
    if (items == NULL)
        return;
    if (*code++ == '[')
        flet_java_row(&code);
    else
        code++;
    int32_t count;
    FletValue *values = flet_java_give_items(call, env, unit, code, NULL, items, &count);
    if (!flet_failed(call))
        flet_refill_list(call, value, values, count);
}

/* The call itself, by the letter of what it gives. */
static FletJavaValue flet_java_invoke(FletJavaEnv env, char how, char gives, void *on, void *id, const FletJavaValue *given) {
    FletJavaValue read = { .j = 0 };
#define FLET_JAVA_INVOKE(LETTER, FIELD, TYPE) \
    case LETTER: \
        read.FIELD = how == 's' ? JNI(CallStatic##TYPE##MethodA, on, id, given) : how == 'g' ? JNI(GetStatic##TYPE##Field, on, id) : \
            how == 'r' ? JNI(Get##TYPE##Field, on, id) : JNI(Call##TYPE##MethodA, on, id, given); \
        break;
    switch (gives) {
    FLET_JAVA_INVOKE('Z', z, Boolean)
    FLET_JAVA_INVOKE('B', b, Byte)
    FLET_JAVA_INVOKE('C', c, Char)
    FLET_JAVA_INVOKE('S', s, Short)
    FLET_JAVA_INVOKE('I', i, Int)
    FLET_JAVA_INVOKE('J', j, Long)
    FLET_JAVA_INVOKE('F', f, Float)
    FLET_JAVA_INVOKE('D', d, Double)
    case 'V':
        if (how == 's')
            JNI(CallStaticVoidMethodA, on, id, given);
        else
            JNI(CallVoidMethodA, on, id, given);
        break;
    default:
        read.l = how == 's' ? JNI(CallStaticObjectMethodA, on, id, given) : how == 'g' ? JNI(GetStaticObjectField, on, id) :
            how == 'r' ? JNI(GetObjectField, on, id) : JNI(CallObjectMethodA, on, id, given);
    }
#undef FLET_JAVA_INVOKE
    return read;
}

static void flet_java_write_field(FletJavaEnv env, bool is_static, char letter, void *on, void *id, FletJavaValue value) {
#define FLET_JAVA_WRITE(LETTER, FIELD, TYPE) \
    case LETTER: \
        if (is_static) JNI(SetStatic##TYPE##Field, on, id, value.FIELD); else JNI(Set##TYPE##Field, on, id, value.FIELD); \
        break;
    switch (letter) {
    FLET_JAVA_WRITE('Z', z, Boolean)
    FLET_JAVA_WRITE('B', b, Byte)
    FLET_JAVA_WRITE('C', c, Char)
    FLET_JAVA_WRITE('S', s, Short)
    FLET_JAVA_WRITE('I', i, Int)
    FLET_JAVA_WRITE('J', j, Long)
    FLET_JAVA_WRITE('F', f, Float)
    FLET_JAVA_WRITE('D', d, Double)
    default:
        if (is_static) JNI(SetStaticObjectField, on, id, value.l); else JNI(SetObjectField, on, id, value.l);
    }
#undef FLET_JAVA_WRITE
}

enum { FLET_JAVA_MOST = 256 };  /* the arguments of a method: Java has no more */

static void flet_java_run(FletCall *call, FletJavaEnv env, const FletJavaUnit *unit, FletJavaFunction *function, const FletValue *args, FletValue *result) {
    char how = function->how;
    FletJavaValue few[8], *given = few;
    void *few_before[8], **before = few_before;
    size_t length = strlen(function->takes);
    if (length > 8) {
        /* At most one argument a letter. */
        given = (FletJavaValue *)flet_room(call, length * sizeof *given);
        before = (void **)flet_room(call, length * sizeof *before);
        if (given == NULL || before == NULL)
            return;
    }
    void *of = flet_java_class(call, env, &unit->types[function->owner]);
    bool is_static = how == 's' || how == 'g' || how == 'p';
    bool is_field = how == 'g' || how == 'p' || how == 'r' || how == 'w';
    void *id = __atomic_load_n(&function->id, __ATOMIC_ACQUIRE);
    if (id == NULL && of != NULL) {
        if (is_field) {
            id = is_static ? JNI(GetStaticFieldID, of, function->member, function->descriptor) : JNI(GetFieldID, of, function->member, function->descriptor);
            if (flet_java_thrown(call, env))
                return;
            __atomic_store_n(&function->id, id, __ATOMIC_RELEASE);
        } else {
            id = flet_java_method(call, env, &function->id, of, is_static, function->member, function->descriptor);
        }
    }
    if (id == NULL)
        return;
    int32_t count = 0;
    for (const char *code = function->takes; *code != '\0'; count++) {
        const char *letters = code;
        before[count] = NULL;
        if (flet_java_is_primitive(*code)) {
            flet_java_take_primitive(call, *code++, &args[count], &given[count]);
            continue;
        }
        if (how == 'c') {
            /* close(): an instance that holds nothing any more is closed. */
            void *held = flet_open_address(call, args, &flet_java_open);
            given[0].l = held == NULL ? NULL : JNI(NewLocalRef, held);
            flet_dispose_held(call, args);
            if (given[0].l == NULL)
                return;
            flet_java_skip(&code);
            continue;
        }
        if (how == 'e' && count == 1) {
            /* equals(): what is not of Java is no object's equal. */
            void *other = flet_open_address(call, &args[1], &flet_java_open);
            given[1].l = other == NULL ? NULL : JNI(NewLocalRef, other);
            flet_java_skip(&code);
            continue;
        }
        const char *at = code;
        given[count].l = flet_java_take(call, env, unit, &at, &args[count]);
        if (flet_failed(call))
            return;
        flet_java_skip(&code);
        if (*flet_java_whole(letters) == '[' && given[count].l != NULL)
            before[count] = flet_java_host_object(call, env, FLET_JAVA_HOST_COPY, &given[count]);
    }
    if (flet_failed(call))
        return;
    void *on = is_static || how == 'n' ? of : given[0].l;
    const FletJavaValue *rest = is_static || how == 'n' ? given : given + 1;
    if (how == 'n') {
        void *made = JNI(NewObjectA, of, id, rest);
        void *held = flet_java_thrown(call, env) || made == NULL ? NULL : JNI(NewGlobalRef, made);
        if (held != NULL)
            flet_give_loose(call, result, held, flet_java_release);
    } else if (how == 'p' || how == 'w') {
        const char *letter = function->takes;
        if (how == 'w')
            flet_java_skip(&letter);
        flet_java_write_field(env, is_static, *letter, on, id, rest[0]);
        flet_java_thrown(call, env);
        return;
    } else {
        const char *gives = function->gives;
        FletJavaValue read = flet_java_invoke(env, how, *gives, on, id, rest);
        if (flet_java_thrown(call, env))
            return;
        if (flet_java_is_primitive(*gives))
            flet_java_give_primitive(call, *gives, read, result);
        else if (*gives != 'V')
            flet_java_give(call, env, unit, &gives, read.l, result);
    }
    const char *code = function->takes;
    for (int32_t k = 0; k < count && !flet_failed(call); k++) {
        const char *letters = code;
        char first = *flet_java_whole(letters);
        flet_java_skip(&code);
        if (first == 'a' || first == 'Y' || first == '[' || first == 'L')
            flet_java_bring_back(call, env, unit, letters, &args[k], given[k].l, before[k]);
    }
    if (flet_failed(call)) {
        flet_drop(result);
        flet_give_null(result);
    }
}

/* Whether every value of a call is a primitive: it then needs no place for references. */
static bool flet_java_is_plain(const FletJavaFunction *function) {
    if (function->how != 's' || !(flet_java_is_primitive(*function->gives) || *function->gives == 'V') || strlen(function->takes) > 8)
        return false;
    for (const char *code = function->takes; *code != '\0'; code++)
        if (!flet_java_is_primitive(*code))
            return false;
    return true;
}

static void flet_java_call(void *module, const FletValue *args, FletValue *result, void *status, const FletJavaUnit *unit, FletJavaFunction *function) {
    FletCall state, *call = flet_begin(&state, module, status, function->name);
    flet_give_null(result);
    FletJavaEnv env = flet_java_enter(call);
    flet_java_print_first();
    if (env != NULL) {
        if (flet_java_is_plain(function)) {
            flet_java_run(call, env, unit, function, args, result);
        } else if (JNI(PushLocalFrame, 16) == 0) {
            flet_java_run(call, env, unit, function, args, result);
            JNI(PopLocalFrame, NULL);
        } else {
            flet_java_thrown(call, env);
        }
    }
    flet_end(call);
}

/* One function of the shim. */
#define FLET_JAVA(GLUE, UNIT, ROW) \
    void GLUE(void *module, const FletValue *args, FletValue *result, void *status) { \
        flet_java_call(module, args, result, status, &UNIT, &UNIT.functions[ROW]); \
    }

#endif /* FLETLLVM_JVM_H */
