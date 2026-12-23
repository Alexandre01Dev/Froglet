// The real frog command line in a page, with no server: Tools/FrogCliSelfHost, over a disk held in memory, in a Worker.
//
//   import { charge, frog, send, stop } from "./frog-cli.js";
//   await charge({ files: { "main.flet": "…" }, cwd: "/pond" });      // late: at the first click, or when the page is idle
//   const { code, out, files } = await frog(["check", "main.flet"], { onOut: (text, { error }) => … });
//
// `out` is what frog wrote, both outputs in their order, as plain text: frog writes no colours. `files` holds what the
// command wrote or took away (null), by its name from `cwd`. Two commands in a row see the same folder.
// One command runs at a time; a second one waits for its turn.

const beside = (name) => new URL(name, import.meta.url);

let worker = null;
let ready = null;
let current = null; // the command that runs
let queue = Promise.resolve();
let turn = 0;
let place = { cwd: "/pond", env: {} };
const disk = new Map(); // what the Worker's disk holds, by full path: a Worker that is stopped leaves nothing behind

const full = (name, cwd = place.cwd) => {
  const parts = [];
  for (const p of (name.startsWith("/") ? name : cwd + "/" + name).split("/")) if (p === "..") parts.pop(); else if (p !== "" && p !== ".") parts.push(p);
  return "/" + parts.join("/");
};

/** Loads the command line; `files` are laid out in `cwd` (by default /pond). Calling it again gives the same promise. */
export function charge({ files = {}, cwd, env } = {}) {
  if (cwd) place.cwd = cwd;
  if (env) place.env = env;
  for (const name in files) disk.set(full(name), files[name]);
  return (ready ??= start().catch((error) => { worker?.terminate(); worker = ready = null; throw error; }));
}

function start() {
  return new Promise((resolve, reject) => {
    worker = new Worker(beside("frog-worker.js"), { type: "module" });
    worker.onerror = (e) => reject(new Error("The frog command line could not be loaded. " + (e.message ?? "")));
    worker.onmessage = ({ data }) => {
      if (data.loaded) worker.postMessage({ files: Object.fromEntries(disk), cwd: place.cwd, env: place.env });
      else if (data.ready) resolve();
      else heard(data);
    };
  });
}

function heard({ id, text, error, file, content, code, waits, written }) {
  if (file !== undefined) {
    if (content === null) disk.delete(file); else disk.set(file, content);
    current?.files.set(file, content);
  } else if (id !== current?.id) return;
  else if (text !== undefined) {
    current.out += text;
    current.onOut?.(text, { error: !!error });
  } else if (waits) {
    current.waiting = true;
    current.written = written;
    current.onWait?.();
    if (current.lines.length > 0) send(current.lines.shift());
  } else if (code !== undefined) end({ code });
}

function end(answer) {
  const { resolve, out, files, cwd } = current;
  current = null;
  const inside = cwd === "/" ? "/" : cwd + "/", changed = {};
  for (const [file, content] of files) if (!file.startsWith("/home/") && !file.startsWith("/usr/")) changed[file.startsWith(inside) ? file.slice(inside.length) : file] = content;
  resolve({ out, files: changed, ...answer });
}

/**
 * Runs `frog` with these arguments, as a terminal would. `files` are put in place first (null takes one away); `cwd` is the
 * folder it runs in, kept for the next command. `onOut(text, { error })` hears each piece as it is written; `onWait()` says
 * that the program reads a line: give it with send(line).
 */
export function frog(args, { files, cwd, onOut, onWait } = {}) {
  const turnOf = queue.then(async () => {
    await charge();
    if (cwd) place.cwd = full(cwd);
    const given = {};
    for (const name in files ?? {}) { const f = full(name); given[f] = files[name]; if (files[name] === null) disk.delete(f); else disk.set(f, files[name]); }
    return new Promise((resolve) => {
      current = { id: ++turn, args, cwd: place.cwd, out: "", files: new Map(), typed: [], lines: [], written: 0, waiting: false, onOut, onWait, resolve };
      worker.postMessage({ id: current.id, args, files: given, cwd: place.cwd });
    });
  });
  queue = turnOf.catch(() => {});
  return turnOf;
}

/** Gives a line to the program that runs, as if it had been typed; null ends its input. */
export function send(line) {
  if (!current) return;
  if (!current.waiting) { current.lines.push(line); return; }
  current.waiting = false;
  current.typed.push(line);
  worker.postMessage({ id: current.id, args: current.args, cwd: current.cwd, typed: current.typed, written: current.written, again: true });
}

/** Stops the command that runs, whatever it is doing: it answers with code 130, as after Ctrl-C. */
export function stop() {
  if (!current) return;
  worker.terminate();
  worker = null;
  ready = null;
  const { waiting } = current;
  end({ code: 130, stopped: true, waiting });
  charge().catch(() => {});
}

/** The files of the disk, by full path. */
export const files = () => Object.fromEntries(disk);
