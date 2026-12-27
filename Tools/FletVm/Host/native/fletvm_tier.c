/*
 * FletVm's native tier, the part Froglet cannot write itself (Docs/froglet/tiered-loading.md, "The native tier off
 * .NET"): load the library `frog tier` built for a module (LoadLibrary / dlopen), call one of its entries through its
 * function pointer, unload it, and start `frog tier` in the background and ask whether it has finished. Froglet's
 * extern has no function pointers and no process to start; everything else is in Host/NativeTier.flet.
 *
 * The library's exports are FletModuleTier.cs's (ABI 2): flet_tier_abi, flet_tier_count, flet_tier_entries and
 * flet_tier_release. An entry reads argument k from ints[k] (Int, Bool) or floats[k] (Float) and writes its result
 * to ints[0] or floats[0]; it returns 0, or 1 when the function failed (the machine then runs the call itself).
 *
 * A build is stopped with everything it started (fletvm_tier_stop, fletvm_tier_retire): on Windows it runs in a job
 * object of its own, elsewhere in a process group of its own. A build nobody stops outlives the machine that started
 * it, and fills the cache for the next run. The builds of the process are listed here, so that a page runner stops
 * the build of a page it replaced even when that page's machine went with its world (FrogLight opens each version of
 * a page in a new one), and so that a number is checked before it is used.
 *
 * Version 2 adds the warm frog (fletvm_tier_request, fletvm_tier_warm): one `frog tier --serve` a process, started on
 * the first request and kept, which reads a module and a folder a line. A request is a build like the others for
 * poll, wait, stop and retire; it ends when its folder holds tier.txt (0) or tier.failed (1). When that frog goes away
 * with a request unanswered, the request starts the one-shot command it was given, and later requests are refused
 * (0) once it has gone twice, so that FletVm starts its builds itself as before.
 */
#if defined(__APPLE__) && !defined(_DARWIN_C_SOURCE)
/* F_SETNOSIGPIPE is a Darwin extension. */
#define _DARWIN_C_SOURCE
#endif
#if !defined(_WIN32) && !defined(_XOPEN_SOURCE)
/* POSIX and XSI under -std=c11: kill, clock_gettime, setpriority. */
#define _XOPEN_SOURCE 700
#endif
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#if defined(_WIN32)
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#define FLETVM_TIER_API __declspec(dllexport)
#else
#include <dlfcn.h>
#include <errno.h>
#include <fcntl.h>
#include <pthread.h>
#include <signal.h>
#include <sys/resource.h>
#include <sys/stat.h>
#include <sys/types.h>
#include <sys/wait.h>
#include <time.h>
#include <unistd.h>
#define FLETVM_TIER_API __attribute__((visibility("default")))
#endif

typedef int32_t (*FletTierEntry)(const int64_t *ints, const double *floats, int64_t *int_result, double *float_result);

typedef struct FletVmTierLibrary {
    void *handle;
    int32_t count;
    const FletTierEntry *entries;
    void (*release)(void);
} FletVmTierLibrary;

/* The version of this shim's functions; FletVm checks it before it uses any other. */
FLETVM_TIER_API int64_t fletvm_tier_version(void) {
    return 2;
}

/* Milliseconds from a fixed point (the boot), which only moves forward: when to look at a build, how long it took. */
FLETVM_TIER_API int64_t fletvm_tier_millis(void) {
#if defined(_WIN32)
    return (int64_t)GetTickCount64();
#else
    struct timespec now;
    if (clock_gettime(CLOCK_MONOTONIC, &now) != 0)
        return 0;
    return (int64_t)now.tv_sec * 1000 + (int64_t)(now.tv_nsec / 1000000);
#endif
}

/*
 * Writes one line of FLETVM_TIER_VERBOSE's to the standard error at once: in a library (a page runner) the standard
 * output is buffered when the host's is a pipe, and its lines would only come when the host ends.
 */
