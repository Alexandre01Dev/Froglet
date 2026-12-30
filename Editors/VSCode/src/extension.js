"use strict";

const path = require("node:path");
const fsSync = require("node:fs");
const fs = require("node:fs/promises");
const vscode = require("vscode");
const language = require("./generated-language");
const {
  createDiagnosticRefreshState
} = require("./froglet-diagnostic-state");
const {
  backendStatus,
  buildFrogArguments,
  buildFrogBackendArguments,
  selfHostedCli,
  buildRunnerArguments,
  missingRunnerMessage,
  parseFunctionArguments,
  resolveCli,
  resolveRunner
} = require("./froglet-runner");
const { indentationEdits } = require("./froglet-formatting");
const trust = require("./froglet-trust");
const { createInterfaceIndex, resolveInterfaceSymbol } = require("./froglet-interfaces");
const {
  createAutoImportEdit,
  createModuleIndex,
  findConventionalEntryRoot,
  getAutoImportCandidates,
  parseProjectManifest,
  parseFeatureManifest,
  parseModule,
  isProjectBlock,
} = require("./froglet-modules");
const {
  inferUnambiguousAnnotation
} = require("./froglet-symbols");
const lspClient = require("./froglet-lsp-client");
const frogletDebug = require("./froglet-debug");
const pond = require("./pond-preview");

/** The graph panel and its pond servers, stopped with the extension. */
let pondPreview = null;

/**
 * Does the language server already carry this responsibility?
 *
 * The legacy providers stay registered for what the server does not cover yet —
 * cross-file go-to-definition and references, cross-file rename, formatting —
 * and fall silent for the rest as soon as the server responds. See Editors/PARITY.md: nothing is
 * removed until parity is verified point by point.
 */
function serverOwns(feature) {
  if (!lspClient.current()) {
    return false;
  }

  return [
    "diagnostics",
    "completion",
    "hover",
    "signatureHelp",
    "documentSymbol",
    "semanticTokens",
    "codeAction",
  ].includes(feature);
}

