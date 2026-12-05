#!/bin/sh
# Installs `frog`, the command-line tool of Froglet, into ~/.frog/bin. The binary is standalone: it embeds the
# .NET runtime, so nothing else needs to be installed. macOS and Linux; Windows has install.ps1 next to this file.
#
#   curl -fsSL <release>/install.sh | sh             # download the newest release, then ask about PATH
#   curl -fsSL <release>/install.sh | sh -s -- --yes # and add it to PATH without asking
#   sh install.sh --from frog-osx-arm64.tar.gz        # a downloaded archive or a binary
#   sh install.sh --setup                             # then `frog setup --yes`: language server, VS Code extension…
#   installer/frog/install.sh                    # in a checkout: the build of Tools/FrogCli/publish.sh, if any
#
# Options
#   -y, --yes            add frog to PATH without asking
#   --no-modify-path     never touch the shell's startup files (only print the line to add)
#   --from <file|url>    install this binary or .tar.gz archive instead of downloading one
#   --setup              run `frog setup --yes` afterwards, without asking
#   --no-registry        do not write the package registry to ~/.frog/config
#
# Environment
#   FROG_HOME            where frog lives (default ~/.frog); the binary goes to $FROG_HOME/bin
#   FROG_DOWNLOAD_BASE   a release folder (URL) holding frog-<platform>.tar.gz and its .sha256, instead of the
#                        forge's newest frog-v* release
#   FROG_DOWNLOAD_TOKEN  a Forgejo token, sent to the forge only, when the forge asks for one
#
# The script is POSIX sh: no bash needed.
set -eu

# Keep these equal to FrogToolchain's constants (Froglet.Packages/FrogToolchain.cs).
FORGE="https://forge.home.taillet.net"
FORGE_REPOSITORY="alexandre/froglet"
TAG_PREFIX="frog-v"
REGISTRY_URL="http://192.168.0.81:8790"

say() { printf '%s\n' "$*"; }
fail() {
    printf 'error: %s\n' "$1" >&2
    [ $# -gt 1 ] && printf '  → %s\n' "$2" >&2
    exit 1
}

# ───────────────────────────── options ─────────────────────────────

assume_yes=no
modify_path=ask
from=""
run_setup=ask
write_registry=yes
while [ $# -gt 0 ]; do
    case "$1" in
        -y|--yes) assume_yes=yes ;;
        --no-modify-path) modify_path=no ;;
        --setup) run_setup=yes ;;
        --no-registry) write_registry=no ;;
        --from)
            [ $# -ge 2 ] || fail "--from needs a file or an address."
            from="$2"
            shift
            ;;
        --from=*) from="${1#--from=}" ;;
        -h|--help)
            sed -n '2,20p' "$0" 2>/dev/null | sed 's/^# \{0,1\}//' || true
            exit 0
            ;;
        -*) fail "unknown option '$1'." "Options: --yes, --no-modify-path, --from <file|url>, --setup, --no-registry" ;;
        *) from="$1" ;;
    esac
    shift
done

FROG_HOME="${FROG_HOME:-$HOME/.frog}"
BIN="$FROG_HOME/bin"

# ───────────────────────────── platform ─────────────────────────────

case "$(uname -s)" in
    Darwin) os=osx ;;
    Linux) os=linux ;;
    MINGW*|MSYS*|CYGWIN*) fail "on Windows, use install.ps1." "irm <address>/install.ps1 | iex" ;;
    *) fail "unsupported system: $(uname -s)." "frog exists for macOS, Linux and Windows." ;;
esac
case "$(uname -m)" in
    arm64|aarch64) arch=arm64 ;;
    x86_64|amd64) arch=x64 ;;
    *) fail "unsupported processor: $(uname -m)." "frog exists for arm64 and x64." ;;
esac
# A shell running under Rosetta reports x86_64 on an Apple Silicon Mac: the native build is the better one.
if [ "$os" = osx ] && [ "$arch" = x64 ] && [ "$(sysctl -n hw.optional.arm64 2>/dev/null || echo 0)" = 1 ]; then
    arch=arm64
