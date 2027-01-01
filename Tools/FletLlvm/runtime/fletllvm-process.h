/* Process support for the standalone LLVM toolchain. CLI, filesystem and
 * environment operations use the shared native runtime directly. */
#if defined(_WIN32)
#include <windows.h>
#else
#include <errno.h>
#include <fcntl.h>
#include <poll.h>
#include <sys/stat.h>
#include <sys/wait.h>
#include <time.h>
#include <unistd.h>
#if defined(__APPLE__)
#include <libproc.h>
#else
#include <dirent.h>
#endif
#endif

static void fletllvm_fail_saying(FrogletStatus *status, const char *code, const char *format, ...);

#define FROGLET_OS_MAX_READ_BYTES ((size_t)64u * 1024u * 1024u)

/* Whether the program is held to its project.pad (fletllvm_program_grants): the programs it starts then run as
 * FROGLET_SPEC.md says of std.process, for 30 seconds at most, with 1 MiB of text on each output, no input, and nothing
 * shown. One that is not, frog itself or a command-line tool (RuntimeGrants.flet), waits for as long as they take and
 * lends them its terminal when it only asks for their exit code. */
static bool froglet_os_programs_held;
#define FROGLET_OS_HELD_MILLISECONDS 30000
#define FROGLET_OS_HELD_UNITS ((int64_t)1 << 20)
/* How long what a program left running may still write once it has ended. */
#define FROGLET_OS_LEFT_MILLISECONDS 5000

/* What a program wrote on one of its outputs, in UTF-8; `units` is its length as a String. */
typedef struct FrogletHeard {
    uint8_t *bytes;
    size_t length, room;
    int64_t units;
    bool exceeded;
} FrogletHeard;

typedef struct FrogletOutcome {
    FrogletHeard output, error;
    int64_t code;
    bool late; /* still running at the end of its time */
} FrogletOutcome;

static void froglet_os_hear(FrogletHeard *heard, const uint8_t *bytes, size_t length) {
    int64_t limit = froglet_os_programs_held ? FROGLET_OS_HELD_UNITS : (int64_t)FROGLET_OS_MAX_READ_BYTES;
    if (heard->exceeded)
        return;
    for (size_t i = 0; i < length; i++)
        heard->units += (bytes[i] & 0xC0u) != 0x80u ? 1 + (bytes[i] >= 0xF0u) : 0;
    if (heard->length + length > heard->room) {
        size_t room = heard->room == 0 ? 8192 : heard->room * 2;
        while (room < heard->length + length)
            room *= 2;
        uint8_t *grown = heard->units <= limit ? (uint8_t *)realloc(heard->bytes, room) : NULL;
        if (grown == NULL) {
            heard->exceeded = true;
            return;
        }
        heard->bytes = grown;
        heard->room = room;
    }
    memcpy(heard->bytes + heard->length, bytes, length);
    heard->length += length;
    heard->exceeded = heard->units > limit;
}

static bool froglet_os_string_has_nul(const FrogletString *text) {
    if (!text->wide) {
        const uint8_t *bytes = froglet_text_bytes(text);
        return memchr(bytes, 0, (size_t)text->length) != NULL;
    }
    const uint16_t *units = froglet_text_wide_units(text);
    for (int64_t i = 0; i < text->length; i++) {
        if (units[i] == 0)
            return true;
    }
    return false;
}

static char *froglet_os_program_name(FrogletValue program, FrogletStatus *status) {
    if (program.kind != FROGLET_STRING) {
        froglet_fail(status, "FLET3002", "A program is a non-empty String without NUL characters.");
        return NULL;
    }
    const FrogletString *text = froglet_as_text(program);
    if (text->length == 0 || froglet_os_string_has_nul(text)) {
        froglet_fail(status, "FLET3002", "A program is a non-empty String without NUL characters.");
        return NULL;
    }
    char *cstr = froglet_text_to_cstr(text);
    if (cstr == NULL) {
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "Out of memory starting process.");
        return NULL;
    }
    return cstr;
}

#if defined(_WIN32)
static wchar_t *froglet_win_to_wide(const char *utf8) {
    int needed = MultiByteToWideChar(CP_UTF8, 0, utf8, -1, NULL, 0);
    if (needed <= 0)
        return NULL;
    wchar_t *wide = (wchar_t *)malloc((size_t)needed * sizeof(wchar_t));
    if (wide == NULL)
        return NULL;
    if (MultiByteToWideChar(CP_UTF8, 0, utf8, -1, wide, needed) <= 0) {
        free(wide);
        return NULL;
    }
    return wide;
}