function activate(context) {
  // What remains here is not a language server's business:
  //   - the run command and its settings;
  //   - the manifest's line-format diagnostics while the server is not running (the server reads both formats);
  //   - formatting, which the server deliberately does not offer (FROGLET_SPEC.md defines
  //     no canonical style);
  //   - code actions.
  // Diagnostics, completion, hover, signature, definition, references, rename, symbols and
  // semantic highlighting all come from froglet-lsp. See Editors/PARITY.md.
  const projectDiagnostics = vscode.languages.createDiagnosticCollection("froglet-project");
  const lspOutput = vscode.window.createOutputChannel("Froglet Language Server");
  context.subscriptions.push(lspOutput);

  // Started without waiting: the legacy providers work in the meantime and
  // withdraw on their own once the server is up.
  lspClient.start(context, lspOutput).catch((error) => {
    lspOutput.appendLine(`froglet-lsp: could not start — ${error.message}`);
  });
  lspClient.restartWhenTrusted(context, lspOutput);
  lspClient.registerCommands(context, lspOutput);

  // The debugger: `froglet debug` drives the program on the VM; see src/froglet-debug.js.
  frogletDebug.register(context, lspClient.readLoginShellPath);

  // Pond: Open Graph to the Side, Tadpole's graph beside the editor; see src/pond-preview.js.
  const pondOutput = vscode.window.createOutputChannel("Pond");
  context.subscriptions.push(pondOutput);
  pondPreview = pond.register(context, pondOutput);

  const moduleDiagnosticState = createDiagnosticRefreshState();
  const runFileCommand = vscode.commands.registerCommand("froglet.runFile", () => runFrogletFile(context));
  const codeActions = vscode.languages.registerCodeActionsProvider(
    { language: "froglet", scheme: "file" },
    {
      async provideCodeActions(document, range, codeActionContext) {
        const source = document.getText();
        const actions = [];
        if (codeActionContext.diagnostics.some((diagnostic) =>
          ["FLET1202", "FLET1204", "FLET1214"].includes(diagnostic.code))) {
          const moduleIndex = await loadModuleIndex(document, context);
          const name = document.getText(document.getWordRangeAtPosition(range.start) ?? range);
          for (const candidate of getAutoImportCandidates(moduleIndex, document.uri.fsPath)
            .filter((entry) => entry.name === name && (!serverOwns("codeAction") || entry.kind === "native"))) {
            const importEdit = createAutoImportEdit(
              moduleIndex,
              document.uri.fsPath,
              candidate.qualifiedName
            );
            if (!importEdit) continue;
            const action = new vscode.CodeAction(
              `Import '${candidate.qualifiedName}'`,
              vscode.CodeActionKind.QuickFix
            );
            const edit = new vscode.WorkspaceEdit();
            edit.insert(document.uri, document.positionAt(importEdit.offset), importEdit.text);
            action.edit = edit;
            action.diagnostics = codeActionContext.diagnostics.filter(
              (diagnostic) => ["FLET1202", "FLET1204", "FLET1214"].includes(diagnostic.code)
            );
            actions.push(action);
          }
        }
        const inference = inferUnambiguousAnnotation(source, document.offsetAt(range.start));
        if (!inference) {
          return actions;
        }
        const action = new vscode.CodeAction(
          `Add type annotation '${inference.typeName}'`,
          vscode.CodeActionKind.QuickFix
        );
        const edit = new vscode.WorkspaceEdit();
        edit.insert(document.uri, document.positionAt(inference.insertOffset), `: ${inference.typeName}`);
        action.edit = edit;
        actions.push(action);
        return actions;
      }
    },
    { providedCodeActionKinds: [vscode.CodeActionKind.QuickFix] }
  );
  const formattingProvider = vscode.languages.registerDocumentFormattingEditProvider(
    [{ language: "froglet", scheme: "file" }, { language: "froglet-interface", scheme: "file" }],
    {
      provideDocumentFormattingEdits(document, options) {
        const indentUnit = options.insertSpaces ? " ".repeat(options.tabSize) : "\t";
        return indentationEdits(document.getText(), indentUnit).map((edit) =>
          vscode.TextEdit.replace(rangeFor(document.getText(), edit.start, edit.end), edit.newText)
        );
      }
    }
  );
  const projectCompletionProvider = vscode.languages.registerCompletionItemProvider(
    { language: "froglet-project", scheme: "file" },
    {
      async provideCompletionItems(document, position) {
        if (serverOwns("completion") || isProjectBlock(document.getText())) return [];
        const prefix = document.lineAt(position.line).text.slice(0, position.character);
        const startup = await startupCompletionItems(document, prefix, context);
        if (startup) return startup;
        const feature = /^\s*feature(?:\s+([\p{L}_][\p{L}\p{Nd}_.]*))?(?:\s+([\p{L}\p{Nd}_\s]*))?$/u.exec(prefix);
        if (feature) {
          const configured = vscode.workspace.getConfiguration("froglet").get("featureManifests", []);
          const names = (Array.isArray(configured) ? configured : [])
            .map((entry) => entry && entry.feature).filter((name) => typeof name === "string");
          if (!feature[1] || !/\s$/u.test(prefix)) {
            return names.filter((name) => name.startsWith(feature[1] ?? ""))
              .map((name) => completion(name, vscode.CompletionItemKind.Module, "Installed Froglet feature manifest"));
          }
          const selected = configured.find((entry) => entry?.feature === feature[1]);
          const permissions = ["declarative", "runtime", "compiler", "native"];
          return permissions.filter((permission) => !(selected?.permissions ?? []).includes(permission))
            .map((permission) => completion(permission, vscode.CompletionItemKind.Keyword,
              "Feature authorization permission"));
        }
        if (!/^\s*include\s+[\p{L}\p{Nd}_.]*$/u.test(prefix)) return [];
        const interfaces = await loadInterfaceIndex(document, path.dirname(document.uri.fsPath), context);
        return [...interfaces.modulesByName.keys()].map((moduleName) => completion(
          moduleName,
          vscode.CompletionItemKind.Module,
          `${moduleName}.fleti · native module`
        ));
      }
    }
  );
  const projectDefinitionProvider = vscode.languages.registerDefinitionProvider(
    { language: "froglet-project", scheme: "file" },
    {
      async provideDefinition(document, position) {
        const range = document.getWordRangeAtPosition(position, /[\p{L}_][\p{L}\p{Nd}_.]*/u);
        if (!range) return undefined;
        const manifestLine = document.lineAt(position.line).text;
        const startupTarget = parseStartupLine(manifestLine);
        if (startupTarget) {
          const token = document.getText(range);
          const manifestDirectory = path.dirname(document.uri.fsPath);
          const startupFile = normalizeStartupFile(manifestDirectory, startupTarget.path);
          if (token === startupTarget.path || startupTarget.path.includes(token)) {
            if (startupFile) return new vscode.Location(vscode.Uri.file(startupFile), new vscode.Position(0, 0));
          }
          if (startupTarget.targetName && token === startupTarget.targetName) {
            const target = await resolveStartupTargetDefinition(startupFile, startupTarget, document, context);
            if (target) return target;
          }
        }
        const moduleName = document.getText(range);
        const interfaces = await loadInterfaceIndex(document, path.dirname(document.uri.fsPath), context);
        const target = interfaces.modulesByName.get(moduleName);
        return target ? new vscode.Location(vscode.Uri.file(target.path), new vscode.Position(0, 0)) : undefined;
      }
    }
  );
  context.subscriptions.push(
    runFileCommand,
    codeActions,
    formattingProvider,
    projectCompletionProvider,
    projectDefinitionProvider,
    projectDiagnostics
  );

  const refreshProject = (document) => {
    if (document?.languageId !== "froglet-project" || document.uri.scheme !== "file") return;
    // The server reads both formats of the manifest; this reader knows only the line format, and would report
    // every line of a project block (FLET1501).
    if (serverOwns("diagnostics") || isProjectBlock(document.getText())) {
      projectDiagnostics.delete(document.uri);
      return;
    }
    publishProjectDiagnostics(document, projectDiagnostics, context).catch((error) =>
      console.error("Unable to refresh Froglet project diagnostics.", error));
  };
  context.subscriptions.push(
    vscode.workspace.onDidOpenTextDocument(refreshProject),
    vscode.workspace.onDidChangeTextDocument((event) => refreshProject(event.document)),
    vscode.workspace.onDidSaveTextDocument(refreshProject)
  );
  for (const document of vscode.workspace.textDocuments) {
    refreshProject(document);
  }
}


