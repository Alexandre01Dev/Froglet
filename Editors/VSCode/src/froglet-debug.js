"use strict";

// The VS Code side of the Froglet debugger. The debugging itself happens in `froglet debug` (a Debug Adapter
// Protocol server driving the Froglet VM); this module only starts it, fills in a launch configuration when there is
// none, and tells VS Code which expression a hover means.

const path = require("path");
const vscode = require("vscode");
const resolve = require("./froglet-debug-resolve");

const DEBUG_TYPE = "froglet";

/**
 * @param {vscode.ExtensionContext} context
 * @param {() => string} readLoginShellPath
 */
function register(context, readLoginShellPath) {
  context.subscriptions.push(
    vscode.debug.registerDebugAdapterDescriptorFactory(DEBUG_TYPE, {
      createDebugAdapterDescriptor(session) {
        const folder = session.workspaceFolder?.uri.fsPath
          ?? (session.configuration.program ? path.dirname(session.configuration.program) : process.cwd());
        const settings = vscode.workspace.getConfiguration("froglet", session.workspaceFolder?.uri);
        const resolved = resolve.resolveAdapter(
          folder, settings.get("debug.adapterPath", ""), process.env, readLoginShellPath());
        if (!resolved) {
          throw new Error(
            "The Froglet debug adapter was not found. Set froglet.debug.adapterPath to the Froglet CLI " +
            "(FrogletCli.dll or a froglet executable), set FROGLET_DAP, or build Tools/FrogletCli.");
        }
        return new vscode.DebugAdapterExecutable(resolved.command, resolved.args, { cwd: folder });
      },
    }),
    vscode.debug.registerDebugConfigurationProvider(DEBUG_TYPE, {
      provideDebugConfigurations() {
        return [defaultConfiguration("${file}")];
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