fi
# The Linux builds link against glibc; Alpine and other musl systems need a build frog does not ship yet.
if [ "$os" = linux ] && ldd --version 2>&1 | grep -qi musl; then
    fail "musl systems (Alpine…) are not supported yet." \
        "Build frog on that machine: Tools/FrogCli/publish.sh linux-musl-$arch"
fi
RID="$os-$arch"
ARCHIVE="frog-$RID.tar.gz"

# ───────────────────────────── what to install ─────────────────────────────

WORK="$(mktemp -d 2>/dev/null || mktemp -d -t frog)"
trap 'rm -rf "$WORK"' EXIT INT TERM

download() { # <url> <file>: 0 when fetched, 1 otherwise (the caller explains the failure)
    # The token goes to the forge only, never to another host a variable names. It is passed on standard input,
    # so it never shows in the process list.
    token_header=""
    case "$1" in
        "$FORGE"/*) [ -n "${FROG_DOWNLOAD_TOKEN:-}" ] && token_header="Authorization: token $FROG_DOWNLOAD_TOKEN" ;;
    esac
    if command -v curl >/dev/null 2>&1; then
        if [ -n "$token_header" ]; then
            printf '%s\n' "$token_header" |
                curl --proto '=https,file' --proto-redir '=https' --tlsv1.2 -fsSL -H @- "$1" -o "$2" 2>/dev/null
        else
            curl --proto '=https,file' --proto-redir '=https' --tlsv1.2 -fsSL "$1" -o "$2" 2>/dev/null
        fi
    elif command -v wget >/dev/null 2>&1; then
        if [ -n "$token_header" ]; then
            wget -q --header="$token_header" -O "$2" "$1"
        else
            wget -q -O "$2" "$1"
        fi
    else
        fail "neither curl nor wget is installed: frog cannot be downloaded."
    fi
}

# The newest frog-v* release of the forge (the repository may hold other releases): its download folder.
latest_base() {
    api="$FORGE/api/v1/repos/$FORGE_REPOSITORY/releases?limit=50"
    download "$api" "$WORK/releases.json" ||
        fail "could not read the releases of $FORGE." \
            "The forge may need a token (FROG_DOWNLOAD_TOKEN=<token>), or give a release folder (FROG_DOWNLOAD_BASE) or an archive (--from)."
    # Without jq: every tag_name, then the highest frog-v<digits and dots> (a prerelease's suffix keeps it out).
    tag="$(tr ',' '\n' < "$WORK/releases.json" |
        sed -n "s/.*\"tag_name\" *: *\"\\($TAG_PREFIX[0-9][0-9.]*\\)\".*/\\1/p" |
        sort -t. -k1,1 -k2,2n -k3,3n | tail -n 1)"
    [ -n "$tag" ] || fail "the forge has no frog release yet ($FORGE_REPOSITORY, tags $TAG_PREFIX*)."
    printf '%s/%s/releases/download/%s\n' "$FORGE" "$FORGE_REPOSITORY" "$tag"
}

sha256_of() {
    if command -v shasum >/dev/null 2>&1; then
        shasum -a 256 "$1" | cut -d' ' -f1
    elif command -v sha256sum >/dev/null 2>&1; then
        sha256sum "$1" | cut -d' ' -f1
    else
        echo ""
    fi
}

# Without --from, a checkout that holds a local build installs that build (the developer's case); anyone else
# downloads the release for this platform.
# Piped into sh, $0 is the shell's name, never a path to this file.
script_dir=""
case "$0" in
    */install.sh|install.sh) script_dir="$(cd "$(dirname "$0")" 2>/dev/null && pwd || echo "")" ;;
esac
if [ -z "$from" ]; then
    if [ -n "$script_dir" ] && [ -f "$script_dir/../../artifacts/frog/$RID/frog" ]; then
        from="$(cd "$script_dir/../.." && pwd)/artifacts/frog/$RID/frog"
        say "Using the local build: $from"
    fi
fi

