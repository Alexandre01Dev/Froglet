"use strict";

// Finding pond, starting `pond view --serve --json` (against test/fixtures/fake-pond), and where an `open` from the
// page may lead.

const assert = require("node:assert/strict");
const fs = require("node:fs");
const os = require("node:os");
const path = require("node:path");
const { test } = require("node:test");

const server = require("../src/pond-server");

const fakePond = path.join(__dirname, "fixtures", "fake-pond", "fake-pond.js");
const windows = process.platform === "win32";
const executable = (name) => name + (windows ? ".exe" : "");

function withFolder(prefix, body) {
  const folder = fs.mkdtempSync(path.join(os.tmpdir(), prefix));
  const done = () => fs.rmSync(folder, { recursive: true, force: true });
  let result;
  try {
    result = body(fs.realpathSync.native(folder));
  } catch (error) {
    done();
    throw error;
  }
  if (result && typeof result.then === "function") {
    return result.finally(done);
  }
  done();
  return result;
}

/** A fake pond started as `node fake-pond.js`, with FAKE_POND_MODE set for this start only. */
function fake(mode, extra = {}) {
  return {
    command: process.execPath,
    args: [fakePond],
    spawn: (command, args, options) => require("node:child_process").spawn(command, args, {
      ...options, env: { ...process.env, FAKE_POND_MODE: mode, ...extra },
    }),
  };
}

test("the project is the nearest folder with a project.pad, without leaving the workspace folder", () => {
  withFolder("pond-root-", (workspace) => {
    const game = path.join(workspace, "games", "frogger");
    fs.mkdirSync(path.join(game, "src"), { recursive: true });
    fs.writeFileSync(path.join(game, "project.pad"), "");
    fs.writeFileSync(path.join(path.dirname(workspace), path.basename(workspace) + "-outside.pad"), "");
    assert.equal(server.findProjectRoot(path.join(game, "src", "main.flet"), [workspace]), game);
    // No project.pad above the file in the workspace: the workspace folder.
    assert.equal(server.findProjectRoot(path.join(workspace, "loose.flet"), [workspace]), workspace);
    // A file outside every workspace folder belongs to none.
    assert.equal(server.findProjectRoot(path.join(os.tmpdir(), "x.flet"), [workspace]), null);
    fs.rmSync(path.join(path.dirname(workspace), path.basename(workspace) + "-outside.pad"));
  });
});

test("a project declares pond in project.pad's tools, or in frog.lock", () => {
  withFolder("pond-declared-", (root) => {
    assert.equal(server.declaresPond(root), false);
    fs.writeFileSync(path.join(root, "project.pad"), "name me.game\n// tools { frogengine.pond = \"^0.1\" }\n");
    assert.equal(server.declaresPond(root), false, "a comment declares nothing");
    fs.writeFileSync(path.join(root, "project.pad"), "name me.game\ntools {\n  frogengine.pond = \"^0.1\"\n}\n");
    assert.equal(server.declaresPond(root), true);
    fs.writeFileSync(path.join(root, "project.pad"), "name me.game\ntool frogengine.pond ^0.1\n");
    assert.equal(server.declaresPond(root), true);
    fs.writeFileSync(path.join(root, "project.pad"), "name me.game\n");
    fs.writeFileSync(path.join(root, "frog.lock"), JSON.stringify({ tools: { "frogengine.pond": { version: "0.1.0" } } }));
    assert.equal(server.declaresPond(root), true);
  });
});

test("pond is found in the language server's order, and what the folder chose is folder-chosen and trusted only", () => {
  withFolder("pond-find-", (bin) => withFolder("pond-project-", (project) => {
    const trusted = { trusted: true };
    assert.deepEqual(server.resolvePond(project, "", { PATH: "" }, "", trusted),
      { found: false, declared: false, frog: null, ignored: [] });

    fs.writeFileSync(path.join(bin, executable("frog")), "", { mode: 0o755 });
    fs.writeFileSync(path.join(project, "project.pad"), "tools { frogengine.pond = \"^0.1\" }\n");
    const viaFrog = server.resolvePond(project, "", { PATH: bin }, "", trusted);
    assert.equal(viaFrog.command, path.join(bin, executable("frog")));
    assert.deepEqual(viaFrog.args, ["x", "pond"]);
    assert.equal(viaFrog.folderChosen, true);
    const untrusted = server.resolvePond(project, "", { PATH: bin }, "", { trusted: false });
    assert.equal(untrusted.found, false);
    assert.equal(untrusted.declared, true);
    assert.match(untrusted.ignored.join("\n"), /frog x pond.*not trusted/u);

    fs.writeFileSync(path.join(bin, executable("pond")), "");
    const onPath = server.resolvePond(project, "", { PATH: bin }, "", trusted);
    assert.equal(onPath.command, path.join(bin, executable("pond")));
    assert.equal(onPath.folderChosen, false);
    assert.equal(server.resolvePond(project, "", { PATH: "" }, bin, trusted).origin, "PATH");

    assert.equal(server.resolvePond(project, "/opt/pond", { PATH: bin }, "", trusted).command, "/opt/pond");
    const folder = server.resolvePond(project, { user: "/opt/pond", workspace: "./evil" }, {}, "", { trusted: false });
    assert.equal(folder.command, "/opt/pond");
    assert.match(folder.ignored.join("\n"), /workspace setting froglet\.pond\.path \(\.\/evil\)/u);
    const chosen = server.resolvePond(project, { workspace: "./tools/pond" }, {}, "", trusted);
    assert.equal(chosen.folderChosen, true);
  }));
});

