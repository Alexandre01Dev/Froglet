/*
 * The LLVM tier of Froglet's hybrid mode (froglet-llvmjit.h): LLVM's C API loaded at run time, one worker thread,
 * one ORC LLJIT that every job adds a module to.
 *
 * Each job is a whole module (FletLlvm's IR of one function and its callees, plus an entry written by
 * froglet_llvmjit_entry_text): it is parsed, given the JIT's triple and data layout, optimised with the new pass
 * manager (FROGLET_LLVM_PASSES, default "default<O3>") against a target machine for this very CPU, then handed to
 * LLJIT, which compiles it for the host (detectHost: the CPU's own features, so AVX2 where there is AVX2).
 *
 * The functions of the C API are declared here, not taken from LLVM's headers: they are stable C, and a program
 * built with the tier must not need LLVM to build or to run. Two of them changed with LLVM 21 (the thread-safe
 * context); both forms are looked up and the one present is used.
 */
#if defined(_WIN32) && !defined(_CRT_SECURE_NO_WARNINGS)
#define _CRT_SECURE_NO_WARNINGS
#endif
#if !defined(_WIN32) && !defined(_POSIX_C_SOURCE)
#define _POSIX_C_SOURCE 200809L
#endif
#include "froglet-llvmjit.h"

#include <stdarg.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#if defined(_WIN32)
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#else
#include <dlfcn.h>
#include <pthread.h>
#include <time.h>
#endif

typedef struct LLVMOpaque *Ref;

static struct {
    int tried, ok;
    char error[256];
    void *lib;
    void (*InitializeX86TargetInfo)(void);
    void (*InitializeX86Target)(void);
    void (*InitializeX86TargetMC)(void);
    void (*InitializeX86AsmPrinter)(void);
    void (*InitializeAArch64TargetInfo)(void);
    void (*InitializeAArch64Target)(void);
    void (*InitializeAArch64TargetMC)(void);
    void (*InitializeAArch64AsmPrinter)(void);
    Ref (*ContextCreate)(void);
    Ref (*CreateMemoryBufferWithMemoryRangeCopy)(const char *, size_t, const char *);
    int (*ParseIRInContext)(Ref, Ref, Ref *, char **);
    void (*DisposeMessage)(char *);
    void (*DisposeModule)(Ref);
    void (*SetTarget)(Ref, const char *);
    void (*SetDataLayout)(Ref, const char *);
    int (*VerifyModule)(Ref, int, char **);
    char *(*PrintModuleToString)(Ref);
    int (*GetTargetFromTriple)(const char *, Ref *, char **);
    Ref (*CreateTargetMachine)(Ref, const char *, const char *, const char *, int, int, int);
    char *(*GetHostCPUName)(void);
    char *(*GetHostCPUFeatures)(void);
    Ref (*CreatePassBuilderOptions)(void);
    void (*DisposePassBuilderOptions)(Ref);
    Ref (*RunPasses)(Ref, const char *, Ref, Ref);
    char *(*GetErrorMessage)(Ref);
    void (*DisposeErrorMessage)(char *);
    Ref (*OrcCreateNewThreadSafeContext)(void);                   /* LLVM 20 and before */
    Ref (*OrcThreadSafeContextGetContext)(Ref);                   /* LLVM 20 and before */
    Ref (*OrcCreateNewThreadSafeContextFromLLVMContext)(Ref);     /* LLVM 21 and later */
    void (*OrcDisposeThreadSafeContext)(Ref);
    Ref (*OrcCreateNewThreadSafeModule)(Ref, Ref);
    Ref (*OrcCreateLLJIT)(Ref *, Ref);
    Ref (*OrcLLJITGetMainJITDylib)(Ref);
    Ref (*OrcLLJITAddLLVMIRModule)(Ref, Ref, Ref);
    Ref (*OrcLLJITLookup)(Ref, uint64_t *, const char *);
    char (*OrcLLJITGetGlobalPrefix)(Ref);
    const char *(*OrcLLJITGetTripleString)(Ref);
    const char *(*OrcLLJITGetDataLayoutStr)(Ref);
    Ref (*OrcCreateDynamicLibrarySearchGeneratorForProcess)(Ref *, char, void *, void *);
    void (*OrcJITDylibAddGenerator)(Ref, Ref);
    Ref jit;
    Ref machine;
    const char *passes;
    int dump;
} L;

