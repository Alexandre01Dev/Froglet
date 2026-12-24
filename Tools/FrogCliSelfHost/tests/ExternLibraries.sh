#!/usr/bin/env bash
# Which file a native library of a program is (FROGLET_SPEC.md §14.6, Cli/ExternLibraries.flet, fletllvm_is_given in
# Tools/FletLlvm/runtime/fletllvm-full-rt.c), with a library this script compiles: the grant of a package's native code,
# every type that crosses by it, whose library is found and whose is refused, and the targets that hold no native code.
# The calls themselves, and a library looked for by its name: Extern.sh. Needs clang.
#
#   Tools/FrogCliSelfHost/tests/ExternLibraries.sh <frog> <work folder>
#
# extern/expected.txt is what the C# frog prints, the library put beside the package, where it looks for it. FLETVM, a FletVm
# of this checkout (frog build --native Tools/FletVm/main.flet), also runs a forged file when set. Exit 0 when every check
# passes.
set -u
frog=${1:?usage: ExternLibraries.sh <frog> <work folder>}
work=${2:?usage: ExternLibraries.sh <frog> <work folder>}
root=$(cd "$(dirname "$0")/../../.." && pwd)
here="$root/Tools/FrogCliSelfHost/tests/extern"
rm -rf "$work"
mkdir -p "$work/home"
work=$(cd "$work" && pwd -P)
export HOME="$work/home" USERPROFILE="$work/home" FROG_REPO_ROOT="$root" FROG_JOBS="${FROG_JOBS:-3}"
failed=0
ok() { echo "ok   $1"; }
bad() { echo "FAIL $1"; failed=1; }
has() { # <name> <file> <text>...: every text is in the file
    local name="$1" file="$2" text
    shift 2
    for text in "$@"; do
        grep -qF -- "$text" "$file" || { bad "$name: no '$text' in: $(head -c 600 "$file")"; return; }
    done
    ok "$name"
}

case "$(uname -s)" in
    Darwin) kind="-dynamiclib"; end=dylib ;;
    *) kind="-shared -fPIC"; end=so ;;
esac
library() { # <file> [clang options...]
    local file="$1"
    shift
    # shellcheck disable=SC2086
    clang $kind -O1 -Wall -o "$file" "$@" "$here/tools.c" -lm
}
case "$(uname -s)-$(uname -m)" in
    Darwin-arm64) platform=osx-arm64 ;;
    Darwin-*) platform=osx-x64 ;;
    *-aarch64) platform=linux-arm64 ;;
    *) platform=linux-x64 ;;
esac
manifest() { # <folder> [library path]: the project app, which says where the library its package binds is
    cat > "$1/app/project.pad" <<PAD
project app {
    version = "0.1.0"
    include std
    native c, m
    native tools {
        $platform = "${2:-native/libtools.$end}"
    }
    dependencies {
        acme.tools { path = "../tools" }
    }
}
PAD
}
package() { # <folder> <what follows `native tools`>: the manifest of the package acme.tools beside it
    cat > "$1/tools/project.pad" <<PAD
// The binding of a small C library.
project acme.tools {
    version = "0.1.0"
    include std
    capabilities ffi
    native tools$2
}
PAD
}
project() { # <folder>: the project app and the package acme.tools beside it
    mkdir -p "$1/app/native" "$1/tools"
    cp "$here/tools.flet" "$1/tools/tools.flet"
    cp "$here/main.flet" "$1/app/main.flet"
    package "$1" ""
    manifest "$1"
    library "$1/app/native/libtools.$end"
}
run() { # <folder> <name>: frog run of its app, its output in <name>.txt
    (cd "$1/app" && "$frog" run main.flet) > "$work/$2.txt" 2>&1
}

# 1. The grant: refused without it, written by frog install, never without being asked for.
project "$work/a"
run "$work/a" ungranted && bad "a package without the ffi grant ran" || has "a package's native code needs the project's grant" "$work/ungranted.txt" "acme.tools" "wants ffi" "--allow-capability ffi"
(cd "$work/a/app" && "$frog" install) > "$work/install.txt" 2>&1 && bad "frog install granted ffi unasked"
[ -e "$work/a/app/frog.lock" ] && bad "frog install wrote a lock it refused"
has "frog install asks before it grants" "$work/install.txt" "acme.tools 0.1.0 (" "wants ffi" "--allow-capability ffi"
(cd "$work/a/app" && "$frog" install --allow-capability ffi) > "$work/install.txt" 2>&1 || bad "frog install --allow-capability ffi"
has "frog install writes the grant" "$work/a/app/frog.lock" '"formatVersion": 2' '"capabilities": [' '"ffi"' '"path": "../tools"'

