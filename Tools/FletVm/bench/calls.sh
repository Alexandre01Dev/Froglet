#!/usr/bin/env bash
# calls.sh <frog> <work folder> <a folder of runners>: what a call from C into Froglet costs, native and as bytecode, and a
# loop of ten million turns in each (calls/host.c). Runners: Tools/FletVm/build-runners.sh. LUA=<prefix of a LuaJIT>
# adds it (default: Homebrew's, where there is one). Prints one line an engine: the least of several rounds, in processor time. GC_IDLE=1
# also times the calls with the collector left to the host (FROGLET_GC_IDLE_ONLY, Docs/froglet/embed-machine.md).
set -euo pipefail
[ $# = 3 ] || { echo "usage: calls.sh <frog> <work folder> <a folder of runners>" >&2; exit 2; }
frog=$(cd "$(dirname "$1")" && pwd)/$(basename "$1")
here=$(cd "$(dirname "$0")" && pwd)
export FROG_REPO_ROOT=${FROG_REPO_ROOT:-$(cd "$here/../../.." && pwd)}
mkdir -p "$2" && work=$(cd "$2" && pwd)
runners=$(cd "$3" && pwd)
cp "$here"/calls/* "$work/"
cd "$work"
"$frog" build --lib script.flet --shared -o native > native.txt 2>&1 || { cat native.txt; exit 1; }
"$frog" build --bytecode script.flet -o script.fletbc > /dev/null
"$frog" build --bytecode page.fletx -o page.fletbc > /dev/null
lua=${LUA:-/opt/homebrew}
flags=()
[ ! -e "$lua/include/luajit-2.1/lua.h" ] || flags=(-DWITH_LUA "-I$lua/include/luajit-2.1" "-L$lua/lib" -lluajit-5.1)
${CC:-clang} -O2 host.c -Inative "-I$runners" -Lnative "-L$runners" -lscript -lfletvm_embed -lfletvm_dom \
    -Wl,-rpath,"$work/native" -Wl,-rpath,"$runners" ${flags[@]+"${flags[@]}"} -o calls
./calls script.fletbc page.fletbc
[ -z "${GC_IDLE:-}" ] || { echo "with FROGLET_GC_IDLE_ONLY=1:"; FROGLET_GC_IDLE_ONLY=1 ./calls script.fletbc page.fletbc | grep -v Lua; }
