#!/usr/bin/env bash
# Embedding.sh <frog> <work folder> [a folder of runners]: FletVm's embedding library (Tools/FletVm/Embed.flet), built by
# the self-compiled frog, under the runtimes of Python and Java: their sample programs, unchanged, print what they
# printed with the library of before (Tools/FrogPython/sample, Tools/FrogJava/sample: calls, lists, objects held by the
# host, failures, a reload that keeps the globals, a watched file). The classes `frog build --python` and `--java`
# generate are written by hand in embedding/, since the self-compiled frog has neither. Java is left out where there is
# no JDK of 22 or more. Prints one line a check.
set -u
[ $# -ge 2 ] || { echo "usage: Embedding.sh <frog> <work folder> [a folder of runners]" >&2; exit 2; }
frog=$(cd "$(dirname "$1")" && pwd)/$(basename "$1")
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
mkdir -p "$2" && work=$(cd "$2" && pwd)
[ -z "$(ls -A "$work")" ] || { echo "Embedding.sh: $work is not empty" >&2; exit 2; }
[ -z "${3:-}" ] || runners=$(cd "$3" && pwd)
export FROG_REPO_ROOT=$root HOME=$work PYTHONDONTWRITEBYTECODE=1
cd "$work" || exit 1

all=0 bad=0
pass() { all=$((all + 1)); echo "ok    $1"; }
fail() { all=$((all + 1)); bad=$((bad + 1)); echo "FAIL  $1"; [ -z "${2:-}" ] || head -40 "$2"; }

if [ -z "${runners:-}" ]; then
    runners=$work/runners
    FROG=$frog bash "$root/Tools/FletVm/build-runners.sh" "$runners" embed > runners.txt 2>&1 ||
        { fail "the embedding library is built" runners.txt; exit 1; }
fi
case "$(uname -s)" in Darwin) end=dylib ;; *) end=so ;; esac
library=$runners/libfletvm_embed.$end
mkdir -p python java/com/acme/scoring v2
for version in "" -v2; do
    cat "$root/Tools/FrogJava/sample/scoring$version.flet" "$here/embedding/members.flet" > "scoring$version.flet"
    "$frog" build --bytecode "scoring$version.flet" -o "scoring$version.fletbc" > build.txt 2>&1 || { fail "scoring$version.flet is compiled" build.txt; exit 1; }
done

cp "$here/embedding/scoring.py" scoring.fletbc python/
mkdir watch-python
PYTHONPATH=$root/Tools/FrogPython/runtime:$work/python FROGLET_NATIVE=$library \
    python3 "$root/Tools/FrogPython/sample/main.py" scoring-v2.fletbc watch-python > python.txt 2> python.err
if diff "$root/Tools/FrogPython/sample/expected.txt" python.txt > python.diff; then pass "the Python sample prints its $(wc -l < python.txt | tr -d ' ') lines"
else fail "the Python sample prints its lines" python.diff; head -20 python.err; fi

release=$(javac -version 2>&1 | sed -n 's/^javac \([0-9]*\).*/\1/p')
if [ "${release:-0}" -ge 22 ]; then
    bash "$root/Tools/FrogJava/scripts/build-runtime.sh" "$work/runtime" > runtime.txt 2>&1 || fail "the Java runtime is compiled" runtime.txt
    javac --release 22 -cp runtime/froglet-runtime.jar -d java "$here"/embedding/com/acme/scoring/*.java \
        "$root/Tools/FrogJava/sample/java/demo/Main.java" > javac.txt 2>&1 || fail "the Java sample is compiled" javac.txt
    cp scoring.fletbc java/com/acme/scoring/Scoring.fletbc
    mkdir watch-java
    java --enable-native-access=ALL-UNNAMED -Dfroglet.native="$library" -cp java:runtime/froglet-runtime.jar demo.Main \
        scoring-v2.fletbc watch-java > java.txt 2> java.err
    if diff "$root/Tools/FrogJava/sample/expected.txt" java.txt > java.diff; then pass "the Java sample prints its $(wc -l < java.txt | tr -d ' ') lines"
    else fail "the Java sample prints its lines" java.diff; head -20 java.err; fi
else
    echo "skip  the Java sample: no JDK of 22 or more (javac ${release:-missing})"
fi

echo "$((all - bad)) of $all checks passed"
[ $bad = 0 ]