FLETVM_TIER_API void fletvm_tier_say(const char *line) {
    if (line == NULL)
        return;
    fputs(line, stderr);
    fputc('\n', stderr);
    fflush(stderr);
}

/* A build this process started; `number` to the machines (its address), until it is polled to its end or stopped. */
typedef struct FletVmTierBuild {
    struct FletVmTierBuild *next;
    /* <folder>/tier.log: whose build it is. */
    char *log_path;
    /* fletvm_tier_millis() when it started. */
    int64_t started;
    /* Its exit code once seen (ended), kept: a POSIX child is reaped once. */
    int ended;
    int64_t code;
    /* A request to the warm frog: done when `folder` holds tier.txt or tier.failed; else `fallback`, the one-shot
     * command, runs it as a process of its own when that frog goes away first. */
    int served;
    char *folder;
    char *fallback;
#if defined(_WIN32)
    HANDLE process;
    /* The job holding it and what it starts; NULL when it could not be put in one (stopping it stops it alone). */
    HANDLE job;
#else
    pid_t pid;
#endif
} FletVmTierBuild;

static FletVmTierBuild *builds = NULL;
#if defined(_WIN32)
static SRWLOCK builds_lock = SRWLOCK_INIT;
#define LOCK_BUILDS() AcquireSRWLockExclusive(&builds_lock)
#define UNLOCK_BUILDS() ReleaseSRWLockExclusive(&builds_lock)
#else
static pthread_mutex_t builds_lock = PTHREAD_MUTEX_INITIALIZER;
#define LOCK_BUILDS() pthread_mutex_lock(&builds_lock)
#define UNLOCK_BUILDS() pthread_mutex_unlock(&builds_lock)
#endif

/* The build behind `number`, or NULL for a number that is spent or never was one. The lock is held. */
static FletVmTierBuild *find_build(int64_t number) {
    for (FletVmTierBuild *build = builds; build != NULL; build = build->next)
        if ((int64_t)(intptr_t)build == number)
            return build;
    return NULL;
}

/* Takes `build` off the list and frees it. The lock is held. */
static void forget_build(FletVmTierBuild *build) {
    for (FletVmTierBuild **link = &builds; *link != NULL; link = &(*link)->next) {
        if (*link == build) {
            *link = build->next;
            break;
        }
    }
#if defined(_WIN32)
    if (build->process != NULL)
        CloseHandle(build->process);
    if (build->job != NULL)
        CloseHandle(build->job);
#endif
    free(build->log_path);
    free(build->folder);
    free(build->fallback);
    free(build);
}

static char *copy_text(const char *text) {
    size_t length = strlen(text);
    char *copy = (char *)malloc(length + 1);
    if (copy != NULL)
        memcpy(copy, text, length + 1);
    return copy;
}

/* `folder` + `name` (a "/name"), or NULL. */
static char *joined(const char *folder, const char *name) {
    size_t folder_length = strlen(folder), name_length = strlen(name);
    char *path = (char *)malloc(folder_length + name_length + 1);
    if (path != NULL) {
        memcpy(path, folder, folder_length);
        memcpy(path + folder_length, name, name_length + 1);
    }
    return path;
}

static int path_exists(const char *folder, const char *name) {
    char *path = joined(folder, name);
    if (path == NULL)
        return 0;
#if defined(_WIN32)
    int exists = GetFileAttributesA(path) != INVALID_FILE_ATTRIBUTES;
#else
    struct stat status;
    int exists = stat(path, &status) == 0;
#endif
    free(path);
    return exists;
}

static void sleep_millis(int millis) {
#if defined(_WIN32)
    Sleep((DWORD)millis);
#else
    struct timespec pause = {0, (long)millis * 1000000L};
    while (nanosleep(&pause, &pause) != 0 && errno == EINTR) {
    }
#endif
}