static void set_error(char *error, size_t size, const char *format, ...) {
    if (error == NULL || size == 0)
        return;
    va_list args;
    va_start(args, format);
    vsnprintf(error, size, format, args);
    va_end(args);
}

static double millis_now(void) {
#if defined(_WIN32)
    LARGE_INTEGER count, frequency;
    QueryPerformanceCounter(&count);
    QueryPerformanceFrequency(&frequency);
    return (double)count.QuadPart * 1000.0 / (double)frequency.QuadPart;
#else
    struct timespec now;
    clock_gettime(CLOCK_MONOTONIC, &now);
    return (double)now.tv_sec * 1000.0 + (double)now.tv_nsec / 1e6;
#endif
}

static void *open_library(const char *path) {
#if defined(_WIN32)
    return (void *)LoadLibraryA(path);
#else
    return dlopen(path, RTLD_NOW | RTLD_LOCAL);
#endif
}

static void *symbol(const char *name) {
#if defined(_WIN32)
    return (void *)GetProcAddress((HMODULE)L.lib, name);
#else
    return dlsym(L.lib, name);
#endif
}

static void *find_library(void) {
    const char *named = getenv("FROGLET_LLVM_LIBRARY");
    if (named != NULL && *named != 0)
        return open_library(named);
#if defined(_WIN32)
    void *lib = open_library("LLVM-C.dll");
    if (lib != NULL)
        return lib;
    char path[MAX_PATH + 64];
    const char *roots[] = {getenv("ProgramFiles"), getenv("ProgramW6432"), "C:\\Program Files"};
    for (int r = 0; r < 3; r++) {
        if (roots[r] == NULL)
            continue;
        snprintf(path, sizeof path, "%s\\LLVM\\bin\\LLVM-C.dll", roots[r]);
        lib = open_library(path);
        if (lib != NULL)
            return lib;
    }
    return NULL;
#elif defined(__APPLE__)
    const char *paths[] = {"libLLVM.dylib", "/opt/homebrew/opt/llvm/lib/libLLVM.dylib",
        "/usr/local/opt/llvm/lib/libLLVM.dylib"};
    for (int k = 0; k < 3; k++) {
        void *lib = open_library(paths[k]);
        if (lib != NULL)
            return lib;
    }
    return NULL;
#else
    void *lib = open_library("libLLVM.so");
    if (lib == NULL)
        lib = open_library("libLLVM.so.1");
    char path[128];
    for (int version = 30; lib == NULL && version >= 15; version--) {
        snprintf(path, sizeof path, "libLLVM-%d.so", version);
        lib = open_library(path);
        if (lib == NULL) {
            snprintf(path, sizeof path, "/usr/lib/llvm-%d/lib/libLLVM.so", version);
            lib = open_library(path);
        }
    }
    return lib;
#endif
}

#define LOAD(field, name)                                                                                            \
    do {                                                                                                             \
        *(void **)&L.field = symbol(name);                                                                           \
        if (L.field == NULL) {                                                                                       \
            snprintf(L.error, sizeof L.error, "LLVM's library has no %s", name);                                   \
            return 0;                                                                                                \
        }                                                                                                            \
    } while (0)

static int take_error(Ref err, const char *what) {
    if (err == NULL)
        return 0;
    char *message = L.GetErrorMessage(err);
    snprintf(L.error, sizeof L.error, "%s: %s", what, message != NULL ? message : "?");
    if (message != NULL)
        L.DisposeErrorMessage(message);
    return 1;
}