function parseStartupLine(line) {
  const match = /^\s*startup\s+([^\s;]+)\s+(root|function|event)(?:\s+([^\s;]+))?\s*(?:;\s*)?$/u.exec(line);
  if (!match) return undefined;
  return { path: match[1].replaceAll("\\", "/"), targetKind: match[2], targetName: match[3] ?? "" };
}

function normalizeStartupFile(manifestDirectory, relativePath) {
  if (!relativePath || path.isAbsolute(relativePath) || /^[A-Za-z]:[\\/]/u.test(relativePath)) return undefined;
  const normalized = relativePath.replaceAll("\\", "/");
  const segments = normalized.split("/");
  if (!normalized.toLowerCase().endsWith(".flet") || segments.some((segment) => !segment || segment === "." || segment === "..")) {
    return undefined;
  }
  return path.resolve(manifestDirectory, ...segments);
}

async function startupSourceFiles(document) {
  const root = path.dirname(document.uri.fsPath);
  const uris = await vscode.workspace.findFiles(
    new vscode.RelativePattern(root, "**/*.flet"),
    "**/{.git,bin,obj,node_modules}/**"
  );
  return Promise.all(uris.map(async (uri) => ({
    path: uri.fsPath,
    source: Buffer.from(await vscode.workspace.fs.readFile(uri)).toString("utf8")
  })));
}

async function startupCompletionItems(document, prefix, context) {
  const match = /^\s*startup(?:\s+([^\s;]*)(?:\s+(root|function|event)?(?:\s+([^\s;]*))?)?)?$/u.exec(prefix);
  if (!match) return undefined;
  const manifestDirectory = path.dirname(document.uri.fsPath);
  const filePrefix = (match[1] ?? "").replaceAll("\\", "/");
  const kind = match[2];
  const targetPrefix = match[3] ?? "";
  const hasTrailingWhitespace = /\s$/u.test(prefix);
  if (!match[1] || (!kind && !hasTrailingWhitespace)) {
    const files = await startupSourceFiles(document);
    return files
      .map((file) => path.relative(manifestDirectory, file.path).split(path.sep).join("/"))
      .filter((file) => file.startsWith(filePrefix))
      .map((file) => completion(file, vscode.CompletionItemKind.File,
        "Startup Froglet source file relative to this manifest."));
  }
  if (!kind && hasTrailingWhitespace && normalizeStartupFile(manifestDirectory, filePrefix)) {
    return ["root", "function", "event"].map((target) => completion(
      target,
      target === "event" ? vscode.CompletionItemKind.Event : vscode.CompletionItemKind.Keyword,
      target === "root" ? "Execute the whole startup file." :
        target === "function" ? "Invoke a named function after module initialization." :
          "Dispatch a qualified event contract."
    ));
  }
  if (!kind) return [];
  const startupFile = normalizeStartupFile(manifestDirectory, filePrefix);
  if (kind === "function") {
    if (!startupFile) return [];
    const files = await startupSourceFiles(document);
    const sourceFile = files.find((file) => path.resolve(file.path) === startupFile);
    if (!sourceFile) return [];
    const parsed = parseModule(sourceFile.source, sourceFile.path, manifestDirectory);
    return parsed.functions
      .filter((entry) => entry.name.startsWith(targetPrefix))
      .map((entry) => completion(entry.name, vscode.CompletionItemKind.Function,
        `${entry.signature ?? entry.name} · startup function`));
  }
  const interfaces = await loadInterfaceIndex(document, manifestDirectory, context);
  const files = await startupSourceFiles(document);
  const events = new Map();
  for (const file of files) {
    const parsed = parseModule(file.source, file.path, manifestDirectory);
    for (const event of parsed.events ?? []) {
      events.set(`${parsed.moduleName}.${event.eventName ?? event.name}`, {
        ...event,
        module: parsed.moduleName,
        path: file.path,
        source: file.source
      });
    }
  }
  for (const event of interfaces.allEvents?.() ?? []) {
    events.set(event.eventName ?? `${event.module}.${event.name}`, event);
  }
  return [...events.values()]
    .filter((event) => (event.eventName ?? event.name).startsWith(targetPrefix))
    .map((event) => completion(
      event.eventName ?? event.name,
      vscode.CompletionItemKind.Event,
      `${event.signature ?? event.name} · event startup target`
    ));
}

