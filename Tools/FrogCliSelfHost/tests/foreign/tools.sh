# What the folders lib-* compile their callers with, read by their `command`: the machine's C and C++ compilers and cargo.
# On a Mac without Apple's tools, cc, c++ and xcrun only ask to install them: zig's compilers and CC take their place.
if [ "$(uname -s)" = Darwin ] && ! xcode-select -p > /dev/null 2>&1; then
    without_apple=1
    # rustc asks xcrun where the system's libraries are unless it is told, and the linker knows.
    export SDKROOT="${SDKROOT:-$dir}"
fi

c() { # <arguments>: compiles C, every warning an error
    if [ -z "${CC:-}" ] && [ -n "${without_apple:-}" ]; then zig cc -std=c11 -Wall -Wextra -Werror "$@"; else "${CC:-cc}" -std=c11 -Wall -Wextra -Werror "$@"; fi
}

cxx() { # <arguments>: compiles C++, every warning an error
    if [ -n "${CXX:-}" ]; then "$CXX" -std=c++17 -Wall -Wextra -Werror "$@"
    elif [ -n "${without_apple:-}" ]; then zig c++ -std=c++17 -Wall -Wextra -Werror "$@"
    else c++ -std=c++17 -Wall -Wextra -Werror "$@"; fi
}

cargo_run() { # <arguments>: cargo run, without the network, quiet but for warnings
    local toolchain
    toolchain=$(ls -d "$RUSTUP_HOME"/toolchains/stable*/bin 2> /dev/null | head -1)
    if [ -n "${without_apple:-}" ]; then
        printf '#!/bin/sh\nexec %s "$@"\n' "${CC:-zig cc}" > "$dir/linker"
        chmod +x "$dir/linker"
        export CARGO_TARGET_AARCH64_APPLE_DARWIN_LINKER="$dir/linker" CARGO_TARGET_X86_64_APPLE_DARWIN_LINKER="$dir/linker"
    fi
    PATH="${toolchain:+$toolchain:}$PATH" CARGO_HOME="$dir/cargo" cargo run --offline --quiet "$@"
}

dotnet_run() { # <arguments>: dotnet run, without the network, its files in the folder
    DOTNET_CLI_HOME="$dir/dotnet" NUGET_PACKAGES="$dir/dotnet/packages" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 \
        DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1 dotnet run "$@"
}

dotnet_pack() { # <project>: makes its NuGet package and lists what is in it
    DOTNET_CLI_HOME="$dir/dotnet" NUGET_PACKAGES="$dir/dotnet/packages" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 \
        DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1 dotnet pack "$1" -o "$dir/packed" -v quiet -clp:ErrorsOnly || return
    unzip -Z1 "$dir"/packed/*.nupkg | grep -E '^(ref|lib|runtimes)/' | sed -E 's|runtimes/[a-z]+-[a-z0-9]+/native/.*|runtimes/<this machine>/native/<the library>|' | sort
}

exported() { # <library...>: the functions each one shows, but those every library has
    local library nm=nm kind dynamic
    # Apple's stub would ask to install the tools.
    [ -z "${without_apple:-}" ] || nm=$(ls -d /opt/homebrew/opt/llvm*/bin/llvm-nm 2> /dev/null | tail -1)
    for library in "$@"; do
        kind=shared dynamic=
        case "$library" in *.a) kind=static ;; *.so) dynamic=-D ;; esac
        "${nm:-false}" -g $dynamic "$library" | awk 'NF == 3 && $2 != "U" { print $3 }' | sed 's/^_//' |
            grep -v -E '^_|_(runtime|string|memory|abi|error|object)_' | sort | tr '\n' ' ' | sed "s/^/$kind: /;s/ $//"
        echo
    done
}

static_library() { # <library.a> <source> <arguments>: a library of one C file, made anew
    local library=$1 source=$2; shift 2
    c -O2 -c "$source" "$@" -o "$library.o" && rm -f "$library" && archive "$library" "$library.o" && rm "$library.o"
}

shared_library() { # <name> <source> <arguments>: lib<name>.dylib or lib<name>.so of one C file
    local name=$1 source=$2; shift 2
    case "$(uname -s)" in Darwin) c -dynamiclib "$source" "$@" -o "lib$name.dylib" ;; *) c -shared -fPIC "$source" "$@" -o "lib$name.so" ;; esac
}

