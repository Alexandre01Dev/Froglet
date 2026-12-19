#!/bin/sh
# A copy of Tools/FrogletEvals/grader/sandbox.sh for the qwen compiler audit, generated from it by sed.
# Two differences only: QA_NPROC (default 1, as the grader) sets RLIMIT_NPROC, since dotnet, node, java and clang
# need threads or child processes; and a memory of 0 leaves the address space unlimited (dotnet, node and java
# reserve far more address space than they use). Isolation is the same: no network, read-only mounts but the job
# folder, empty environment, wall and CPU time bounds.
# The one part of the grader that is not Froglet: it starts one program in a sandbox. Froglet's std.process starts a
# program and waits for it, but cannot give it a namespace of its own, resource limits or an empty environment, so
# grade.flet calls this script for every compile and every run of an answer.
#
#   sandbox.sh <job folder> <seconds> <memory MiB> <hide-home|show-home> [NAME=value...] -- <program> [arguments...]
#
# The program starts in <job folder> with:
#   - no network: a network namespace of its own, whose only interface (lo) is down;
#   - no write outside <job folder>: every mount of its mount namespace is read-only, the job folder alone writable;
#   - with hide-home, an empty read-only /home and /root (the run of an answer needs nothing there);
#   - no other process: at most one task in its user namespace (RLIMIT_NPROC 1), so fork and thread creation fail;
#   - an empty environment: PATH=/usr/bin:/bin, HOME=<job folder>, LANG=C.UTF-8 and the NAME=value pairs given;
#   - bounds: <seconds> of wall time (then SIGKILL), as many of CPU time, <memory MiB> of address space, 8 MiB per
#     file written (its standard output and error are files of the job folder), no core file.
# Writes <job folder>/stdout, <job folder>/stderr and <job folder>/status (the exit status: 128+N for signal N, 137
# for the wall-time kill). Exit status 0 when the program was run (whatever its own status), 70 when the sandbox could
# not be set up (nothing was run), 64 on a bad call.
set -u

if [ "${1:-}" = "--inner" ]; then
    # Inside unshare: root of a new user namespace, own mount and network namespaces.
    shift
    job=$1; hide=$2; memory=$3; seconds=$4; shift 4
    mount --bind "$job" "$job" || exit 70
    if [ "$hide" = "hide-home" ]; then
        for d in /home /root; do
            [ -d "$d" ] || continue
            mount -t tmpfs -o size=4k,mode=0555 tmpfs "$d" || exit 70
        done
    fi
    # Every mount read-only but the job folder; a mount that stays writable stops everything.
    awk '{print $5}' /proc/self/mountinfo | sort -u | while read -r point; do
        [ "$point" = "$job" ] && continue
        mount -o remount,bind,ro "$point" 2>/dev/null && continue
        awk -v p="$point" '$5 == p {print $6}' /proc/self/mountinfo | grep -q '^ro' && continue
        echo "sandbox: cannot make $point read-only" >&2
        exit 70
    done || exit 70
    mount -o remount,bind,rw "$job" || exit 70
    cd "$job" || exit 70
    environment="PATH=/usr/bin:/bin HOME=$job LANG=C.UTF-8"
    while [ "$1" != "--" ]; do
        environment="$environment $1"
        shift
    done
    shift
    : > "$job/.started" || exit 70
    # shellcheck disable=SC2086
    as=$((memory * 1024 * 1024)); [ "$memory" = 0 ] && as=unlimited
    exec prlimit --nproc=${QA_NPROC:-1} --as=$as --cpu="$seconds" --fsize=8388608 --core=0 -- \
        env -i $environment "$@"
fi

[ $# -ge 6 ] || { echo "sandbox.sh: usage: sandbox.sh <job> <seconds> <memory MiB> <hide-home|show-home> [NAME=value...] -- <program> [arguments...]" >&2; exit 64; }
job=$1; seconds=$2; memory=$3; hide=$4; shift 4
case "$job" in /*) ;; *) echo "sandbox.sh: the job folder must be an absolute path" >&2; exit 64 ;; esac
[ -d "$job" ] || { echo "sandbox.sh: no folder $job" >&2; exit 64; }
case "$hide" in hide-home|show-home) ;; *) echo "sandbox.sh: hide-home or show-home, not '$hide'" >&2; exit 64 ;; esac
separator=0
for name in "$@"; do
    [ "$name" = "--" ] && { separator=1; break; }
    case "$name" in *=*) ;; *) echo "sandbox.sh: '$name' is not NAME=value" >&2; exit 64 ;; esac
    case "$name" in *" "*) echo "sandbox.sh: '$name' holds a space" >&2; exit 64 ;; esac
done
[ "$separator" -eq 1 ] || { echo "sandbox.sh: '--' and the program are missing" >&2; exit 64; }

rm -f "$job/stdout" "$job/stderr" "$job/status" "$job/.started"
timeout -s KILL "$seconds" unshare -r -m -n -- sh "$0" --inner "$job" "$hide" "$memory" "$seconds" "$@" \
    < /dev/null > "$job/stdout" 2> "$job/stderr"
status=$?
echo "$status" > "$job/status"
# Nothing was started: the namespace or a mount could not be set up.
[ -f "$job/.started" ] || exit 70
exit 0
