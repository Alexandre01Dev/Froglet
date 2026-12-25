"use strict";

// Finding the language server and comparing versions, without depending on `vscode`.
//
// Kept apart from the client for two reasons: it is testable outside VS Code (the only way to check this logic
// automatically), and it is the literal translation of `Editors/Neovim/lua/froglet/server.lua`. A difference between
// the two would be the same problem reported twice in two shapes.
//
// Opening a folder must never run a program that folder chose (Docs/froglet/security.md). Two candidates are chosen
// by the folder: a workspace value of `froglet.lsp.path` (from its `.vscode/settings.json`) and a server built inside
// it. Both are skipped unless the workspace is trusted, and both come back marked `folderChosen`, so the client asks
// the user once before starting them.
//
// Out of the box the extension carries its own server: `npm run package` publishes Tools/FrogletLanguageServer into
// `server/` (a portable, framework-dependent build that `dotnet` runs on every OS). It is the last candidate, after
// everything the user installed or the checkout built, so it never hides them. What a start needs (the file, `dotnet`,
// a .NET runtime the server accepts) is checked before starting, so that a missing piece is said in words with a way
// out, never as a raw `spawn froglet-lsp ENOENT`.

const fs = require("fs");
const path = require("path");

/** Minimum server version this extension expects. */
const MINIMUM_SERVER_VERSION = "0.1.0";

/**
 * The names a server's launcher goes by: `froglet-lsp` when installed, `FrogletLanguageServer` as `dotnet publish`
 * names its apphost. Both are looked for, in this order.
 */
const SERVER_NAMES = ["froglet-lsp", "FrogletLanguageServer"];

/** The server's assembly, which `dotnet` runs. */
const SERVER_DLL = "FrogletLanguageServer.dll";

/** Where `npm run package` puts the server inside the extension. */
const BUNDLED_FOLDER = "server";

/** Where to get the .NET runtime the server needs. */
const DOTNET_DOWNLOAD_URL = "https://dotnet.microsoft.com/download/dotnet/10.0";

function executableSuffixes() {
  return process.platform === "win32" ? [".exe", ".cmd", ""] : [""];
}

function isFile(file) {
  try {
    return fs.statSync(file).isFile();
  } catch {
    return false;
  }
}

function isDirectory(file) {
  try {
    return fs.statSync(file).isDirectory();
  } catch {
    return false;
  }
}

/**
 * The server inside a folder (a publish or build output): a launcher by either name, else the assembly.
 * @param {string} directory
 * @returns {string|null}
 */
function serverInDirectory(directory) {
  for (const name of SERVER_NAMES) {
    for (const suffix of executableSuffixes()) {
      // A Windows launcher has an extension; a bare file of that name there is not one.
      if (suffix === "" && process.platform === "win32") {
        continue;
      }
      const candidate = path.join(directory, name + suffix);
      if (isFile(candidate)) {
        return candidate;
      }
    }
  }
  const dll = path.join(directory, SERVER_DLL);
  return isFile(dll) ? dll : null;
}

/**
 * Whether a path names the native `frog` (`frog`, `frog.exe`), whose language server is its `lsp` command.
 * @param {string} target
 */
function isFrog(target) {
  const name = target.split(/[\\/]/u).pop().toLowerCase();
  return name === "frog" || name === "frog.exe";
}

/**
 * Builds the command for a path the user gave.
 *
 * `dotnet build` produces no native launcher here: what the user has after following the README is a `.dll`.
 * Accepting both spellings costs one branch and removes "it says the server is missing" when it is right there. A
 * folder holding the server is accepted too: it is what `dotnet publish -o` leaves. A native `frog` runs as
 * `frog lsp`: the server written in Froglet, which checks with the same compiler as `frog check`.
 * @param {string} target
 */
function commandFor(target) {
  if (isDirectory(target)) {
    target = serverInDirectory(target) ?? target;
  }
  if (target.toLowerCase().endsWith(".dll")) {
    return { command: "dotnet", args: [target, "--stdio"] };
  }
  if (!isFrog(target)) {
    return { command: target, args: ["--stdio"] };
  }
  // Windows starts only a file whose name ends in .exe: a path to `frog` there means the `frog.exe` beside it.
  if (process.platform === "win32" && !target.toLowerCase().endsWith(".exe") && isFile(target + ".exe")) {
    target += ".exe";
  }
  return { command: target, args: ["lsp", "--stdio"] };
}

