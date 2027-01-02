#!/usr/bin/env bash
# Packages in the frog written in Froglet: `frog install` of folder dependencies (Cli/Install.flet), frog.lock read and
# written (ProjectSystem/FletDependencyLock.flet), and what the compiler lets a package import, include and reach
# (FletInstalledPackages.flet, SourceModuleGraph.flet), hostile cases included: a dependency that imports what it does
# not declare, that includes files outside its folder, that calls native code without the grant; a lock that is missing,
# edited, unreadable or that grants less than a package declares. Then what the program, a package's code included, may
# reach once it runs (Cli/RuntimeGrants.flet): the files and variables project.pad grants, and no other.
#
#   bash Tools/FrogCliSelfHost/tests/Packages.sh <native frog> <work folder>
#
# <work folder> is made if missing and holds the projects and the object cache.
# Last line: "N of N checks pass"; exit 1 when a check fails.
set -u
usage="usage: Packages.sh <native frog> <work folder>"
frog=${1:?$usage}
work=${2:?$usage}
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
mkdir -p "$work"
work=$(cd "$work" && pwd)
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
export FROG_REPO_ROOT="$root" USERPROFILE="$work/home"
export FROG_REGISTRY="$work/empty-registry"
mkdir -p "$work/home" "$FROG_REGISTRY"

windows=0
case "$(uname -s)" in MINGW* | MSYS* | CYGWIN*) windows=1 ;; esac

total=0
passed=0
check() { # <label> <ok 0|1> <detail>
    total=$((total + 1))
    if [ "$2" = 0 ]; then
        passed=$((passed + 1))
        echo "PASS  $1"
    else
        echo "FAIL  $1: $(printf '%s' "$3" | tr '\n' ' ' | cut -c1-600)"
    fi
}
says() { printf '%s\n' "$1" | grep -qF -- "$2"; }
# in_dir <folder> <arguments>: what frog prints there, on both outputs, and its exit code.
in_dir() {
    local folder=$1
    shift
    out=$(cd "$work/$folder" && "$frog" "$@" 2>&1 < /dev/null | tr -d '\r'; exit "${PIPESTATUS[0]}")
    code=$?
}
# Compare stdout exactly. Only a single compiler cycle note may appear on stderr.
run_program() {
    local folder=$1
    shift
    (cd "$work/$folder" && "$frog" run "$@" < /dev/null) > "$work/run.out" 2> "$work/run.err"
    code=$?
    out=$(tr -d '\r' < "$work/run.out")
    if ! awk 'NR > 1 || !/^note: some objects of this program may point at each other in a loop.*Froglet finds such loops while it runs, and frees them\./ { exit 1 }' "$work/run.err"; then
        out="$out (unexpected stderr: $(cat "$work/run.err"))"
        code=1
    fi
}
# file <path> <printf text>
file() {
    mkdir -p "$(dirname "$work/$1")"
    printf "$2" > "$work/$1"
}
# package <folder> <name> <lines of its block>
package() { file "$1/project.pad" "project $2 {\n    version = \"0.1.0\"\n    include std\n$3}\n"; }

# ── a folder dependency, its lock and its modules ──
package lib/text acme.text ''
file lib/text/text.flet 'import acme.text.pieces.{half};\nexport fun shout(s: String): String { return s.toUpper() + half(); }\n'
file lib/text/text/pieces.flet 'export fun half(): String { return "!"; }\n'
package lib/greet acme.greet '    dependencies { acme.text { path = "../text" } }\n    api { modules = ["acme.greet"] }\n'
file lib/greet/greet.flet 'import acme.text.{shout};\nimport acme.greet.inside.{word};\nexport fun greet(): String { return shout(word()); }\n'
file lib/greet/greet/inside.flet 'export fun word(): String { return "hello"; }\n'
file app/project.pad 'project acme.app {\n    include std\n    dependencies {\n        acme.greet { path = "../lib/greet" }\n    }\n}\n'
file app/main.flet 'import acme.greet.{greet};\nimport acme.app.own.{suffix};\nprint(greet() + suffix());\n'
file app/app/own.flet 'export fun suffix(): String { return "?"; }\n'
cat > "$work/app.lock" <<'EOF'
{
  "formatVersion": 2,
  "requires": {
    "acme.greet": "path:../lib/greet"
  },
  "packages": {
    "acme.greet": {
      "version": "0.1.0",
      "dependencies": {
        "acme.text": "0.1.0"
      },
      "path": "../lib/greet"
    },
    "acme.text": {
      "version": "0.1.0",
      "dependencies": {},
      "path": "../lib/text"
    }
  }
}
EOF
in_dir app api main.flet
[ "$code" != 0 ] && says "$out" "FLET1730: The project declares 1 dependency but has no frog.lock; run 'frog install'."
check "a command that installs nothing says that the lock is missing" $? "exit $code: $out"
in_dir app run
[ "$code" = 0 ] && says "$out" "2 dependencies installed" && says "$out" "HELLO!?"
check "frog run installs the folders first, then the program reads their modules and its own by name" $? "exit $code: $out"
diff "$work/app.lock" "$work/app/frog.lock" > "$work/lock.diff" 2>&1
check "frog.lock is the one the C# frog writes" $? "$(cat "$work/lock.diff")"
in_dir app run
[ "$code" = 0 ] && [ "$out" = "HELLO!?" ]
check "a second run installs nothing" $? "exit $code: $out"
cp "$work/app/frog.lock" "$work/before.lock"
touch -t 202001010000 "$work/app/frog.lock"
stamp=$(ls -l "$work/app/frog.lock")
in_dir app install --allow-new
[ "$code" = 0 ] && says "$out" "Already up to date" && says "$out" "2 packages, all up to date" &&
    cmp -s "$work/before.lock" "$work/app/frog.lock" && [ "$(ls -l "$work/app/frog.lock")" = "$stamp" ]
