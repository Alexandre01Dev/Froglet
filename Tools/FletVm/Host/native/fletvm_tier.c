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
 * A build is stopped with everything it started (fletvm_tier_stop): a page runner stops the build of a bytecode a
 * newer one replaced. On Windows the build runs in a job object of its own, elsewhere in a process group of its own;
 * a build nobody stops outlives the machine that started it, and fills the cache for the next run.
 */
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
    return 1;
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

#if defined(_WIN32)
/* A build started on Windows: its process, and the job that holds it and every process it starts (NULL when the
 * process could not be put in one: stopping it then stops the process alone). */
typedef struct FletVmTierBuild {
    HANDLE process;
    HANDLE job;
} FletVmTierBuild;

static void end_build(FletVmTierBuild *build) {
    CloseHandle(build->process);
    if (build->job != NULL)
        CloseHandle(build->job);
    free(build);
}
#endif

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
 * background at a lower priority, its output and errors written to `log_path`. A number to ask fletvm_tier_poll
 * about, or 0 when it did not start.
 */
FLETVM_TIER_API int64_t fletvm_tier_start(const char *command, const char *log_path) {
    if (command == NULL || log_path == NULL)
        return 0;
#if defined(_WIN32)
    SECURITY_ATTRIBUTES inherit = {sizeof inherit, NULL, TRUE};
    HANDLE log = CreateFileA(log_path, GENERIC_WRITE, FILE_SHARE_READ, &inherit, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, NULL);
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
    FletVmTierBuild *build = (FletVmTierBuild *)calloc(1, sizeof(FletVmTierBuild));
    if (build == NULL) {
        free(line);
        CloseHandle(log);
        return 0;
    }
    /* Suspended until it is in its job, so that nothing it starts escapes the job. */
    BOOL started = CreateProcessA(NULL, line, NULL, NULL, TRUE,
        CREATE_NO_WINDOW | BELOW_NORMAL_PRIORITY_CLASS | CREATE_SUSPENDED, NULL, NULL, &startup, &process);
    free(line);
    CloseHandle(log);
    if (!started) {
        free(build);
        return 0;
    }
    build->process = process.hProcess;
    build->job = CreateJobObjectA(NULL, NULL);
    if (build->job != NULL && !AssignProcessToJobObject(build->job, process.hProcess)) {
        CloseHandle(build->job);
        build->job = NULL;
    }
    ResumeThread(process.hThread);
    CloseHandle(process.hThread);
    return (int64_t)(intptr_t)build;
#else
    pid_t child = fork();
    if (child < 0)
        return 0;
    if (child == 0) {
        /* A group of its own: fletvm_tier_stop stops the compiler it starts with it. */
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
    return (int64_t)child;
#endif
}

/* -1 while the process started by fletvm_tier_start runs, else its exit code (asked once: the number is then spent). */
FLETVM_TIER_API int64_t fletvm_tier_poll(int64_t process) {
    if (process == 0)
        return 1;
#if defined(_WIN32)
    FletVmTierBuild *build = (FletVmTierBuild *)(intptr_t)process;
    if (WaitForSingleObject(build->process, 0) == WAIT_TIMEOUT)
        return -1;
    DWORD code = 1;
    GetExitCodeProcess(build->process, &code);
    end_build(build);
    return (int64_t)code;
#else
    int status = 0;
    pid_t done = waitpid((pid_t)process, &status, WNOHANG);
    if (done == 0)
        return -1;
    if (done < 0)
        return 1;
    return WIFEXITED(status) ? WEXITSTATUS(status) : 1;
#endif
}

/* Waits for the process started by fletvm_tier_start: its exit code. */
FLETVM_TIER_API int64_t fletvm_tier_wait(int64_t process) {
    if (process == 0)
        return 1;
#if defined(_WIN32)
    FletVmTierBuild *build = (FletVmTierBuild *)(intptr_t)process;
    WaitForSingleObject(build->process, INFINITE);
    DWORD code = 1;
    GetExitCodeProcess(build->process, &code);
    end_build(build);
    return (int64_t)code;
#else
    int status = 0;
    while (waitpid((pid_t)process, &status, 0) < 0) {
        if (errno != EINTR)
            return 1;
    }
    return WIFEXITED(status) ? WEXITSTATUS(status) : 1;
#endif
}

/*
 * Stops the process started by fletvm_tier_start and what it started (the C compiler), then waits for it: 0 once it
 * is gone, 1 when `process` is not one. The number is then spent, as after a poll that answered its exit code.
 */
FLETVM_TIER_API int64_t fletvm_tier_stop(int64_t process) {
    if (process == 0)
        return 1;
#if defined(_WIN32)
    FletVmTierBuild *build = (FletVmTierBuild *)(intptr_t)process;
    if (build->job != NULL)
        TerminateJobObject(build->job, 1);
    else
        TerminateProcess(build->process, 1);
    WaitForSingleObject(build->process, 5000);
    end_build(build);
    return 0;
#else
    kill(-(pid_t)process, SIGKILL);
    int status = 0;
    while (waitpid((pid_t)process, &status, 0) < 0) {
        if (errno != EINTR)
            return 1;
    }
    return 0;
#endif
}