archive() { # <library.a> <object...>
    if [ -n "${without_apple:-}" ]; then zig ar rcs "$@"; else ar rcs "$@"; fi
}

go_here() { # <arguments>: go, without the network. Without Apple's tools zig links: it has libresolv's functions in libSystem, and no dsymutil.
    local cc="${CC:-cc}" flags=-mod=mod
    if [ -n "${without_apple:-}" ]; then
        printf '#!/bin/bash\nexec %s "${@/#-lresolv/-lSystem}"\n' "${CC:-zig cc}" > "$dir/cc" && chmod +x "$dir/cc"
        cc="$dir/cc" flags="$flags -ldflags=-w"
    fi
    CGO_ENABLED=1 CC="$cc" GOCACHE="$dir/../home/go" GOFLAGS="$flags" GOTELEMETRY=off GOPROXY=off go "$@"
}

go_library() { # <name> <source>: lib<name>.dylib or lib<name>.so, and its header, made by Go
    local ending=so
    [ "$(uname -s)" != Darwin ] || ending=dylib
    go_here build -buildmode=c-shared -o "lib$1.$ending" "$2"
}

swift_here() { # <build|run> <arguments>: SwiftPM in this folder, without the network, quiet but for warnings and errors
    local verb=$1; shift
    if [ -z "${without_apple:-}" ]; then
        newest_swift
        swift "$verb" --disable-automatic-resolution -q "$@"
        return
    fi
    without_xcode
    local ld; ld=$(ls /opt/homebrew/opt/lld*/bin/ld64.lld | tail -1)
    # The engine that asks nothing of Xcode, and what SwiftPM would ask xcrun for.
    SWIFTPM_PLATFORM_PATH_macosx="$SDKROOT" SWIFTPM_SDKROOT_macosx="$SDKROOT" LIBTOOL=$(ls /opt/homebrew/opt/llvm*/bin/llvm-libtool-darwin | tail -1) CC=$(command -v clang) \
        never_xcrun swift "$verb" --build-system native --disable-sandbox --disable-automatic-resolution -q --cache-path "$SDKROOT/../cache" \
        -Xswiftc -use-ld="$ld" -Xmanifest -target -Xmanifest arm64-apple-macosx14.0 -Xmanifest -use-ld="$ld" "$@" 2>&1 |
        grep -v -E "^ld64.lld: warning|'-Xmanifest' option is deprecated|'--build-system native' has been deprecated"
}

swift_library() { # <name> <source>: lib<name>.dylib or lib<name>.so, and its header, made by Swift
    local ending=so linker=()
    [ "$(uname -s)" != Darwin ] || ending=dylib
    if [ -n "${without_apple:-}" ]; then
        without_xcode
        linker=(-use-ld="$(ls /opt/homebrew/opt/lld*/bin/ld64.lld | tail -1)")
    fi
    [ -n "${without_apple:-}" ] || newest_swift
    ${without_apple:+never_xcrun} swiftc -parse-as-library -emit-library -emit-clang-header-path "lib$1.h" "$2" -o "lib$1.$ending" ${linker[@]+"${linker[@]}"} 2>&1 | grep -v '^ld64.lld: warning'
}

newest_swift() { # puts Homebrew's Swift first when the one of Apple's tools is older than 6.3, which first had @c
    local own; own=$(ls -d /opt/homebrew/opt/swift/Swift-*.xctoolchain/usr/bin 2> /dev/null | tail -1)
    if [ -n "$own" ] && ! swift --version 2> /dev/null | grep -qE 'version (6\.([3-9]|[1-9][0-9])|[7-9])'; then
        PATH="$own:$PATH"
        export SDKROOT="${SDKROOT:-$(xcrun --show-sdk-path)}"
    fi
}

never_xcrun() { # <command>, which may start none of the empty shells that open a dialog to ask for Apple's tools
    sandbox-exec -p '(version 1) (allow default) (deny process-exec* (regex #"^/usr/bin/(xcrun|clang|swift|swiftc|ld|ar|libtool|ranlib|strip|dsymutil|install_name_tool|lipo|otool|nm|vtool)$"))' "$@"
}