async function resolveStartupTargetDefinition(startupFile, startup, document, context) {
  if (!startupFile) return undefined;
  const files = await startupSourceFiles(document);
  const sourceFile = files.find((file) => path.resolve(file.path) === startupFile);
  if (sourceFile) {
    const parsed = parseModule(sourceFile.source, sourceFile.path, path.dirname(document.uri.fsPath));
    if (startup.targetKind === "function") {
      const target = parsed.functions.find((entry) => entry.name === startup.targetName);
      if (target) return new vscode.Location(vscode.Uri.file(sourceFile.path), rangeFor(sourceFile.source, target.nameStart, target.nameEnd));
    }
    if (startup.targetKind === "event") {
      const target = parsed.events?.find((entry) => `${parsed.moduleName}.${entry.eventName ?? entry.name}` === startup.targetName);
      if (target) return new vscode.Location(vscode.Uri.file(sourceFile.path), rangeFor(sourceFile.source, target.nameStart, target.nameEnd));
    }
  }
  if (startup.targetKind === "event") {
    const interfaces = await loadInterfaceIndex(document, path.dirname(document.uri.fsPath), context);
    const target = (interfaces.allEvents?.() ?? []).find((event) =>
      (event.eventName ?? `${event.module}.${event.name}`) === startup.targetName);
    if (target) return new vscode.Location(vscode.Uri.file(target.path), rangeFor(target.source, target.start, target.end));
  }
  return undefined;
}

/**
 * The runner of a file: the engine's Core project where one is above it, else the Froglet CLI, asking once before a
 * CLI the folder chose. Shows how to get one when none is found.
 * @returns {Promise<{kind: "core", coreProject: string}|{kind: "cli", command: string, args: string[]}|undefined>}
 */
async function chooseRunner(context, document, workspaceFolder) {
  const workspacePath = workspaceFolder?.uri.fsPath ?? path.dirname(document.uri.fsPath);
  const configured = trust.pathSetting("cli.path", document.uri);
  const find = (trusted) => resolveRunner(document.uri.fsPath, workspaceFolder?.uri.fsPath, configured, process.env,
    lspClient.readLoginShellPath, { trusted });
  let runner = find(vscode.workspace.isTrusted);
  if (runner.kind === "cli" && runner.command && runner.folderChosen &&
      !(await trust.consentToFolderChoice(context, workspacePath, runner, "the Froglet CLI"))) {
    runner = find(false);
  }
  if (runner.kind === "cli" && !runner.command) {
    await vscode.window.showErrorMessage(missingRunnerMessage(runner));
    return undefined;
  }
  return runner;
}