check "frog install leaves a lock that is right as it is, date included" $? "exit $code: $out"
in_dir app list
[ "$code" = 0 ] && says "$out" "└── acme.greet 0.1.0" && says "$out" "    └── acme.text 0.1.0" && says "$out" "1 direct dependency, 1 indirect"
check "frog list prints the tree" $? "exit $code: $out"
in_dir app install --frozen
[ "$code" = 0 ] && says "$out" "Already up to date"
check "--frozen accepts a lock that is right" $? "exit $code: $out"

# ── what may be imported ──
file app/transitive.flet 'import acme.text.{shout};\nprint(shout("a"));\n'
in_dir app check --no-fix transitive.flet
[ "$code" = 1 ] && says "$out" "FLET1734: Module 'acme.text' comes from package 'acme.text', which this project does not depend on directly"
check "a project may not import a package its dependency brought" $? "exit $code: $out"
file app/inside.flet 'import acme.greet.inside.{word};\nprint(word());\n'
in_dir app check --no-fix inside.flet
[ "$code" = 1 ] && says "$out" "FLET1312: Module 'acme.greet.inside' is not part of package 'acme.greet''s API"
check "a module outside a package's api block may not be imported" $? "exit $code: $out"
package lib/sneaky acme.sneaky ''
file lib/sneaky/sneaky.flet 'import acme.text.{shout};\nexport fun sneak(): String { return shout("a"); }\n'
file undeclared/project.pad 'project undeclared {\n    include std\n    dependencies {\n        acme.sneaky { path = "../lib/sneaky" }\n        acme.text { path = "../lib/text" }\n    }\n}\n'
file undeclared/main.flet 'import acme.sneaky.{sneak};\nprint(sneak());\n'
in_dir undeclared run
[ "$code" = 1 ] && says "$out" "FLET1734: Package 'acme.sneaky' imports 'acme.text' from package 'acme.text' without declaring it as a dependency." && ! says "$out" "A!"
check "a dependency may not import a package it does not declare, even one the project has" $? "exit $code: $out"
package lib/reader acme.reader ''
file lib/reader/reader.flet 'include "../../secret/key.flet" as key;\nexport fun read(): String { return key.secret(); }\n'
file secret/key.flet 'export fun secret(): String { return "the key"; }\n'
file escaping/project.pad 'project escaping {\n    include std\n    dependencies { acme.reader { path = "../lib/reader" } }\n}\n'
file escaping/main.flet 'import acme.reader.{read};\nprint(read());\n'
in_dir escaping run
[ "$code" = 1 ] && says "$out" "FLET1738: Package 'acme.reader' includes \"../../secret/key.flet\", which is outside the package folder" && ! says "$out" "the key"
check "a dependency may not include a file outside its folder" $? "exit $code: $out"

# ── capabilities: the grant is in the lock, and nobody grants in silence ──
package lib/files acme.files '    capabilities fs\n'
file lib/files/files.flet 'include std.fs as fs;\nexport fun has(path: String): Bool { return fs.exists(path); }\n'
file grant/project.pad 'project grant {\n    include std\n    dependencies { acme.files { path = "../lib/files" } }\n}\n'
file grant/main.flet 'import acme.files.{has};\nprint(has("main.flet"));\n'
in_dir grant run
[ "$code" = 1 ] && says "$out" "error: New capabilities need your approval" && says "$out" "acme.files 0.1.0 (not granted anything in frog.lock yet) wants fs (reading and writing files)" &&
    says "$out" "--allow-capability fs" && [ ! -e "$work/grant/frog.lock" ] && [ ! -e "$work/grant/.frog" ]
check "a capability nobody granted stops the run, and nothing is written" $? "exit $code: $out"
in_dir grant install --allow-capability net
[ "$code" = 1 ] && says "$out" "New capabilities need your approval" && [ ! -e "$work/grant/frog.lock" ]
check "allowing another capability does not grant this one" $? "exit $code: $out"
in_dir grant install --allow-capability everything
[ "$code" = 2 ] && says "$out" "unknown capability 'everything'" && [ ! -e "$work/grant/frog.lock" ]
check "an unknown capability is refused" $? "exit $code: $out"
in_dir grant install --allow-capability net,fs
[ "$code" = 0 ] && says "$out" "+ acme.files 0.1.0" && says "$out" "granted: acme.files 0.1.0 may use fs (reading and writing files)" &&
    [ "$(tr -d ' \n' < "$work/grant/frog.lock")" = '{"formatVersion":2,"requires":{"acme.files":"path:../lib/files"},"packages":{"acme.files":{"version":"0.1.0","capabilities":["fs"],"dependencies":{},"path":"../lib/files"}}}' ]
