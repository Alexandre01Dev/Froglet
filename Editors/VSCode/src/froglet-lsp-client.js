"use strict";

// The LSP client for froglet-lsp.
//
// Finding the server follows the Neovim plugin exactly (`Editors/Neovim/lua/froglet/server.lua`). A difference between
// the editors would be the same problem reported three times in three shapes. What the folder may choose is decided
// by workspace trust and by the user (src/froglet-trust.js, Docs/froglet/security.md).

const childProcess = require("child_process");
const os = require("os");
const path = require("path");
const vscode = require("vscode");

const resolve = require("./froglet-lsp-resolve");
const contracts = require("./froglet-contracts");
const languages = require("./froglet-languages");
const trust = require("./froglet-trust");

/** Only basename rules survive a restart. Older caches included selectors with no project identity. */
const EXTRA_LANGUAGES_KEY = "froglet.lsp.basenameLanguages";

let client = null;
let guardActiveContract;
let workbenchListeners = [];
const assignedWorkbench = new WeakSet();
let lifecycle = Promise.resolve();

// Activation, explicit restarts and shutdown can overlap while we are still locating dotnet.
// Keep a single owner of the providers, including during the initialization handshake.
function transition(action) {
  const operation = lifecycle.then(action);
  lifecycle = operation.catch(() => {});
  return operation;
}

function start(context, output) {
  return transition(() => client ?? startClient(context, output));
}

function stop() {
  return transition(() => stopClient());
}
let loginShellPath = null;

/**
 * The user's login shell PATH. On macOS above all, an application started from the Dock gets a minimal PATH: a
 * server installed by Homebrew is invisible there. The shell is asked once, from the home folder (never from the
 * opened folder), and a failure never stops the start.
 * @returns {string}
 */
function readLoginShellPath() {
  if (loginShellPath !== null) {
    return loginShellPath;
  }

  loginShellPath = "";
  if (process.platform === "win32") {
    return loginShellPath;
  }

  const shell = process.env.SHELL;
  if (!shell) {
    return loginShellPath;
  }

  try {
    loginShellPath = childProcess
      .execFileSync(shell, ["-lc", "printf %s \"$PATH\""], {
        encoding: "utf8",
        timeout: 2000,
        cwd: os.homedir(),
        stdio: ["ignore", "pipe", "ignore"],
      })
      .trim();
  } catch {
    loginShellPath = "";
  }

  return loginShellPath;
}

/**
 * Starts the client. Returns null when the user turned the server off.
 * @param {vscode.ExtensionContext} context
 * @param {vscode.OutputChannel} output
 */