async function runFrogletFile(context) {
  // Running builds and starts the folder's code (dotnet run over its projects): never in Restricted Mode.
  if (!trust.requireTrust("Running Froglet code")) {
    return;
  }
  const editor = vscode.window.activeTextEditor;
  const document = editor?.document;
  const isProjectManifest = document?.languageId === "froglet-project";
  if (!document || (!isProjectManifest && document.languageId !== "froglet") || document.uri.scheme !== "file") {
    await vscode.window.showErrorMessage(`Open a physical .flet or ${language.modules.projectManifest.fileName} file before running Froglet.`);
    return;
  }
  if (document.isDirty && !await document.save()) return;
  const workspaceFolder = vscode.workspace.getWorkspaceFolder(document.uri);
  // Without the engine's Core (a froglet checkout, a project of one's own), the Froglet CLI runs the file.
  const runner = await chooseRunner(context, document, workspaceFolder);
  if (!runner) return;
  const coreProject = runner.kind === "core" ? runner.coreProject : undefined;
  const cli = runner.kind === "cli" ? runner : undefined;
  const configuration = vscode.workspace.getConfiguration("froglet", document.uri);
  const preference = configuration.get("runner.defaultMode", "auto");
  const directCli = cli && cli.command !== "dotnet";
  const defaultMode = preference === "auto" ? (directCli ? "native" : "vm") : preference;
  const modes = [
    {
      label: "VM",
      description: "Run the whole script or invoke a named function after module initialization.",
      detail: directCli
        ? "Use the built-in Froglet VM with an optional instruction limit."
        : "Function mode preserves globals and applies an independent VM instruction budget.",
      mode: "vm"
    },
    {
      label: "IL",
      description: "Shared typed IL module for supported scripts, including Core event dispatch.",
      detail: "Use Core or a legacy .NET CLI for typed IL.",
      mode: "il"
    },
    {
      label: "Native (release)",
      description: "frog run --native --release builds optimized code.",
      detail: "Use the VM to set an instruction limit.",
      mode: "native",
      profile: "release"
    },
    {
      label: "Native (dev build)",
      description: "frog run --native --dev: -O1, a faster build of slower code.",
      mode: "native",
      profile: "dev"
    },
    {
      label: "Web",
      description: "frog build --target web: the file as a JavaScript module, beside it in build/web.",
      mode: "web"
    }
  ].filter((item) => !directCli || item.mode !== "il").sort((left, right) => Number(right.mode === defaultMode) - Number(left.mode === defaultMode));
  const selected = await vscode.window.showQuickPick(modes, {
    title: "Run Froglet File",
    placeHolder: "Execution mode"
  });
  if (!selected) return;
  if (selected.mode === "native" || selected.mode === "web") {
    await runOnFrogBackend(context, document, workspaceFolder, runner, selected, isProjectManifest);
    return;
  }

  const legacyIlFunction = selected.mode === "il" ? configuration.get("runner.ilFunction", "") : "";
  let functionName = configuration.get("runner.function", "") || legacyIlFunction;
  let eventName = "";
  let rootFile = "";
  let startupFile = "";
  if (isProjectManifest) {
    const interfaces = await loadInterfaceIndex(document, path.dirname(document.uri.fsPath), context);
    const registered = new Set(interfaces.modulesByName.keys());
    for (const symbol of interfaces.allFunctions()) registered.add(symbol.module);
    const manifest = parseProjectManifest(document.getText(), document.uri.fsPath, registered);
    const startup = manifest.startup;
    startupFile = startup?.path ?? "";
    const configuredRoot = configuration.get("runner.root", "").trim();
    const configuredEvent = configuration.get("runner.event", "").trim();
    const configuredFunction = configuration.get("runner.function", "").trim();
    if ([configuredRoot, configuredEvent, configuredFunction].filter(Boolean).length > 1) {
      await vscode.window.showErrorMessage("Froglet startup overrides --root, --function, and --event are mutually exclusive.");
      return;
    }
    const startupChoices = [
      {
        label: "Root file",
        description: startup?.targetKind === "root" ? `${startup.path} · manifest startup` :
          "Execute the manifest startup file as a whole module.",
        kind: "root",
        value: configuredRoot || (startup?.targetKind === "root" ? startup.path : "")
      },
      {
        label: "Function",
        description: configuredFunction ? `${configuredFunction} · configured override` :
          startup?.targetKind === "function" ? `${startup.path} · ${startup.targetName}` :
          "Invoke a function from the manifest startup file.",
        kind: "function",
        value: startup
      },
      {
        label: "Event",
        description: configuredEvent ? `${configuredEvent} · configured override` :
          startup?.targetKind === "event" ? `${startup.path} · ${startup.targetName}` :
          "Dispatch an event contract from the manifest startup file.",
        kind: "event",
        value: startup
      }
    ].filter((item) => !directCli || item.kind !== "event");
    const startupSelection = await vscode.window.showQuickPick(startupChoices, {
      title: "Froglet Startup Target",
      placeHolder: "Choose the mutually exclusive root, function, or event override."
    });
    if (!startupSelection) return;
    if (startupSelection.kind === "root") {
      rootFile = startupSelection.value;
      functionName = "";
    } else if (startupSelection.kind === "function") {
      const configured = configuredFunction || (startup?.targetKind === "function" ? startup.targetName : functionName);
      functionName = await vscode.window.showInputBox({
        title: "Startup Function",
        prompt: "One function identifier from the startup .flet file.",
        value: configured ?? ""
      });
      if (functionName === undefined) return;
    } else {
      const configured = configuredEvent || (startup?.targetKind === "event" ? startup.targetName : "");
      eventName = await vscode.window.showInputBox({
        title: "Startup Event",
        prompt: "Qualified event name (for example game.start).",
        value: configured
      });
      if (eventName === undefined) return;
      functionName = "";
    }
  } else {
    functionName = await vscode.window.showInputBox({
      title: selected.mode === "vm" ? "VM Function (Optional)" : "Strict IL Function (Optional)",
      prompt: selected.mode === "vm"
        ? "Leave empty for the whole script. A function run initializes the module and preserves its globals."
        : "Leave empty for whole-file execution through the shared IL module and Core event dispatch.",
      value: functionName
    });
    if (functionName === undefined) return;
  }

  let functionArguments = [];
  // frog run calls a function without arguments: only an event takes them there.
  if (eventName.trim() || (functionName.trim() && !cli)) {
    functionArguments = configuration.get("runner.arguments", []);
    if (!functionArguments.length && selected.mode === "il") {
      functionArguments = configuration.get("runner.ilArguments", []);
    }
    const argumentText = await vscode.window.showInputBox({
      title: `${selected.mode === "vm" ? "VM" : "Strict IL"} Startup Arguments`,
      prompt: "JSON scalar array: String, Bool, numeric, or null. Objects, Lists, Maps, and ref values require C#.",
      value: JSON.stringify(functionArguments),
      validateInput: (value) => {
        try {
          parseFunctionArguments(value);
          return undefined;
        } catch (error) {
          return error.message;
        }
      }
    });
    if (argumentText === undefined) return;
    functionArguments = parseFunctionArguments(argumentText);
  }

  let maxInstructions = configuration.get("runner.maxInstructions", 0);
  let ilBudgetMode = "off";
  if (selected.mode === "il" && cli) {
    // frog run has no IL instruction budget.
    maxInstructions = 0;
  } else if (selected.mode === "il") {
    const configuredBudgetMode = configuration.get("runner.ilBudgetMode", "off");
    const budgetModes = [
      {
        label: "Off",
        description: "Recommended performance default",
        detail: "Generates no IL counter, wrapper, or checks.",
        mode: "off"
      },
      {
        label: "Safe",
        description: "Low overhead, approximate count",
        detail: "Checks function entries and taken backward loop edges; protects loops and recursion.",
        mode: "safe"
      },
      {
        label: "Exact",
        description: "Deterministic VM-equivalent count",
        detail: "Counts every reachable Froglet opcode in basic-block batches with higher overhead.",
        mode: "exact"
      }
    ].sort((left, right) =>
      left.mode === configuredBudgetMode ? -1 : right.mode === configuredBudgetMode ? 1 : 0
    );
    const selectedBudget = await vscode.window.showQuickPick(budgetModes, {
      title: "IL Instruction Budget",
      placeHolder: "Off is recommended unless runaway-code protection or deterministic accounting is needed."
    });
    if (!selectedBudget) return;
    ilBudgetMode = selectedBudget.mode;
    if (ilBudgetMode === "off") {
      maxInstructions = 0;
    } else {
      const limit = await vscode.window.showInputBox({
        title: `${selectedBudget.label} IL Instruction Limit`,
        prompt: ilBudgetMode === "safe"
          ? "Positive approximate limit; resets for each root invocation."
          : "Positive deterministic Froglet-opcode limit; resets for each root invocation.",
        value: Number(maxInstructions) > 0 ? String(maxInstructions) : "",
        validateInput: (value) => /^[1-9]\d*$/u.test(value.trim())
          ? undefined
          : "Enter a positive instruction count."
      });
      if (limit === undefined) return;
      maxInstructions = limit.trim();
    }
  }

  const selection = {
    entryFile: document.uri.fsPath,
    mode: selected.mode,
    functionName,
    eventName,
    rootFile,
    arguments: functionArguments,
    budgetMode: selected.mode === "il" && ilBudgetMode !== "off" ? ilBudgetMode : undefined,
    maxInstructions
  };
  let execution;
  try {
    if (cli) {
      // The CLI's own arguments (a .dll, or dotnet run's) come before `run`.
      const frog = buildFrogArguments({ ...selection, startupFile });
      if (selected.mode === "il" && await selfHostedCli(cli, frog.cwd)) {
        throw new Error("Typed IL requires Core or a legacy .NET CLI.");
      }
      execution = new vscode.ProcessExecution(cli.command, [...cli.args, ...frog.args], { cwd: frog.cwd });
    } else {
      const argumentsList = buildRunnerArguments({
        ...selection,
        coreProject,
        width: configuration.get("runner.width", 0),
        height: configuration.get("runner.height", 0),
        title: configuration.get("runner.title", "")
      });
      execution = new vscode.ProcessExecution("dotnet", argumentsList, { cwd: path.dirname(path.dirname(coreProject)) });
    }
  } catch (error) {
    await vscode.window.showErrorMessage(error.message);
    return;
  }
  const backend = backendStatus(selected.mode, functionName, ilBudgetMode, maxInstructions, eventName).label;
  const backendLabel = cli ? `${selected.mode === "il" ? "IL" : "VM"} · frog` : backend;
  const task = new vscode.Task(
    {
      type: "froglet",
      mode: selected.mode,
      functionName: functionName.trim(),
      eventName: eventName.trim(),
      rootFile,
      budgetMode: ilBudgetMode,
      entryFile: document.uri.fsPath
    },
    workspaceFolder ?? vscode.TaskScope.Workspace,
    `Run ${path.basename(document.uri.fsPath)} (${backendLabel})`,
    "Froglet",
    execution,
    []
  );
  task.presentationOptions = {
    reveal: vscode.TaskRevealKind.Always,
    panel: vscode.TaskPanelKind.Dedicated,
    focus: true,
    clear: false
  };
  await vscode.tasks.executeTask(task);
}











