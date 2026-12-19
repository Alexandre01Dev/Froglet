#!/usr/bin/env bash
# Builds the grader with the Froglet-written frog: the grader itself (main.flet and its modules) and gradervm, the
# machine answers run on (vm/GraderVm.flet with Tools/FletVm of the checkout FROG_REPO_ROOT names, copied beside it,
# since a Froglet project cannot import another project's folder). Copies sandbox.sh beside them.
#
#   build.sh --frog <Froglet-written frog> --out <folder outside /home>
#
# FROG_REPO_ROOT must name the checkout whose runtime and Tools/FletVm the frog uses. Two native builds, one after the
# other: about 40 s for gradervm, less for the grader. Exit code 0 when both binaries are written.
set -eu

frog=""
out=""
while [ $# -gt 0 ]; do
    case "$1" in
        --frog) frog=${2:?--frog needs a path}; shift 2 ;;
        --out) out=${2:?--out needs a folder}; shift 2 ;;
        *) echo "build.sh: unknown argument '$1'" >&2; exit 64 ;;
    esac
done
[ -n "$frog" ] && [ -n "$out" ] || { echo "build.sh: --frog and --out are required" >&2; exit 64; }
[ -x "$frog" ] || { echo "build.sh: '$frog' is not an executable" >&2; exit 64; }
root=${FROG_REPO_ROOT:?FROG_REPO_ROOT must name the checkout of the frog}
[ -f "$root/Tools/FletVm/Driver.flet" ] || { echo "build.sh: no Tools/FletVm in $root" >&2; exit 64; }
case "$out" in /home/*|/root/*) echo "build.sh: --out must be outside /home and /root (a run cannot see them)" >&2; exit 64 ;; esac

here=$(cd "$(dirname "$0")" && pwd)
mkdir -p "$out"
out=$(cd "$out" && pwd)
rm -rf "$out/vm-src"
mkdir -p "$out/vm-src"
cp -R "$root/Tools/FletVm/." "$out/vm-src/"
cp "$here/vm/GraderVm.flet" "$out/vm-src/GraderVm.flet"
# GraderVm reads the .fletbc file it is given (std.fs): FletVm's project.pad, which it is built under, says so.
sed -i 's/^    include std$/&\n    capability fs-read "\/"/' "$out/vm-src/project.pad"
grep -q '^    capability fs-read "/"$' "$out/vm-src/project.pad" || { echo "build.sh: cannot grant fs-read in $out/vm-src/project.pad" >&2; exit 1; }
(cd "$out/vm-src" && FROG_JOBS=${FROG_JOBS:-4} "$frog" build --native --release --entry main GraderVm.flet -o "$out/gradervm")
# Built from a copy, so that nothing the build writes lands in the repository.
rm -rf "$out/grader-src"
mkdir -p "$out/grader-src"
cp "$here"/project.pad "$here"/*.flet "$out/grader-src/"
(cd "$out/grader-src" && FROG_JOBS=${FROG_JOBS:-4} "$frog" build --native --release --entry main main.flet -o "$out/grader")
cp "$here/sandbox.sh" "$out/sandbox.sh"
echo "built: $out/grader, $out/gradervm, $out/sandbox.sh"
