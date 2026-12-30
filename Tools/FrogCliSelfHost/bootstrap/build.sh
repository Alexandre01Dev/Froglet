#!/usr/bin/env bash
# Explicit stage zero only. The regular compiler never starts dotnet.
set -euo pipefail
out=${1:?usage: build.sh NEW_DIRECTORY}
root=$(cd "$(dirname "$0")/../../.." && pwd)
mkdir -- "$out"
out=$(cd "$out" && pwd -P)
bash "$root/scripts/recover-managed.sh" "$out/source" cli
cd "$out/source"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
dotnet build Tools/FrogCli/FrogCli.csproj --disable-build-servers -m:2 -p:UseSharedCompilation=false \
    -p:FrogletMoss=false -p:SkipNativeEngineBuild=true -c Release
host="$PWD/Tools/FrogCli/bin/Release/net10.0/frog"
if [ -x "$host.exe" ]; then host="$host.exe"; fi
"$host" --version
printf 'CSFROG=%q\n' "$host"
