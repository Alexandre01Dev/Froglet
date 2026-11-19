#!/bin/sh
# Run from any directory. TMPDIR may select the parent of the disposable consumer.
set -eu
if [ "$#" -ne 2 ] || [ ! -d "$1" ]; then
    echo "Usage: $0 PACKAGE_FEED MAJOR.MINOR.PATCH-preview.N" >&2
    exit 2
fi
feed=$(CDPATH= cd -- "$1" && pwd -P)
version=$2
case "$version" in *[!0123456789.preview-]*|'') echo "Invalid preview version: $version" >&2; exit 2 ;; esac
printf '%s\n' "$version" | grep -Eq '^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)-preview\.(0|[1-9][0-9]*)$' || {
    echo "Invalid preview version: $version" >&2; exit 2;
}
root=$(CDPATH= cd -- "$(dirname -- "$0")/../.." && pwd -P)
python3 "$root/Tests/Froglet.PackageSmoke/inspect.py" "$feed" "$version" "$root"
tmp=$(mktemp -d "${TMPDIR:-/tmp}/froglet-package-smoke.XXXXXXXX")
trap 'rm -rf -- "$tmp"' EXIT
trap 'exit 1' HUP INT TERM
cp -R "$root/Tests/Froglet.PackageSmoke/Consumer" "$tmp/consumer"
cp -R "$root/Tests/Froglet.PackageSmoke/PlainConsumer" "$tmp/plain"
# Generate XML rather than interpolating a possibly XML-sensitive feed path.
python3 - "$feed" "$tmp/NuGet.Config" <<'PY'
import sys
import xml.etree.ElementTree as ET
config = ET.Element("configuration")
sources = ET.SubElement(config, "packageSources")
ET.SubElement(sources, "clear")
ET.SubElement(sources, "add", key="local", value=sys.argv[1])
ET.ElementTree(config).write(sys.argv[2], encoding="utf-8", xml_declaration=True)
PY
export NUGET_PACKAGES="$tmp/packages"
export NUGET_HTTP_CACHE_PATH="$tmp/http-cache"
cd "$tmp/consumer"
dotnet restore Consumer.csproj --configfile "$tmp/NuGet.Config" --no-cache -p:PackageSmokeVersion="$version"
# Confirm every resolved library is one of the packages in the isolated local cache, never a project.
python3 - "$version" <<'PY'
import json
import pathlib
import sys
assets = json.loads(pathlib.Path("obj/project.assets.json").read_text())
expected = {f"{name}/{sys.argv[1]}" for name in ("Froglet", "Froglet.InterfaceModel", "Froglet.Sdk")}
assert set(assets["libraries"]) == expected, assets["libraries"]
assert all(item["type"] == "package" for item in assets["libraries"].values())
PY
dotnet build Consumer.csproj --no-restore -p:PackageSmokeVersion="$version"
dotnet run --project Consumer.csproj --no-build --no-restore -p:PackageSmokeVersion="$version"
dotnet publish Consumer.csproj --no-restore -o "$tmp/publish" -p:PackageSmokeVersion="$version"
dotnet "$tmp/publish/Consumer.dll"
cd "$tmp/plain"
dotnet restore PlainConsumer.csproj --configfile "$tmp/NuGet.Config" --no-cache -p:PackageSmokeVersion="$version"
python3 - "$version" <<'PY'
import json
import pathlib
import sys
assets = json.loads(pathlib.Path("obj/project.assets.json").read_text())
expected = {f"{name}/{sys.argv[1]}" for name in ("Froglet", "Froglet.InterfaceModel")}
assert set(assets["libraries"]) == expected, assets["libraries"]
assert all(item["type"] == "package" for item in assets["libraries"].values())
PY
dotnet build PlainConsumer.csproj --no-restore -p:PackageSmokeVersion="$version"
dotnet run --project PlainConsumer.csproj --no-build --no-restore -p:PackageSmokeVersion="$version"
