#!/usr/bin/env bash
# Proves that a constant made from something that may be absent keeps its type: `const up = this.parent;` with
# `var parent: Thing? = null;` is a `Thing?`, as if it were written, in the entry and in a module it imports. Before,
# a member of `up` was looked for among the host's own: FLET1213 for `up.kids`, and for a name an element of a page has
# too (`up.children`) a read by name, which FletVm refuses when it runs. nullable_locals/main.flet prints its
# expected.txt on every live backend.
#
# Such a const was not held to its type before 2026-12-22, and a program that tests it with an `assert` or a `panic` was
# accepted. So where a Thing is needed it is a warning in this version (nullable_locals/lenient.flet, with the lines of
# lenient.want), and a null given there is an error when the program runs (nullable_locals/places.flet: each place, and
# places.web.txt what a page does: the same, since it holds a value to its type). With the type written it is an error
# when compiling, as before.
#
#   Tools/FletSelfHost/tests/nullable_locals.sh <native frog> <work folder> [<FletVm binary>]
#
# The arguments and the output are those of tests/shortcuts.sh.
set -u
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
usage="usage: nullable_locals.sh <native frog> <work folder> [<FletVm binary>]"
frog=${1:?$usage}
work=${2:?$usage}
fletvm=${3:-}
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
mkdir -p "$work/home" "$work/program" "$work/unasked"; work=$(cd "$work" && pwd)
export FROG_REPO_ROOT=$root HOME=$work/home
cp "$here/nullable_locals"/*.flet "$work/program/"
expected=$here/nullable_locals/expected.txt
passed=0; total=0
check() { # check <name> <got file> <expected file>
    total=$((total + 1))
    if diff "$2" "$3" > "$work/$1.diff" 2>&1; then passed=$((passed + 1)); echo "ok   $1"
    else echo "FAIL $1: $(head -3 "$work/$1.diff" | tr '\n' ' ')"; fi
}

(cd "$work/program" && timeout 300 "$frog" run --gc-warning off main.flet > "$work/llvm.out" 2>&1)
check llvm "$work/llvm.out" "$expected"
if [ -n "$fletvm" ]; then
    (cd "$work/program" && timeout 300 "$frog" build --bytecode main.flet -o "$work/main.fletbc" > "$work/bytecode.log" 2>&1)
    FLETVM_FILE=$work/main.fletbc timeout 30 "$fletvm" > "$work/fletvm.out" 2>&1 < /dev/null
    check fletvm "$work/fletvm.out" "$expected"
else
    echo "skip fletvm: no FletVm binary given"
fi
(cd "$work/program" && timeout 300 "$frog" build --target web main.flet -o "$work/web" > "$work/web.log" 2>&1)
timeout 30 node "$here/shortcuts_web.mjs" "$work/web/main.js" > "$work/web.out" 2>&1
check web "$work/web.out" "$expected"

# No member of a class of the program is read by its name: `children` is a member of a page's elements too.
sed 's/kids/children/g' "$work/program/things.flet" > "$work/unasked/things.flet"
printf 'include std.dom;\nimport things.{Thing};\nconst a = Thing("a");\na.leave();\n' > "$work/unasked/main.flet"
(cd "$work/unasked" && timeout 300 "$frog" lower main.flet > "$work/lowered.txt" 2>&1)
{ grep -c '^functions ' "$work/lowered.txt"
  awk '/^const string "/ { names[n++] = $3; next } /^const / { n++; next } /^i GetNativeProperty / && names[$3] == "\"children\"" { print "read by name:", names[$3] }' "$work/lowered.txt"; } > "$work/by-name.got"
echo 1 > "$work/by-name.want"
check by-name "$work/by-name.got" "$work/by-name.want"

said() { # said <file of $work/unasked>: the errors and warnings of frog check, each with its place
    (cd "$work/unasked" && timeout 300 "$frog" check --no-fix --warnings "$1" 2>&1 | grep -o "^error FLET[0-9]*\|^warning FLET[0-9]*\|${1%.*}.flet:[0-9]*:[0-9]*" | paste -d ' ' - -)
}
printf 'import things.{Thing};\nconst a = Thing("a");\nconst up: Thing? = a.parent;\nprint("${up.name}");\nconst b: Thing = up;\n' > "$work/unasked/main.flet"
said main.flet > "$work/unasked.got"
printf 'error FLET1245 main.flet:4:12\nerror FLET1215 main.flet:5:18\n' > "$work/unasked.want"
check unasked "$work/unasked.got" "$work/unasked.want"

cp "$here/nullable_locals"/*.flet "$work/unasked/"
said lenient.flet > "$work/lenient.got"
check lenient-warnings "$work/lenient.got" "$here/nullable_locals/lenient.want"
# (The second time from the bodies kept.)
said lenient.flet > "$work/lenient-again.got"
check lenient-again "$work/lenient-again.got" "$here/nullable_locals/lenient.want"
for name in lenient places; do
    want=$here/nullable_locals/$name.txt
    (cd "$work/program" && timeout 300 "$frog" run --gc-warning off $name.flet > "$work/$name-llvm.out" 2> "$work/$name-llvm.log")
    check $name-llvm "$work/$name-llvm.out" "$want"
    (cd "$work/program" && timeout 300 "$frog" build --target web $name.flet -o "$work/$name-web" > "$work/$name-web.log" 2>&1)
    timeout 30 node "$here/shortcuts_web.mjs" "$work/$name-web/$name.js" > "$work/$name-web.out" 2>&1
    page=$here/nullable_locals/$name.web.txt
    [ -f "$page" ] || page=$want
    check $name-web "$work/$name-web.out" "$page"
    [ -n "$fletvm" ] || continue
    (cd "$work/program" && timeout 300 "$frog" build --bytecode $name.flet -o "$work/$name.fletbc" > "$work/$name-bytecode.log" 2>&1)
    FLETVM_FILE=$work/$name.fletbc timeout 30 "$fletvm" > "$work/$name-fletvm.out" 2>&1 < /dev/null
    check $name-fletvm "$work/$name-fletvm.out" "$want"
done

echo "$passed of $total checks passed"
[ "$passed" -eq "$total" ]