if [ -z "$from" ]; then
    base="${FROG_DOWNLOAD_BASE:-}"
    if [ -z "$base" ]; then
        base="$(latest_base)" || exit 1 # latest_base already said why
    fi
    base="${base%/}"
    say "Downloading frog for $RID…"
    download "$base/$ARCHIVE" "$WORK/$ARCHIVE" ||
        fail "could not download $base/$ARCHIVE" \
            "Check the connection, or give an archive: sh install.sh --from $ARCHIVE"
    if download "$base/$ARCHIVE.sha256" "$WORK/$ARCHIVE.sha256"; then
        expected="$(cut -d' ' -f1 < "$WORK/$ARCHIVE.sha256" | tr -d '\r\n')"
        actual="$(sha256_of "$WORK/$ARCHIVE")"
        if [ -z "$actual" ]; then
            say "warning: neither shasum nor sha256sum is installed, the checksum was not verified."
        elif [ "$expected" != "$actual" ]; then
            fail "the downloaded archive is corrupt (unexpected SHA-256 checksum)." "Run the installer again."
        fi
    else
        say "warning: no $ARCHIVE.sha256 next to the archive, its checksum was not verified."
    fi
    from="$WORK/$ARCHIVE"
else
    case "$from" in
        https://*|file://*)
            name="$(basename "$from")"
            download "$from" "$WORK/$name" || fail "could not download $from"
            from="$WORK/$name"
            ;;
        http://*) fail "refused: $from is not encrypted." "Use an https:// address." ;;
        *) [ -f "$from" ] || fail "file not found: $from" "Build frog first: Tools/FrogCli/publish.sh" ;;
    esac
fi

mkdir -p "$WORK/unpacked"
case "$from" in
    *.tar.gz|*.tgz)
        tar -xzf "$from" -C "$WORK/unpacked" frog 2>/dev/null ||
            fail "the archive $(basename "$from") holds no frog binary."
        ;;
    *) cp "$from" "$WORK/unpacked/frog" ;;
esac
chmod +x "$WORK/unpacked/frog"
# A file downloaded by a browser carries the macOS quarantine flag, which would block the first launch.
if [ "$os" = osx ] && command -v xattr >/dev/null 2>&1; then
    xattr -d com.apple.quarantine "$WORK/unpacked/frog" 2>/dev/null || true
fi
# A release built on Linux or Windows is not signed, and Apple Silicon kills an unsigned program: an ad-hoc
# signature (no identity, made on this machine) is enough to run it.
if [ "$os" = osx ] && [ -x /usr/bin/codesign ]; then
    /usr/bin/codesign --force --sign - "$WORK/unpacked/frog" >/dev/null 2>&1 || true
fi

# Run it before installing it, so a broken or foreign binary never replaces a working frog.
version="$("$WORK/unpacked/frog" --version 2>/dev/null)" ||
    fail "this binary does not start on this machine ($RID)." "Check that it was built for $RID."
version="$(printf '%s\n' "$version" | head -n 1)" # the first line; the second names the native runtime
case "$version" in
    frog\ *) ;;
    *) fail "this binary is not frog (it answers '$version')." ;;
esac

previous=""
if [ -x "$BIN/frog" ]; then previous="$("$BIN/frog" --version 2>/dev/null | head -n 1 || true)"; fi
mkdir -p "$BIN"
cp "$WORK/unpacked/frog" "$BIN/.frog.new"
mv -f "$BIN/.frog.new" "$BIN/frog"

# ───────────────────────────── registry ─────────────────────────────

# The package registry, for every project, unless one is already chosen (frog reads ~/.frog/config).
registry_written=no
if [ "$write_registry" = yes ] && [ -z "${FROG_REGISTRY:-}" ] && ! grep -Eq '^[[:space:]]*registry[[:space:]]*=' "$FROG_HOME/config" 2>/dev/null; then
    printf 'registry = %s\n' "$REGISTRY_URL" >> "$FROG_HOME/config"
    registry_written=yes
fi

# ───────────────────────────── PATH ─────────────────────────────

