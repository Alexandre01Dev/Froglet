"use strict";

// Native contracts the user does not own open read-only, as C# metadata and Python stubs do.
//
// Which contracts those are is the language server's decision (`froglet/contractAccess`): the first-party ones
// bundled beside it, everything under a project's obj/Froglet, rendered copies, installed packages' contracts.
// A .fleti that is a source file of the workspace stays editable. This module never reads a path itself.
//
// Two mechanisms, because VS Code offers no single one that covers every way a document is shown:
//  - Locations the server returns (Cmd/Ctrl-click, F12, peek, type definition, references) to a read-only contract
//    are rewritten to the `froglet-contract:` scheme, served by a read-only content provider from the file on disk.
//    The document is read-only from the first frame, in a full editor and in a peek view alike — VS Code's own
//    "Cannot edit in read-only editor". The URI converters map the scheme back to `file:` on the wire, so the
//    server still answers outline, definition and references inside it.
//  - A contract opened any other way (Explorer, Quick Open) is a `file:` document: when it becomes the active
//    editor, `workbench.action.files.setActiveEditorReadonlyInSession` makes it read-only. That command only acts
//    on the active editor, which is why it cannot be the whole answer: a peek view is never the active editor.

const vscode = require("vscode");

const SCHEME = "froglet-contract";
const ACCESS_METHOD = "froglet/contractAccess";

/** @type {Map<string, {uri: string, readOnly: boolean, owner: string, reason: string}>} */
const decisions = new Map();

function supportsAccess(client) {
  return client?.initializeResult?.capabilities?.experimental?.frogletContractAccess === true;
}

/** The `file:` URI behind a document, whichever scheme shows it. */
function asFile(uri) {
  return uri.scheme === SCHEME ? uri.with({ scheme: "file" }) : uri;
}

/** The read-only presentation of a contract file. */
function asContract(uri) {
  return uri.with({ scheme: SCHEME });
}

/**
 * The server's decision for each `file:` URI string; unknown (undefined) when the server cannot say.
 * Decisions depend on the path alone, so they are kept for the session.
 */
async function decide(client, uris) {
  const missing = [...new Set(uris.filter((uri) => !decisions.has(uri)))];
  if (missing.length > 0 && supportsAccess(client)) {
    try {
      const reply = await client.sendRequest(ACCESS_METHOD, { uris: missing });
      for (const entry of reply?.contracts ?? []) {
        decisions.set(entry.uri, entry);
      }
    } catch {
      // A server that cannot answer leaves the documents as they are rather than blocking navigation.
    }
  }
  return uris.map((uri) => decisions.get(uri));
}

function targetOf(item) {
  return item && (item.targetUri ?? item.uri);
}

/** Rewrites the read-only contracts among a provider's locations to the read-only scheme. */
async function presentReadOnly(client, result) {
  if (!result) {
    return result;
  }

  const list = Array.isArray(result) ? result : [result];
  const contracts = list
    .map(targetOf)
    .filter((uri) => uri && uri.scheme === "file" && uri.path.endsWith(".fleti"))
    .map((uri) => uri.toString());
  if (contracts.length === 0) {
    return result;
  }

  const answers = await decide(client, contracts);
  const readOnly = new Set(answers.filter((entry) => entry?.readOnly).map((entry) => entry.uri));
  const mapped = list.map((item) => {
    const target = targetOf(item);
    if (!target || !readOnly.has(target.toString())) {
      return item;
    }
    return item instanceof vscode.Location
      ? new vscode.Location(asContract(item.uri), item.range)
      : { ...item, targetUri: asContract(item.targetUri) };
  });

  return Array.isArray(result) ? mapped : mapped[0];
}

/** Client options that route read-only contracts through the provider. */
function clientOptions(getClient) {
  return {
    documentSelector: [{ scheme: SCHEME, language: "froglet-interface" }],
    uriConverters: {
      code2Protocol: (uri) => asFile(uri).toString(),
      protocol2Code: (value) => vscode.Uri.parse(value),
    },
    middleware: {
      provideDefinition: async (document, position, token, next) =>
        presentReadOnly(getClient(), await next(document, position, token)),
      provideTypeDefinition: async (document, position, token, next) =>
        presentReadOnly(getClient(), await next(document, position, token)),
      provideReferences: async (document, position, options, token, next) =>
        presentReadOnly(getClient(), await next(document, position, options, token)),
    },
  };
}

/**
 * Registers the read-only provider, the lock shown in the status bar, and the session read-only guard for contracts
 * opened as files. Returns a function that re-checks the active editor (call it once the server is up).
 * @param {vscode.ExtensionContext} context
 * @param {() => any} getClient
 */
function register(context, getClient) {
  context.subscriptions.push(vscode.workspace.registerTextDocumentContentProvider(SCHEME, {
    async provideTextDocumentContent(uri) {
      return Buffer.from(await vscode.workspace.fs.readFile(asFile(uri))).toString("utf8");
    },
  }));

  const lock = vscode.window.createStatusBarItem("froglet.contractAccess", vscode.StatusBarAlignment.Right, 100);
  lock.name = "Froglet contract access";
  lock.text = "$(lock) Read-only contract";
  context.subscriptions.push(lock);

  const guard = async (editor) => {
    const document = editor?.document;
    if (!document || document.languageId !== "froglet-interface" ||
        (document.uri.scheme !== "file" && document.uri.scheme !== SCHEME)) {
      lock.hide();
      return;
    }

    const [entry] = await decide(getClient(), [asFile(document.uri).toString()]);
    if (vscode.window.activeTextEditor !== editor) {
      return;
    }
    if (!entry?.readOnly) {
      lock.hide();
      return;
    }

    lock.tooltip = entry.reason;
    lock.show();
    if (document.uri.scheme === "file") {
      await vscode.commands.executeCommand("workbench.action.files.setActiveEditorReadonlyInSession");
    }
  };

  context.subscriptions.push(vscode.window.onDidChangeActiveTextEditor(guard));
  return () => guard(vscode.window.activeTextEditor);
}

module.exports = { SCHEME, ACCESS_METHOD, clientOptions, register, asFile, asContract };