/**
 * Looks for a build of the server inside the repository, walking up from a path.
 * @param {string} startPath
 * @returns {string|null}
 */
function findRepositoryBuild(startPath) {
  let directory = startPath;

  while (directory && directory !== path.dirname(directory)) {
    if (fs.existsSync(path.join(directory, "Froglet.sln"))) {
      for (const configuration of ["Debug", "Release"]) {
        const candidate = path.join(
          directory, "Tools", "FrogletLanguageServer", "bin",
          configuration, "net10.0", "FrogletLanguageServer.dll");

        if (fs.existsSync(candidate)) {
          return candidate;
        }
      }
      return null;
    }
    directory = path.dirname(directory);
  }

  return null;
}

/**
 * The froglet checkout (the folder holding Froglet.sln) at or above a path, walking up as findRepositoryBuild does.
 * @param {string} startPath
 * @returns {string|null}
 */
function findRepositoryRoot(startPath) {
  let directory = startPath;
  while (directory && directory !== path.dirname(directory)) {
    if (fs.existsSync(path.join(directory, "Froglet.sln"))) {
      return directory;
    }
    directory = path.dirname(directory);
  }
  return null;
}

/**
 * What follows "Could not start froglet-lsp": how to get a server from where the user is. When nothing was found
 * (the bare command was the last resort) in a froglet checkout with no build of the server, the exact build command;
 * otherwise the settings, and the candidates the folder's trust ruled out.
 * @param {string} workspacePath
 * @param {{command: string, origin: string, ignored: string[]}} resolved
 */
function startFailureAdvice(workspacePath, resolved) {
  const notUsed = resolved.ignored.length > 0 ? ` Not used: ${resolved.ignored.join("; ")}.` : "";
  const settings = "the user setting froglet.lsp.path or the FROGLET_LSP variable";
  if (resolved.command !== "froglet-lsp") {
    return `Check ${settings}.${notUsed}`;
  }
  const repository = findRepositoryRoot(workspacePath);
  if (repository && !findRepositoryBuild(workspacePath)) {
    return "No language server is built in this checkout: run `dotnet build Tools/FrogletLanguageServer -c Release` "
      + `in ${repository}, then reload the window. Or install froglet-lsp on the PATH, or set ${settings}.${notUsed}`;
  }
  return `Install froglet-lsp on the PATH, or set ${settings}.${notUsed}`;
}

/**
 * The two values of a path setting: the user's (their settings, outside any folder) and the workspace's (the
 * folder's `.vscode/settings.json` or the workspace file). A plain string is the user's value.
 * @param {string|{user?: string, workspace?: string}|undefined} configured
 * @returns {{user: string, workspace: string}}
 */
function settingValues(configured) {
  if (typeof configured === "string" || configured === undefined || configured === null) {
    return { user: configured || "", workspace: "" };
  }
  return { user: configured.user || "", workspace: configured.workspace || "" };
}

/**
 * Finds the server. The order matches the Neovim plugin's: an explicit setting, the environment variable, the PATH
 * (`froglet-lsp`, then `FrogletLanguageServer`), then a build inside the repository, so it can never silently hide an
 * installed server; then, last, the server bundled with the extension.
 *
 * @param {string} workspacePath
 * @param {string|{user?: string, workspace?: string}} configured `froglet.lsp.path`; a string is the user's value.
 * @param {Record<string, string|undefined>} environment
 * @param {string} loginPath The login shell's PATH, empty when unknown or not applicable.
 * @param {{trusted?: boolean, extensionPath?: string}} policy `trusted` is `vscode.workspace.isTrusted`; absent means
 *   untrusted. `extensionPath` is the extension's folder, where a packaged extension carries its server.
 * @returns {{command: string, args: string[], origin: string, folderChosen: boolean, ignored: string[]}}
 */
