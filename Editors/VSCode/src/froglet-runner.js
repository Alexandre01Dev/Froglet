"use strict";

// Two runners: the engine's Core project (`dotnet run --project Core/Core.csproj`, in a FrogEngine-Csharp checkout,
// where Core window projects run) and, everywhere else, the Froglet CLI (`frog run`). Core keeps priority where it
// exists. Neither depends on `vscode`, so both are tested with `node --test`.

const fs = require("node:fs");
const path = require("node:path");
const { findOnPath, settingValues } = require("./froglet-lsp-resolve");
const language = require("./generated-language");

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

/**
 * The froglet checkout (the folder holding Froglet.sln) above the entry file, else above the workspace folder.
 * @param {string} entryFile
 * @param {string|undefined} workspaceRoot
 * @param {(candidate: string) => boolean} existsSync
 * @returns {string|undefined}
 */
function findFrogletRepository(entryFile, workspaceRoot, existsSync = fs.existsSync) {
  const roots = [path.dirname(path.resolve(entryFile))];
  if (workspaceRoot) roots.push(path.resolve(workspaceRoot));
  for (const root of roots) {
    let directory = root;
    while (true) {
      if (existsSync(path.join(directory, "Froglet.sln"))) return directory;
      const parent = path.dirname(directory);
      if (parent === directory) break;
      directory = parent;
    }
  }
  return undefined;
}

/**
 * The CLI of a froglet checkout: the newer of its Debug and Release builds of Tools/FrogCli, else the project itself
 * through `dotnet run`, which builds it first. The returned arguments come before `run`.
 * @param {string} repository
 * @param {{existsSync: (p: string) => boolean, statSync: (p: string) => {mtimeMs: number}}} fileSystem
 * @returns {{command: string, args: string[], origin: string}|undefined}
 */
function repositoryCli(repository, fileSystem = fs) {
  const builds = ["Debug", "Release"]
    .map((configuration) => path.join(repository, "Tools", "FrogCli", "bin", configuration, "net10.0", "frog.dll"))
    .filter((candidate) => fileSystem.existsSync(candidate));
  if (builds.length > 0) {
    const newest = builds.slice(1).reduce((best, candidate) =>
      fileSystem.statSync(candidate).mtimeMs > fileSystem.statSync(best).mtimeMs ? candidate : best, builds[0]);
    return { command: "dotnet", args: [newest], origin: "build of Tools/FrogCli in this folder" };
  }
  const project = path.join(repository, "Tools", "FrogCli", "FrogCli.csproj");
  if (fileSystem.existsSync(project)) {
    return { command: "dotnet", args: ["run", "--project", project, "--"], origin: "Tools/FrogCli project of this folder" };
  }
  return undefined;
}

/**
 * The command for a CLI path the user gave: a `.dll` runs through `dotnet`.
 * @param {string} target
 */
function cliCommandFor(target) {
  return target.endsWith(".dll") ? { command: "dotnet", args: [target] } : { command: target, args: [] };
}

/**
 * Finds the Froglet CLI that runs a file when no Core project is above it.
 *
 * The order: a workspace value of `froglet.cli.path`, the user's value, the CLI of the froglet checkout holding the
 * file, then `frog` on the PATH (the process's, then the login shell's). Unlike the language server and the debug
 * adapter, the checkout's own CLI comes before the PATH: Run runs the checkout's code, as the Core runner runs the
 * engine checkout's Core. The two candidates the opened folder chose — the workspace value and the checkout's CLI —
 * are skipped unless the workspace is trusted, and come back `folderChosen` so the caller asks the user first
 * (Docs/froglet/security.md), as froglet-lsp-resolve.js does.
 *
 * @param {string} entryFile
 * @param {string|undefined} workspaceRoot
 * @param {string|{user?: string, workspace?: string}} configured `froglet.cli.path`; a string is the user's value.
 * @param {Record<string, string|undefined>} environment
 * @param {string|(() => string)} loginPath The login shell's PATH, empty when unknown; a function is called only
 *   when the search gets that far.
 * @param {{trusted?: boolean}} policy `trusted` is `vscode.workspace.isTrusted`; absent means untrusted.
 * @param {{existsSync: Function, statSync: Function}} fileSystem
 * @returns {{command: string|null, args: string[], origin: string, folderChosen: boolean, ignored: string[]}}
 *   `command` is null when nothing was found.
 */
