"use strict";

const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const vm = require("node:vm");
const { createRequire } = require("node:module");

function fixture(version, discover = false) {
  const file = require.resolve("../src/froglet-lsp-client");
  const local = createRequire(file);
  const state = { active: 0, peak: 0, warnings: [], logs: [], starts: 0 };
  class Client {
    async start() {
      state.starts++;
      state.peak = Math.max(state.peak, ++state.active);
      await new Promise(setImmediate);
      this.initializeResult = { serverInfo: { version }, capabilities: { experimental: { frogletLanguages: discover } } };
    }
    async stop() { state.active--; }
    async sendRequest() {
      return { languages: [{ editorLanguage: "project-loot", analyzer: "workbench", match: { extensions: [".loot"] } }] };
    }
  }
  const mocks = {
    vscode: {
      workspace: { isTrusted: true, getConfiguration: () => ({ get: (_, value) => value }),
        createFileSystemWatcher: () => ({ dispose() {} }) },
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

test("discovery can replace the selector inside a start", async () => {
  const { api, args, state } = fixture("0.2.0", true);
  await api.start(...args);
  assert.equal(state.starts, 2);
  assert.equal(state.peak, 1);
  await api.stop();
  assert.equal(state.active, 0);
});

test("only known outdated versions trigger a warning", async () => {
  for (const version of [undefined, "unknown", "0.0.9", "0.1.0", "0.2.0"]) {
    const { api, args, state } = fixture(version);
    await api.start(...args);
    assert.equal(state.warnings.length, Number(version === "0.0.9"));
    await api.stop();
  }
});
