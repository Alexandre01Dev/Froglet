#!/bin/sh
set -eu
root=$(CDPATH= cd -- "$(dirname -- "$0")/../.." && pwd -P)
tmp=$(mktemp -d "${TMPDIR:-/tmp}/froglet-package-safety.XXXXXXXX")
trap 'rm -rf -- "$tmp"' EXIT
trap 'exit 1' HUP INT TERM
version=0.2.0-preview.1
sentinel="$tmp/Froglet.$version.nupkg"
printf 'existing package\n' > "$sentinel"
if "$root/scripts/pack-local.sh" --output "$tmp" --version "$version" --offline; then
    echo "Existing package was not rejected" >&2; exit 1
fi
[ "$(cat "$sentinel")" = 'existing package' ] || { echo "Existing package was changed" >&2; exit 1; }
for invalid in '../escape' '0.2.0' '0.2.0-preview.01' '0.2.0-preview.1/../../escape' "0.2.0-preview.1
../escape"; do
    if "$root/scripts/pack-local.sh" --output "$tmp" --version "$invalid" --offline; then
        echo "Invalid version accepted: $invalid" >&2; exit 1
    fi
done
[ "$(find "$tmp" -type f | wc -l | tr -d ' ')" = 1 ] || { echo "Unexpected files created" >&2; exit 1; }
echo "No-clobber and version validation verified."
