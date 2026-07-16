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
  const rootFile = options.rootFile?.trim();
  const functionName = options.functionName?.trim();
  const eventName = options.eventName?.trim();
  const selectedOverrides = [rootFile, functionName, eventName].filter(Boolean);
  if (selectedOverrides.length > 1) {
    throw new Error("Runner startup overrides --root, --function, and --event are mutually exclusive.");
  }
  if (rootFile) {
    if ((options.arguments?.length ?? 0) > 0) {
      throw new Error("Startup arguments require a --function or --event selection.");
    }
    result.push("--root", rootFile);
  } else if (functionName) {
    result.push("--function", functionName);
    for (const argument of options.arguments ?? []) result.push("--arg", String(argument));
  } else if (eventName) {
    result.push("--event", eventName);
    for (const argument of options.arguments ?? []) result.push("--arg", String(argument));
  } else if ((options.arguments?.length ?? 0) > 0) {
    throw new Error("Startup arguments require a --function or --event selection.");
  }
  const budgetMode = options.budgetMode?.trim();
  if (budgetMode && !["safe", "exact"].includes(budgetMode)) {
    throw new Error("IL budget mode must be 'safe' or 'exact'.");
  }
  if (budgetMode && options.mode !== "il") {
    throw new Error("--budget-mode is available only in IL mode.");
  }
  if (budgetMode && Number(options.maxInstructions ?? 0) <= 0) {
    throw new Error("An IL safe/exact budget requires maximum instructions.");
  }
  appendOption(result, "--max-instructions", options.maxInstructions);
  if (budgetMode) result.push("--budget-mode", budgetMode);
  appendOption(result, "--width", options.width);
  appendOption(result, "--height", options.height);
  appendOption(result, "--title", options.title);
  return result;
}

function parseFunctionArguments(text) {
  if (!text.trim()) return [];
  let parsed;
  try {
    parsed = JSON.parse(text);
  } catch {
    throw new Error("Function arguments must be a JSON array of scalar values.");
  }
  if (!Array.isArray(parsed)) throw new Error("Function arguments must be a JSON array of scalar values.");
  if (parsed.some((value) => value !== null && !["string", "number", "boolean"].includes(typeof value))) {
    throw new Error(
      "CLI arguments support only String, Bool, numeric, or null scalar values; " +
      "not objects, Lists, Maps, or ref values."
    );
  }
  return parsed.map((value) => value === null ? "null" : String(value));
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

function backendStatus(mode, functionName = "", budgetMode = "off", maxInstructions = 0, eventName = "") {
  if (mode === "vm") {
    if (eventName.trim()) {
      return {
        label: "VM (event)",
        description: "VM event mode initializes the module, preserves its globals, then dispatches the named " +
          "event with scalar CLI arguments. Core window projects remain unsupported with explicit startup overrides."
      };
    }
    if (functionName.trim()) {
      return {
        label: "VM (function)",
        description: "VM function mode initializes the module, preserves its globals, then invokes the named " +
          "function with an independent exact instruction budget. CLI arguments are scalars only; Core window " +
          "projects are unsupported with --function."
      };
    }
    return {
      label: "VM",
      description: "VM bytecode execution selected; a configured maximum uses exact instruction accounting."
    };
  }
  if (eventName.trim()) {
    return {
      label: "IL (event)",
      description: "Typed .NET IL event dispatch selected. The runner reports the selected backend and preserves " +
        "globals across the shared module initializer and event handlers. " + ilBudgetDescription(budgetMode, maxInstructions)
    };
  }
  if (functionName.trim()) {
    return {
      label: "IL strict function",
      description: "Typed .NET IL selected. All Froglet bytecode opcodes are IL-capable; strict function mode " +
        "never falls back. Core window projects are unsupported with --function. " +
        ilBudgetDescription(budgetMode, maxInstructions)
    };
  }
  return {
    label: "IL preferred · backend reported by runner",
    description: "The runner uses one shared typed .NET IL module (initializer plus event handlers) for supported " +
      "non-Core and Core scripts, preserving globals, collections, and objects across callbacks. The console " +
      "reports the selected backend; unsupported mixed VM/IL cases remain explicit. " +
      ilBudgetDescription(budgetMode, maxInstructions)
  };
}

function ilBudgetDescription(budgetMode, maxInstructions) {
  if (budgetMode === "safe") {
    return "Safe IL budgeting checks function entries and taken backward edges with low overhead; its count is " +
      "approximate and exceeding the limit produces FLET5001.";
  }
  if (budgetMode === "exact") {
    return "Exact IL budgeting deterministically counts every reachable Froglet opcode in batches with higher " +
      "overhead; exceeding the limit produces FLET5001.";
  }
  if (Number(maxInstructions ?? 0) > 0) {
    return "The IL instruction limit enables safe budgeting by default with approximate low-overhead checks.";
  }
  return "No IL instruction budget is generated, which is the recommended performance default.";
}

function appendOption(argumentsList, option, value) {
  if (value === undefined || value === null || value === "" || value === 0) return;
  argumentsList.push(option, String(value));
}

module.exports = {
  backendStatus,
  buildRunnerArguments,
  parseFunctionArguments,
  resolveCoreProject
};
