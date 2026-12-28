#!/usr/bin/env bash
# LibraryGrants.sh <frog> <work folder>: what a C library may reach (fletllvm_program_grants) stays what its project.pad
# says when a host starts it again and again: the same files, and each endpoint of `capability net` once. Needs clang.
# Prints one line a check.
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
"$frog" build --lib "$work/made/note.flet" --shared -o "$work/made/out" > "$work/made.txt" 2>&1 || cat "$work/made.txt"
cat > "$work/host.c" <<'T'
#include <stdio.h>
#include "note.h"
/* Starts and stops the library as many times as its argument says, and prints what it answers each time. */
int main(int count, char **words) {
    int times = 0;
    if (count > 1)
        sscanf(words[1], "%d", &times);
    for (int i = 0; i < times; i++) {
        note_runtime *runtime;
        note_string read = { NULL, 0 }, listens = { NULL, 0 };
        if (note_runtime_create(&runtime) != NOTE_OK || note_note(runtime, &read) != NOTE_OK ||
            note_listens(runtime, &listens) != NOTE_OK) {
            puts(note_error_message(runtime));
            return 1;
        }
        printf("%s, %s\n", read.utf8, listens.utf8);
        note_runtime_destroy(runtime);
    }
    return 0;
}
T
library=$(ls "$work"/made/out/libnote.dylib "$work"/made/out/libnote.so 2> /dev/null | head -1)
"${CC:-clang}" -I"$work/made/out" "$work/host.c" "$library" -Wl,-rpath,"$work/made/out" -o "$work/host" || exit 1
says="here, listen refused: 127.0.0.1:9 is not among the endpoints granted (localhost:1, localhost:2, localhost:3, localhost:4, localhost:5, localhost:6): add it to the 'capability net' line of project.pad."
starts() { "$work/host" "$1" > "$work/said.txt" 2>&1; echo "exit $?, $(sort "$work/said.txt" | uniq -c | sed 's/^ *//')"; }
check "started once, it reaches what its project.pad grants" "exit 0, 1 $says" "$(starts 1)"
check "started twice, the same" "exit 0, 2 $says" "$(starts 2)"
check "started forty times, the same" "exit 0, 40 $says" "$(starts 40)"

echo "$((all - bad)) of $all checks passed"
[ "$bad" -eq 0 ]
