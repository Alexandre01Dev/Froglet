#!/usr/bin/env bash
# Files of other languages as modules (Docs/froglet/interop.md): each folder of Examples/Interop and of tests/foreign is a
# program that calls C, Rust, Python, Java or C#, or a program frog must refuse, and holds what frog says of it.
#
#   Tools/FrogCliSelfHost/tests/Foreign.sh <frog> <work folder> [name...]
#
# [name...]: only the folders whose path holds one of these words (`rust`, `Interop/c`). In a folder:
#   expected.txt   what the command prints, both streams, the folder itself written <dir>, and without the counts of `frog check`
#   command        frog's arguments (default: run main.flet), one command a line; a line `$ ...` is for the shell, with
#                  the folder in $dir and frog in $frog
#   needs          programs or headers without which the folder is skipped, one a line (`rustc`, `sqlite3.h`; `libpython`: Python's library;
#                  `coursier`: the resolver of Maven that `frog add java` keeps, or $FROG_COURSIER; `java8`: a Java 8 in $JAVA8_HOME;
#                  `network`: only with FOREIGN_NETWORK=1)
# The folders are copied first: nothing is written in the repository. Four run at a time. `FOREIGN_ACCEPT=1` writes each
# expected.txt from what was printed, to be read before it is kept. Exit 0 when every folder that ran gave what it holds.
set -u
usage="usage: Foreign.sh <frog> <work folder> [name...]"
frog=${1:?$usage}
work=${2:?$usage}
shift 2
root=$(cd "$(dirname "$0")/../../.." && pwd)
mkdir -p "$work/home"
work=$(cd "$work" && pwd)
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
# The toolchains of the user stay where they are; frog's own folder is the test's.
export RUSTUP_HOME=${RUSTUP_HOME:-$HOME/.rustup} CARGO_HOME=${CARGO_HOME:-$HOME/.cargo}
export USERPROFILE="$work/home" FROG_REPO_ROOT="$root" FROG_JOBS="${FROG_JOBS:-2}" frog
# The resolver of Maven is the one that the user's own frog keeps: a test downloads nothing.
export FROG_COURSIER="${FROG_COURSIER:-$HOME/.frog/maven/io/get-coursier/interface/1.0.31/interface-1.0.31.jar}"
# The JDK of the `$` lines: one that is not on PATH (Homebrew keeps its own apart) goes before /usr/bin, whose java, on a Mac
# without one, only asks to install it.
for jdk in "${JAVA_HOME:-}" /opt/homebrew/opt/openjdk*/ /usr/lib/jvm/*/; do
    if [ -n "$jdk" ] && [ -x "${jdk%/}/bin/javac" ]; then export PATH="${jdk%/}/bin:$PATH"; break; fi
done

wanted() { # <folder> <name...>: whether a name asks for it
    [ "$#" -gt 1 ] || return 0
    local folder=$1 name; shift
    for name in "$@"; do case "$folder" in *"$name"*) return 0 ;; esac; done
    return 1
}
has() { # <program>: on PATH, or where its installer puts it. On a Mac, /usr/bin may only ask to install it.
    local found; found=$(command -v "$1" 2> /dev/null)
    if [ -n "$found" ] && { [ "$found" != "/usr/bin/$1" ] || [ "$(uname -s)" != Darwin ]; }; then return 0; fi
    case "$1" in
        # The one of macOS is real.
        ruby) [ -x /usr/bin/ruby ] ;;
        rustc) ls "$RUSTUP_HOME"/toolchains/*/bin/rustc > /dev/null 2>&1 || [ -x "$CARGO_HOME/bin/rustc" ] ;;
        javac) ls /opt/homebrew/opt/ 2> /dev/null | grep -q '^openjdk' || ls /usr/lib/jvm/*/bin/javac > /dev/null 2>&1 ;;
        libpython) ls /opt/homebrew/opt/python@3.*/Frameworks/Python.framework/Versions/3.*/Python /usr/local/opt/python@3.*/Frameworks/Python.framework/Versions/3.*/Python \
            /Library/Frameworks/Python.framework/Versions/3.*/Python /usr/lib/*/libpython3.*.so.1.0 /usr/lib64/libpython3.*.so.1.0 /usr/local/lib/libpython3.*.so.1.0 \
            "$HOME"/.local/share/uv/python/cpython-3.*/lib/libpython3.* 2> /dev/null | grep -q . ;;
        dotnet) ls /opt/homebrew/opt/ 2> /dev/null | grep -q '^dotnet' || [ -x /usr/share/dotnet/dotnet ] || [ -x /usr/lib/dotnet/dotnet ] ;;
        # Without Apple's tools, Homebrew's Swift needs a linker and zig's headers (swift_here, foreign/tools.sh).
        swift) xcode-select -p > /dev/null 2>&1 || { ls /opt/homebrew/opt/swift/bin/swift /opt/homebrew/opt/lld*/bin/ld64.lld /opt/homebrew/opt/llvm*/bin/llvm-libtool-darwin > /dev/null 2>&1 && has zig; } ;;
        coursier) [ -f "$FROG_COURSIER" ] ;;
        java8) [ -x "${JAVA8_HOME:-/nowhere}/bin/java" ] ;;
        network) [ "${FOREIGN_NETWORK:-}" = 1 ] ;;
        *.h) ls "/usr/include/$1" "/usr/local/include/$1" "/opt/homebrew/include/$1" /opt/homebrew/opt/*/include/"$1" \
            "/Library/Developer/CommandLineTools/SDKs/MacOSX.sdk/usr/include/$1" 2> /dev/null | grep -q . ;;
        *) return 1 ;;
    esac
}
try() { # <folder> <name>: runs one folder and leaves its verdict in $work/<name>.verdict
    local source=$1 name=$2 dir="$work/$2" line tool
    rm -rf "$dir" "$work/$name.verdict"
    if [ -f "$source/needs" ]; then
        while read -r tool; do
            if [ -n "$tool" ] && ! has "$tool"; then echo "skip $name: no $tool here" > "$work/$name.verdict"; return; fi
        done < "$source/needs"
    fi
    cp -R "$source" "$dir"
    if [ -f "$source/command" ]; then cat "$source/command"; else echo "run main.flet"; fi | while IFS= read -r line; do
        case "$line" in
            '') ;;
            '$ '*) (cd "$dir" && dir="$dir" bash -c "${line#??}" < /dev/null 2>&1) ;;
            *) (cd "$dir" && eval "\"$frog\" $line" < /dev/null 2>&1) ;;
        esac
    done | sed -E "s|$dir|<dir>|g; s/^(OK .*) \([0-9]+ functions, [0-9]+ instructions\)\$/\1/" |
        sed -E 's|^([[:space:]]+--> )([[:alnum:]_])|\1<dir>/\2|' > "$work/$name.out"
    if [ "${FOREIGN_ACCEPT:-}" = 1 ]; then cp "$work/$name.out" "$source/expected.txt"; fi
    if diff -q <(sed 's/\r$//' "$work/$name.out") <(sed 's/\r$//' "$source/expected.txt") >/dev/null; then
        echo "ok   $name" > "$work/$name.verdict"
    else
        { echo "FAIL $name"; diff "$source/expected.txt" "$work/$name.out" | head -20; } > "$work/$name.verdict"
    fi
}

names=()
for source in "$root"/Examples/Interop/*/ "$root"/Tools/FrogCliSelfHost/tests/foreign/*/; do
    source=${source%/}
    [ -f "$source/main.flet" ] || [ -f "$source/command" ] || continue
    wanted "${source#"$root"/}" "$@" || continue
    case "$source" in */Examples/*) name="example-$(basename "$source")" ;; *) name=$(basename "$source") ;; esac
    names+=("$name")
    try "$source" "$name" &
    while [ "$(jobs -r | wc -l)" -ge "${FOREIGN_JOBS:-4}" ]; do sleep 0.05; done
done
wait
failed=0; skipped=0
for name in ${names[@]+"${names[@]}"}; do
    cat "$work/$name.verdict"
    case "$(head -c 4 "$work/$name.verdict")" in FAIL) failed=$((failed + 1)) ;; skip) skipped=$((skipped + 1)) ;; esac
done
echo "$((${#names[@]} - failed - skipped)) of ${#names[@]} passed, $skipped skipped"
[ "$skipped" -lt "${#names[@]}" ] || exit 77
[ "$failed" = 0 ]
