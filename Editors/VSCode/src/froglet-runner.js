"use strict";

const path = require("node:path");

function buildRunnerArguments(options) {
  if (!options.entryFile || !options.coreProject) {
    throw new Error("A Froglet entry file and Core project are required.");
  }
  if (!['vm', 'il'].includes(options.mode)) {
    throw new Error(`Unsupported Froglet runner mode '${options.mode}'.`);
  }
  const result = [
    "run",
    "--project",
    path.resolve(options.coreProject),
    "--",
    path.resolve(options.entryFile),
    "--mode",
    options.mode
  ];
  if (options.mode === "il") {
    const functionName = options.functionName?.trim();
    if (functionName) {
      result.push("--function", functionName);
      for (const argument of options.arguments ?? []) result.push("--arg", String(argument));
    } else if ((options.arguments?.length ?? 0) > 0) {
      throw new Error("IL arguments require a strict --function selection.");
    }
  }
  appendOption(result, "--max-instructions", options.maxInstructions);
  appendOption(result, "--width", options.width);
  appendOption(result, "--height", options.height);
  appendOption(result, "--title", options.title);
  return result;
}

function parseIlArguments(text) {
  if (!text.trim()) return [];
  let parsed;
  try {
    parsed = JSON.parse(text);
  } catch {
    throw new Error("IL arguments must be a JSON array of values.");
  }
  if (!Array.isArray(parsed)) throw new Error("IL arguments must be a JSON array of values.");
  if (parsed.some((value) => !["string", "number", "boolean"].includes(typeof value))) {
    throw new Error("IL arguments must contain only String, Bool, or numeric values.");
  }
  return parsed.map(String);
}

function resolveCoreProject(entryFile, workspaceRoot, existsSync) {
  const roots = [path.dirname(path.resolve(entryFile))];
  if (workspaceRoot) roots.push(path.resolve(workspaceRoot));
  const visited = new Set();
  for (const root of roots) {
    let directory = root;
    while (!visited.has(directory)) {
      visited.add(directory);
      const candidate = path.join(directory, "Core", "Core.csproj");
      if (existsSync(candidate)) return candidate;
      const parent = path.dirname(directory);
      if (parent === directory) break;
      directory = parent;
    }
  }
  return undefined;
}

function appendOption(argumentsList, option, value) {
  if (value === undefined || value === null || value === "" || value === 0) return;
  argumentsList.push(option, String(value));
}

module.exports = {
  buildRunnerArguments,
  parseIlArguments,
  resolveCoreProject
};