/* Loads the library and makes the JIT, once. Runs on the worker thread (or the caller of a synchronous compile). */
static int load(void) {
    if (L.tried)
        return L.ok;
    L.tried = 1;
    L.lib = find_library();
    if (L.lib == NULL) {
        snprintf(L.error, sizeof L.error, "LLVM's shared library was not found (set FROGLET_LLVM_LIBRARY)");
        return 0;
    }
#if defined(__aarch64__) || defined(_M_ARM64)
    LOAD(InitializeAArch64TargetInfo, "LLVMInitializeAArch64TargetInfo");
    LOAD(InitializeAArch64Target, "LLVMInitializeAArch64Target");
    LOAD(InitializeAArch64TargetMC, "LLVMInitializeAArch64TargetMC");
    LOAD(InitializeAArch64AsmPrinter, "LLVMInitializeAArch64AsmPrinter");
    L.InitializeAArch64TargetInfo();
    L.InitializeAArch64Target();
    L.InitializeAArch64TargetMC();
    L.InitializeAArch64AsmPrinter();
#else
    LOAD(InitializeX86TargetInfo, "LLVMInitializeX86TargetInfo");
    LOAD(InitializeX86Target, "LLVMInitializeX86Target");
    LOAD(InitializeX86TargetMC, "LLVMInitializeX86TargetMC");
    LOAD(InitializeX86AsmPrinter, "LLVMInitializeX86AsmPrinter");
    L.InitializeX86TargetInfo();
    L.InitializeX86Target();
    L.InitializeX86TargetMC();
    L.InitializeX86AsmPrinter();
#endif
    LOAD(ContextCreate, "LLVMContextCreate");
    LOAD(CreateMemoryBufferWithMemoryRangeCopy, "LLVMCreateMemoryBufferWithMemoryRangeCopy");
    LOAD(ParseIRInContext, "LLVMParseIRInContext");
    LOAD(DisposeMessage, "LLVMDisposeMessage");
    LOAD(DisposeModule, "LLVMDisposeModule");
    LOAD(SetTarget, "LLVMSetTarget");
    LOAD(SetDataLayout, "LLVMSetDataLayout");
    LOAD(VerifyModule, "LLVMVerifyModule");
    LOAD(PrintModuleToString, "LLVMPrintModuleToString");
    LOAD(GetTargetFromTriple, "LLVMGetTargetFromTriple");
    LOAD(CreateTargetMachine, "LLVMCreateTargetMachine");
    LOAD(GetHostCPUName, "LLVMGetHostCPUName");
    LOAD(GetHostCPUFeatures, "LLVMGetHostCPUFeatures");
    LOAD(CreatePassBuilderOptions, "LLVMCreatePassBuilderOptions");
    LOAD(DisposePassBuilderOptions, "LLVMDisposePassBuilderOptions");
    LOAD(RunPasses, "LLVMRunPasses");
    LOAD(GetErrorMessage, "LLVMGetErrorMessage");
    LOAD(DisposeErrorMessage, "LLVMDisposeErrorMessage");
    LOAD(OrcDisposeThreadSafeContext, "LLVMOrcDisposeThreadSafeContext");
    LOAD(OrcCreateNewThreadSafeModule, "LLVMOrcCreateNewThreadSafeModule");
    LOAD(OrcCreateLLJIT, "LLVMOrcCreateLLJIT");
    LOAD(OrcLLJITGetMainJITDylib, "LLVMOrcLLJITGetMainJITDylib");
    LOAD(OrcLLJITAddLLVMIRModule, "LLVMOrcLLJITAddLLVMIRModule");
    LOAD(OrcLLJITLookup, "LLVMOrcLLJITLookup");
    LOAD(OrcLLJITGetGlobalPrefix, "LLVMOrcLLJITGetGlobalPrefix");
    LOAD(OrcLLJITGetTripleString, "LLVMOrcLLJITGetTripleString");
    LOAD(OrcLLJITGetDataLayoutStr, "LLVMOrcLLJITGetDataLayoutStr");
    LOAD(OrcCreateDynamicLibrarySearchGeneratorForProcess, "LLVMOrcCreateDynamicLibrarySearchGeneratorForProcess");
    LOAD(OrcJITDylibAddGenerator, "LLVMOrcJITDylibAddGenerator");
    *(void **)&L.OrcCreateNewThreadSafeContextFromLLVMContext =
        symbol("LLVMOrcCreateNewThreadSafeContextFromLLVMContext");
    if (L.OrcCreateNewThreadSafeContextFromLLVMContext == NULL) {
        LOAD(OrcCreateNewThreadSafeContext, "LLVMOrcCreateNewThreadSafeContext");
        LOAD(OrcThreadSafeContextGetContext, "LLVMOrcThreadSafeContextGetContext");
    }
    if (take_error(L.OrcCreateLLJIT(&L.jit, NULL), "creating the JIT"))
        return 0;
    Ref generator = NULL;
    if (take_error(L.OrcCreateDynamicLibrarySearchGeneratorForProcess(&generator,
                       L.OrcLLJITGetGlobalPrefix(L.jit), NULL, NULL),
            "searching the process"))
        return 0;
    L.OrcJITDylibAddGenerator(L.OrcLLJITGetMainJITDylib(L.jit), generator);
    /* The target machine the optimiser asks for costs (vector width, instructions): this CPU's. */
    const char *triple = L.OrcLLJITGetTripleString(L.jit);
    Ref target = NULL;
    char *message = NULL;
    if (L.GetTargetFromTriple(triple, &target, &message) != 0) {
        snprintf(L.error, sizeof L.error, "no target for %s: %s", triple, message != NULL ? message : "?");
        if (message != NULL)
            L.DisposeMessage(message);
        return 0;
    }
    char *cpu = L.GetHostCPUName();
    char *features = L.GetHostCPUFeatures();
    L.machine = L.CreateTargetMachine(target, triple, cpu, features, 3, 0, 1);
    L.DisposeMessage(cpu);
    L.DisposeMessage(features);
    L.passes = getenv("FROGLET_LLVM_PASSES");
    if (L.passes == NULL || *L.passes == 0)
        L.passes = "default<O3>";
    const char *dump = getenv("FROGLET_LLVM_DUMP");
    L.dump = dump != NULL && *dump != 0 && strcmp(dump, "0") != 0;
    L.ok = 1;
    return 1;
}