without_xcode() { # Swift from Homebrew on a Mac without Apple's tools: an SDK for Swift's own library and C, of zig's macOS headers
    local zig sdk="$dir/../home/MacOSX.sdk" names
    zig=$(zig env | sed -n 's/.*lib_dir[" ]*[:=][" ]*\([^"]*\)".*/\1/p')
    export SDKROOT="$sdk"
    PATH="$(ls -d /opt/homebrew/opt/swift/Swift-*.xctoolchain/usr/bin | tail -1):$PATH"
    [ ! -f "$sdk/SDKSettings.json" ] || return 0
    mkdir -p "$sdk/usr/lib/swift" "$sdk/Developer/usr/lib" "$sdk/Developer/Library/Frameworks"
    cp -R "$zig/libc/include/any-darwin-any" "$sdk/usr/include"
    # Machines that lld does not know yet.
    sed -E 's/arm64e\.x1-[a-z]+,? ?//g' "$zig/libc/darwin/libSystem.tbd" > "$sdk/usr/lib/libSystem.tbd"
    names='_objc_msgSend, _objc_retain, _objc_release, _objc_autorelease, _objc_opt_self, _objc_retainAutoreleasedReturnValue, _objc_autoreleaseReturnValue,
        _objc_getClass, _objc_allocateClassPair, _objc_alloc, _objc_alloc_init, __objc_empty_cache, __objc_empty_vtable, _objc_opt_isKindOfClass, _objc_opt_class,
        _object_getClass, _object_getClassName, _class_getName, _class_getSuperclass, _sel_registerName, _objc_storeStrong, _objc_autoreleasePoolPush, _objc_autoreleasePoolPop'
    stand_in objc.A "$names" ", objc-classes: [ NSObject ]" > "$sdk/usr/lib/libobjc.tbd"
    names='__Znwm, __Znam, __ZdlPv, __ZdaPv, __ZdlPvm, ___cxa_guard_acquire, ___cxa_guard_release, ___cxa_guard_abort, ___cxa_atexit, ___cxa_pure_virtual, ___gxx_personality_v0,
        ___cxa_begin_catch, ___cxa_end_catch, __ZSt9terminatev'
    stand_in c++.1 "$names" "" > "$sdk/usr/lib/libc++.tbd"
    echo '{ "DisplayName": "macOS", "Version": "26.1", "CanonicalName": "macosx26.1", "MaximumDeploymentTarget": "26.1.99", "VersionMap": { "macOS_iOSMac": { "26.0": "26.0" }, "iOSMac_macOS": { "26.0": "26.0" } } }' > "$sdk/SDKSettings.json"
}

stand_in() { # <library> <symbols> <more>: what a linker reads of a library of the system
    printf -- "--- !tapi-tbd\ntbd-version: 4\ntargets: [ arm64-macos, arm64e-macos, x86_64-macos ]\ninstall-name: '/usr/lib/lib%s.dylib'\ncurrent-version: 1\nexports:\n  - { targets: [ arm64-macos, arm64e-macos, x86_64-macos ], symbols: [ %s ]%s }\n...\n" "$1" "$(echo $2)" "$3"
}

npm_quiet() { # <arguments>: npm without the network, its files in the folder
    npm_config_cache="$dir/npm" npm_config_update_notifier=false npm_config_fund=false npm_config_audit=false npm --offline --loglevel=error "$@"
}

npm_install() { # <package...>: installs these in a program of the folder `app`, and goes there
    mkdir -p "$dir/app" && cd "$dir/app" && { [ -f package.json ] || echo '{ "name": "app", "private": true }' > package.json; } && npm_quiet install --silent "$@"
}

npm_packed() { # <folder>: the files of the package that npm makes of it, a program's with an x
    (cd "$dir" && tar -tvzf "$(npm_quiet pack --silent "$1")" | awk '{ print substr($1, 1, 4), $NF }' | sed -E 's|prebuilds/[a-z0-9]+-[a-z0-9]+/|prebuilds/<this machine>/|' | sort -k 2)
}

deno_here() { # <arguments>: deno without the network, its files in the folder
    DENO_DIR="$dir/deno" DENO_NO_UPDATE_CHECK=1 NO_COLOR=1 deno "$1" --no-remote --quiet "${@:2}"
}

