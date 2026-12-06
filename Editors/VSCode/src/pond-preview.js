"use strict";

// Pond: Open Graph to the Side. One webview panel per window, beside the editor, showing Tadpole (pond's graph) for
// the project of the active file: by default the wires of that file, following the cursor; the page's view picker
// offers the module, the project map and the symbol under the cursor. A click on a node opens its file and line.
//
// The panel's document is a small shell (shellHtml below): an iframe of `pond view --serve`'s page on 127.0.0.1,
// reached through asExternalUri (so Remote-SSH and WSL work), under a CSP that allows nothing else. The shell relays
// the protocol's messages (Editors/PondEmbed/protocol-v1) between the page and this file, which checks every one
// (src/pond-protocol.js) and never runs a command or opens a URL because of one. pond itself starts only in a trusted
// folder (src/pond-server.js says why).

const crypto = require("crypto");
const os = require("os");
const path = require("path");
const vscode = require("vscode");

const lspClient = require("./froglet-lsp-client");
const protocol = require("./pond-protocol");
const pond = require("./pond-server");
const trust = require("./froglet-trust");

const VIEW_KEY = "froglet.pond.view";
const FOLLOW_DELAY_MS = 150;
/** Servers outlive a closed panel this long, so reopening it is instant. */
const IDLE_STOP_MS = 5 * 60 * 1000;
/** Messages from the page beyond this many a second are dropped. */
const PAGE_MESSAGES_PER_SECOND = 30;

/**
 * The shell's HTML. Everything the page may be is named in its CSP: its scripts and styles carry a nonce, and the only
 * frame allowed is pond's origin as the editor reaches it. The token goes in the iframe URL's fragment, never to the
 * server in a URL.
 * @param {{nonce: string, pageOrigin: string, pageUrl: string, token: string, title: string}} options
 */
function shellHtml({ nonce, pageOrigin, pageUrl, token, title }) {
  const data = (value) => JSON.stringify(value).replace(/</gu, "\\u003c");
  return `<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; frame-src ${pageOrigin}; script-src 'nonce-${nonce}'; style-src 'nonce-${nonce}';">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>${escapeHtml(title)}</title>
<style nonce="${nonce}">
  html, body { margin: 0; padding: 0; width: 100%; height: 100%; overflow: hidden; background: var(--vscode-editor-background); }
  iframe { border: 0; width: 100%; height: 100%; display: block; }
</style>
</head>
<body>
<iframe id="pond" title="${escapeHtml(title)}" sandbox="allow-scripts allow-same-origin"></iframe>
<script nonce="${nonce}">
(() => {
  const vscode = acquireVsCodeApi();
  const pageOrigin = ${data(pageOrigin)};
  const frame = document.getElementById("pond");
  frame.src = ${data(pageUrl)} + "?host=" + encodeURIComponent(window.location.origin) + "#token=" + ${data(token)};

  // The editor's colours, as this webview has them, for the page (another origin, which cannot see them).
  function readTheme() {
    const style = getComputedStyle(document.documentElement);
    const css = (name) => style.getPropertyValue(name).trim();
    const classes = document.body.classList;
    const kind = classes.contains("vscode-high-contrast-light") ? "hc-light"
      : classes.contains("vscode-high-contrast") ? "hc-dark"
      : classes.contains("vscode-light") ? "light" : "dark";
    vscode.postMessage({ theme: {
      kind,
      background: css("--vscode-editor-background"),
      foreground: css("--vscode-editor-foreground"),
      accent: css("--vscode-focusBorder") || css("--vscode-textLink-foreground"),
      border: css("--vscode-panel-border") || css("--vscode-editorWidget-border"),
      muted: css("--vscode-descriptionForeground"),
      font: css("--vscode-font-family"),
      fontSize: parseFloat(css("--vscode-font-size")) || 13,
    } });
  }
  new MutationObserver(readTheme).observe(document.body, { attributes: true, attributeFilter: ["class"] });

  window.addEventListener("message", (event) => {
    const data = event.data;
    if (event.source === frame.contentWindow) {
      // From the page: only its own origin, its runtime's envelope, a string payload.
      if (event.origin !== pageOrigin || !data || data.froglet !== "send" || data.channel !== "pond"
          || typeof data.payload !== "string") {
        return;
      }
      vscode.postMessage({ payload: data.payload });
      return;
    }
    // From the extension.
    if (data && typeof data.toPage === "string") {
      frame.contentWindow.postMessage({ froglet: "message", channel: "pond", payload: data.toPage }, pageOrigin);
    } else if (data && data.readTheme === true) {
      readTheme();
    }
  });
  readTheme();
})();
</script>
</body>
</html>`;
}