int froglet_llvmjit_available(void) {
    return load();
}

FrogletLlvmEntry froglet_llvmjit_compile(const char *ir, size_t length, const char *entry, char *error,
    size_t error_size, double *compile_ms) {
    double t0 = millis_now();
    if (compile_ms != NULL)
        *compile_ms = 0.0;
    if (!load()) {
        set_error(error, error_size, "%s", L.error);
        return NULL;
    }
    Ref context = NULL, tsc = NULL;
    if (L.OrcCreateNewThreadSafeContextFromLLVMContext != NULL) {
        context = L.ContextCreate();
    } else {
        tsc = L.OrcCreateNewThreadSafeContext();
        context = L.OrcThreadSafeContextGetContext(tsc);
    }
    Ref buffer = L.CreateMemoryBufferWithMemoryRangeCopy(ir, length, entry);
    Ref module = NULL;
    char *message = NULL;
    if (L.ParseIRInContext(context, buffer, &module, &message) != 0) {
        set_error(error, error_size, "the IR does not parse: %s", message != NULL ? message : "?");
        if (message != NULL)
            L.DisposeMessage(message);
        if (tsc != NULL)
            L.OrcDisposeThreadSafeContext(tsc);
        /* LLVM 21+: the context is leaked with the failed module; a refused module is a bug, not a common path. */
        return NULL;
    }
    L.SetTarget(module, L.OrcLLJITGetTripleString(L.jit));
    L.SetDataLayout(module, L.OrcLLJITGetDataLayoutStr(L.jit));
    if (L.VerifyModule(module, 2, &message) != 0) {
        set_error(error, error_size, "the IR does not verify: %s", message != NULL ? message : "?");
        if (message != NULL)
            L.DisposeMessage(message);
        L.DisposeModule(module);
        if (tsc != NULL)
            L.OrcDisposeThreadSafeContext(tsc);
        return NULL;
    }
    if (message != NULL)
        L.DisposeMessage(message);
    Ref options = L.CreatePassBuilderOptions();
    Ref failed = L.RunPasses(module, L.passes, L.machine, options);
    L.DisposePassBuilderOptions(options);
    if (failed != NULL) {
        char *text = L.GetErrorMessage(failed);
        set_error(error, error_size, "the passes failed: %s", text != NULL ? text : "?");
        if (text != NULL)
            L.DisposeErrorMessage(text);
        L.DisposeModule(module);
        if (tsc != NULL)
            L.OrcDisposeThreadSafeContext(tsc);
        return NULL;
    }
    if (L.dump) {
        char *text = L.PrintModuleToString(module);
        fprintf(stderr, "#froglet-llvm optimised %s:\n%s\n", entry, text);
        L.DisposeMessage(text);
    }
    if (tsc == NULL)
        tsc = L.OrcCreateNewThreadSafeContextFromLLVMContext(context);
    Ref tsm = L.OrcCreateNewThreadSafeModule(module, tsc);
    L.OrcDisposeThreadSafeContext(tsc);
    Ref err = L.OrcLLJITAddLLVMIRModule(L.jit, L.OrcLLJITGetMainJITDylib(L.jit), tsm);
    if (err != NULL) {
        char *text = L.GetErrorMessage(err);
        set_error(error, error_size, "adding the module: %s", text != NULL ? text : "?");
        if (text != NULL)
            L.DisposeErrorMessage(text);
        return NULL;
    }
    uint64_t address = 0;
    err = L.OrcLLJITLookup(L.jit, &address, entry);
    if (err != NULL || address == 0) {
        char *text = err != NULL ? L.GetErrorMessage(err) : NULL;
        set_error(error, error_size, "looking up %s: %s", entry, text != NULL ? text : "not found");
        if (text != NULL)
            L.DisposeErrorMessage(text);
        return NULL;
    }
    if (compile_ms != NULL)
        *compile_ms = millis_now() - t0;
    return (FrogletLlvmEntry)(uintptr_t)address;
}

