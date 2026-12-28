#!/usr/bin/env bash
# MovedProgram.sh <frog> <work folder>: which folder the relative paths of a native program start from (Docs/PACKAGES.md,
# "Folders"). A program, or a C library, that `frog build` made: its own, wherever it was built and wherever it is started
# from, so that it can be moved with its files. `frog run` and `frog test`: the project's. A project that asks for froglet-native, and a file
# of no project: the folder it is started in. And what is granted moves with it: never the folder where it was built, nor
# what a link beside it leads to. Prints one line a check.
set -u
[ $# -eq 2 ] || { echo "usage: MovedProgram.sh <frog> <work folder>" >&2; exit 2; }
frog=$(cd "$(dirname "$1")" && pwd)/$(basename "$1")
mkdir -p "$2" && work=$(cd "$2" && pwd -P)
[ -z "$(ls -A "$work")" ] || { echo "MovedProgram.sh: $work is not empty" >&2; exit 2; }
export FROG_REPO_ROOT=${FROG_REPO_ROOT:-$(cd "$(dirname "$0")/../../.." && pwd)} USERPROFILE=${USERPROFILE:-$work/home}

all=0 bad=0
check() { # check <what> <expected> <what came>
    all=$((all + 1))
    if [ "$2" = "$3" ]; then echo "ok    $1"
    else bad=$((bad + 1)); echo "FAIL  $1"; printf '      expected: %s\n      came:     %s\n' "$2" "$3" | head -c 1200; echo; fi
}
from() { (cd "$1" && shift && "$@" 2>&1 | grep -v '^warning: cycle'); }

mkdir -p "$work/project/src" "$work/project/data" "$work/project/tests" "$work/else"
cat > "$work/project/project.pad" <<'T'
project acme.moved {
    include std
    sources = "src"
    startup { file = "src/main.flet" }
    capability fs "data"
    capability fs-read "page"
}
T
# Reads, adds a line, then tries to leave its folder.
cat > "$work/project/src/main.flet" <<'T'
include std.fs as fs;
var said = "nothing";
try { said = fs.readText("data/note.txt"); } catch (e: Error) { said = e.code; }
var wrote = "wrote";
try { fs.writeText("data/seen.txt", said); } catch (e: Error) { wrote = e.code; }
var above = "read above";
try { fs.readText("../secret.txt"); } catch (e: Error) { above = e.code; }
var linked = "read a link";
try { fs.readText("data/link.txt"); } catch (e: Error) { linked = e.code; }
print("${said} ${wrote} ${above} ${linked}");
T
cat > "$work/project/tests/note_test.flet" <<'T'
include std.fs as fs;
fun testTheProjectsFolder() { assert(fs.readText("data/note.txt") == "project", "the project's note"); }
T
printf project > "$work/project/data/note.txt"
printf secret > "$work/secret.txt"
ln -s ../../secret.txt "$work/project/data/link.txt"

"$frog" build --native --dev "$work/project/src/main.flet" -o "$work/project/program" > "$work/build.txt" 2>&1 || { cat "$work/build.txt"; exit 1; }
inside="project wrote FLET3006 FLET3006"
check "built in the project, it has the project's files" "$inside" "$(from "$work/project" ./program)"
check "started from another folder, it has them too" "$inside" "$(from "$work/else" "$work/project/program")"
check "frog run has the project's files" "$inside" "$(from "$work/project" "$frog" run src/main.flet)"
check "frog run from another folder too" "$inside" "$(from "$work/else" "$frog" run "$work/project/src/main.flet")"
check "frog run after frog build, and frog build after frog run, keep their own" "$inside" \
    "$(from "$work/else" "$frog" run "$work/project/src/main.flet")"
check "frog test has the project's files" "0" "$(cd "$work/project" && "$frog" test tests > "$work/test.txt" 2>&1; echo $?)"

# Moved with its files.
mkdir -p "$work/moved/data"
cp "$work/project/program" "$work/moved/program"
printf moved > "$work/moved/data/note.txt"
ln -s ../../secret.txt "$work/moved/data/link.txt"
rm -f "$work/project/data/seen.txt"
check "moved, it reads the files beside it" "moved wrote FLET3006 FLET3006" "$(from "$work/moved" ./program)"
check "and writes beside it" "moved" "$(cat "$work/moved/data/seen.txt" 2>/dev/null)"
check "and nothing where it was built" "none" "$([ -e "$work/project/data/seen.txt" ] && echo written || echo none)"
check "started from another folder, it still does" "moved wrote FLET3006 FLET3006" "$(from "$work/else" "$work/moved/program")"
check "started by a relative path too" "moved wrote FLET3006 FLET3006" "$(from "$work/else" ../moved/program)"
check "found in PATH too" "moved wrote FLET3006 FLET3006" "$(cd "$work/else" && PATH="$work/moved:$PATH" program 2>&1)"
check "started under another name, too" "moved wrote FLET3006 FLET3006" "$(cd "$work/else" && bash -c 'exec -a /etc/program "$0"' "$work/moved/program" 2>&1)"
mkdir -p "$work/bin/data" && printf bin > "$work/bin/data/note.txt" && ln -s ../moved/program "$work/bin/program"
check "a link to it leads to its own folder, not to the link's" "moved wrote FLET3006 FLET3006" "$(from "$work/else" "$work/bin/program")"
mkdir -p "$work/a folder é" && cp "$work/moved/program" "$work/a folder é/program"
mkdir -p "$work/a folder é/data" && printf odd > "$work/a folder é/data/note.txt"
check "in a folder with a blank and an accent" "odd wrote FLET3006 FLET3005" "$(from "$work/else" "$work/a folder é/program" | sed 's/FLET300[56]$/FLET3005/')"

# The project gone, as on another machine.
mv "$work/project" "$work/gone"
check "without the project it was built from" "moved wrote FLET3006 FLET3006" "$(from "$work/else" "$work/moved/program")"
check "and no folder of the machine that built it is in it" "none" "$(grep -aq "$work/project" "$work/moved/program" && echo found || echo none)"
mv "$work/gone" "$work/project"

# frog run --native-out keeps a program: it is one that was built.
(cd "$work/else" && "$frog" run --native-out "$work/moved/kept" "$work/project/src/main.flet") > "$work/kept.txt" 2>&1
check "a program that frog run --native-out keeps is as one that was built" "moved wrote FLET3006 FLET3006" "$(from "$work/else" "$work/moved/kept")"

# A C library: the folder it is in, not its host's.
if command -v "${CC:-clang}" > /dev/null; then
    mkdir -p "$work/library/data" "$work/host" && printf 'library' > "$work/library/data/note.txt"
    mkdir -p "$work/made/data" && printf made > "$work/made/data/note.txt"
    printf 'project note {\n    include std\n    capability fs "data"\n}\n' > "$work/made/project.pad"
    printf 'include std.fs as fs;\nexport fun note(): String { return fs.readText("data/note.txt"); }\n' > "$work/made/note.flet"
    "$frog" build --lib "$work/made/note.flet" --shared -o "$work/made/lib" > "$work/lib.txt" 2>&1 || cat "$work/lib.txt"
    cat > "$work/host/host.c" <<'T'
#include <stdio.h>
#include "note.h"
int main(void) {
    note_runtime *runtime;
    note_string text = { NULL, 0 };
    if (note_runtime_create(&runtime) != NOTE_OK || note_note(runtime, &text) != NOTE_OK) { puts(note_error_message(runtime)); return 1; }
    puts(text.utf8);
    return 0;
}
T
    library=$(ls "$work"/made/lib/libnote.dylib "$work"/made/lib/libnote.so 2> /dev/null | head -1)
    cp "$library" "$work/library/" && "${CC:-clang}" -I"$work/made/lib" "$work/host/host.c" "$work/library/$(basename "$library")" \
        -Wl,-rpath,"$work/library" -o "$work/host/host" > "$work/host.txt" 2>&1 || cat "$work/host.txt"
    command -v install_name_tool > /dev/null && install_name_tool -change "$(otool -D "$library" | tail -1)" "$work/library/$(basename "$library")" "$work/host/host" 2> /dev/null
    check "a library has the files of its own folder" "library" "$(cd "$work/else" && LD_LIBRARY_PATH="$work/library" "$work/host/host" 2>&1)"
fi

# A program that reads the files it is asked for.
mkdir -p "$work/asked/data" "$work/outside" && printf secret > "$work/outside/key.txt"
printf 'project asked {\n    include std\n    capability fs "data"\n}\n' > "$work/asked/project.pad"
cat > "$work/asked/main.flet" <<'T'
include std.fs as fs;
include std.cli as cli;
for (path in cli.args()) {
    try { print(fs.readText(path)); } catch (e: Error) { print("${e.code} ${e.message}"); }
}
T
"$frog" build --native --dev "$work/asked/main.flet" -o "$work/asked/program" > "$work/asked.txt" 2>&1 || cat "$work/asked.txt"

check "a file that is not beside it: it says in which folder it looked" \
    "FLET3005 File cannot be read. It is 'data/none.txt' in $work/asked, the folder this program is in." "$(from "$work/else" "$work/asked/program" data/none.txt)"
check "and not of a path that says it" "FLET3005 File cannot be read." "$(from "$work/else" "$work/asked/program" "$work/asked/data/none.txt")"
check "nor in its project, which frog run gives it" "FLET3005 File cannot be read." "$(from "$work/else" "$frog" run "$work/asked/main.flet" -- data/none.txt)"

# Two links, each to folders half as long as the system takes a path: what they lead to, whole, is too long to look at,
# while the system opens the short path that goes through them.
longest=$(getconf PATH_MAX /) half= name=$(printf 'f%.0s' $(seq 200))
for i in $(seq $((longest / 402 + 1))); do half=$half$name/; done
(cd "$work/asked/data" && mkdir -p "$half" && ln -s "$half" one && cd "$half" && mkdir -p "$half" && ln -s "$half" two && cd "$half" && ln -s "$work/outside" out)
check "the system opens a link out of the folder past the longest path" "secret" "$(cat "$work/asked/data/one/two/out/key.txt")"
check "and the program is refused it" "FLET3006" "$(from "$work/else" "$work/asked/program" data/one/two/out/key.txt | cut -d' ' -f1)"
rm -rf "$work/asked/data/one" "$work/asked/data/$name"

# A program whose project.pad has its whole folder, told that it is another file than it is.
mkdir -p "$work/whole" && cp "$work/asked/main.flet" "$work/whole/main.flet" && printf beside > "$work/whole/note.txt"
printf 'project whole {\n    include std\n    capability fs\n    capability fs-read "%s", "note", "note/..", "../note", "..", ".", "etc"\n}\n' "$work/outside" > "$work/whole/project.pad"
"$frog" build --native --dev "$work/whole/main.flet" -o "$work/whole/program" > "$work/whole.txt" 2>&1 || cat "$work/whole.txt"
warned() { grep -c '^warning: line .* wherever it is moved' "$1"; }
check "frog build warns of each folder that is the whole one the program is put in, or one above" "4" "$(warned "$work/whole.txt")"
check "it says which line and what it lets" "warning: line 3 of project.pad lets what is built here read and write every file of the folder it is in" \
    "$(grep '^warning: line 3' "$work/whole.txt" | cut -d, -f1)"
"$frog" build --native --dev "$work/whole/main.flet" -o "$work/whole/program" > "$work/whole.txt" 2>&1
check "it says so of a build that it reuses" "4 1" "$(warned "$work/whole.txt") $(grep -c '(reused)' "$work/whole.txt")"
check "and nothing of a folder that is named" "0" "$(warned "$work/asked.txt")"
"$frog" run "$work/whole/main.flet" > "$work/whole.txt" 2>&1
check "nor of a program that stays in its project" "0" "$(warned "$work/whole.txt")"
check "a program with its whole folder reads there" "beside" "$(from "$work/else" "$work/whole/program" note.txt)"
if [ "$(uname)" = Darwin ]; then
    cat > "$work/says.c" <<'T'
#include <mach-o/dyld.h>
#include <stdlib.h>
#include <string.h>
static int says(char *path, uint32_t *size) { (void)size; strcpy(path, getenv("SAYS")); return 0; }
__attribute__((used, section("__DATA,__interpose"))) static const void *pair[] = { (const void *)says, (const void *)_NSGetExecutablePath };
T
    "${CC:-clang}" -dynamiclib "$work/says.c" -o "$work/says.dylib" || exit 1
    said() { SAYS=$1 DYLD_INSERT_LIBRARIES="$work/says.dylib" "$work/whole/program" "$2" 2>&1 | cut -d' ' -f1 | head -1; }
    check "it reads in the folder it is told it is in" "beside" "$(said "$work/whole/other" note.txt)"
    check "in the root of the disk, it has a folder that it names there" "##" "$(said /program etc/hosts)"
    check "and never the disk itself, nor what is above it" "FLET3006 FLET3006" "$(said /program usr/share/dict/README) $(said /program /usr/share/dict/README)"
    check "and those that are named whole" "secret" "$(said /program "$work/outside/key.txt")"
    check "a program made in memory, which is in no folder, does not start" "FLET3005:" "$(said "/memfd:program (deleted)" /etc/hosts)"
fi

# The folder it is started in, for whom it was so.
mkdir -p "$work/tool" "$work/else/data" && printf else > "$work/else/data/note.txt"
sed 's/capability fs "data"/&, "."\n    capability froglet-native/; /fs-read/d; /sources/d; s#src/main#main#' "$work/project/project.pad" > "$work/tool/project.pad"
printf 'include std.fs as fs;\nprint(fs.readText("data/note.txt"));\n' > "$work/tool/main.flet"
"$frog" build --native --dev "$work/tool/main.flet" -o "$work/tool/program" > "$work/tool.txt" 2>&1 || cat "$work/tool.txt"
check "a command-line tool (froglet-native) has the files of the folder it is started in" "else" "$(from "$work/else" "$work/tool/program")"
mkdir -p "$work/alone" && cp "$work/tool/main.flet" "$work/alone/main.flet"
"$frog" build --native --dev "$work/alone/main.flet" -o "$work/alone/program" > "$work/alone.txt" 2>&1 || cat "$work/alone.txt"
check "and so has a file of no project" "else" "$(from "$work/else" "$work/alone/program")"

echo "$((all - bad)) of $all checks passed"
[ "$bad" -eq 0 ]