async function startClient(context, output, discovered) {
  const settings = vscode.workspace.getConfiguration("froglet");
  if (!settings.get("lsp.enabled", true)) {
    output.appendLine("froglet-lsp: turned off by the setting froglet.lsp.enabled.");
    return null;
  }

  const { LanguageClient, TransportKind } = require("vscode-languageclient/node");

  const workspacePath = vscode.workspace.workspaceFolders?.[0]?.uri.fsPath
    ?? path.dirname(vscode.window.activeTextEditor?.document.uri.fsPath ?? process.cwd());

  const configured = trust.pathSetting("lsp.path");
  const find = (trusted) => resolve.resolveServer(
    workspacePath, configured, process.env, readLoginShellPath(),
    { trusted, extensionPath: context.extensionPath });
  let resolved = find(vscode.workspace.isTrusted);
  if (resolved.folderChosen &&
      !(await trust.consentToFolderChoice(context, workspacePath, resolved, "the Froglet language server"))) {
    resolved = find(false);
  }
  for (const reason of resolved.ignored) {
    output.appendLine(`froglet-lsp: not using ${reason}.`);
  }

  // What the start needs is checked first: a missing server, `dotnet` or .NET runtime is said in words, with buttons,
  // rather than as the language client's raw `spawn froglet-lsp ENOENT`.
  const facts = await launchFacts(resolved);
  const problem = resolve.launchProblem(workspacePath, resolved, { ...facts, trusted: vscode.workspace.isTrusted });
  if (problem) {
    output.appendLine(`froglet-lsp: ${problem.message}`);
    offerWaysOut(context, output, workspacePath, problem);
    return null;
  }
  // `dotnet` by its absolute path: VS Code's own PATH may lack it (started from the Dock, a per-user install).
  if (resolved.command === "dotnet" && facts.dotnet) {
    resolved = { ...resolved, command: facts.dotnet };
  }
  const trace = settings.get("lsp.logLevel", "information");

  // Started from the home folder: never inside the opened folder, whose files are data (on Windows a process's
  // current folder is searched for native libraries).
  const options = { cwd: os.homedir() };
  const serverOptions = {
    run: {
      command: resolved.command,
      args: [...resolved.args, "--log-level", trace],
      transport: TransportKind.stdio,
      options,
    },
    debug: {
      command: resolved.command,
      args: [...resolved.args, "--log-level", "debug"],
      transport: TransportKind.stdio,
      options,
    },
  };

  // Contracts the user does not own open read-only (see froglet-contracts.js).
  const readOnlyContracts = contracts.clientOptions(() => client);
  if (!guardActiveContract) {
    guardActiveContract = contracts.register(context, () => client);
    context.subscriptions.push({ dispose: stop });
  }

  // The languages the server serves: those this extension contributes (generated from Editors/Languages), and those
  // the server reported last time for this workspace (its language packages), claimed by pattern. See
  // src/froglet-languages.js.
  const extras = discovered ?? context.workspaceState.get(EXTRA_LANGUAGES_KEY, []);
  let tokenMap = null;

  const clientOptions = {
    documentSelector: [
      ...languages.staticSelector(),
      ...languages.selectorFor(extras, vscode),
      ...readOnlyContracts.documentSelector,
    ],
    uriConverters: readOnlyContracts.uriConverters,
    middleware: {
      ...readOnlyContracts.middleware,
      // A token type no theme knows (a package's own) is shown as the standard type it declares as its superType.
      provideDocumentSemanticTokens: async (document, token, next) => {
        const tokens = await next(document, token);
        if (!tokens || !tokenMap) return tokens;
        return new vscode.SemanticTokens(languages.remapTokenData(tokens.data, tokenMap), tokens.resultId);
      },
    },
    outputChannel: output,
    synchronize: {
      // Scenes, manifests, and the files a program names (physics.h, page.html) change outside the buffers: the server
      // must know, so that what it says of a program stays right. The text of those open in an editor is asked for by
      // `frog lsp` itself, for the kinds of files it reads (client/registerCapability): they keep their own language
      // servers, and Froglet's providers are not asked about them.
      fileEvents: vscode.workspace.createFileSystemWatcher(languages.watchedFiles()),
    },
  };

  output.appendLine(
    `froglet-lsp: ${resolved.command} ${resolved.args.join(" ")} (from the ${resolved.origin})`);

  client = new LanguageClient("froglet-lsp", "Froglet Language Server", serverOptions, clientOptions);

  try {
    await client.start();
  } catch (error) {
    const message = `Could not start froglet-lsp (from the ${resolved.origin}): ${error.message}. `
      + resolve.startFailureAdvice(workspacePath, resolved);
    output.appendLine(`froglet-lsp: ${message}`);
    offerWaysOut(context, output, workspacePath, { message, actions: ["choosePath", "openSettings"] });
    client = null;
    return null;
  }

  const info = client.initializeResult?.serverInfo;
  if (typeof info?.version !== "string" || !/^\d+\.\d+\.\d+\b/u.test(info.version)) {
    output.appendLine("froglet-lsp: the server did not report a comparable version.");
  } else if (!resolve.atLeast(info.version, resolve.MINIMUM_SERVER_VERSION)) {
    // Warn without refusing: an extension that does not start is far more annoying than one feature misbehaving,
    // and the user at least knows what to update.
    vscode.window.showWarningMessage(
      `froglet-lsp ${info.version} is older than the version `
      + `${resolve.MINIMUM_SERVER_VERSION} this extension expects. Some features may be missing.`);
  }

  // A contract already open when the server comes up is guarded now rather than on the next editor switch.
  guardActiveContract().catch((error) => console.warn("froglet: could not guard the active contract:", error));

  // The languages the server knows beyond this extension's: claimed by pattern from now on (one restart, so the
  // selector takes them), coloured through their token types' superTypes.
  if (client.initializeResult?.capabilities?.experimental?.frogletLanguages) {
    try {
      const result = await client.sendRequest("froglet/languages", {});
      tokenMap = languages.tokenTypeMap(result.tokenTypes, result);
      // The list merges open projects. Only documentLanguage can resolve a nested project,
      // or distinguish two folders with the same relative file name.
      const byDocument = client.initializeResult.capabilities.experimental.frogletDocumentLanguage;
      const reported = languages.extraLanguages(byDocument
        ? { languages: result.languages?.filter(entry => entry?.analyzer !== "workbench") }
        : result);
      if (!languages.sameExtras(reported, extras)) {
        const basenames = reported.filter(extra => extra.patterns.length)
          .map(({ id, displayName, patterns }) => ({ id, displayName, patterns }));
        await context.workspaceState.update(EXTRA_LANGUAGES_KEY, basenames);
        output.appendLine(`froglet-lsp: languages from the workspace: ${
          reported.map(extra => `${extra.id} (${extra.patterns.concat(extra.projectPatterns ?? []).join(", ")})`).join("; ") || "none"}.`);
        if (!discovered) {
          await stopClient(output);
          return startClient(context, output, reported);
        }
      }
    } catch (error) {
      output.appendLine(`froglet-lsp: froglet/languages failed: ${error.message}`);
    }
  }
  if (client.initializeResult?.capabilities?.experimental?.frogletDocumentLanguage) {
    bindWorkbench(client, output);
  }
  return client;
}

