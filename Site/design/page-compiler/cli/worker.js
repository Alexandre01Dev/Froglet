// The frog command line in a Worker (frog-cli.js makes it): the real one, translated to JavaScript (frog.js), over a disk held
// in memory. One command at a time.
//   in:  { files, cwd, env }                        what the disk holds at the start
//        { id, args, files, cwd, typed }            a command; `files` are put in place first; `typed`: the lines typed so far
//   out: { ready }, { id, text, error }             what it writes, as it writes it (error: on standard error)
//        { file, content }                          a file it wrote, or took away (null)
//        { id, code }                               how it ended
//        { id, waits: true }                        it reads a line that has not been typed: it is asked again with one more
import { call, reset, host, systemNatives } from "./frog.js";
import { froglet } from "./froglet-run.js";
import { Disk } from "./frog-disk.js";

const HOME = "/home/you";
const disk = new Disk((file, content) => { if (!quiet) self.postMessage({ file, content }); });
let quiet = true;
let env = {};
let command = null; // { id, typed, read, written, skip, clock }

/** Not a failure of the program: no `catch` of Froglet sees it (translate.mjs, runtime.mjs). */
class Halt { constructor(why) { this.uncaught = true; this.why = why; } }

const write = (text, error) => {
  // A command that is asked again writes again what it wrote before: the page has it already.
  if (command.skip >= text.length) { command.skip -= text.length; return; }
  if (command.skip > 0) { text = text.slice(command.skip); command.skip = 0; }
  command.written += text.length;
  self.postMessage({ id: command.id, text, error });
};
const readLine = () => {
  if (command.read < command.typed.length) return command.typed[command.read++];
  throw new Halt("line");
};

// ---- The programs that frog starts

/** Waits without giving the Worker's turn away: the program is run as a process is, to its end. */
const cell = (() => { try { return new Int32Array(new WebAssembly.Memory({ shared: true, initial: 1, maximum: 1 }).buffer); } catch { return null; } })();
const pause = (ms) => {
  const end = performance.now() + ms;
  while (performance.now() < end) { try { Atomics.wait(cell, 0, 0, end - performance.now()); } catch { /* a page that does not allow it: turn */ } }
};

/** Runs a program written by frog (cli/overlay.mjs) with `out` and `err` for what it writes; gives its exit code. */
function runProgram(text, args, { out, err, cwd = disk.cwd, variables = {} }) {
  const [, entryText, grants] = text.split("\n", 3);
  const start = text.indexOf("\n", text.indexOf("\n", text.indexOf("\n") + 1) + 1) + 1;
  const entry = JSON.parse(entryText), module = JSON.parse(text.slice(start));
  let code = 0, failure = null;
  const micro = [], timers = [];
  let turn = 0;
  const tested = entry.startsWith("#"); // frog test: the program's tests, one of which FROGLET_ENTRY names
  const place = { ...host, args, env: { ...env, ...variables }, write: (t, e) => (e ? err : out)(t), frogPath: null };
  delete place.env.FROGLET_ENTRY;
  const before = disk.cwd;
  const later = (f, ms, every) => { timers.push({ at: performance.now() + Math.max(0, Number(ms) || 0), ms: Number(ms) || 0, turn: ++turn, f, every }); return turn; };
  const forget = (id) => { const i = timers.findIndex((t) => t.turn === id); if (i >= 0) timers.splice(i, 1); };
  const none = () => undefined;
  try {
    disk.cwd = disk.full(cwd);
    froglet({
      limit: Infinity,
      beat: none,
      at: none,
      fail: (x, message, c) => { if (x?.uncaught) throw x; failure ??= c ? `${c}: ${message}` : message; },
      natives: (fail) => systemNatives(fail, place),
      console: { log: (t) => out(t + "\n"), error: (t) => err(t + "\n") },
      entry: (names, exec) => {
        if (!tested) return entry === "" ? null : exec(names.indexOf(entry));
        const list = entry === "#" ? [] : entry.slice(1).split(","), chosen = parseInt(variables.FROGLET_ENTRY ?? "-1", 10);
        return chosen >= 0 ? (exec(Number(list[chosen])), null) : null;
      },
      end: (value) => { if (typeof value === "number") code = value & 255; },
      setTimeout: (f, ms) => later(f, ms, false),
      setInterval: (f, ms) => later(f, ms, true),
      clearTimeout: forget,
      clearInterval: forget,
      queueMicrotask: (f) => micro.push(f),
      history: {}, location: {}, window: undefined, document: undefined,
    })(module);
    // What the program left to do: the continuations of its tasks in their order, then its timers when they are due.
    while (failure === null) {
      if (micro.length) { micro.shift()(); continue; }
      if (!timers.length) break;
      timers.sort((a, b) => a.at - b.at || a.turn - b.turn);
      const next = timers.shift();
      if (next.at > performance.now()) pause(next.at - performance.now());
      if (next.every) timers.push({ ...next, at: next.at + Math.max(1, next.ms ?? 1) });
      next.f();
    }
  } finally { disk.cwd = before; }
  if (tested) err("\x1e" + (failure === null ? "" : failure + "\n"));
  else if (failure !== null) err(failure + "\n");
  return failure === null ? code : 2;
}