/* ───── The warm frog: its process and the write end of its standard input; the builds' lock guards them. ───── */
#if defined(_WIN32)
static HANDLE serve_process = NULL;
static HANDLE serve_input = NULL;
#else
static pid_t serve_pid = 0;
static int serve_input = -1;
#endif
/* How many times it went away: from two on, requests are refused. */
static int serve_losses = 0;

/* Closes this side of the warm frog: it reads the end of its input and ends after the build in hand. */
static void serve_drop(void) {
#if defined(_WIN32)
    if (serve_input != NULL)
        CloseHandle(serve_input);
    if (serve_process != NULL)
        CloseHandle(serve_process);
    serve_input = NULL;
    serve_process = NULL;
#else
    if (serve_input >= 0)
        close(serve_input);
    serve_input = -1;
    if (serve_pid > 0) {
        int status = 0;
        waitpid(serve_pid, &status, WNOHANG);
    }
    serve_pid = 0;
#endif
}

/* Whether the warm frog runs; when it has ended, it is dropped and counted as gone. */
static int serve_alive(void) {
#if defined(_WIN32)
    if (serve_process == NULL)
        return 0;
    if (WaitForSingleObject(serve_process, 0) == WAIT_TIMEOUT)
        return 1;
#else
    if (serve_pid <= 0)
        return 0;
    int status = 0;
    pid_t done;
    do {
        done = waitpid(serve_pid, &status, WNOHANG);
    } while (done < 0 && errno == EINTR);
    if (done == 0)
        return 1;
    serve_pid = 0;
#endif
    serve_drop();
    serve_losses++;
    return 0;
}

/* Starts `command` as the warm frog, its output appended to `log_path`: 1 when it started. */
static int serve_start(const char *command, const char *log_path) {
#if defined(_WIN32)
    SECURITY_ATTRIBUTES inherit = {sizeof inherit, NULL, TRUE};
    HANDLE read_end = NULL, write_end = NULL;
    if (!CreatePipe(&read_end, &write_end, &inherit, 0))
        return 0;
    /* Only the read end goes to the child: the write end it inherited would keep its own input open forever. */
    SetHandleInformation(write_end, HANDLE_FLAG_INHERIT, 0);
    HANDLE log = CreateFileA(log_path, FILE_APPEND_DATA, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
        &inherit, OPEN_ALWAYS, FILE_ATTRIBUTE_NORMAL, NULL);
    if (log == INVALID_HANDLE_VALUE) {
        CloseHandle(read_end);
        CloseHandle(write_end);
        return 0;
    }
    STARTUPINFOA startup;
    memset(&startup, 0, sizeof startup);
    startup.cb = sizeof startup;
    startup.dwFlags = STARTF_USESTDHANDLES;
    startup.hStdInput = read_end;
    startup.hStdOutput = log;
    startup.hStdError = log;
    PROCESS_INFORMATION process;
    memset(&process, 0, sizeof process);
    char *line = copy_text(command);
    BOOL started = line != NULL && CreateProcessA(NULL, line, NULL, NULL, TRUE,
        CREATE_NO_WINDOW | BELOW_NORMAL_PRIORITY_CLASS, NULL, NULL, &startup, &process);
    free(line);
    CloseHandle(read_end);
    CloseHandle(log);
    if (!started) {
        CloseHandle(write_end);
        return 0;
    }
    CloseHandle(process.hThread);
    serve_process = process.hProcess;
    serve_input = write_end;
    return 1;
#else
    int ends[2];
    if (pipe(ends) != 0)
        return 0;
    /* Not into the builds and compilers started later: they would hold the warm frog's input open. */
    fcntl(ends[1], F_SETFD, FD_CLOEXEC);
    pid_t child = fork();
    if (child < 0) {
        close(ends[0]);
        close(ends[1]);
        return 0;
    }
    if (child == 0) {
        setpgid(0, 0);
        dup2(ends[0], 0);
        close(ends[0]);
        close(ends[1]);
        int log = open(log_path, O_WRONLY | O_CREAT | O_APPEND, 0644);
        if (log >= 0) {
            dup2(log, 1);
            dup2(log, 2);
            close(log);
        }
        setpriority(PRIO_PROCESS, 0, 10);
        execl("/bin/sh", "sh", "-c", command, (char *)NULL);
        _exit(127);
    }
    setpgid(child, child);
    close(ends[0]);
    serve_pid = child;
    serve_input = ends[1];
    return 1;
#endif
}

