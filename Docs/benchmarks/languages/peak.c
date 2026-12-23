/*
 * peak <program> [argument]...: runs a program and says, on its own last lines, the memory it took, in KiB:
 *
 *     mark <name> <KiB>     what it held when it printed the line "@<name>"
 *     peak <KiB>            the most it held
 *     maxrss_kb <KiB>       the most of it that was in memory at once
 *     instructions <n>      what it ran, on a Mac
 *
 * On a Mac the first two are the footprint, which counts what the system has compressed or swapped out; elsewhere they
 * are the resident set. A program that wants a mark read prints "@<name>" and then more than a pipe holds (a few thousand
 * lines that start with "."), so that it waits here while it is looked at; those lines are dropped. Its other lines go
 * through. The programs are started from here and not from Python because Linux counts what the parent held at the
 * start in the child's peak.
 *
 * With -DAT_EXIT, an object to link into a program instead: it prints "maxrss_kb <KiB>" when the program ends, which the
 * C++ and Rust programs of Tools/FrogletBenchmarks do by themselves on Linux only.
 */
#define _GNU_SOURCE
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/resource.h>
#include <sys/wait.h>
#include <unistd.h>
#if defined(__APPLE__)
#include <libproc.h>
#define KIB(maxrss) ((maxrss) / 1024)
#else
#define KIB(maxrss) (maxrss)
#endif

#if defined(AT_EXIT)
__attribute__((destructor)) static void say_peak(void) {
    struct rusage usage;
    char line[64];
    fflush(NULL);
    if (getrusage(RUSAGE_SELF, &usage) == 0) {
        int length = snprintf(line, sizeof line, "maxrss_kb %ld\n", (long)KIB(usage.ru_maxrss));
        if (write(1, line, (size_t)length) != length)
            return;
    }
}
#else

/* What a process holds now, or the most it held; -1 when the system does not say. */
static long held(pid_t process, int most) {
#if defined(__APPLE__)
    struct rusage_info_v4 usage;
    if (proc_pid_rusage(process, RUSAGE_INFO_V4, (rusage_info_t *)&usage) != 0)
        return -1;
    return (long)((most ? usage.ri_lifetime_max_phys_footprint : usage.ri_phys_footprint) / 1024);
#else
    char line[256];
    long found = -1;
    snprintf(line, sizeof line, "/proc/%d/status", (int)process);
    FILE *status = fopen(line, "r");
    while (status != NULL && fgets(line, sizeof line, status) != NULL)
        if (strncmp(line, most ? "VmHWM:" : "VmRSS:", 6) == 0)
            found = atol(line + 6);
    if (status != NULL)
        fclose(status);
    return found;
#endif
}

int main(int count, char **arguments) {
    int ends[2];
    if (count < 2 || pipe(ends) != 0)
        return 2;
    pid_t process = fork();
    if (process == 0) {
        dup2(ends[1], 1);
        close(ends[0]);
        close(ends[1]);
        execv(arguments[1], arguments + 1);
        perror(arguments[1]);
        _exit(127);
    }
    close(ends[1]);
    FILE *said = fdopen(ends[0], "r");
    char *line = NULL;
    size_t room = 0;
    while (process > 0 && getline(&line, &room, said) > 0) {
        if (line[0] == '@') {
            line[strcspn(line, "\n")] = '\0';
            printf("mark %s %ld\n", line + 1, held(process, 0));
        } else if (line[0] != '.') {
            fputs(line, stdout);
        }
    }
    /* Ended, but not waited for yet: a Mac still answers for it then. */
    siginfo_t ended;
    waitid(P_PID, (id_t)process, &ended, WEXITED | WNOWAIT);
    long most = held(process, 1);
#if defined(__APPLE__)
    struct rusage_info_v4 ran;
    if (proc_pid_rusage(process, RUSAGE_INFO_V4, (rusage_info_t *)&ran) == 0)
        printf("instructions %llu\n", (unsigned long long)ran.ri_instructions);
#endif
    struct rusage usage;
    int status = 0;
    if (process < 0 || wait4(process, &status, 0, &usage) != process)
        return 2;
    printf("peak %ld\nmaxrss_kb %ld\n", most > 0 ? most : (long)KIB(usage.ru_maxrss), (long)KIB(usage.ru_maxrss));
    return WIFEXITED(status) ? WEXITSTATUS(status) : 128 + WTERMSIG(status);
}
#endif