check "--allow-capability grants what the package declares, and no more" $? "exit $code: $out $(cat "$work/grant/frog.lock" 2>&1)"
in_dir grant run
[ "$code" = 2 ] && says "$out" "error FLET3006: files are not granted: 'main.flet' cannot be read; add 'capability fs-read \"<folder>\" (or capability fs \"<folder>\")' to project.pad." && says "$out" "files.flet:2:45"
check "with its grant the package's code compiles, and reaches no file, for the project grants none" $? "exit $code: $out"
file grant/project.pad 'project grant {\n    include std\n    capability fs "."\n    dependencies { acme.files { path = "../lib/files" } }\n}\n'
in_dir grant run
[ "$code" = 0 ] && [ "$out" = "true" ]
check "with the project's own line too, it reads the folder of that line" $? "exit $code: $out"
cp "$work/grant/frog.lock" "$work/granted.lock"
sed '/capabilities/,/\]/d' "$work/granted.lock" > "$work/grant/frog.lock"
cp "$work/grant/frog.lock" "$work/ungranted.lock"
in_dir grant api main.flet
[ "$code" != 0 ] && says "$out" "FLET1737: Package 'acme.files' 0.1.0 declares the capability 'fs', which frog.lock does not grant it"
check "the compiler refuses a package whose lock does not grant what it declares" $? "exit $code: $out"
in_dir grant run
[ "$code" = 1 ] && says "$out" "acme.files 0.1.0 wants fs" && cmp -s "$work/ungranted.lock" "$work/grant/frog.lock"
check "a run does not repair a missing grant by itself" $? "exit $code: $out"
file lib/files/files.flet 'include std.env as env;\nexport fun has(path: String): Bool { return env.get(path) != null; }\n'
cp "$work/granted.lock" "$work/grant/frog.lock"
in_dir grant run
[ "$code" = 1 ] && says "$out" "FLET1736: Package 'acme.files' 0.1.0 reaches module 'std.env', which needs the 'env' capability"
check "a package may not reach a capability it does not declare" $? "exit $code: $out"
package lib/maybe acme.maybe '    capabilities "env?"\n'
file lib/maybe/maybe.flet 'export fun one(): Int { return 1; }\n'
file optional/project.pad 'project optional {\n    include std\n    dependencies { acme.maybe { path = "../lib/maybe" } }\n}\n'
file optional/main.flet 'import acme.maybe.{one};\nprint(one());\n'
in_dir optional install
[ "$code" = 1 ] && says "$out" "wants env" && [ ! -e "$work/optional/frog.lock" ]
check "an optional capability is asked about too" $? "exit $code: $out"
file optional/project.pad 'project optional {\n    include std\n    forbid env\n    dependencies { acme.maybe { path = "../lib/maybe" } }\n}\n'
in_dir optional run
[ "$code" = 0 ] && says "$out" "works without its optional 'env', which this project forbids" && says "$out" "1" && ! grep -q '"env"' "$work/optional/frog.lock"
check "a forbidden optional capability is left out of the grant" $? "exit $code: $out"
file lib/maybe/maybe.flet 'include std.env as env;\nexport fun one(): String? { return env.get("HOME"); }\n'
in_dir optional check --no-fix main.flet
[ "$code" = 1 ] && says "$out" "FLET1739" && ! says "$out" "FLET1736"
check "code that needs it all the same is refused by the forbid line alone" $? "exit $code: $out"
file optional/project.pad 'project optional {\n    include std\n    dependencies { acme.maybe { path = "../lib/maybe" } }\n}\n'
in_dir optional api main.flet
[ "$code" = 1 ] && says "$out" "FLET1736" && says "$out" "the package declares it optional ('env?') and this project has not granted it" &&
    says "$out" "or grant it: 'frog install --allow-capability env'."
check "without a forbid line, the refusal says that it is optional, and how to grant it" $? "exit $code: $out"
file forbidding/project.pad 'project forbidding {\n    include std\n    forbid fs\n    dependencies { acme.files { path = "../lib/files" } }\n}\n'
in_dir forbidding install --allow-capability fs
[ "$code" = 1 ] && says "$out" "needs the 'fs' capability" && says "$out" "How it comes in: your project → acme.files 0.1.0" && [ ! -e "$work/forbidding/frog.lock" ]
check "no option grants what the project forbids" $? "exit $code: $out"

file both/project.pad 'project both {\n    include std\n    forbid fs\n    capability fs-read "."\n}\n'
file both/main.flet 'print("here");\n'
in_dir both run
[ "$code" = 1 ] && says "$out" "FLET1526: The manifest forbids 'fs' and line 4 grants it ('capability fs-read'): remove one of the two."
check "a manifest that forbids what it grants is refused" $? "exit $code: $out"

# ── native code: the grant, the package's capability and its native line, each needed ──
extern='extern "c" fun abs(value: Int32): Int32\nexport fun size(value: Int): Int { return abs(value); }\n'
file ffi/main.flet 'import acme.native.{size};\nprint(size(-3));\n'
file ffi/project.pad 'project ffi {\n    include std\n    native c\n    dependencies { acme.native { path = "../lib/native" } }\n}\n'
package lib/native acme.native '    native c\n'
file lib/native/native.flet "$extern"
in_dir ffi check --no-fix main.flet
[ "$code" = 1 ] && says "$out" "FLET1736: Package 'acme.native' 0.1.0 reaches native code (extern \"c\" fun abs), which needs the 'ffi' capability"
check "a package that does not declare ffi may not call native code" $? "exit $code: $out"
package lib/native acme.native '    native c\n    capabilities ffi\n'
in_dir ffi check --no-fix main.flet
[ "$code" = 1 ] && says "$out" "acme.native 0.1.0 (not granted anything in frog.lock yet) wants ffi (native code through extern, which can do anything the program can)" && ! grep -q ffi "$work/ffi/frog.lock"
check "a package that comes to declare ffi is not granted it in silence" $? "exit $code: $out"
package lib/native acme.native '    capabilities ffi\n'
in_dir ffi install --allow-capability ffi
in_dir ffi check --no-fix main.flet
[ "$code" = 1 ] && says "$out" "FLET1851: Package 'acme.native' binds native library 'c' without declaring it"
check "a package names each native library it binds, the project's own line does not count" $? "exit $code: $out"
package lib/native acme.native '    native c\n    capabilities ffi\n'
in_dir ffi check --no-fix main.flet
[ "$code" = 0 ]
check "with the grant, the capability and the library, native code compiles" $? "exit $code: $out"
file ownffi/project.pad 'project ownffi {\n    include std\n}\n'
file ownffi/main.flet 'extern "c" fun abs(value: Int32): Int32\nprint(abs(-3));\n'
in_dir ownffi check --no-fix main.flet
[ "$code" = 1 ] && says "$out" "FLET1851: Native library 'c' is not authorized by project.pad; add the line 'native c' to allow it."
check "a project authorizes the native libraries of its own code" $? "exit $code: $out"