/* Writes `text` to the warm frog's input: 1 when all of it went. A frog gone gives no SIGPIPE to the host. */
static int serve_write(const char *text) {
    size_t length = strlen(text), done = 0;
#if defined(_WIN32)
    while (done < length) {
        DWORD wrote = 0;
        if (!WriteFile(serve_input, text + done, (DWORD)(length - done), &wrote, NULL) || wrote == 0)
            return 0;
        done += wrote;
    }
    return 1;
#else
#if defined(__APPLE__)
    /* Darwin has no sigtimedwait. Suppress SIGPIPE only for this writer;
     * leave the embedding application's signal disposition alone. */
    if (fcntl(serve_input, F_SETNOSIGPIPE, 1) < 0)
        return 0;
#else
    sigset_t pipe_signal, previous;
    sigemptyset(&pipe_signal);
    sigaddset(&pipe_signal, SIGPIPE);
    pthread_sigmask(SIG_BLOCK, &pipe_signal, &previous);
#endif
    int ok = 1;
    while (done < length) {
        ssize_t wrote = write(serve_input, text + done, length - done);
        if (wrote < 0 && errno == EINTR)
            continue;
        if (wrote <= 0) {
            ok = 0;
            break;
        }
        done += (size_t)wrote;
    }
#if !defined(__APPLE__)
    if (!ok && errno == EPIPE && !sigismember(&previous, SIGPIPE)) {
        struct timespec none = {0, 0};
        while (sigtimedwait(&pipe_signal, NULL, &none) < 0 && errno == EINTR) {
        }
    }
    pthread_sigmask(SIG_SETMASK, &previous, NULL);
#endif
    return ok;
#endif
}

/* Writes `first`, a tab, `second` and a new line to the warm frog, starting it with `command` when it does not run:
 * 1 when the line went. The lock is held. */
static int serve_send(const char *command, const char *log_path, const char *first, const char *second) {
    size_t first_length = strlen(first), second_length = strlen(second);
    char *line = (char *)malloc(first_length + second_length + 3);
    if (line == NULL)
        return 0;
    memcpy(line, first, first_length);
    line[first_length] = '\t';
    memcpy(line + first_length + 1, second, second_length);
    memcpy(line + first_length + 1 + second_length, "\n", 2);
    int sent = 0;
    for (int attempt = 0; attempt < 2 && !sent && serve_losses < 2; attempt++) {
        if (!serve_alive() && (command == NULL || !serve_start(command, log_path)))
            break;
        sent = serve_write(line);
        if (!sent) {
            serve_drop();
            serve_losses++;
        }
    }
    free(line);
    return sent;
}

static int spawn_build(FletVmTierBuild *build, const char *command, const char *log_path);

/* -1 while a request waits, else 0 or 1 as its folder says; -2 when it now runs as a process of its own (its
 * fallback). `block` waits. The lock is held. */
static int64_t served_code(FletVmTierBuild *build, int block) {
    for (;;) {
        if (path_exists(build->folder, "/tier.txt"))
            return 0;
        if (path_exists(build->folder, "/tier.failed"))
            return 1;
        if (!serve_alive()) {
            if (path_exists(build->folder, "/tier.txt"))
                return 0;
            build->served = 0;
            return build->fallback != NULL && spawn_build(build, build->fallback, build->log_path) ? -2 : 1;
        }
        if (!block)
            return -1;
        sleep_millis(2);
    }
}