/**
 * Runs a file natively (`frog run --native`) or builds it for the web, through the Froglet CLI even where the engine's
 * Core runs the VM and IL modes: only frog has those backends. The task's terminal is a real terminal, so frog's own
 * loader shows the C build's progress there, and the build goes on while the editor is used.
 */
async function runOnFrogBackend(context, document, workspaceFolder, runner, selected, isProjectManifest) {
  let cli = runner.kind === "cli" ? runner : undefined;
  if (!cli) {
    const workspacePath = workspaceFolder?.uri.fsPath ?? path.dirname(document.uri.fsPath);
    const configured = trust.pathSetting("cli.path", document.uri);
    const find = (trusted) => resolveCli(document.uri.fsPath, workspaceFolder?.uri.fsPath, configured, process.env,
      lspClient.readLoginShellPath, { trusted });
    cli = find(vscode.workspace.isTrusted);
    if (cli.command && cli.folderChosen &&
        !(await trust.consentToFolderChoice(context, workspacePath, cli, "the Froglet CLI"))) {
      cli = find(false);
    }
    if (!cli.command) {
      await vscode.window.showErrorMessage(missingRunnerMessage(cli));
      return;
    }
  }
  let startupFile = "";
  if (isProjectManifest) {
    const interfaces = await loadInterfaceIndex(document, path.dirname(document.uri.fsPath), context);
    const registered = new Set(interfaces.modulesByName.keys());
    for (const symbol of interfaces.allFunctions()) registered.add(symbol.module);
    startupFile = parseProjectManifest(document.getText(), document.uri.fsPath, registered).startup?.path ?? "";
  }
  let frog;
  try {
    frog = buildFrogBackendArguments({
      selfHosted: selected.mode === "native" && await selfHostedCli(cli, path.dirname(document.uri.fsPath)),
      entryFile: document.uri.fsPath,
      backend: selected.mode,
      profile: selected.profile,
      startupFile
    });
  } catch (error) {
    await vscode.window.showErrorMessage(error.message);
    return;
  }
  const label = selected.mode === "web" ? "web" : `native${selected.profile === "dev" ? ", dev" : ""}`;
  const task = new vscode.Task(
    { type: "froglet", mode: selected.mode, profile: selected.profile ?? "", entryFile: document.uri.fsPath },
    workspaceFolder ?? vscode.TaskScope.Workspace,
    `${selected.mode === "web" ? "Build" : "Run"} ${path.basename(document.uri.fsPath)} (${label} · frog)`,
    "Froglet",
    new vscode.ProcessExecution(cli.command, [...cli.args, ...frog.args], { cwd: frog.cwd }),
    []
  );
  task.presentationOptions = {
    reveal: vscode.TaskRevealKind.Always,
    panel: vscode.TaskPanelKind.Dedicated,
    focus: true,
    clear: false
  };
  await vscode.tasks.executeTask(task);
}

