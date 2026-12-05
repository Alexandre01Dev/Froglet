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

const fs = require("fs");
const path = require("path");

/** Minimum server version this extension expects. */
const MINIMUM_SERVER_VERSION = "0.1.0";

/**
 * Builds the command for a path the user gave.
 *
 * `dotnet build` produces no native launcher here: what the user has after following the README is a `.dll`.
 * Accepting both spellings costs one branch and removes "it says the server is missing" when it is right there.
 * @param {string} target
 */
function commandFor(target) {
  return target.endsWith(".dll")
    ? { command: "dotnet", args: [target, "--stdio"] }
    : { command: target, args: ["--stdio"] };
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
 * Finds the server. The order matches the Neovim plugin's: an explicit setting, the environment variable, the PATH,
 * then — last — a build inside the repository, so it can never silently hide an installed server.
 *
 * @param {string} workspacePath
 * @param {string|{user?: string, workspace?: string}} configured `froglet.lsp.path`; a string is the user's value.
 * @param {Record<string, string|undefined>} environment
 * @param {string} loginPath The login shell's PATH, empty when unknown or not applicable.
 * @param {{trusted?: boolean}} policy `trusted` is `vscode.workspace.isTrusted`; absent means untrusted.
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

  // The PATH before the repository build, as the comment above says and as the Neovim plugin does. The absolute path
  // is returned: a bare name would be searched again at start, and on Windows that search includes the current folder.
  const onPath = findOnPath("froglet-lsp", environment);
  if (onPath) {
    return found({ command: onPath, args: ["--stdio"] }, "$PATH");
  }

  // Started from the Dock or the Finder, VS Code does not inherit the login shell's PATH: a server installed by
  // Homebrew is then invisible. The login shell's PATH is tried too, and the ABSOLUTE path returned, since the child
  // process inherits VS Code's truncated PATH and a bare name would still fail to start.
  const fromLoginShell = loginPath
    ? findOnPath("froglet-lsp", { PATH: loginPath })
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
  const suffixes = process.platform === "win32" ? [".exe", ".cmd", ""] : [""];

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
  commandFor,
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
