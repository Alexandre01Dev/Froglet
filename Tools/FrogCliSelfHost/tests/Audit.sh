#!/usr/bin/env bash
# Proves `frog audit` (Tools/FrogCliSelfHost/src/Cli/Audit.flet) in the frog written in Froglet: what a project trusts
# without checking, read from its sources, project.pad and frog.lock. Each kind of item in both manifest formats and
# both output formats; what is left out (a hidden folder, a library with its own project.pad); a file that does not
# parse; audit.lock (--update, --strict, an item moved, an item new, an item gone, no lock); the exit status; nothing
# written but audit.lock. Also runs the commands of Examples/Froglet/audit/README.md on a copy and compares their
# output with the README's.
#
#   Tools/FrogCliSelfHost/tests/Audit.sh <native frog> <work folder>
#
# <native frog>: a frog built from Tools/FrogCliSelfHost (selfcompile.sh's frog-next). <work folder>: a new or empty
# folder; HOME and USERPROFILE point inside it. One line per check (`ok` or `FAIL`), then `N of M checks passed`; exit 0
# when all do. A few seconds.
set -u
usage="usage: Audit.sh <native frog> <work folder>"
frog=${1:?$usage}
work=${2:?$usage}
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
mkdir -p "$work"
work=$(cd "$work" && pwd)
if [ -n "$(ls -A "$work" 2>/dev/null)" ]; then
    echo "Audit.sh: $work is not empty" >&2
    exit 2
fi
mkdir -p "$work/home" "$work/cases"
export FROG_REPO_ROOT=$root HOME=$work/home USERPROFILE=$work/home
example=$root/Examples/Froglet/audit
c=$work/cases

passed=0; total=0
check() { # check <name> <condition as a command...>
    local name=$1; shift
    total=$((total + 1))
    if "$@" > /dev/null 2>&1; then passed=$((passed + 1)); echo "ok   $name"; else echo "FAIL $name"; fi
}
run() { # run <name> <folder> <frog arguments...>: output in $work/<name>.out, exit code in $work/<name>.exit
    local name=$1 dir=$2; shift 2
    (cd "$dir" && timeout 120 "$frog" "$@" < /dev/null > "$work/$name.out" 2>&1; echo $? > "$work/$name.exit")
}
has() { grep -qF -- "$2" "$work/$1.out"; }
lacks() { ! grep -qF -- "$2" "$work/$1.out"; }
exits() { [ "$(cat "$work/$1.exit")" = "$2" ]; }
fresh() { rm -rf "$c/$1"; cp -R "$example" "$c/$1"; }
tree_sum() { (cd "$1" && find . -type f ! -name audit.lock -exec sha256sum {} + | sort | sha256sum); }

# ── the example: every section, both formats, exit 0 without a lock ──
fresh plain
run plain "$c/plain" audit
check "plain: exit 0" exits plain 0
check "plain: the extern, its file and line" has plain 'geometry.flet:3  extern "m" fun cbrt(x: Float): Float'
check "plain: native m from project.pad" has plain "project.pad:4  native m"
check "plain: the capability line as written" has plain 'project.pad:5  capability fs-read "."'
check "plain: std.fs reaches fs" has plain "main.flet:3  std.fs (capability fs)"
check "plain: syntax.deny" has plain "project.pad:6  syntax.deny shortcuts.repeat"
check "plain: no dependency" has plain "Dependencies and their versions: none"
check "plain: the count line" has plain "audit: 5 items, no audit.lock"

run agent "$c/plain" audit --format agent
cat > "$work/agent.expected" <<'X'
foreign geometry.flet:3 extern "m" fun cbrt(x: Float): Float
native project.pad:4 native m
capability project.pad:5 capability fs-read "."
reaches main.flet:3 std.fs (capability fs)
checks project.pad:6 syntax.deny shortcuts.repeat
audit: 5 items, no audit.lock
X
check "agent: one line per item, then the count" cmp -s "$work/agent.out" "$work/agent.expected"

