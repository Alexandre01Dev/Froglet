"use strict";

// The graph panel: the shell's CSP and escaping, the theme it sends, and what it does with each message from the page,
// with `vscode` replaced by a small stand-in (the panel's logic, not VS Code's).

const assert = require("node:assert/strict");
const fs = require("node:fs");
const Module = require("node:module");
const os = require("node:os");
const path = require("node:path");
const { test } = require("node:test");

/** A stand-in for the parts of `vscode` the panel uses; it records what the panel did. */
function fakeVscode() {
  const done = [];
  const state = new Map();
  const vscode = {
    done,
    workspace: {
      isTrusted: true,
      workspaceFolders: [],
      getConfiguration: () => ({ get: (key, fallback) => fallback, inspect: () => ({}), update: async () => {} }),
      openTextDocument: async (uri) => ({ uri, lineCount: 40, lineAt: () => ({ text: "    let price = 3" }) }),
      onDidGrantWorkspaceTrust: () => ({ dispose() {} }),
    },
    window: {
      activeTextEditor: undefined,
      showTextDocument: async (document, options) => done.push({ opened: document.uri.fsPath, options }),
      showWarningMessage: async (message) => done.push({ warning: message }),
      showErrorMessage: async (message) => done.push({ error: message }),
    },
    Uri: { file: (fsPath) => ({ fsPath, scheme: "file" }) },
    Position: class { constructor(line, character) { Object.assign(this, { line, character }); } },
    Range: class { constructor(start, end) { Object.assign(this, { start, end }); } },
    ViewColumn: { One: 1, Beside: -2 },
    ConfigurationTarget: { Global: 1 },
  };
  const context = { workspaceState: { get: (key, fallback) => state.get(key) ?? fallback, update: async (key, value) => state.set(key, value) } };
  return { vscode, context, state };
}

function loadPreview(vscode) {
  const load = Module._load;
  Module._load = function (request, parent, isMain) {
    return request === "vscode" ? vscode : load.call(this, request, parent, isMain);
  };
  try {
    for (const key of Object.keys(require.cache)) {
      if (/src[\\/](pond-preview|froglet-trust|froglet-lsp-client)\.js$/u.test(key)) delete require.cache[key];
    }
    return require("../src/pond-preview");
  } finally {
    Module._load = load;
  }
}

/** A panel whose webview records what it was sent. */
function panelWith(vscode, context, root) {
  const { PondPreview } = loadPreview(vscode);
  const preview = new PondPreview(context, { appendLine: (line) => vscode.done.push({ log: line }) });
  const sent = [];
  preview.panel = { webview: { postMessage: (message) => sent.push(message) }, dispose() {} };
  preview.root = root;
  return { preview, sent, toPage: () => sent.filter((m) => m.toPage).map((m) => JSON.parse(m.toPage)) };
}

const send = (preview, message) => preview.fromShell({ payload: JSON.stringify(message) });
const ready = { pond: 1, type: "ready", protocol: 1, views: ["file", "module", "map", "symbol"] };

test("the shell allows only pond's origin as a frame, and scripts and styles with its nonce", () => {
  const { shellHtml } = loadPreview(fakeVscode().vscode);
  const html = shellHtml({
    nonce: "N0nce", pageOrigin: "http://localhost:43210", pageUrl: "http://localhost:43210/embed",
    token: "AbCdEfGhIjKlMnOpQrStUv", title: "Pond: <game>",
  });
  const csp = /http-equiv="Content-Security-Policy" content="([^"]*)"/u.exec(html)[1];
  assert.equal(csp, "default-src 'none'; frame-src http://localhost:43210; script-src 'nonce-N0nce'; style-src 'nonce-N0nce';");
  assert.ok(!html.includes("<game>"), "the title is escaped");
  assert.ok(html.includes("Pond: &lt;game&gt;"));
  assert.match(html, /sandbox="allow-scripts allow-same-origin"/u);
  // Every script and style carries the nonce; the token goes only into the fragment.
  for (const tag of html.match(/<(script|style)\b[^>]*>/gu)) {
    assert.match(tag, /nonce="N0nce"/u);
  }
  assert.match(html, /"\?host=" \+ encodeURIComponent\(window\.location\.origin\) \+ "#token=" \+ "AbCdEfGhIjKlMnOpQrStUv"/u);
  // The shell keeps only messages from the iframe, from pond's origin, in the runtime's envelope.
  assert.match(html, /event\.source === frame\.contentWindow/u);
  assert.match(html, /event\.origin !== pageOrigin \|\| !data \|\| data\.froglet !== "send" \|\| data\.channel !== "pond"/u);
});

test("data written into the shell's script cannot close it", () => {
  const { shellHtml } = loadPreview(fakeVscode().vscode);
  const html = shellHtml({ nonce: "n", pageOrigin: "http://localhost:1", pageUrl: "http://localhost:1/</script><script>alert(1)</script>",
    token: "t", title: "x" });
  assert.equal(html.match(/<\/script>/gu).length, 1);
});