function resolveServer(workspacePath, configured, environment, loginPath = "", policy = {}) {
  const trusted = policy.trusted === true;
  const { user, workspace } = settingValues(configured);
  const ignored = [];
  const found = (command, origin, folderChosen = false) => ({ ...command, origin, folderChosen, ignored });

  if (workspace) {
    if (trusted) {
      return found(commandFor(workspace), "workspace setting froglet.lsp.path", true);
    }
    ignored.push(`the workspace setting froglet.lsp.path (${workspace}): the folder is not trusted`);
  }

  if (user) {
    return found(commandFor(user), "setting froglet.lsp.path");
  }

  if (environment.FROGLET_LSP) {
    return found(commandFor(environment.FROGLET_LSP), "$FROGLET_LSP");
  }

  if (policy.extensionPath) {
    const native = path.join(policy.extensionPath, BUNDLED_FOLDER, process.platform === "win32" ? "frog.exe" : "frog");
    if (isFile(native)) {
      return found(commandFor(native), "native frog bundled with the extension");
    }
  }

  // The PATH before the repository build, as the comment above says and as the Neovim plugin does. The absolute path
  // is returned: a bare name would be searched again at start, and on Windows that search includes the current folder.
  const onPath = findServerOnPath(environment);
  if (onPath) {
    return found({ command: onPath, args: ["--stdio"] }, "$PATH");
  }

  // Started from the Dock or the Finder, VS Code does not inherit the login shell's PATH: a server installed by
  // Homebrew is then invisible. The login shell's PATH is tried too, and the ABSOLUTE path returned, since the child
  // process inherits VS Code's truncated PATH and a bare name would still fail to start.
  const fromLoginShell = loginPath
    ? findServerOnPath({ PATH: loginPath })
    : null;
  if (fromLoginShell) {
    return found({ command: fromLoginShell, args: ["--stdio"] }, "login shell PATH");
  }

  const built = findRepositoryBuild(workspacePath);
  if (built) {
    if (trusted) {
      return found({ command: "dotnet", args: [built, "--stdio"] }, "repository build", true);
    }
    ignored.push(`the language server built inside this folder (${built}): the folder is not trusted`);
  }

  // The server the extension carries: chosen by whoever installed the extension, never by the folder.
  const bundled = policy.extensionPath ? findBundledServer(policy.extensionPath) : null;
  if (bundled) {
    return found({ command: "dotnet", args: [bundled, "--stdio"] }, "copy bundled with the extension");
  }

  // Nothing found. The bare command is returned rather than null: starting then fails with a message that NAMES what
  // was tried, which beats silence.
  return found({ command: "froglet-lsp", args: ["--stdio"] }, "$PATH");
}

/**
 * The key under which the user's answer about starting a folder-chosen program is remembered: per folder and per
 * program, so a different path (or a different folder) asks again.
 * @param {string} workspacePath
 * @param {{command: string, args: string[]}} resolved
 */
function consentKey(workspacePath, resolved) {
  return `froglet.consent:${path.resolve(workspacePath || ".")}:${[resolved.command, ...resolved.args].join(" ")}`;
}

/**
 * Looks for an executable on the PATH.
 * @param {string} name
 * @param {Record<string, string|undefined>} environment
 * @returns {string|null}
 */
function findOnPath(name, environment) {
  const separator = process.platform === "win32" ? ";" : ":";
  const suffixes = executableSuffixes();

  for (const directory of (environment.PATH || "").split(separator)) {
    // An empty entry or "." means the current directory: never a place to find a program, since it may be the opened
    // folder.
    if (!directory || directory === "." || !path.isAbsolute(directory)) {
      continue;
    }

    for (const suffix of suffixes) {
      try {
        if (fs.existsSync(path.join(directory, name + suffix))) {
          return path.join(directory, name + suffix);
        }
      } catch {
        // An unreadable PATH folder is a folder, not the search.
      }
    }
  }

  return null;
}

/**
 * A server on the PATH, under either of its names.
 * @param {Record<string, string|undefined>} environment
 * @returns {string|null}
 */
