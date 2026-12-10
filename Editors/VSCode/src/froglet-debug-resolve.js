"use strict";

// Locating the debug adapter, without depending on `vscode`, so the logic is testable with `node --test`.
//
// The adapter is `frog debug`: the Froglet CLI speaking the Debug Adapter Protocol on stdin/stdout (`froglet debug`
// and `FrogletCli debug`, the older names, still work). The search order matches the language server's
// (froglet-lsp-resolve.js): an explicit setting, then an environment variable, then the PATH, and a repository build
// last, so a development build never silently hides an installed one. As there, the two candidates the opened folder
// chose — a workspace value of `froglet.debug.adapterPath` and a CLI built inside the folder — are skipped unless the
// workspace is trusted, and come back `folderChosen` so the client asks the user first (Docs/froglet/security.md).

const fs = require("fs");
const path = require("path");
const { findOnPath, settingValues } = require("./froglet-lsp-resolve");

/**
 * Builds the adapter command from a path the user gave: a `.dll` runs through `dotnet`.
 * @param {string} target
 */
function adapterCommandFor(target) {
  return target.endsWith(".dll")
    ? { command: "dotnet", args: [target, "debug"] }
    : { command: target, args: ["debug"] };
}

/**
 * Finds a build of the Froglet CLI in the repository, walking up from a path.
 * @param {string} startPath
 * @returns {string|null}
 */
function findRepositoryCli(startPath) {
  let directory = startPath;
  while (directory && directory !== path.dirname(directory)) {
    if (fs.existsSync(path.join(directory, "Froglet.sln"))) {
      for (const configuration of ["Debug", "Release"]) {
        for (const [project, assembly] of [["FrogCli", "frog.dll"], ["FrogletCli", "FrogletCli.dll"]]) {
          const candidate = path.join(directory, "Tools", project, "bin", configuration, "net10.0", assembly);
          if (fs.existsSync(candidate)) {
            return candidate;
          }
        }
      }
      return null;
    }
    directory = path.dirname(directory);
  }
  return null;
}

/**
 * Resolves the adapter command.
 * @param {string} workspacePath
 * @param {string|{user?: string, workspace?: string}} configured The `froglet.debug.adapterPath` setting; a string is
 *   the user's value.
 * @param {Record<string, string|undefined>} environment
 * @param {string} loginPath The login shell's PATH, empty when unknown.
 * @param {{trusted?: boolean}} policy `trusted` is `vscode.workspace.isTrusted`; absent means untrusted.
 * @returns {{command: string, args: string[], origin: string, folderChosen: boolean, ignored: string[]}|null}
 */
function resolveAdapter(workspacePath, configured, environment, loginPath = "", policy = {}) {
  const trusted = policy.trusted === true;
  const { user, workspace } = settingValues(configured);
  const ignored = [];
  const found = (command, origin, folderChosen = false) => ({ ...command, origin, folderChosen, ignored });

  if (workspace) {
    if (trusted) {
      return found(adapterCommandFor(workspace), "workspace setting froglet.debug.adapterPath", true);
    }
    ignored.push(`the workspace setting froglet.debug.adapterPath (${workspace}): the folder is not trusted`);
  }
  if (user) {
    return found(adapterCommandFor(user), "setting froglet.debug.adapterPath");
  }
  if (environment.FROGLET_DAP) {
    return found(adapterCommandFor(environment.FROGLET_DAP), "$FROGLET_DAP");
  }
  const onPath = ["frog", "froglet"]
    .map((name) => findOnPath(name, environment) ?? (loginPath ? findOnPath(name, { PATH: loginPath }) : null))
    .find((candidate) => candidate);
  if (onPath) {
    return found({ command: onPath, args: ["debug"] }, "PATH");
  }
  const built = findRepositoryCli(workspacePath);
  if (built) {
    if (trusted) {
      return found({ command: "dotnet", args: [built, "debug"] }, "repository build", true);
    }
    ignored.push(`the Froglet CLI built inside this folder (${built}): the folder is not trusted`);
  }
  return null;
}

/**
 * The expression a debug hover evaluates: the dotted name ending at the hovered word (`player.position.x`), so
 * hovering a field shows the field rather than the bare word. Returns the start and end offsets in `line`.
 * @param {string} line
 * @param {number} offset A character offset inside the hovered word.
 * @returns {{start: number, end: number}|null}
 */
function hoverExpressionRange(line, offset) {
  const isWord = (character) => /[A-Za-z0-9_]/.test(character);
  if (offset < 0 || offset >= line.length || !isWord(line[offset])) {
    return null;
  }
  let end = offset;
  while (end < line.length && isWord(line[end])) {
    end++;
  }
  let start = offset;
  while (true) {
    while (start > 0 && isWord(line[start - 1])) {
      start--;
    }
    if (start > 1 && line[start - 1] === "." && isWord(line[start - 2])) {
      start--;
      continue;
    }
    break;
  }
  if (/^[0-9]/.test(line.slice(start, end))) {
    return null;
  }
  return { start, end };
}

/**
 * The launch configurations of a program, one per backend, as the Run and Debug view lists them: the VM with the
 * debugger, then the backends `frog debug` runs through `frog` without it (Froglet.DebugAdapter/BackendRun.cs).
 * @param {string} program
 */
function backendConfigurations(program) {
  return [
    { type: "froglet", request: "launch", name: "Debug Froglet file (VM)", program, stopOnEntry: false },
    { type: "froglet", request: "launch", name: "Run Froglet file (IL)", program, backend: "il" },
    { type: "froglet", request: "launch", name: "Run Froglet file (native)", program, backend: "native", profile: "release" },
    { type: "froglet", request: "launch", name: "Run Froglet file (native, dev build)", program, backend: "native", profile: "dev" },
    { type: "froglet", request: "launch", name: "Build Froglet file (web)", program, backend: "web" },
  ];
}

module.exports = { adapterCommandFor, backendConfigurations, findRepositoryCli, resolveAdapter, hoverExpressionRange };