/* ------------------------------------------------------------------------------------------------------------------
 * The worker thread
 * ---------------------------------------------------------------------------------------------------------------- */

static FrogletLlvmJob *queue_head, *queue_tail;
static int worker_started;
/* The program is exiting: the worker takes no new job. While it compiles one, exit waits (wait_for_worker), so LLVM's
 * own destructors never run under a compile. LLVM is loaded, and compiles a first small module, on the thread that
 * submits the first job (prepare): the exit handler is registered after every destructor LLVM registers while loading
 * and while compiling for the first time, so it runs before them, and exit never races LLVM's own initialisation. */
static volatile int stopping, busy;
#if defined(_WIN32)
static CRITICAL_SECTION queue_lock;
static CONDITION_VARIABLE queue_ready;
static INIT_ONCE queue_once = INIT_ONCE_STATIC_INIT;
static BOOL CALLBACK init_queue(PINIT_ONCE once, PVOID parameter, PVOID *context) {
    (void)once, (void)parameter, (void)context;
    InitializeCriticalSection(&queue_lock);
    InitializeConditionVariable(&queue_ready);
    return TRUE;
}
#define QUEUE_INIT() InitOnceExecuteOnce(&queue_once, init_queue, NULL, NULL)
#define QUEUE_LOCK() EnterCriticalSection(&queue_lock)
#define QUEUE_UNLOCK() LeaveCriticalSection(&queue_lock)
#define QUEUE_WAIT() SleepConditionVariableCS(&queue_ready, &queue_lock, INFINITE)
#define QUEUE_SIGNAL() WakeConditionVariable(&queue_ready)
#define QUEUE_BROADCAST() WakeAllConditionVariable(&queue_ready)
#else
static pthread_mutex_t queue_lock = PTHREAD_MUTEX_INITIALIZER;
static pthread_cond_t queue_ready = PTHREAD_COND_INITIALIZER;
#define QUEUE_INIT() ((void)0)
#define QUEUE_LOCK() pthread_mutex_lock(&queue_lock)
#define QUEUE_UNLOCK() pthread_mutex_unlock(&queue_lock)
#define QUEUE_WAIT() pthread_cond_wait(&queue_ready, &queue_lock)
#define QUEUE_SIGNAL() pthread_cond_signal(&queue_ready)
#define QUEUE_BROADCAST() pthread_cond_broadcast(&queue_ready)
#endif

