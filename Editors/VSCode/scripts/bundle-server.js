"use strict";

// Publishes the language server into `server/`, where the packaged extension finds it (src/froglet-lsp-resolve.js,
// findBundledServer). Run by `npm run package` (vsce runs `vscode:prepublish` first), or alone as
// `npm run bundle-server`.
//
// The build is portable and framework-dependent: no apphost, no runtime identifier, so the one .vsix serves every OS
// and the extension runs it as `dotnet server/FrogletLanguageServer.dll`. What it needs on the user's machine is the
// .NET 10 runtime, which the extension checks before starting it. Symbols and XML documentation are left out.
//
// Extra arguments go to `dotnet publish` as they are, for example `npm run bundle-server -- -p:FrogletLspMoss=false`.

const childProcess = require("child_process");
const fs = require("fs");
const path = require("path");

const extensionRoot = path.resolve(__dirname, "..");
const repositoryRoot = path.resolve(extensionRoot, "..", "..");
const project = path.join(repositoryRoot, "Tools", "FrogletLanguageServer", "FrogletLanguageServer.csproj");
const output = path.join(extensionRoot, "server");

// Target-specific VSIX: FROG_NATIVE_SERVER points to a self-hosted frog built for the target.
if (process.env.FROG_NATIVE_SERVER) {
  const source = path.resolve(process.env.FROG_NATIVE_SERVER);
  const name = source.endsWith(".exe") ? "frog.exe" : "frog";
  fs.mkdirSync(output, { recursive: true });
  if (fs.readdirSync(output).some(entry => entry !== name)) {
    throw new Error("Use a clean server directory for native packaging.");
  }
  const target = path.join(output, name);
  fs.copyFileSync(source, target);
  fs.chmodSync(target, 0o755);
  // The LSP verifies the text against the embedded version before returning a location.
  fs.cpSync(path.join(repositoryRoot, "Tools/FletSelfHost/Bundled/froglet.grammar"),
    path.join(output, "froglet.grammar"), { recursive: true,
      filter: file => fs.lstatSync(file).isDirectory() || (file.endsWith(".fgram") && fs.lstatSync(file).isFile()) });
  console.log(`Bundled native server: ${name} lsp --stdio`);
  process.exit(0);
}

if (!fs.existsSync(project)) {
  console.error(`bundle-server: ${project} not found; run this script from a froglet checkout.`);
  process.exit(1);
}

// Only this script writes server/: it is emptied so that nothing from an older publish ships.
fs.rmSync(output, { recursive: true, force: true });

const args = [
  "publish", project,
  "-c", "Release",
  "-o", output,
  "-p:UseAppHost=false",
  "-p:DebugType=none",
  "-p:SatelliteResourceLanguages=en",
  ...process.argv.slice(2),
];
console.log(`bundle-server: dotnet ${args.join(" ")}`);
const result = childProcess.spawnSync("dotnet", args, { stdio: "inherit", shell: false });
if (result.error || result.status !== 0) {
  console.error(`bundle-server: dotnet publish failed${result.error ? `: ${result.error.message}` : ""}.`);
  process.exit(result.status || 1);
}

// The referenced projects' XML documentation is copied beside their assemblies; the server never reads it.
for (const entry of fs.readdirSync(output)) {
  if (entry.endsWith(".xml") || entry.endsWith(".pdb")) {
    fs.rmSync(path.join(output, entry));
  }
}

for (const needed of ["FrogletLanguageServer.dll", "FrogletLanguageServer.runtimeconfig.json", "interfaces"]) {
  if (!fs.existsSync(path.join(output, needed))) {
    console.error(`bundle-server: ${needed} is missing from ${output}.`);
    process.exit(1);
  }
}

const moss = fs.existsSync(path.join(output, "LilyFrame.Style.dll"));
console.log(`bundle-server: the server is in ${output} (MOSS ${moss ? "included" : "not included: no LilyFrame checkout"}).`);