/* -1 while `build` runs, else its exit code; `block` waits for it. The lock is held. */
static int64_t exit_code(FletVmTierBuild *build, int block) {
    if (build->ended)
        return build->code;
    if (build->served) {
        int64_t code = served_code(build, block);
        if (code == -1)
            return -1;
        if (code >= 0) {
            build->ended = 1;
            build->code = code;
            return code;
        }
        if (!block)
            return -1;
    }
#if defined(_WIN32)
    if (WaitForSingleObject(build->process, block ? INFINITE : 0) == WAIT_TIMEOUT)
        return -1;
    DWORD code = 1;
    GetExitCodeProcess(build->process, &code);
    build->code = (int64_t)code;
#else
    int status = 0;
    pid_t done;
    do {
        done = waitpid(build->pid, &status, block ? 0 : WNOHANG);
    } while (done < 0 && errno == EINTR);
    if (done == 0)
        return -1;
    build->code = done > 0 && WIFEXITED(status) ? WEXITSTATUS(status) : 1;
#endif
    build->ended = 1;
    return build->code;
}

/* Stops `build` and what it started (a POSIX build is reaped too). The lock is held. */
static void kill_build(FletVmTierBuild *build) {
    if (build->ended)
        return;
    if (build->served) {
        /* The warm frog drops it if it has not begun it; one it builds ends there and only fills the cache. */
        if (serve_alive())
            serve_send(NULL, NULL, "cancel", build->folder);
        build->ended = 1;
        build->code = 1;
        return;
    }
#if defined(_WIN32)
    /* Not waited for: on a loaded machine the end of the processes held a page's reload 20 to 700 ms, and nothing reads
     * the folder of a build stopped before its library was written. */
    if (build->job != NULL)
        TerminateJobObject(build->job, 1);
    else
        TerminateProcess(build->process, 1);
#else
    kill(-build->pid, SIGKILL);
    int status = 0;
    while (waitpid(build->pid, &status, 0) < 0 && errno == EINTR) {
    }
#endif
    build->ended = 1;
    build->code = 1;
}

static void *open_library(const char *path) {
#if defined(_WIN32)
    int length = MultiByteToWideChar(CP_UTF8, 0, path, -1, NULL, 0);
    if (length <= 0)
        return NULL;
    wchar_t *wide = (wchar_t *)malloc(sizeof(wchar_t) * (size_t)length);
    if (wide == NULL)
        return NULL;
    MultiByteToWideChar(CP_UTF8, 0, path, -1, wide, length);
    HMODULE module = LoadLibraryExW(wide, NULL, LOAD_WITH_ALTERED_SEARCH_PATH);
    free(wide);
    return (void *)module;
#else
    return dlopen(path, RTLD_NOW | RTLD_LOCAL);
#endif
}

static void *find_symbol(void *handle, const char *name) {
#if defined(_WIN32)
    return (void *)GetProcAddress((HMODULE)handle, name);
#else
    return dlsym(handle, name);
#endif
}

static void close_library(void *handle) {
#if defined(_WIN32)
    FreeLibrary((HMODULE)handle);
#else
    dlclose(handle);
#endif
}

/* The library at `path`, or NULL when it does not load, lacks an export, or has another ABI than 2. */
FLETVM_TIER_API void *fletvm_tier_open(const char *path) {
    if (path == NULL)
        return NULL;
    void *handle = open_library(path);
    if (handle == NULL)
        return NULL;
    int32_t (*abi)(void) = (int32_t (*)(void))find_symbol(handle, "flet_tier_abi");
    int32_t (*count)(void) = (int32_t (*)(void))find_symbol(handle, "flet_tier_count");
    const FletTierEntry *(*entries)(void) = (const FletTierEntry *(*)(void))find_symbol(handle, "flet_tier_entries");
    void (*release)(void) = (void (*)(void))find_symbol(handle, "flet_tier_release");
    if (abi == NULL || count == NULL || entries == NULL || release == NULL || abi() != 2) {
        close_library(handle);
        return NULL;
    }
    FletVmTierLibrary *library = (FletVmTierLibrary *)calloc(1, sizeof(FletVmTierLibrary));
    if (library == NULL) {
        close_library(handle);
        return NULL;
    }
    library->handle = handle;
    library->count = count();
    library->entries = entries();
    library->release = release;
    return library;
}