static void pause_ms(int n) {
#if defined(_WIN32)
    Sleep((DWORD)n);
#else
    struct timespec t = {0, (long)n * 1000000L};
    nanosleep(&t, NULL);
#endif
}

/* At exit: no new job, and the one being compiled finishes first (a few milliseconds; at most five seconds). */
static void wait_for_worker(void) {
    stopping = 1;
    QUEUE_LOCK();
    QUEUE_BROADCAST();
    QUEUE_UNLOCK();
    for (int waited = 0; waited < 5000 && __atomic_load_n(&busy, __ATOMIC_ACQUIRE); waited++)
        pause_ms(1);
}

static void run_jobs(void) {
    for (;;) {
        QUEUE_LOCK();
        while (queue_head == NULL && !stopping)
            QUEUE_WAIT();
        if (stopping) {
            QUEUE_UNLOCK();
            return;
        }
        FrogletLlvmJob *job = queue_head;
        queue_head = job->next;
        if (queue_head == NULL)
            queue_tail = NULL;
        __atomic_store_n(&busy, 1, __ATOMIC_RELEASE);
        QUEUE_UNLOCK();
        job->next = NULL;
        job->error[0] = 0;
        job->result = froglet_llvmjit_compile(job->ir, strlen(job->ir), job->entry, job->error, sizeof job->error,
            &job->compile_ms);
        free(job->ir);
        job->ir = NULL;
        __atomic_store_n(&busy, 0, __ATOMIC_RELEASE);
        if (job->done != NULL && !stopping)
            job->done(job);
    }
}

#if defined(_WIN32)
static DWORD WINAPI worker_main(LPVOID parameter) {
    (void)parameter;
    /* Below the program's threads: the tier must not take time from the code it is meant to speed up. */
    SetThreadPriority(GetCurrentThread(), THREAD_PRIORITY_BELOW_NORMAL);
    run_jobs();
    return 0;
}
#else
static void *worker_main(void *parameter) {
    (void)parameter;
    run_jobs();
    return NULL;
}
#endif

/* A module that walks the paths a real one takes: a loop, checked arithmetic, a Float, a call. */
static const char warm_ir[] =
    "declare { i64, i1 } @llvm.sadd.with.overflow.i64(i64, i64)\n"
    "define internal double @half(double %x) {\n"
    "  %h = fmul double %x, 5.000000e-01\n"
    "  ret double %h\n"
    "}\n"
    "define i32 @froglet_llvm_warm(ptr %ints, ptr %floats, ptr %iout, ptr %fout) {\n"
    "entry:\n"
    "  %n = load i64, ptr %ints\n"
    "  br label %loop\n"
    "loop:\n"
    "  %i = phi i64 [ 0, %entry ], [ %next, %body ]\n"
    "  %acc = phi i64 [ 0, %entry ], [ %sum, %body ]\n"
    "  %done = icmp sge i64 %i, %n\n"
    "  br i1 %done, label %exit, label %body\n"
    "body:\n"
    "  %r = call { i64, i1 } @llvm.sadd.with.overflow.i64(i64 %acc, i64 %i)\n"
    "  %sum = extractvalue { i64, i1 } %r, 0\n"
    "  %next = add i64 %i, 1\n"
    "  br label %loop\n"
    "exit:\n"
    "  store i64 %acc, ptr %iout\n"
    "  %f = load double, ptr %floats\n"
    "  %g = call double @half(double %f)\n"
    "  store double %g, ptr %fout\n"
    "  ret i32 0\n"
    "}\n";