function findServerOnPath(environment) {
  for (const name of SERVER_NAMES) {
    const found = findOnPath(name, environment);
    if (found) {
      return found;
    }
  }
  return null;
}

/**
 * The server a packaged extension carries, if this one does (an extension run from its sources does not).
 * @param {string} extensionPath
 * @returns {string|null}
 */
function findBundledServer(extensionPath) {
  const dll = path.join(extensionPath, BUNDLED_FOLDER, SERVER_DLL);
  return isFile(dll) ? dll : null;
}

/**
 * The `dotnet` host, by its absolute path: the PATH, the login shell's PATH, DOTNET_ROOT, then the folders the
 * installers use. VS Code started from the Dock, or a per-user install the PATH does not name, still finds it.
 * @param {Record<string, string|undefined>} environment
 * @param {string} loginPath
 * @returns {string|null}
 */
function findDotnet(environment, loginPath = "") {
  const onPath = findOnPath("dotnet", environment)
    ?? (loginPath ? findOnPath("dotnet", { PATH: loginPath }) : null);
  if (onPath) {
    return onPath;
  }
  const binary = process.platform === "win32" ? "dotnet.exe" : "dotnet";
  const home = environment.HOME || environment.USERPROFILE || "";
  const folders = process.platform === "win32"
    ? [environment.DOTNET_ROOT,
      environment.ProgramFiles && path.join(environment.ProgramFiles, "dotnet"),
      environment.LOCALAPPDATA && path.join(environment.LOCALAPPDATA, "Microsoft", "dotnet")]
    : [environment.DOTNET_ROOT, "/usr/local/share/dotnet", "/usr/share/dotnet", "/usr/lib/dotnet"];
  folders.push(home && path.join(home, ".dotnet"));
  for (const folder of folders) {
    if (folder && path.isAbsolute(folder) && isFile(path.join(folder, binary))) {
      return path.join(folder, binary);
    }
  }
  return null;
}

/**
 * The shared runtime a framework-dependent server needs, from the runtimeconfig.json beside it; null when there is
 * none (a self-contained server, a script, a program that is not .NET).
 * @param {string} file the server's .dll or launcher
 * @returns {{name: string, version: string}|null}
 */
function runtimeRequirement(file) {
  const base = file.replace(/\.(dll|exe)$/iu, "");
  let config;
  try {
    config = JSON.parse(fs.readFileSync(`${base}.runtimeconfig.json`, "utf8"));
  } catch {
    return null;
  }
  const options = config?.runtimeOptions ?? {};
  const frameworks = [options.framework, ...(options.frameworks ?? [])].filter(Boolean);
  const core = frameworks.find((framework) => framework.name === "Microsoft.NETCore.App");
  return core?.version ? { name: core.name, version: String(core.version) } : null;
}

/**
 * The versions of a shared runtime in the output of `dotnet --list-runtimes`.
 * @param {string} output
 * @param {string} name
 * @returns {string[]}
 */
function parseRuntimes(output, name = "Microsoft.NETCore.App") {
  const versions = [];
  for (const line of String(output).split(/\r?\n/u)) {
    const match = line.trim().match(/^(\S+)\s+(\d+\.\d+\.\d+\S*)/u);
    if (match && match[1] === name) {
      versions.push(match[2]);
    }
  }
  return versions;
}

/**
 * Whether one of the installed versions runs a program built for `wanted`: the same major version, at least as new.
 * That is the host's default roll-forward (Minor): a later minor or patch, never another major. A preview counts as
 * its numbered version.
 * @param {string[]} installed
 * @param {string} wanted
 */
function runtimeSatisfies(installed, wanted) {
  const major = (version) => String(version).split(".")[0];
  return installed.some((version) =>
    major(version) === major(wanted) && atLeast(version.split("-", 1)[0], wanted));
}

/**
 * Why the resolved server cannot start, said before trying it; null when nothing is known to be missing.
 *
 * `facts` is what the client found out beyond this module: `dotnet`, the host's absolute path (null: none found);
 * `runtimes`, the Microsoft.NETCore.App versions it lists (null or absent: not asked); `trusted`, the folder's trust.
 * The answer names the ways out, which the client shows as buttons: `choosePath`, `openSettings`, `build` (a trusted
 * checkout with nothing built) and `installDotnet`.
 *
 * @param {string} workspacePath
 * @param {{command: string, args: string[], origin: string, ignored: string[]}} resolved
 * @param {{dotnet?: string|null, runtimes?: string[]|null, trusted?: boolean}} facts
 * @returns {{message: string, actions: string[]}|null}
 */
