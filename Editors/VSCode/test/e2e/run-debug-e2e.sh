#!/bin/sh
# Runs the Froglet debugger end to end in a real VS Code: the extension under development, the debug adapter from
# this repository, and the scenario in debug-suite.js (breakpoint, step, variables, watch, hover, uncaught error).
# Screenshots and report.json land in the output folder (first argument, default ./out).
#
# Prerequisites: VS Code installed (VSCODE overrides the binary), and the CLI built:
#   dotnet build Tools/FrogletCli/FrogletCli.csproj
set -eu

here=$(cd "$(dirname "$0")" && pwd)
extension=$(cd "$here/../.." && pwd)
repository=$(cd "$extension/../.." && pwd)
out=$(mkdir -p "${1:-$here/out}" && cd "${1:-$here/out}" && pwd)
code=${VSCODE:-"/Applications/Visual Studio Code.app/Contents/MacOS/Code"}
port=${FROGLET_E2E_CDP:-9333}

adapter=${FROGLET_DAP:-"$repository/Tools/FrogletCli/bin/Debug/net10.0/FrogletCli.dll"}
if [ ! -f "$adapter" ]; then
  echo "The debug adapter is not built: $adapter (dotnet build Tools/FrogletCli/FrogletCli.csproj)" >&2
  exit 66
fi

# macOS caps a Unix socket path at 103 characters, and VS Code puts its IPC socket in the user data folder.
user_data=$(mktemp -d "${TMPDIR:-/tmp}/fdbg.XXXXXX")
trap 'rm -rf "$user_data"' EXIT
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
  "debug.toolBarLocation": "docked",
  "froglet.lsp.enabled": false
}
JSON

FROGLET_DAP="$adapter" FROGLET_E2E_OUT="$out" FROGLET_E2E_CDP="$port" \
  "$code" \
  --user-data-dir "$user_data" \
  --extensions-dir "$user_data/extensions" \
  --disable-extensions \
  --disable-workspace-trust \
  --skip-welcome \
  --skip-release-notes \
  --remote-debugging-port="$port" \
  --extensionDevelopmentPath="$extension" \
  --extensionTestsPath="$here/debug-suite.js" \
  "$here/debug-demo"

echo "Report: $out/report.json"
