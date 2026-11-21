#!/bin/sh
# Runs go-to-definition on natives end to end in a real VS Code: the extension under development, the language
# server from this repository, and the scenario in navigation-suite.js (Cmd/Ctrl-click on `print` and on a List
# member opens the declaration line of the .fleti contract, peek definition, references from the contract).
# Screenshots and report.json land in the output folder (first argument, default ./out).
#
# Prerequisites: VS Code installed (VSCODE overrides the binary), the extension's node_modules installed
# (npm install in Editors/VSCode), and the server built:
#   dotnet build Tools/FrogletLanguageServer/FrogletLanguageServer.csproj
set -eu

here=$(cd "$(dirname "$0")" && pwd)
extension=$(cd "$here/../.." && pwd)
repository=$(cd "$extension/../.." && pwd)
out=$(mkdir -p "${1:-$here/out}" && cd "${1:-$here/out}" && pwd)
code=${VSCODE:-"/Applications/Visual Studio Code.app/Contents/MacOS/Code"}
port=${FROGLET_E2E_CDP:-9334}

server=${FROGLET_LSP:-"$repository/Tools/FrogletLanguageServer/bin/Debug/net10.0/FrogletLanguageServer.dll"}
if [ ! -f "$server" ]; then
  echo "The language server is not built: $server (dotnet build Tools/FrogletLanguageServer/FrogletLanguageServer.csproj)" >&2
  exit 66
fi
if [ ! -d "$extension/node_modules/vscode-languageclient" ]; then
  echo "The extension has no node_modules: run npm install in $extension" >&2
  exit 66
fi

# macOS caps a Unix socket path at 103 characters, and VS Code puts its IPC socket in the user data folder.
user_data=$(mktemp -d "${TMPDIR:-/tmp}/fnav.XXXXXX")
# The demo is opened from a folder outside the repository, as a user's project would be: its natives then open
# the contracts bundled beside the server, not the repository's copies.
workspace=$(mktemp -d "${TMPDIR:-/tmp}/fnavws.XXXXXX")
trap 'rm -rf "$user_data" "$workspace"' EXIT
cp -R "$here/navigation-demo/." "$workspace/"
mkdir -p "$user_data/User"
cat > "$user_data/User/settings.json" <<'JSON'
{
  "workbench.startupEditor": "none",
  "workbench.tips.enabled": false,
  "workbench.secondarySideBar.defaultVisibility": "hidden",
  "chat.disableAIFeatures": true,
  "update.mode": "none",
  "extensions.autoCheckUpdates": false,
  "telemetry.telemetryLevel": "off",
  "git.enabled": false,
  "editor.minimap.enabled": false,
  "window.commandCenter": false,
  "editor.fontSize": 14,
  "froglet.lsp.enabled": true
}
JSON

FROGLET_LSP="$server" FROGLET_E2E_OUT="$out" FROGLET_E2E_CDP="$port" \
  "$code" \
  --user-data-dir "$user_data" \
  --extensions-dir "$user_data/extensions" \
  --disable-extensions \
  --disable-workspace-trust \
  --skip-welcome \
  --skip-release-notes \
  --remote-debugging-port="$port" \
  --extensionDevelopmentPath="$extension" \
  --extensionTestsPath="$here/navigation-suite.js" \
  "$workspace"

echo "Report: $out/report.json"
