#!/bin/sh
# Installs `frog`, the command-line tool of Froglet, into ~/.frog/bin. The binary is standalone: it embeds the
# .NET runtime, so nothing else needs to be installed. macOS and Linux; Windows has install.ps1 next to this file.
# The release's ai/ folder (the language's text, starters and examples for an AI agent) goes to ~/.frog/ai.
#
# PATH: ~/.frog/env adds ~/.frog/bin to PATH once. The installer sources it from ~/.profile (login shells, the
# desktop session), ~/.bash_profile or ~/.bash_login when one exists, the top of ~/.bashrc (before its "not
# interactive" return, so `ssh host frog` works), ~/.zshenv (every zsh) and fish's conf.d. A second install adds
# nothing. Without a terminal to ask (an agent, a script), it adds the lines: --no-modify-path prevents it.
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
            sed -n '2,28p' "$0" 2>/dev/null | sed 's/^# \{0,1\}//' || true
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
        # frog, and ai/ when the release has it (releases up to 0.1.2 hold frog alone).
        { tar -xzf "$from" -C "$WORK/unpacked" 2>/dev/null && [ -f "$WORK/unpacked/frog" ]; } ||
            fail "the archive $(basename "$from") holds no frog binary."
        ;;
    *) cp "$from" "$WORK/unpacked/frog" ;;
esac
# The agent's folder: the release's, else, run from a checkout, the one assembled from the checkout.
ai_source=""
if [ -f "$WORK/unpacked/ai/README.md" ]; then
    ai_source="$WORK/unpacked/ai"
elif [ -n "$script_dir" ] && [ -f "$script_dir/../ai/assemble.sh" ] &&
    sh "$script_dir/../ai/assemble.sh" "$script_dir/../.." "$WORK/ai" >/dev/null 2>&1; then
    ai_source="$WORK/ai"
fi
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

# The agent's folder replaces the one of an earlier install, whole: a file the new release dropped goes too.
AI="$FROG_HOME/ai"
ai_installed=no
if [ -n "$ai_source" ]; then
    rm -rf "$FROG_HOME/.ai.new"
    cp -R "$ai_source" "$FROG_HOME/.ai.new"
    rm -rf "$AI"
    mv "$FROG_HOME/.ai.new" "$AI"
    ai_installed=yes
fi

# ───────────────────────────── registry ─────────────────────────────

# The package registry, for every project, unless one is already chosen (frog reads ~/.frog/config).
registry_written=no
if [ "$write_registry" = yes ] && [ -z "${FROG_REGISTRY:-}" ] && ! grep -Eq '^[[:space:]]*registry[[:space:]]*=' "$FROG_HOME/config" 2>/dev/null; then
    printf 'registry = %s\n' "$REGISTRY_URL" >> "$FROG_HOME/config"
    registry_written=yes
fi

# ───────────────────────────── PATH ─────────────────────────────