/* Loads LLVM and compiles warm_ir on the calling thread, then registers wait_for_worker (see `stopping`). Once. */
static int prepare(void) {
    static int prepared;
    if (prepared != 0)
        return prepared > 0 ? 0 : -1;
    char error[256];
    double ms;
    if (froglet_llvmjit_compile(warm_ir, sizeof warm_ir - 1, "froglet_llvm_warm", error, sizeof error, &ms) == NULL) {
        prepared = -1;
        return -1;
    }
    atexit(wait_for_worker);
    prepared = 1;
    return 0;
}

int froglet_llvmjit_submit(FrogletLlvmJob *job) {
    if (job == NULL || job->ir == NULL)
        return -1;
    if (prepare() != 0)
        return -1;
    QUEUE_INIT();
    QUEUE_LOCK();
    if (!worker_started) {
#if defined(_WIN32)
        HANDLE thread = CreateThread(NULL, 8u << 20, worker_main, NULL, 0, NULL);
        if (thread == NULL) {
            QUEUE_UNLOCK();
            return -1;
        }
        CloseHandle(thread);
#else
        pthread_t thread;
        pthread_attr_t attributes;
        pthread_attr_init(&attributes);
        pthread_attr_setstacksize(&attributes, 8u << 20);
        pthread_attr_setdetachstate(&attributes, PTHREAD_CREATE_DETACHED);
        int failed = pthread_create(&thread, &attributes, worker_main, NULL);
        pthread_attr_destroy(&attributes);
        if (failed != 0) {
            QUEUE_UNLOCK();
            return -1;
        }
#endif
        worker_started = 1;
    }
    job->next = NULL;
    if (queue_tail != NULL)
        queue_tail->next = job;
    else
        queue_head = job;
    queue_tail = job;
    QUEUE_SIGNAL();
    QUEUE_UNLOCK();
    return 0;
}

/* ------------------------------------------------------------------------------------------------------------------
 * The entry
 * ---------------------------------------------------------------------------------------------------------------- */

typedef struct Text {
    char *data;
    size_t length, capacity;
    int failed;
} Text;

static void put(Text *t, const char *format, ...) {
    if (t->failed)
        return;
    for (;;) {
        va_list args;
        va_start(args, format);
        int n = vsnprintf(t->data + t->length, t->capacity - t->length, format, args);
        va_end(args);
        if (n < 0) {
            t->failed = 1;
            return;
        }
        if ((size_t)n < t->capacity - t->length) {
            t->length += (size_t)n;
            return;
        }
        size_t capacity = t->capacity * 2 + (size_t)n + 64;
        char *data = (char *)realloc(t->data, capacity);
        if (data == NULL) {
            t->failed = 1;
            return;
        }
        t->data = data;
        t->capacity = capacity;
    }
}