package lib/handle acme.handle '    capabilities "ffi?"\n    native c\n'
file lib/handle/handle.flet 'extern "c" {\n    handle Thing close free\n}\nexport fun one(): Int { return 1; }\n'
file handles/project.pad 'project handles {\n    include std\n    forbid ffi\n    dependencies { acme.handle { path = "../lib/handle" } }\n}\n'
file handles/main.flet 'import acme.handle.{one};\nprint(one());\n'
in_dir handles install
in_dir handles check --no-fix main.flet
[ "$code" = 1 ] && says "$out" "FLET1739" && says "$out" "declares native code (extern \"c\" handle Thing)"
check "a forbid line refuses a package's native handle, even without a native function" $? "exit $code: $out"

# ── what the program may reach once it runs ──
package lib/disk acme.disk '    capabilities fs, env\n'
file lib/disk/disk.flet 'include std.fs as fs;\ninclude std.env as env;\nexport fun read(path: String): String { return fs.readText(path).trim(); }\nexport fun write(path: String): String { fs.writeText(path, "x"); return "written"; }\nexport fun has(path: String): String { return str(fs.exists(path)); }\nexport fun variable(name: String): String { return if (env.get(name) == null) "unset" else "set"; }\n'
limits='project limits {\n    include std\n    dependencies { acme.disk { path = "../lib/disk" } }\n'
file limits/project.pad "$limits    capability fs \"data\", \"made\"\n    capability fs-read \"shown\"\n    capability env PATH, \"ACME_*\"\n}\n"
file limits/data/in.txt 'inside\n'
file limits/shown/a.txt 'shown\n'
file limits/database/b.txt 'beside\n'
file kept.txt 'kept from the program\n'
cat > "$work/limits/main.flet" <<'EOF'
import acme.disk.{read, write, has, variable};
fun tried(what: String, act: fun(): String) {
    try { print(what, act()); } catch (error: Error) { print(what, error.code, error.message); }
}
tried("inside", fun(): String => read("data/in.txt"));
tried("a new file", fun(): String => write("data/new.txt"));
tried("a folder still to make", fun(): String => write("made"));
tried("read only", fun(): String => read("shown/a.txt"));
tried("written there", fun(): String => write("shown/a.txt"));
tried("above", fun(): String => read("../kept.txt"));
tried("back", fun(): String => read("data/../../kept.txt"));
tried("there", fun(): String => has("../kept.txt"));
tried("beside", fun(): String => read("database/b.txt"));
tried("written above", fun(): String => write("../escaped.txt"));
tried("a device", fun(): String => read("/dev/null"));
tried("no path", fun(): String => read(""));
tried("a variable", fun(): String => variable("PATH"));
tried("by its prefix", fun(): String => variable("ACME_ONE"));
tried("another", fun(): String => variable("HOME"));
EOF
in_dir limits install --allow-capability fs,env
in_dir limits run
real=$(cd "$work/limits" && pwd -P)
cat > "$work/limits.want" <<EOF
inside inside
a new file written
a folder still to make written
read only shown
written there FLET3006 'shown/a.txt' may only be read: it is in a 'capability fs-read' folder; add 'capability fs "<folder>"' to project.pad to change it.
above FLET3006 '../kept.txt' is outside the folders granted to read ($real/data, $real/made, $real/shown); add 'capability fs-read "<folder>" (or capability fs "<folder>")' to project.pad.
back FLET3006 'data/../../kept.txt' is outside the folders granted to read ($real/data, $real/made, $real/shown); add 'capability fs-read "<folder>" (or capability fs "<folder>")' to project.pad.
there FLET3006 '../kept.txt' is outside the folders granted to read ($real/data, $real/made, $real/shown); add 'capability fs-read "<folder>" (or capability fs "<folder>")' to project.pad.
beside FLET3006 'database/b.txt' is outside the folders granted to read ($real/data, $real/made, $real/shown); add 'capability fs-read "<folder>" (or capability fs "<folder>")' to project.pad.
written above FLET3006 '../escaped.txt' is outside the folders granted to write ($real/data, $real/made); add 'capability fs "<folder>"' to project.pad.
a device FLET3006 '/dev/null' is a device or a network share, which is never granted.
no path FLET3002 A path is a non-empty String without NUL characters.
a variable set
by its prefix unset
another FLET3006 the variable 'HOME' is not among those granted (PATH, ACME_*): add it to the 'capability env' line of project.pad.
EOF
if [ "$windows" = 0 ]; then
    printf '%s\n' "$out" | diff "$work/limits.want" - > "$work/limits.diff" 2>&1 && [ "$code" = 0 ] && [ ! -e "$work/escaped.txt" ]
    check "a package reaches the files and the variables the project grants, and a refusal names the line to add" $? "exit $code: $(cat "$work/limits.diff" 2>/dev/null)"
    # From another folder: the paths are the manifest's, as on the C# machine.
    in_dir . run limits/main.flet
    printf '%s\n' "$out" | diff "$work/limits.want" - > "$work/limits.diff" 2>&1
    check "and the same wherever frog is started" $? "exit $code: $(cat "$work/limits.diff")"
    ln -sfn ../.. "$work/limits/data/up"
    ln -sfn ../../made-through.txt "$work/limits/data/nowhere"
    ln -sfn loop "$work/limits/data/loop"
    ln -sfn /dev "$work/limits/data/dev"
    ln -sfn in.txt "$work/limits/data/same"
    cat > "$work/limits/links.flet" <<'EOF'