# A path as a shell reads it between double quotes: with $HOME when possible, so a synced dotfile works on another
# account too, and with \ " $ ` escaped.
quoted_path() {
    case "$1" in
        "$HOME"/*) printf '$HOME/%s' "$(printf '%s' "${1#"$HOME"/}" | sed 's/[\\"$`]/\\&/g')" ;;
        *) printf '%s' "$1" | sed 's/[\\"$`]/\\&/g' ;;
    esac
}
shown() { # a file's name for a message
    case "$1" in
        "$HOME"/*) printf '~/%s' "${1#"$HOME"/}" ;;
        *) printf '%s' "$1" ;;
    esac
}
bin_q="$(quoted_path "$BIN")"
ENV_FILE="$FROG_HOME/env"
env_q="$(quoted_path "$ENV_FILE")"

# ~/.frog/env: frog's folder on PATH, once, however many startup files source it. Written at each install.
{
    printf '# frog, the Froglet tool: puts its folder on PATH once. Written by install.sh; the shells source it.\n'
    printf 'case ":${PATH:-}:" in\n'
    printf '    *:"%s":*) ;;\n' "$bin_q"
    printf '    *) export PATH="%s${PATH:+:$PATH}" ;;\n' "$bin_q"
    printf 'esac\n'
} > "$ENV_FILE"
source_line="if [ -f \"$env_q\" ]; then . \"$env_q\"; fi"
marker="# frog, the Froglet tool (added by install.sh)"

shell_name="$(basename "${SHELL:-sh}")"
fish_file="${XDG_CONFIG_HOME:-$HOME/.config}/fish/conf.d/frog.fish"
fish_line="if not contains -- \"$BIN\" \$PATH; set -gx PATH \"$BIN\" \$PATH; end"

# Calls <command> <file> <top|end> for each startup file the source line goes in.
each_startup_file() {
    # Login shells (sh, dash, bash without a .bash_profile) and the desktop session: what an IDE or an agent
    # started from the desktop inherits.
    "$1" "$HOME/.profile" end
    # A bash login shell reads the first of these and then not ~/.profile.
    if [ -f "$HOME/.bash_profile" ]; then
        "$1" "$HOME/.bash_profile" end
    elif [ -f "$HOME/.bash_login" ]; then
        "$1" "$HOME/.bash_login" end
    fi
    # Interactive bash, and bash run by ssh for a command: at the top, before .bashrc returns when not interactive.
    if [ -f "$HOME/.bashrc" ] || [ "$shell_name" = bash ]; then
        "$1" "$HOME/.bashrc" top
    fi
    # Every zsh reads .zshenv: interactive, login, and `zsh -c`.
    if [ "$shell_name" = zsh ] || [ "$os" = osx ] || command -v zsh >/dev/null 2>&1 || [ -f "${ZDOTDIR:-$HOME}/.zshrc" ]; then
        "$1" "${ZDOTDIR:-$HOME}/.zshenv" end
    fi
}
has_line() {
    [ -f "$1" ] && { grep -F "$env_q" "$1" >/dev/null 2>&1 || grep -F "$ENV_FILE" "$1" >/dev/null 2>&1; }
}
missing_files=""
note_missing() {
    has_line "$1" || missing_files="$missing_files $(shown "$1")"
}
written_files=""
write_line() {
    has_line "$1" && return 0
    mkdir -p "$(dirname "$1")"
    if [ "$2" = top ] && [ -s "$1" ]; then
        # Rewritten in place (not moved): a symbolic link to a dotfile repository stays one.
        { printf '%s\n%s\n\n' "$marker" "$source_line"; cat "$1"; } > "$WORK/startup"
        cat "$WORK/startup" > "$1"
    else
        if [ -s "$1" ] && [ -n "$(tail -c 1 "$1")" ]; then printf '\n' >> "$1"; fi
        printf '\n%s\n%s\n' "$marker" "$source_line" >> "$1"
    fi
    written_files="$written_files $(shown "$1")"
}
fish_wanted=no
if [ "$shell_name" = fish ] || [ -d "${XDG_CONFIG_HOME:-$HOME/.config}/fish" ]; then fish_wanted=yes; fi

on_path=no
case ":${PATH:-}:" in *":$BIN:"*) on_path=yes ;; esac

path_changed=no
if [ "$modify_path" != no ]; then
    each_startup_file note_missing
    if [ "$fish_wanted" = yes ] && ! grep -F "$BIN" "$fish_file" >/dev/null 2>&1; then
        missing_files="$missing_files $(shown "$fish_file")"
    fi
    if [ -n "$missing_files" ]; then
        answer=""
        if [ "$assume_yes" = yes ]; then
            answer=y
        elif (true < /dev/tty) 2>/dev/null; then
            # Piped into sh, the script's standard input is the script itself: the question goes to the terminal.
            # (Probed in a subshell: a failed redirection on exec would end a POSIX shell.)
            printf 'Add frog to PATH in%s? [Y/n] ' "$missing_files" > /dev/tty
            read -r answer < /dev/tty || answer=n
            [ -n "$answer" ] || answer=y
        else
            # An agent or a script: a frog it cannot find is worse than a line it did not ask for.
            answer=y
            say "No terminal to ask: frog goes on PATH in$missing_files (--no-modify-path leaves them alone)."
        fi
        case "$answer" in
            [yY]*)
                each_startup_file write_line
                if [ "$fish_wanted" = yes ] && ! grep -F "$BIN" "$fish_file" >/dev/null 2>&1; then
                    mkdir -p "$(dirname "$fish_file")"
                    printf '%s\n%s\n' "$marker" "$fish_line" > "$fish_file"
                    written_files="$written_files $(shown "$fish_file")"
                fi
                path_changed=yes
                ;;
        esac
    fi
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
if [ "$path_changed" = yes ]; then
    say "PATH: frog added in$written_files. New terminals find frog."
elif [ "$modify_path" = no ]; then
    say "PATH left unchanged (--no-modify-path). To find frog, add this line to your shell's startup file:"
    say "  $source_line"
elif [ -z "$missing_files" ]; then
    say "PATH: your startup files already add frog."
else
    say "PATH left unchanged. To find frog, add this line to your shell's startup file:"
    say "  $source_line"
fi
if [ "$on_path" = no ]; then
    say "For this terminal:  . \"$env_q\""
    say "An editor or an agent started before now does not see frog until it is restarted."
fi
if [ "$registry_written" = yes ]; then
    say "Package registry: $REGISTRY_URL (in $(shown "$FROG_HOME/config"))."
fi
if [ "$ai_installed" = yes ]; then
    say "For an AI agent: $(shown "$AI")/README.md (the language's text, starters and examples, offline)."
fi

# ───────────────────────────── the rest ─────────────────────────────

# A first project, in a temporary folder: no network, no question, under a second. It shows that frog runs here.
mkdir -p "$WORK/check"
if (cd "$WORK/check" && "$BIN/frog" new hello > "$WORK/check.log" 2>&1 && cd hello &&
    "$BIN/frog" run > "$WORK/check.out" 2>> "$WORK/check.log"); then
    say "Checked: a new project runs here ($(head -n 1 "$WORK/check.out"))."
else
    say "warning: a new project did not run here: $(grep -m1 . "$WORK/check.log" 2>/dev/null || true)"
    say "  frog doctor says what is missing."
fi

# The language server, the VS Code extension and FrogLight: frog setup downloads them and asks for each.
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
say "Next:"
say "  frog new hello            a project (frog new hello --ui: with a screen, ui/app.fletx and its style)"
say "  cd hello"
say "  frog run                  run it; frog test runs its tests"
say "  frog run --native         compile it with the C compiler, then run it"
say "  frog build --target web   build it for a browser, into ../hello-web"
say "  frog ai skills            give an AI agent the project's skill and .mcp.json"
if [ "$run_setup" != yes ]; then
    say "Not run: frog setup, which downloads the language server and the VS Code extension and asks first."
fi
say "frog doctor shows what is installed around frog."