async function loadModuleIndex(document, context) {
  const rootPath = moduleRootPath(document);
  const uris = await vscode.workspace.findFiles(
    new vscode.RelativePattern(rootPath, "**/*.flet"),
    "**/{.git,bin,obj,node_modules}/**"
  );
  const openDocuments = new Map(vscode.workspace.textDocuments
    .filter((candidate) => candidate.uri.scheme === "file" && candidate.languageId === "froglet")
    .map((candidate) => [path.resolve(candidate.uri.fsPath), candidate.getText()]));
  const files = await Promise.all(uris.map(async (uri) => ({
    path: uri.fsPath,
    source: openDocuments.get(path.resolve(uri.fsPath)) ??
      Buffer.from(await vscode.workspace.fs.readFile(uri)).toString("utf8")
  })));
  if (!files.some((file) => path.resolve(file.path) === path.resolve(document.uri.fsPath))) {
    files.push({ path: document.uri.fsPath, source: document.getText() });
  }
  const interfaceIndex = await loadInterfaceIndex(document, rootPath, context);
  const projectManifest = await discoverProjectManifest(projectEntryDirectory(document), interfaceIndex);
  const moduleIndex = createModuleIndex(files, rootPath, interfaceIndex.allFunctions(), projectManifest,
    projectManifest?.featureManifests ?? [], interfaceIndex);
  return moduleIndex;
}



async function discoverProjectManifest(entryDirectory, interfaceIndex) {
  const registered = new Set(interfaceIndex.modulesByName.keys());
  for (const symbol of interfaceIndex.allFunctions()) registered.add(symbol.module);
  let directory = path.resolve(entryDirectory);
  while (true) {
    // project.pad, else its legacy name while it is read.
    let manifestPath = path.join(directory, language.modules.projectManifest.fileName);
    try {
      await fs.access(manifestPath);
    } catch {
      manifestPath = path.join(directory, language.modules.projectManifest.legacyFileName);
    }
    try {
      const source = await fs.readFile(manifestPath, "utf8");
      const projectFiles = await fs.readdir(directory, { recursive: true, withFileTypes: true });
      const files = [];
      for (const entry of projectFiles) {
        if (!entry.isFile() || !entry.name.toLowerCase().endsWith(".flet")) continue;
        const parentDirectory = entry.parentPath ?? entry.path ?? directory;
        const relative = path.relative(directory, parentDirectory);
        const sourcePath = path.join(directory, relative, entry.name);
        try {
          files.push({ path: sourcePath, source: await fs.readFile(sourcePath, "utf8") });
        } catch {
          // The manifest itself remains useful even when one source file disappears during a refresh.
        }
      }
      const manifest = parseProjectManifest(source, manifestPath, registered, { files, interfaceIndex });
      const configured = vscode.workspace.getConfiguration("froglet").get("featureManifests", []);
      manifest.featureManifests = (Array.isArray(configured) ? configured : [])
        .map(parseFeatureManifest).filter(Boolean);
      return manifest;
    } catch (error) {
      if (error?.code !== "ENOENT") {
        return {
          path: manifestPath,
          source: "",
          autoIncludes: [],
          diagnostics: [{
            path: manifestPath,
            source: " ",
            code: "FLET1503",
            start: 0,
            end: 1,
            message: "Project manifest cannot be read."
          }]
        };
      }
    }
    const parent = path.dirname(directory);
    if (parent === directory) break;
    directory = parent;
  }
  return {
    autoIncludes: language.modules.projectManifest.defaultAutoIncludes,
    featureAuthorizations: [],
    featureManifests: [],
    diagnostics: []
  };
}

async function publishProjectDiagnostics(document, collection, context) {
  const interfaces = await loadInterfaceIndex(document, path.dirname(document.uri.fsPath), context);
  const registered = new Set(interfaces.modulesByName.keys());
  for (const symbol of interfaces.allFunctions()) registered.add(symbol.module);
  const files = await startupSourceFiles(document);
  const manifest = parseProjectManifest(document.getText(), document.uri.fsPath, registered, {
    files,
    interfaceIndex: interfaces
  });
  collection.set(document.uri, manifest.diagnostics.map((entry) => {
    const item = new vscode.Diagnostic(
      rangeFor(document.getText(), entry.start, entry.end),
      entry.message,
      vscode.DiagnosticSeverity.Error
    );
    item.code = entry.code;
    item.source = "Froglet";
    return item;
  }));
}