/* How many entries the library holds. */
FLETVM_TIER_API int64_t fletvm_tier_count(void *library) {
    return library == NULL ? 0 : ((FletVmTierLibrary *)library)->count;
}

/* Calls entry `index`: 0 with the result in ints[0] or floats[0], 1 when the function failed, 2 for a bad index. */
FLETVM_TIER_API int64_t fletvm_tier_call(void *library, int64_t index, int64_t *ints, double *floats) {
    FletVmTierLibrary *tier = (FletVmTierLibrary *)library;
    if (tier == NULL || index < 0 || index >= tier->count)
        return 2;
    return tier->entries[index](ints, floats, ints, floats);
}

/* Releases the library's runtime, then unloads it. */
FLETVM_TIER_API void fletvm_tier_close(void *library) {
    FletVmTierLibrary *tier = (FletVmTierLibrary *)library;
    if (tier == NULL)
        return;
    tier->release();
    close_library(tier->handle);
    free(tier);
}

/* Creates the folder `path` and its parents: 0 when it exists afterwards. */
FLETVM_TIER_API int64_t fletvm_tier_make_folder(const char *path) {
    if (path == NULL || path[0] == '\0')
        return 1;
    size_t length = strlen(path);
    char *copy = (char *)malloc(length + 1);
    if (copy == NULL)
        return 1;
    memcpy(copy, path, length + 1);
    for (size_t index = 1; index <= length; index++) {
        if (copy[index] != '/' && copy[index] != '\\' && copy[index] != '\0')
            continue;
        char saved = copy[index];
        copy[index] = '\0';
        /* "C:" alone is a drive, not a folder to create. */
        if (!(index == 2 && copy[1] == ':')) {
#if defined(_WIN32)
            CreateDirectoryA(copy, NULL);
#else
            mkdir(copy, 0755);
#endif
        }
        copy[index] = saved;
    }
    free(copy);
#if defined(_WIN32)
    DWORD attributes = GetFileAttributesA(path);
    return attributes != INVALID_FILE_ATTRIBUTES && (attributes & FILE_ATTRIBUTE_DIRECTORY) ? 0 : 1;
#else
    struct stat status;
    return stat(path, &status) == 0 && S_ISDIR(status.st_mode) ? 0 : 1;
#endif
}

/*
 * Starts `command` (a command line: on Windows as CreateProcess reads it, elsewhere run by /bin/sh -c) in the
 * background at a lower priority, its output and errors written to `log_path` (<folder>/tier.log). A number to ask
 * fletvm_tier_poll about, or 0 when it did not start.
 */
FLETVM_TIER_API int64_t fletvm_tier_start(const char *command, const char *log_path) {
    if (command == NULL || log_path == NULL)
        return 0;
    FletVmTierBuild *build = (FletVmTierBuild *)calloc(1, sizeof(FletVmTierBuild));
    char *log_copy = copy_text(log_path);
    if (build == NULL || log_copy == NULL) {
        free(build);
        free(log_copy);
        return 0;
    }
    build->log_path = log_copy;
    build->started = fletvm_tier_millis();
    if (!spawn_build(build, command, log_path)) {
        free(log_copy);
        free(build);
        return 0;
    }
    LOCK_BUILDS();
    build->next = builds;
    builds = build;
    UNLOCK_BUILDS();
    return (int64_t)(intptr_t)build;
}