/**
 * A page of the panel's own when there is no graph to show: why, and a Retry button.
 * @param {{nonce: string, title: string, message: string}} options
 */
function statusHtml({ nonce, title, message }) {
  return `<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; script-src 'nonce-${nonce}'; style-src 'nonce-${nonce}';">
<title>${escapeHtml(title)}</title>
<style nonce="${nonce}">
  body { font-family: var(--vscode-font-family); font-size: var(--vscode-font-size); color: var(--vscode-foreground);
         background: var(--vscode-editor-background); padding: 2em; max-width: 40em; line-height: 1.5; }
  button { font: inherit; color: var(--vscode-button-foreground); background: var(--vscode-button-background);
           border: 0; padding: 0.4em 1em; cursor: pointer; }
  button:hover { background: var(--vscode-button-hoverBackground); }
</style>
</head>
<body>
<p>${escapeHtml(message)}</p>
<button id="retry">Retry</button>
<script nonce="${nonce}">
  const vscode = acquireVsCodeApi();
  document.getElementById("retry").addEventListener("click", () => vscode.postMessage({ retry: true }));
</script>
</body>
</html>`;
}

function escapeHtml(text) {
  return String(text).replace(/[&<>"']/gu, (c) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", "\"": "&quot;", "'": "&#39;" })[c]);
}

/** A CSS colour the webview gave, as #rrggbb(aa), or null. */
function hexColor(value) {
  const text = String(value || "").trim();
  if (/^#(?:[0-9a-fA-F]{3}|[0-9a-fA-F]{4}|[0-9a-fA-F]{6}|[0-9a-fA-F]{8})$/u.test(text)) {
    return text;
  }
  const rgb = /^rgba?\(\s*(\d{1,3})\s*,\s*(\d{1,3})\s*,\s*(\d{1,3})\s*(?:,\s*([\d.]+)\s*)?\)$/u.exec(text);
  if (!rgb) {
    return null;
  }
  const hex = (n) => Math.max(0, Math.min(255, Math.round(n))).toString(16).padStart(2, "0");
  const alpha = rgb[4] === undefined ? "" : hex(Number(rgb[4]) * 255);
  return `#${hex(rgb[1])}${hex(rgb[2])}${hex(rgb[3])}${alpha}`;
}

const FALLBACK_COLORS = {
  dark: { background: "#1e1e1e", foreground: "#cccccc", accent: "#0078d4", border: "#454545", muted: "#9d9d9d" },
  light: { background: "#ffffff", foreground: "#3b3b3b", accent: "#005fb8", border: "#e5e5e5", muted: "#717171" },
  "hc-dark": { background: "#000000", foreground: "#ffffff", accent: "#f38518", border: "#6fc3df", muted: "#ffffff" },
  "hc-light": { background: "#ffffff", foreground: "#292929", accent: "#006bbd", border: "#0f4a85", muted: "#292929" },
};

/**
 * The theme message from what the shell read; a colour it could not read takes the kind's default.
 * @param {Record<string, unknown>} read
 */
function themeMessage(read) {
  const kind = ["dark", "light", "hc-dark", "hc-light"].includes(read.kind) ? read.kind : "dark";
  const colors = {};
  for (const name of Object.keys(FALLBACK_COLORS.dark)) {
    colors[name] = hexColor(read[name]) ?? FALLBACK_COLORS[kind][name];
  }
  return protocol.theme(kind, colors, typeof read.font === "string" ? read.font.slice(0, 200) : undefined,
    typeof read.fontSize === "number" ? read.fontSize : undefined);
}

