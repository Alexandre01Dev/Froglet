// Froglet in a page, with no server: the compiler in a Worker, and the program it gives in an element of the page.
//
//   import { charge, compile, run } from "./froglet-page.js";
//   await charge();                                                   // late: at the first click, or when the page is idle
//   const { ok, module, problems } = await compile({ "main.fletx": "…", "roue.flet": "…" });
//   if (ok) run(module, element, { onProblem });
//
// A problem is { file, line, column, length, code, message, severity }, line and column from 1; with `help` when the
// compiler has advice, and `write` when it knows the line as it should be (`certain`: `frog fix` would write it by itself).
// The files beside this one: froglet-compiler.js (the Worker), what it loads, and froglet-run.js (the page runtime).

const beside = (name) => new URL(name, import.meta.url);
/** A compile that takes longer than this has gone wrong: the Worker is replaced, and the answer is a problem. */
const COMPILE_LIMIT = 30000;

let worker = null; // the Worker, once it is made
let ready = null; // the promise of charge()
let runtime = null; // froglet-run.js's function
let current = null; // the request the Worker has
let waiting = null; // the newest request, while the Worker is busy
let turn = 0;

/**
 * Loads the compiler and the page runtime, and resolves once a compile can be answered. Calling it again gives the same
 * promise; after a failure (no network), it tries again. `files`: a program to compile at once, which leaves the compiler
 * warm: the reader's first change is then as fast as the next ones.
 */
export function charge({ files, entry } = {}) {
  ready ??= Promise.all([start(), import(beside("froglet-run.js")).then((m) => (runtime = m.froglet))]).then(() => {}, (error) => {
    ready = null;
    worker?.terminate();
    worker = null;
    throw error;
  });
  return files ? ready.then(() => compile(files, { entry })).then(() => {}) : ready;
}

function start() {
  return new Promise((resolve, reject) => {
    worker = new Worker(beside("froglet-compiler.js"), { type: "module" });
    worker.onerror = (e) => reject(new Error("The Froglet compiler could not be loaded. " + (e.message ?? "")));
    worker.onmessage = ({ data }) => {
      if (data.ready) resolve();
      else if (data.failed) reject(new Error("The Froglet compiler could not be loaded. " + data.failed));
      else answered(data);
    };
  });
}

/**
 * Compiles a program: `files` gives each file's text by its name, and the entry is `entry`, else main.fletx, main.flet or
 * the first file. Answers { ok, module, problems, ms }. A newer call takes the place of an older one, which answers at
 * once { ok: false, cancelled: true, module: null, problems: [] }.
 */
export async function compile(files, { entry } = {}) {
  entry ??= ["main.fletx", "main.flet", "app.fletx"].find((name) => name in files) ?? Object.keys(files)[0];
  const request = { id: ++turn, files: { ...files }, entry };
  const answer = new Promise((resolve) => (request.resolve = resolve));
  for (const older of [waiting, current]) older?.resolve({ ok: false, cancelled: true, module: null, problems: [] });
  waiting = request;
  await charge();
  send();
  return answer;
}

function send() {
  if (current || !waiting) return;
  current = waiting;
  waiting = null;
  current.sent = performance.now();
  current.timer = setTimeout(late, COMPILE_LIMIT);
  worker.postMessage({ id: current.id, files: current.files, entry: current.entry });
}

const asks = new Map(); // what an editor asked, until the Worker answers

/**
 * What an editor asks about a place of a text, with the answer of `frog lsp`: `what` is "completion" ({ items }),
 * "signature" or "hover"; `file` is the name of the file in `files`, and `offset` the number of characters before the
 * place. Null when there is nothing to say.
 */
export async function ask(what, files, file, offset) {
  await charge();
  const asked = ++turn, answer = new Promise((resolve) => asks.set(asked, resolve));
  worker.postMessage({ asked, what, files: { ...files }, file, offset });
  return answer;
}