// A nested project may define suffixes that were unknown when VS Code registered the client.
// Ask only about local plain text. Keep existing modes (JSON, YAML, etc.) and unsaved buffers.
function bindWorkbench(running, output) {
  const pending = new WeakMap();
  async function identify(document) {
    const previous = document.languageId;
    if (document.uri.scheme !== "file" || document.isClosed || !path.basename(document.uri.fsPath).includes(".")) return;
    if (previous !== "plaintext" && !(previous === "froglet-workbench" && assignedWorkbench.has(document))) return;
    if (vscode.workspace.workspaceFolders?.length && !vscode.workspace.getWorkspaceFolder(document.uri)) return;
    try {
      const request = running.sendRequest("froglet/documentLanguage", { uri: document.uri.toString() });
      pending.set(document, request);
      const match = await request;
      if (pending.get(document) !== request || running !== client || document.isClosed || document.languageId !== previous) return;
      if (match?.workbench === true && previous === "plaintext") {
        // VS Code can fire document events before the mode change promise resolves.
        assignedWorkbench.add(document);
        const changed = await vscode.languages.setTextDocumentLanguage(document, "froglet-workbench");
        if (changed !== document) assignedWorkbench.add(changed);
      } else if (match?.workbench === false && previous === "froglet-workbench") {
        assignedWorkbench.delete(document);
        await vscode.languages.setTextDocumentLanguage(document, "plaintext");
      }
    } catch (error) {
      if (running === client) output.appendLine(`froglet-lsp: language detection failed: ${error.message}`);
    }
  }
  workbenchListeners.push(vscode.workspace.onDidOpenTextDocument(identify));
  workbenchListeners.push(vscode.workspace.onDidSaveTextDocument(document => {
    if (["project.pad", "language.json"].includes(path.basename(document.uri.fsPath))) {
      vscode.workspace.textDocuments.forEach(identify);
    }
  }));
  vscode.workspace.textDocuments.forEach(identify);
}

/**
 * Restarts the client when the user trusts the folder, so a server the folder chose (and the user then accepts) is
 * used without reloading the window.
 * @param {vscode.ExtensionContext} context
 * @param {vscode.OutputChannel} output
 */
function restartWhenTrusted(context, output) {
  context.subscriptions.push(vscode.workspace.onDidGrantWorkspaceTrust(async () => {
    output.appendLine("froglet-lsp: the folder is now trusted; restarting the language server.");
    await restart(context, output);
  }));
}

/**
 * Stops the client, if it runs. A server that does not answer `shutdown` in time makes `stop()` throw; the language
 * client still ends that process, so the failure is logged and the stop counts as done: a restart must start the
 * new server whatever the old one did.
 * @param {vscode.OutputChannel} [output]
 */
async function stopClient(output) {
  for (const listener of workbenchListeners.splice(0)) listener.dispose();
  if (client) {
    const running = client;
    client = null;
    try {
      await running.stop();
    } catch (error) {
      const line = `froglet-lsp: the old server did not stop cleanly (${error?.message ?? error}); it is ended anyway.`;
      if (output) output.appendLine(line);
      else console.warn(line);
    }
  }
}

/** The current client, or null. The legacy providers use it to know when to stay quiet. */
function current() {
  return client;
}

/**
 * Stops the server, if it runs, and starts it again with the settings as they are now.
 * @param {vscode.ExtensionContext} context
 * @param {vscode.OutputChannel} output
 */
function restart(context, output) {
  return transition(async () => {
    await stopClient(output);
    return startClient(context, output);
  });
}

/**
 * What a start needs to know beyond the files: for a server `dotnet` runs (an assembly, or a framework-dependent
 * launcher), where `dotnet` is and which .NET runtimes it has. Asked only then; a failure to ask leaves the runtimes
 * unknown and the start goes on.
 * @param {{command: string, args: string[]}} resolved
 * @returns {Promise<{dotnet?: string|null, runtimes?: string[]|null}>}
 */
async function launchFacts(resolved) {
  const viaDotnet = resolved.command === "dotnet";
  const program = viaDotnet ? resolved.args[0] : resolved.command;
  const needsDotnet = viaDotnet
    || (path.isAbsolute(program) && resolve.runtimeRequirement(program) !== null);
  if (!needsDotnet) {
    return {};
  }
  const dotnet = resolve.findDotnet(process.env, readLoginShellPath());
  if (!dotnet) {
    return { dotnet: null };
  }
  const runtimes = await new Promise((done) => {
    childProcess.execFile(
      dotnet, ["--list-runtimes"],
      { cwd: os.homedir(), timeout: 5000, windowsHide: true, encoding: "utf8" },
      (error, stdout) => done(error ? null : resolve.parseRuntimes(stdout)));
  });
  return { dotnet, runtimes };
}