# 2. Every type, both ways, and the errors of a call.
if run "$work/a" types && diff "$here/expected.txt" "$work/types.txt" > "$work/types.diff"; then
    ok "every type crosses, and a wrong value is an error before the call"
else
    bad "every type: $(head -c 1500 "$work/types.diff"; tail -3 "$work/types.txt")"
fi
(cd "$work/a/app" && "$frog" build --native -o "$work/a/program" main.flet) > "$work/build.txt" 2>&1 || bad "frog build: $(head -c 400 "$work/build.txt")"
(cd "$work" && "$work/a/program") > "$work/built.txt" 2>&1
diff "$here/expected.txt" "$work/built.txt" > /dev/null && ok "a built program finds its library from any folder" || bad "the built program from another folder"

# 3. The library is the manifest's, whatever the environment and the current folder hold.
mkdir -p "$work/evil"
sed 's/return a + b;/return a - b;/' "$here/tools.c" > "$work/evil/tools.c"
# shellcheck disable=SC2086
clang $kind -O1 -o "$work/evil/libtools.$end" "$work/evil/tools.c" -lm
(cd "$work/evil" && "$work/a/program") > "$work/folder.txt" 2>&1
diff "$here/expected.txt" "$work/folder.txt" > /dev/null && ok "a library of the current folder is not taken" || bad "a library of the current folder was taken"
(cd "$work/evil" && DYLD_LIBRARY_PATH="$work/evil" LD_LIBRARY_PATH="$work/evil" "$work/a/program") > "$work/variable.txt" 2>&1
if grep -q "^38 " "$work/variable.txt"; then
    bad "a library named by a variable was taken"
elif [ "$end" = so ] || grep -q "FLET3102" "$work/variable.txt" || diff "$here/expected.txt" "$work/variable.txt" > /dev/null; then
    ok "a library named by a variable is never called"
else
    bad "a library named by a variable: $(head -c 300 "$work/variable.txt")"
fi

# 4. A library or a symbol that is not there, when building and when running.
library "$work/a/app/native/libtools.$end" -DWITHOUT_ADD
(cd "$work" && "$work/a/program") > "$work/late.txt" 2>&1 && bad "a program without its symbol succeeded"
has "a symbol gone since the build is an error" "$work/late.txt" "FLET3103" "'tools'" "'tools_add'"
run "$work/a" symbol && bad "a missing symbol built"
has "a missing symbol is told when building" "$work/symbol.txt" "FLET3103" "'tools'" "'tools_add'"
rm "$work/a/app/native/libtools.$end"
(cd "$work" && "$work/a/program") > "$work/late.txt" 2>&1 && bad "a program without its library succeeded"
has "a library gone since the build is an error" "$work/late.txt" "FLET3102" "'tools'"
run "$work/a" library && bad "a missing library built"
has "a missing library is told when building" "$work/library.txt" "FLET3102" "native tools" "libtools.$end" "project.pad"
echo "not a library" > "$work/a/app/native/libtools.$end"
run "$work/a" text && bad "a text file was linked as a library"
has "a file that is no library is told when building" "$work/text.txt" "FLET3102" "'tools'"

# 5. A library outside the project's folder: by .., by an absolute path, by a link, by an address.
library "$work/outside.$end"
refused() { # <name> <path in the manifest> [text of the refusal]...
    local name="$1"
    manifest "$work/a" "$2"
    shift 2
    if run "$work/a" outside; then bad "$name ran"; else has "$name is refused" "$work/outside.txt" "$@"; fi
}
# The manifest itself is refused, as by the C# frog.
refused "a library path with .." "../../outside.$end" "FLET1512" "stay inside it"
refused "an absolute library path" "$work/outside.$end" "FLET1512" "stay inside it"
refused "a library's address" "https://example.org/libtools.$end" "FLET3102" "native tools"
rm "$work/a/app/native/libtools.$end"
ln -s "$work/outside.$end" "$work/a/app/native/libtools.$end"
refused "a link that leaves the project" "native/libtools.$end" "FLET3102" "native tools"
rm "$work/a/app/native/libtools.$end"
mkdir -p "$work/elsewhere" && cp "$work/outside.$end" "$work/elsewhere/libtools.$end"
ln -s "$work/elsewhere" "$work/a/app/linked"
refused "a linked folder that leaves the project" "linked/libtools.$end" "FLET3102" "native tools"
library "$work/a/app/native/libtools-1.$end"
ln -s "libtools-1.$end" "$work/a/app/native/libtools.$end"
manifest "$work/a"
run "$work/a" inside && ok "a link inside the project is followed" || bad "a link inside the project: $(head -c 300 "$work/inside.txt")"