#endif

#if defined(_WIN32)
typedef struct FrogletWinBuf {
    wchar_t *data;
    size_t len;
    size_t cap;
} FrogletWinBuf;

static bool froglet_win_buf_push(FrogletWinBuf *b, wchar_t ch) {
    if (b->len + 2 >= b->cap) {
        size_t ncap = b->cap == 0 ? 128 : b->cap * 2;
        wchar_t *g = (wchar_t *)realloc(b->data, ncap * sizeof(wchar_t));
        if (g == NULL)
            return false;
        b->data = g;
        b->cap = ncap;
    }
    b->data[b->len++] = ch;
    b->data[b->len] = 0;
    return true;
}

static bool froglet_win_buf_append_quoted(FrogletWinBuf *b, const wchar_t *arg) {
    if (b->len > 0 && !froglet_win_buf_push(b, L' '))
        return false;
    bool need_quotes = arg[0] == 0;
    for (const wchar_t *p = arg; *p != 0 && !need_quotes; p++) {
        if (*p == L' ' || *p == L'\t' || *p == L'"')
            need_quotes = true;
    }
    if (!need_quotes) {
        for (const wchar_t *p = arg; *p != 0; p++) {
            if (!froglet_win_buf_push(b, *p))
                return false;
        }
        return true;
    }
    if (!froglet_win_buf_push(b, L'"'))
        return false;
    size_t slashes = 0;
    for (const wchar_t *p = arg; *p != 0; p++) {
        if (*p == L'\\') {
            slashes++;
        } else if (*p == L'"') {
            for (size_t s = 0; s < slashes * 2 + 1; s++) {
                if (!froglet_win_buf_push(b, L'\\'))
                    return false;
            }
            if (!froglet_win_buf_push(b, L'"'))
                return false;
            slashes = 0;
        } else {
            for (size_t s = 0; s < slashes; s++) {
                if (!froglet_win_buf_push(b, L'\\'))
                    return false;
            }
            slashes = 0;
            if (!froglet_win_buf_push(b, *p))
                return false;
        }
    }
    for (size_t s = 0; s < slashes * 2; s++) {
        if (!froglet_win_buf_push(b, L'\\'))
            return false;
    }
    return froglet_win_buf_push(b, L'"');
}

/* The command line of a program. cmd reads what follows its /s /c by rules of its own, where a \" ends nothing: that one
 * argument, the last, is a line its caller wrote for cmd, and goes as it is. */
static bool froglet_win_command_line(FrogletWinBuf *b, char **argv, int argc) {
    const char *name = argv[0];
    for (const char *p = argv[0]; *p != 0; p++) {
        if (*p == '\\' || *p == '/' || *p == ':')
            name = p + 1;
    }
    bool line = argc > 3 && (_stricmp(name, "cmd") == 0 || _stricmp(name, "cmd.exe") == 0) &&
        _stricmp(argv[argc - 3], "/s") == 0 && _stricmp(argv[argc - 2], "/c") == 0;
    for (int i = 0; i < argc; i++) {
        wchar_t *word = froglet_win_to_wide(argv[i]);
        bool ok = word != NULL;
        if (ok && line && i == argc - 1) {
            ok = froglet_win_buf_push(b, L' ');
            for (const wchar_t *p = word; *p != 0 && ok; p++)
                ok = froglet_win_buf_push(b, *p);
        } else if (ok) {
            ok = froglet_win_buf_append_quoted(b, word);
        }
        free(word);
        if (!ok)
            return false;
    }
    return true;
}

typedef struct FrogletPipeDrain {
    HANDLE pipe;
    FrogletHeard *heard;
} FrogletPipeDrain;

static DWORD WINAPI froglet_win_drain_pipe(LPVOID param) {
    FrogletPipeDrain *d = (FrogletPipeDrain *)param;
    uint8_t chunk[8192];
    DWORD got = 0;
    while (ReadFile(d->pipe, chunk, sizeof chunk, &got, NULL) && got > 0)
        froglet_os_hear(d->heard, chunk, got);
    return 0;
}