/** The buttons of a start that cannot happen, by the action names launchProblem gives. */
const WAY_OUT_LABELS = {
  build: "Build the Server",
  choosePath: "Choose the Server...",
  installDotnet: "Get .NET",
  openSettings: "Open Settings",
};

/**
 * Says why the server cannot start, with a button for each way out, and acts on the one chosen. Not awaited by the
 * start: the extension's other features go on while the message is up.
 * @param {vscode.ExtensionContext} context
 * @param {vscode.OutputChannel} output
 * @param {string} workspacePath
 * @param {{message: string, actions: string[]}} problem
 */
function offerWaysOut(context, output, workspacePath, problem) {
  const labels = problem.actions.map((action) => WAY_OUT_LABELS[action]);
  vscode.window.showErrorMessage(problem.message, ...labels).then(async (choice) => {
    const action = problem.actions[labels.indexOf(choice)];
    try {
      if (action === "choosePath") {
        await choosePath(context, output);
      } else if (action === "openSettings") {
        await vscode.commands.executeCommand("workbench.action.openSettings", "froglet.lsp.path");
      } else if (action === "installDotnet") {
        await vscode.env.openExternal(vscode.Uri.parse(resolve.DOTNET_DOWNLOAD_URL));
      } else if (action === "build") {
        await buildInCheckout(context, output, workspacePath);
      }
    } catch (error) {
      output.appendLine(`froglet-lsp: ${error.message}`);
    }
  });
}

/**
 * Lets the user pick the server (a launcher or FrogletLanguageServer.dll), keeps it in their user settings, and
 * starts it.
 * @param {vscode.ExtensionContext} context
 * @param {vscode.OutputChannel} output
 */
async function choosePath(context, output) {
  const picked = await vscode.window.showOpenDialog({
    canSelectFiles: true,
    canSelectFolders: false,
    canSelectMany: false,
    openLabel: "Use This Server",
    title: `The Froglet language server (${resolve.SERVER_NAMES.join(", ")} or ${resolve.SERVER_DLL})`,
    filters: process.platform === "win32"
      ? { "Language server": ["exe", "dll", "cmd"], "All files": ["*"] }
      : undefined,
  });
  const file = picked?.[0]?.fsPath;
  if (!file) {
    return;
  }
  await vscode.workspace.getConfiguration("froglet")
    .update("lsp.path", file, vscode.ConfigurationTarget.Global);
  output.appendLine(`froglet-lsp: the user setting froglet.lsp.path is now ${file}; restarting.`);
  await restart(context, output);
}

/**
 * Builds the server in the opened froglet checkout (`dotnet build Tools/FrogletLanguageServer -c Release`, in a
 * task the user sees), then starts it. Offered only in a trusted folder: the build runs the folder's own project.
 * @param {vscode.ExtensionContext} context
 * @param {vscode.OutputChannel} output
 * @param {string} workspacePath
 */
async function buildInCheckout(context, output, workspacePath) {
  const repository = resolve.findRepositoryRoot(workspacePath);
  if (!repository || !trust.requireTrust("Building the language server")) {
    return;
  }
  const dotnet = resolve.findDotnet(process.env, readLoginShellPath()) ?? "dotnet";
  const task = new vscode.Task(
    { type: "froglet", action: "buildLanguageServer" },
    vscode.TaskScope.Workspace,
    "Build the Froglet language server",
    "Froglet",
    new vscode.ProcessExecution(dotnet, ["build", "Tools/FrogletLanguageServer", "-c", "Release"], { cwd: repository }),
    []);
  const execution = await vscode.tasks.executeTask(task);
  const listener = vscode.tasks.onDidEndTaskProcess(async (event) => {
    if (event.execution !== execution) {
      return;
    }
    listener.dispose();
    if (event.exitCode === 0) {
      output.appendLine("froglet-lsp: the server is built; starting it.");
      await restart(context, output);
    } else {
      vscode.window.showErrorMessage(
        `Building the Froglet language server failed (exit code ${event.exitCode}): see the task's terminal.`);
    }
  });
  context.subscriptions.push(listener);
}

/**
 * The command Froglet: Restart Language Server.
 * @param {vscode.ExtensionContext} context
 * @param {vscode.OutputChannel} output
 */
function registerCommands(context, output) {
  context.subscriptions.push(vscode.commands.registerCommand("froglet.restartLanguageServer", async () => {
    output.appendLine("froglet-lsp: restarting on request.");
    await restart(context, output);
  }));
}

module.exports = { start, stop, restart, current, readLoginShellPath, restartWhenTrusted, registerCommands };
