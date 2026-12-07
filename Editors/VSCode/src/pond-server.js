"use strict";

// Finding pond and running `pond view --serve --json`, one server per project, without depending on `vscode`.
//
// pond (the frogpkg tool frogengine.pond) understands a project's structure; `pond view --serve` serves Tadpole, its
// graph, on 127.0.0.1 for an editor to show beside the code (Editors/PondEmbed/protocol-v1/README.md). Starting it
// compiles the project, and `frog x pond` runs the version the project's lock pins, native code included: the client
// starts nothing in an untrusted folder, whichever pond it found (src/pond-preview.js), and the candidates the folder
// chose come back `folderChosen`, asked about once like the language server's.

const childProcess = require("child_process");
const fs = require("fs");
const http = require("http");
const os = require("os");
const path = require("path");

const lsp = require("./froglet-lsp-resolve");
const protocol = require("./pond-protocol");

/** The files that make a folder a Froglet project. */
const PROJECT_FILES = ["project.pad", "froglet.fletproj"];

/** The tool's package name. */
const POND_PACKAGE = "frogengine.pond";

/** How long the first line may take: the first start indexes the project. */
const START_TIMEOUT_MS = 120000;

function isFile(file) {
  try {
    return fs.statSync(file).isFile();
  } catch {
    return false;
  }
}

/** Whether `child` is `parent` or inside it, comparing paths as the platform does. */
function isInside(parent, child) {
  const relative = path.relative(parent, child);
  return relative === "" || (!relative.startsWith("..") && !path.isAbsolute(relative));
}

/**
 * The project a file belongs to: the nearest folder at or above it holding a project.pad (or froglet.fletproj),
 * without leaving its workspace folder; else that workspace folder. Null for a file outside every workspace folder.
 * @param {string} file
 * @param {string[]} workspaceFolders
 * @returns {string|null}
 */
function findProjectRoot(file, workspaceFolders) {
  const folder = workspaceFolders
    .filter((candidate) => isInside(candidate, file))
    .sort((a, b) => b.length - a.length)[0];
  if (!folder) {
    return null;
  }
  let directory = path.dirname(file);
  while (isInside(folder, directory)) {
    if (PROJECT_FILES.some((name) => isFile(path.join(directory, name)))) {
      return directory;
    }
    if (directory === folder) {
      break;
    }
    directory = path.dirname(directory);
  }
  return folder;
}

/**
 * Whether the project declares pond as a tool, so that `frog x pond` runs it: `tools { frogengine.pond = … }` or
 * `tool frogengine.pond …` in project.pad, or a `"tools"` entry in frog.lock.
 * @param {string} projectRoot
 */
function declaresPond(projectRoot) {
  try {
    const pad = fs.readFileSync(path.join(projectRoot, "project.pad"), "utf8")
      .replace(/\/\/[^\n]*/gu, "");
    if (/\btools\s*\{[^}]*\bfrogengine\.pond\b/u.test(pad) || /^\s*tool\s+frogengine\.pond\b/mu.test(pad)) {
      return true;
    }
  } catch {
    // No project.pad: perhaps a lock alone.
  }
  try {
    const lock = JSON.parse(fs.readFileSync(path.join(projectRoot, "frog.lock"), "utf8"));
    const tools = lock && lock.tools;
    return Boolean(tools && typeof tools === "object"
      && (Array.isArray(tools)
        ? tools.some((tool) => tool && (tool.name === POND_PACKAGE || tool.id === POND_PACKAGE))
        : Object.prototype.hasOwnProperty.call(tools, POND_PACKAGE)));
  } catch {
    return false;
  }
}

/**
 * Finds pond, in the language server's order: the folder's own setting (trusted folders only, folder-chosen), the
 * user's setting `froglet.pond.path`, `pond` on the PATH, then on the login shell's PATH, then `frog x pond` when the
 * project declares the tool (folder-chosen: the project's lock picks the version).
 *
 * @param {string} projectRoot
 * @param {string|{user?: string, workspace?: string}} configured `froglet.pond.path`
 * @param {Record<string, string|undefined>} environment
 * @param {string} loginPath
 * @param {{trusted?: boolean}} policy
 * @returns {{found: true, command: string, args: string[], origin: string, folderChosen: boolean, ignored: string[]}
 *   |{found: false, declared: boolean, frog: string|null, ignored: string[]}}
 */