/* A text of the system in UTF-8, on the heap, without the line breaks at its end. */
static char *froglet_win_said(const wchar_t *wide) {
    int length = (int)wcslen(wide);
    while (length > 0 && wide[length - 1] <= L' ')
        length--;
    int needed = WideCharToMultiByte(CP_UTF8, 0, wide, length, NULL, 0, NULL, NULL);
    char *text = (char *)malloc((size_t)needed + 1);
    if (text != NULL) {
        WideCharToMultiByte(CP_UTF8, 0, wide, length, text, needed, NULL, NULL);
        text[needed] = 0;
    }
    return text;
}

#endif

static char **froglet_os_collect_argv(FrogletValue program_val, FrogletValue args_val, bool has_args,
        int *out_argc, FrogletStatus *status) {
    char *prog = froglet_os_program_name(program_val, status);
    if (prog == NULL)
        return NULL;
    int64_t arg_count = 0;
    const FrogletList *list = NULL;
    if (has_args) {
        if (args_val.kind != FROGLET_LIST) {
            free(prog);
            froglet_fail(status, "FLET3002", "The arguments of a program are a List<String>.");
            return NULL;
        }
        list = froglet_as_list(args_val);
        arg_count = list->count;
    }
    char **argv = (char **)malloc(((size_t)arg_count + 2u) * sizeof(char *));
    if (argv == NULL) {
        free(prog);
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "Out of memory starting process.");
        return NULL;
    }
    argv[0] = prog;
    for (int64_t i = 0; i < arg_count; i++) {
        FrogletValue argument = list->definition->holds_references ? froglet_list_lent(list, i) : froglet_null();
        if (argument.kind != FROGLET_STRING || froglet_os_string_has_nul(froglet_as_text(argument))) {
            for (int64_t j = 0; j <= i; j++) free(argv[j]);
            free(argv);
            froglet_fail(status, "FLET3002", "Each argument of a program is a String without NUL characters.");
            return NULL;
        }
        argv[i + 1] = froglet_text_to_cstr(froglet_as_text(argument));
        if (argv[i + 1] == NULL) {
            for (int64_t j = 0; j <= i; j++) free(argv[j]);
            free(argv);
            froglet_fail(status, FROGLET_OUT_OF_MEMORY, "Out of memory starting process.");
            return NULL;
        }
    }
    argv[arg_count + 1] = NULL;
    *out_argc = (int)(arg_count + 1);
    return argv;
}

#if !defined(_WIN32) && !defined(__wasm__)
#include <pthread.h>
#include <signal.h>
#include <stdatomic.h>

/* A program told to stop (SIGTERM, SIGHUP, SIGINT) while it waits for one it started passes the word on, lets it end, then
 * ends of the same signal: `frog run` and the program it runs stop as one. What a terminal's Ctrl+C says, both hear it, so
 * it is not said twice. When the one it started stopped in its own way, as a server does, and says all is well, so it is
 * here too: the wait ends as any other, and the signal has been answered (a shell does the same with Ctrl+C). A signal the
 * program itself handles or ignores is left alone. */
#define FROGLET_OS_WAITS 64
static const int froglet_os_told_by[] = { SIGTERM, SIGHUP, SIGINT };
static pthread_mutex_t froglet_os_waits_lock = PTHREAD_MUTEX_INITIALIZER;
static struct sigaction froglet_os_before[3];
static bool froglet_os_taken[3];
static int froglet_os_waits;
static bool froglet_os_obeys;
static _Atomic pid_t froglet_os_waited[FROGLET_OS_WAITS];
static _Atomic int froglet_os_told;

static void froglet_os_pass_on(int signal_number, siginfo_t *info, void *context) {
    (void)context;
    int before = errno;
    atomic_store(&froglet_os_told, signal_number);
    if (signal_number != SIGINT || (info != NULL && info->si_pid > 0)) {
        for (int i = 0; i < FROGLET_OS_WAITS; i++) {
            pid_t pid = atomic_load(&froglet_os_waited[i]);
            if (pid > 0)
                kill(pid, signal_number);
        }
    }
    errno = before;
}

