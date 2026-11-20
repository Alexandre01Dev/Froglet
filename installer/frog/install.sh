#!/bin/sh
# Installs a standalone `frog` into ~/.frog/bin (or $FROG_HOME/bin). No .NET needed.
#
#   installer/frog/install.sh                       # the binary built by Tools/FrogCli/publish.sh
#   installer/frog/install.sh path/to/frog          # a given binary
#   installer/frog/install.sh frog-osx-arm64.tar.gz # or the archive publish.sh made
set -eu

HERE="$(cd "$(dirname "$0")" && pwd)"
REPO="$(cd "$HERE/../.." && pwd)"
TARGET="${FROG_HOME:-$HOME/.frog}/bin"

case "$(uname -s)" in Darwin) os=osx ;; Linux) os=linux ;; *) os=unknown ;; esac
case "$(uname -m)" in arm64|aarch64) arch=arm64 ;; x86_64|amd64) arch=x64 ;; *) arch=unknown ;; esac
RID="$os-$arch"

SOURCE="${1:-$REPO/artifacts/frog/$RID/frog}"
if [ ! -f "$SOURCE" ]; then
    echo "frog introuvable : $SOURCE" >&2
    echo "Construisez-le d'abord : Tools/FrogCli/publish.sh" >&2
    exit 1
fi

mkdir -p "$TARGET"
case "$SOURCE" in
    *.tar.gz) tar -xzf "$SOURCE" -C "$TARGET" frog ;;
    *) cp "$SOURCE" "$TARGET/frog" ;;
esac
chmod +x "$TARGET/frog"
# A binary downloaded through a browser carries the macOS quarantine flag; a local build does not.
if [ "$os" = osx ] && command -v xattr >/dev/null 2>&1; then
    xattr -d com.apple.quarantine "$TARGET/frog" 2>/dev/null || true
fi

echo "frog installé dans $TARGET/frog"
"$TARGET/frog" --version

case ":$PATH:" in
    *":$TARGET:"*) ;;
    *)
        echo
        echo "Ajoutez-le à votre PATH, par exemple dans ~/.zshrc ou ~/.bashrc :"
        echo "  export PATH=\"$TARGET:\$PATH\""
        ;;
esac