test("a server starts from home with the agreed arguments, and stops when its stdin closes", async () => {
  await withFolder("pond-serve-", async (project) => {
    const pond = fake("serve");
    const logs = [];
    const started = await server.startServer(pond, project, { spawn: pond.spawn, log: (line) => logs.push(line) });
    assert.match(started.url, new RegExp(`^http://127\\.0\\.0\\.1:${started.port}/embed#token=`, "u"));
    assert.equal(started.project, project);
    const args = JSON.parse(logs.find((line) => line.startsWith("ARGS ")).slice(5));
    assert.deepEqual(args, [fakePond, "view", "--serve", "--json", "--project", project].slice(1));

    const response = await fetch(`http://127.0.0.1:${started.port}/embed?host=${encodeURIComponent("vscode-webview://abc")}`);
    assert.equal(response.status, 200);
    const exited = new Promise((resolve) => started.process.once("exit", resolve));
    await server.stopServer(started.process, 10000);
    assert.equal(await exited, 0, "pond stopped on EOF, not killed");
  });
});

test("an error line becomes an error with pond's code, message and command", async () => {
  const pond = fake("error", { FAKE_POND_ERROR: "native-consent" });
  await assert.rejects(server.startServer(pond, os.tmpdir(), { spawn: pond.spawn }), (error) => {
    assert.equal(error.code, "native-consent");
    assert.equal(error.message, "fake pond: native-consent");
    assert.equal(error.command, "frog x pond view");
    return true;
  });
});

test("a line that is not the protocol, a pond that dies, one that says nothing, and one that cannot start", async () => {
  const garbage = fake("garbage");
  await assert.rejects(server.startServer(garbage, os.tmpdir(), { spawn: garbage.spawn }),
    (error) => error.code === "bad-line" && /not-json/u.test(error.message));
  const die = fake("die");
  await assert.rejects(server.startServer(die, os.tmpdir(), { spawn: die.spawn }),
    (error) => error.code === "exited" && /something broke/u.test(error.message));
  const silent = fake("silent");
  await assert.rejects(server.startServer(silent, os.tmpdir(), { spawn: silent.spawn, timeoutMs: 1500 }),
    (error) => error.code === "timeout");
  await assert.rejects(server.startServer({ command: path.join(os.tmpdir(), "no-such-pond-here"), args: [] }, os.tmpdir()),
    (error) => error.code === "spawn");
  await assert.rejects(server.startServer({ command: "C:\\tools\\pond.cmd", args: [] }, os.tmpdir()),
    (error) => error.code === "spawn" && /batch file/u.test(error.message));
});

test("the pool starts one server per project, tries again after a failure, and stops them all", async () => {
  let starts = 0;
  let fail = true;
  const pool = new server.ServerPool((root) => {
    starts++;
    if (fail) {
      return Promise.reject(new Error(`no pond for ${root}`));
    }
    const pond = fake("serve");
    return server.startServer(pond, root, { spawn: pond.spawn });
  });
  await assert.rejects(pool.get(os.tmpdir()));
  await new Promise((resolve) => setImmediate(resolve));
  fail = false;
  const first = await pool.get(os.tmpdir());
  const again = await pool.get(os.tmpdir());
  assert.equal(first, again);
  assert.equal(starts, 2);
  const exited = new Promise((resolve) => first.process.once("exit", resolve));
  await pool.stopAll();
  await exited;
  assert.equal(pool.servers.size, 0);
});

test("project paths are relative with /, and null outside the project", () => {
  const root = path.join(os.tmpdir(), "game");
  assert.equal(server.projectPath(root, path.join(root, "shop", "price.flet")), "shop/price.flet");
  assert.equal(server.projectPath(root, path.join(os.tmpdir(), "other", "x.flet")), null);
  assert.equal(server.projectPath(root, root), null);
});