static void froglet_os_wait_begins(void) {
    pthread_mutex_lock(&froglet_os_waits_lock);
    if (froglet_os_waits++ == 0) {
        for (int i = 0; i < 3; i++) {
            struct sigaction told;
            memset(&told, 0, sizeof told);
            told.sa_sigaction = froglet_os_pass_on;
            told.sa_flags = SA_SIGINFO | SA_RESTART;
            sigemptyset(&told.sa_mask);
            froglet_os_taken[i] = sigaction(froglet_os_told_by[i], NULL, &froglet_os_before[i]) == 0 &&
                !(froglet_os_before[i].sa_flags & SA_SIGINFO) && froglet_os_before[i].sa_handler == SIG_DFL &&
                sigaction(froglet_os_told_by[i], &told, NULL) == 0;
        }
    }
    pthread_mutex_unlock(&froglet_os_waits_lock);
}

static void froglet_os_wait_for(pid_t pid) {
    for (int i = 0; i < FROGLET_OS_WAITS; i++) {
        pid_t none = 0;
        if (atomic_compare_exchange_strong(&froglet_os_waited[i], &none, pid))
            break;
    }
    int told = atomic_load(&froglet_os_told);
    if (told != 0)
        kill(pid, told);
}

/* `pid` ended with `wstatus`, or no program was started (-1). */
static void froglet_os_wait_over(pid_t pid, int wstatus) {
    if (pid > 0) {
        for (int i = 0; i < FROGLET_OS_WAITS; i++) {
            pid_t mine = pid;
            if (atomic_compare_exchange_strong(&froglet_os_waited[i], &mine, 0))
                break;
        }
    }
    pthread_mutex_lock(&froglet_os_waits_lock);
    froglet_os_obeys |= pid <= 0 || !WIFEXITED(wstatus) || WEXITSTATUS(wstatus) != 0;
    if (--froglet_os_waits == 0) {
        for (int i = 0; i < 3; i++) {
            if (froglet_os_taken[i])
                sigaction(froglet_os_told_by[i], &froglet_os_before[i], NULL);
        }
        int told = atomic_exchange(&froglet_os_told, 0);
        bool obeys = froglet_os_obeys;
        froglet_os_obeys = false;
        if (told != 0 && obeys) {
            fflush(NULL);
            raise(told);
        }
    }
    pthread_mutex_unlock(&froglet_os_waits_lock);
}

/* `pid`'s end as waitpid says it; -1 when no program was started. */
static int froglet_os_wait_ends(pid_t pid) {
    int wstatus = 0;
    if (pid > 0)
        while (waitpid(pid, &wstatus, 0) < 0 && errno == EINTR) {}
    froglet_os_wait_over(pid, wstatus);
    return wstatus;
}
#endif

#if defined(_WIN32)
/* Runs a program to its end, or to that of its time, and hears what it writes; false, the reason in `why` on the heap,
 * when it cannot be started. */
