#!/bin/sh
# Copies frog-memory's C sources into csrc/fm/, flat, the way frog builds them (one folder on the include path):
#   Packages/frog_memory/tools/vendor.sh /path/to/frog-memory
# The header goes next to the sources (fm_internal.h includes "frog_memory.h"), and csrc/fm/VERSION records the
# commit. Nothing else is changed: the copy is frog-memory as it is at that commit.
set -eu
SRC=$(cd "$1" && pwd)
DST=$(cd "$(dirname "$0")/.." && pwd)/csrc/fm
rm -rf "$DST"
mkdir -p "$DST/os"
cp "$SRC/include/frog_memory.h" "$DST/"
cp "$SRC"/src/*.c "$SRC"/src/*.h "$DST/"
cp "$SRC"/src/os/*.c "$DST/os/"
commit=$(git -C "$SRC" rev-parse HEAD)
version=$(sed -n 's/^project(frog_memory VERSION \([0-9.]*\).*/\1/p' "$SRC/CMakeLists.txt")
printf 'frog-memory %s, commit %s\n' "$version" "$commit" > "$DST/VERSION"
cat "$DST/VERSION"