class PondPreview {
  /**
   * @param {vscode.ExtensionContext} context
   * @param {vscode.OutputChannel} output
   */
  constructor(context, output) {
    this.context = context;
    this.output = output;
    this.panel = null;
    this.root = null; // the project the panel shows
    this.server = null;
    this.ready = false;
    this.lastEditor = null;
    this.followTimer = null;
    this.idleTimer = null;
    this.pageBudget = { second: 0, count: 0 };
    this.pool = new pond.ServerPool((root) => this.startFor(root));
  }

  log(line) {
    this.output.appendLine(`pond: ${line}`);
  }

  workspaceFolders() {
    return (vscode.workspace.workspaceFolders ?? [])
      .filter((folder) => folder.uri.scheme === "file")
      .map((folder) => folder.uri.fsPath);
  }

  /** The active file's project, or the panel's current one when the active editor is not a file of any. */
  activeRoot() {
    const editor = vscode.window.activeTextEditor ?? this.lastEditor;
    const file = editor?.document.uri.scheme === "file" ? editor.document.uri.fsPath : null;
    return (file && pond.findProjectRoot(file, this.workspaceFolders())) ?? this.root
      ?? this.workspaceFolders()[0] ?? null;
  }

  /** Opens the panel beside the editor, or reveals it. */
  async open() {
    if (this.panel) {
      this.panel.reveal(undefined, true);
      return;
    }
    this.lastEditor = vscode.window.activeTextEditor ?? this.lastEditor;
    clearTimeout(this.idleTimer);
    this.panel = vscode.window.createWebviewPanel(
      "froglet.pondGraph",
      "Pond Graph",
      { viewColumn: vscode.ViewColumn.Beside, preserveFocus: true },
      { enableScripts: true, localResourceRoots: [], retainContextWhenHidden: true, enableCommandUris: false });
    this.panel.iconPath = vscode.Uri.joinPath(this.context.extensionUri, "icons", "frog_normal.png");
    this.panel.onDidDispose(() => {
      this.panel = null;
      this.root = null;
      this.server = null;
      this.ready = false;
      this.idleTimer = setTimeout(() => this.pool.stopAll(), IDLE_STOP_MS);
    });
    this.panel.webview.onDidReceiveMessage((message) => this.fromShell(message));
    await this.show(this.activeRoot());
  }

  /** Shows a project's graph in the panel, starting its server if needed. */
  async show(root) {
    if (!this.panel) {
      return;
    }
    this.root = root;
    this.server = null;
    this.ready = false;
    if (!root) {
      this.status("Open a folder with a Froglet project to see its graph.");
      return;
    }
    const name = path.basename(root);
    this.panel.title = `Pond: ${name}`;
    if (!vscode.workspace.isTrusted) {
      this.status("pond reads and compiles the project, so it starts only in a trusted folder. "
        + "Trust this folder (Manage Workspace Trust), and the graph appears.");
      trust.requireTrust("Showing pond's graph");
      return;
    }
    this.status(`Starting pond for ${name}...`, false);
    let server;
    try {
      server = await this.pool.get(root);
    } catch (error) {
      if (this.root === root) {
        this.failed(root, error);
      }
      return;
    }
    if (!this.panel || this.root !== root) {
      return;
    }
    // In Remote-SSH and WSL pond runs on the remote side: this is the address the webview reaches it at.
    const external = await vscode.env.asExternalUri(vscode.Uri.parse(`http://127.0.0.1:${server.port}/`));
    const pageOrigin = `${external.scheme}://${external.authority}`;
    const local = new URL(server.url);
    this.server = { ...server, pageOrigin };
    this.panel.webview.html = shellHtml({
      nonce: crypto.randomBytes(16).toString("base64"),
      pageOrigin,
      pageUrl: `${pageOrigin}${local.pathname}`,
      token: server.token,
      title: `Pond: ${name}`,
    });
  }

  status(message, retry = true) {
    if (!this.panel) {
      return;
    }
    const nonce = crypto.randomBytes(16).toString("base64");
    const html = statusHtml({ nonce, title: "Pond Graph", message });
    this.panel.webview.html = retry ? html : html.replace(/<button id="retry">Retry<\/button>/u, "");
  }