# ── a folder, a file, a missing path, no project ──
run byfile "$work" audit "$c/plain/geometry.flet" --format agent
check "a file: its project audited" has byfile "audit: 5 items"
run missing "$work" audit "$c/nowhere"
check "a missing path: exit 1" exits missing 1
check "a missing path: said" has missing "is neither a folder nor a file"
mkdir -p "$work/noproject"
run noproject "$work/noproject" audit
check "no project above: exit 1" exits noproject 1
check "no project above: said" has noproject "no project.pad in this folder or above it"

# ── audit.lock ──
fresh lock
before=$(tree_sum "$c/lock")
run strictnone "$c/lock" audit --strict
check "--strict without audit.lock: exit 1" exits strictnone 1
check "--strict without audit.lock: says how to write it" has strictnone "frog audit --update"
run update "$c/lock" audit --update
check "--update: exit 0" exits update 0
check "--update: the lock written" test -f "$c/lock/audit.lock"
check "--update: no line number in the lock" grep -qx 'extern geometry.flet extern "m" fun cbrt(x: Float): Float' "$c/lock/audit.lock"
check "--update: sorted" sh -c "grep -v '^#' '$c/lock/audit.lock' | sort -c"
check "audit writes nothing but audit.lock" test "$before" = "$(tree_sum "$c/lock")"
run strictok "$c/lock" audit --strict
check "--strict with a matching lock: exit 0" exits strictok 0
check "--strict with a matching lock: nothing new" has strictok "0 new since audit.lock, 0 gone"
# Moving code changes nothing: two lines added above the extern.
printf '// moved\n\n' | cat - "$c/lock/geometry.flet" > "$c/lock/g.tmp" && mv "$c/lock/g.tmp" "$c/lock/geometry.flet"
run moved "$c/lock" audit --strict --format agent
check "an extern moved: --strict still exit 0" exits moved 0
check "an extern moved: its new line shown" has moved "foreign geometry.flet:5 extern"
# A new extern: --strict fails and names it.
printf '\nexport extern "m" fun floor(x: Float): Float\n' >> "$c/lock/geometry.flet"
run strictnew "$c/lock" audit --strict --format agent
check "a new extern: --strict exit 1" exits strictnew 1
check "a new extern: marked [new]" has strictnew 'extern "m" fun floor(x: Float): Float [new]'
check "a new extern: counted" has strictnew "1 new since audit.lock, 0 gone"
check "a new extern: the old one not marked" lacks strictnew 'cbrt(x: Float): Float [new]'
run plainnew "$c/lock" audit
check "a new extern, plain: marked" has plainnew "[new since audit.lock]"
check "a new extern, plain (no --strict): exit 0" exits plainnew 0
# An item gone: reported, not a failure.
sed '/native m/d' "$c/lock/project.pad" > "$c/without" && mv "$c/without" "$c/lock/project.pad"
run gone "$c/lock" audit --strict --format agent
check "an item gone: listed" has gone "audit.lock gone native project.pad native m"
check "an item gone: counted" has gone "1 gone"

# ── the line format, dependencies, frog.lock, a library, a hidden folder ──
mkdir -p "$c/lines/lib/util" "$c/lines/.frog/packages/json" "$c/lines/build"
cat > "$c/lines/project.pad" <<'X'
project lines
include std
include std.process
native sqlite3
native lib linux-x64 native/libz.so
capability env "HOME", "PATH"
capabilities net
interop python
dependency json ^1.2.0
dependency util path lib/util
edition strict
contracts off
fix auto off
fix skip types
X
cat > "$c/lines/frog.lock" <<'X'
{
  "version": 1,
  "package": "lines",
  "packages": [
    { "name": "json", "version": "1.2.3", "capabilities": ["net"] },
    { "name": "util", "version": "0.1.0" }
  ]
}
X
cat > "$c/lines/main.flet" <<'X'
interop python
import python "math" as pymath
include std.process as process

extern "sqlite3" {
    handle Db close sqlite3_close
    const SQLITE_OK: Int = 0
    fun sqlite3_libversion_number(): Int
}

@allow(FLET2801, reason: "A generated adapter.")
fun adapt(value: Any): String {
    return String(value)
}