function resolvePond(projectRoot, configured, environment, loginPath = "", policy = {}) {
  const trusted = policy.trusted === true;
  const { user, workspace } = lsp.settingValues(configured);
  const ignored = [];
  const found = (command, args, origin, folderChosen = false) =>
    ({ found: true, command, args, origin, folderChosen, ignored });

  if (workspace) {
    if (trusted) {
      return found(workspace, [], "workspace setting froglet.pond.path", true);
    }
    ignored.push(`the workspace setting froglet.pond.path (${workspace}): the folder is not trusted`);
  }
  if (user) {
    return found(user, [], "setting froglet.pond.path");
  }
  const onPath = lsp.findOnPath("pond", environment)
    ?? (loginPath ? lsp.findOnPath("pond", { PATH: loginPath }) : null);
  if (onPath) {
    return found(onPath, [], "PATH");
  }
  const declared = declaresPond(projectRoot);
  const frog = lsp.findOnPath("frog", environment)
    ?? (loginPath ? lsp.findOnPath("frog", { PATH: loginPath }) : null);
  if (declared && frog) {
    if (trusted) {
      return found(frog, ["x", "pond"], "project's tools (frog x pond)", true);
    }
    ignored.push("the project's pond (frog x pond): the folder is not trusted");
  }
  return { found: false, declared, frog, ignored };
}

/** The arguments that start a server for a project, after the command's own (`x pond` for frog). */
function serveArguments(projectRoot) {
  return ["view", "--serve", "--json", "--project", projectRoot];
}

/**
 * Starts `pond view --serve --json` and waits for its first line. The process runs from the home folder (never inside
 * the project), with its stdin kept open: pond stops when it reaches EOF, so it never outlives the editor.
 *
 * Resolves with the server ({url, port, token, project, process}); rejects with an Error carrying `code` (pond's
 * error code, or `bad-line`, `exited`, `timeout`, `spawn`), the `message` to show, and pond's `command` if it gave one.
 *
 * @param {{command: string, args: string[]}} pond
 * @param {string} projectRoot
 * @param {{spawn?: typeof childProcess.spawn, timeoutMs?: number, log?: (line: string) => void}} options
 */
function startServer(pond, projectRoot, options = {}) {
  const spawn = options.spawn ?? childProcess.spawn;
  const log = options.log ?? (() => {});
  const timeoutMs = options.timeoutMs ?? START_TIMEOUT_MS;
  const failure = (code, message, command) => Object.assign(new Error(message), { code, command });

  return new Promise((resolve, reject) => {
    // Never through a shell: the project's path is an argument, and a folder may be named `a&calc`. frog's tool
    // launchers are executables on every platform; a .cmd or .bat would need cmd.exe, so it is refused here.
    if (/\.(cmd|bat)$/iu.test(pond.command)) {
      reject(failure("spawn", `${pond.command} is a batch file; set froglet.pond.path to pond's executable.`));
      return;
    }
    let child;
    try {
      child = spawn(pond.command, [...pond.args, ...serveArguments(projectRoot)], {
        cwd: os.homedir(),
        stdio: ["pipe", "pipe", "pipe"],
        windowsHide: true,
        shell: false,
      });
    } catch (error) {
      reject(failure("spawn", `Could not start ${pond.command}: ${error.message}`));
      return;
    }

    let settled = false;
    let stdout = "";
    let stderr = "";
    const settle = (action) => {
      if (!settled) {
        settled = true;
        clearTimeout(timer);
        action();
      }
    };
    const timer = setTimeout(() => settle(() => {
      child.kill();
      reject(failure("timeout", `pond printed nothing for ${Math.round(timeoutMs / 1000)} s.`));
    }), timeoutMs);

    child.on("error", (error) => settle(() =>
      reject(failure("spawn", `Could not start ${pond.command}: ${error.message}`))));
    child.stderr.setEncoding("utf8");
    child.stderr.on("data", (text) => {
      stderr = (stderr + text).slice(-4000);
      for (const line of text.split(/\r?\n/u)) {
        if (line) log(line);
      }
    });
    child.stdout.setEncoding("utf8");
    child.stdout.on("data", (text) => {
      if (settled) {
        return;
      }
      stdout += text;
      const end = stdout.indexOf("\n");
      if (end < 0 && stdout.length <= 65536) {
        return;
      }
      const line = (end < 0 ? stdout : stdout.slice(0, end)).replace(/\r$/u, "");
      settle(() => {
        const checked = protocol.checkServeLine(line);
        if (!checked.ok) {
          child.kill();
          reject(failure("bad-line", `pond printed something this extension does not understand (${checked.reason}).`));
        } else if (checked.kind === "error") {
          reject(failure(checked.error, checked.message, checked.command));
        } else {
          resolve({ url: checked.url, port: checked.port, token: checked.token, project: checked.project, process: child });
        }
      });
    });
    child.on("exit", (code) => settle(() => reject(failure("exited",
      `pond stopped (exit code ${code}) before serving.${stderr.trim() ? ` ${stderr.trim().split(/\r?\n/u).pop()}` : ""}`))));
  });
}