/*
 * Hands the build of `folder` from `file` to the warm frog (`serve_command`, its output appended to `serve_log`),
 * starting it when it does not run; `fallback` is the one-shot command that builds it when that frog goes away
 * first. A number for poll, wait, stop and retire, as fletvm_tier_start's, or 0 when the warm frog cannot take it.
 */
FLETVM_TIER_API int64_t fletvm_tier_request(const char *serve_command, const char *serve_log, const char *folder,
    const char *file, const char *fallback) {
    if (serve_command == NULL || serve_log == NULL || folder == NULL || file == NULL || fallback == NULL)
        return 0;
    FletVmTierBuild *build = (FletVmTierBuild *)calloc(1, sizeof(FletVmTierBuild));
    if (build == NULL)
        return 0;
    build->log_path = joined(folder, "/tier.log");
    build->folder = copy_text(folder);
    build->fallback = copy_text(fallback);
    build->served = 1;
    build->started = fletvm_tier_millis();
    LOCK_BUILDS();
    int sent = build->log_path != NULL && build->folder != NULL && build->fallback != NULL &&
        serve_send(serve_command, serve_log, file, folder);
    if (sent) {
        build->next = builds;
        builds = build;
    }
    UNLOCK_BUILDS();
    if (!sent) {
        free(build->log_path);
        free(build->folder);
        free(build->fallback);
        free(build);
        return 0;
    }
    return (int64_t)(intptr_t)build;
}

/* Starts the warm frog when it does not run and has it read `file` (no build): its first request then finds .NET's
 * code compiled. 0 when the line went. */
FLETVM_TIER_API int64_t fletvm_tier_warm(const char *serve_command, const char *serve_log, const char *file) {
    if (serve_command == NULL || serve_log == NULL || file == NULL)
        return 1;
    LOCK_BUILDS();
    int sent = serve_send(serve_command, serve_log, "warm", file);
    UNLOCK_BUILDS();
    return sent ? 0 : 1;
}

/* Starts `command` for `build`, its output to `log_path`: 1 when it started. */
static int spawn_build(FletVmTierBuild *build, const char *command, const char *log_path) {
#if defined(_WIN32)
    SECURITY_ATTRIBUTES inherit = {sizeof inherit, NULL, TRUE};
    /* Shared for writing too: a build stopped a moment ago for the same folder may still be ending, its log open. */
    HANDLE log = CreateFileA(log_path, GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, &inherit,
        CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, NULL);
    if (log == INVALID_HANDLE_VALUE)
        return 0;
    STARTUPINFOA startup;
    memset(&startup, 0, sizeof startup);
    startup.cb = sizeof startup;
    startup.dwFlags = STARTF_USESTDHANDLES;
    startup.hStdInput = NULL;
    startup.hStdOutput = log;
    startup.hStdError = log;
    PROCESS_INFORMATION process;
    memset(&process, 0, sizeof process);
    size_t length = strlen(command);
    char *line = (char *)malloc(length + 1);
    if (line == NULL) {
        CloseHandle(log);
        return 0;
    }
    memcpy(line, command, length + 1);
    /* Suspended until it is in its job, so that nothing it starts escapes the job. */
    BOOL started = CreateProcessA(NULL, line, NULL, NULL, TRUE,
        CREATE_NO_WINDOW | BELOW_NORMAL_PRIORITY_CLASS | CREATE_SUSPENDED, NULL, NULL, &startup, &process);
    free(line);
    CloseHandle(log);
    if (!started)
        return 0;
    build->process = process.hProcess;
    build->job = CreateJobObjectA(NULL, NULL);
    if (build->job != NULL && !AssignProcessToJobObject(build->job, process.hProcess)) {
        CloseHandle(build->job);
        build->job = NULL;
    }
    ResumeThread(process.hThread);
    CloseHandle(process.hThread);
#else
    pid_t child = fork();
    if (child < 0)
        return 0;
    if (child == 0) {
        /* A group of its own: a stop ends the compiler it starts with it. */
        setpgid(0, 0);
        int log = open(log_path, O_WRONLY | O_CREAT | O_TRUNC, 0644);
        if (log >= 0) {
            dup2(log, 1);
            dup2(log, 2);
            close(log);
        }
        setpriority(PRIO_PROCESS, 0, 10);
        execl("/bin/sh", "sh", "-c", command, (char *)NULL);
        _exit(127);
    }
    /* Also from this side: a stop that comes before the child ran setpgid still finds its group. */
    setpgid(child, child);
    build->pid = child;
#endif
    return 1;
}