print(adapt(1))
X
printf 'fun f(): Int {\n    return 1\n' > "$c/lines/broken.flet"
printf '// declarations taken as written\n' > "$c/lines/Math.fleti"
printf 'project util\n' > "$c/lines/lib/util/project.pad"
printf 'export extern "c" fun abs(x: Int): Int\n' > "$c/lines/lib/util/util.flet"
printf 'export extern "c" fun labs(x: Int): Int\n' > "$c/lines/.frog/packages/json/json.flet"
printf 'export extern "c" fun llabs(x: Int): Int\n' > "$c/lines/build/out.flet"
run lines "$c/lines" audit --format agent
check "lines: exit 0" exits lines 0
check "lines: an extern block's handle" has lines 'foreign main.flet:6 extern "sqlite3" { handle Db close sqlite3_close }'
check "lines: an extern block's constant" has lines 'foreign main.flet:7 extern "sqlite3" { const SQLITE_OK: Int = 0 }'
check "lines: an extern block's function" has lines 'foreign main.flet:8 extern "sqlite3" { fun sqlite3_libversion_number(): Int }'
check "lines: import python" has lines 'foreign main.flet:2 import python "math" as pymath'
check "lines: the interop header" has lines "foreign main.flet:1 interop python"
check "lines: an interface file" has lines "foreign Math.fleti interface file"
check "lines: native sqlite3" has lines "native project.pad:4 native sqlite3"
check "lines: native lib" has lines "native project.pad:5 native lib linux-x64 native/libz.so"
check "lines: capability env, its words" has lines 'capability project.pad:6 capability env "HOME" "PATH"'
check "lines: capabilities net" has lines "capability project.pad:7 capabilities net"
check "lines: interop python in project.pad" has lines "capability project.pad:8 interop python"
check "lines: include std.process in project.pad" has lines "reaches project.pad:3 include std.process (capability process)"
check "lines: include std.process in code" has lines "reaches main.flet:3 std.process (capability process)"
check "lines: @allow" has lines 'checks main.flet:11 @allow(FLET2801, reason: "A generated adapter.")'
check "lines: edition" has lines "checks project.pad:11 edition strict"
check "lines: contracts" has lines "checks project.pad:12 contracts off"
check "lines: fix auto off" has lines "checks project.pad:13 fix auto off"
check "lines: fix skip" has lines "checks project.pad:14 fix skip types"
check "lines: a file that does not parse" has lines "checks broken.flet:3 does not parse"
check "lines: only that file" lacks lines "checks main.flet:8 does not parse"
check "lines: dependency json" has lines "dependency project.pad:9 json ^1.2.0"
check "lines: dependency util path" has lines "dependency project.pad:10 util path lib/util"
check "lines: frog.lock json, its version and grant" has lines "dependency frog.lock json 1.2.3 (granted net)"
check "lines: frog.lock util" has lines "dependency frog.lock util 0.1.0"
check "lines: a library with its own project.pad" has lines "dependency lib/util library with its own project.pad"
check "lines: not the library's extern" lacks lines "abs(x: Int)"
check "lines: not a hidden folder's extern" lacks lines "labs(x: Int)"
check "lines: not a build output's extern" lacks lines "llabs(x: Int)"

# ── files of other languages, named by a plain import, by their path or by their language ──
mkdir -p "$c/foreign/deep"
printf 'project foreign {\n    include std\n}\n' > "$c/foreign/project.pad"
printf 'int a(void);\n' > "$c/foreign/one.h"
printf 'pub fn b() {}\n' > "$c/foreign/deep/two.rs"
printf 'export fun c(): Int { return 1; }\n' > "$c/foreign/three.flet"
printf 'import one.{a}\ninclude deep.two as two;\ninclude "deep/two.rs" as again;\nimport c "one.h" as raw\nimport three.{c}\n' > "$c/foreign/main.flet"
run foreign "$c/foreign" audit --format agent
check "foreign: a C file by an import" has foreign "foreign main.flet:1 import one.{a} (C: one.h)"
check "foreign: a Rust file by an include" has foreign "foreign main.flet:2 include deep.two as two (Rust: two.rs)"
check "foreign: a Rust file by its path" has foreign 'foreign main.flet:3 include "deep/two.rs" as again (Rust: two.rs)'
check "foreign: by its language" has foreign 'foreign main.flet:4 import c "one.h" as raw'
check "foreign: not a Froglet module" lacks foreign "main.flet:5"