/**
 * The version pond says it is (`pond --version`, its first line), or null when it says nothing in time. The same
 * command line as the server's, never through a shell.
 * @param {{command: string, args: string[]}} pond
 * @param {{execFile?: typeof childProcess.execFile, timeoutMs?: number}} options
 * @returns {Promise<string|null>}
 */
function pondVersion(pond, options = {}) {
  const execFile = options.execFile ?? childProcess.execFile;
  return new Promise((resolve) => {
    if (/\.(cmd|bat)$/iu.test(pond.command)) {
      resolve(null);
      return;
    }
    try {
      execFile(pond.command, [...pond.args, "--version"], {
        cwd: os.homedir(), timeout: options.timeoutMs ?? 8000, windowsHide: true, shell: false, maxBuffer: 65536,
      }, (error, stdout) => {
        const line = String(stdout ?? "").split(/\r?\n/u).find((text) => text.trim() !== "");
        resolve(error && !line ? null : (line ?? "").trim().slice(0, 200) || null);
      });
    } catch {
      resolve(null);
    }
  });
}

/**
 * One request to a running server, over its API: `POST /api/message` on 127.0.0.1 with the token, as the page does.
 * Resolves with pond's `ok` value (an object); rejects with an Error whose `code` is `http` (a status other than 200),
 * `unreachable`, `timeout` or `answer` (pond answered an error, or something that is not an answer) and whose message
 * says why. Nothing here comes from the page: the editor asks for its own use (the panel's title, whether the page is
 * installed).
 * @param {{port: number, token: string}} server
 * @param {Record<string, unknown>} request
 * @param {{timeoutMs?: number, http?: typeof http}} options
 * @returns {Promise<Record<string, unknown>>}
 */
function askServer(server, request, options = {}) {
  const client = options.http ?? http;
  const failure = (code, message) => Object.assign(new Error(message), { code });
  const body = JSON.stringify({ channel: "api", payload: JSON.stringify({ id: 1, ...request }) });
  return new Promise((resolve, reject) => {
    const req = client.request({
      host: "127.0.0.1",
      port: server.port,
      path: "/api/message",
      method: "POST",
      headers: { "Content-Type": "application/json", "Content-Length": Buffer.byteLength(body), "X-Pond-Token": server.token },
      timeout: options.timeoutMs ?? 4000,
    }, (res) => {
      let text = "";
      res.setEncoding("utf8");
      res.on("data", (chunk) => {
        text += chunk;
        if (text.length > 4 * 1024 * 1024) req.destroy(failure("answer", "pond's answer is too large."));
      });
      res.on("end", () => {
        if (res.statusCode !== 200) {
          reject(failure("http", `pond answered HTTP ${res.statusCode}.`));
          return;
        }
        try {
          const envelope = JSON.parse(text);
          const answer = JSON.parse(envelope.payload);
          if (answer && typeof answer === "object" && answer.ok && typeof answer.ok === "object") {
            resolve(answer.ok);
          } else {
            reject(failure("answer", `pond answered: ${typeof answer?.error === "string" ? answer.error : "no result"}`));
          }
        } catch {
          reject(failure("answer", "pond answered something that is not an answer."));
        }
      });
    });
    req.on("timeout", () => req.destroy(failure("timeout", "pond did not answer in time.")));
    req.on("error", (error) => reject(error.code === "timeout" || error.code === "answer" ? error
      : failure("unreachable", `pond could not be reached: ${error.message}`)));
    req.end(body);
  });
}