/* -1 while the build runs, else its exit code (1 for a spent number); once it answered the code, the number is spent. */
FLETVM_TIER_API int64_t fletvm_tier_poll(int64_t process) {
    LOCK_BUILDS();
    FletVmTierBuild *build = find_build(process);
    int64_t code = build == NULL ? 1 : exit_code(build, 0);
    if (build != NULL && code >= 0)
        forget_build(build);
    UNLOCK_BUILDS();
    return code;
}

/* Waits for the build: its exit code (1 for a spent number). The number is then spent. */
FLETVM_TIER_API int64_t fletvm_tier_wait(int64_t process) {
    LOCK_BUILDS();
    FletVmTierBuild *build = find_build(process);
    int64_t code = 1;
    if (build != NULL) {
        code = exit_code(build, 1);
        forget_build(build);
    }
    UNLOCK_BUILDS();
    return code;
}

/* Stops the build and what it started (the C compiler): 0, or 1 for a spent number. */
FLETVM_TIER_API int64_t fletvm_tier_stop(int64_t process) {
    LOCK_BUILDS();
    FletVmTierBuild *build = find_build(process);
    if (build != NULL) {
        kill_build(build);
        forget_build(build);
    }
    UNLOCK_BUILDS();
    return build == NULL ? 1 : 0;
}

/* When the build started (fletvm_tier_millis), or 0 for a spent number. */
FLETVM_TIER_API int64_t fletvm_tier_started(int64_t process) {
    LOCK_BUILDS();
    FletVmTierBuild *build = find_build(process);
    int64_t started = build == NULL ? 0 : build->started;
    UNLOCK_BUILDS();
    return started;
}

/*
 * For a page runner opening a page whose library goes to `folder` ("" when it has none): stops every build of this
 * process for another folder (pages it replaced), and answers the build for `folder`, running or ended and not yet
 * polled, which the new page's machine takes over; else 0. With `verbose`, a #fletvm-tier line for each build stopped.
 */
FLETVM_TIER_API int64_t fletvm_tier_retire(const char *folder, int64_t verbose) {
    static const char log_name[] = "/tier.log";
    size_t folder_length = folder == NULL ? 0 : strlen(folder);
    int64_t kept = 0;
    LOCK_BUILDS();
    FletVmTierBuild *build = builds;
    while (build != NULL) {
        FletVmTierBuild *next = build->next;
        size_t log_length = strlen(build->log_path);
        int same = folder_length > 0 && log_length == folder_length + sizeof log_name - 1 &&
            memcmp(build->log_path, folder, folder_length) == 0 &&
            strcmp(build->log_path + folder_length, log_name) == 0;
        if (same && kept == 0) {
            kept = (int64_t)(intptr_t)build;
        } else if (!same) {
            if (exit_code(build, 0) < 0) {
                kill_build(build);
                if (verbose) {
                    char line[1024];
                    int stem = log_length >= sizeof log_name - 1 ? (int)(log_length - (sizeof log_name - 1)) : (int)log_length;
                    snprintf(line, sizeof line, "#fletvm-tier stale build stopped after %lld ms (%.*s)",
                        (long long)(fletvm_tier_millis() - build->started), stem, build->log_path);
                    fletvm_tier_say(line);
                }
            }
            forget_build(build);
        }
        build = next;
    }
    UNLOCK_BUILDS();
    return kept;
}