function launchProblem(workspacePath, resolved, facts = {}) {
  const notUsed = resolved.ignored.length > 0 ? ` Not used: ${resolved.ignored.join("; ")}.` : "";

  // Nothing was found: the bare name is what is left, and it is on no PATH (or it would have been found by its
  // absolute path). A bare name the user set is theirs to resolve, and is tried.
  if (resolved.command === "froglet-lsp" && resolved.origin === "$PATH") {
    const repository = findRepositoryRoot(workspacePath);
    const canBuild = facts.trusted === true && repository !== null && !findRepositoryBuild(workspacePath);
    return {
      message: `No Froglet language server was found. ${startFailureAdvice(workspacePath, resolved)}`,
      actions: canBuild ? ["build", "choosePath"] : ["choosePath", "openSettings"],
    };
  }

  const viaDotnet = resolved.command === "dotnet";
  const program = viaDotnet ? resolved.args[0] : resolved.command;
  if (program && path.isAbsolute(program) && !isFile(program)) {
    const what = isDirectory(program)
      ? `the folder ${program}, which holds no ${SERVER_NAMES.join(", ")} or ${SERVER_DLL}`
      : `${program}, which does not exist`;
    return {
      message: `The Froglet language server from the ${resolved.origin} is ${what}.${notUsed}`,
      actions: ["choosePath", "openSettings"],
    };
  }

  const requirement = program && path.isAbsolute(program) ? runtimeRequirement(program) : null;
  if (!viaDotnet && !requirement) {
    return null;
  }
  const wanted = requirement ? requirement.version : "10.0.0";
  const major = wanted.split(".")[0];
  const needs = `The Froglet language server (from the ${resolved.origin}) runs on .NET ${major}`;
  if (facts.dotnet === null) {
    return {
      message: `${needs}, and no \`dotnet\` was found (the PATH, DOTNET_ROOT, the default install folders). `
        + `Install the .NET ${major} runtime, then reload the window.${notUsed}`,
      actions: ["installDotnet", "choosePath"],
    };
  }
  if (Array.isArray(facts.runtimes) && !runtimeSatisfies(facts.runtimes, wanted)) {
    const installed = facts.runtimes.length > 0 ? facts.runtimes.join(", ") : "none";
    return {
      message: `${needs} (Microsoft.NETCore.App ${wanted} or a later ${major}.x); ${facts.dotnet || "dotnet"} has `
        + `${installed}. Install the .NET ${major} runtime, then reload the window.${notUsed}`,
      actions: ["installDotnet", "choosePath"],
    };
  }
  return null;
}

/** Compares two dotted versions. True when `actual` is at least `wanted`. */
function atLeast(actual, wanted) {
  if (!actual) {
    return false;
  }

  const left = String(actual).match(/\d+/g)?.map(Number) ?? [];
  const right = String(wanted).match(/\d+/g)?.map(Number) ?? [];

  for (let index = 0; index < Math.max(left.length, right.length); index++) {
    const a = left[index] ?? 0;
    const b = right[index] ?? 0;
    if (a !== b) {
      return a > b;
    }
  }

  return true;
}

module.exports = {
  BUNDLED_FOLDER,
  DOTNET_DOWNLOAD_URL,
  SERVER_DLL,
  SERVER_NAMES,
  commandFor,
  isFrog,
  findBundledServer,
  findDotnet,
  findServerOnPath,
  launchProblem,
  parseRuntimes,
  runtimeRequirement,
  runtimeSatisfies,
  serverInDirectory,
  consentKey,
  findRepositoryBuild,
  findRepositoryRoot,
  findOnPath,
  startFailureAdvice,
  resolveServer,
  settingValues,
  atLeast,
  MINIMUM_SERVER_VERSION,
};
