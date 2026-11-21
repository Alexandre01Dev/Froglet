"use strict";

// Locating the debug adapter, without depending on `vscode`, so the logic is testable with `node --test`.
//
// The adapter is `frog debug`: the Froglet CLI speaking the Debug Adapter Protocol on stdin/stdout (`froglet debug`
// and `FrogletCli debug`, the older names, still work). The search order matches the language server's
// (froglet-lsp-resolve.js): an explicit setting, then an environment variable, then the PATH, and a repository build
// last, so a development build never silently hides an installed one.

const fs = require("fs");
const path = require("path");
const { findOnPath } = require("./froglet-lsp-resolve");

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
    if (fs.existsSync(path.join(directory, "FrogEngine.sln"))) {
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
 * @param {string} configuredPath The `froglet.debug.adapterPath` setting, empty when unset.
 * @param {Record<string, string|undefined>} environment
 * @param {string} loginPath The login shell's PATH, empty when unknown.
 */
function resolveAdapter(workspacePath, configuredPath, environment, loginPath = "") {
  if (configuredPath) {
    return { ...adapterCommandFor(configuredPath), origin: "setting froglet.debug.adapterPath" };
  }
  if (environment.FROGLET_DAP) {
    return { ...adapterCommandFor(environment.FROGLET_DAP), origin: "$FROGLET_DAP" };
  }
  const onPath = ["frog", "froglet"]
    .map((name) => findOnPath(name, environment) ?? (loginPath ? findOnPath(name, { PATH: loginPath }) : null))
    .find((found) => found);
  if (onPath) {
    return { command: onPath, args: ["debug"], origin: "PATH" };
  }
  const built = findRepositoryCli(workspacePath);
  if (built) {
    return { command: "dotnet", args: [built, "debug"], origin: "repository build" };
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

module.exports = { adapterCommandFor, findRepositoryCli, resolveAdapter, hoverExpressionRange };
