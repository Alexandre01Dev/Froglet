#!/bin/sh
# Install the native Froglet preview alongside any existing .frog/bin.
set -eu
umask 077
fail() { printf '%s\n' "Froglet: $*" >&2; exit 1; }
get() { curl --proto '=https' --proto-redir '=https' --fail --silent --show-error --location --retry 2 --max-time 180 "https://get.froglet.run/$1" -o "$2"; }
checksum() {
    if command -v sha256sum >/dev/null 2>&1; then sha256sum "$1"
    else shasum -a 256 "$1"; fi
}
install_froglet() {
    case "$(uname -s)-$(uname -m)" in
        Darwin-arm64) rid=osx-arm64 ;;
        Darwin-x86_64) rid=osx-x64 ;;
        Linux-x86_64|Linux-amd64) rid=linux-x64 ;;
        Linux-aarch64|Linux-arm64) rid=linux-arm64 ;;
        *) fail 'Unsupported system. Use macOS or Linux (x64 or ARM64), or visit https://froglet.run/en/install for Windows.' ;;
    esac
    case "$rid" in
        osx-x64|linux-arm64) printf '%s\n' "Froglet: experimental build ($rid). Run frog doctor after installation." >&2 ;;
    esac
    case "${HOME:-}" in /*) ;; *) fail 'Set HOME to an absolute path.' ;; esac
    for cmd in curl tar mktemp awk grep; do command -v "$cmd" >/dev/null || fail "Missing $cmd"; done
    command -v sha256sum >/dev/null || command -v shasum >/dev/null || fail 'Need sha256sum or shasum.'
    root="$HOME/.frog/native"
    mkdir -p "$root/bin"
    tmp=$(mktemp -d "$root/.download.XXXXXXXX")
    trap 'rm -rf "$tmp"' EXIT
    trap 'exit 1' INT TERM HUP
    get "native-$rid.txt" "$tmp/channel"
    [ "$(wc -l <"$tmp/channel" | tr -d ' ')" = 1 ] || fail 'Invalid manifest'
    LC_ALL=C grep -Exq '[0-9a-f]{40} [0-9a-f]{64}' "$tmp/channel" || fail 'Invalid revision or SHA-256'
    read -r rev expected <"$tmp/channel"
    file="frog-$rev-$rid.tar.gz"
    get "$file" "$tmp/archive"
    actual=$(checksum "$tmp/archive") || fail 'Cannot calculate SHA-256'
    [ "${actual%% *}" = "$expected" ] || fail 'Archive checksum mismatch'
    mkdir "$tmp/release"
    tar -xzf "$tmp/archive" -C "$tmp/release"
    test -f "$tmp/release/runtime/native/froglet-rt.c" && test -f "$tmp/release/runtime/llvm/fletllvm-full-rt.c" || fail 'Runtime missing'
    [ "$(sed -n '2p' "$tmp/release/VERSION")" = "$rev" ] && [ "$(sed -n '3p' "$tmp/release/VERSION")" = "$rid" ] || fail 'Wrong release or platform'
    test -x "$tmp/release/bin/frog" || fail 'No executable'
    result=$("$tmp/release/bin/frog" --version) || fail 'Cannot start frog. Check OS compatibility.'
    [ "$result" = "$(sed -n '1p' "$tmp/release/VERSION")" ] || fail 'CLI version differs from VERSION'
    case "$result" in 'frog '*' (native Froglet, zero .NET)') ;; *) fail 'Unexpected CLI build' ;; esac
    name="$rev-$rid-$(basename "$tmp" | awk -F. '{print $NF}')"
    mv "$tmp/release" "$root/$name"
    printf '%s\n' '#!/bin/sh' 'exec "$HOME/.frog/native/'"$name"'/bin/frog" "$@"' >"$tmp/frog"
    chmod 755 "$tmp/frog"
    if [ -e "$root/bin/frog" ] && ! grep -Fq 'exec "$HOME/.frog/native/' "$root/bin/frog"; then
        fail 'The existing native launcher was not created by this installer.'
    fi
    mv -f "$tmp/frog" "$root/bin/frog"
    printf '%s\n' "$result" "Installed in $root/bin"
    if ! command -v clang >/dev/null; then
        printf '%s\n' 'Install Xcode Command Line Tools on macOS, or clang and build tools on Linux.'
    fi
    case ":${PATH}:" in
        ":$root/bin:"*) ;;
        *) printf '%s\n' 'Run this now, and add it to your shell profile for future terminals:' 'export PATH="$HOME/.frog/native/bin:$PATH"' ;;
    esac
    printf '%s\n' 'Try: frog doctor' 'Then: frog new hello && cd hello && frog run'
}
install_froglet