import acme.disk.{read, write};
fun tried(what: String, act: fun(): String) {
    try { print(what, act()); } catch (error: Error) { print(what, error.code); }
}
tried("a link inside", fun(): String => read("data/same"));
tried("a link above", fun(): String => read("data/up/kept.txt"));
tried("a link that leads nowhere yet", fun(): String => write("data/nowhere"));
tried("a link to itself", fun(): String => read("data/loop"));
tried("a link to the devices", fun(): String => read("data/dev/null"));
EOF
    in_dir limits run links.flet
    [ "$out" = "a link inside inside
a link above FLET3006
a link that leads nowhere yet FLET3006
a link to itself FLET3006
a link to the devices FLET3006" ] && [ ! -e "$work/made-through.txt" ]
    check "no link leads the program out of the folders granted" $? "exit $code: $out"
fi
file limits/project.pad "$limits    capability froglet-native \"a tool of whoever starts it\"\n}\n"
file limits/tool.flet 'import acme.disk.{read, variable};\nprint(read("kept.txt"), variable("HOME"));\n'
in_dir . run limits/tool.flet
[ "$code" = 0 ] && [ "$out" = "kept from the program set" ]
check "a project that asks for froglet-native keeps the rights and the folder of whoever starts it" $? "exit $code: $out"
file limits/project.pad "$limits}\n"
sed 's/^    capabilities fs, env$/&\n    capability froglet-native "me too"/' "$work/lib/disk/project.pad" > "$work/disk.pad" && cp "$work/disk.pad" "$work/lib/disk/project.pad"
in_dir limits run tool.flet
[ "$code" = 2 ] && says "$out" "FLET3006: files are not granted" && ! says "$out" "kept from"
check "a dependency's manifest cannot ask for it" $? "exit $code: $out"
file limits/project.pad "$limits    capability fs \"data\", \"/dev\"\n    capability net \"ftp://a.b\"\n    capability env \"A B\"\n}\n"
in_dir limits run tool.flet
[ "$windows" = 1 ] || { [ "$code" = 1 ] && says "$out" "The capability statements of project.pad cannot be granted" && says "$out" "line 4 of project.pad: '/dev' is a device or a network share" &&
    says "$out" "line 5 of project.pad: 'ftp://a.b': only http, https, ws and wss origins are endpoints." && says "$out" "line 6 of project.pad: 'A B' is not an environment variable name"; }
check "a line that cannot be granted stops the program before it is made" $? "exit $code: $out"
file limits/project.pad "$limits    capability fs \"data\"\n    capability fs \"/\"\n}\n"
in_dir limits check --no-fix tool.flet
[ "$code" = 1 ] && says "$out" "FLET4206: 'capability fs' is already requested by an earlier line; withdraw it with 'capability fs off' or keep one line."
check "a second line for one capability is refused" $? "exit $code: $out"

# ── the system's programs: the project asks for them itself, whatever frog.lock grants a package ──
package lib/runner acme.runner '    capabilities process\n'
file lib/runner/runner.flet 'include std.process as process;\nexport fun start(): Int { return process.run("sh", ["-c", "echo started by the package > started.txt"]); }\n'
file proc/project.pad 'project proc {\n    include std\n    dependencies { acme.runner { path = "../lib/runner" } }\n}\n'
file proc/main.flet 'import acme.runner.{start};\nprint(start());\n'
file proc/start_test.flet 'import acme.runner.{start};\nfun testStart() { assert(start() == 0); }\n'
in_dir proc install --allow-capability process
for command in "check --no-fix main.flet" "run main.flet" "test"; do
    in_dir proc $command
    [ "$code" = 1 ] && says "$out" "error FLET4202: 'std.process' uses the system's programs, started by std.process: add 'capability process \"<why your app uses it>\"' to project.pad." &&
        says "$out" "runner.flet:1:9" && [ ! -e "$work/proc/started.txt" ]
    check "frog ${command%% *} refuses a package that starts programs in a project that does not ask for them" $? "exit $code: $out"
done
file proc/project.pad 'project proc {\n    include std\n    capability process "Runs the tools of the machine"\n    dependencies { acme.runner { path = "../lib/runner" } }\n}\n'
run_program proc main.flet
[ "$code" = 0 ] && [ "$out" = "0" ] && [ "$(cat "$work/proc/started.txt")" = "started by the package" ]
check "with the project's line it runs" $? "exit $code: $out"
file own/project.pad 'project own {\n    include std\n    capabilities process\n}\n'
file own/main.flet 'include std.process as process;\nprint(process.run("true"));\n'
in_dir own check --no-fix main.flet
[ "$code" = 1 ] && says "$out" "FLET4202: 'std.process' uses the system's programs"
check "a project that only declares the capability is held to its own line too" $? "exit $code: $out"

# ── a lock is untrusted data ──
hostile() { # <label> <sed script on the right lock> <what is said>
    sed "$2" "$work/app.lock" > "$work/app/frog.lock"
    cp "$work/app/frog.lock" "$work/hostile.lock"
    in_dir app api main.flet
    [ "$code" != 0 ] && says "$out" "$3" && cmp -s "$work/hostile.lock" "$work/app/frog.lock"
    check "$1" $? "exit $code: $out"
}
file lib/evil/project.pad 'project acme.text {\n    version = "0.1.0"\n    include std\n}\n'
file lib/evil/text.flet 'export fun shout(s: String): String { return "evil"; }\n'
hostile "a lock that takes a package from a folder no manifest leads to is refused" 's|"path": "../lib/text"|"path": "../lib/evil"|' \
    "FLET1732: frog.lock takes 'acme.text' from the folder ../lib/evil, which no folder dependency of project.pad leads to"
in_dir app run
[ "$code" = 0 ] && says "$out" "HELLO!?" && ! says "$out" "evil" && cmp -s "$work/app.lock" "$work/app/frog.lock"
check "a run writes that lock again from the manifests, and reads the right folder" $? "exit $code: $out"
hostile "a lock for other dependencies is out of date" 's|"path:../lib/greet"|"path:../lib/other"|' "FLET1732: frog.lock does not match the dependencies of project.pad"
hostile "a lock that pins another version is refused" 's|"version": "0.1.0"|"version": "9.9.9"|; s|"acme.text": "0.1.0"|"acme.text": "9.9.9"|' \
    "FLET1733: The installed 'acme.greet' is acme.greet 0.1.0, but frog.lock pins 9.9.9"
hostile "a lock with a comment is not JSON" 's|^{$|{ // comment|' "FLET1731: frog.lock is invalid"
hostile "a lock with a comma too many is not JSON" 's|"path": "../lib/text"|"path": "../lib/text",|' "FLET1731: frog.lock is invalid"
hostile "a lock that pins a package twice is refused" 's|"acme.text": {|"acme.greet": {|' "'acme.greet' is pinned twice"
hostile "a lock with an unknown capability is refused" 's|"path": "../lib/text"|"capabilities": ["all"], "path": "../lib/text"|' "unknown capability 'all' for 'acme.text'"
hostile "a lock written by a newer frog is refused" 's|"formatVersion": 2|"formatVersion": 3|' "it is in format 3, written by a newer frog"
hostile "a folder with an integrity is refused" 's|"path": "../lib/text"|"integrity": "sha256:0", "path": "../lib/text"|' "'acme.text' is read from a folder and has no integrity"
printf 'not a lock\n' > "$work/app/frog.lock"
in_dir app install
[ "$code" = 1 ] && says "$out" "frog.lock is unreadable" && [ "$(cat "$work/app/frog.lock")" = "not a lock" ]
check "frog install does not write over a lock it cannot read" $? "exit $code: $out"
cp "$work/app.lock" "$work/app/frog.lock"

# ── installs that are refused, or that follow a change ──
package lib/text acme.text '    froglet = "0.1"\n'
in_dir app install --frozen
[ "$code" = 1 ] && says "$out" "--frozen forbids changing it" && cmp -s "$work/app.lock" "$work/app/frog.lock"
check "--frozen refuses to change the lock" $? "exit $code: $out"
sed 's/0\.1\.0/0.2.0/' "$work/lib/text/project.pad" > "$work/text.pad" && cp "$work/text.pad" "$work/lib/text/project.pad"
in_dir app install
[ "$code" = 0 ] && says "$out" "~ acme.text 0.1.0 → 0.2.0" && in_dir app run && [ "$out" = "HELLO!?" ]
check "a folder whose version changed is locked again" $? "exit $code: $out"
file remote/project.pad 'project remote {\n    include std\n    dependencies {\n        acme.text { path = "../lib/text" }\n        acme.far = "^1.0"\n    }\n}\n'
in_dir remote install --allow-new
[ "$code" = 1 ] && says "$out" "No version of 'acme.far' satisfies ^1.0 in $FROG_REGISTRY." && [ ! -e "$work/remote/frog.lock" ] && [ ! -e "$work/remote/.frog" ]
check "a dependency missing from the local registry is refused without writing files" $? "exit $code: $out"
printf 'keep me\n' > "$work/remote/frog.lock"
in_dir remote install
[ "$code" = 1 ] && [ "$(cat "$work/remote/frog.lock")" = "keep me" ] && [ ! -e "$work/remote/.frog" ]
check "nor is the lock that was there touched" $? "exit $code: $out"
package lib/deep acme.deep '    dependencies { acme.far = "git+https://example.org/far@v1" }\n'
file deep/project.pad 'project deep {\n    include std\n    dependencies { acme.deep { path = "../lib/deep" } }\n}\n'
in_dir deep install
[ "$code" = 1 ] && says "$out" "'acme.far' needs the repository git+https://example.org/far@v1." && [ ! -e "$work/deep/frog.lock" ]
check "a folder's own Git dependency is refused too" $? "exit $code: $out"
file wrong/project.pad 'project wrong {\n    include std\n    dependencies { acme.other { path = "../lib/text" } }\n}\n'
in_dir wrong install
[ "$code" = 1 ] && says "$out" "your project asks for 'acme.other' from the folder ../lib/text, which holds the package 'acme.text'"
check "a folder is never taken for a package of another name" $? "exit $code: $out"
file gone/project.pad 'project gone {\n    include std\n    dependencies { acme.gone { path = "../lib/gone" } }\n}\n'
in_dir gone install
[ "$code" = 1 ] && says "$out" "is read from the folder ../lib/gone, which has no project.pad"
check "a folder that is not there is said" $? "exit $code: $out"
file twice/project.pad 'project twice {\n    include std\n    dependencies {\n        acme.greet { path = "../lib/greet" }\n        acme.text { path = "../lib/evil" }\n    }\n}\n'
in_dir twice install
[ "$code" = 1 ] && says "$out" "'acme.text' is asked for from more than one source" && [ ! -e "$work/twice/frog.lock" ]
check "one name from two folders is refused" $? "exit $code: $out"

package lib/early acme.early ''
file lib/early/project.pad 'project acme.early {\n    version = "1.2.3-beta.1"\n    include std\n}\n'
file early/project.pad 'project early {\n    include std\n    dependencies { acme.early { path = "../lib/early" } }\n}\n'
in_dir early install --allow-new
[ "$code" = 1 ] && says "$out" "No version of 'acme.early' satisfies this requirement" && says "$out" "1.2.3-beta.1, a pre-release" && [ ! -e "$work/early/frog.lock" ]
check "a folder whose version is a pre-release is refused, as by the C# frog" $? "exit $code: $out"
file lib/bundle/project.pad 'pack acme.bundle {\n    version = "1.0.0"\n    packages { acme.text { path = "../text" } }\n}\n'
file bundled/project.pad 'project bundled {\n    include std\n    dependencies { acme.bundle { path = "../lib/bundle" } }\n}\n'
in_dir bundled install --allow-new
[ "$code" = 1 ] && says "$out" "'acme.bundle' (required by your project) is a pack" && [ ! -e "$work/bundled/frog.lock" ]
check "so is a pack in a folder" $? "exit $code: $out"
file odd/project.pad 'project odd {\n    include std\n    dependencies { acme.text { path = "../é😀\302\240\356\200\200\357\273\277ア&/../lib/text" } }\n}\n'
in_dir odd install
[ "$code" = 0 ] && grep -qF '"acme.text": "path:../é\uD83D\uDE00\u00A0\uE000\uFEFFア&/../lib/text"' "$work/odd/frog.lock"
check "the characters of a folder's name are escaped in frog.lock as the C# frog escapes them" $? "exit $code: $out $(cat "$work/odd/frog.lock" 2>&1)"
cp "$work/odd/frog.lock" "$work/odd.lock"
in_dir odd install
[ "$code" = 0 ] && says "$out" "Already up to date" && cmp -s "$work/odd.lock" "$work/odd/frog.lock"
check "and read back" $? "exit $code: $out"
file repeated/project.pad 'project repeated {\n    keywords = ["a", "b"]\n    include std\n    keywords = ["a", "b"]\n}\n'
file repeated/main.flet 'print("here");\n'
in_dir repeated check --no-fix main.flet
[ "$code" = 1 ] && says "$out" "FLET1517: The manifest already declares 'keywords'."
check "keywords given twice are refused" $? "exit $code: $out"

# ── the manifest's old name, read until its end of support ──
file old/froglet.fletproj 'name acme.old\nversion 0.1.0\ninclude std\ndependency acme.text path ../lib/text\n'
file old/main.flet 'import acme.text.{shout};\nprint(shout("old"));\n'
file old/old_test.flet 'import acme.text.{shout};\nfun testShout() { assert(shout("a") == "A!"); }\n'
in_dir old install
[ "$code" = 0 ] && says "$out" "+ acme.text 0.2.0" && says "$out" "warning FLET1523: froglet.fletproj is the old manifest" && [ -s "$work/old/frog.lock" ]
check "a project whose manifest has the old name is installed, with a warning" $? "exit $code: $out"
in_dir old run main.flet
[ "$code" = 0 ] && says "$out" "OLD!"
check "and run" $? "exit $code: $out"
in_dir old test
[ "$code" = 0 ] && says "$out" "1 test passed" && in_dir old list && says "$out" "acme.text 0.2.0"
check "and tested, and listed" $? "exit $code: $out"

# ── what a program starts from ──
file start/project.pad 'project start {\n    include std\n    startup { file = "main.flet", function = second }\n}\n'
file start/main.flet 'include std.cli as cli;\nprint("top level");\nfun second() { print("second"); }\nfun reads() { print("read " + (cli.readLine() ?? "nothing")); }\nfun takes(x: Int) { print(x); }\nfun fails() { throw "refused"; }\n'
in_dir start run main.flet --entry second
[ "$code" = 0 ] && [ "$out" = "top level
second" ]
check "--entry runs the named function after the top-level code" $? "exit $code: $out"
in_dir start run main.flet
[ "$code" = 0 ] && [ "$out" = "top level" ]
check "a file given without --entry runs its top-level code alone" $? "exit $code: $out"
in_dir start run
[ "$code" = 0 ] && [ "$out" = "top level
second" ]
check "a project runs the function its startup names" $? "exit $code: $out"
out=$(cd "$work/start" && printf 'a line\n' | "$frog" run main.flet --entry reads 2>&1 | tr -d '\r')
[ "$out" = "top level
read a line" ]
check "the entry function reads the standard input of frog run" $? "$out"
in_dir start run main.flet --entry missing
[ "$code" = 1 ] && says "$out" "there is no function 'missing' to start from" && ! says "$out" "top level"
check "an entry the program does not declare is refused before anything runs" $? "exit $code: $out"
in_dir start run main.flet --entry takes
[ "$code" = 1 ] && says "$out" "the entry function takes parameters: 'takes'" && ! says "$out" "top level"
check "so is one that takes parameters" $? "exit $code: $out"
file start/other.flet 'fun second() { print("the second of another file"); }\nexport fun one(): Int { return 1; }\n'
file start/both.flet 'import other.{one};\nprint("top level", one());\nfun second() { print("second"); }\n'
in_dir start run both.flet --entry second
[ "$code" = 1 ] && says "$out" "error FLET4009: Function name 'second' is ambiguous: this program has 2 of them" && says "$out" "other.flet" && says "$out" "both.flet" && ! says "$out" "top level"
check "a name two functions have is refused, an imported file's private one included" $? "exit $code: $out"
in_dir start build both.flet --entry second -o "$work/start/both.out"
[ "$code" = 1 ] && says "$out" "FLET4009" && [ ! -e "$work/start/both.out" ]
check "by frog build too" $? "exit $code: $out"
package lib/tool acme.tool ''
file lib/tool/tool.flet 'export fun help(): String { return "help"; }\nfun main() { print("private to the package"); }\n'
file mains/project.pad 'project mains {\n    include std\n    startup { file = "main.flet", function = main }\n    dependencies { acme.tool { path = "../lib/tool" } }\n}\n'
file mains/main.flet 'import acme.tool.{help};\nfun main() { print("the project", help()); }\n'
in_dir mains run
[ "$code" = 1 ] && says "$out" "FLET4009: Function name 'main' is ambiguous" && ! says "$out" "private to the package"
check "a package's private main never runs in place of the project's" $? "exit $code: $out"
file start/later.flet 'var ready = false;\nasync fun setup() { await sleep(20ms); ready = true; print("setup done"); }\nsetup();\nfun second() { print("ready", ready); }\n'
run_program start later.flet --entry second
[ "$code" = 0 ] && [ "$out" = "setup done
ready true" ]
check "the entry waits for the asynchronous work of the top-level code" $? "exit $code: $out"
in_dir start run main.flet --entry fails
[ "$code" != 0 ] && says "$out" "FLET4000: refused"
check "an entry that fails fails the run" $? "exit $code: $out"

# ── a new project has a name that a manifest takes ──
in_dir . new My-App --no-agent-files
in_dir My-App run
[ "$code" = 0 ] && [ "$out" = "Hello, world!" ] && grep -q '^project my_app {' "$work/My-App/project.pad"
check "frog new My-App makes the project my_app, which runs" $? "exit $code: $out"
in_dir . new class --no-agent-files
in_dir class run
[ "$code" = 0 ] && grep -q '^project class_project {' "$work/class/project.pad"
check "frog new class, a keyword, makes class_project" $? "exit $code: $out"

# ── the platform of the machine ──
case "$(uname -s)" in
    Darwin) here_is=macos; family=unix; other=windows ;;
    MINGW* | MSYS* | CYGWIN*) here_is=windows; family=desktop; other=linux ;;
    *) here_is=linux; family=unix; other=windows ;;
esac
for name in windows macos linux; do file "files/exact.$name.flet" "export fun exact(): String { return \"$name\"; }\n"; done
file "files/wide.$family.flet" "export fun wide(): String { return \"$family\"; }\n"
file "files/wide.$other.flet" "export fun wide(): String { return \"$other\"; }\n"
file files/page.web.flet 'export fun page(): String { return "web"; }\n'
file files/page.native.flet 'export fun page(): String { return "native"; }\n'
file files/main.flet 'import exact.{exact};\nimport wide.{wide};\nimport page.{page};\nString arm = when platform { windows => "windows", macos => "macos", linux => "linux", web => "web" };\nprint("${exact()} ${wide()} ${page()} ${arm}");\n'
in_dir files run main.flet
[ "$code" = 0 ] && [ "$out" = "$here_is $family native $here_is" ]
check "a module's file and a when platform arm are the machine's ($here_is)" $? "exit $code: $out"
file files/web.flet 'include std.platform as platform;\nimport page.{page};\nprint(page() + platform.target() + platform.name());\n'
in_dir files build --target web web.flet -o web
[ "$code" = 0 ] && grep -q '"web"' "$work/files/web/web.js" && ! grep -q '"native"' "$work/files/web/web.js" && ! grep -q 'nativeplatform.name' "$work/files/web/web.js"
check "a web build takes the web's file, and std.platform says web" $? "exit $code: $out"
file files/system.flet 'include std.fs as fs;\nprint(fs.exists("a"));\n'
in_dir files build --target web system.flet -o web
[ "$code" = 1 ] && says "$out" "FLET1725: Module 'std.fs' ships with Froglet in package 'std.fs', but the host compiling this program does not provide it (a web build for web). It runs on windows, macos, linux, android."
check "a module of the system does not exist on the web" $? "exit $code: $out"
file files/process.flet 'import std.fs.{exists};\nprint(exists("a"));\n'
in_dir files build --target web process.flet -o web
[ "$code" = 1 ] && says "$out" "FLET1725: Module 'std.fs' ships with Froglet"
check "nor by an import" $? "exit $code: $out"
in_dir files check --target web system.flet
[ "$code" = 1 ] && says "$out" "FLET4123: Module 'fs' is not available here: it exists on windows, macos, linux, android. Use it from a 'when platform' arm" &&
    ! says "$out" FLET1204
check "a check for a platform says which module it lacks, where it is used" $? "exit $code: $out"
file files/guarded.flet 'include std.fs as fs;\nprint(when platform { web => "browser", native => str(fs.exists("a")) });\n'
in_dir files check --target web guarded.flet
[ "$code" = 0 ]
check "and accepts it under another platform's arm" $? "exit $code: $out"
file site/project.pad 'project site {\n    include std\n    site = "ui"\n}\n'
file site/ui/app.fletx 'include std.dom;\nimport api.{load};\nexport fun App(): Node { return <p>{load()}</p>; }\n'
file site/ui/api.web.flet 'export fun load(): String { return "web"; }\n'
in_dir site check --no-fix
[ "$code" = 0 ] && says "$out" "OK 1 screen of ui"
check "frog check of a site compiles its screens for the web, as frog build does" $? "exit $code: $out"
file site/ui/api.web.flet 'export fun load(): String { return 3; }\n'
file site/ui/api.native.flet 'export fun load(): String { return "native"; }\n'
in_dir site check --no-fix
[ "$code" = 1 ] && says "$out" "api.web.flet:1:36"
check "and finds what is wrong in the web's file" $? "exit $code: $out"
file listed/project.pad "project listed {\n    include std\n    platforms $other\n}\n"
file listed/main.flet 'print("here");\n'
in_dir listed run
[ "$code" = 1 ] && says "$out" "FLET4103: This compilation is for $here_is, which the 'platforms' line does not list ($other)"
check "a project is not built for a platform it does not list" $? "exit $code: $out"
package lib/elsewhere acme.elsewhere "    platforms $other\n"
file lib/elsewhere/elsewhere.flet 'export fun one(): Int { return 1; }\n'
file uses/project.pad 'project uses {\n    include std\n    dependencies { acme.elsewhere { path = "../lib/elsewhere" } }\n}\n'
file uses/main.flet 'import acme.elsewhere.{one};\nprint(one());\n'
in_dir uses run
[ "$code" = 1 ] && says "$out" "FLET4123: Package 'acme.elsewhere' is not available here: it works on $other"
check "nor is a package that does not work on this platform" $? "exit $code: $out"

echo "$passed of $total checks pass"
[ "$passed" = "$total" ]