  /** A start that did not happen: said in the panel, and with ways out in a message. */
  failed(root, error) {
    this.log(`${error.code ?? "error"}: ${error.message}`);
    this.status(error.message);
    if (error.code === "not-found") {
      this.offerInstall(root, error.resolved);
    } else if (error.code === "native-consent") {
      vscode.window.showWarningMessage(
        `${error.message} frog asks once, in a terminal, before pond's native code runs.`,
        "Answer in a Terminal").then((choice) => {
        if (choice) {
          this.runInTerminal("pond: native code", error.pond.command, [...error.pond.args, "stats"], root);
        }
      });
    } else {
      vscode.window.showErrorMessage(`pond could not start: ${error.message}`, "Show Log").then((choice) => {
        if (choice) this.output.show(true);
      });
    }
  }

  offerInstall(root, resolved) {
    const declaredButUntrusted = resolved.declared && !vscode.workspace.isTrusted;
    const projectWay = resolved.declared
      ? (declaredButUntrusted ? " This project declares it: trust the folder to use `frog x pond`." : "")
      : " Or add it to this project (`frog add --tool frogengine.pond`); then `frog x pond` works here.";
    const buttons = resolved.frog ? ["Install pond", "Choose pond..."] : ["Choose pond..."];
    const install = resolved.frog ? "Install it with `frog tool install frogengine.pond`." : "Install frog, then pond.";
    vscode.window.showErrorMessage(`pond is not installed. ${install}${projectWay}`, ...buttons).then(async (choice) => {
      if (choice === "Install pond") {
        this.runInTerminal("Install pond", resolved.frog, ["tool", "install", pond.POND_PACKAGE], os.homedir());
      } else if (choice === "Choose pond...") {
        const picked = await vscode.window.showOpenDialog({ canSelectMany: false, openLabel: "Use This pond" });
        if (picked?.[0]) {
          await vscode.workspace.getConfiguration("froglet")
            .update("pond.path", picked[0].fsPath, vscode.ConfigurationTarget.Global);
          await this.retry();
        }
      }
    });
  }

  /**
   * Runs a program in a terminal the user sees and answers, without a shell (so nothing is quoted or typed), and
   * tries again when that terminal closes. Only fixed programs and words: frog, pond, `tool install`, `stats`.
   */
  runInTerminal(name, command, args, cwd) {
    const terminal = vscode.window.createTerminal({ name, shellPath: command, shellArgs: args, cwd });
    terminal.show();
    const closed = vscode.window.onDidCloseTerminal((which) => {
      if (which === terminal) {
        closed.dispose();
        this.retry();
      }
    });
    this.context.subscriptions.push(closed);
  }

  async retry() {
    if (this.panel) {
      await this.show(this.activeRoot());
    }
  }

  /** Finds pond for a project and starts its server; the error says what is missing. */
  async startFor(root) {
    const configured = trust.pathSetting("pond.path");
    const find = (trusted) => pond.resolvePond(root, configured, process.env, lspClient.readLoginShellPath(), { trusted });
    let resolved = find(vscode.workspace.isTrusted);
    if (resolved.found && resolved.folderChosen
        && !(await trust.consentToFolderChoice(this.context, root, resolved, "pond"))) {
      resolved = find(false);
    }
    for (const reason of resolved.ignored) {
      this.log(`not using ${reason}.`);
    }
    if (!resolved.found) {
      throw Object.assign(new Error("pond is not installed."), { code: "not-found", resolved });
    }
    this.log(`${resolved.command} ${[...resolved.args, ...pond.serveArguments(root)].join(" ")} (from the ${resolved.origin})`);
    try {
      return await pond.startServer(resolved, root, { log: (line) => this.log(line) });
    } catch (error) {
      error.pond = resolved;
      throw error;
    }
  }

  /** A message from the shell: the page's payload, the theme it read, or its Retry button. */
  fromShell(message) {
    if (!message || typeof message !== "object") {
      return;
    }
    if (message.retry === true) {
      this.retry();
    } else if (message.theme && typeof message.theme === "object") {
      if (this.ready) {
        this.toPage(themeMessage(message.theme));
      } else {
        this.lastTheme = message.theme;
      }
    } else if (typeof message.payload === "string") {
      this.fromPage(message.payload);
    }
  }