# 6. What the manifests say.
sed '/capabilities ffi/d' "$work/a/tools/project.pad" > "$work/pad" && cp "$work/pad" "$work/a/tools/project.pad"
run "$work/a" undeclared && bad "a package that does not declare ffi ran"
has "a package declares that it runs native code" "$work/undeclared.txt" "FLET1736" "acme.tools" "ffi"
grant() { # frog.lock follows what the package declares: without `capabilities ffi`, the grant went
    (cd "$work/a/app" && "$frog" install --allow-capability ffi) > "$work/grant.txt" 2>&1 || bad "the grant: $(head -c 300 "$work/grant.txt")"
}
package "$work/a" ""
grant
package "$work/a" "2"
run "$work/a" unnamed && bad "a package bound a library it does not name"
has "a package names the libraries it binds" "$work/unnamed.txt" "FLET1851" "acme.tools" "native tools"
ships() { # <name> <what follows native tools in the package's manifest>
    package "$work/a" "$2"
    if run "$work/a" ships; then bad "$1 ran"; else has "$1 is refused" "$work/ships.txt" "acme.tools" "native code"; fi
}
mkdir -p "$work/a/tools/native" && cp "$work/a/app/native/libtools-1.$end" "$work/a/tools/native/libtools.$end"
ships "a folder package that ships a library" " { $platform = \"native/libtools.$end\" }"
ships "a folder package that ships C sources" ' { source = "native", files = ["tools.c"] }'
ships "a folder package that ships a crate" ' { cargo = "native" }'
ships "a folder package that names a library to download" " { $platform { url = \"https://example.org/libtools.$end\", sha256 = \"00\" } }"
package "$work/a" ""
sed '/native c, m/d' "$work/a/app/project.pad" > "$work/pad" && cp "$work/pad" "$work/a/app/project.pad"
run "$work/a" unlisted && bad "a library the project does not list was bound"
has "a project lists the libraries its own code binds" "$work/unlisted.txt" "FLET1851" "native c"
printf 'project app {\n    include std\n    native c, m\n    dependencies { acme.tools { path = "../tools" } }\n}\n' > "$work/a/app/project.pad"
run "$work/a" unplaced && bad "a library the project gives no file for was bound"
has "a project says which file its package's library is" "$work/unplaced.txt" "FLET3102" "'tools'" "project.pad" "native tools {"
manifest "$work/a"
# The grant is asked for again when a package declares more, and is never written by itself.
sed 's/capabilities ffi/capabilities ffi, net/' "$work/a/tools/project.pad" > "$work/pad" && cp "$work/pad" "$work/a/tools/project.pad"
cp "$work/a/app/frog.lock" "$work/lock.kept"
(cd "$work/a/app" && "$frog" install) > "$work/more.txt" 2>&1 && bad "frog install granted net by itself"
has "frog install asks again for a new capability" "$work/more.txt" "wants net" "--allow-capability net"
cmp -s "$work/a/app/frog.lock" "$work/lock.kept" && ok "a refused grant leaves frog.lock as it was" || bad "a refused grant changed frog.lock"
package "$work/a" ""

