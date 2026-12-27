/* Darwin process totals for a repeated VM run, including loading and exit.
 * The VM keeps its stdout and stderr. Report counters only on success. */
#include <errno.h>
#include <libproc.h>
#include <mach/mach_time.h>
#include <spawn.h>
#include <stdio.h>
#include <sys/resource.h>
#include <sys/wait.h>
#include <unistd.h>

extern char **environ;

int main(int argc, char **argv) {
    mach_timebase_info_data_t clock;
    if (argc != 2 || mach_timebase_info(&clock) != 0 || !clock.denom)
        return 2;
    pid_t pid;
    if (posix_spawn(&pid, argv[1], NULL, NULL, argv + 1, environ))
        return 3;
    siginfo_t info;
    int rc;
    do {
        rc = waitid(P_PID, (id_t)pid, &info, WEXITED | WNOWAIT);
    } while (rc < 0 && errno == EINTR);
    struct rusage_info_v6 r = {0};
    int measured = !rc && !proc_pid_rusage(pid, RUSAGE_INFO_V6, (rusage_info_t *)&r);
    int status;
    while (waitpid(pid, &status, 0) < 0)
        if (errno != EINTR)
            return 4;
    if (!measured || !WIFEXITED(status) || WEXITSTATUS(status))
        return 5;
    unsigned long long cpu_ns = (unsigned __int128)(r.ri_user_time + r.ri_system_time) * clock.numer / clock.denom;
    fprintf(stderr, "vm-counts %llu %llu %llu %llu\n", r.ri_instructions, r.ri_cycles, cpu_ns,
            r.ri_lifetime_max_phys_footprint);
    return 0;
}
