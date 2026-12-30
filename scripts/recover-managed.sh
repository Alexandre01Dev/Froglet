#!/usr/bin/env bash
# Explicit recovery only. No checkout, compilation, package restore or network access.
set -euo pipefail
root=$(cd "$(dirname "$0")/.." && pwd)
dest=${1:?usage: recover-managed.sh NEW_DIRECTORY [cli|full]}
expected=$(cat "$root/Tools/FrogCliSelfHost/bootstrap/managed.rev")
if ! [[ "$expected" =~ ^[0-9a-f]{40}$ ]] || ! git -C "$root" cat-file -e "$expected^{commit}" 2>/dev/null; then
    echo "Missing C# bootstrap commit. Use a full clone of Froglet." >&2
    exit 1
fi
case "${2:-cli}" in
    cli)
        # Direct and transitive project references, embedded resources and linked LSP files.
        paths=(Directory.Build.props global.json nuget.config LICENSE LICENSE-MPL LICENSE-APACHE LICENSE-MIT
          FROGLET_SPEC.md ThirdParty/mimalloc Bundled Editors/Languages EngineContracts Froglet Froglet.InterfaceModel
          Froglet.Fory Froglet.Moss Froglet.Packages Froglet.Packages.Native Froglet.CodeRun Froglet.DebugAdapter
          Froglet.Js Froglet.Workbench Tools/FrogCli Tools/FrogletMcp Tools/TracyExport
          Tools/FrogletLanguageServer/{Language,Documents,Engine,Analysis/FrogletAnalyzer.cs,Workspace/WorkspaceIndex.cs,Workspace/SymbolNavigation.cs,ServerLog.cs,FrogletServerInfo.cs})
        ;;
    full) paths=(.) ;;
    *) echo 'Expected cli or full.' >&2; exit 64 ;;
esac
mkdir -- "$dest"
dest=$(cd "$dest" && pwd -P)
git -C "$root" archive "$expected" -- "${paths[@]}" | tar -xf - -C "$dest"
test -s "$dest/Tools/FrogCli/FrogCli.csproj"
printf 'Recovered %s from %s in %s\n' "${2:-cli}" "$expected" "$dest"
