#!/usr/bin/env bash
# Explicit SDK-only lane. Never used as the compiler of the native tests.
set -euo pipefail
out=${1:?expected new directory}
: "${RECOVERY_SDK:?Set the absolute path of dotnet}" "${RECOVERY_FEED:?Set the local package directory}"
mkdir "$out"
out=$(cd "$out" && pwd -P)
bash scripts/recover-managed.sh "$out/cli" cli
cd "$out/cli"
RECOVERY_SDK=$(python3 -c 'import os,sys; print(os.path.realpath(sys.argv[1]))' "$RECOVERY_SDK")
export DOTNET_CLI_HOME="$out/home" HOME="$out/home" USERPROFILE="$out/home" FROG_HOME="$out/home/.frog"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1
export DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE=true NUGET_PACKAGES="$out/packages" DOTNET_ROOT="$(dirname "$RECOVERY_SDK")"
mkdir -p "$HOME" "$out/feed"
for pkg in tomlyn/2.11.2 yamldotnet/18.1.2 kdlsharp/1.1.0 bouncycastle.cryptography/2.6.2 netstandard.library/2.0.3 microsoft.netcore.platforms/1.1.0 microsoft.net.illink.tasks; do
    if [ "$pkg" = microsoft.net.illink.tasks ]; then
        cp "$RECOVERY_FEED/$pkg"/*/*.nupkg "$out/feed/"
    else
        cp "$RECOVERY_FEED/$pkg"/*.nupkg "$out/feed/"
    fi
done
"$RECOVERY_SDK" --version
"$RECOVERY_SDK" build Tools/FrogCli/FrogCli.csproj --disable-build-servers -m:2 -p:UseSharedCompilation=false \
    -p:FrogletMoss=false -p:SkipNativeEngineBuild=true -p:NuGetAudit=false --source "$out/feed" -v:q
host="$PWD/Tools/FrogCli/bin/Debug/net10.0/frog"
"$host" --version
mkdir "$out/demo"
cd "$out/demo"
printf 'project demo.math {\n    version = "1.0.0"\n    froglet = "0.1"\n    license = "MIT"\n    description = "Offline check"\n    include std\n}\n' > project.pad
printf 'export fun answer(): Int { return 42; }\n' > math.flet
printf 'print(42);\n' > main.flet
"$host" run --vm main.flet | grep -Fx 42
"$host" publish --dry-run --plain --no-sign --registry "$out/folder" | tee "$out/preview.txt"
grep -q math.flet "$out/preview.txt"
test ! -e "$out/folder/packages/demo.math/index.json"