  /** A message from the page, checked before anything happens. */
  fromPage(payload) {
    const second = Math.floor(Date.now() / 1000);
    if (this.pageBudget.second !== second) {
      this.pageBudget = { second, count: 0 };
    }
    if (++this.pageBudget.count > PAGE_MESSAGES_PER_SECOND) {
      return;
    }
    const checked = protocol.check("page-to-host", payload);
    if (!checked.ok) {
      if (checked.reason === "unsupported-protocol") {
        vscode.window.showWarningMessage(
          "pond's page speaks another version of the editor protocol than this extension: update both.");
      }
      this.log(`refused a message from the page (${checked.reason}).`);
      return;
    }
    const message = checked.message;
    if (message.type === "ready") {
      this.ready = true;
      this.toPage(protocol.hello("vscode"));
      this.toPage(protocol.view(this.context.workspaceState.get(VIEW_KEY, protocol.DEFAULT_VIEW)));
      if (this.lastTheme) {
        this.toPage(themeMessage(this.lastTheme));
      }
      this.panel?.webview.postMessage({ readTheme: true });
      this.follow();
    } else if (!this.ready) {
      // Nothing before ready.
    } else if (message.type === "viewChanged") {
      this.context.workspaceState.update(VIEW_KEY, message.view);
    } else if (message.type === "open") {
      this.openFromPage(message);
    }
  }

  async openFromPage(message) {
    const target = this.root && pond.openTarget(this.root, message.file, this.workspaceFolders());
    if (!target) {
      this.log(`refused to open ${message.file}: not a file inside the project and the workspace.`);
      return;
    }
    const document = await vscode.workspace.openTextDocument(vscode.Uri.file(target));
    const line = Math.min(message.line, document.lineCount) - 1;
    const column = Math.max(0, (message.column ?? 1) - 1);
    const position = new vscode.Position(line, Math.min(column, document.lineAt(line).text.length));
    await vscode.window.showTextDocument(document, {
      viewColumn: this.lastEditor?.viewColumn ?? vscode.ViewColumn.One,
      selection: new vscode.Range(position, position),
      preserveFocus: false,
    });
  }

  toPage(message) {
    this.panel?.webview.postMessage({ toPage: JSON.stringify(message) });
  }

  /** The active editor changed, or its cursor moved: follow it, after a short pause. */
  scheduleFollow() {
    if (!this.panel) {
      return;
    }
    clearTimeout(this.followTimer);
    this.followTimer = setTimeout(() => this.follow(), FOLLOW_DELAY_MS);
  }

  async follow() {
    const editor = vscode.window.activeTextEditor;
    if (editor) {
      this.lastEditor = editor;
    }
    const document = this.lastEditor?.document;
    if (!this.panel || !document) {
      return;
    }
    if (document.uri.scheme === "file") {
      const root = pond.findProjectRoot(document.uri.fsPath, this.workspaceFolders());
      if (root && root !== this.root) {
        await this.show(root);
        return;
      }
    }
    if (!this.ready) {
      return;
    }
    const file = document.uri.scheme === "file" ? pond.projectPath(this.root, document.uri.fsPath) : null;
    const cursor = this.lastEditor.selection.active;
    this.toPage(protocol.follow(file, cursor.line + 1, cursor.character + 1));
  }

  async dispose() {
    clearTimeout(this.followTimer);
    clearTimeout(this.idleTimer);
    this.panel?.dispose();
    await this.pool.stopAll();
  }
}

/**
 * The command, the editor listeners, and the servers' end with the extension.
 * @param {vscode.ExtensionContext} context
 * @param {vscode.OutputChannel} output
 */
function register(context, output) {
  const preview = new PondPreview(context, output);
  context.subscriptions.push(
    vscode.commands.registerCommand("froglet.pond.openGraphToTheSide", () => preview.open()),
    vscode.window.onDidChangeActiveTextEditor(() => preview.scheduleFollow()),
    vscode.window.onDidChangeTextEditorSelection((event) => {
      if (event.textEditor === vscode.window.activeTextEditor) preview.scheduleFollow();
    }),
    vscode.window.onDidChangeActiveColorTheme(() => preview.panel?.webview.postMessage({ readTheme: true })),
    vscode.workspace.onDidGrantWorkspaceTrust(() => preview.retry()),
    { dispose: () => preview.dispose() });
  return preview;
}

module.exports = { register, shellHtml, statusHtml, hexColor, themeMessage, PondPreview };