static bool froglet_os_hear_program(char **argv, int argc, FrogletOutcome *outcome, char **why) {
    FrogletWinBuf cmd = { NULL, 0, 0 };
    bool ok = froglet_win_command_line(&cmd, argv, argc);
    SECURITY_ATTRIBUTES sa = { sizeof sa, NULL, TRUE };
    HANDLE out_read = NULL, out_write = NULL, err_read = NULL, err_write = NULL;
    HANDLE none = froglet_os_programs_held
        ? CreateFileW(L"NUL", GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE, &sa, OPEN_EXISTING, 0, NULL) : NULL;
    ok = ok && cmd.data != NULL && CreatePipe(&out_read, &out_write, &sa, 0) && CreatePipe(&err_read, &err_write, &sa, 0);
    PROCESS_INFORMATION pi;
    memset(&pi, 0, sizeof pi);
    if (ok) {
        SetHandleInformation(out_read, HANDLE_FLAG_INHERIT, 0);
        SetHandleInformation(err_read, HANDLE_FLAG_INHERIT, 0);
        STARTUPINFOW si;
        memset(&si, 0, sizeof si);
        si.cb = sizeof si;
        si.dwFlags = STARTF_USESTDHANDLES;
        si.hStdOutput = out_write;
        si.hStdError = err_write;
        si.hStdInput = froglet_os_programs_held ? none : GetStdHandle(STD_INPUT_HANDLE);
        ok = CreateProcessW(NULL, cmd.data, NULL, NULL, TRUE, CREATE_NO_WINDOW | CREATE_SUSPENDED, NULL, NULL, &si, &pi);
    }
    if (!ok) {
        wchar_t said[1024] = L"";
        FormatMessageW(FORMAT_MESSAGE_FROM_SYSTEM | FORMAT_MESSAGE_IGNORE_INSERTS, NULL, GetLastError(), 0, said, 1024, NULL);
        *why = froglet_win_said(said);
    }
    free(cmd.data);
    if (out_write != NULL)
        CloseHandle(out_write);
    if (err_write != NULL)
        CloseHandle(err_write);
    if (none != NULL && none != INVALID_HANDLE_VALUE)
        CloseHandle(none);
    if (ok) {
        /* What the program starts is of its job, and stops with it. */
        HANDLE job = CreateJobObjectW(NULL, NULL);
        bool jobbed = job != NULL && AssignProcessToJobObject(job, pi.hProcess);
        FrogletPipeDrain drains[2] = { { out_read, &outcome->output }, { err_read, &outcome->error } };
        HANDLE threads[2];
        for (int i = 0; i < 2; i++)
            threads[i] = CreateThread(NULL, 0, froglet_win_drain_pipe, &drains[i], 0, NULL);
        ResumeThread(pi.hThread);
        if (WaitForSingleObject(pi.hProcess, froglet_os_programs_held ? FROGLET_OS_HELD_MILLISECONDS : INFINITE) != WAIT_OBJECT_0) {
            outcome->late = true;
            if (!jobbed || !TerminateJobObject(job, 1))
                TerminateProcess(pi.hProcess, 1);
        }
        for (int i = 0; i < 2; i++) {
            if (threads[i] == NULL)
                continue;
            DWORD patience = outcome->late ? 0 : FROGLET_OS_LEFT_MILLISECONDS;
            while (WaitForSingleObject(threads[i], patience) == WAIT_TIMEOUT) {
                CancelSynchronousIo(threads[i]);
                patience = 10;
            }
            CloseHandle(threads[i]);
        }
        DWORD exit_code = 0;
        GetExitCodeProcess(pi.hProcess, &exit_code);
        outcome->code = (int64_t)(int32_t)exit_code;
        CloseHandle(pi.hProcess);
        CloseHandle(pi.hThread);
        if (job != NULL)
            CloseHandle(job);
    }
    if (out_read != NULL)
        CloseHandle(out_read);
    if (err_read != NULL)
        CloseHandle(err_read);
    return ok;
}

static char *froglet_os_folder(void) {
    wchar_t folder[MAX_PATH + 1];
    DWORD length = GetCurrentDirectoryW(MAX_PATH + 1, folder);
    return length > 0 && length <= MAX_PATH ? froglet_win_said(folder) : NULL;
}

static bool froglet_os_is_beside(const char *program) {
    (void)program;
    return false;
}
#else
static int64_t froglet_os_milliseconds(void) {
    struct timespec now;
    clock_gettime(CLOCK_MONOTONIC, &now);
    return (int64_t)now.tv_sec * 1000 + now.tv_nsec / 1000000;
}

/* The programs `pid` started that still run, `room` of them at most. */
static int froglet_os_children(pid_t pid, pid_t *children, int room) {
#if defined(__APPLE__)
    int count = proc_listchildpids(pid, children, room * (int)sizeof *children);
    return count < 0 ? 0 : count < room ? count : room;
#else
    int count = 0;
    DIR *all = opendir("/proc");
    struct dirent *one;
    while (all != NULL && count < room && (one = readdir(all)) != NULL) {
        char path[64], stat[512];
        long id = strtol(one->d_name, NULL, 10);
        if (id <= 0)
            continue;
        snprintf(path, sizeof path, "/proc/%ld/stat", id);
        int file = open(path, O_RDONLY | O_CLOEXEC);
        ssize_t length = file >= 0 ? read(file, stat, sizeof stat - 1) : -1;
        if (file >= 0)
            close(file);
        stat[length > 0 ? length : 0] = 0;
        /* "id (name) state parent ...": the name may hold anything. */
        const char *after = strrchr(stat, ')');
        if (after != NULL && strlen(after) > 4 && strtol(after + 4, NULL, 10) == (long)pid)
            children[count++] = (pid_t)id;
    }
    if (all != NULL)
        closedir(all);
    return count;
#endif
}

/* Stops a program and all it started: held still first, so that it starts no other meanwhile. */
static void froglet_os_stop_tree(pid_t pid) {
    pid_t children[128];
    kill(pid, SIGSTOP);
    int count = froglet_os_children(pid, children, 128);
    kill(pid, SIGKILL);
    for (int i = 0; i < count; i++)
        froglet_os_stop_tree(children[i]);
}