# ── the block format ──
mkdir -p "$c/block"
cat > "$c/block/project.pad" <<'X'
// comment: capability net "not this"
project block {
    include std
    native m, kernel32
    native lib {
        linux-x64 = "native/libx.so"
    }
    capability net "https://api.example.org", "localhost:8080"
    syntax = [pool]
    syntax.deny = [shortcuts.slice, shortcuts.range]
    extensions = ["packages/flint"]
    fix {
        skip = [types, lists]
        auto = off
    }
    dependencies {
        json = "^1.2.0", frogengine.gpu = "^0.3"
        util { path = "../util" }
        work { version = "^1.0", registry = work }
    }
    forbid net, process
    native zlib { source = "vendor", files = ["z.c"] }
    native helper { cargo = "helper" }
    sandbox { env = ["NO_COLOR"] }
}
X
printf 'print("block")\n' > "$c/block/main.flet"
run block "$c/block" audit --format agent
check "block: no item from a comment" lacks block "not this"
check "block: native m" has block "native project.pad:4 native m"
check "block: native kernel32" has block "native project.pad:4 native kernel32"
check "block: native zlib, built from sources" has block 'native project.pad:22 native zlib source "vendor"'
check "block: native helper, built by cargo" has block 'native project.pad:23 native helper cargo "helper"'
check "block: native lib's platform" has block 'native project.pad:6 native lib linux-x64 "native/libx.so"'
check "block: capability net, both endpoints" has block 'capability project.pad:8 capability net "https://api.example.org" "localhost:8080"'
check "block: syntax pool" has block "checks project.pad:9 syntax pool"
check "block: syntax.deny, one item a name" has block "checks project.pad:10 syntax.deny shortcuts.range"
check "block: extensions" has block "checks project.pad:11 extensions packages/flint"
check "block: fix skip" has block "checks project.pad:13 fix skip lists"
check "block: fix auto" has block "checks project.pad:14 fix auto off"
check "block: dependency json" has block 'dependency project.pad:17 json "^1.2.0"'
check "block: a dotted dependency" has block 'dependency project.pad:17 frogengine.gpu "^0.3"'
check "block: a path dependency" has block 'dependency project.pad:18 util path "../util"'
check "block: a registry dependency" has block 'dependency project.pad:19 work version "^1.0", registry work'
check "block: forbid and sandbox are not trust" lacks block "forbid"

# ── the README of the example: its commands, its outputs ──
readme=$example/README.md
expected() { awk -v name="$1" '$0 == "<!-- output: " name " -->" { on = 1; next } on && /^```/ { if (inside) exit; inside = 1; next } on && inside { print }' "$readme"; }
rm -rf /tmp/audit-demo && cp -R "$example" /tmp/audit-demo
(cd /tmp/audit-demo && "$frog" check main.flet; echo "exit $?") > "$work/readme-check.out" 2>&1
(cd /tmp/audit-demo && "$frog" audit; echo "exit $?") > "$work/readme-human.out" 2>&1
(cd /tmp/audit-demo && "$frog" audit --format agent; echo "exit $?") > "$work/readme-agent.out" 2>&1
(cd /tmp/audit-demo && "$frog" audit --update; echo "exit $?") > "$work/readme-update.out" 2>&1
(cd /tmp/audit-demo && "$frog" audit --strict --format agent; echo "exit $?") > "$work/readme-strict.out" 2>&1
printf '\nexport extern "m" fun floor(x: Float): Float\n' >> /tmp/audit-demo/geometry.flet
(cd /tmp/audit-demo && "$frog" audit --strict --format agent; echo "exit $?") > "$work/readme-new.out" 2>&1
rm -rf /tmp/audit-demo
for name in check human agent update strict new; do
    expected "$name" > "$work/readme-$name.expected"
    check "README: output '$name'" sh -c "[ -s '$work/readme-$name.expected' ] && cmp -s '$work/readme-$name.out' '$work/readme-$name.expected'"
done

echo "$passed of $total checks passed"
[ "$passed" = "$total" ]
