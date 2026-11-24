#!/bin/sh
# Internal helper: restore a copied consumer with only the explicitly supplied feed and private cache.
set -eu
if [ "$#" -ne 4 ] || [ ! -f "$1" ] || [ ! -d "$2" ] || [ ! -d "$4" ]; then
    echo "Usage: $0 PROJECT FEED VERSION EXISTING_PRIVATE_SCRATCH" >&2; exit 2
fi
project=$1
version=$3
root=$(CDPATH= cd -- "$(dirname -- "$0")/../.." && pwd -P)
python3 "$root/Tests/Froglet.PackageSmoke/package_validation.py" version "$version"
feed=$(CDPATH= cd -- "$2" && pwd -P)
scratch=$(CDPATH= cd -- "$4" && pwd -P)
# MSBuild parses property value separators despite shell quoting.
case "$feed$scratch" in *[\;,\%]*) echo "Feed and scratch paths cannot contain ; , or %" >&2; exit 2 ;; esac
mkdir -p "$scratch/fallback" "$scratch/packages" "$scratch/http-cache"
python3 - "$feed" "$scratch/NuGet.Config" <<'PY'
import sys
import xml.etree.ElementTree as ET
config = ET.Element("configuration")
sources = ET.SubElement(config, "packageSources")
ET.SubElement(sources, "clear")
ET.SubElement(sources, "add", key="local", value=sys.argv[1])
for section in ("auditSources", "fallbackPackageFolders"):
    ET.SubElement(ET.SubElement(config, section), "clear")
ET.ElementTree(config).write(sys.argv[2], encoding="utf-8", xml_declaration=True)
PY
export NUGET_PACKAGES="$scratch/packages"
export NUGET_HTTP_CACHE_PATH="$scratch/http-cache"
dotnet restore "$project" --configfile "$scratch/NuGet.Config" --no-cache \
    -p:PackageSmokeVersion="$version" -p:NuGetAudit=true \
    -p:RestoreSources="$feed" -p:RestoreAdditionalProjectSources= \
    -p:RestoreFallbackFolders="$scratch/fallback" -p:RestoreAdditionalProjectFallbackFolders= \
    -p:RestoreAdditionalProjectFallbackFoldersExcludes= -p:RestoreAuditSources= \
    -p:RestoreAdditionalProjectAuditSources= -p:RestorePackagesPath="$scratch/packages" \
    -p:RestoreRepositoryPath=