test("colours become hex colours, and one the webview could not give takes the theme kind's", () => {
  const { hexColor, themeMessage } = loadPreview(fakeVscode().vscode);
  assert.equal(hexColor("#1e1e1e"), "#1e1e1e");
  assert.equal(hexColor(" rgb(30, 30, 30) "), "#1e1e1e");
  assert.equal(hexColor("rgba(255,255,255,0.5)"), "#ffffff80");
  assert.equal(hexColor("red"), null);
  assert.equal(hexColor("#12345"), null);
  const message = themeMessage({ kind: "light", background: "#fff", foreground: "rgb(0,0,0)", accent: "", border: "x",
    muted: "#717171", font: "-apple-system, \"Segoe UI\"", fontSize: 13 });
  assert.deepEqual(message.colors, { background: "#fff", foreground: "#000000", accent: "#005fb8", border: "#e5e5e5", muted: "#717171" });
  assert.equal(message.kind, "light");
  assert.equal(message.fontSize, 13);
  assert.equal(themeMessage({ kind: "sepia" }).kind, "dark");
});

test("ready gets hello, the kept view and the cursor; nothing before ready is acted on", async () => {
  const { vscode, context, state } = fakeVscode();
  const root = fs.mkdtempSync(path.join(os.tmpdir(), "pond-panel-"));
  try {
    const { preview, toPage } = panelWith(vscode, context, root);
    vscode.workspace.workspaceFolders = [{ uri: { scheme: "file", fsPath: root } }];
    fs.writeFileSync(path.join(root, "main.flet"), "");
    vscode.window.activeTextEditor = {
      document: { uri: { scheme: "file", fsPath: path.join(root, "main.flet") } },
      selection: { active: { line: 4, character: 2 } },
      viewColumn: 1,
    };
    send(preview, { pond: 1, type: "open", file: "main.flet", line: 1 });
    send(preview, { pond: 1, type: "viewChanged", view: "map" });
    assert.equal(state.get("froglet.pond.view"), undefined, "nothing before ready");

    state.set("froglet.pond.view", "module");
    send(preview, ready);
    await new Promise((resolve) => setImmediate(resolve));
    assert.deepEqual(toPage(), [
      { pond: 1, type: "hello", protocol: 1, host: "vscode" },
      { pond: 1, type: "view", view: "module" },
      { pond: 1, type: "follow", file: "main.flet", line: 5, column: 3 },
    ]);
    send(preview, { pond: 1, type: "viewChanged", view: "map" });
    assert.equal(state.get("froglet.pond.view"), "map");
  } finally {
    fs.rmSync(root, { recursive: true, force: true });
  }
});

test("open goes to the file and line in the editor's column; outside the project it is refused", async () => {
  const { vscode, context } = fakeVscode();
  const workspace = fs.mkdtempSync(path.join(os.tmpdir(), "pond-open-"));
  try {
    const root = path.join(workspace, "game");
    fs.mkdirSync(path.join(root, "shop"), { recursive: true });
    fs.writeFileSync(path.join(root, "shop", "price.flet"), "");
    fs.writeFileSync(path.join(workspace, "secret.flet"), "");
    vscode.workspace.workspaceFolders = [{ uri: { scheme: "file", fsPath: workspace } }];
    const { preview } = panelWith(vscode, context, root);
    preview.lastEditor = { viewColumn: 2 };
    send(preview, ready);
    send(preview, { pond: 1, type: "open", file: "shop/price.flet", line: 12, column: 5 });
    send(preview, { pond: 1, type: "open", file: "../secret.flet", line: 1 });
    send(preview, { pond: 1, type: "open", file: "shop/missing.flet", line: 1 });
    await new Promise((resolve) => setTimeout(resolve, 20));
    const opened = vscode.done.filter((entry) => entry.opened);
    assert.equal(opened.length, 1);
    assert.equal(opened[0].opened, fs.realpathSync.native(path.join(root, "shop", "price.flet")));
    assert.equal(opened[0].options.selection.start.line, 11);
    assert.equal(opened[0].options.selection.start.character, 4);
    assert.equal(opened[0].options.viewColumn, 2);
    assert.ok(vscode.done.some((entry) => /refused a message from the page \(bad-path\)/u.test(entry.log ?? "")));
    assert.ok(vscode.done.some((entry) => /refused to open shop\/missing\.flet/u.test(entry.log ?? "")));
  } finally {
    fs.rmSync(workspace, { recursive: true, force: true });
  }
});

test("a page that speaks another protocol is told nothing, and the user is told why", () => {
  const { vscode, context } = fakeVscode();
  const { preview, toPage } = panelWith(vscode, context, os.tmpdir());
  send(preview, { ...ready, protocol: 2 });
  assert.deepEqual(toPage(), []);
  assert.ok(vscode.done.some((entry) => /another version of the editor protocol/u.test(entry.warning ?? "")));
});

test("a page that floods the editor is cut off for the rest of the second", () => {
  const { vscode, context, state } = fakeVscode();
  const { preview } = panelWith(vscode, context, os.tmpdir());
  send(preview, ready);
  for (let index = 0; index < 100; index++) {
    send(preview, { pond: 1, type: "viewChanged", view: `v${index}` });
  }
  const kept = state.get("froglet.pond.view");
  assert.ok(Number(kept.slice(1)) < 40, `kept ${kept}`);
});

test("a theme from the shell reaches the page only once the page is ready", () => {
  const { vscode, context } = fakeVscode();
  const { preview, toPage } = panelWith(vscode, context, os.tmpdir());
  const read = { kind: "dark", background: "#000", foreground: "#fff", accent: "#00f", border: "#ccc", muted: "#888" };
  preview.fromShell({ theme: read });
  assert.deepEqual(toPage(), []);
  send(preview, ready);
  assert.ok(toPage().some((message) => message.type === "theme" && message.colors.background === "#000"));
});