async function loadInterfaceIndex(document, rootPath, context) {
  const workspaceFolder = vscode.workspace.getWorkspaceFolder(document.uri);
  const interfaceRoot = workspaceFolder?.uri.fsPath ?? rootPath;
  const discovered = await vscode.workspace.findFiles(
    new vscode.RelativePattern(interfaceRoot, "**/*.fleti"),
    "**/{.git,bin,obj,node_modules}/**"
  );
  const generated = await vscode.workspace.findFiles(
    new vscode.RelativePattern(interfaceRoot, "**/obj/Froglet/interfaces/*.fleti"),
    "**/{.git,bin,node_modules}/**"
  );
  const configuredPaths = vscode.workspace
    .getConfiguration("froglet", document.uri)
    .get("interfacePaths", []);
  const configuredUris = configuredPaths.map((configuredPath) => vscode.Uri.file(
    path.isAbsolute(configuredPath)
      ? configuredPath
      : path.resolve(workspaceFolder?.uri.fsPath ?? rootPath, configuredPath)
  ));
  const packagedUris = (language.interfaces?.modules ?? []).map((entry) =>
    vscode.Uri.file(path.join(context.extensionPath, "interfaces", entry.fileName))
  );
  const canonicalUris = workspaceFolder
    ? (language.interfaces?.modules ?? []).filter((entry) => entry.sourcePath).map((entry) =>
      vscode.Uri.file(path.resolve(workspaceFolder.uri.fsPath, entry.sourcePath))
    )
    : [];
  const openDocuments = new Map(vscode.workspace.textDocuments
    .filter((candidate) => candidate.uri.scheme === "file" && candidate.languageId === "froglet-interface")
    .map((candidate) => [path.resolve(candidate.uri.fsPath), candidate.getText()]));
  const candidates = [
    ...packagedUris.map((uri) => ({ uri, priority: 1 })),
    ...canonicalUris.map((uri) => ({ uri, priority: 2 })),
    ...discovered.map((uri) => ({ uri, priority: 3 })),
    ...generated.map((uri) => ({ uri, priority: 4 })),
    ...configuredUris.map((uri) => ({ uri, priority: 5 }))
  ];
  const unique = new Map(candidates.map((candidate) => [path.resolve(candidate.uri.fsPath), candidate]));
  const files = [];
  for (const candidate of unique.values()) {
    try {
      files.push({
        path: candidate.uri.fsPath,
        source: openDocuments.get(path.resolve(candidate.uri.fsPath)) ??
          Buffer.from(await vscode.workspace.fs.readFile(candidate.uri)).toString("utf8"),
        priority: candidate.priority
      });
    } catch {
      // Missing configured or packaged declarations fall back to generated descriptors.
    }
  }
  return createInterfaceIndex(files);
}

function moduleRootPath(document) {
  const workspaceFolder = vscode.workspace.getWorkspaceFolder(document.uri);
  const fallbackRoot = workspaceFolder?.uri.fsPath ?? path.dirname(document.uri.fsPath);
  const configuredEntry = vscode.workspace
    .getConfiguration("froglet", document.uri)
    .get("entryFile", "")
    .trim();
  if (!configuredEntry) {
    return findConventionalEntryRoot(document.uri.fsPath, fallbackRoot, fsSync.existsSync);
  }
  const entryPath = path.isAbsolute(configuredEntry)
    ? configuredEntry
    : path.resolve(fallbackRoot, configuredEntry);
  return path.dirname(entryPath);
}

function projectEntryDirectory(document) {
  const workspaceFolder = vscode.workspace.getWorkspaceFolder(document.uri);
  const configuredEntry = vscode.workspace
    .getConfiguration("froglet", document.uri)
    .get("entryFile", "")
    .trim();
  if (!configuredEntry) return moduleRootPath(document);
  const entryPath = path.isAbsolute(configuredEntry)
    ? configuredEntry
    : path.resolve(workspaceFolder?.uri.fsPath ?? path.dirname(document.uri.fsPath), configuredEntry);
  return path.dirname(entryPath);
}




function rangeFor(source, start, end) {
  return new vscode.Range(positionFor(source, start), positionFor(source, end));
}

function positionFor(source, offset) {
  const before = source.slice(0, offset);
  const lines = before.split(/\r\n|\r|\n/u);
  return new vscode.Position(lines.length - 1, lines.at(-1).length);
}









function completion(label, kind, detail, documentation) {
  const item = new vscode.CompletionItem(label, kind);
  item.detail = detail;
  if (documentation) {
    item.documentation = new vscode.MarkdownString(documentation);
  }
  return item;
}

async function deactivate() {
  await Promise.all([lspClient.stop(), pondPreview?.dispose()]);
}

module.exports = {
  activate,
  deactivate,
  serverOwns
};
