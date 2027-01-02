#!/usr/bin/env bash
# build-runners.sh <output folder> [dom] [page] [embed]: the libraries that run Froglet's bytecode inside another
# program, with their headers, all three when none is named:
#
#   fletvm_dom     a page's script that drives its document itself (PageDom.flet)
#   fletvm_page    a page's logic that answers its effects as text (PageLogic.flet)
#   fletvm_embed   any library's functions, called by name (Embed.flet: Java, Python, C)
#
# FROG names the frog that builds them (default: `frog` of the PATH), which must be the self-compiled one. Each is one
# file with nothing beside it to load; clang makes them, a minute or two each.
set -euo pipefail
[ $# -ge 1 ] || { echo "usage: build-runners.sh <output folder> [dom] [page] [embed]" >&2; exit 2; }
here=$(cd "$(dirname "$0")" && pwd)
export FROG_REPO_ROOT=${FROG_REPO_ROOT:-$(cd "$here/../.." && pwd)}
frog=${FROG:-frog}
mkdir -p "$1"
out=$(cd "$1" && pwd)
shift
[ $# -gt 0 ] || set -- dom page embed

"$frog" --version | grep -Eq 'selfhost|native Froglet' || { echo "build-runners.sh: $frog is not the self-compiled frog (set FROG)" >&2; exit 2; }
work=$(mktemp -d)
trap 'rm -r "$work"' EXIT
for name in "$@"; do
    case "$name" in
        dom) file=PageDom.flet ;;
        page) file=PageLogic.flet ;;
        embed) file=Embed.flet ;;
        *) echo "build-runners.sh: no runner is called $name (dom, page, embed)" >&2; exit 2 ;;
    esac
    (cd "$here" && "$frog" build --lib "$file" --shared --name "fletvm_$name" -o "$work/$name")
    # (Copied under another name, then moved: a program that has the library open keeps the one it opened.)
    for built in "$work/$name"/*fletvm_"$name".*; do
        cp "$built" "$out/.new-$(basename "$built")"
        mv -f "$out/.new-$(basename "$built")" "$out/$(basename "$built")"
    done
done
# The commit they were built from, for who packs them beside a frog (installer/native/package.py): a machine goes with the
# frog of its own commit. Nothing when the sources are not those of a commit.
if [ -z "$(git -C "$here" status --porcelain -- "$FROG_REPO_ROOT/Tools" 2>/dev/null || echo none)" ]; then
    git -C "$here" rev-parse HEAD > "$out/fletvm.commit"
else
    rm -f "$out/fletvm.commit"
fi
ls -l "$out" | sed -n 's/.* \([^ ]*fletvm_[^ ]*\)$/\1/p'
