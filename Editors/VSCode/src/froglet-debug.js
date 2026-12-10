"use strict";

// The VS Code side of the Froglet debugger. The debugging itself happens in `froglet debug` (a Debug Adapter
// Protocol server driving the Froglet VM); this module only starts it, fills in a launch configuration when there is
// none, and tells VS Code which expression a hover means.

const path = require("path");
const vscode = require("vscode");
const resolve = require("./froglet-debug-resolve");
const trust = require("./froglet-trust");

const DEBUG_TYPE = "froglet";

/**
 * @param {vscode.ExtensionContext} context
 * @param {() => string} readLoginShellPath
 */
function register(context, readLoginShellPath) {
  context.subscriptions.push(
    vscode.debug.registerDebugAdapterDescriptorFactory(DEBUG_TYPE, {
      async createDebugAdapterDescriptor(session) {
        const folder = session.workspaceFolder?.uri.fsPath
          ?? (session.configuration.program ? path.dirname(session.configuration.program) : process.cwd());
        // Debugging runs the program, so it needs a trusted folder; and an adapter the folder chose (a workspace value
        // of froglet.debug.adapterPath, a CLI built inside it) starts only once the user said yes to it.
        if (!trust.requireTrust("Debugging Froglet code")) {
          throw new Error("Debugging is disabled in Restricted Mode: trust this folder first.");
        }
        const configured = trust.pathSetting("debug.adapterPath", session.workspaceFolder?.uri);
        const find = (trusted) => resolve.resolveAdapter(folder, configured, process.env, readLoginShellPath(), { trusted });
        let resolved = find(vscode.workspace.isTrusted);
        if (resolved?.folderChosen &&
            !(await trust.consentToFolderChoice(context, folder, resolved, "the Froglet debug adapter"))) {
          resolved = find(false);
        }
        if (!resolved) {
          throw new Error(
            "The Froglet debug adapter was not found. Set the user setting froglet.debug.adapterPath to the Froglet " +
            "CLI (frog.dll or a frog executable), set FROGLET_DAP, or put frog on the PATH.");
        }
        return new vscode.DebugAdapterExecutable(resolved.command, resolved.args, { cwd: folder });
      },
    }),
    vscode.debug.registerDebugConfigurationProvider(DEBUG_TYPE, {
      provideDebugConfigurations() {
        return [defaultConfiguration("${file}"), resolve.backendConfigurations("${file}")[2]];
      },
      resolveDebugConfiguration(folder, configuration) {
        // F5 with no launch.json: debug the file in the active editor.
        if (!configuration.type && !configuration.request && !configuration.name) {
          const editor = vscode.window.activeTextEditor;
          if (editor && ["froglet", "froglet-project"].includes(editor.document.languageId)) {
            return defaultConfiguration(editor.document.uri.fsPath);
          }
        }
        if (!configuration.program) {
          return vscode.window
            .showErrorMessage("This Froglet launch configuration has no \"program\" to debug.")
            .then(() => undefined);
        }
        return configuration;
      },
    }),
    // The Run and Debug view's list without a launch.json: the active file on every backend.
    vscode.debug.registerDebugConfigurationProvider(DEBUG_TYPE, {
      provideDebugConfigurations() {
        const editor = vscode.window.activeTextEditor;
        if (!editor || !["froglet", "froglet-project"].includes(editor.document.languageId) ||
            editor.document.uri.scheme !== "file") {
          return [];
        }
        return resolve.backendConfigurations(editor.document.uri.fsPath).map((configuration) => ({
          ...configuration,
          name: `${configuration.name}: ${path.basename(editor.document.uri.fsPath)}`,
        }));
      },
    }, vscode.DebugConfigurationProviderTriggerKind.Dynamic),
    vscode.languages.registerEvaluatableExpressionProvider({ language: "froglet" }, {
      provideEvaluatableExpression(document, position) {
        const line = document.lineAt(position.line).text;
        const range = resolve.hoverExpressionRange(line, position.character);
        if (!range) {
          return undefined;
        }
        const span = new vscode.Range(position.line, range.start, position.line, range.end);
        return new vscode.EvaluatableExpression(span, line.slice(range.start, range.end));
      },
    }));
}

function defaultConfiguration(program) {
  return {
    type: DEBUG_TYPE,
    request: "launch",
    name: "Debug Froglet file",
    program,
    stopOnEntry: false,
  };
}

module.exports = { register, DEBUG_TYPE };
