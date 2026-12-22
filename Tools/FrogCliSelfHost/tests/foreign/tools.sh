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