function resolveCli(entryFile, workspaceRoot, configured, environment, loginPath = "", policy = {}, fileSystem = fs) {
  const trusted = policy.trusted === true;
  const { user, workspace } = settingValues(configured);
  const ignored = [];
  const found = (command, origin, folderChosen = false) => ({ ...command, origin, folderChosen, ignored });

  if (workspace) {
    if (trusted) {
      return found(cliCommandFor(workspace), "workspace setting froglet.cli.path", true);
    }
    ignored.push(`the workspace setting froglet.cli.path (${workspace}): the folder is not trusted`);
  }
  if (user) {
    return found(cliCommandFor(user), "setting froglet.cli.path");
  }
  const repository = findFrogletRepository(entryFile, workspaceRoot, fileSystem.existsSync);
  const own = repository ? repositoryCli(repository, fileSystem) : undefined;
  if (own) {
    if (trusted) {
      return found({ command: own.command, args: own.args }, own.origin, true);
    }
    ignored.push(`the ${own.origin} (${[own.command, ...own.args].join(" ")}): the folder is not trusted`);
  }
  const onPath = findOnPath("frog", environment);
  if (onPath) {
    return found({ command: onPath, args: [] }, "PATH");
  }
  const login = typeof loginPath === "function" ? loginPath() : loginPath;
  const fromLoginShell = login ? findOnPath("frog", { PATH: login }) : null;
  if (fromLoginShell) {
    return found({ command: fromLoginShell, args: [] }, "login shell PATH");
  }
  return found({ command: null, args: [] }, "nothing found");
}

/**
 * Chooses the runner of a file: the engine's Core project wherever one is above the file or the workspace folder
 * (Core window projects run only there), else the Froglet CLI that resolveCli finds. The parameters after the first
 * two are resolveCli's.
 * @returns {{kind: "core", coreProject: string} |
 *   {kind: "cli", command: string|null, args: string[], origin: string, folderChosen: boolean, ignored: string[]}}
 */
function resolveRunner(entryFile, workspaceRoot, configured, environment, loginPath = "", policy = {}, fileSystem = fs) {
  const coreProject = resolveCoreProject(entryFile, workspaceRoot, fileSystem.existsSync);
  if (coreProject) {
    return { kind: "core", coreProject };
  }
  return { kind: "cli", ...resolveCli(entryFile, workspaceRoot, configured, environment, loginPath, policy, fileSystem) };
}

/**
 * What to tell the user when neither runner was found: how to get one.
 * @param {{ignored: string[]}} resolved
 */
function missingRunnerMessage(resolved) {
  const notUsed = resolved.ignored.length > 0 ? ` Not used: ${resolved.ignored.join("; ")}.` : "";
  return "Nothing can run this file: no Core/Core.csproj above it (the FrogEngine-Csharp engine) and no Froglet CLI. "
    + "In a froglet checkout, build the CLI with `dotnet build Tools/FrogCli -c Release`; elsewhere, put `frog` on "
    + `the PATH or set the user setting froglet.cli.path.${notUsed}`;
}

/**
 * The `frog run` command line for the options the Run action collected, and the folder it runs in.
 *
 * The Core runner's choices map onto `frog run`'s: the mode to `--vm` or `--il`, a function to `--entry`, an event
 * and its scalar arguments to `--invoke` and `--arg`, the VM's instruction limit to `--max-instructions`. A project
 * manifest runs its startup file, or the root file chosen instead, given explicitly so the manifest's own startup
 * target is not run as well. What `frog run` cannot do is refused with the reason: arguments to a function, an IL
 * instruction budget. The window size and title belong to Core windows and are not passed.
 *
 * @returns {{args: string[], cwd: string}}
 */
