#!/usr/bin/env bash
# What `frog check` compiles, as the C# frog does (Tools/FrogCli/Cli.Check.cs): each file given; without one, the file
# `frog run` starts, the library module and every test file, a mistake they share said once. A --target that is none is
# refused, by build too.
#
#   Tools/FrogCliSelfHost/tests/CheckEntries.sh <native frog> <work folder>
set -u
usage="usage: CheckEntries.sh <native frog> <work folder>"
frog=$(cd "$(dirname "${1:?$usage}")" && pwd)/$(basename "$1")
work=${2:?$usage}
mkdir -p "$work" && work=$(cd "$work" && pwd) || exit 2
failures=0

# expect <name> <exit code> <text or ""> <times it is printed> <folder> <arguments of frog…>
expect() {
    local name=$1 code=$2 text=$3 times=$4 folder=$5 output status count
    shift 5
    output=$(cd "$folder" && "$frog" "$@" 2>&1 < /dev/null)
    status=$?
    count=$(grep -cF -- "$text" <<< "$output")
    if [ "$status" = "$code" ] && [ "$count" = "$times" ]; then
        echo "ok   $name"
    else
        echo "FAIL $name: exit $status (expected $code), '$text' printed $count times (expected $times)"
        sed 's/^/     /' <<< "$output"
        failures=$((failures + 1))
    fi
}

app="$work/app"
mkdir -p "$app/inner"
printf 'project words {\n    version = "1.0.0"\n    include std\n}\n' > "$app/project.pad"
echo 'import words.{length}; print(length("frog"));' > "$app/main.flet"
echo 'export fun length(word: String): Int { return word.length; }' > "$app/words.flet"
echo 'import words.{length}; fun testLength() { assert(length("tad") == 3); }' > "$app/words_test.flet"
expect "a project's entries" 0 "OK " 3 "$app" check
expect "one file of it" 0 "OK " 1 "$app" check main.flet
expect "two files" 0 "OK " 2 "$app" check main.flet words.flet
echo 'fun testNothing() { Int n = "text"; }' > "$app/inner/wrong_test.flet"
expect "a test that does not compile" 1 "FLET1215" 1 "$app" check
expect "how many do not" 1 "1 file does not compile, of 4 checked" 1 "$app" check
expect "the program without it" 0 "OK main.flet" 1 "$app" check main.flet
expect "a second file that does not" 1 "FLET1215" 1 "$app" check main.flet inner/wrong_test.flet
echo 'export fun length(word: String): Int { return word.wings; }' > "$app/words.flet"
expect "a shared mistake, once" 1 "error FLET" 2 "$app" check

library="$work/library"
mkdir -p "$library"
printf 'project words {\n    version = "1.0.0"\n    include std\n}\n' > "$library/project.pad"
expect "no file to check" 1 "This project has no file to check." 1 "$library" check
echo 'export fun one(): Int { return 1; }' > "$library/words.flet"
expect "a library without a program" 0 "OK words.flet" 1 "$library" check

expect "a target that is none" 64 "--target 'wbe' is not a target: native, web, jvm, windows, macos, linux, android or ios." 1 "$app" check --target wbe main.flet
expect "another spelling" 64 "(did you mean 'macos'?)." 1 "$app" check --target macOS main.flet
expect "of a build" 64 "--target 'wbe' is not a target" 1 "$app" build --target wbe main.flet
echo 'export fun length(word: String): Int { return word.length; }' > "$app/words.flet"
expect "a platform" 0 "OK main.flet" 1 "$library/../app/inner/.." check --target ios main.flet
expect "a folder that is not there" 1 "does not exist." 1 "$app" mcp nowhere

echo "$failures failed"
[ "$failures" = 0 ]