java_run() { # <jar> <class> [java's options]: runs a class of the folder `classes` that uses the library of a jar
    local jar=$1 class=$2 leave=
    shift 2
    # Java 24 and later warns of a library that is not Java's unless it is told; Java 8 does not know the option.
    if java --enable-native-access=ALL-UNNAMED -version > /dev/null 2>&1; then leave=--enable-native-access=ALL-UNNAMED; fi
    java $leave "-Dfroglet.native=$dir/native" -Xverify:all "$@" -cp "$jar:classes" "$class"
}

kotlin_jar() { # <jar> <file.kt> <out.jar>: compiles Kotlin that uses the library of a jar, with what Kotlin needs to run
    kotlinc -cp "$1" "$2" -include-runtime -d "$3"
}

every_ruby() { # <arguments>: runs them with each Ruby of this machine, and prints once what they all print. macOS has 2.6, Homebrew one of its own.
    with_every "$(command -v ruby)" /opt/homebrew/Library/Homebrew/vendor/portable-ruby/current/bin/ruby -- -w -E UTF-8 "$@"
}

every_lua() { # <arguments>: the same with each Lua, and LuaJIT
    with_every "$(command -v lua)" "$(command -v luajit)" "$(command -v lua5.4)" "$(command -v lua5.3)" "$(command -v lua5.2)" "$(command -v lua5.1)" -- "$@"
}

with_every() { # <program...> -- <arguments>: runs each program that is there, and prints what the first prints, then where another differs
    local programs=() program first=
    while [ "$1" != -- ]; do programs+=("$1"); shift; done
    shift
    for program in "${programs[@]}"; do
        [ -x "$program" ] || continue
        "$program" "$@" > "$dir/this.txt" 2>&1 || echo "it ended with $?" >> "$dir/this.txt"
        if [ -z "$first" ]; then first=$program; cat "$dir/this.txt"; mv "$dir/this.txt" "$dir/first.txt"
        else diff "$dir/first.txt" "$dir/this.txt" || echo "$program does not print what $first does"; fi
    done
}

php_requests() { # <count> <file> [options of php]: as many requests of a web server, one after the other in one process, without its own headers
    local count=$1 file=$2; shift 2
    REDIRECT_STATUS=1 REQUEST_METHOD=GET SCRIPT_FILENAME="$PWD/$file" php-cgi -q -d display_errors=1 -d html_errors=0 -d log_errors=0 "$@" -T "$count" "$file" 2>&1 |
        tr -d '\r' | grep -v -E '^(X-Powered-By|Content-type|Elapsed time|$)' | sed -E 's/ in .* on line [0-9]+$//'
}

lua_host() { # <file.c>: a program that holds Lua, `host`, with the headers of the newest Lua of this machine
    local lua; lua=$(ls -d /opt/homebrew/opt/lua/include/lua /usr/local/include/lua /usr/include/lua 2> /dev/null | head -1)
    c "$1" -I"$lua" -L"${lua%/include/lua}/lib" -llua -Wl,-rpath,"${lua%/include/lua}/lib" -lpthread -o host
}

zig_here() { # <arguments>: zig, its cache kept from one folder to the next
    ZIG_GLOBAL_CACHE_DIR="$dir/../home/zig" zig "$@"
}

nim_here() { # <arguments>: nim, its files in the folder, quiet but for warnings and errors. Without Apple's tools zig compiles its C.
    local cc=()
    [ -z "${without_apple:-}${CC:-}" ] || cc=(--cc:clang "--clang.exe:$dir/cc" "--clang.linkerexe:$dir/cc")
    [ ${#cc[@]} = 0 ] || { printf '#!/bin/sh\nexec %s "$@"\n' "${CC:-zig cc}" > "$dir/cc" && chmod +x "$dir/cc"; }
    nim "$1" --hints:off "--nimcache:$dir/nimcache" ${cc[@]+"${cc[@]}"} "${@:2}"
}

dart_here() { # <arguments>: dart without the network, its files in the folder, telling nobody. `run` reads the packages by itself
    PUB_CACHE="$dir/pub" dart --suppress-analytics "$@"
}