function buildFrogArguments(options) {
  if (!options.entryFile) {
    throw new Error("A Froglet entry file is required.");
  }
  if (!["vm", "il"].includes(options.mode)) {
    throw new Error(`Unsupported Froglet runner mode '${options.mode}'.`);
  }
  const entryFile = path.resolve(options.entryFile);
  const directory = path.dirname(entryFile);
  const manifestNames = [language.modules.projectManifest.fileName, language.modules.projectManifest.legacyFileName];
  const isManifest = manifestNames.includes(path.basename(entryFile).toLowerCase()) ||
    path.extname(entryFile).toLowerCase() === ".fletproj";
  const rootFile = options.rootFile?.trim();
  const functionName = options.functionName?.trim();
  const eventName = options.eventName?.trim();
  const startupArguments = options.arguments ?? [];
  if ([rootFile, functionName, eventName].filter(Boolean).length > 1) {
    throw new Error("Runner startup overrides --root, --function, and --event are mutually exclusive.");
  }
  if (rootFile && !isManifest) {
    throw new Error(`A root file override applies to a project manifest (${language.modules.projectManifest.fileName}).`);
  }
  let file = entryFile;
  if (isManifest) {
    const chosen = rootFile || options.startupFile?.trim();
    file = chosen ? path.resolve(directory, chosen) : undefined;
  }
  const result = ["run"];
  if (file) result.push(file);
  result.push(options.mode === "il" ? "--il" : "--vm");
  if (functionName) {
    if (startupArguments.length > 0) {
      throw new Error("frog run calls a function without arguments; arguments go to an event (--invoke), or need " +
        "the engine's Core runner.");
    }
    result.push("--entry", functionName);
  } else if (eventName) {
    result.push("--invoke", eventName);
    for (const argument of startupArguments) result.push("--arg", String(argument));
  } else if (startupArguments.length > 0) {
    throw new Error("Startup arguments require a --function or --event selection.");
  }
  if (options.budgetMode?.trim()) {
    throw new Error("frog run has no IL instruction budget: it is the engine's Core runner that has one.");
  }
  const maxInstructions = Number(options.maxInstructions ?? 0);
  if (maxInstructions > 0) {
    if (options.mode !== "vm") {
      throw new Error("frog run caps the VM only: choose VM for an instruction limit.");
    }
    result.push("--max-instructions", String(options.maxInstructions));
  }
  return { args: result, cwd: directory };
}

/**
 * The `frog` command line for the backends that only `frog` has: `native` (`frog run --native`, the C backend built
 * by clang, gcc or cc; `profile: "dev"` adds `--dev`, -O1, a faster build of slower code) and `web`
 * (`frog build --target web`, which writes JavaScript and runs nothing). A project manifest runs from its folder
 * without a file, so frog runs its startup entry; the web build needs the startup file itself.
 *
 * @param {{entryFile: string, backend: "native"|"web", profile?: "release"|"dev", startupFile?: string,
 *   programArguments?: string[]}} options
 * @returns {{args: string[], cwd: string}}
 */
function buildFrogBackendArguments(options) {
  if (!options.entryFile) {
    throw new Error("A Froglet entry file is required.");
  }
  if (!["native", "web"].includes(options.backend)) {
    throw new Error(`Unsupported Froglet backend '${options.backend}': native or web.`);
  }
  const profile = options.profile ?? "release";
  if (!["release", "dev"].includes(profile)) {
    throw new Error(`Unknown native profile '${profile}': release (-O2) or dev (-O1).`);
  }
  const entryFile = path.resolve(options.entryFile);
  const directory = path.dirname(entryFile);
  const manifestNames = [language.modules.projectManifest.fileName, language.modules.projectManifest.legacyFileName];
  const isManifest = manifestNames.includes(path.basename(entryFile).toLowerCase()) ||
    path.extname(entryFile).toLowerCase() === ".fletproj";
  if (options.backend === "web") {
    if (profile === "dev") throw new Error("The dev profile is the native backend's.");
    const startup = options.startupFile?.trim();
    if (isManifest && !startup) {
      throw new Error("The web build compiles one .flet file: this project has no startup file to build.");
    }
    const file = isManifest ? path.resolve(directory, startup) : entryFile;
    return { args: ["build", "--target", "web", file], cwd: directory };
  }
  const result = ["run"];
  if (!isManifest) result.push(entryFile);
  result.push("--native");
  if (profile === "dev") result.push("--dev");
  else if (options.selfHosted) result.push("--release");
  const programArguments = options.programArguments ?? [];
  if (programArguments.length > 0) result.push("--", ...programArguments.map(String));
  return { args: result, cwd: directory };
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

// Inspect only the CLI already selected by the workspace trust checks.
async function selfHostedCli(cli, cwd, run = require("node:util").promisify(require("node:child_process").execFile)) {
  const { stdout } = await run(cli.command, [...cli.args, "--version"], { cwd, timeout: 10000, maxBuffer: 65536, windowsHide: true });
  if (/^frog [^\s]+-selfhost\b/m.test(stdout)) return true;
  if (/^frog [^\s]+ .*Froglet/m.test(stdout)) return false;
  throw new Error("Cannot identify the selected Froglet CLI. Check its version before running.");
}

module.exports = {
  selfHostedCli,
  backendStatus,
  buildFrogArguments,
  buildFrogBackendArguments,
  buildRunnerArguments,
  cliCommandFor,
  findFrogletRepository,
  missingRunnerMessage,
  parseFunctionArguments,
  repositoryCli,
  resolveCli,
  resolveCoreProject,
  resolveRunner
};
