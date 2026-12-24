/* Process support for the standalone LLVM toolchain. CLI, filesystem and
 * environment operations use the shared native runtime directly. */
#if defined(_WIN32)
#include <windows.h>
#else
#include <errno.h>
#include <fcntl.h>
#include <sys/wait.h>
#include <unistd.h>
#endif

#define FROGLET_OS_MAX_READ_BYTES ((size_t)64u * 1024u * 1024u)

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

static char *froglet_os_validate_path(FrogletValue path_value, FrogletStatus *status) {
    if (path_value.kind != FROGLET_STRING) {
        froglet_fail(status, "FLET3002", "A path is a non-empty String without NUL characters.");
        return NULL;
    }
    const FrogletString *text = froglet_as_text(path_value);
    if (text->length == 0 || froglet_os_string_has_nul(text)) {
        froglet_fail(status, "FLET3002", "A path is a non-empty String without NUL characters.");
        return NULL;
    }
    char *cstr = froglet_text_to_cstr(text);
    if (cstr == NULL) {
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "Out of memory encoding path.");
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

typedef struct FrogletPipeDrain {
    HANDLE pipe;
    uint8_t *data;
    size_t len;
    size_t cap;
    bool exceeded;
} FrogletPipeDrain;

static DWORD WINAPI froglet_win_drain_pipe(LPVOID param) {
    FrogletPipeDrain *d = (FrogletPipeDrain *)param;
    uint8_t chunk[8192];
    DWORD got = 0;
    while (ReadFile(d->pipe, chunk, sizeof chunk, &got, NULL) && got > 0) {
        if (d->exceeded)
            continue;
        if (d->len + (size_t)got > FROGLET_OS_MAX_READ_BYTES) {
            d->exceeded = true;
            continue;
        }
        if (d->len + (size_t)got + 1 > d->cap) {
            size_t ncap = d->cap == 0 ? 4096 : d->cap * 2;
            while (ncap < d->len + (size_t)got + 1)
                ncap *= 2;
            uint8_t *g = (uint8_t *)realloc(d->data, ncap);
            if (g == NULL) {
                d->exceeded = true;
                continue;
            }
            d->data = g;
            d->cap = ncap;
        }
        memcpy(d->data + d->len, chunk, (size_t)got);
        d->len += (size_t)got;
        d->data[d->len] = '\0';
    }
    return 0;
}
#endif

static char **froglet_os_collect_argv(FrogletValue program_val, FrogletValue args_val, bool has_args,
        int *out_argc, FrogletStatus *status) {
    char *prog = froglet_os_validate_path(program_val, status);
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

/* `pid`'s end as waitpid says it; -1 when no program was started. */
static int froglet_os_wait_ends(pid_t pid) {
    int wstatus = 0;
    if (pid > 0) {
        while (waitpid(pid, &wstatus, 0) < 0 && errno == EINTR) {}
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
    return wstatus;
}
#endif

static int64_t froglet_os_process_run(FrogletValue program, FrogletValue args, bool has_args,
        FrogletStatus *status) {
    int argc = 0;
    char **argv = froglet_os_collect_argv(program, args, has_args, &argc, status);
    if (argv == NULL)
        return -1;
#if defined(_WIN32)
    FrogletWinBuf cmd = { NULL, 0, 0 };
    bool ok = true;
    for (int i = 0; i < argc && ok; i++) {
        wchar_t *warg = froglet_win_to_wide(argv[i]);
        if (warg == NULL || !froglet_win_buf_append_quoted(&cmd, warg))
            ok = false;
        free(warg);
    }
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
#if defined(_WIN32)
    FrogletWinBuf cmd = { NULL, 0, 0 };
    bool ok = true;
    for (int i = 0; i < argc && ok; i++) {
        wchar_t *warg = froglet_win_to_wide(argv[i]);
        if (warg == NULL || !froglet_win_buf_append_quoted(&cmd, warg))
            ok = false;
        free(warg);
    }
    for (int i = 0; i < argc; i++) free(argv[i]);
    free(argv);
    if (!ok || cmd.data == NULL) {
        free(cmd.data);
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "Out of memory building command line.");
        return froglet_null();
    }
    SECURITY_ATTRIBUTES sa;
    sa.nLength = sizeof sa;
    sa.lpSecurityDescriptor = NULL;
    sa.bInheritHandle = TRUE;
    HANDLE out_read = NULL, out_write = NULL, err_read = NULL, err_write = NULL;
    if (!CreatePipe(&out_read, &out_write, &sa, 0) || !CreatePipe(&err_read, &err_write, &sa, 0)) {
        if (out_read) CloseHandle(out_read);
        if (out_write) CloseHandle(out_write);
        if (err_read) CloseHandle(err_read);
        if (err_write) CloseHandle(err_write);
        free(cmd.data);
        froglet_fail(status, "FLET3005", "Cannot create process pipes.");
        return froglet_null();
    }
    SetHandleInformation(out_read, HANDLE_FLAG_INHERIT, 0);
    SetHandleInformation(err_read, HANDLE_FLAG_INHERIT, 0);

    STARTUPINFOW si;
    PROCESS_INFORMATION pi;
    memset(&si, 0, sizeof si);
    memset(&pi, 0, sizeof pi);
    si.cb = sizeof si;
    si.dwFlags = STARTF_USESTDHANDLES;
    si.hStdOutput = out_write;
    si.hStdError = err_write;
    si.hStdInput = GetStdHandle(STD_INPUT_HANDLE);
    BOOL started = CreateProcessW(NULL, cmd.data, NULL, NULL, TRUE, CREATE_NO_WINDOW, NULL, NULL, &si, &pi);
    free(cmd.data);
    CloseHandle(out_write);
    CloseHandle(err_write);
    if (!started) {
        CloseHandle(out_read);
        CloseHandle(err_read);
        froglet_fail(status, "FLET3005", "Process could not be started.");
        return froglet_null();
    }
    FrogletPipeDrain out_drain = { out_read, NULL, 0, 0, false };
    FrogletPipeDrain err_drain = { err_read, NULL, 0, 0, false };
    HANDLE err_thread = CreateThread(NULL, 0, froglet_win_drain_pipe, &err_drain, 0, NULL);
    froglet_win_drain_pipe(&out_drain);
    if (err_thread != NULL) {
        WaitForSingleObject(err_thread, INFINITE);
        CloseHandle(err_thread);
    } else {
        froglet_win_drain_pipe(&err_drain);
    }
    WaitForSingleObject(pi.hProcess, INFINITE);
    DWORD exit_code = 0;
    GetExitCodeProcess(pi.hProcess, &exit_code);
    CloseHandle(pi.hProcess);
    CloseHandle(pi.hThread);
    CloseHandle(out_read);
    CloseHandle(err_read);
    if (out_drain.exceeded || err_drain.exceeded) {
        free(out_drain.data);
        free(err_drain.data);
        froglet_fail(status, "FLET3005", "Process output exceeded limit.");
        return froglet_null();
    }
    if (exit_code != 0) {
        free(out_drain.data);
        free(err_drain.data);
        froglet_fail(status, "FLET3005", "Process exited with non-zero status.");
        return froglet_null();
    }
    FrogletValue result = froglet_text_from_utf8(out_drain.data != NULL ? out_drain.data : (const uint8_t *)"",
        out_drain.len, status);
    free(out_drain.data);
    free(err_drain.data);
    return result;
#else
    int pipefd[2];
    if (pipe(pipefd) != 0) {
        for (int i = 0; i < argc; i++) free(argv[i]);
        free(argv);
        froglet_fail(status, "FLET3005", "Cannot create process pipe.");
        return froglet_null();
    }
    froglet_os_wait_begins();
    pid_t pid = fork();
    if (pid < 0) {
        froglet_os_wait_ends(-1);
        close(pipefd[0]);
        close(pipefd[1]);
        for (int i = 0; i < argc; i++) free(argv[i]);
        free(argv);
        froglet_fail(status, "FLET3005", "Process could not be started.");
        return froglet_null();
    }
    if (pid == 0) {
        close(pipefd[0]);
        dup2(pipefd[1], STDOUT_FILENO);
        int devnull = open("/dev/null", O_WRONLY);
        if (devnull >= 0) {
            dup2(devnull, STDERR_FILENO);
            close(devnull);
        }
        close(pipefd[1]);
        execvp(argv[0], argv);
        _exit(127);
    }
    froglet_os_wait_for(pid);
    close(pipefd[1]);
    size_t cap = 4096, len = 0;
    uint8_t *buf = (uint8_t *)malloc(cap);
    uint8_t chunk[4096];
    bool exceeded = false;
    ssize_t n;
    while ((n = read(pipefd[0], chunk, sizeof chunk)) > 0) {
        if (exceeded || buf == NULL)
            continue;
        if (len + (size_t)n > FROGLET_OS_MAX_READ_BYTES) {
            exceeded = true;
            continue;
        }
        while (len + (size_t)n + 1 > cap) {
            cap *= 2;
            uint8_t *g = (uint8_t *)realloc(buf, cap);
            if (g == NULL) { exceeded = true; break; }
            buf = g;
        }
        if (!exceeded) {
            memcpy(buf + len, chunk, (size_t)n);
            len += (size_t)n;
        }
    }
    close(pipefd[0]);
    int wstatus = froglet_os_wait_ends(pid);
    for (int i = 0; i < argc; i++) free(argv[i]);
    free(argv);
    if (exceeded || buf == NULL) {
        free(buf);
        froglet_fail(status, "FLET3005", "Process output exceeded limit.");
        return froglet_null();
    }
    if (!WIFEXITED(wstatus) || WEXITSTATUS(wstatus) != 0) {
        free(buf);
        froglet_fail(status, "FLET3005", "Process exited with non-zero status.");
        return froglet_null();
    }
    FrogletValue result = froglet_text_from_utf8(buf, len, status);
    free(buf);
    return result;
#endif
}
