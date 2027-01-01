"use strict";

const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const vm = require("node:vm");
const { createRequire } = require("node:module");

function fixture(version, discover = false, documents = null, stopFails = false, root = null) {
  const file = require.resolve("../src/froglet-lsp-client");
  const local = createRequire(file);
  const state = { active: 0, peak: 0, warnings: [], logs: [], starts: 0, modes: [], watched: [], listeners: new Set() };
  state.claims = uri => uri.endsWith(".loot");
  const roots = Array.isArray(root) ? root : root ? [root] : [];
  class Client {
    constructor(_id, _name, _server, options) { state.selector = options.documentSelector; }
    async start() {
      state.starts++;
      state.peak = Math.max(state.peak, ++state.active);
      await new Promise(setImmediate);
      this.initializeResult = { serverInfo: { version }, capabilities: { experimental: { frogletLanguages: discover, frogletDocumentLanguage: !!documents } } };
    }
    async stop() {
      state.active--;
      if (stopFails) throw new Error("Stopping the server timed out");
    }
    async sendRequest(method, request) {
      if (method === "froglet/documentLanguage") return { workbench: state.claims(request.uri) };
      return { languages: [{ editorLanguage: "project-loot", analyzer: "workbench", match: { patterns: ["items/*.loot"] } }] };
    }
  }
  function listen(callback) {
    state.listeners.add(callback);
    return { dispose: () => state.listeners.delete(callback) };
  }
  const mocks = {
    vscode: {
      RelativePattern: class {
        constructor(folder, pattern) { this.base = folder.uri.fsPath; this.pattern = pattern; }
      },
      languages: { setTextDocumentLanguage: (document, id) => {
        state.modes.push([document.uri.fsPath, id]);
        document.languageId = id;
        return document;
      } },
      workspace: { textDocuments: documents, onDidOpenTextDocument: listen,
        onDidSaveTextDocument: callback => { state.save = callback; return listen(callback); },
        workspaceFolders: roots.map(fsPath => ({ uri: { scheme: "file", fsPath } })),
        getWorkspaceFolder: uri => roots.find(folder => uri.fsPath.startsWith(folder + "/")),
        isTrusted: true, getConfiguration: () => ({ get: (_, value) => value }),
        createFileSystemWatcher: (glob) => { state.watched.push(glob); return { dispose() {} }; } },
      window: { showWarningMessage: message => state.warnings.push(message) },
    },
    "vscode-languageclient/node": { LanguageClient: Client, TransportKind: { stdio: 0 } },
    "./froglet-lsp-resolve": { ...local("./froglet-lsp-resolve"),
      resolveServer: () => ({ command: "fake-server", args: [], ignored: [] }), launchProblem: () => null },
    "./froglet-trust": { pathSetting: () => ({}) },
    "./froglet-contracts": { clientOptions: () => ({ documentSelector: [] }), register: () => async () => {} },
  };
  const mod = { exports: {} };
  vm.runInNewContext(fs.readFileSync(file, "utf8"), {
    module: mod, require: id => mocks[id] ?? local(id), process: { ...process, platform: "win32", cwd: process.cwd },
  });
  const memory = new Map();
  const context = { subscriptions: [], workspaceState: {
    get: (key, fallback) => memory.get(key) ?? fallback, update: (key, value) => memory.set(key, value),
  } };
  return { api: mod.exports, args: [context, { appendLine: line => state.logs.push(line) }], state };
}

test("restart during activation leaves one provider and reads its own handshake", async () => {
  const { api, args, state } = fixture("0.2.0");
  await Promise.all([api.start(...args), api.restart(...args)]);
  assert.equal(state.peak, 1);
  assert.equal(state.active, 1);
  assert.deepEqual(state.warnings, []);
  await api.stop();
  assert.equal(state.active, 0);
});

test("discovery can replace the selector for servers without documentLanguage", async () => {
  const { api, args, state } = fixture("0.2.0", true, null, false, "/game");
  await api.start(...args);
  assert.equal(state.starts, 2);
  assert.equal(state.peak, 1);
  const scoped = state.selector.find(filter => filter.pattern?.base === "/game");
  assert.equal(scoped.pattern.pattern, "items/*.[lL][oO][oO][tT]");
  await api.stop();
  assert.equal(state.active, 0);
});

test("project discovery changes only mapped plain text and disposes listeners", async () => {
  const doc = (file, languageId) => ({ languageId, uri: { scheme: "file", fsPath: file, toString: () => "file:///" + file } });
  const { api, args, state } = fixture("0.2.0", false, [
    doc("game/rewards.loot", "plaintext"), doc("game/custom.loot", "other"), doc("notes.txt", "plaintext"),
  ]);
  await api.start(...args);
  assert.deepEqual(state.modes, [["game/rewards.loot", "froglet-workbench"]]);
  assert.equal(state.listeners.size, 2);
  await api.stop();
  assert.equal(state.listeners.size, 0);
});

test("documentLanguage isolates nested and sibling projects and rechecks saved manifests", async () => {
  const doc = file => ({ languageId: "plaintext", uri: { scheme: "file", fsPath: file, toString: () => `file://${file}` } });
  const { api, args, state } = fixture("0.2.0", true, [
    doc("/game/items/rewards.loot"), doc("/game-copy/items/rewards.loot"), doc("/game/else.loot"),
    doc("/other/items/rewards.loot"), doc("/game/items/nested/rewards.loot"),
    { ...doc("/game/manual.loot"), languageId: "froglet-workbench" },
  ], false, ["/game", "/other"]);
  state.claims = uri => uri === "file:///game/items/rewards.loot" || uri.startsWith("file:///game-copy/");
  await api.start(...args);
  assert.equal(state.starts, 1);
  assert.ok(state.selector.every(filter => !filter.pattern));
  assert.deepEqual(state.modes, [["/game/items/rewards.loot", "froglet-workbench"]]);
  state.claims = uri => uri === "file:///game/else.loot";
  state.save(doc("/game/.froglet/languages/loot/language.json"));
  await new Promise(setImmediate);
  assert.deepEqual(state.modes.slice(1), [
    ["/game/items/rewards.loot", "plaintext"], ["/game/else.loot", "froglet-workbench"],
  ]);
  await api.stop();
});

test("the client watches the headers, pages and shaders a program names", async () => {
  const { api, args, state } = fixture("0.2.0");
  await api.start(...args);
  assert.equal(state.watched.length, 1);
  for (const extension of ["h", "c", "rs", "py", "java", "cs", "html", "css", "dew", "flet", "pad"]) {
    assert.match(state.watched[0], new RegExp(`[{,]${extension}[,}]`, "u"));
  }
  await api.stop();
});

test("only known outdated versions trigger a warning", async () => {
  for (const version of [undefined, "unknown", "0.0.0", "0.0.1", "0.0.9", "0.1.0", "0.2.0"]) {
    const { api, args, state } = fixture(version);
    await api.start(...args);
    assert.equal(state.warnings.length, Number(version === "0.0.0"));
    await api.stop();
  }
});

test("a restart starts the new server when the old one does not stop in time", async () => {
  const { api, args, state } = fixture("0.2.0", false, null, true);
  await api.start(...args);
  const restarted = await api.restart(...args);
  assert.ok(restarted, "the restart returns the new client");
  assert.equal(api.current(), restarted);
  assert.equal(state.starts, 2);
  assert.equal(state.active, 1);
  assert.ok(state.logs.some(line => line.includes("did not stop cleanly")), state.logs.join("\n"));
  await api.stop();
  assert.equal(api.current(), null);
});
