#!/usr/bin/env bash
# Install both languages into a registry directory, leaving existing installations alone.
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
kernels="$here/../kernels/froglet.kernel"
registry=${1:?usage: bash install.sh /absolute/path/to/languages}
mkdir -p "$registry"
for id in wrapsum capsum; do
    if [[ -e "$registry/$id" || -L "$registry/$id" ]]; then
        echo "Already installed: $registry/$id. Choose a new release directory." >&2
        exit 1
    fi
done

install_language() {
    local id=$1 implementation=$2
    mkdir "$registry/$id"
    mkdir "$registry/$id/kernel"
    cp "$here/$id/language.json" "$here/$id/main.fgram" "$registry/$id/"
    cp "$kernels/$implementation.flet" "$registry/$id/kernel/add.flet"
}
install_language wrapsum int32
install_language capsum capped

# Snapshot the syntax once per release. Each name is a regular file inside its package.
cp "$here/syntax.fgram" "$kernels/sum.fgram" "$registry/wrapsum/"
for piece in syntax.fgram sum.fgram; do
    ln "$registry/wrapsum/$piece" "$registry/capsum/$piece"
    chmod a-w "$registry/wrapsum/$piece"
done
