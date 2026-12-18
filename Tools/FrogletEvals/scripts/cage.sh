#!/usr/bin/env bash
# Runs a command with no network and with the home folder replaced by an empty one that shows only, read-only, what
# the harness needs. For grading code a model wrote in a language whose grader has no sandbox of its own (a Python
# or a Rust suite: the harness asks for a VM or a container before it accepts --allow-unsandboxed).
#
#   bash Tools/FrogletEvals/scripts/cage.sh <command> [<argument>...]
#
# Inside the cage:
# - there is no network (a new network namespace with no interface);
# - $HOME is an empty memory folder; of the real one only the folders of CAGE_SHOW are visible, read-only. The
#   default is this repository (the folder two levels above Tools/FrogletEvals), evals-out/spool, .dotnet and
#   .nuget. Keys, logins and every other folder of the home are not there;
# - CAGE_RW=<one folder of CAGE_SHOW> keeps that folder writable (the spool, on the pass that records questions);
# - /tmp stays writable: give the run an --out under /tmp and copy the results out afterwards.
# The command starts in the repository root. Linux only: it needs unprivileged user namespaces (`unshare -r -n -m`).
# Exit code: the command's, or 1 when the cage cannot be built.
set -eu
[ $# -ge 1 ] || { echo "cage.sh: give the command to run" >&2; exit 64; }
root=$(cd "$(dirname "$0")/../../.." && pwd)
case "$root" in "$HOME"/*) ;; *) echo "cage.sh: the repository must be under \$HOME" >&2; exit 64;; esac
export CAGE_ROOT="${root#"$HOME"/}"
export CAGE_SHOW="${CAGE_SHOW:-$CAGE_ROOT evals-out/spool .dotnet .nuget}"
export CAGE_RW="${CAGE_RW:-}"
exec unshare -r -n -m bash -c '
set -e
H=$HOME; K=/tmp/cage-keep.$$
mkdir -p $K && mount --rbind $H $K
mount -t tmpfs -o size=64m tmpfs $H
for d in $CAGE_SHOW; do
  [ -e $K/$d ] || continue
  mkdir -p $H/$d && mount --bind $K/$d $H/$d
  [ "$d" = "$CAGE_RW" ] || mount -o remount,ro,bind $H/$d
done
umount -l $K && rmdir $K
cd $H/$CAGE_ROOT
exec "$@"
' cage "$@"
