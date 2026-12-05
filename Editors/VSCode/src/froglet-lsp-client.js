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

/** workspaceState key: the languages the server reported beyond this extension's, for the next start's selector. */
const EXTRA_LANGUAGES_KEY = "froglet.lsp.extraLanguages";

let client = null;
let loginShellPath = null;
let restartedForLanguages = false;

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
async function start(context, output) {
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
    workspacePath, configured, process.env, readLoginShellPath(), { trusted });
  let resolved = find(vscode.workspace.isTrusted);
  if (resolved.folderChosen &&
      !(await trust.consentToFolderChoice(context, workspacePath, resolved, "the Froglet language server"))) {
    resolved = find(false);
  }
  for (const reason of resolved.ignored) {
    output.appendLine(`froglet-lsp: not using ${reason}.`);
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
  const guardActiveContract = contracts.register(context, () => client);

  // The languages the server serves: those this extension contributes (generated from Editors/Languages), and those
  // the server reported last time for this workspace (its language packages), claimed by pattern. See
  // src/froglet-languages.js.
  const extras = context.workspaceState.get(EXTRA_LANGUAGES_KEY, []);
  let tokenMap = null;

  const clientOptions = {
    documentSelector: [
      ...languages.staticSelector(),
      ...languages.selectorFor(extras),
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
      // Scenes and the manifest change outside the buffers: the server must know, so entity and asset completion
      // stays right.
      fileEvents: vscode.workspace.createFileSystemWatcher(
        "**/*.{frogproj,frogscene,frogview,fletproj,fleti}"),
    },
  };

  output.appendLine(
    `froglet-lsp: ${resolved.command} ${resolved.args.join(" ")} (from the ${resolved.origin})`);

  client = new LanguageClient("froglet-lsp", "Froglet Language Server", serverOptions, clientOptions);

  try {
    await client.start();
  } catch (error) {
    vscode.window.showErrorMessage(
      `Could not start froglet-lsp (from the ${resolved.origin}): ${error.message}. `
      + resolve.startFailureAdvice(workspacePath, resolved));
    client = null;
    return null;
  }

  const info = client.initializeResult?.serverInfo;
  if (!resolve.atLeast(info?.version, resolve.MINIMUM_SERVER_VERSION)) {
    // Warn without refusing: an extension that does not start is far more annoying than one feature misbehaving,
    // and the user at least knows what to update.
    vscode.window.showWarningMessage(
      `froglet-lsp ${info?.version ?? "of unknown version"} is older than the version `
      + `${resolve.MINIMUM_SERVER_VERSION} this extension expects. Some features may be missing.`);
  }

  // A contract already open when the server comes up is guarded now rather than on the next editor switch.
  guardActiveContract().catch((error) => console.warn("froglet: could not guard the active contract:", error));

  context.subscriptions.push({ dispose: () => stop() });

  // The languages the server knows beyond this extension's: claimed by pattern from now on (one restart, so the
  // selector takes them), coloured through their token types' superTypes.
  if (client.initializeResult?.capabilities?.experimental?.frogletLanguages) {
    try {
      const result = await client.sendRequest("froglet/languages", {});
      tokenMap = languages.tokenTypeMap(result.tokenTypes, result);
      const reported = languages.extraLanguages(result);
      if (!languages.sameExtras(reported, extras)) {
        await context.workspaceState.update(EXTRA_LANGUAGES_KEY, reported);
        output.appendLine(`froglet-lsp: languages from the workspace: ${
          reported.map((extra) => `${extra.id} (${extra.patterns.join(", ")})`).join("; ") || "none"}.`);
        if (!restartedForLanguages) {
          restartedForLanguages = true;
          await stop();
          return start(context, output);
        }
      }
    } catch (error) {
      output.appendLine(`froglet-lsp: froglet/languages failed: ${error.message}`);
    }
  }
  return client;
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
    await stop();
    await start(context, output);
  }));
}

/** Stops the client, if it runs. */
async function stop() {
  if (client) {
    const running = client;
    client = null;
    await running.stop();
  }
}

/** The current client, or null. The legacy providers use it to know when to stay quiet. */
function current() {
  return client;
}

module.exports = { start, stop, current, readLoginShellPath, restartWhenTrusted };