# 7. No native code but in a native program.
(cd "$work/a/app" && "$frog" build --bytecode -o "$work/out.fletbc" main.flet) > "$work/bytecode.txt" 2>&1 && bad "a bytecode file holds an extern"
[ -e "$work/out.fletbc" ] && bad "a refused bytecode file was written"
has "a bytecode file refuses an extern (what a flet:// or flets:// page is sent as)" "$work/bytecode.txt" "CCMEL04" "extern"
(cd "$work/a/app" && "$frog" build --target web -o "$work/web" main.flet) > "$work/web.txt" 2>&1 && bad "a page holds an extern"
has "a page refuses an extern" "$work/web.txt" "CCMEL04" "extern"
{ cat "$work/a/app/main.flet"; printf 'export fun one(): Int { return 1; }\n'; } > "$work/a/app/library.flet"
(cd "$work/a/app" && "$frog" build --lib -o "$work/lib" library.flet) > "$work/lib.txt" 2>&1 && bad "a C library holds an extern"
has "a C library refuses an extern of a file of the project" "$work/lib.txt" "CCMEL04" "extern"
mkdir -p "$work/system"; printf 'extern "c" fun abs(x: Int32): Int32;\nexport fun size(x: Int32): Int {\n    return Int(abs(x));\n}\n' > "$work/system/size.flet"
(cd "$work/system" && "$frog" build --lib --shared -o out size.flet) > "$work/system.txt" 2>&1 && ok "a C library calls an extern of the system" || bad "a C library with an extern of the system: $(head -c 300 "$work/system.txt")"
# A browser compiles a page under a project.pad of its own: nothing says to allow the library there.
mkdir -p "$work/stranger"; printf 'include std;\n' > "$work/stranger/project.pad"
printf 'extern "c" fun getpid(): Int32;\nprint(getpid());\n' > "$work/stranger/main.flet"
for target in "--bytecode -o $work/stranger/out.fletbc" "--target web -o $work/stranger/web"; do
    (cd "$work/stranger" && "$frog" build $target main.flet) > "$work/stranger.txt" 2>&1 && bad "$target holds an extern"
    has "the refusal is the same without the library's name in project.pad: ${target%% -o*}" "$work/stranger.txt" "CCMEL04" "getpid"
    grep -q "add the line" "$work/stranger.txt" && bad "${target%% -o*} says to allow the library"
done

# A page forged with the instruction that calls native code: what runs it, a browser's page runtime or FletVm, has none.
mkdir -p "$work/forged"
printf 'print("before");\nvar word = "abc";\nprint("after ${word.length}");\n' > "$work/forged/main.flet"
if command -v node > /dev/null 2>&1; then
    (cd "$work/forged" && "$frog" build --target web -o web main.flet) > "$work/forged/build.txt" 2>&1
    sed 's/"GetNativeProperty"/"CallExtern"/' "$work/forged/web/main.js" > "$work/forged/web/forged.js"
    node "$root/Tools/FletSelfHost/tests/shortcuts_web.mjs" "$work/forged/web/main.js" > "$work/forged/good.txt" 2>&1
    node "$root/Tools/FletSelfHost/tests/shortcuts_web.mjs" "$work/forged/web/forged.js" > "$work/forged/web.txt" 2>&1
    if grep -q "after 3" "$work/forged/good.txt" && ! grep -q "after" "$work/forged/web.txt"; then
        has "a forged page: the page runtime has no native call" "$work/forged/web.txt" "FLET3301" "CallExtern"
    else
        bad "a forged page: $(head -c 300 "$work/forged/web.txt")"
    fi
else
    echo "--   a forged page in the page runtime: no node here"
fi
if [ -n "${FLETVM:-}" ]; then
    (cd "$work/forged" && "$frog" build --bytecode -o main.fletbc main.flet) > "$work/forged/build.txt" 2>&1
    # GetNativeProperty is 54 in the file, CallExtern 74; every byte 54 is tried, since the code's place is not known here.
    cat > "$work/forged/forge.py" <<'PY'
import os, subprocess, sys
vm, path = sys.argv[1:3]
data = open(path, "rb").read()
def run(name):
    done = subprocess.run([vm], env=dict(os.environ, FLETVM_FILE=name, FLETVM_TIER="off"), capture_output=True, text=True, timeout=60)
    return done.stdout + done.stderr
print("as built:", "after 3" in run(path))
for at in [i for i, byte in enumerate(data) if byte == 54]:
    forged = path + ".forged"
    open(forged, "wb").write(data[:at] + bytes([74]) + data[at + 1:])
    said = run(forged)
    if "CallExtern" in said:
        print("forged:", said.replace("\n", " "))
PY
    python3 "$work/forged/forge.py" "$FLETVM" "$work/forged/main.fletbc" > "$work/forged/vm.txt" 2>&1
    has "a forged page in FletVm: it has no native call" "$work/forged/vm.txt" "as built: True" "FLETVM01" "CallExtern"
else
    echo "--   a forged page in FletVm: FLETVM is not set"
fi