# The line to add, written with $HOME when possible so a synced dotfile works on another account too.
case "$BIN" in
    "$HOME"/*) bin_shown="\$HOME/${BIN#"$HOME"/}" ;;
    *) bin_shown="$BIN" ;;
esac

shell_name="$(basename "${SHELL:-sh}")"
case "$shell_name" in
    zsh)
        profile="${ZDOTDIR:-$HOME}/.zshrc"
        path_line="export PATH=\"$bin_shown:\$PATH\""
        ;;
    bash)
        # macOS terminals open login shells, which read .bash_profile; Linux terminals read .bashrc.
        if [ "$os" = osx ]; then profile="$HOME/.bash_profile"; else profile="$HOME/.bashrc"; fi
        path_line="export PATH=\"$bin_shown:\$PATH\""
        ;;
    fish)
        profile="${XDG_CONFIG_HOME:-$HOME/.config}/fish/conf.d/frog.fish"
        path_line="fish_add_path \"$BIN\""
        ;;
    *)
        profile="$HOME/.profile"
        path_line="export PATH=\"$bin_shown:\$PATH\""
        ;;
esac
case "$profile" in
    "$HOME"/*) profile_shown="~/${profile#"$HOME"/}" ;;
    *) profile_shown="$profile" ;;
esac

on_path=no
case ":${PATH:-}:" in *":$BIN:"*) on_path=yes ;; esac
already_written=no
if [ -f "$profile" ] && grep -F "$BIN" "$profile" >/dev/null 2>&1; then already_written=yes; fi
if [ -f "$profile" ] && grep -F "$bin_shown" "$profile" >/dev/null 2>&1; then already_written=yes; fi

path_changed=no
if [ "$on_path" = no ] && [ "$already_written" = no ] && [ "$modify_path" != no ]; then
    answer=""
    if [ "$assume_yes" = yes ]; then
        answer=y
    elif (true < /dev/tty) 2>/dev/null; then
        # Piped into sh, the script's standard input is the script itself: the question goes to the terminal.
        # (Probed in a subshell: a failed redirection on exec would end a POSIX shell.)
        printf 'Add frog to PATH in %s? [Y/n] ' "$profile_shown" > /dev/tty
        read -r answer < /dev/tty || answer=n
        [ -n "$answer" ] || answer=y
    else
        answer=n
        say "No terminal to ask: $profile_shown is left unchanged."
    fi
    case "$answer" in
        [yY]*)
            mkdir -p "$(dirname "$profile")"
            if [ -s "$profile" ] && [ -n "$(tail -c 1 "$profile")" ]; then printf '\n' >> "$profile"; fi
            printf '\n# frog, the Froglet tool (added by install.sh)\n%s\n' "$path_line" >> "$profile"
            path_changed=yes
            ;;
    esac
fi

# ───────────────────────────── done ─────────────────────────────

say ""
if [ -n "$previous" ] && [ "$previous" != "$version" ]; then
    done_title="$version installed (replaces $previous)"
elif [ -n "$previous" ]; then
    done_title="$version reinstalled"
else
    done_title="$version installed"
fi
say "     .-.   .-."
say "    ( o )-( o )     $done_title"
say "  .-'         '-.   $BIN/frog"
say " (   '._____.'   )"
say "  '-..._______..-'"
say ""
if [ "$on_path" = yes ]; then
    :
elif [ "$path_changed" = yes ]; then
    say "PATH updated in $profile_shown. For this terminal:"
    say "  $path_line"
elif [ "$already_written" = yes ]; then
    say "$profile_shown already adds frog to PATH; open a new terminal to use it."
else
    say "To use frog, add this line to $profile_shown:"
    say "  $path_line"
fi
if [ "$registry_written" = yes ]; then
    say "Package registry: $REGISTRY_URL (in $FROG_HOME/config)."
fi

# ───────────────────────────── the rest ─────────────────────────────

# The language server, the VS Code extension and FrogLight: frog setup asks for each.
if [ "$run_setup" = ask ] && [ "$assume_yes" = no ] && (true < /dev/tty) 2>/dev/null; then
    printf '\nInstall the language server and the VS Code extension now (frog setup)? [Y/n] ' > /dev/tty
    read -r answer < /dev/tty || answer=n
    case "$answer" in ""|[yYoO]*) run_setup=yes ;; esac
fi
if [ "$run_setup" = yes ]; then
    say ""
    "$BIN/frog" setup --yes || say "frog setup did not finish: frog doctor says what is missing."
fi

say ""
say "To start:"
say "  frog new hello"
say "  cd hello"
say "  frog run"
say ""
say "frog doctor shows what is installed around frog; frog setup installs the rest."