/* The file of a program, on the heap: a path as it is, a name in the folders of PATH; NULL when none has it. */
static char *froglet_os_find_program(const char *name) {
    const char *folders = strchr(name, '/') == NULL ? getenv("PATH") : NULL;
    if (folders == NULL)
        folders = strchr(name, '/') == NULL ? "/usr/bin:/bin" : NULL;
    if (folders == NULL)
        return strdup(name);
    while (*folders != 0) {
        size_t length = strcspn(folders, ":");
        char *path = length > 0 ? (char *)malloc(length + strlen(name) + 2) : NULL;
        if (path != NULL) {
            struct stat facts;
            memcpy(path, folders, length);
            path[length] = '/';
            strcpy(path + length + 1, name);
            if (stat(path, &facts) == 0 && S_ISREG(facts.st_mode) && access(path, X_OK) == 0)
                return path;
            free(path);
        }
        folders += length + (folders[length] == ':');
    }
    return NULL;
}

static bool froglet_os_pipe(int ends[2]) {
    if (pipe(ends) != 0)
        return false;
    fcntl(ends[0], F_SETFD, FD_CLOEXEC);
    fcntl(ends[1], F_SETFD, FD_CLOEXEC);
    return true;
}

/* Hears a started program until it has ended and its outputs are closed; gives its end as waitpid says it. */
static int froglet_os_listen(pid_t pid, int output, int error, FrogletOutcome *outcome) {
    struct pollfd heard[2] = { { output, POLLIN, 0 }, { error, POLLIN, 0 } };
    FrogletHeard *kept[2] = { &outcome->output, &outcome->error };
    uint8_t chunk[8192];
    int64_t ends = froglet_os_programs_held ? froglet_os_milliseconds() + FROGLET_OS_HELD_MILLISECONDS : INT64_MAX;
    int wstatus = 0, opened = 2, pause = 1;
    bool over = false;
    while (!over || opened > 0) {
        if (!over) {
            pid_t ended = waitpid(pid, &wstatus, WNOHANG);
            over = ended == pid || (ended < 0 && errno != EINTR);
            if (over) {
                ends = froglet_os_milliseconds() + FROGLET_OS_LEFT_MILLISECONDS;
                continue;
            }
        }
        if (froglet_os_milliseconds() >= ends) {
            if (!over) {
                outcome->late = true;
                froglet_os_stop_tree(pid);
                while (waitpid(pid, &wstatus, 0) < 0 && errno == EINTR) {}
            }
            break;
        }
        /* The end of a program closes its outputs, which ends the wait at once; one that closed them before is asked again
         * and again. */
        pause = opened > 0 ? 20 : pause < 10 ? pause + 1 : 10;
        if (poll(heard, 2, pause) <= 0)
            continue;
        for (int i = 0; i < 2; i++) {
            if (heard[i].fd < 0 || heard[i].revents == 0)
                continue;
            ssize_t got = read(heard[i].fd, chunk, sizeof chunk);
            if (got > 0) {
                froglet_os_hear(kept[i], chunk, (size_t)got);
            } else if (got == 0 || errno != EINTR) {
                close(heard[i].fd);
                heard[i].fd = -1;
                opened--;
                pause = 0;
            }
        }
    }
    for (int i = 0; i < 2; i++)
        if (heard[i].fd >= 0)
            close(heard[i].fd);
    return wstatus;
}

/* Runs a program to its end, or to that of its time, and hears what it writes; false, the reason in `why` on the heap,
 * when it cannot be started. */