char *froglet_llvmjit_entry_text(const char *entry, const char *root, int param_count, const uint8_t *kinds,
    int return_kind, uint32_t const_mask, const int64_t *const_values, uint32_t range_mask, const int64_t *range_low,
    const int64_t *range_high) {
    Text t = {(char *)malloc(1024), 0, 1024, 0};
    if (t.data == NULL)
        return NULL;
    t.data[0] = 0;
    put(&t, "\ndefine i32 @%s(ptr %%ints, ptr %%floats, ptr %%ri, ptr %%rf) {\nentry:\n", entry);
    put(&t, "  %%st = alloca [2 x ptr], align 8\n  store [2 x ptr] zeroinitializer, ptr %%st\n");
    for (int p = 0; p < param_count; p++) {
        int kind = kinds[p];
        if (kind == FROGLET_LLVM_FLOAT) {
            put(&t, "  %%fp%d = getelementptr double, ptr %%floats, i64 %d\n", p, p);
            put(&t, "  %%a%d = load double, ptr %%fp%d\n", p, p);
            continue;
        }
        put(&t, "  %%ip%d = getelementptr i64, ptr %%ints, i64 %d\n", p, p);
        put(&t, "  %%v%d = load i64, ptr %%ip%d\n", p, p);
        if (p < 32 && (const_mask & (1u << p))) {
            int64_t value = kind == FROGLET_LLVM_BOOL ? (const_values[p] != 0) : const_values[p];
            put(&t, "  %%g%d = icmp eq i64 %%v%d, %lld\n", p, p, (long long)value);
            put(&t, "  br i1 %%g%d, label %%ok%d, label %%miss\nok%d:\n", p, p, p);
        } else if (p < 32 && kind == FROGLET_LLVM_INT && (range_mask & (1u << p))) {
            put(&t, "  %%lo%d = icmp sge i64 %%v%d, %lld\n", p, p, (long long)range_low[p]);
            put(&t, "  %%hi%d = icmp sle i64 %%v%d, %lld\n", p, p, (long long)range_high[p]);
            put(&t, "  %%g%d = and i1 %%lo%d, %%hi%d\n", p, p, p);
            put(&t, "  br i1 %%g%d, label %%ok%d, label %%miss\nok%d:\n", p, p, p);
        }
        int is_const = p < 32 && (const_mask & (1u << p));
        if (kind == FROGLET_LLVM_BOOL) {
            if (is_const)
                put(&t, "  %%a%d = add i1 %s, false\n", p, const_values[p] != 0 ? "true" : "false");
            else
                put(&t, "  %%a%d = icmp ne i64 %%v%d, 0\n", p, p);
        } else if (is_const) {
            put(&t, "  %%a%d = add i64 %lld, 0\n", p, (long long)const_values[p]);
        } else {
            put(&t, "  %%a%d = add i64 %%v%d, 0\n", p, p);
        }
    }
    const char *result_type = return_kind == FROGLET_LLVM_INT ? "i64"
        : return_kind == FROGLET_LLVM_FLOAT                  ? "double"
        : return_kind == FROGLET_LLVM_BOOL                   ? "i1"
                                                             : "void";
    if (return_kind == FROGLET_LLVM_VOID)
        put(&t, "  call void %s(", root);
    else
        put(&t, "  %%r = call %s %s(", result_type, root);
    for (int p = 0; p < param_count; p++) {
        int kind = kinds[p];
        put(&t, "%s %%a%d, ", kind == FROGLET_LLVM_FLOAT ? "double" : kind == FROGLET_LLVM_BOOL ? "i1" : "i64", p);
    }
    put(&t, "ptr %%st)\n");
    put(&t, "  %%code = load ptr, ptr %%st\n  %%failed = icmp ne ptr %%code, null\n");
    put(&t, "  br i1 %%failed, label %%fail, label %%done\ndone:\n");
    if (return_kind == FROGLET_LLVM_INT)
        put(&t, "  store i64 %%r, ptr %%ri\n");
    else if (return_kind == FROGLET_LLVM_BOOL)
        put(&t, "  %%rz = zext i1 %%r to i64\n  store i64 %%rz, ptr %%ri\n");
    else if (return_kind == FROGLET_LLVM_FLOAT)
        put(&t, "  store double %%r, ptr %%rf\n");
    put(&t, "  ret i32 0\nfail:\n  ret i32 1\nmiss:\n  ret i32 2\n}\n");
    if (t.failed) {
        free(t.data);
        return NULL;
    }
    return t.data;
}
