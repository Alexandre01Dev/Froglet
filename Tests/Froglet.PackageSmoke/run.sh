#!/bin/sh
# Run from any directory. TMPDIR may select the parent of the disposable consumer.
set -eu
if [ "$#" -lt 4 ] || [ "$#" -gt 5 ] || [ ! -d "$1" ] || [ "$3" != '--expected-commit' ]; then
    echo "Usage: $0 PACKAGE_FEED MAJOR.MINOR.PATCH-preview.N --expected-commit SHA [--audit-std]" >&2
    exit 2
fi
feed=$(CDPATH= cd -- "$1" && pwd -P)
version=$2
expected_commit=$4
audit_std=false
if [ "$#" -eq 5 ]; then
    [ "$5" = '--audit-std' ] || { echo "Unknown option: $5" >&2; exit 2; }
    audit_std=true
fi
case "$version" in *[!0123456789.preview-]*|'') echo "Invalid preview version: $version" >&2; exit 2 ;; esac
printf '%s\n' "$version" | grep -Eq '^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)-preview\.(0|[1-9][0-9]*)$' || {
    echo "Invalid preview version: $version" >&2; exit 2;
}
root=$(CDPATH= cd -- "$(dirname -- "$0")/../.." && pwd -P)
python3 "$root/Tests/Froglet.PackageSmoke/inspect.py" "$feed" "$version" "$root" \
    --expected-commit "$expected_commit"
tmp=$(mktemp -d "${TMPDIR:-/tmp}/froglet-package-smoke.XXXXXXXX")
trap 'rm -rf -- "$tmp"' EXIT
trap 'exit 1' HUP INT TERM
cp -R "$root/Tests/Froglet.PackageSmoke/Consumer" "$tmp/consumer"
cp -R "$root/Tests/Froglet.PackageSmoke/PlainConsumer" "$tmp/plain"
mkdir "$tmp/restore"
export NUGET_PACKAGES="$tmp/restore/packages"
export NUGET_HTTP_CACHE_PATH="$tmp/restore/http-cache"
cd "$tmp/consumer"
"$root/Tests/Froglet.PackageSmoke/restore-consumer.sh" Consumer.csproj "$feed" "$version" "$tmp/restore"
python3 "$root/Tests/Froglet.PackageSmoke/check-assets.py" obj/project.assets.json "$feed" "$version" "$tmp/restore" sdk
dotnet build Consumer.csproj --no-restore -p:PackageSmokeVersion="$version"
if [ "$audit_std" = true ]; then
    # An exact, deliberately separate contract audit. Current checked-in contract is known to drift.
    dotnet run --project Consumer.csproj --no-build --no-restore -p:PackageSmokeVersion="$version" -- --audit-std
    exit 0
fi
dotnet run --project Consumer.csproj --no-build --no-restore -p:PackageSmokeVersion="$version"
dotnet publish Consumer.csproj --no-restore -o "$tmp/publish" -p:PackageSmokeVersion="$version"
dotnet "$tmp/publish/Consumer.dll"
cd "$tmp/plain"
"$root/Tests/Froglet.PackageSmoke/restore-consumer.sh" PlainConsumer.csproj "$feed" "$version" "$tmp/restore"
python3 "$root/Tests/Froglet.PackageSmoke/check-assets.py" obj/project.assets.json "$feed" "$version" "$tmp/restore" plain
dotnet build PlainConsumer.csproj --no-restore -p:PackageSmokeVersion="$version"
dotnet run --project PlainConsumer.csproj --no-build --no-restore -p:PackageSmokeVersion="$version"