# 8. A package of the network that frog install did not put there: none is loaded, whatever a copy on the disk says.
mkdir -p "$work/net/app/.frog/packages" "$work/net/app/native"
cp "$work/a/app/main.flet" "$work/net/app/"
library "$work/net/app/native/libtools.$end"
cp -R "$work/a/tools" "$work/net/app/.frog/packages/acme.tools"
network() { # <name> <the line of dependencies>
    printf 'project app {\n    include std\n    native c, m\n    native tools { %s = "native/libtools.%s" }\n    dependencies {\n        %s\n    }\n}\n' "$platform" "$end" "$2" > "$work/net/app/project.pad"
    printf '{ "formatVersion": 2, "packages": { "acme.tools": { "capabilities": ["ffi"], "version": "0.1.0" } } }\n' > "$work/net/app/frog.lock"
    if run "$work/net" net; then bad "$1 ran native code"; elif grep -q "FLET1516\|FLET173[0-7]\|frog.lock is unreadable\|frog.lock is out of date\|comes from\|does not exist\|Cannot resolve" "$work/net.txt"; then ok "$1 is not loaded"; else bad "$1: $(head -c 300 "$work/net.txt")"; fi
}
network "a registry's package" 'acme.tools = "^0.1.0"'
network "a private registry's package" 'acme.tools { version = "^0.1.0", registry = work }'
network "a Git package" 'acme.tools = "git+https://example.org/acme/tools@v0.1.0"'
network "a package at an address" 'acme.tools { path = "https://example.org/tools" }'
network "a downloaded copy named as a folder" 'acme.tools { path = ".frog/packages/acme.tools" }'

# 9. A narrow integer, a list of bytes and an address that may be null.
mkdir -p "$work/kinds"
kind() { # <declaration> <call> <what it prints>
    printf 'extern "c" fun odd(%s\n%s\n' "$1" "$2" > "$work/kinds/main.flet"
    (cd "$work/kinds" && "$frog" run main.flet) > "$work/kind.txt" 2>&1
    if [ "$(cat "$work/kind.txt")" = "$3" ]; then ok "odd($1"; else bad "odd($1: $(head -c 300 "$work/kind.txt")"; fi
}
kind 'x: Int8): Int32 as "abs"' 'print(odd(-5));' 5
kind 'x: List<UInt8>): Int as "strlen"' 'print(odd([65, 66, 0]));' 2
kind 'x: Pointer?) as "free"' 'odd(null); print("freed");' freed

# 10. The example a user reads (Examples/Froglet/extern_package).
cp -R "$root/Examples/Froglet/extern_package" "$work/example"
sh "$work/example/app/build-native.sh" > "$work/example.txt" 2>&1 || bad "the example's library: $(head -c 300 "$work/example.txt")"
(cd "$work/example/app" && "$frog" install --allow-capability ffi) > "$work/example.txt" 2>&1
run "$work/example" example
diff "$root/Examples/Froglet/extern_package/expected.txt" "$work/example.txt" > "$work/example.diff" && ok "the example" || bad "the example: $(head -c 400 "$work/example.diff")"

# 11. A library the project carries as C files (Examples/FrogForeignLibraries/fnv): built with the program, again when a
# file changed, and refused with its name when a file is missing or does not compile. The numbers are the C# frog's.
cp -R "$root/Examples/FrogForeignLibraries/fnv" "$work/carried"
printf 'import fnv.{hash};\nprint(hash([97]), hash([]), hash([1, 2, 3]));\n' > "$work/carried/main.flet"
carried() { # <name> <text>
    (cd "$work/carried" && "$frog" run main.flet) > "$work/carried.txt" 2>&1
    has "$1" "$work/carried.txt" "$2"
}
carried "a library carried as C files" "7576763534199239620 -3750763034362895579 -2725809024417325307"
[ -f "$work/carried/.frog/native/_project/fnv/libfnv.$end" ] && ok "it is where the C# frog builds it" || bad "no library in .frog/native/_project/fnv"
rm -r "$work/carried/.frog/native"
carried "it is built again for a program already made, once deleted" "7576763534199239620"
sed 's/14695981039346656037ull/7ull/' "$root/Examples/FrogForeignLibraries/fnv/csrc/fnv1a.c" > "$work/carried/csrc/fnv1a.c"
carried "its changed file is built again" " 7 "
echo "not C" >> "$work/carried/csrc/fnv1a.c"
carried "a file that is not C" 'error FLET3102: native fnv { source = "csrc" } in project.pad does not build with'
rm "$work/carried/csrc/fnv1a.c"
carried "a file that is not there" "'fnv1a.c' is missing"
# The same library in a manifest of one line for each thing it says.
rm -r "$work/carried"
cp -R "$root/Examples/FrogForeignLibraries/fnv" "$work/carried"
printf 'import fnv.{hash};\nprint(hash([97]));\n' > "$work/carried/main.flet"
printf 'name fnv\nversion 1.0.0\ncapabilities ffi\ninclude std\nnative fnv source csrc fnv1a.c -DN=1\n' > "$work/carried/project.pad"
carried "a library carried as C files, said on one line" "7576763534199239620"
exit $failed
