#!/bin/sh
# Runs Pond: Open Graph to the Side end to end in a real VS Code: the extension under development, a stand-in for
# `pond view --serve` (test/fixtures/fake-pond/fake-pond.js, which speaks the protocol of Editors/PondEmbed/protocol-v1
# like Tadpole's embed page) and the scenario in pond-suite.js. report.json lands in the output folder (first argument,
# default ./out); after VS Code exits, the script checks that pond stopped when the extension did.
#
# Prerequisites: VS Code installed (VSCODE overrides the binary), Node.js on the PATH, the extension's node_modules
# (npm install in Editors/VSCode). macOS and Linux: the stand-in runs through its #! line.
set -eu

here=$(cd "$(dirname "$0")" && pwd)
extension=$(cd "$here/../.." && pwd)
out=$(mkdir -p "${1:-$here/out}" && cd "${1:-$here/out}" && pwd)
code=${VSCODE:-"/Applications/Visual Studio Code.app/Contents/MacOS/Code"}
fake="$extension/test/fixtures/fake-pond/fake-pond.js"
chmod +x "$fake"

# macOS caps a Unix socket path at 103 characters, and VS Code puts its IPC socket in the user data folder.
user_data=$(mktemp -d "${TMPDIR:-/tmp}/fpond.XXXXXX")
workspace=$(mktemp -d "${TMPDIR:-/tmp}/fpondws.XXXXXX")
trap 'rm -rf "$user_data" "$workspace"' EXIT
cp -R "$here/pond-demo/." "$workspace/"
record="$out/pond-record.txt"
rm -f "$record"
mkdir -p "$user_data/User"
cat > "$user_data/User/settings.json" <<JSON
{
  "workbench.startupEditor": "none",
  "workbench.tips.enabled": false,
  "chat.disableAIFeatures": true,
  "update.mode": "none",
  "extensions.autoCheckUpdates": false,
  "telemetry.telemetryLevel": "off",
  "git.enabled": false,
  "froglet.lsp.enabled": false,
  "froglet.pond.path": "$fake"
}
JSON

FROGLET_E2E_OUT="$out" FAKE_POND_RECORD="$record" FAKE_POND_OPEN="shop/price.flet:3" \
  "$code" \
  --user-data-dir "$user_data" \
  --extensions-dir "$user_data/extensions" \
  --disable-extensions \
  --disable-workspace-trust \
  --skip-welcome \
  --skip-release-notes \
  --extensionDevelopmentPath="$extension" \
  --extensionTestsPath="$here/pond-suite.js" \
  "$workspace"

# pond stops at EOF on its stdin: the extension host's end closes it.
for _ in 1 2 3 4 5 6 7 8 9 10; do
  grep -q '^STOPPED ' "$record" && break
  sleep 1
done
grep -q '^STOPPED ' "$record" || { echo "pond did not stop with VS Code" >&2; exit 1; }
echo "Report: $out/report.json (pond stopped with VS Code)"