static bool froglet_os_hear_program(char **argv, int argc, FrogletOutcome *outcome, char **why) {
    (void)argc;
    char *path = froglet_os_find_program(argv[0]);
    struct stat facts;
    int refused = path == NULL ? ENOENT : stat(path, &facts) == 0 && S_ISDIR(facts.st_mode) ? EISDIR : 0;
    int pipes[3][2] = { { -1, -1 }, { -1, -1 }, { -1, -1 } }; /* its output, its error output, why it did not start */
    for (int i = 0; i < 3 && refused == 0; i++)
        if (!froglet_os_pipe(pipes[i]))
            refused = errno;
    if (refused == 0) {
        froglet_os_wait_begins();
        pid_t pid = fork();
        if (pid == 0) {
            int none = froglet_os_programs_held ? open("/dev/null", O_RDONLY) : -1;
            if (none > 0) {
                dup2(none, STDIN_FILENO);
                close(none);
            }
            signal(SIGPIPE, SIG_DFL);
            dup2(pipes[0][1], STDOUT_FILENO);
            dup2(pipes[1][1], STDERR_FILENO);
            execv(path, argv);
            refused = errno;
            ssize_t told = write(pipes[2][1], &refused, sizeof refused);
            _exit(told == (ssize_t)sizeof refused ? 127 : 126);
        }
        if (pid < 0) {
            refused = errno;
            froglet_os_wait_over(-1, 0);
        } else {
            froglet_os_wait_for(pid);
            for (int i = 0; i < 3; i++) {
                close(pipes[i][1]);
                pipes[i][1] = -1;
            }
            ssize_t told;
            while ((told = read(pipes[2][0], &refused, sizeof refused)) < 0 && errno == EINTR) {}
            if (told != (ssize_t)sizeof refused)
                refused = 0;
            int wstatus = froglet_os_listen(pid, pipes[0][0], pipes[1][0], outcome);
            pipes[0][0] = pipes[1][0] = -1;
            froglet_os_wait_over(pid, wstatus);
            outcome->code = WIFEXITED(wstatus) ? WEXITSTATUS(wstatus) : 128 + WTERMSIG(wstatus);
        }
    }
    for (int i = 0; i < 6; i++)
        if (pipes[i / 2][i % 2] >= 0)
            close(pipes[i / 2][i % 2]);
    free(path);
    if (refused != 0)
        *why = strdup(strerror(refused));
    return refused == 0;
}

static char *froglet_os_folder(void) {
    return getcwd(NULL, 0);
}

/* Whether a program is named by a path from the working folder, where there is such a file. */
static bool froglet_os_is_beside(const char *program) {
    return program[0] != '/' && strchr(program, '/') != NULL && access(program, F_OK) == 0;
}
#endif

/* Runs a program to its end; fails with FLET3005 when it cannot be started, runs for too long or writes too much, in the
 * words of StandardProcessModule.TryStart. */
static bool froglet_os_ask_program(char **argv, int argc, FrogletOutcome *outcome, FrogletStatus *status) {
    char *why = NULL;
    memset(outcome, 0, sizeof *outcome);
    if (!froglet_os_hear_program(argv, argc, outcome, &why)) {
        char *folder = froglet_os_folder();
        const char *in = folder != NULL ? folder : "";
        bool beside = froglet_os_is_beside(argv[0]);
        fletllvm_fail_saying(status, "FLET3005",
            "'%s' cannot be started: An error occurred trying to start process '%s%s%s' with working directory '%s'. %s",
            argv[0], beside ? in : "", beside ? "/" : "", argv[0], in, why != NULL ? why : "");
        free(folder);
        free(why);
        return false;
    }
    if (outcome->late) {
        fletllvm_fail_saying(status, "FLET3005", "'%s' ran longer than %d s and was stopped.", argv[0],
            FROGLET_OS_HELD_MILLISECONDS / 1000);
        return false;
    }
    if (outcome->output.exceeded || outcome->error.exceeded) {
        fletllvm_fail_saying(status, "FLET3005", "'%s' printed more than %lld bytes and was stopped.", argv[0],
            froglet_os_programs_held ? (long long)FROGLET_OS_HELD_UNITS : (long long)FROGLET_OS_MAX_READ_BYTES);
        return false;
    }
    return true;
}

static void froglet_os_forget(char **argv, int argc, FrogletOutcome *outcome) {
    for (int i = 0; i < argc; i++)
        free(argv[i]);
    free(argv);
    free(outcome->output.bytes);
    free(outcome->error.bytes);
}

/* What a program wrote, as a String: without the mark some start their UTF-8 with. */
static FrogletValue froglet_os_heard_text(const FrogletHeard *heard, FrogletStatus *status) {
    size_t mark = heard->length >= 3 && memcmp(heard->bytes, "\xEF\xBB\xBF", 3) == 0 ? 3 : 0;
    return froglet_text_from_utf8(heard->length > 0 ? heard->bytes + mark : (const uint8_t *)"", heard->length - mark, status);
}

