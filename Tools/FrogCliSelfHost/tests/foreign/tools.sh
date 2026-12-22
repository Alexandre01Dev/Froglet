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

go_library() { # <name> <source>: lib<name>.dylib or lib<name>.so, and its header, made by Go without the network
    local ending=so
    [ "$(uname -s)" != Darwin ] || ending=dylib
    if [ -n "${without_apple:-}" ]; then printf '#!/bin/sh\nexec zig cc "$@"\n' > "$dir/cc" && chmod +x "$dir/cc"; fi
    CGO_ENABLED=1 CC="${CC:-$([ -x "$dir/cc" ] && echo "$dir/cc" || echo cc)}" GOCACHE="$dir/../home/go" GOFLAGS=-mod=mod GOTELEMETRY=off GOPROXY=off \
        go build -buildmode=c-shared -o "lib$1.$ending" "$2"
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
