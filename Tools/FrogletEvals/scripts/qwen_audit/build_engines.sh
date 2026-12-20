#!/usr/bin/env bash
# Builds the engines the qwen compiler audit compares, from this checkout, with a throw-away HOME:
#   csfrog   the C# reference frog (Tools/FrogCli, Debug)              -> Tools/FrogCli/bin/Debug/net10.0/frog
#   frog     the Froglet-written frog, self-compiled natively          -> $QA/sc/frog-next
#   fletvm   FletVm (Tools/FletVm of $QA/repo) built natively by the C# frog -> $QA/bin/fletvm
#
#   build_engines.sh csharp | selfhost | fletvm
# QA (default /tmp/qa) holds everything; BOOT names a native Froglet-written frog to self-compile with.
set -u
root=$(cd "$(dirname "$0")/../../../.." && pwd)
QA=${QA:-/tmp/qa}
mkdir -p "$QA/home" "$QA/bin"
export HOME=$QA/home DOTNET_CLI_HOME=$QA/home USERPROFILE=$QA/home
export NUGET_PACKAGES=${NUGET_PACKAGES:-/home/agent/.nuget/packages}
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
cc=$QA/bin/cc-gnu
[ -x "$cc" ] || { printf '#!/bin/sh\nexec clang -D_GNU_SOURCE "$@"\n' > "$cc"; chmod +x "$cc"; }
case ${1:-} in
csharp)
    cd "$root" && timeout 690 dotnet build Tools/FrogCli -c Debug -v q -nologo 2>&1 | tail -5
    ;;
selfhost)
    BOOT=${BOOT:?BOOT must name a native Froglet-written frog}
    cd "$root" && OUT=$QA/sc FROG=$BOOT FROG_JOBS=${FROG_JOBS:-6} timeout 690 bash Tools/FrogCliSelfHost/selfcompile.sh 2>&1 | tail -5
    ls -la "$QA/sc/frog-next"
    ;;
fletvm)
    # From the /tmp copy of the checkout (run_engines.sh), so that the shared library it links stays visible when /home is hidden.
    cd "$QA/repo/Tools/FletVm" && FROGLET_CC=$cc timeout 590 "$QA/repo/Tools/FrogCli/bin/Debug/net10.0/frog" build --native main.flet \
        -o "$QA/bin/fletvm" 2>&1 | tail -5
    ls -la "$QA/bin/fletvm"
    ;;
*) echo "usage: build_engines.sh csharp|selfhost|fletvm" >&2; exit 64 ;;
esac
