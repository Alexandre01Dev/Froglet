#!/bin/sh
# Installs frog, the Froglet command written in Froglet, with no Node.js: it takes the same two tarballs npm would
# (froglet and froglet-<os>-<cpu>) from the npm registry and lays them out in ~/.frog (DESIGN-ZERO-CONFIG.md):
#   ~/.frog/bin/frog     the binary, checked against the SHA-256 that froglet's checksums.json gives
#   ~/.frog/ai/          the rules, examples, starters and lookup pack (frog brief, frog example, frog new --template)
#   ~/.frog/runtime/     the C runtime that frog run and frog build --native compile
#   ~/.frog/env          the PATH line, sourced from ~/.profile, the top of ~/.bashrc and ~/.zshenv
#
#   curl -fsSL <site>/install.sh | sh                      then: frog new my-site --template lilyframe
#   curl -fsSL <site>/install.sh | sh -s -- --no-modify-path
#
# FROGLET_REGISTRY (default https://registry.npmjs.org), FROGLET_VERSION (default: the registry's latest), FROG_HOME
# (default ~/.frog). It needs curl or wget, tar, and sha256sum or shasum. It runs nothing it downloaded.
set -eu

registry=${FROGLET_REGISTRY:-https://registry.npmjs.org}
registry=${registry%/}
frog_home=${FROG_HOME:-$HOME/.frog}
modify_path=yes
for arg in "$@"; do
    case "$arg" in
        --no-modify-path) modify_path=no ;;
        --yes|-y) ;;
        *) echo "install.sh: unknown option $arg (options: --no-modify-path)" >&2; exit 2 ;;
    esac
done

fail() { echo "install.sh: $*" >&2; exit 1; }

case "$(uname -s)" in
    Linux) os=linux ;;
    Darwin) os=darwin ;;
    *) fail "no Froglet build for $(uname -s); on Windows run install.ps1" ;;
esac
case "$(uname -m)" in
    x86_64|amd64) cpu=x64 ;;
    aarch64|arm64) cpu=arm64 ;;
    *) fail "no Froglet build for $(uname -m)" ;;
esac
platform="froglet-$os-$cpu"

fetch() {
    if command -v curl > /dev/null 2>&1; then
        curl -fsSL "$1" -o "$2"
    elif command -v wget > /dev/null 2>&1; then
        wget -q -O "$2" "$1"
    else
        fail "neither curl nor wget is installed"
    fi
}
sha256() {
    if command -v sha256sum > /dev/null 2>&1; then
        sha256sum "$1" | cut -d ' ' -f 1
    else
        shasum -a 256 "$1" | cut -d ' ' -f 1
    fi
}

tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT
version=${FROGLET_VERSION:-}
if [ -z "$version" ]; then
    fetch "$registry/froglet" "$tmp/froglet.json" || fail "cannot read $registry/froglet"
    version=$(tr -d ' \n' < "$tmp/froglet.json" | sed -n 's/.*"dist-tags":{[^}]*"latest":"\([^"]*\)".*/\1/p')
    [ -n "$version" ] || fail "no latest version of froglet in $registry"
fi
echo "Installing frog $version ($platform) into $frog_home"
fetch "$registry/froglet/-/froglet-$version.tgz" "$tmp/froglet.tgz" || fail "cannot download froglet $version"
fetch "$registry/$platform/-/$platform-$version.tgz" "$tmp/binary.tgz" || fail "cannot download $platform $version"
mkdir "$tmp/froglet" "$tmp/binary"
tar xzf "$tmp/froglet.tgz" -C "$tmp/froglet"
tar xzf "$tmp/binary.tgz" -C "$tmp/binary"
expected=$(tr -d ' \n' < "$tmp/froglet/package/checksums.json" | sed -n "s/.*\"$platform\":\"\([0-9a-f]*\)\".*/\1/p")
[ -n "$expected" ] || fail "froglet $version holds no checksum for $platform"
actual=$(sha256 "$tmp/binary/package/bin/frog")
[ "$actual" = "$expected" ] || fail "$platform $version does not match its checksum (expected $expected, found $actual); nothing was installed"

mkdir -p "$frog_home/bin"
cp "$tmp/binary/package/bin/frog" "$frog_home/bin/frog.new"
chmod 755 "$frog_home/bin/frog.new"
mv -f "$frog_home/bin/frog.new" "$frog_home/bin/frog"
rm -rf "$frog_home/ai" "$frog_home/runtime"
cp -R "$tmp/froglet/package/ai" "$frog_home/ai"
cp -R "$tmp/froglet/package/runtime" "$frog_home/runtime"

line=". \"$frog_home/env\""
cat > "$frog_home/env" <<EOF
# frog (Froglet): put $frog_home/bin on PATH once.
case ":\$PATH:" in *":$frog_home/bin:"*) ;; *) PATH="$frog_home/bin:\$PATH"; export PATH ;; esac
EOF
if [ "$modify_path" = yes ]; then
    for rc in "$HOME/.profile" "$HOME/.zshenv"; do
        if [ "$rc" = "$HOME/.zshenv" ] && ! command -v zsh > /dev/null 2>&1; then continue; fi
        grep -qsF "$line" "$rc" || printf '\n%s\n' "$line" >> "$rc"
    done
    # At the top of ~/.bashrc: Debian's returns early when the shell is not interactive, so a line appended below
    # never runs for an agent's or an IDE's `bash -c`.
    if [ -f "$HOME/.bashrc" ] && ! grep -qsF "$line" "$HOME/.bashrc"; then
        { printf '%s\n' "$line"; cat "$HOME/.bashrc"; } > "$HOME/.bashrc.frog" && mv "$HOME/.bashrc.frog" "$HOME/.bashrc"
    fi
fi

"$frog_home/bin/frog" version
echo
if [ "$modify_path" = yes ]; then
    echo "New terminals find frog. In this one: $line"
else
    echo "frog is not on PATH (--no-modify-path): run $frog_home/bin/frog, or add $frog_home/bin to PATH."
fi
echo "A LilyFrame site:  frog new my-site --template lilyframe && cd my-site && frog build"
echo "An AI agent reads the project's AGENTS.md; Claude Code also runs frog fix --hook after each edit."