test("an open from the page reaches only an existing file inside the project and the workspace", () => {
  withFolder("pond-open-", (workspace) => withFolder("pond-elsewhere-", (elsewhere) => {
    const project = path.join(workspace, "game");
    fs.mkdirSync(path.join(project, "shop"), { recursive: true });
    fs.writeFileSync(path.join(project, "shop", "price.flet"), "");
    fs.writeFileSync(path.join(workspace, "secret.flet"), "");
    fs.writeFileSync(path.join(elsewhere, "secret.flet"), "");

    assert.equal(server.openTarget(project, "shop/price.flet", [workspace]), path.join(project, "shop", "price.flet"));
    assert.equal(server.openTarget(project, "shop/missing.flet", [workspace]), null);
    assert.equal(server.openTarget(project, "shop", [workspace]), null, "a folder is not a file to open");
    assert.equal(server.openTarget(project, "../secret.flet", [workspace]), null);
    assert.equal(server.openTarget(project, "shop/price.flet", [elsewhere]), null, "the project is outside the workspace");

    // A link inside the project that leads out of it: refused once resolved.
    fs.symlinkSync(elsewhere, path.join(project, "linked"), "junction");
    assert.equal(server.openTarget(project, "linked/secret.flet", [workspace, elsewhere]), null);
  }));
});

test("askServer posts the request with the token to the loopback API and returns pond's ok", async () => {
  const http = require("node:http");
  const seen = [];
  const web = http.createServer((req, res) => {
    let body = "";
    req.on("data", (chunk) => { body += chunk; });
    req.on("end", () => {
      seen.push({ url: req.url, method: req.method, token: req.headers["x-pond-token"], host: req.headers.host, body: JSON.parse(body) });
      const request = JSON.parse(JSON.parse(body).payload);
      if (req.headers["x-pond-token"] !== "AbCdEfGhIjKlMnOpQrStUv") {
        res.writeHead(401);
        res.end("{}");
      } else if (request.op === "boom") {
        res.end(JSON.stringify({ channel: "api", payload: JSON.stringify({ id: 1, error: "usage: unknown op `boom`" }) }));
      } else if (request.op === "garbage") {
        res.end("not json");
      } else {
        res.end(JSON.stringify({ channel: "api", payload: JSON.stringify({ id: 1, ok: { page: true, op: request.op } }) }));
      }
    });
  });
  await new Promise((resolve) => web.listen(0, "127.0.0.1", resolve));
  const { port } = web.address();
  try {
    const good = { port, token: "AbCdEfGhIjKlMnOpQrStUv" };
    assert.deepEqual(await server.askServer(good, { op: "info" }), { page: true, op: "info" });
    assert.equal(seen[0].url, "/api/message");
    assert.equal(seen[0].method, "POST");
    assert.equal(seen[0].host, `127.0.0.1:${port}`);
    assert.deepEqual(JSON.parse(seen[0].body.payload), { id: 1, op: "info" });
    assert.equal(seen[0].body.channel, "api");
    await assert.rejects(server.askServer({ port, token: "wrong" }, { op: "info" }), (error) => error.code === "http" && /401/u.test(error.message));
    await assert.rejects(server.askServer(good, { op: "boom" }), (error) => error.code === "answer" && /unknown op/u.test(error.message));
    await assert.rejects(server.askServer(good, { op: "garbage" }), (error) => error.code === "answer");
  } finally {
    await new Promise((resolve) => web.close(resolve));
  }
  await assert.rejects(server.askServer({ port, token: "x" }, { op: "info" }), (error) => error.code === "unreachable");
});

test("askServer gives up on a server that does not answer", async () => {
  const net = require("node:net");
  const silent = net.createServer((socket) => socket.resume());
  await new Promise((resolve) => silent.listen(0, "127.0.0.1", resolve));
  try {
    await assert.rejects(server.askServer({ port: silent.address().port, token: "x" }, { op: "info" }, { timeoutMs: 100 }),
      (error) => error.code === "timeout");
  } finally {
    await new Promise((resolve) => silent.close(resolve));
  }
});

test("pond's version is the first line of `pond --version`, or null when it says nothing", async () => {
  assert.equal(await server.pondVersion({ command: process.execPath, args: ["-e", "console.log('pond 0.3.1\\nmore')", "--"] }), "pond 0.3.1");
  assert.equal(await server.pondVersion({ command: process.execPath, args: ["-e", "process.exit(2)", "--"] }), null);
  assert.equal(await server.pondVersion({ command: path.join(os.tmpdir(), "no-such-pond") + (windows ? ".exe" : ""), args: [] }), null);
  assert.equal(await server.pondVersion({ command: "C:\\x\\pond.cmd", args: [] }), null, "never a batch file");
  const calls = [];
  const execFile = (command, args, options, done) => { calls.push({ command, args, options }); done(null, "pond 1.2.3\n"); };
  assert.equal(await server.pondVersion({ command: "frog", args: ["x", "pond"] }, { execFile }), "pond 1.2.3");
  assert.deepEqual(calls[0].args, ["x", "pond", "--version"]);
  assert.equal(calls[0].options.shell, false);
});
