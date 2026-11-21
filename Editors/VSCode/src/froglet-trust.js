"use strict";

// What the extension may start in a folder it did not choose (Docs/froglet/security.md).
//
// VS Code's workspace trust decides first: in Restricted Mode, VS Code itself ignores the workspace values of the
// settings package.json lists under `restrictedConfigurations`, and the resolvers skip every program the folder chose.
// In a trusted folder, a program the folder chose — a workspace value of an executable path, or a build inside the
// folder — still starts only after the user said yes once for that exact program, an answer kept in the user's global
// state, never in the folder.

const vscode = require("vscode");
const resolve = require("./froglet-lsp-resolve");

/**
 * The user's and the workspace's values of an executable path setting, kept apart: the resolvers must know where a
 * path came from.
 * @param {string} key such as "lsp.path"
 * @param {vscode.Uri|undefined} scope
 * @returns {{user: string, workspace: string}}
 */
function pathSetting(key, scope) {
  const inspected = vscode.workspace.getConfiguration("froglet", scope).inspect(key) ?? {};
  return {
    user: inspected.globalValue || "",
    workspace: inspected.workspaceFolderValue || inspected.workspaceValue || "",
  };
}

/**
 * Asks, once per folder and program, before starting a program the opened folder chose.
 * @param {vscode.ExtensionContext} context
 * @param {string} workspacePath
 * @param {{command: string, args: string[], origin: string}} resolved
 * @param {string} what such as "the Froglet language server"
 * @returns {Promise<boolean>} true to start it
 */
async function consentToFolderChoice(context, workspacePath, resolved, what) {
  const key = resolve.consentKey(workspacePath, resolved);
  if (context.globalState.get(key) === true) {
    return true;
  }
  const commandLine = [resolved.command, ...resolved.args].join(" ");
  const answer = await vscode.window.showWarningMessage(
    `Start ${what} chosen by this folder?`,
    {
      modal: true,
      detail: `${commandLine}\n\nIt comes from the ${resolved.origin}. A folder can name any program here; start it `
        + "only if you trust where this folder comes from. Otherwise the installed one (your settings, "
        + "the environment variable or the PATH) is used.",
    },
    "Start it",
    "Use the installed one");
  if (answer === "Start it") {
    await context.globalState.update(key, true);
    return true;
  }
  return false;
}

/**
 * Refuses an action that runs the folder's code while the folder is in Restricted Mode, and says how to trust it.
 * @param {string} action such as "Running Froglet code"
 * @returns {boolean} true when the action may go on
 */
function requireTrust(action) {
  if (vscode.workspace.isTrusted) {
    return true;
  }
  vscode.window
    .showWarningMessage(`${action} is disabled in Restricted Mode: trust this folder first.`, "Manage Workspace Trust")
    .then((choice) => {
      if (choice) {
        vscode.commands.executeCommand("workbench.trust.manage");
      }
    });
  return false;
}

module.exports = { pathSetting, consentToFolderChoice, requireTrust };