/**
 * Stops a server: closes its stdin (pond stops at EOF), then kills it if it is still there after a grace period.
 * @param {import("child_process").ChildProcess} child
 * @param {number} graceMs
 */
function stopServer(child, graceMs = 2000) {
  if (!child || child.exitCode !== null || child.signalCode !== null) {
    return Promise.resolve();
  }
  return new Promise((resolve) => {
    const timer = setTimeout(() => {
      child.kill();
      resolve();
    }, graceMs);
    child.once("exit", () => {
      clearTimeout(timer);
      resolve();
    });
    try {
      child.stdin.end();
    } catch {
      child.kill();
    }
  });
}

/**
 * The servers, one per project root, started on first use. A start that failed is forgotten, so the next request
 * tries again (after the user installed pond or answered frog's question).
 */
class ServerPool {
  /** @param {(root: string) => Promise<{process: import("child_process").ChildProcess}>} start */
  constructor(start) {
    this.start = start;
    this.servers = new Map();
  }

  /** @param {string} root */
  get(root) {
    let server = this.servers.get(root);
    if (!server) {
      server = this.start(root);
      this.servers.set(root, server);
      server.then((started) => {
        started.process.once("exit", () => {
          if (this.servers.get(root) === server) this.servers.delete(root);
        });
      }, () => {
        if (this.servers.get(root) === server) this.servers.delete(root);
      });
    }
    return server;
  }

  /** Stops every server. */
  async stopAll() {
    const servers = [...this.servers.values()];
    this.servers.clear();
    await Promise.all(servers.map((server) => server.then((started) => stopServer(started.process), () => {})));
  }
}

/**
 * The project-relative `/` path of a file, or null when it is outside the project.
 * @param {string} projectRoot
 * @param {string} file
 */
function projectPath(projectRoot, file) {
  if (!isInside(projectRoot, file)) {
    return null;
  }
  const relative = path.relative(projectRoot, file).split(path.sep).join("/");
  return protocol.isProjectPath(relative) ? relative : null;
}

/**
 * Where an `open` from the page may go: the file, once links are resolved, must exist and be inside the project root
 * and inside one of the workspace folders. Null otherwise. `file` has passed the protocol's path rules.
 * @param {string} projectRoot
 * @param {string} file project-relative, `/` between folders
 * @param {string[]} workspaceFolders
 * @returns {string|null}
 */
function openTarget(projectRoot, file, workspaceFolders) {
  if (!protocol.isProjectPath(file)) {
    return null;
  }
  let real;
  let realRoot;
  try {
    realRoot = fs.realpathSync.native(projectRoot);
    real = fs.realpathSync.native(path.join(projectRoot, ...file.split("/")));
    if (!fs.statSync(real).isFile()) {
      return null;
    }
  } catch {
    return null;
  }
  if (!isInside(realRoot, real)) {
    return null;
  }
  const inWorkspace = workspaceFolders.some((folder) => {
    try {
      return isInside(fs.realpathSync.native(folder), real);
    } catch {
      return false;
    }
  });
  return inWorkspace ? real : null;
}

module.exports = {
  POND_PACKAGE,
  PROJECT_FILES,
  ServerPool,
  declaresPond,
  askServer,
  findProjectRoot,
  isInside,
  openTarget,
  pondVersion,
  projectPath,
  resolvePond,
  serveArguments,
  startServer,
  stopServer,
};