/* What `output` says of a program that did not end with 0: its error output, 400 units of it at most. */
static void froglet_os_fail_code(const char *program, const FrogletOutcome *outcome, FrogletStatus *status) {
    FrogletValue heard = froglet_os_heard_text(&outcome->error, status);
    FrogletValue trimmed = froglet_failed(status) ? froglet_null() : froglet_text_trim(heard, NULL, status);
    char *said = froglet_failed(status) ? NULL : froglet_text_to_cstr(froglet_as_text(trimmed));
    if (said != NULL) {
        size_t length = strlen(said), at = 0, cut = length;
        for (int64_t units = 0; at < length;) {
            size_t from = at;
            units += froglet_utf8_next((const uint8_t *)said, length, &at) > 0xFFFFu ? 2 : 1;
            if (units > 400) {
                cut = from;
                break;
            }
        }
        fletllvm_fail_saying(status, "FLET3005", "'%s' exited with code %lld%s%.*s%s", program, (long long)outcome->code,
            length > 0 ? ": " : ".", (int)cut, said, cut < length ? "\xE2\x80\xA6" : "");
        free(said);
    }
    froglet_release(&trimmed);
    froglet_release(&heard);
}

static int64_t froglet_os_process_run(FrogletValue program, FrogletValue args, bool has_args,
        FrogletStatus *status) {
    int argc = 0;
    char **argv = froglet_os_collect_argv(program, args, has_args, &argc, status);
    if (argv == NULL)
        return -1;
    if (froglet_os_programs_held) {
        FrogletOutcome outcome;
        int64_t code = froglet_os_ask_program(argv, argc, &outcome, status) ? outcome.code : -1;
        froglet_os_forget(argv, argc, &outcome);
        return code;
    }
#if defined(_WIN32)
    FrogletWinBuf cmd = { NULL, 0, 0 };
    bool ok = froglet_win_command_line(&cmd, argv, argc);
    for (int i = 0; i < argc; i++) free(argv[i]);
    free(argv);
    if (!ok || cmd.data == NULL) {
        free(cmd.data);
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "Out of memory building command line.");
        return -1;
    }
    STARTUPINFOW si;
    PROCESS_INFORMATION pi;
    memset(&si, 0, sizeof si);
    memset(&pi, 0, sizeof pi);
    si.cb = sizeof si;
    BOOL started = CreateProcessW(NULL, cmd.data, NULL, NULL, TRUE, 0, NULL, NULL, &si, &pi);
    free(cmd.data);
    if (!started) {
        froglet_fail(status, "FLET3005", "Process could not be started.");
        return -1;
    }
    WaitForSingleObject(pi.hProcess, INFINITE);
    DWORD exit_code = 0;
    GetExitCodeProcess(pi.hProcess, &exit_code);
    CloseHandle(pi.hProcess);
    CloseHandle(pi.hThread);
    return (int64_t)(int32_t)exit_code;
#else
    froglet_os_wait_begins();
    pid_t pid = fork();
    if (pid < 0) {
        froglet_os_wait_ends(-1);
        for (int i = 0; i < argc; i++) free(argv[i]);
        free(argv);
        froglet_fail(status, "FLET3005", "Process could not be started.");
        return -1;
    }
    if (pid == 0) {
        execvp(argv[0], argv);
        _exit(127);
    }
    froglet_os_wait_for(pid);
    int wstatus = froglet_os_wait_ends(pid);
    for (int i = 0; i < argc; i++) free(argv[i]);
    free(argv);
    if (WIFEXITED(wstatus))
        return (int64_t)WEXITSTATUS(wstatus);
    if (WIFSIGNALED(wstatus))
        return (int64_t)(128 + WTERMSIG(wstatus));
    return -1;
#endif
}

static FrogletValue froglet_os_process_output(FrogletValue program, FrogletValue args, bool has_args,
        FrogletStatus *status) {
    int argc = 0;
    char **argv = froglet_os_collect_argv(program, args, has_args, &argc, status);
    if (argv == NULL)
        return froglet_null();
    FrogletOutcome outcome;
    FrogletValue result = froglet_null();
    if (froglet_os_ask_program(argv, argc, &outcome, status)) {
        if (outcome.code != 0)
            froglet_os_fail_code(argv[0], &outcome, status);
        else
            result = froglet_os_heard_text(&outcome.output, status);
    }
    froglet_os_forget(argv, argc, &outcome);
    return result;
}
