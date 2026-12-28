#!/usr/bin/env bash
# LibraryGrants.sh <frog> <work folder>: what a C library may reach (fletllvm_program_grants) stays what its project.pad
# says when a host starts it again and again: the same files, and each endpoint of `capability net` once. And its files are
# those of the folder its own file is in, whatever name its host loads it by. Needs clang. Prints one line a check.
set -u
[ $# -eq 2 ] || { echo "usage: LibraryGrants.sh <frog> <work folder>" >&2; exit 2; }
frog=$(cd "$(dirname "$1")" && pwd)/$(basename "$1")
mkdir -p "$2" && work=$(cd "$2" && pwd -P)
[ -z "$(ls -A "$work")" ] || { echo "LibraryGrants.sh: $work is not empty" >&2; exit 2; }
export FROG_REPO_ROOT=${FROG_REPO_ROOT:-$(cd "$(dirname "$0")/../../.." && pwd)} USERPROFILE=${USERPROFILE:-$work/home}

all=0 bad=0
check() { # check <what> <expected> <what came>
    all=$((all + 1))
    if [ "$2" = "$3" ]; then echo "ok    $1"
    else bad=$((bad + 1)); echo "FAIL  $1"; printf '      expected: %s\n      came:     %s\n' "$2" "$3" | head -c 1200; echo; fi
}

mkdir -p "$work/made/out/data" && printf here > "$work/made/out/data/note.txt"
cat > "$work/made/project.pad" <<'T'
project note {
    include std
    capability fs "data"
    capability net "localhost:1", "localhost:2", "localhost:3", "localhost:4", "localhost:5", "localhost:6"
}
T
cat > "$work/made/note.flet" <<'T'
include std.http;
include std.fs as fs;
export fun note(): String { try { return fs.readText("data/note.txt"); } catch (e: Error) { return e.message; } }
export fun listens(): String {
    HttpServer server = HttpServer();
    try { server.listen(9); return "listens"; } catch (e: Error) { return e.message; }
}
T
"$frog" build --lib "$work/made/note.flet" -o "$work/made/out" > "$work/made.txt" 2>&1 || cat "$work/made.txt"
cat > "$work/host.c" <<'T'
#include <dlfcn.h>
#include <stdio.h>
#include <unistd.h>
#include "note.h"
/* host <times> <library> [folder]: loads the library, goes to the folder, then starts and stops the library that many
 * times, and prints what it answers each time. */
#ifdef LINKED
#define OF_LIBRARY(name) name
#else
#define OF_LIBRARY(name) ((__typeof__(&name))dlsym(library, #name))
#endif
int main(int count, char **words) {
    int times = 0;
    sscanf(words[1], "%d", &times);
#ifndef LINKED
    void *library = dlopen(words[2], RTLD_NOW);
    if (library == NULL) { puts(dlerror()); return 1; }
#endif
    if (count > 3 && chdir(words[3]) != 0)
        return 1;
    for (int i = 0; i < times; i++) {
        note_runtime *runtime;
        note_string read = { NULL, 0 }, listens = { NULL, 0 };
        if (OF_LIBRARY(note_runtime_create)(&runtime) != NOTE_OK || OF_LIBRARY(note_note)(runtime, &read) != NOTE_OK ||
            OF_LIBRARY(note_listens)(runtime, &listens) != NOTE_OK) {
            puts(OF_LIBRARY(note_error_message)(runtime));
            return 1;
        }
        printf("%s, %s\n", read.utf8, listens.utf8);
        OF_LIBRARY(note_runtime_destroy)(runtime);
    }
    return 0;
}
T
library=$(ls "$work"/made/out/libnote.dylib "$work"/made/out/libnote.so 2> /dev/null | head -1) file=$(basename "$library")
mkdir -p "$work/host/data" "$work/link/data" "$work/else/data"
for folder in host link else; do printf "$folder" > "$work/$folder/data/note.txt"; done
libraries=; [ "$(uname)" = Darwin ] || libraries="-lm -ldl -lpthread"
"${CC:-clang}" -I"$work/made/out" "$work/host.c" $libraries -o "$work/host/host" || exit 1
"${CC:-clang}" -DLINKED -I"$work/made/out" "$work/host.c" "$work/made/out/libnote.a" $libraries -o "$work/host/linked" || exit 1

says="here, listen refused: 127.0.0.1:9 is not among the endpoints granted (localhost:1, localhost:2, localhost:3, localhost:4, localhost:5, localhost:6): add it to the 'capability net' line of project.pad."
starts() { "$work/host/host" "$1" "$library" > "$work/said.txt" 2>&1; echo "exit $?, $(sort "$work/said.txt" | uniq -c | sed 's/^ *//')"; }
check "started once, it reaches what its project.pad grants" "exit 0, 1 $says" "$(starts 1)"
check "started twice, the same" "exit 0, 2 $says" "$(starts 2)"
check "started forty times, the same" "exit 0, 40 $says" "$(starts 40)"

# The folder it is in: "here" is what the file beside it says, never "host", "link" nor "else".
reads() { (cd "$1" && shift && "$@" 2>&1 | cut -d, -f1); }
check "loaded by its whole path, it reads the file beside it" "here" "$(reads "$work/else" "$work/host/host" 1 "$library")"
check "loaded by a relative one, too" "here" "$(reads "$work/made/out" "$work/host/host" 1 "./$file")"
check "and when its host has gone elsewhere since" "here" "$(reads "$work/made/out" "$work/host/host" 1 "./$file" "$work/else")"
ln -s "$library" "$work/link/$file"
check "loaded through a link, too" "here" "$(reads "$work/else" "$work/host/host" 1 "$work/link/$file")"
ln -s ../host/linked "$work/link/linked"
check "in its host's own file, it reads the file beside that" "host" "$(reads "$work/else" "$work/host/linked" 1)"
check "started through a link, too" "host" "$(reads "$work/else" "$work/link/linked" 1)"
check "and under another name" "host" "$(reads "$work/else" bash -c 'exec -a "$1" "$0" 1' "$work/host/linked" "$work/link/linked")"

echo "$((all - bad)) of $all checks passed"
[ "$bad" -eq 0 ]
