#!/bin/sh
# Build only local preview packages. Never publish or overwrite an existing package.
set -eu

usage() {
    echo "Usage: $0 --output EXISTING_DIRECTORY [--version MAJOR.MINOR.PATCH-preview.N] [--offline]" >&2
    exit 2
}

output=
version=0.2.0-preview.1
offline=false
while [ "$#" -gt 0 ]; do
    case "$1" in
        --output) [ "$#" -ge 2 ] || usage; output=$2; shift 2 ;;
        --version) [ "$#" -ge 2 ] || usage; version=$2; shift 2 ;;
        --offline) offline=true; shift ;;
        *) usage ;;
    esac
done
[ -n "$output" ] && [ -d "$output" ] || usage
# A deliberately narrow, canonical SemVer subset prevents path traversal and NuGet normalization surprises.
case "$version" in *[!0123456789.preview-]*|'') echo "Invalid preview version: $version" >&2; exit 2 ;; esac
printf '%s\n' "$version" | grep -Eq '^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)-preview\.(0|[1-9][0-9]*)$' || {
    echo "Invalid preview version: $version" >&2; exit 2;
}
root=$(CDPATH= cd -- "$(dirname -- "$0")/.." && pwd -P)
output=$(CDPATH= cd -- "$output" && pwd -P)
for id in Froglet.InterfaceModel Froglet Froglet.Sdk; do
    if [ -e "$output/$id.$version.nupkg" ] || [ -L "$output/$id.$version.nupkg" ]; then
        echo "Refusing to overwrite $output/$id.$version.nupkg" >&2
        exit 1
    fi
done
# Staging is inside the destination, allowing atomic, no-clobber hard links into it.
stage=$(mktemp -d "$output/.froglet-pack.XXXXXXXX")
trap 'rm -rf -- "$stage"' EXIT
trap 'exit 1' HUP INT TERM
if [ "$offline" = true ]; then
    # MSBuild parses these characters inside property values, even when shell-quoted.
    case "$stage" in *[\;,\%]*) echo "Offline staging path cannot contain ; , or %: $stage" >&2; exit 2 ;; esac
    mkdir "$stage/empty-source" "$stage/empty-fallback"
    cat > "$stage/NuGet.Config" <<'EOF'
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources><clear /></packageSources>
  <auditSources><clear /></auditSources>
  <fallbackPackageFolders><clear /></fallbackPackageFolders>
</configuration>
EOF
    echo "Offline: restore uses the existing NuGet cache only; vulnerability audit is disabled." >&2
fi
for project in Froglet.InterfaceModel/Froglet.InterfaceModel.csproj Froglet/Froglet.csproj Froglet.Generators/Froglet.Generators.csproj; do
    if [ "$offline" = true ]; then
        dotnet restore "$root/$project" --configfile "$stage/NuGet.Config" \
            -p:Version="$version" -p:NuGetAudit=false \
            -p:RestoreSources="$stage/empty-source" -p:RestoreAdditionalProjectSources= \
            -p:RestoreFallbackFolders="$stage/empty-fallback" -p:RestoreAdditionalProjectFallbackFolders= \
            -p:RestoreAdditionalProjectFallbackFoldersExcludes= -p:RestoreAuditSources= \
            -p:RestoreAdditionalProjectAuditSources= -p:RestorePackagesPath= -p:RestoreRepositoryPath=
        # Verify the effective graph, including inherited MSBuild properties, before continuing.
        python3 - "$root/$(dirname "$project")/obj/project.assets.json" "$stage/empty-source" \
            "$stage/empty-fallback" <<'PY'
import json
import os
import sys
with open(sys.argv[1], encoding="utf-8") as source:
    restore = json.load(source)["project"]["restore"]
if {os.path.realpath(s) for s in restore.get("sources", {})} != {os.path.realpath(sys.argv[2])}:
    raise SystemExit(f"Unexpected offline restore sources: {restore}")
if {os.path.realpath(s) for s in restore.get("fallbackFolders", [])} != {os.path.realpath(sys.argv[3])}:
    raise SystemExit(f"Unexpected offline fallback folders: {restore}")
if restore["restoreAuditProperties"]["enableAudit"] != "false":
    raise SystemExit(f"Unexpected offline audit configuration: {restore}")
PY
    else
        dotnet restore "$root/$project" -p:Version="$version" -p:NuGetAudit=true
    fi
    dotnet pack "$root/$project" --no-restore -c Release -o "$stage" -p:Version="$version"
done
# link(2) is atomic and refuses *any* existing destination, including directories and symlinks.
python3 - "$stage" "$output" "$version" <<'PY'
import os
import pathlib
import sys
stage, output, version = pathlib.Path(sys.argv[1]), pathlib.Path(sys.argv[2]), sys.argv[3]
for package in ("Froglet.InterfaceModel", "Froglet", "Froglet.Sdk"):
    name = f"{package}.{version}.nupkg"
    os.link(stage / name, output / name)
PY
printf 'Created local preview packages in %s\n' "$output"