/** process.run: the exit code, or null when there is no such program here. */
const start = (program, args, how) => {
  const text = disk.read(program);
  if (typeof text === "string" && text.startsWith("#!froglet page program\n")) return runProgram(text, args, how);
  if (program === "sh" && args[0] === "-c" && args[1].startsWith("exec > ")) { // Cli/Contracts.flet, runCaptured
    const [, , , outFile, errFile, folder, ...rest] = args, cut = rest.indexOf("--"), variables = Object.fromEntries(rest.slice(0, cut).map((v) => [v.slice(0, v.indexOf("=")), v.slice(v.indexOf("=") + 1)]));
    let out = "", err = "";
    const code = start(rest[cut + 1], rest.slice(cut + 2), { out: (t) => (out += t), err: (t) => (err += t), cwd: folder || disk.cwd, variables });
    disk.write(outFile, out);
    disk.write(errFile, err);
    return code ?? 127;
  }
  if (program === "rm" && args[0] === "-rf") { for (const a of args.slice(1)) disk.remove(a); return 0; }
  if (program === "mv" && args[0] === "-f") return disk.move(args[1], args[2]) ? 0 : 1;
  if (program === "cp" && args[0] === "-f") return disk.copy(args[1], args[2]) ? 0 : 1;
  if (program === "sh") return 1; // the housekeeping of a real system (locks, links): there is nothing to do here
  return null;
};

Object.assign(host, {
  disk, write, readLine, env, args: [],
  frogPath: "/usr/local/bin/frog",
  run: (program, args) => start(program, args, { out: (t) => write(t, false), err: (t) => write(t, true) }),
  output: (program, args) => {
    if (program === "sh") return null;
    let out = "";
    return start(program, args, { out: (t) => (out += t), err: (t) => write(t, true) }) === 0 ? out : null;
  },
});

// ---- One command

let platformText = null;
let before = null; // the disk as it was when the command began: a command asked again begins again
function frog({ id, args, files = {}, cwd, typed = [], written = 0, again = false }) {
  command = { id, typed, read: 0, written: 0, skip: written };
  if (again) { disk.files = new Map(before.files); disk.folders = new Set(before.folders); }
  if (cwd) { disk.createFolder(cwd); disk.cwd = disk.full(cwd); }
  quiet = true;
  for (const name in files) { if (files[name] === null) disk.remove(name); else disk.put(name, files[name]); }
  quiet = false;
  if (!again) before = { files: new Map(disk.files), folders: new Set(disk.folders) };
  env.PWD = disk.cwd;
  host.args = args;
  // Every command starts as a process does, with its variables as they are at the start, but for the host surface.
  call("pageHold");
  const held = call("pageHeldHost");
  reset();
  if (held) { platformText ??= call("pagePlatformText", held); call("pageGiveBack", held, platformText); }
  try {
    const code = call("main");
    self.postMessage({ id, code: typeof code === "number" ? code & 255 : 0 });
  } catch (error) {
    if (error instanceof Halt) self.postMessage({ id, waits: true, written: command.written + written });
    else {
      const v = error?.v ?? error, text = v?.e === 1 ? `${v.c}: ${v.m}` : String(v?.message ?? v);
      write(text + "\n", true);
      self.postMessage({ id, code: 2 });
    }
  }
}

// What an installer lays out at ~/.frog/ai (the rules, the lookup pack, the starters; cli/home.mjs) is fetched when the first
// command that reads it is asked for. Without it, frog says itself what is missing.
const READS_HOME = new Set(["new", "init", "explain", "doc", "example", "brief", "ai"]);
let home = null;
const layHome = () => (home ??= fetch(new URL("frog-home.json", import.meta.url)).then((r) => r.json()).then(
  (files) => { for (const name in files) disk.put(name, files[name]); },
  () => { home = null; },
));

self.onmessage = ({ data }) => {
  if (data.id !== undefined) {
    if (!data.again && READS_HOME.has(data.args[0])) layHome().then(() => frog(data)); else frog(data);
    return;
  }
  quiet = true;
  for (const name in data.files) disk.put(name, data.files[name]);
  if (data.cwd) { disk.createFolder(data.cwd); disk.cwd = disk.full(data.cwd); }
  disk.createFolder(HOME);
  env = host.env = { HOME, PATH: "/usr/local/bin:/usr/bin:/bin", FROG_NO_CACHE: "1", ...data.env };
  self.postMessage({ ready: true });
};
self.postMessage({ loaded: true });