function answered({ id, asked, answer, stopped }) {
  if (asked) {
    asks.get(asked)?.(stopped ? null : JSON.parse(answer));
    asks.delete(asked);
    return;
  }
  if (id !== current?.id) return;
  const { files, entry, resolve, sent, timer } = current;
  clearTimeout(timer);
  current = null;
  send();
  const ms = performance.now() - sent;
  if (stopped) return resolve({ ok: false, module: null, problems: [ofCompiler(entry, stopped)], ms });
  const found = JSON.parse(answer);
  const problems = found.diagnostics.map((d) => ({ ...d, file: d.file.replace(/^\//, "") }));
  const ok = found.module !== null;
  const module = ok ? { program: found.module, screen: found.screen, templates: found.templates, css: found.css, lines: found.lines, files } : null;
  resolve({ ok, module, problems, ms });
}

/** The compiler did not answer: a new Worker takes over, for the next request. */
function late() {
  const { resolve, entry } = current;
  current = null;
  worker.terminate();
  ready = null;
  for (const [, give] of asks) give(null);
  asks.clear();
  resolve({ ok: false, module: null, problems: [ofCompiler(entry, "it did not answer")] });
  if (waiting) charge().then(send, () => {});
}

const ofCompiler = (file, why) => ({ file, line: 1, column: 1, length: 0, code: "", message: `The compiler stopped on this program: ${why}.`, severity: "error" });

// ---- Running

const running = new WeakMap(); // element -> what runs in it

/**
 * Runs a compiled program in `element`. The new screen is built apart and takes the place of the old one in one step; if it
 * fails while it is built, the old one stays. A program with no App shows what it prints.
 *
 * Answers { ok, problems, stop }. What fails later (a click, a timer) goes to `onProblem(problem)`, what the program prints
 * to `onPrint(line)`. A program that keeps the page busy for more than `limit` milliseconds is stopped (FLET5001).
 */
export function run(module, element, { limit = 400, onProblem, onPrint } = {}) {
  if (!runtime) throw new Error("run: call charge() first.");
  const root = document.createElement("div");
  root.className = "froglet-root";
  root.style.display = "contents";
  const problems = [];
  const ends = new Set(); // what to undo when the program stops
  let started = false;
  let stopped = false;
  const stop = () => {
    stopped = true;
    for (const end of ends) end();
    ends.clear();
  };

  // What the program is given for the page: its own element is all it sees of it.
  const templates = new Map(Object.entries(module.templates ?? {}).map(([id, html]) => {
    const template = document.createElement("template");
    template.innerHTML = html;
    return [id, template];
  }));
  const listen = (target) => {
    const kept = new Map();
    return {
      addEventListener: (type, f) => {
        target.addEventListener(type, f);
        const end = () => target.removeEventListener(type, f);
        kept.set(type + "\n" + (f.froglet ??= ++turn), end);
        ends.add(end);
      },
      removeEventListener: (type, f) => {
        const end = kept.get(type + "\n" + f.froglet);
        if (end) { end(); ends.delete(end); }
      },
    };
  };
  let title = "";
  const page = Object.create(Document.prototype, Object.getOwnPropertyDescriptors({
    body: root,
    documentElement: root,
    getElementById: (id) => templates.get(id) ?? root.querySelector("#" + CSS.escape(id)),
    querySelector: (s) => root.querySelector(s),
    querySelectorAll: (s) => root.querySelectorAll(s),
    createElement: (t) => document.createElement(t),
    createTextNode: (t) => document.createTextNode(t),
    createDocumentFragment: () => document.createDocumentFragment(),
    get title() { return title; },
    set title(v) { title = v; },
    get activeElement() { return root.contains(document.activeElement) ? document.activeElement : null; },
    ...listen(document),
  }));
  const later = (set, clear) => (f, ms) => {
    const id = set((...a) => {
      if (set !== setInterval) ends.delete(end);
      if (!stopped) f(...a);
    }, ms);
    const end = () => clear(id);
    ends.add(end);
    return id;
  };
  const observer = (Kind) => Kind && class extends Kind {
    constructor(f) {
      super((...a) => { if (!stopped) f(...a); });
      ends.add(() => this.disconnect());
    }
  };
  let lines = 0;
  const print = (text) => {
    if (onPrint) return onPrint(text);
    if (++lines > 2000) return;
    let out = root.querySelector(":scope > pre.froglet-output");
    if (!out) {
      out = document.createElement("pre");
      out.className = "froglet-output";
      root.append(out);
    }
    out.append((lines === 2000 ? "…" : text) + "\n");
  };

  const at = module.lines?.at ?? [];
  const env = {
    limit,
    beat: (f) => setTimeout(f, 0),
    // The statement of the reader's files that instruction `ip` belongs to, in the function whose code starts at `from`.
    at: (ip, from) => {
      let a = 0, b = at.length / 4;
      while (a < b) { const m = (a + b) >> 1; if (at[m * 4] <= ip) a = m + 1; else b = m; }
      return a > 0 && at[a * 4 - 4] >= from ? at.slice(a * 4 - 3, a * 4) : null;
    },
    fail: (x, message, code) => {
      if (stopped && started) return;
      const [file, line, column] = x?.at ?? [];
      const name = file === undefined ? Object.keys(module.files)[0] : module.lines.files[file].replace(/^\//, "");
      const rest = file === undefined ? "" : (module.files[name]?.split("\n")[line - 1] ?? "").slice(column - 1).trimEnd();
      const problem = { file: name, line: line ?? 1, column: column ?? 1, length: rest.length, code, message, severity: "error", running: true };
      if (code === "FLET5001") stop();
      if (started) onProblem?.(problem);
      else problems.push(problem);
    },
    document: page,
    window: { get innerWidth() { return window.innerWidth; }, get innerHeight() { return window.innerHeight; }, ...listen(window) },
    console: { log: print, error: (text) => print(String(text)) },
    history: { pushState() {}, replaceState() {}, back() {}, length: 1, state: null },
    location: { pathname: "/", search: "", hash: "", href: "/" },
    setTimeout: later(setTimeout, clearTimeout),
    setInterval: later(setInterval, clearInterval),
    clearTimeout: (id) => clearTimeout(id),
    clearInterval: (id) => clearInterval(id),
    queueMicrotask: (f) => queueMicrotask(() => { if (!stopped) f(); }),
    requestAnimationFrame: later(requestAnimationFrame, cancelAnimationFrame),
    cancelAnimationFrame: (id) => cancelAnimationFrame(id),
    IntersectionObserver: observer(globalThis.IntersectionObserver),
    ResizeObserver: observer(globalThis.ResizeObserver),
    MutationObserver: observer(globalThis.MutationObserver),
  };
  if (module.css) {
    const style = document.createElement("style");
    style.textContent = `@scope (.froglet-root) {\n${module.css}\n}`;
    root.append(style);
  }
  try {
    runtime(env)(module.program);
  } catch (x) {
    // Not a failure of the program (those went to env.fail): the module and the runtime do not go together.
    env.fail(x, String(x?.message ?? x), "");
  }
  if (problems.length > 0) {
    stop();
    return { ok: false, problems, stop };
  }
  running.get(element)?.();
  running.set(element, stop);
  started = true;
  element.replaceChildren(root);
  return { ok: true, problems, stop: () => { stop(); if (root.parentNode === element) root.remove(); } };
}
