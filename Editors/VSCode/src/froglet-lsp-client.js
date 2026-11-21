"use strict";

// Client LSP pour froglet-lsp.
//
// La résolution du serveur reproduit exactement celle du greffon Neovim
// (`Editors/Neovim/lua/froglet/server.lua`). Une différence entre les deux, ce serait le même
// problème rapporté trois fois de trois façons.

const childProcess = require("child_process");
const path = require("path");
const vscode = require("vscode");

const resolve = require("./froglet-lsp-resolve");
const contracts = require("./froglet-contracts");

let client = null;
let loginShellPath = null;

/**
 * PATH du shell de connexion de l'utilisateur. Sur macOS surtout, une application lancée depuis le
 * Dock reçoit un PATH minimal : un serveur installé par Homebrew y est invisible. On demande donc
 * son PATH au shell, une seule fois, et sans jamais faire échouer le démarrage si ça ne répond pas.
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
        stdio: ["ignore", "pipe", "ignore"],
      })
      .trim();
  } catch {
    loginShellPath = "";
  }

  return loginShellPath;
}

/**
 * Démarre le client. Renvoie null si l'utilisateur a désactivé le serveur.
 * @param {vscode.ExtensionContext} context
 * @param {vscode.OutputChannel} output
 */
async function start(context, output) {
  const settings = vscode.workspace.getConfiguration("froglet");
  if (!settings.get("lsp.enabled", true)) {
    output.appendLine("froglet-lsp : désactivé par le réglage froglet.lsp.enabled.");
    return null;
  }

  const { LanguageClient, TransportKind } = require("vscode-languageclient/node");

  const workspacePath = vscode.workspace.workspaceFolders?.[0]?.uri.fsPath
    ?? path.dirname(vscode.window.activeTextEditor?.document.uri.fsPath ?? process.cwd());

  const resolved = resolve.resolveServer(
    workspacePath, settings.get("lsp.path", ""), process.env, readLoginShellPath());
  const trace = settings.get("lsp.logLevel", "information");

  const serverOptions = {
    run: {
      command: resolved.command,
      args: [...resolved.args, "--log-level", trace],
      transport: TransportKind.stdio,
    },
    debug: {
      command: resolved.command,
      args: [...resolved.args, "--log-level", "debug"],
      transport: TransportKind.stdio,
    },
  };

  // Contracts the user does not own open read-only (see froglet-contracts.js).
  const readOnlyContracts = contracts.clientOptions(() => client);
  const guardActiveContract = contracts.register(context, () => client);

  const clientOptions = {
    documentSelector: [
      { scheme: "file", language: "froglet" },
      { scheme: "file", language: "froglet-interface" },
      ...readOnlyContracts.documentSelector,
    ],
    uriConverters: readOnlyContracts.uriConverters,
    middleware: readOnlyContracts.middleware,
    outputChannel: output,
    synchronize: {
      // Les scènes et le manifeste changent hors des tampons : le serveur doit le savoir pour
      // que la complétion des entités et des assets reste juste.
      fileEvents: vscode.workspace.createFileSystemWatcher(
        "**/*.{frogproj,frogscene,frogview,fletproj,fleti}"),
    },
  };

  output.appendLine(
    `froglet-lsp : ${resolved.command} ${resolved.args.join(" ")} (source : ${resolved.origin})`);

  client = new LanguageClient("froglet-lsp", "Froglet Language Server", serverOptions, clientOptions);

  try {
    await client.start();
  } catch (error) {
    vscode.window.showErrorMessage(
      `Impossible de démarrer froglet-lsp (${resolved.origin}) : ${error.message}. `
      + "Renseignez le réglage « froglet.lsp.path » ou la variable FROGLET_LSP.");
    client = null;
    return null;
  }

  const info = client.initializeResult?.serverInfo;
  if (!resolve.atLeast(info?.version, resolve.MINIMUM_SERVER_VERSION)) {
    // Avertir sans refuser : une extension qui ne démarre pas est bien plus pénible qu'une
    // fonction qui se comporte mal, et l'utilisateur sait au moins quoi mettre à jour.
    vscode.window.showWarningMessage(
      `froglet-lsp ${info?.version ?? "de version inconnue"} est plus ancien que la version `
      + `${resolve.MINIMUM_SERVER_VERSION} attendue par cette extension. Certaines fonctions peuvent manquer.`);
  }

  // A contract already open when the server comes up is guarded now rather than on the next editor switch.
  guardActiveContract();

  context.subscriptions.push({ dispose: () => stop() });
  return client;
}

/** Arrête le client, s'il tourne. */
async function stop() {
  if (client) {
    const running = client;
    client = null;
    await running.stop();
  }
}

/** Le client courant, ou null. Sert aux fournisseurs hérités pour savoir s'ils doivent se taire. */
function current() {
  return client;
}

module.exports = { start, stop, current, readLoginShellPath };
